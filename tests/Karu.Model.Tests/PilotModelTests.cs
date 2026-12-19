using System.Runtime.CompilerServices;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Model.Tests;

public class PilotModelTests
{
    static string Here([CallerFilePath] string p = "") => Path.GetDirectoryName(p)!;
    static readonly string Pilot = Path.GetFullPath(Path.Combine(Here(), "..", "..", "samples", "backoffice"));

    [Fact]
    public void Pilot_model_loads_with_no_diagnostics()
    {
        Assert.Empty(ModelLoader.Load(Pilot).Diagnostics);
    }

    [Fact]
    public void Pilot_selects_the_backoffice_theme_and_navigation_only_customers_icons()
    {
        var loaded = ModelLoader.Load(Pilot);
        Assert.Empty(loaded.Diagnostics);
        Assert.NotNull(loaded.Theme);
        Assert.Equal(("backoffice", "themes/backoffice/theme.css"), (loaded.Theme.Name, loaded.Theme.RelativePath));
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        Assert.Equal(["catalogue", "customers"], build.Ui.Features.Select(f => f.Feature));
        Assert.Equal("package", Assert.Single(build.Ui.For("catalogue").Navigation!).Icon);
        var customers = build.Ui.For("customers");
        Assert.Empty(customers.Pages);
        var group = Assert.Single(customers.Navigation!);
        Assert.Equal(("Customers", "users"), (group.Label, group.Icon));
        Assert.Equal(new NavItemDef("customers", "CustomerList"), Assert.Single(group.Items));
    }

