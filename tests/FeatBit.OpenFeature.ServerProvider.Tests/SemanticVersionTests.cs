using System.Text.Json;
using FeatBit.Sdk.Server;
using FeatBit.Sdk.Server.Options;
using OpenFeature.Constant;
using OpenFeature.Model;
using Xunit;

namespace FeatBit.OpenFeature.ServerProvider.Tests;

public sealed class SemanticVersionTests
{
    public static IEnumerable<object?[]> Cases()
    {
        string[] operators = ["SemVerIsOneOf", "SemVerNotOneOf", "SemVerLessThan",
            "SemVerLessEqualThan", "SemVerBiggerThan", "SemVerBiggerEqualThan"];
        (string? Version, int? Comparison)[] versions = [
            ("4.2", 0), ("4.2.0+build.1", 0), ("4", -1), ("4.2-beta.1", -1),
            ("4.10", 1), ("999999999999999999999", 1), ("invalid", null),
            ("4.2.0-01", null), ("", null), (null, null)
        ];
        foreach (var op in operators)
        foreach (var (version, comparison) in versions)
        foreach (var inSegment in new[] { false, true })
        {
            var expected = comparison.HasValue && (op switch
            {
                "SemVerIsOneOf" => comparison == 0,
                "SemVerNotOneOf" => comparison != 0,
                "SemVerLessThan" => comparison < 0,
                "SemVerLessEqualThan" => comparison <= 0,
                "SemVerBiggerThan" => comparison > 0,
                _ => comparison >= 0
            });
            yield return [op, version, inSegment, expected];
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EvaluatesSemanticVersionsThroughOpenFeatureContext(
        string op, string? version, bool inSegment, bool expected)
    {
        var segmentId = Guid.NewGuid();
        var condition = new
        {
            property = "appVersion", op,
            value = op is "SemVerIsOneOf" or "SemVerNotOneOf" ? "[\"4.2.0\"]" : "4.2.0"
        };
        var flagCondition = inSegment
            ? new { property = "User is in segment", op = "IsOneOf", value = JsonSerializer.Serialize(new[] { segmentId }) }
            : condition;
        var bootstrap = JsonSerializer.Serialize(new
        {
            messageType = "data-sync",
            data = new
            {
                eventType = "full",
                featureFlags = new[] { new
                {
                    id = Guid.NewGuid(), key = "semver", isEnabled = true, variationType = "boolean",
                    variations = new[] { new { id = "on", value = "true" }, new { id = "off", value = "false" } },
                    disabledVariationId = "off", targetUsers = Array.Empty<object>(),
                    rules = new[] { new { name = "version rule", conditions = new[] { flagCondition }, dispatchKey = "keyId",
                        variations = new[] { new { id = "on", rollout = new[] { 0.0, 1.0 } } } } },
                    fallthrough = new { dispatchKey = "keyId", variations = new[] { new { id = "off", rollout = new[] { 0.0, 1.0 } } } }
                } },
                segments = new[] { new { id = segmentId, included = Array.Empty<string>(), excluded = Array.Empty<string>(),
                    rules = new[] { new { conditions = new[] { condition } } } } }
            }
        });
        var client = new FbClient(new FbOptionsBuilder().Offline(true).UseJsonBootstrapProvider(bootstrap).Build());
        try
        {
            var provider = new FeatBitProvider(client);
            var builder = EvaluationContext.Builder().SetTargetingKey("semver-user");
            if (version != null) builder.Set("appVersion", version);
            var result = await provider.ResolveBooleanValueAsync("semver", !expected, builder.Build());
            Assert.Equal(expected, result.Value);
            Assert.Equal(ErrorType.None, result.ErrorType);
            Assert.Equal(expected ? "on" : "off", result.Variant);
            Assert.Equal(expected ? Reason.Split : Reason.Default, result.Reason);
        }
        finally
        {
            await client.CloseAsync();
        }
    }
}
