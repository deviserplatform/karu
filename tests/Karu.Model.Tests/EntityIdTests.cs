using System.Text.Json;
using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The <c>id:</c> syntax of an entity (add-record-keys group 4, design D7): every form builds the expected key, <c>id: int</c>
/// builds exactly like no <c>id:</c>, references take their target's key type, and each KARU341 case is reported where the design
/// says. Models are written to a temp folder and loaded through the real loader.</summary>
public sealed class EntityIdTests
{
    internal const string Uuid = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    /// <summary>A model folder with one feature <c>shop</c>: <paramref name="app"/> is the application file, <paramref name="storage"/>
    /// the storage file (or null). The data source is SQLite.</summary>
    internal static T WithFolder<T>(string app, string? storage, Func<string, T> use, string feature = "shop",
        string datasources = "default: { dialect: sqlite, file: data/shop.db }\n")
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-entity-id-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "infra", "storage"));
        Directory.CreateDirectory(Path.Combine(root, "features", feature));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), $"schemaVersion: 1\nname: shop\nfeatures: [{feature}]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), datasources);
            File.WriteAllText(Path.Combine(root, "features", feature, feature + ".app.yaml"), app);
            if (storage != null) File.WriteAllText(Path.Combine(root, "infra/storage", feature + ".yaml"), storage);
            return use(root);
        }
        finally { Directory.Delete(root, true); }
    }

    internal static BuildResult Build(string app, string? storage = null) =>
        WithFolder(app, storage, root => MetamodelBuilder.Build(root));

    internal static AppModel BuildOk(string app, string? storage = null)
    {
        var result = Build(app, storage);
        Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        return result.Model!;
    }

    internal static IReadOnlyList<Diagnostic> Errors(string app, string? storage = null) =>
        Build(app, storage).Diagnostics.Where(d => d.Severity == Severity.Error).ToList();

    const string AllForms = """
        entities:
          Plain:
            fields:
              name: { type: string, max: 40 }
          IntId:
            id: int
            fields:
              name: { type: string, max: 40 }
          Shipper:
            id: uuid
            fields:
              name: { type: string, max: 40 }
          Voucher:
            id: { type: uuid, assigned: true }
            fields:
              name: { type: string, max: 40 }
          Region:
            id: { type: int, assigned: true }
            fields:
              name: { type: string, max: 40 }
          Territory:
            id: { type: string, assigned: true, max: 20 }
            fields:
              name: { type: string, max: 40 }
          Order:
            fields:
              plain: { ref: Plain }
              shipper: { ref: Shipper }
              territory: { ref: Territory }
              region: { ref: Region }
        """;

    static EntityDef Entity(AppModel model, string name) => model.FindEntity("Shop." + name)!;

    [Fact]
    public void Int_id_and_no_id_have_the_surrogate_key()
    {
        var model = BuildOk(AllForms);
        foreach (var name in new[] { "Plain", "IntId" })
        {
            var key = Entity(model, name).Key;
            Assert.Equal((KeySource.Surrogate, KeyType.Int, false, KeyGeneration.Identity, (int?)null), (key.Source, key.Type, key.Assigned, key.Generation, key.MaxLength));
            Assert.Same(FieldDef.PlatformId, Entity(model, name).Id);
        }
    }

    [Fact]
    public void Uuid_id_is_generated_by_a_database_default()
    {
        var shipper = Entity(BuildOk(AllForms), "Shipper");
        var key = shipper.Key;
        Assert.Equal((KeySource.Declared, KeyType.Uuid, false, KeyGeneration.Default, (int?)null), (key.Source, key.Type, key.Assigned, key.Generation, key.MaxLength));
        Assert.Equal("id", shipper.Fields[0].Name);
        Assert.Equal((FieldType.Id, KeyType.Uuid, true), (shipper.Id.Type, shipper.Id.KeyType, shipper.Id.ReadOnly));
        Assert.Same(shipper.Id, shipper.Fields[0]);
        Assert.Equal(["id", "deletedAt", "name"], shipper.Fields.Select(f => f.Name));
    }

    [Fact]
    public void Assigned_uuid_and_assigned_int_ids_have_no_generation()
    {
        var model = BuildOk(AllForms);
        var voucher = Entity(model, "Voucher");
        Assert.Equal((KeySource.Declared, KeyType.Uuid, true, KeyGeneration.None, (int?)null),
            (voucher.Key.Source, voucher.Key.Type, voucher.Key.Assigned, voucher.Key.Generation, voucher.Key.MaxLength));
        Assert.False(voucher.Id.ReadOnly);
        var region = Entity(model, "Region");
        Assert.Equal((KeySource.Declared, KeyType.Int, true, KeyGeneration.None, (int?)null),
            (region.Key.Source, region.Key.Type, region.Key.Assigned, region.Key.Generation, region.Key.MaxLength));
        Assert.Equal((KeyType.Int, false), (region.Id.KeyType, region.Id.ReadOnly));
    }

    [Fact]
    public void Declared_string_id_holds_its_max()
    {
        var territory = Entity(BuildOk(AllForms), "Territory");
        Assert.Equal((KeySource.Declared, KeyType.String, true, KeyGeneration.None, (int?)20),
            (territory.Key.Source, territory.Key.Type, territory.Key.Assigned, territory.Key.Generation, territory.Key.MaxLength));
        Assert.Equal("id", territory.Fields[0].Name);
        Assert.Equal((KeyType.String, 20m, false), (territory.Id.KeyType, territory.Id.Max, territory.Id.ReadOnly));
    }

    [Fact]
    public void A_reference_takes_the_key_type_of_its_target()
    {
        var order = Entity(BuildOk(AllForms), "Order");
        KeyType Of(string field) => order.Field(field)!.Target!.KeyType;
        Assert.Equal((KeyType.Int, KeyType.Uuid, KeyType.String, KeyType.Int), (Of("plain"), Of("shipper"), Of("territory"), Of("region")));
        Assert.Equal("Shop.Shipper", order.Field("shipper")!.Target!.QualifiedName);
    }

    const string TwinWithoutId = """
        entities:
          Plain:
            fields:
              name: { type: string, max: 40 }
          Order:
            fields:
              plain: { ref: Plain }
        """;

    [Fact]
    public void Int_id_builds_exactly_like_no_id()
    {
        var withId = TwinWithoutId.Replace("  Plain:\n", "  Plain:\n    id: int\n").Replace("  Order:\n", "  Order:\n    id: { type: int }\n");
        Assert.NotEqual(TwinWithoutId, withId);
        var plain = BuildOk(TwinWithoutId);
        var declared = BuildOk(withId);
        Assert.Equal(JsonSerializer.Serialize(plain), JsonSerializer.Serialize(declared));
        Assert.Equal(plain.Entities.Select(e => e.Fields.Select(f => f).ToList()), declared.Entities.Select(e => e.Fields.Select(f => f).ToList()));
    }

    [Fact]
    public void Int_id_builds_exactly_like_no_id_on_a_mapped_entity()
    {
        const string storage = """
            dialect: sqlite
            entities:
              Plain:
                mode: mapped
                table: plains
                id: { column: plain_id, generate: identity }
                columns:
                  name: plain_name
            """;
        var plain = BuildOk("entities:\n  Plain:\n    fields:\n      name: { type: string, max: 40 }\n", storage);
        var declared = BuildOk("entities:\n  Plain:\n    id: int\n    fields:\n      name: { type: string, max: 40 }\n", storage);
        Assert.Equal(JsonSerializer.Serialize(plain), JsonSerializer.Serialize(declared));
    }

    [Theory]
    [InlineData("id: { type: string, assigned: true }", 3, 5, "A string id needs max, for example id: { type: string, assigned: true, max: 20 }.")]
    [InlineData("id: { type: string, max: 5 }", 3, 5, "A string id must be assigned: add assigned: true.")]
    [InlineData("id: { type: string, assigned: false, max: 5 }", 3, 25, "A string id must be assigned: add assigned: true.")]
    [InlineData("id: { type: uuid, max: 5 }", 3, 23, "max applies only to a string id.")]
    [InlineData("id: { type: int, assigned: true, max: 5 }", 3, 38, "max applies only to a string id.")]
    [InlineData("id: string", 3, 5, "A string id needs max, for example id: { type: string, assigned: true, max: 20 }.")]
    public void A_bad_id_is_KARU341_at_the_offending_key(string id, int line, int col, string message)
    {
        var errors = Errors($"entities:\n  Territory:\n    {id}\n    fields:\n      name: {{ type: string, max: 40 }}\n");
        var found = Assert.Single(errors, d => d.Code == Codes.IdDeclaration && d.Message == message);
        Assert.Equal((line, col), (found.Line, found.Col));
        Assert.Equal("KARU341", found.Code);
    }

    [Fact]
    public void A_string_id_without_max_and_not_assigned_reports_both()
    {
        var errors = Errors("entities:\n  Territory:\n    id: string\n    fields:\n      name: { type: string, max: 40 }\n");
        Assert.Equal(["A string id needs max, for example id: { type: string, assigned: true, max: 20 }.", "A string id must be assigned: add assigned: true."],
            errors.Where(d => d.Code == "KARU341").Select(d => d.Message));
    }

    [Theory]
    [InlineData("{ type: int, assigned: true }")]
    [InlineData("{ type: uuid, assigned: true }")]
    [InlineData("{ type: string, assigned: true, max: 20 }")]
    public void An_assigned_id_on_a_child_is_KARU341_at_assigned(string id)
    {
        var errors = Errors($$"""
            entities:
              Order:
                aggregate: true
                fields:
                  note: { type: string, max: 40 }
                children:
                  addresses: Address
              Address:
                id: {{id}}
                fields:
                  city: { type: string, max: 40 }
            """);
        var found = Assert.Single(errors, d => d.Code == "KARU341");
        Assert.Equal("Child entities cannot have assigned ids yet.", found.Message);
        Assert.Equal((9, id.IndexOf("assigned", StringComparison.Ordinal) + 9), (found.Line, found.Col));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("uuid")]
    public void A_generated_id_on_a_child_is_accepted(string type)
    {
        var model = BuildOk($$"""
            entities:
              Order:
                aggregate: true
                fields:
                  note: { type: string, max: 40 }
                children:
                  addresses: Address
              Address:
                id: {{type}}
                fields:
                  city: { type: string, max: 40 }
            """);
        Assert.Equal(type == "uuid" ? KeyType.Uuid : KeyType.Int, Entity(model, "Address").Key.Type);
    }

    [Fact]
    public void A_uuid_child_reference_to_its_owner_takes_the_owner_key_type()
    {
        var model = BuildOk("""
            entities:
              Order:
                id: uuid
                aggregate: true
                fields:
                  note: { type: string, max: 40 }
                children:
                  lines: Line
              Line:
                fields:
                  text: { type: string, max: 40 }
            """);
        Assert.Equal(KeyType.Uuid, Entity(model, "Line").OwnerField!.Target!.KeyType);
    }

    [Fact]
    public void An_unknown_id_type_is_a_schema_error_listing_the_types()
    {
        var errors = Errors("entities:\n  Territory:\n    id: long\n    fields:\n      name: { type: string, max: 40 }\n");
        var found = Assert.Single(errors);
        Assert.Equal((3, 9), (found.Line, found.Col));
        Assert.Contains("must be one of int, uuid, string", found.Message);
        Assert.Contains("'long'", found.Message);
    }

    [Fact]
    public void An_unknown_type_inside_id_is_a_schema_error_listing_the_types()
    {
        var found = Assert.Single(Errors("entities:\n  Territory:\n    id: { type: long }\n    fields:\n      name: { type: string, max: 40 }\n"));
        Assert.Contains("Use one of: int, uuid, string", found.Message);
    }

    [Fact]
    public void An_unknown_key_inside_id_is_a_schema_error()
    {
        var found = Assert.Single(Errors("entities:\n  Territory:\n    id: { type: uuid, generated: true }\n    fields:\n      name: { type: string, max: 40 }\n"));
        Assert.Equal("KARU201", found.Code);
        Assert.Contains("unknown key 'generated'", found.Message);
        Assert.Contains("Allowed keys: type, assigned, max", found.Message);
    }

    [Fact]
    public void An_id_without_type_or_with_max_below_one_is_a_schema_error()
    {
        Assert.Contains(Errors("entities:\n  T:\n    id: { assigned: true }\n    fields:\n      name: { type: string, max: 40 }\n"), d => d.Message.Contains("missing required key 'type'"));
        Assert.NotEmpty(Errors("entities:\n  T:\n    id: { type: string, assigned: true, max: 0 }\n    fields:\n      name: { type: string, max: 40 }\n"));
    }

    const string Conditions = """
        entities:
          Shipper:
            id: uuid
            fields:
              name: { type: string, max: 40 }
          Territory:
            id: { type: string, assigned: true, max: 20 }
            fields:
              name: { type: string, max: 40 }
          Plain:
            fields:
              name: { type: string, max: 40 }
          Order:
            fields:
              shipper: { ref: Shipper }
              territory: { ref: Territory }
              plain: { ref: Plain }
        queries:
        """;

    static string Query(string where, string from = "Order") =>
        Conditions + $"\n  Probe:\n    from: {from}\n    select: [id]\n    where: {where}\n";

    [Fact]
    public void A_uuid_literal_on_a_uuid_key_and_reference_is_accepted()
    {
        var model = BuildOk(Query($"{{ shipper.id: \"{Uuid}\" }}"));
        var compare = Assert.IsType<CondCompare>(model.FindQuery("shop", "Probe")!.Where);
        Assert.Equal(Uuid, compare.Value);
        var own = BuildOk(Query($"{{ id: \"{Uuid}\" }}", "Shipper"));
        Assert.Equal(Uuid, Assert.IsType<CondCompare>(own.FindQuery("shop", "Probe")!.Where).Value);
    }

    [Fact]
    public void A_list_of_uuid_literals_is_accepted()
    {
        var model = BuildOk(Query($"{{ shipper.id: [\"{Uuid}\", \"00000000-0000-0000-0000-000000000000\"] }}"));
        var compare = Assert.IsType<CondCompare>(model.FindQuery("shop", "Probe")!.Where);
        Assert.Equal(CondOp.In, compare.Op);
    }

    [Theory]
    [InlineData("{ shipper.id: 7 }")]
    [InlineData("{ shipper.id: \"7\" }")]
    [InlineData("{ shipper.id: \"3F2504E0-4F89-41D3-9A0C-0305E82C3301\" }")]
    [InlineData("{ shipper.id: \"{3f2504e0-4f89-41d3-9a0c-0305e82c3301}\" }")]
    public void An_integer_or_malformed_literal_on_a_uuid_reference_is_KARU322(string where)
    {
        var found = Assert.Single(Errors(Query(where)));
        Assert.Equal("KARU322", found.Code);
        Assert.Contains("a uuid in lowercase", found.Message);
    }

    [Fact]
    public void A_string_literal_on_a_string_key_is_accepted_and_an_integer_is_not()
    {
        var model = BuildOk(Query("{ territory.id: \"EU/WEST,2\" }"));
        Assert.Equal("EU/WEST,2", Assert.IsType<CondCompare>(model.FindQuery("shop", "Probe")!.Where).Value);
        var found = Assert.Single(Errors(Query("{ territory.id: 7 }")));
        Assert.Equal("KARU322", found.Code);
        Assert.Single(Errors(Query("{ territory.id: \"\" }")));
    }

    [Fact]
    public void An_integer_literal_on_an_integer_reference_still_works_and_a_uuid_does_not()
    {
        var model = BuildOk(Query("{ plain.id: 7 }"));
        Assert.Equal(7L, Assert.IsType<CondCompare>(model.FindQuery("shop", "Probe")!.Where).Value);
        var found = Assert.Single(Errors(Query($"{{ plain.id: \"{Uuid}\" }}")));
        Assert.Equal("KARU322", found.Code);
    }

    [Fact]
    public void A_condition_on_the_uuid_reference_itself_still_takes_isNull_only()
    {
        var found = Assert.Single(Errors(Query($"{{ shipper: \"{Uuid}\" }}")));
        Assert.Equal("KARU322", found.Code);
        Assert.Contains("can only use op: isNull", found.Message);
    }

    // ---- the docs (task 4.3): every YAML example of the Ids sections loads, and the quoted messages are the implemented ones ----

    static string RepoFile(params string[] parts) =>
        Path.GetFullPath(Path.Combine([TestPaths.Schemas, "..", .. parts]));

    static string Section(string markdown, string heading)
    {
        var start = markdown.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(start >= 0, heading);
        var end = markdown.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
        return markdown[start..(end < 0 ? markdown.Length : end)];
    }

    static List<string> YamlBlocks(string markdown) =>
        System.Text.RegularExpressions.Regex.Matches(markdown, "```yaml\n(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public void The_YAML_examples_of_the_Ids_section_load()
    {
        var blocks = YamlBlocks(Section(File.ReadAllText(RepoFile("docs", "guide", "build", "entities-and-fields.md")), "## Ids"));
        Assert.Equal(2, blocks.Count);
        foreach (var block in blocks)
        {
            var model = BuildOk(block);
            Assert.NotEmpty(model.Entities);
        }
    }

    [Fact]
    public void The_YAML_examples_of_the_storage_key_docs_load_together()
    {
        var blocks = YamlBlocks(File.ReadAllText(RepoFile("docs", "guide", "reference", "model-files.md")));
        var app = Assert.Single(blocks, b => b.StartsWith("# features/sales/sales.app.yaml", StringComparison.Ordinal));
        var storage = Assert.Single(blocks, b => b.Contains("TerritoryCode", StringComparison.Ordinal));
        var model = WithFolder(app, storage, root =>
        {
            var result = MetamodelBuilder.Build(root);
            Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
            return result.Model!;
        }, "sales", "default: { dialect: sqlite, file: data/sales.db }\npostgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION, platformSchema: karu_platform }\n");
        var territory = model.FindEntity("Sales.Territory")!;
        var shipper = model.FindEntity("Sales.Shipper")!;
        Assert.Equal((KeyType.String, true, KeyGeneration.None), (territory.Key.Type, territory.Key.Assigned, territory.Key.Generation));
        Assert.Equal((KeyType.Uuid, false, KeyGeneration.Default), (shipper.Key.Type, shipper.Key.Assigned, shipper.Key.Generation));
    }

    [Fact]
    public void The_messages_quoted_in_the_docs_are_the_implemented_ones()
    {
        var ids = File.ReadAllText(RepoFile("docs", "guide", "build", "entities-and-fields.md"));
        var files = File.ReadAllText(RepoFile("docs", "guide", "reference", "model-files.md"));
        foreach (var message in new[]
        {
            "A string id needs max, for example id: { type: string, assigned: true, max: 20 }.",
            "A string id must be assigned: add assigned: true.",
            "max applies only to a string id.",
            "Child entities cannot have assigned ids yet.",
        })
            Assert.Contains(message, ids);
        foreach (var message in new[]
        {
            "generate: none means the application assigns the key; declare id: { type: <t>, assigned: true } on <Entity>.",
            "A uuid key is generated by a database default; use generate: default.",
            "<Entity>'s id is assigned in the application model; use generate: none or leave generate out.",
        })
            Assert.Contains(message, files);
    }
}
