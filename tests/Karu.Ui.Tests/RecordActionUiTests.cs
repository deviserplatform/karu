using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;
using Xunit.Abstractions;

namespace Karu.Ui.Tests;

/// <summary>The pilot catalogue with roles, permissions and the Product lifecycle (design D13), built in code, plus an
/// optional orders feature with input and an explicit delete command.</summary>
internal static class Pilot
{
    public const string C = "catalogue";
    public const string O = "orders";
    public static readonly string[] Roles = ["Sales", "Warehouse", "Support", "Manager", "Finance", "Admin"];
    private static readonly string[] Select = ["sku", "name", "brand.name", "category.name", "price", "status"];

    public static FieldDef F(string feature, string owner, string name, FieldType t, bool req = false,
        decimal? min = null, decimal? max = null, string[]? values = null, string? target = null, bool readOnly = false,
        string? defaultValue = null)
    {
        var labels = values?.Select(v => Label.ForEnumValue(feature, owner, name, v)).ToArray();
        var refTarget = target == null ? null : new ReferenceTarget($"{Naming.PascalCase(feature)}.{target}", Naming.Table(feature, target));
        return new FieldDef(name, t, t == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField(feature, owner, name), required: req, min: min, max: max, enumValues: values,
            enumLabels: labels, readOnly: readOnly, target: refTarget, defaultValue: defaultValue);
    }

    private static EntityPermissions P(string[]? read = null, string[]? create = null, string[]? update = null, string[]? delete = null) =>
        new(read ?? [], create ?? [], update ?? [], delete ?? []);

    public static Caller Caller(params string[] roles) => new("someone.dev", roles.ToHashSet());

    /// <param name="roles">False: the same model without <c>roles</c> (access checks off).</param>
    /// <param name="orders">Adds the orders feature (no permissions entries: closed when roles are on).</param>
    public static AppModel Model(bool roles = true, bool orders = false)
    {
        var product = new EntityDef(C, "Product",
        [
            F(C, "Product", "sku", FieldType.String, req: true, max: 32),
            F(C, "Product", "name", FieldType.String, req: true, max: 200),
            F(C, "Product", "brand", FieldType.Ref, req: true, target: "Brand"),
            F(C, "Product", "category", FieldType.Ref, req: true, target: "Category"),
            F(C, "Product", "price", FieldType.Decimal, req: true, min: 0m),
            F(C, "Product", "warrantyMonths", FieldType.Int, req: true, min: 0, max: 120),
            F(C, "Product", "status", FieldType.Enum, req: true, values: ["Draft", "Active", "Discontinued"], readOnly: true, defaultValue: "Draft"),
        ])
        {
            StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
            ReadonlyWhen = new CondCompare("status", CondOp.Eq, "Discontinued"),
            Permissions = P(read: ["Sales", "Warehouse", "Support", "Manager"], create: ["Manager"], update: ["Manager"], delete: ["Admin"]),
        };
        var brand = new EntityDef(C, "Brand", [F(C, "Brand", "name", FieldType.String, req: true, max: 100)])
        {
            Permissions = P(read: ["Sales", "Manager"], create: ["Manager"], update: ["Manager"], delete: ["Admin"]),
        };
        var category = new EntityDef(C, "Category",
        [
            F(C, "Category", "name", FieldType.String, req: true, max: 100),
            F(C, "Category", "parent", FieldType.Ref, target: "Category"),
        ])
        {
            Permissions = P(read: ["Sales", "Manager"], create: ["Manager"], update: ["Manager"], delete: ["Admin"]),
        };
        var all = new QueryDef("AllProducts", C, "Catalogue.Product", Select, null, [new OrderDef("name")]);
        var commands = new List<CommandDef>
        {
            new("PublishProduct", C, "Catalogue.Product", CommandKind.Custom, new TransitionDef("status", ["Draft"], "Active"), null, [], [], ["Manager"]),
            new("DiscontinueProduct", C, "Catalogue.Product", CommandKind.Custom, new TransitionDef("status", ["Active"], "Discontinued"), null, [], [], ["Manager"]),
        };
        var features = new List<FeatureDef> { new(C, "Catalogue", [product, brand, category], [all]) { Commands = commands } };
        if (orders) features.Add(Orders());
        var model = new AppModel("backoffice", "Backoffice", features, new DataSourceDef("main", "sqlite", "backoffice.db"));
        return roles ? model with { Roles = Roles } : model;
    }

