using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;

namespace OurChapter.Application.UnitTests;

public class ActorTests
{
    [Fact]
    public void MissingMembershipFailsClosed() => Assert.Equal(403, Assert.Throws<Domain.Rule>(() => new Actor().Space).Status);

    [Theory]
    [InlineData(new string[0], false, new string[0])]
    [InlineData(new[] { "search.manage" }, true, new[] { "search.manage" })]
    [InlineData(new[] { "platform.read", "catalog.manage", "platform.read", "unknown.grant", "" }, true, new[] { "platform.read", "catalog.manage" })]
    public void CurrentUserPermissionsFiltersDuplicatesAndUnknownClaims(string[] raw, bool expectedAdmin, string[] expected)
    {
        var result = CurrentUserPermissions.FromClaims(raw);
        Assert.Equal(expectedAdmin, result.IsAdmin);
        Assert.Equal(expected, result.Permissions);
    }

    [Fact]
    public void CurrentUserPermissionsSuperAdminReturnsAuthoritativeOrder()
    {
        var shuffled = AdminPermissions.All.Reverse().Concat(["extra.invalid", "platform.read"]).ToArray();
        var result = CurrentUserPermissions.FromClaims(shuffled);
        Assert.True(result.IsAdmin);
        Assert.Equal(AdminPermissions.All, result.Permissions);
    }

    [Theory]
    [InlineData(new string[0], true, true, true)]
    [InlineData(new[] { """{"key":"generation","enabled":true}""" }, true, true, true)]
    [InlineData(new[] { """{"key":"generation","enabled":false}""" }, false, true, true)]
    [InlineData(new[] { """{"key":"generation","enabled":true}""", """{"key":"generation","enabled":false}""" }, false, true, true)]
    [InlineData(new[] { """{"key":"generation","enabled":false}""", """{"key":"generation","enabled":true}""" }, false, true, true)]
    [InlineData(new[] { "legacy-not-json", """{"key":"unknown","enabled":false}""", """{"key":"bulk","enabled":false}""" }, true, true, false)]
    public void FeatureAvailabilityEvaluationMatchesExistingEnforcementRules(
        string[] definitions, bool generation, bool import, bool bulk)
    {
        var effective = FeatureAvailability.Evaluate(definitions);
        Assert.Equal(new CurrentUserFeatures(generation, import, bulk), effective);
        Assert.Equal(generation, effective.IsEnabled("generation"));
        Assert.Equal(import, effective.IsEnabled("import"));
        Assert.Equal(bulk, effective.IsEnabled("bulk"));
    }
}
