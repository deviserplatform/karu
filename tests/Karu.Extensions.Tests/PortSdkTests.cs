using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class PortSdkTests
{
    static readonly FieldSchema Address = new("address", FieldKind.Value, ValueObject: "Customers.Address", Parts:
        [new("line1", FieldKind.String), new("city", FieldKind.String), new("floor", FieldKind.Int)]);

    static readonly EntitySchema VerifyInput = new("Customers.TaxRegistry.Verify.input",
        [new("taxNumber", FieldKind.String), new("country", FieldKind.String)]);

    static readonly EntitySchema VerifyOutput = new("Customers.TaxRegistry.Verify.output",
    [
        new("valid", FieldKind.Bool), new("taxNumber", FieldKind.String), new("score", FieldKind.Decimal),
        new("checks", FieldKind.Int), new("checkedOn", FieldKind.Date), new("checkedAt", FieldKind.DateTime), Address,
    ]);

    const string AnswerJson = """{"valid":true,"taxNumber":"DE123456789","score":0.10,"checks":3,"checkedOn":"2026-11-13","checkedAt":"2026-11-13T09:30:15.250Z","address":{"line1":"Hauptstr. 1","city":"Berlin","floor":2}}""";

    static PortValues Answer() => PortValues.FromJson(VerifyOutput, Json(AnswerJson));

    // ---- 2.1 values and schemas ----

    [Fact]
    public void ReadTheOutput()
    {
        var input = PortValues.FromInput(VerifyInput, new Dictionary<string, object?> { ["taxNumber"] = "de 123 456 789", ["country"] = "DE" });
        Assert.Equal("Customers.TaxRegistry", input.Port);
        Assert.Equal("Verify", input.Operation);
        Assert.Equal(["taxNumber", "country"], input.Names);
        var output = PortValues.FromJson(VerifyOutput, Json("""{"valid":true,"taxNumber":"DE123456789"}"""));
        Assert.True(output.Get<bool>("valid"));
        Assert.Equal("DE123456789", output.Get<string>("taxNumber"));
        Assert.Equal(true, output["valid"]);
        Assert.Equal("DE123456789", output["taxNumber"]);
        Assert.True(output.IsNull("score"));
        Assert.Null(output["score"]);
        Assert.Null(output.GetValue("address"));
        Assert.Equal("Customers.TaxRegistry.Verify.output", output.ToString());
    }

    [Fact]
    public void MisspeltOutputField()
    {
        var output = Answer();
        var e = Assert.Throws<UnknownFieldException>(() => output.Get<string>("taxNumbr"));
        Assert.Equal("taxNumber", e.Suggestion);
        Assert.Contains("Did you mean 'taxNumber'?", e.Message);
        Assert.Contains("Known fields: valid, taxNumber, score, checks, checkedOn, checkedAt, address.", e.Message);
        Assert.Throws<UnknownFieldException>(() => output["taxNumbr"]);
        Assert.Throws<UnknownFieldException>(() => output.IsNull("nope"));
        Assert.Throws<UnknownFieldException>(() => PortValues.FromJson(VerifyOutput, Json("""{"valdi":true}""")));
        Assert.Throws<UnknownFieldException>(() => PortValues.FromInput(VerifyInput, new Dictionary<string, object?> { ["contry"] = "DE" }));
    }

    [Fact]
    public void WrongTypesAreRefused()
    {
        var output = Answer();
        Assert.Throws<FieldTypeException>(() => output.Get<int>("taxNumber"));
        Assert.Throws<FieldTypeException>(() => output.Get<string>("valid"));
        Assert.Throws<FieldTypeException>(() => PortValues.FromInput(VerifyInput, new Dictionary<string, object?> { ["country"] = 49 }));
        Assert.Throws<WireFormatException>(() => PortValues.FromJson(VerifyOutput, Json("""{"valid":"yes"}""")));
        Assert.Throws<WireFormatException>(() => PortValues.FromJson(VerifyOutput, Json("[]")));
        var withId = new EntitySchema("Customers.TaxRegistry.Verify.output", [new("id", FieldKind.Id)]);
        Assert.Throws<ArgumentException>(() => PortValues.FromJson(withId, Json("{}")));
    }

    [Fact]
    public void ValueFieldReadsAsValueRecord()
    {
        var output = Answer();
        var record = output.GetValue("address")!;
        Assert.Equal("Customers.Address", record.ValueObject);
        Assert.Equal("Berlin", record.Get<string>("city"));
        Assert.Equal(2, record.Get<int>("floor"));
        Assert.Same(output["address"], output.Get<ValueRecord>("address"));
        Assert.IsType<ValueRecord>(output["address"]);
    }

    [Fact]
    public void ValueFieldTakesAValueRecordOrADictionaryOfParts()
    {
        var parts = new Dictionary<string, object?> { ["line1"] = "Hauptstr. 1", ["city"] = "Berlin", ["floor"] = 2 };
        var fromDictionary = PortValues.FromInput(VerifyOutput, new Dictionary<string, object?> { ["address"] = parts });
        var fromRecord = PortValues.FromInput(VerifyOutput, new Dictionary<string, object?> { ["address"] = ValueRecord.Create(Address, parts) });
        Assert.Equal(fromRecord.ToJson().GetRawText(), fromDictionary.ToJson().GetRawText());
        Assert.Equal("""{"line1":"Hauptstr. 1","city":"Berlin","floor":2}""", fromDictionary.ToJson().GetProperty("address").GetRawText());
        var bad = new Dictionary<string, object?> { ["address"] = new Dictionary<string, object?> { ["cty"] = "x" } };
        var e = Assert.Throws<UnknownFieldException>(() => PortValues.FromInput(VerifyOutput, bad));
        Assert.Contains("Value object 'Customers.Address' has no field 'cty'. Did you mean 'city'?", e.Message);
        Assert.Throws<FieldTypeException>(() => PortValues.FromInput(VerifyOutput,
            new Dictionary<string, object?> { ["address"] = new Dictionary<string, object?> { ["floor"] = "two" } }));
    }

    [Fact]
    public void DecimalsAreExactAndDatesAndDateTimesFollowTheWireFormat()
    {
        var output = Answer();
        Assert.Equal(0.10m, output.Get<decimal>("score"));
        Assert.Equal("0.10", output.Get<decimal>("score").ToString(CultureInfo.InvariantCulture));
        Assert.Equal(new DateOnly(2026, 11, 13), output.Get<DateOnly>("checkedOn"));
        var at = output.Get<DateTime>("checkedAt");
        Assert.Equal(DateTimeKind.Utc, at.Kind);
        Assert.Equal(new DateTime(2026, 11, 13, 9, 30, 15, 250, DateTimeKind.Utc), at);
        // A local datetime and a DateTimeOffset become UTC; a decimal from CLR stays exact.
        var local = new DateTimeOffset(2026, 11, 13, 10, 30, 15, 250, TimeSpan.FromHours(1));
        var v = PortValues.FromInput(VerifyOutput, new Dictionary<string, object?>
            { ["checkedAt"] = local, ["score"] = 0.10m, ["checkedOn"] = new DateOnly(2026, 11, 13) });
        Assert.Equal("2026-11-13T09:30:15.250Z", v.ToJson().GetProperty("checkedAt").GetString());
        Assert.Equal("0.10", v.ToJson().GetProperty("score").GetRawText());
        Assert.Equal("2026-11-13", v.ToJson().GetProperty("checkedOn").GetString());
    }

    [Fact]
    public void NullsAndUnsetFields()
    {
        var empty = PortValues.FromInput(VerifyOutput, new Dictionary<string, object?>());
        Assert.All(empty.Names, n => Assert.True(empty.IsNull(n), n));
        Assert.All(empty.Names, n => Assert.Null(empty[n]));
        Assert.Equal("""{"valid":null,"taxNumber":null,"score":null,"checks":null,"checkedOn":null,"checkedAt":null,"address":null}""", empty.ToJson().GetRawText());
        var explicitNull = PortValues.FromJson(VerifyOutput, Json("""{"valid":null,"address":null}"""));
        Assert.Null(explicitNull.Get<bool?>("valid"));
        Assert.Throws<FieldTypeException>(() => explicitNull.Get<bool>("valid"));
    }

    [Fact]
    public void JsonRoundTrip()
    {
        var first = Answer();
        Assert.Equal(AnswerJson, first.ToJson().GetRawText());
        var second = PortValues.FromJson(VerifyOutput, first.ToJson());
        Assert.Equal(AnswerJson, second.ToJson().GetRawText());
        var third = PortValues.FromInput(VerifyOutput, first.ToDictionary());
        Assert.Equal(AnswerJson, third.ToJson().GetRawText());
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) first.WriteTo(writer);
        Assert.Equal(AnswerJson, System.Text.Encoding.UTF8.GetString(buffer.ToArray()));
    }

    [Fact]
    public void SchemasValidateTheirShape()
    {
        var op = new OperationSchema("Verify", VerifyInput, VerifyOutput);
        var port = new PortSchema("Customers.TaxRegistry", [op]);
        Assert.Same(op, port.Find("Verify"));
        Assert.Null(port.Find("verify"));
        Assert.Equal("Customers.TaxRegistry", port.QualifiedName);
        Assert.Throws<ArgumentException>(() => new PortSchema("Customers.TaxRegistry", [op, op]));
        Assert.Throws<ArgumentException>(() => new PortSchema("", [op]));
        Assert.Throws<ArgumentException>(() => new OperationSchema("", VerifyInput, VerifyOutput));
        var withId = new EntitySchema("X.Y.Z.input", [new("id", FieldKind.Id)]);
        Assert.Throws<ArgumentException>(() => new OperationSchema("Z", withId, VerifyOutput));
        Assert.Throws<ArgumentException>(() => new OperationSchema("Z", VerifyInput, withId));
    }

    // ---- 2.2 context, client, exception, adapter pieces ----

    sealed class FakeClient(string port) : IPortClient
    {
        public string Port { get; } = port;
        public PortValues Call(string operation, IReadOnlyDictionary<string, object?> input) =>
            PortValues.FromJson(VerifyOutput, Json("""{"valid":true,"taxNumber":"DE123456789"}"""));
    }

    [Fact]
    public void SettingsPrintedAsNamesOnly()
    {
        var settings = new PortSettings(new Dictionary<string, string> { ["baseUrl"] = "https://registry.example", ["apiKey"] = "k-7f3c9a" });
        Assert.Equal("PortSettings(apiKey, baseUrl)", settings.ToString());
        Assert.DoesNotContain("k-7f3c9a", settings.ToString());
        Assert.DoesNotContain("registry.example", $"{settings}");
        Assert.Equal(["apiKey", "baseUrl"], settings.Keys);
        Assert.Equal("k-7f3c9a", settings["apiKey"]);
        Assert.True(settings.Contains("baseUrl"));
        Assert.Equal("PortSettings()", new PortSettings(new Dictionary<string, string>()).ToString());
    }

    [Fact]
    public void UndeclaredSettingThrowsWithTheDeclaredKeys()
    {
        var settings = new PortSettings(new Dictionary<string, string> { ["baseUrl"] = "u", ["apiKey"] = "k-7f3c9a" });
        var e = Assert.Throws<KeyNotFoundException>(() => settings["apikey"]);
        Assert.Equal("Setting 'apikey' is not declared by the adapter. Declared settings: apiKey, baseUrl.", e.Message);
        Assert.DoesNotContain("k-7f3c9a", e.Message);
        var none = Assert.Throws<KeyNotFoundException>(() => new PortSettings(new Dictionary<string, string>())["x"]);
        Assert.Equal("Setting 'x' is not declared by the adapter. Declared settings: none.", none.Message);
    }

    [Fact]
    public void PortExceptionMessagesAreSafeForBothKinds()
    {
        var timed = new PortException("Customers.TaxRegistry", "Verify", PortFailureKind.TimedOut, TimeSpan.FromSeconds(5), "TimeoutException: key k-7f3c9a");
        Assert.Equal("Customers.TaxRegistry.Verify timed out after 5 s.", timed.Message);
        Assert.Equal("TimeoutException: key k-7f3c9a", timed.Detail);
        Assert.DoesNotContain("k-7f3c9a", timed.Message);
        Assert.Equal((("Customers.TaxRegistry"), "Verify", PortFailureKind.TimedOut), (timed.Port, timed.Operation, timed.Kind));
        Assert.Equal(TimeSpan.FromSeconds(5), timed.Timeout);
        Assert.Equal("Customers.TaxRegistry.Verify timed out after 2.5 s.",
            new PortException("Customers.TaxRegistry", "Verify", PortFailureKind.TimedOut, TimeSpan.FromSeconds(2.5)).Message);
        Assert.Equal("Customers.TaxRegistry.Verify timed out.", new PortException("Customers.TaxRegistry", "Verify", PortFailureKind.TimedOut).Message);
        var failed = new PortException("Customers.TaxRegistry", "Verify", PortFailureKind.AdapterFailed, detail: "HttpRequestException: 500");
        Assert.Equal("Customers.TaxRegistry.Verify failed.", failed.Message);
        Assert.Equal("HttpRequestException: 500", failed.Detail);
        Assert.Equal("", new PortException("Customers.TaxRegistry", "Verify", PortFailureKind.AdapterFailed).Detail);
        Assert.Throws<ArgumentException>(() => new PortException("", "Verify", PortFailureKind.AdapterFailed));
    }

    [Fact]
    public void CallContextHoldsEverythingTheAdapterNeeds()
    {
        using var http = new HttpClient();
        using var cts = new CancellationTokenSource();
        var settings = new PortSettings(new Dictionary<string, string> { ["apiKey"] = "k-7f3c9a" });
        var context = new PortCallContext("Customers.TaxRegistry", "Verify", "req1", "req1-1-2", settings, http, cts.Token);
        Assert.Equal(("Customers.TaxRegistry", "Verify", "req1", "req1-1-2"), (context.Port, context.Operation, context.RequestId, context.IdempotencyKey));
        Assert.Same(settings, context.Settings);
        Assert.Same(http, context.Http);
        Assert.Equal(cts.Token, context.CancellationToken);
        Assert.Throws<ArgumentException>(() => new PortCallContext("Customers.TaxRegistry", "Verify", "", "k", settings, http));
        Assert.Throws<ArgumentNullException>(() => new PortCallContext("Customers.TaxRegistry", "Verify", "r", "k", null!, http));
    }

    [Fact]
    public void AdapterSettingAttributesAreReadableAndRepeatable()
    {
        var keys = typeof(HttpTaxRegistry).GetCustomAttributes(typeof(PortSettingAttribute), true).Cast<PortSettingAttribute>().Select(a => a.Key).Order().ToArray();
        Assert.Equal(["apiKey", "baseUrl"], keys);
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(typeof(PortSettingAttribute), typeof(AttributeUsageAttribute))!;
        Assert.True(usage.AllowMultiple);
        Assert.True(usage.Inherited);
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
    }

    // ---- 2.5 the README's examples compile and run ----

    [KaruContract("Customers.VerifyTaxNumber")]
    public sealed class VerifyTaxNumber : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            try
            {
                var answer = context.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?>
                {
                    ["taxNumber"] = record.Get<string>("taxNumber"),
                    ["country"] = "DE",
                });
                return answer.Get<bool>("valid")
                    ? HandlerResult.Ok.Set("taxNumber", answer.Get<string>("taxNumber"))
                    : HandlerResult.Fail("taxNumber", "The tax registry does not know this number.");
            }
            catch (PortException e)
            {
                return HandlerResult.Fail("taxNumber", e.Message);
            }
        }
    }

    public sealed record TaxNumberQuery(string? TaxNumber, string? Country);
    public sealed record TaxNumberCheck(bool? Valid, string? TaxNumber);

    [PortSetting("baseUrl")]
    [PortSetting("apiKey")]
    public sealed class HttpTaxRegistry : PortAdapter
    {
        public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, context.Settings["baseUrl"] + "/verify")
            {
                Content = JsonContent.Create(input),
            };
            request.Headers.Authorization = new("Bearer", context.Settings["apiKey"]);
            request.Headers.Add("Idempotency-Key", context.IdempotencyKey);
            using var response = await context.Http.SendAsync(request, context.CancellationToken);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<TaxNumberCheck>(context.CancellationToken))!;
        }
    }

    sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Seen;
        public string? Body;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen = request;
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new TaxNumberCheck(true, "DE123456789")) };
        }
    }

    static readonly EntitySchema Customer = new("Customers.Customer", [new("id", FieldKind.Id), new("taxNumber", FieldKind.String)]);
    static readonly EntitySchema NoInput = new("Customers.VerifyTaxNumber", []);

    [Fact]
    public void ReadmeHandlerExampleUsesTheContext()
    {
        var record = EntityRecord.Create(Customer, new Dictionary<string, object?> { ["id"] = 1L, ["taxNumber"] = "de 123 456 789" });
        var input = EntityRecord.Create(NoInput, new Dictionary<string, object?>());
        var context = new HandlerContext("req1", name => name == "TaxRegistry" ? new FakeClient("Customers.TaxRegistry") : throw new InvalidOperationException(name));
        var result = new VerifyTaxNumber().Handle(record, input, context);
        Assert.True(result.Valid);
        Assert.Equal("DE123456789", Assert.Single(result.Changes).Value);
        // Through the interface and without a context the two-argument form is not implemented: the example needs ports.
        Assert.Throws<NotImplementedException>(() => new VerifyTaxNumber().Handle(record, input));
    }

    [Fact]
    public void ReadmeHandlerExampleCatchesPortFailures()
    {
        var record = EntityRecord.Create(Customer, new Dictionary<string, object?> { ["id"] = 1L, ["taxNumber"] = "x" });
        var input = EntityRecord.Create(NoInput, new Dictionary<string, object?>());
        var context = new HandlerContext("req1", _ => throw new PortException("Customers.TaxRegistry", "Verify", PortFailureKind.TimedOut, TimeSpan.FromSeconds(5), "secret detail"));
        var result = new VerifyTaxNumber().Handle(record, input, context);
        Assert.False(result.Valid);
        Assert.Equal("Customers.TaxRegistry.Verify timed out after 5 s.", result.Errors[0].Message);
    }

    [Fact]
    public async Task ReadmeAdapterExampleSendsTheIdempotencyKeyAndBearer()
    {
        var stub = new StubHandler();
        using var http = new HttpClient(stub);
        var settings = new PortSettings(new Dictionary<string, string> { ["baseUrl"] = "http://registry.test", ["apiKey"] = "k-7f3c9a" });
        var context = new PortCallContext("Customers.TaxRegistry", "Verify", "req1", "req1-1-1", settings, http);
        var answer = await new HttpTaxRegistry().Verify(new TaxNumberQuery("de 123 456 789", "DE"), context);
        Assert.Equal(new TaxNumberCheck(true, "DE123456789"), answer);
        Assert.Equal("http://registry.test/verify", stub.Seen!.RequestUri!.ToString());
        Assert.Equal("Bearer k-7f3c9a", stub.Seen.Headers.Authorization!.ToString());
        Assert.Equal("req1-1-1", Assert.Single(stub.Seen.Headers.GetValues("Idempotency-Key")));
        Assert.Contains("\"taxNumber\":\"de 123 456 789\"", stub.Body);
    }

    [Fact]
    public void ReadmeStatesTheTransactionLimitAndIdempotencyKeys()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        var readme = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Karu.Extensions.Sdk", "README.md"));
        var ports = readme[readme.IndexOf("## Ports", StringComparison.Ordinal)..readme.IndexOf("## Testing extensions", StringComparison.Ordinal)];
        Assert.Contains("### The transaction limit", ports);
        Assert.Contains("stays", ports);
        Assert.Contains("### Idempotency keys", ports);
        Assert.Contains("<requestId>-<invocation>-<call>", ports);
        Assert.Contains("[PortSetting(", ports);
        Assert.Contains("context.Port(", ports);
    }

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }
}