    // notifications "Sample rule loads"
    [Fact]
    public void Pilot_holds_the_ProductAwaitsApproval_rule()
    {
        var result = MetamodelBuilder.Build(Pilot);
        Assert.Empty(result.Diagnostics);
        var rule = Assert.Single(result.Model!.Notifications, n => n.Name == "ProductAwaitsApproval");
        Assert.Equal(("Catalogue.ProductAwaitsApproval", "catalogue"), (rule.QualifiedName, rule.Feature));
        Assert.Equal((NotificationTriggerKind.Approval, "Catalogue.ProductApproval", ApprovalNotificationEvent.Requested, (string?)null),
            (rule.Trigger.Kind, rule.Trigger.Source, rule.Trigger.ApprovalEvent, rule.Trigger.Step));
        Assert.Equal((NotificationRecipientKind.Approvers, (string?)null), (rule.To.Kind, rule.To.Role));
        Assert.Equal(("catalogue.notifications.productAwaitsApproval", "Product {sku} ({name}) awaits your approval"),
            (rule.Message.Key, rule.Message.Text));
        Assert.Equal(["sku", "name"], rule.Placeholders);
        Assert.Same(rule, Assert.Single(result.Model.NotificationsOnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Requested)));
    }

    // notification-channels "Sample binding": both channels and the defaults in file order
    [Fact]
    public void Pilot_binds_the_in_app_and_log_channels_and_defaults_to_both()
    {
        var result = MetamodelBuilder.Build(Pilot);
        Assert.Empty(result.Diagnostics);
        Assert.Equal([("inApp", "InAppChannel"), ("log", "LogChannel")], result.Notifications.Channels.Select(c => (c.Name, c.Adapter)));
        Assert.Equal(["inApp", "log"], result.Notifications.Defaults);
    }

    [Fact]
    public void Pilot_metamodel_has_Catalogue_Product_as_specified()
    {
        var result = MetamodelBuilder.Build(Pilot);
        Assert.Empty(result.Diagnostics);
        var app = result.Model!;
        Assert.Equal("backoffice", app.Name);
        Assert.Equal("Back office", app.Label);
        Assert.Equal(new DataSourceDef("default", "sqlite", "data/backoffice.db"), app.DataSource);
        Assert.Equal(
            [new DataSourceDef("default", "sqlite", "data/backoffice.db"), new DataSourceDef("postgres", "postgresql", null, "KARU_POSTGRES_CONNECTION"),
             new DataSourceDef("sqlserver", "sqlserver", null, "KARU_SQLSERVER_CONNECTION", ReadOnlyConnectionEnv: "KARU_SQLSERVER_READ")],
            app.DataSources);

        Assert.Equal(["Catalogue.Product", "Catalogue.Brand", "Catalogue.Category", "Catalogue.PriceChange",
            "Customers.Customer", "Customers.CustomerAddress"], app.Entities.Select(e => e.QualifiedName));
        var product = app.Entities.First();
        Assert.Equal("Catalogue.Product", product.QualifiedName);
        Assert.Equal(["catalogue", "customers"], app.Features.Select(f => f.Name));
        Assert.Equal("catalogue_product", product.Table);
        Assert.Equal(["id", "deletedAt", "sku", "name", "brand", "category", "price", "warrantyMonths", "status", "premium"], product.Fields.Select(f => f.Name));
        Assert.Equal(["sku", "name", "brand", "category", "price", "warrantyMonths", "status", "premium"], product.DeclaredFields.Select(f => f.Name));

        var id = product.Fields[0];
        Assert.Equal(FieldType.Id, id.Type);
        Assert.True(id.ReadOnly);

        // soft-delete "Product fields": deletedAt second, datetime, not required, read-only, column deleted_at
        var deletedAt = product.Fields[1];
        Assert.Equal(("deletedAt", FieldType.DateTime, false, true, "deleted_at"),
            (deletedAt.Name, deletedAt.Type, deletedAt.Required, deletedAt.ReadOnly, deletedAt.Column));
        Assert.Same(product.DeletedAt, deletedAt);

        var price = product.Field("price")!;
        Assert.Equal((FieldType.Decimal, 12, 2, 0m), (price.Type, price.Precision, price.Scale, price.Min));
        var warranty = product.Field("warrantyMonths")!;
        Assert.Equal("warranty_months", warranty.Column);
        Assert.Equal(new Label("catalogue.Product.warrantyMonths", "Warranty months"), warranty.Label);
        Assert.Equal(120m, warranty.Max);

        var status = product.Field("status")!;
        Assert.Equal((FieldType.Enum, true), (status.Type, status.Required));
        Assert.Equal(["Draft", "Active", "Discontinued"], status.EnumValues);
        Assert.Equal("catalogue.Product.status.Draft", status.EnumLabels[0].Key);
    }

    // aggregates / value-objects "Sample customers group" (add-children-and-value-objects D12)
    [Fact]
    public void Pilot_customers_feature_is_a_verbatim_d12_aggregate()
    {
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        var app = build.Model!;
        var feature = app.Features.Single(f => f.Name == "customers");
        Assert.Equal(["Address"], feature.ValueObjects.Select(v => v.Name));
        Assert.Equal(["line1", "line2", "city", "postalCode", "country"], feature.ValueObjects[0].Fields.Select(f => f.Name));
        // add-connector-ports D14: the one contract is the VerifyTaxNumber handler, which uses the TaxRegistry port.
        var check = Assert.Single(feature.Contracts);
        Assert.Equal(("Customers.CheckTaxNumber", ContractKind.CommandHandler, "Customers.Customer"), (check.QualifiedName, check.Kind, check.Input));
        Assert.Equal(["Customers.TaxRegistry"], check.Uses);

        var customer = app.Entities.Single(e => e.QualifiedName == "Customers.Customer");
        Assert.True(customer.IsAggregate);
        var addresses = Assert.Single(customer.Children);
        Assert.Equal(("addresses", "Customers.CustomerAddress", new CondCompare("status", CondOp.Eq, "Blocked")),
            (addresses.Name, addresses.Entity, addresses.ReadonlyWhen));
        Assert.Equal(FieldType.Value, customer.Field("billing")!.Type);
        Assert.Equal(["BlockCustomer", "UnblockCustomer", "VerifyTaxNumber"], feature.Commands.Select(c => c.Name));
        Assert.Equal(["Admin"], customer.Permissions.Delete);

        var address = app.Entities.Single(e => e.QualifiedName == "Customers.CustomerAddress");
        Assert.True(address.IsChild);
        Assert.Equal(new OwnerDef("Customers.Customer", "addresses"), address.Owner);
        Assert.Equal(["label", "address", "preferred"], address.DeclaredFields.Select(f => f.Name));
    }

    // metamodel "Pilot contracts built" (add-extension-sdk D14, add-handlers-and-events D10)
    [Fact]
    public void Pilot_contracts_are_built()
    {
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        var app = build.Model!;
        var feature = app.Features.Single(f => f.Name == "catalogue");
        Assert.Equal(["Catalogue.IsPremium", "Catalogue.PremiumNeedsWarranty", "Catalogue.ApplyPriceChange", "Catalogue.RecordPriceChange",
            "Catalogue.RecordRejection", "Catalogue.ProductsForRole", "Catalogue.RecalculatePremium"], feature.Contracts.Select(c => c.QualifiedName));
        Assert.Equal([ContractKind.Calculation, ContractKind.Rule, ContractKind.CommandHandler, ContractKind.EventHandler, ContractKind.CommandHandler,
            ContractKind.RowFilter, ContractKind.CommandHandler],
            feature.Contracts.Select(c => c.Kind));
        var handler = app.FindContract("Catalogue.ApplyPriceChange")!;
        Assert.Equal(("Catalogue.Product", (FieldType?)null, (string?)null), (handler.Input, handler.Output, handler.Event));
        var subscriber = app.FindContract("Catalogue.RecordPriceChange")!;
        Assert.Equal((false, "Catalogue.ProductRepriced"), (subscriber.HasInput, subscriber.Event));
        var isPremium = app.FindContract("Catalogue.IsPremium")!;
        Assert.Equal((ContractKind.Calculation, "Catalogue.Product", (FieldType?)FieldType.Bool), (isPremium.Kind, isPremium.Input, isPremium.Output));
        Assert.Empty(isPremium.Reads);
        var rule = app.FindContract("Catalogue.PremiumNeedsWarranty")!;
        Assert.Equal((ContractKind.Rule, "Catalogue.Product", (FieldType?)null), (rule.Kind, rule.Input, rule.Output));

        var product = app.Entities.Single(e => e.QualifiedName == "Catalogue.Product");
        var premium = product.Field("premium")!;
        Assert.Equal((FieldType.Bool, "Catalogue.IsPremium", true, false), (premium.Type, premium.Computed, premium.Stored, premium.Required));
        Assert.Equal("premium", premium.Column);
        Assert.Equal(["Catalogue.PremiumNeedsWarranty"], product.Rules);

        // add-conditions-audit-row-filter D14: the row filter and its entity
        var filter = app.FindContract("Catalogue.ProductsForRole")!;
        Assert.Equal((ContractKind.RowFilter, "Catalogue.Product", (FieldType?)null, (string?)null), (filter.Kind, filter.Input, filter.Output, filter.Event));
        Assert.Equal("Catalogue.Product", filter.FilteredEntity);
        Assert.Equal("Catalogue.ProductsForRole", product.RowFilter);
    }

    // field-conditions: the sample's two conditions
    [Fact]
    public void Pilot_field_conditions_are_built()
    {
        var app = MetamodelBuilder.Build(Pilot).Model!;
        var price = app.Entities.Single(e => e.QualifiedName == "Catalogue.Product").Field("price")!;
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), price.ReadonlyWhen);
        Assert.Null(price.RequiredWhen);
        var tax = app.Entities.Single(e => e.QualifiedName == "Customers.Customer").Field("taxNumber")!;
        Assert.Equal(new CondCompare("segment", CondOp.Eq, "Business"), tax.RequiredWhen);
        Assert.Equal((FieldType.String, 30, false), (tax.Type, tax.Max, tax.Required));
    }

    // model-loading "Pilot model loads": app.yaml, the catalogue app and UI files, datasources and identity, with no
    // errors and no warnings
    [Fact]
    public void Pilot_model_with_its_identity_file_loads_with_no_errors_and_no_warnings()
    {
        foreach (var file in new[] { "app.yaml", "features/catalogue/catalogue.app.yaml", "features/catalogue/catalogue.ui.yaml",
                     "infra/datasources.yaml", "infra/identity.yaml" })
            Assert.True(File.Exists(Path.Combine(Pilot, file)), file);
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        Assert.False(build.HasErrors);
    }

    // metamodel "Product lifecycle built"
    [Fact]
    public void Pilot_product_lifecycle_is_built()
    {
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        var app = build.Model!;
        var product = app.Entities.Single(e => e.QualifiedName == "Catalogue.Product");

        var machine = Assert.Single(product.StateMachines);
        Assert.Equal("status", machine.Field);
        Assert.Equal(["Draft: Active", "Active: Discontinued"],
            machine.Moves.Select(m => $"{m.From}: {string.Join(", ", m.To)}"));
        Assert.True(machine.Allows("Draft", "Active"));
        Assert.True(machine.Allows("Active", "Discontinued"));
        Assert.False(machine.Allows("Discontinued", "Active"));

        var status = product.Field("status")!;
        Assert.True(product.IsStateField(status));
        Assert.True(status.ReadOnly);
        Assert.Equal("Draft", status.Default);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Discontinued"), product.ReadonlyWhen);

        var feature = app.Features.Single(f => f.Name == "catalogue");
        Assert.Equal(["PublishProduct", "RejectPublication", "DiscontinueProduct", "RepriceProduct", "RefreshPremium"], feature.Commands.Select(c => c.Name));
        var publish = feature.Commands[0];
        Assert.Equal((CommandKind.Custom, "Catalogue.Product", "status", "Active"),
            (publish.Kind, publish.Entity, publish.Transition!.Field, publish.Transition.To));
        Assert.Equal(["Draft"], publish.Transition.From);
        Assert.Equal(["Active"], feature.Commands[2].Transition!.From);
        Assert.Equal("Discontinued", feature.Commands[2].Transition!.To);
        Assert.Same(publish, app.FindCommand("catalogue", "PublishProduct"));

        // approvals "Approval-gated publication sample" (add-approvals-engine D11): PublishProduct and the handler-only
        // RejectPublication (optional string reason, no business mutation) are [System]; ProductApproval starts on
        // entering Draft with one Manager any step, publishing on approval and binding the comment on rejection.
        Assert.True(publish.SystemOnly);
        var reject = feature.Commands[1];
        Assert.True(reject.SystemOnly);
        Assert.Null(reject.Transition);
        Assert.Equal("Catalogue.RecordRejection", reject.Handler);
        var approval = Assert.Single(app.Approvals);
        Assert.Equal(("Catalogue.ProductApproval", "Catalogue.Product", "Draft"), (approval.QualifiedName, approval.Entity, approval.TriggerState));
        Assert.Equal(new[] { "ManagerReview", "FinanceReview" }, approval.Steps.Select(s => s.Name));
        var step = approval.Steps[0];
        var finance = approval.Steps[1];
        Assert.Equal((ApprovalApproverKind.Role, "Finance", ApprovalRuleKind.Any), (finance.Approver.Kind, finance.Approver.Name, finance.Rule.Kind));
        Assert.Null(finance.When);
        Assert.Null(finance.Escalate);
        Assert.Equal("ManagerReview", step.Name);
        Assert.Equal((ApprovalApproverKind.Role, "Manager"), (step.Approver.Kind, step.Approver.Name));
        Assert.Equal(ApprovalRuleKind.Any, step.Rule.Kind);
        Assert.Null(step.When);
        Assert.Equal("Catalogue.PublishProduct", approval.OnApproved.Command);
        Assert.Empty(approval.OnApproved.Inputs);
        Assert.Equal("Catalogue.RejectPublication", approval.OnRejected.Command);
        var binding = Assert.Single(approval.OnRejected.Inputs);
        Assert.Equal(("reason", ApprovalInputSourceKind.Comment), (binding.Input, binding.Source.Kind));

        // access-control "Pilot roles" and the catalogue permissions (design D13: Brand and Category delete: [Admin])
        Assert.Equal(["Sales", "Warehouse", "Support", "Manager", "Finance", "Admin"], app.Roles);
        Assert.True(app.AccessChecks);
        Assert.Equal(["Sales", "Warehouse", "Support", "Manager", "Admin", "Finance"], product.Permissions.Read);
        Assert.Equal(["Manager"], product.Permissions.Create);
        Assert.Equal(["Manager"], product.Permissions.Update);
        Assert.Equal(["Admin"], product.Permissions.Delete);
        foreach (var name in new[] { "Brand", "Category" })
        {
            var p = app.Entities.Single(e => e.Name == name).Permissions;
            Assert.Equal(["Sales", "Manager"], p.Read);
            Assert.Equal(["Manager"], p.Create);
            Assert.Equal(["Manager"], p.Update);
            Assert.Equal(["Admin"], p.Delete);
        }
        // User-runnable commands are Manager-only; the two approval completions are [System] with no user role.
        Assert.All(feature.Commands.Where(c => !c.SystemOnly), c => Assert.Equal(["Manager"], c.Roles));
        Assert.Equal(["PublishProduct", "RejectPublication", "RefreshPremium"], feature.Commands.Where(c => c.SystemOnly).Select(c => c.Name));
        Assert.All(feature.Commands.Where(c => c.SystemOnly), c => Assert.Empty(c.Roles));
    }

    // metamodel "Pilot handler, event and subscriber built" (add-handlers-and-events D10)
    [Fact]
    public void Pilot_handler_event_and_subscriber_are_built()
    {
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        var app = build.Model!;
        var reprice = app.FindCommand("catalogue", "RepriceProduct")!;
        Assert.Equal((CommandKind.Custom, "Catalogue.Product", "Catalogue.ApplyPriceChange"), (reprice.Kind, reprice.Entity, reprice.Handler));
        Assert.Equal(["Catalogue.ProductRepriced"], reprice.Emits);
        Assert.Null(reprice.Transition);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), reprice.AvailableWhen);
        Assert.Equal(["Manager"], reprice.Roles);

        var repriced = app.FindEvent("Catalogue.ProductRepriced")!;
        Assert.Equal([("sku", FieldType.String), ("price", FieldType.Decimal), ("percent", FieldType.Decimal)],
            repriced.Fields.Select(f => (f.Name, f.Type)));
        var subscriber = Assert.Single(app.SubscribersOf("Catalogue.ProductRepriced"));
        Assert.Equal(("Catalogue.ProductRepriced", "Catalogue.RecordPriceChange", "catalogue"), (subscriber.Event, subscriber.Handler, subscriber.Feature));

        var priceChange = app.Entities.Single(e => e.QualifiedName == "Catalogue.PriceChange");
        Assert.Equal(["product", "price", "percent"], priceChange.DeclaredFields.Select(f => f.Name));
        Assert.Equal(["Manager"], priceChange.Permissions.Read);
        Assert.Empty(priceChange.Permissions.Create);
        Assert.Empty(priceChange.Permissions.Update);
        Assert.Empty(priceChange.Permissions.Delete);
    }

    // metamodel "Pilot dev users"
    [Fact]
    public void Pilot_dev_users_are_built_beside_the_application_model()
    {
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);
        var identity = build.Identity!;
        Assert.Equal(7, identity.DevUsers.Count);
        Assert.Equal(["sales.dev", "warehouse.dev", "support.dev", "manager.dev", "finance.dev", "admin.dev", "owner.dev"],
            identity.DevUsers.Select(u => u.Name));
        Assert.Equal(["Manager", "Sales"], identity.DevUsers.Single(u => u.Name == "manager.dev").Roles);
        Assert.Equal(["Admin", "Manager"], identity.DevUsers.Single(u => u.Name == "admin.dev").Roles);
        Assert.Equal(["Admin"], identity.DevUsers.Single(u => u.Name == "owner.dev").Roles);
        // add-oidc-sign-in D13: the provider sits beside the dev users
        var provider = identity.Provider!;
        Assert.Equal("Identity:Authority", provider.Authority.Name);
        Assert.Equal("Identity:ClientId", provider.ClientId.Name);
        Assert.Equal("KARU_OIDC_CLIENT_SECRET", provider.ClientSecret.Name);
        Assert.Null(provider.ClaimMapping);
    }

    [Fact]
    public void Pilot_reference_targets()
    {
        var app = MetamodelBuilder.Build(Pilot).Model!;
        var product = app.Entities.Single(e => e.Name == "Product");
        var brand = product.Field("brand")!;
        Assert.Equal((FieldType.Ref, true, "brand_id", "Catalogue.Brand", "catalogue_brand"),
            (brand.Type, brand.Required, brand.Column, brand.Target!.QualifiedName, brand.Target.Table));
        var category = product.Field("category")!;
        Assert.Equal((FieldType.Ref, true, "Catalogue.Category"), (category.Type, category.Required, category.Target!.QualifiedName));
        var parent = app.Entities.Single(e => e.Name == "Category").Field("parent")!;
        Assert.Equal((FieldType.Ref, false, "Catalogue.Category"), (parent.Type, parent.Required, parent.Target!.QualifiedName));
        Assert.Equal("name", app.Entities.Single(e => e.Name == "Brand").DisplayField.Name);
    }

    [Fact]
    public void Pilot_queries()
    {
        var app = MetamodelBuilder.Build(Pilot).Model!;
        var feature = app.Features.Single(f => f.Name == "catalogue");
        Assert.Equal("catalogue", feature.Name);
        Assert.Equal(["AllProducts", "ActiveProducts"], feature.Queries.Select(q => q.Name));
        Assert.Equal(["BrandSummary"], feature.SqlQueries.Select(q => q.Name));
        Assert.All(feature.Queries, q => Assert.Equal("Catalogue.Product", q.From));
        string[] select = ["sku", "name", "brand.name", "category.name", "price", "status"];
        Assert.All(feature.Queries, q => Assert.Equal(select, q.Select));
        Assert.All(feature.Queries, q => Assert.Equal("name", Assert.Single(q.OrderBy).Path));
        // named-queries "Sample list without the parameter": AllProducts compares price with the optional maxPrice
        Assert.Equal(new CondCompare("price", CondOp.Le, new ParamRef("maxPrice")), feature.Queries[0].Where);
        var maxPrice = Assert.Single(feature.Queries[0].Params);
        Assert.Equal(("maxPrice", FieldType.Decimal, false), (maxPrice.Name, maxPrice.Field.Type, maxPrice.Required));
        Assert.Empty(feature.Queries[1].Params);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), feature.Queries[1].Where);
        Assert.Same(feature.Queries[1], app.FindQuery("catalogue", "ActiveProducts"));
    }

    // metamodel "Sample overrides built" (design D11)
    [Fact]
    public void Pilot_ui_overrides_are_built()
    {
        Assert.True(File.Exists(Path.Combine(Pilot, "features", "catalogue", "catalogue.ui.yaml")));
        var build = MetamodelBuilder.Build(Pilot);
        Assert.Empty(build.Diagnostics);

        Assert.Equal(["catalogue", "customers"], build.Ui.Features.Select(f => f.Feature));
        var ui = build.Ui.For("catalogue");
        Assert.Same(ui, build.Ui.For("catalogue"));
        Assert.Equal(["ProductList", "ProductDetail", "BrandSummaryReport"], ui.Pages.Select(p => p.Name));

        var list = ui.Pages[0];
        Assert.Equal((PageTemplate.List, "Catalogue.AllProducts"), (list.Template, list.Grid!.Query));
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"], list.Grid.Columns);
        Assert.Equal(["sku", "name", "brand", "category", "status"], list.Grid.UserFilters);
        // metamodel "Sample overrides built" (add-views design D11): three views, one per lifecycle state
        Assert.Equal(
            [new ViewDef("DraftProducts", new CondCompare("status", CondOp.Eq, "Draft")),
             new ViewDef("ActiveProducts", new CondCompare("status", CondOp.Eq, "Active")),
             new ViewDef("DiscontinuedProducts", new CondCompare("status", CondOp.Eq, "Discontinued"))],
            list.Views);

        var detail = ui.Pages[1];
        Assert.Equal((PageTemplate.Detail, "Catalogue.Product"), (detail.Template, detail.Form!.Entity));
        Assert.Equal(["Identity", "Pricing and warranty"], detail.Form.Sections.Select(s => s.Title));
        Assert.Equal(["sku", "name", "brand", "category"], detail.Form.Sections[0].Fields);
        Assert.Equal(["price", "warrantyMonths"], detail.Form.Sections[1].Fields);

        var group = Assert.Single(ui.Navigation!);
        Assert.Equal("Catalogue", group.Label);
        Assert.Equal(
            [new NavItemDef("catalogue", "ProductList"),
             new NavItemDef("catalogue", "ProductList") { View = "DraftProducts" },
             new NavItemDef("catalogue", "ProductList") { View = "ActiveProducts" },
             new NavItemDef("catalogue", "ProductList") { View = "DiscontinuedProducts" },
             new NavItemDef("catalogue", "BrandList"), new NavItemDef("catalogue", "CategoryList"),
             new NavItemDef("catalogue", "BrandSummaryReport")],
            group.Items);
        Assert.Empty(ui.Pages[1].Views);

        var report = ui.Pages[2];
        Assert.Equal((PageTemplate.List, "Catalogue.BrandSummary"), (report.Template, report.Grid!.Query));
        Assert.Equal(["brand", "products", "averagePrice"], report.Grid.Columns);
    }

    // sql-queries "Sample report": the sql query of the sample, its permission and its two files
    [Fact]
    public void Pilot_holds_the_BrandSummary_sql_query()
    {
        var app = MetamodelBuilder.Build(Pilot).Model!;
        var query = Assert.Single(app.SqlQueries);
        Assert.Same(query, app.FindSqlQuery("catalogue", "BrandSummary"));
        Assert.Equal(("Catalogue.BrandSummary", "BrandSummary", true, SqlQueryDef.DefaultMaxRows), (query.QualifiedName, query.File, query.Unfiltered, query.MaxRows));
        Assert.Equal(["Catalogue.Product", "Catalogue.Brand"], query.Reads);
        Assert.Equal(["Manager"], query.Roles);
        var minPrice = Assert.Single(query.Params);
        Assert.Equal(("minPrice", FieldType.Decimal, true), (minPrice.Name, minPrice.Field.Type, minPrice.Required));
        Assert.Equal(["brand", "products", "averagePrice"], query.Columns.Select(c => c.Name));
        Assert.Equal([FieldType.String, FieldType.Int, FieldType.Decimal], query.Columns.Select(c => c.Field.Type));
        Assert.Equal(2, query.Columns[2].Field.Scale);
    }

    // model-loading "SQL files of the feature": both files named by the query, no KARU604, the text held by the query
    [Fact]
    public void Pilot_sql_files_are_loaded_for_every_dialect_without_a_warning()
    {
        var loaded = ModelLoader.Load(Pilot);
        Assert.Empty(loaded.Diagnostics);
        var query = Assert.Single(MetamodelBuilder.Build(Pilot).Model!.SqlQueries);
        Assert.Equal(["postgresql", "sqlite", "sqlserver"], query.Files.Keys.Order());
        foreach (var (dialect, file) in query.Files)
        {
            Assert.Equal($"features/catalogue/BrandSummary.{dialect}.sql", file.Path);
            Assert.Equal(File.ReadAllText(Path.Combine(Pilot, file.Path)).Replace("\r\n", "\n"), file.Text);
        }
        Assert.Equal(query.Files["sqlite"].Text, query.Files["postgresql"].Text);
        Assert.Equal(query.Files["postgresql"].Text, query.Files["sqlserver"].Text);
        Assert.Contains("b.\"deleted_at\" IS NULL", query.Files["sqlite"].Text);
        Assert.Contains("p.\"deleted_at\" IS NULL", query.Files["sqlite"].Text);
        Assert.Contains("p.\"price\" >= @minPrice", query.Files["sqlite"].Text);
    }
}