    /// <summary>Order with a lifecycle, CancelOrder with a required reason, DeleteOrder (kind: delete) and an explicit
    /// update. Order is open to Sales; CancelOrder to Sales.</summary>
    private static FeatureDef Orders()
    {
        var order = new EntityDef(O, "Order",
        [
            F(O, "Order", "number", FieldType.String, req: true, max: 20),
            F(O, "Order", "status", FieldType.Enum, req: true, values: ["Draft", "Submitted", "Cancelled"], readOnly: true, defaultValue: "Draft"),
            F(O, "Order", "cancelReason", FieldType.String, max: 200),
        ])
        {
            StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Submitted", "Cancelled"]), new StateMoves("Submitted", ["Cancelled"])])],
            Permissions = P(read: ["Sales"], create: ["Sales"], update: ["Sales"], delete: ["Sales"]),
        };
        var reason = new FieldDef("reason", FieldType.String, Naming.Column("reason"), Label.ForField(O, "CancelOrder", "reason"), required: true, max: 200);
        var commands = new List<CommandDef>
        {
            new("SubmitOrder", O, "Orders.Order", CommandKind.Custom, new TransitionDef("status", ["Draft"], "Submitted"), null, [], [], ["Sales"]),
            new("CancelOrder", O, "Orders.Order", CommandKind.Custom, new TransitionDef("status", ["Draft", "Submitted"], "Cancelled"), null,
                [reason], [new SetDef("cancelReason", SetToken.Input("reason"))], ["Sales"]),
            new("DeleteOrder", O, "Orders.Order", CommandKind.Delete, null, new CondCompare("status", CondOp.Eq, "Draft"), [], [], []),
            new("EditOrder", O, "Orders.Order", CommandKind.Update, null, null, [], [], []),
        };
        return new FeatureDef(O, "Orders", [order]) { Commands = commands };
    }

    public static PageDef ProductList() => new("ProductList", C, PageTemplate.List,
        new GridDef("Catalogue.AllProducts", Select, ["sku", "name", "brand", "category", "status"]), null);

    public static PageDef ProductDetail() => new("ProductDetail", C, PageTemplate.Detail, null,
        new FormDef("Catalogue.Product",
        [
            new SectionDef("Identity", ["sku", "name", "brand", "category"]),
            new SectionDef("Pricing and warranty", ["price", "warrantyMonths"]),
        ]));

    /// <summary>The sample catalogue UI file with the action hints of design D13; orders hints when given.</summary>
    public static UiOverrides Ui(IReadOnlyList<ActionHintDef>? orderHints = null, IReadOnlyList<NavGroupDef>? navigation = null)
    {
        var catalogue = new FeatureUi(C, [ProductList(), ProductDetail()],
            navigation ?? [new NavGroupDef("Catalogue", [new(C, "ProductList"), new(C, "BrandList"), new(C, "CategoryList")])])
        {
            Actions = [new ActionHintDef("PublishProduct", "primary", false, false), new ActionHintDef("DiscontinueProduct", "danger", true, false)],
        };
        var features = new List<FeatureUi> { catalogue };
        if (orderHints != null) features.Add(new FeatureUi(O, [], null) { Actions = orderHints });
        return new UiOverrides(features);
    }

    public static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    public static JsonObject JsonPage(UiMetadata m, string name) =>
        JsonNode.Parse(m.ToJson())!["pages"]!.AsArray().Single(p => (string?)p!["name"] == name)!.AsObject();
}

/// <summary>Record actions, read-only state fields, <c>stateField</c> and create pages without state fields (design D10,
/// ui-metadata "Record actions in metadata", "State fields in metadata", "Form page content").</summary>
public class RecordActionUiTests(ITestOutputHelper output)
{
    private static UiMetadata For(params string[] roles) => EffectiveUi.Compute(Pilot.Model(), Pilot.Ui(), Pilot.Caller(roles));

