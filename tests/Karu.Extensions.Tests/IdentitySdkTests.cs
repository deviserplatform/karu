using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public class IdentitySdkTests
{
    // The README's adapter example, line for line (no attribute, so no matcher test of this assembly sees it as a duplicate).
    public sealed class MapGroups : IdentityAdapter
    {
        public override IdentityMapping Map(IdentityClaims claims)
        {
            var roles = new List<string>();
            foreach (var group in claims.ValuesOf("groups"))
                if (group == "g-42") roles.Add("Manager");
            return new IdentityMapping(roles);
        }
    }

    static IdentityClaims Claims(params (string Type, string Value)[] pairs) =>
        new("https://idp.example", "sub-1", pairs.Select(p => new IdentityClaim(p.Type, p.Value)).ToList(), ["Manager", "Clerk"]);

    [Fact]
    public void Adapter_compiles_against_the_SDK_alone()
    {
        var mapping = new MapGroups().Map(Claims(("groups", "g-42"), ("groups", "g-7")));
        Assert.Equal(["Manager"], mapping.Roles);
        Assert.Null(mapping.DisplayName);
        Assert.Null(mapping.Email);
        Assert.Empty(new MapGroups().Map(Claims(("groups", "g-7"))).Roles);
    }

    [Fact]
    public void Claims_are_in_token_order_each_as_its_own_pair()
    {
        var claims = Claims(("groups", "b"), ("name", "Ann"), ("groups", "a"));
        Assert.Equal(["b", "a"], claims.ValuesOf("groups"));
        Assert.Equal(["groups:b", "name:Ann", "groups:a"], claims.Claims.Select(c => $"{c.Type}:{c.Value}"));
    }

    [Fact]
    public void ValuesOf_an_absent_type_is_empty_and_matching_is_ordinal()
    {
        var claims = Claims(("groups", "a"));
        Assert.Empty(claims.ValuesOf("roles"));
        Assert.Empty(claims.ValuesOf("Groups"));
        Assert.Empty(claims.ValuesOf(""));
        Assert.Throws<ArgumentNullException>(() => claims.ValuesOf(null!));
    }

    [Fact]
    public void Given_lists_are_copied_so_the_caller_cannot_change_them_later()
    {
        var list = new List<IdentityClaim> { new("groups", "a") };
        var declared = new List<string> { "Manager" };
        var claims = new IdentityClaims("iss", "sub", list, declared);
        list.Add(new("groups", "b"));
        declared.Add("Root");
        Assert.Single(claims.Claims);
        Assert.Equal(["Manager"], claims.DeclaredRoles);

        var roles = new List<string> { "Manager" };
        var mapping = new IdentityMapping(roles);
        roles.Clear();
        Assert.Equal(["Manager"], mapping.Roles);
    }

    [Fact]
    public void Returned_lists_cannot_be_changed_by_the_caller()
    {
        var claims = Claims(("groups", "a"));
        Assert.Throws<NotSupportedException>(() => ((IList<IdentityClaim>)claims.Claims).Add(new("x", "y")));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)claims.DeclaredRoles).Add("Root"));
        Assert.Throws<NotSupportedException>(() => ((IList<IdentityClaim>)claims.Claims)[0] = new("x", "y"));
        var mapping = new IdentityMapping(["Manager"]);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)mapping.Roles).Add("Root"));
        // a cast list from ValuesOf cannot reach the claims either
        if (claims.ValuesOf("groups") is IList<string> values) Assert.Throws<NotSupportedException>(() => values.Add("z"));
        Assert.Equal(["a"], claims.ValuesOf("groups"));
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new IdentityClaims(null!, "s", [], []));
        Assert.Throws<ArgumentNullException>(() => new IdentityClaims("i", null!, [], []));
        Assert.Throws<ArgumentNullException>(() => new IdentityClaims("i", "s", null!, []));
        Assert.Throws<ArgumentNullException>(() => new IdentityClaims("i", "s", [], null!));
        Assert.Throws<ArgumentException>(() => new IdentityClaims("i", "s", [null!], []));
        Assert.Throws<ArgumentException>(() => new IdentityClaims("i", "s", [], [null!]));
        Assert.Throws<ArgumentNullException>(() => new IdentityClaim(null!, "v"));
        Assert.Throws<ArgumentNullException>(() => new IdentityClaim("t", null!));
        Assert.Throws<ArgumentNullException>(() => new IdentityMapping(null!));
        Assert.Throws<ArgumentException>(() => new IdentityMapping([null!]));
    }

    [Fact]
    public void Mapping_carries_display_name_and_email_and_compares_by_value_for_claims()
    {
        var mapping = new IdentityMapping(["Manager"], "Ann Lee", "ann@example.com");
        Assert.Equal("Ann Lee", mapping.DisplayName);
        Assert.Equal("ann@example.com", mapping.Email);
        Assert.Equal(new IdentityClaim("a", "b"), new IdentityClaim("a", "b"));
    }

    [Fact]
    public void Readme_states_the_adapter_rules_and_holds_the_example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        var readme = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Karu.Extensions.Sdk", "README.md"));
        var start = readme.IndexOf("## Identity adapters", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var section = readme[start..end];
        foreach (var phrase in new[] { "Pure and synchronous", "no settings", "outside calls", "filtered after mapping", "declared roles", "An exception", "fails the sign-in" })
            Assert.Contains(phrase, section, StringComparison.OrdinalIgnoreCase);
        var from = section.IndexOf("public sealed class MapGroups", StringComparison.Ordinal);
        var block = section[from..section.IndexOf("```", from, StringComparison.Ordinal)];
        var source = File.ReadAllText(Path.Combine(dir.FullName, "tests", "Karu.Extensions.Tests", "IdentitySdkTests.cs"));
        var normalized = string.Join("\n", source.Split('\n').Select(l => l.Trim()));
        foreach (var line in block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            Assert.Contains(line, normalized);
    }
}