    [Fact]
    public void Manager_actions_on_products()
    {
        var m = For("Manager", "Sales");
        var detail = Pilot.Page(m, "ProductDetail");
        Assert.Equal(["update", "PublishProduct", "DiscontinueProduct"], detail.RecordActions!.Select(a => a.Name));
        var publish = detail.RecordActions!.Single(a => a.Name == "PublishProduct");
        Assert.Equal((new UiLabel("catalogue.commands.PublishProduct", "Publish product"), "primary", (bool?)null),
            (publish.Label, publish.Intent, publish.Confirm));
        var discontinue = detail.RecordActions!.Single(a => a.Name == "DiscontinueProduct");
        Assert.Equal(("danger", (bool?)true, (bool?)null), (discontinue.Intent, discontinue.Confirm, discontinue.Hidden));
        Assert.Equal(Json(detail.RecordActions), Json(Pilot.Page(m, "ProductList").RecordActions));

        var json = Pilot.JsonPage(m, "ProductDetail");
        output.WriteLine($"ProductList: {Pilot.JsonPage(m, "ProductList").ToJsonString()}");
        output.WriteLine($"ProductDetail: {json.ToJsonString()}");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            [{"name":"update","label":{"key":"karu.actions.update","text":"Edit"}},
             {"name":"PublishProduct","label":{"key":"catalogue.commands.PublishProduct","text":"Publish product"},"intent":"primary"},
             {"name":"DiscontinueProduct","label":{"key":"catalogue.commands.DiscontinueProduct","text":"Discontinue product"},"intent":"danger","confirm":true}]
            """), json["recordActions"]), json["recordActions"]!.ToJsonString());
    }

    [Fact]
    public void Every_role_gets_actions_in_actions_order()
    {
        var detail = Pilot.Page(For(Pilot.Roles), "ProductDetail");
        Assert.Equal(["update", "delete", "PublishProduct", "DiscontinueProduct"], detail.RecordActions!.Select(a => a.Name));
        var delete = detail.RecordActions![1];
        Assert.Equal(("danger", (bool?)true), (delete.Intent, delete.Confirm));
        Assert.Equal(Json(detail.RecordActions),
            Json(Pilot.Page(EffectiveUi.Compute(Pilot.Model(), Pilot.Ui()), "ProductDetail").RecordActions));
    }

    [Fact]
    public void Caller_without_actions_gets_no_record_actions_key()
    {
        var m = For("Warehouse");
        Assert.Null(Pilot.Page(m, "ProductDetail").RecordActions);
        Assert.False(Pilot.JsonPage(m, "ProductDetail").ContainsKey("recordActions"));
        Assert.False(Pilot.JsonPage(m, "ProductList").ContainsKey("recordActions"));
    }

    [Fact]
    public void Input_fields()
    {
        var m = EffectiveUi.Compute(Pilot.Model(orders: true), Pilot.Ui(orderHints: []), Pilot.Caller("Sales"));
        var cancel = Pilot.Page(m, "OrderDetail").RecordActions!.Single(a => a.Name == "CancelOrder");
        var reason = Assert.Single(cancel.Input!);
        Assert.Equal(("reason", "string", (bool?)true, (int?)200), (reason.Field, reason.Type, reason.Required, reason.MaxLength));
        Assert.Equal("orders.CancelOrder.reason", reason.Label.Key);
        Assert.Null(reason.ReadOnly);
        Assert.Equal(new UiLabel("orders.commands.CancelOrder", "Cancel order"), cancel.Label);
        Assert.Null(Pilot.Page(m, "OrderDetail").RecordActions!.Single(a => a.Name == "SubmitOrder").Input);
        Assert.False(Pilot.JsonPage(m, "OrderDetail")["recordActions"]!.AsArray().Single(a => (string?)a!["name"] == "SubmitOrder")!
            .AsObject().ContainsKey("input"));
    }

    [Fact]
    public void Hints_of_kind_commands_apply_to_their_standard_action()
    {
        var hints = new[]
        {
            new ActionHintDef("DeleteOrder", "neutral", false, true),
            new ActionHintDef("EditOrder", "primary", true, false),
            new ActionHintDef("SubmitOrder", null, false, true),
        };
        var m = EffectiveUi.Compute(Pilot.Model(orders: true), Pilot.Ui(orderHints: hints), Pilot.Caller("Sales"));
        var actions = Pilot.Page(m, "OrderList").RecordActions!;
        Assert.Equal(["update", "delete", "SubmitOrder", "CancelOrder"], actions.Select(a => a.Name));
        Assert.DoesNotContain(actions, a => a.Name is "DeleteOrder" or "EditOrder");
        Assert.Equal(("primary", (bool?)true, (bool?)null, "Edit"), (actions[0].Intent, actions[0].Confirm, actions[0].Hidden, actions[0].Label.Text));
        // A delete is always confirmed; the hint's intent and hidden apply.
        Assert.Equal(("neutral", (bool?)true, (bool?)true, "karu.actions.delete"), (actions[1].Intent, actions[1].Confirm, actions[1].Hidden, actions[1].Label.Key));
        Assert.Equal(((string?)null, (bool?)null, (bool?)true), (actions[2].Intent, actions[2].Confirm, actions[2].Hidden));
    }

    [Fact]
    public void Labels_of_standard_actions()
    {
        var actions = Pilot.Page(For("Manager", "Admin"), "BrandDetail").RecordActions!;
        Assert.Equal([("update", "karu.actions.update", "Edit"), ("delete", "karu.actions.delete", "Delete")],
            actions.Select(a => (a.Name, a.Label.Key, a.Label.Text)));
    }

    [Fact]
    public void Product_status()
    {
        var detail = Pilot.Page(For("Manager"), "ProductDetail");
        var status = detail.Fields!.Single(f => f.Field == "status");
        Assert.True(status.ReadOnly);
        Assert.All(detail.Fields!.Where(f => f.Field != "status"), f => Assert.Null(f.ReadOnly));
        Assert.Equal("status", detail.StateField!.Field);
        Assert.Equal(["Draft", "Active", "Discontinued"], detail.StateField.Values.Select(v => v.Value));
        Assert.Equal("catalogue.Product.status.Draft", detail.StateField.Values[0].Label.Key);
        Assert.Equal(Json(status.Values), Json(detail.StateField.Values));
        var json = Pilot.JsonPage(For("Manager"), "ProductDetail");
        Assert.Equal(true, (bool?)json["fields"]!.AsArray().Single(f => (string?)f!["field"] == "status")!["readOnly"]);
        Assert.Equal("status", (string?)json["stateField"]!["field"]);
        // Columns and list pages carry neither.
        var list = Pilot.Page(For("Manager"), "ProductList");
        Assert.Null(list.StateField);
        Assert.All(list.Columns!, c => Assert.Null(c.ReadOnly));
    }

    [Fact]
    public void Entity_without_a_state_machine()
    {
        var m = For("Manager");
        var detail = Pilot.Page(m, "BrandDetail");
        Assert.Null(detail.StateField);
        Assert.All(detail.Fields!, f => Assert.Null(f.ReadOnly));
        var json = Pilot.JsonPage(m, "BrandDetail");
        Assert.False(json.ContainsKey("stateField"));
        Assert.DoesNotContain(json["fields"]!.AsArray(), f => f!.AsObject().ContainsKey("readOnly"));
    }

    [Fact]
    public void Product_form_fields()
    {
        var create = Pilot.Page(For("Manager"), "ProductCreate");
        var sku = create.Fields!.Single(f => f.Field == "sku");
        Assert.Equal(((bool?)true, (int?)32), (sku.Required, sku.MaxLength));
        var price = create.Fields!.Single(f => f.Field == "price");
        Assert.Equal(("decimal", (object?)"0", (int?)2), (price.Type, price.Min, price.Scale));
        var category = create.Fields!.Single(f => f.Field == "category");
        Assert.Equal(("ref", (bool?)true, "/api/lookup/catalogue/Category"), (category.Type, category.Required, category.Lookup));
        Assert.DoesNotContain(create.Fields!, f => f.Field == "status");
        Assert.All(create.Fields!, f => Assert.Null(f.ReadOnly));
        Assert.Null(create.RecordActions);
        Assert.Null(create.StateField);
    }

    [Fact]
    public void Product_detail_sections()
    {
        var m = For("Manager");
        var detail = Pilot.Page(m, "ProductDetail");
        Assert.Equal([("Identity", "sku,name,brand,category"), ("Pricing and warranty", "price,warrantyMonths"), (null, "status")],
            detail.Sections!.Select(s => (s.Title?.Text, string.Join(",", s.Fields))));
        var create = Pilot.Page(m, "ProductCreate");
        Assert.Equal([("Identity", "sku,name,brand,category"), ("Pricing and warranty", "price,warrantyMonths")],
            create.Sections!.Select(s => (s.Title?.Text, string.Join(",", s.Fields))));
        Assert.Equal(create.Sections!.SelectMany(s => s.Fields), create.Fields!.Select(f => f.Field));
    }

    [Fact]
    public void Create_keeps_the_untitled_section_when_it_holds_other_fields()
    {
        var m = EffectiveUi.Compute(Pilot.Model(), UiOverrides.Empty, Pilot.Caller("Manager"));
        var create = Assert.Single(Pilot.Page(m, "ProductCreate").Sections!);
        Assert.Null(create.Title);
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths"], create.Fields);
        Assert.Equal("status", Pilot.Page(m, "ProductDetail").Sections!.Single().Fields[^1]);
    }

    [Fact]
    public void Default_single_section()
    {
        var create = Pilot.Page(For("Manager"), "BrandCreate");
        var section = Assert.Single(create.Sections!);
        Assert.Null(section.Title);
        Assert.Equal(["name"], section.Fields);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"fields":["name"],"layout":"grid"}]"""), Pilot.JsonPage(For("Manager"), "BrandCreate")["sections"]));
    }

    [Fact]
    public void Without_roles_every_action_is_listed()
    {
        var m = EffectiveUi.Compute(Pilot.Model(roles: false), Pilot.Ui(), Pilot.Caller());
        Assert.Equal(["update", "delete", "PublishProduct", "DiscontinueProduct"], Pilot.Page(m, "ProductList").RecordActions!.Select(a => a.Name));
        Assert.Equal(EffectiveUi.Compute(Pilot.Model(roles: false), Pilot.Ui()).ToJson(), m.ToJson());
    }

    private static string Json(object? value) => System.Text.Json.JsonSerializer.Serialize(value, UiMetadata.JsonOptions);

    /// <summary>add-collection-commands "Change item input": a collection command's derived input (the key, the child's
    /// fields with their constraints, then the optional new key) reaches the action metadata and the effective UI JSON
    /// (what <c>karu ui</c> prints) like declared input.</summary>
    [Fact]
    public void Change_item_input()
    {
        const string catalogue = """
            entities:
              Product:
                fields:
                  name: string
            """;
        const string sales = """
            types:
              Quantity: { type: int, min: 1, max: 1000000 }
            entities:
              Cart:
                aggregate: true
                fields:
                  note: string?
                children:
                  lines: { entity: CartLine, key: product }
              CartLine:
                fields:
                  product: Catalogue.Product
                  quantity: Quantity
            commands:
              ChangeItem:
                on: Cart
                collection: { name: lines, action: change, merge: { quantity: sum } }
            """;
        var root = Path.Combine(Path.GetTempPath(), "karu-collection-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "infra"));
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [catalogue, sales]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            foreach (var (name, text) in new[] { ("catalogue", catalogue), ("sales", sales) })
            {
                Directory.CreateDirectory(Path.Combine(root, "features", name));
                File.WriteAllText(Path.Combine(root, "features", name, name + ".app.yaml"), text);
            }
            var build = Karu.Model.MetamodelBuilder.Build(root);
            Assert.True(build.Model != null, string.Join("\n", build.Diagnostics));
            var m = EffectiveUi.Compute(build.Model!, build.Ui);

            var change = Pilot.Page(m, "CartDetail").RecordActions!.Single(a => a.Name == "ChangeItem");
            Assert.Equal(["product", "quantity", "newProduct"], change.Input!.Select(f => f.Field));
            var (product, quantity, newProduct) = (change.Input![0], change.Input[1], change.Input[2]);
            Assert.Equal(("ref", (bool?)true, "sales.CartLine.product"), (product.Type, product.Required, product.Label.Key));
            Assert.Equal(("int", (bool?)true, (object?)1L, (object?)1000000L, "sales.CartLine.quantity"),
                (quantity.Type, quantity.Required, (object?)quantity.Min, (object?)quantity.Max, quantity.Label.Key));
            Assert.Equal(("ref", (bool?)null, "New product"), (newProduct.Type, newProduct.Required, newProduct.Label.Text));
            Assert.Equal(product.Lookup, newProduct.Lookup);
            Assert.NotNull(product.Lookup);

            var json = Pilot.JsonPage(m, "CartDetail")["recordActions"]!.AsArray().Single(a => (string?)a!["name"] == "ChangeItem")!["input"]!.AsArray();
            output.WriteLine(json.ToJsonString());
            Assert.Equal(["product", "quantity", "newProduct"], json.Select(f => (string?)f!["field"]));
            Assert.True((bool)json[0]!["required"]!);
            Assert.Equal(1, (int)json[1]!["min"]!);
            Assert.False(json[2]!.AsObject().ContainsKey("required"));
        }
        finally { Directory.Delete(root, true); }
    }
}
