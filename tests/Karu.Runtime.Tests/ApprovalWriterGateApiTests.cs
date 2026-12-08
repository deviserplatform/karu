using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Karu.Data.Platform;

namespace Karu.Runtime.Tests;

/// <summary>
/// Holds the database-wide approval write gate for about five seconds per operation, so any PostgreSQL write in a
/// parallel test class would get approvalBusy. Runs alone, after the parallel classes.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ApprovalGateHolderCollection
{
    public const string Name = "approval write gate holder";
}

[Collection(ApprovalGateHolderCollection.Name)]
public sealed class ApprovalWriterGateApiTests
{
    [Fact] public Task Sqlite_all_runtime_writes_are_gated_without_current_approval_definitions() => Contention(false);
    [PostgresFact] public Task Postgres_all_runtime_writes_are_gated_without_current_approval_definitions() => Contention(true);

    private static async Task Contention(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres);
        var feature = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        File.AppendAllText(feature, "\ncommands:\n  RenameBrand:\n    on: Brand\n    input: { value: { type: string, required: true, max: 100 } }\n    sets: { name: $input.value }\n");
        await using var app = fixture.Build();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        const string brands = "/api/data/catalogue/Brand";
        using var created = await client.PostAsJsonAsync(brands, new { name = "Before" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        foreach (var operation in new[] { "create", "update", "command", "delete" })
        {
            var before = await client.GetStringAsync($"{brands}/{id}");
            using var connection = fixture.Provider.Connections.Open();
            using var held = fixture.Provider.BeginWriteTransaction(connection, TimeSpan.FromSeconds(5));
            var elapsed = Stopwatch.StartNew();
            using var response = await client.SendAsync(Request(operation, brands, id));
            Assert.InRange(elapsed.Elapsed.TotalSeconds, 4.5, 9);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("""{"errors":[{"field":null,"code":"approvalBusy","message":"Approval work is busy; try again."}]}""", await response.Content.ReadAsStringAsync());
            held.Rollback();
            Assert.Equal(before, await client.GetStringAsync($"{brands}/{id}"));
            using var retry = await client.SendAsync(Request(operation, brands, id));
            Assert.True(retry.IsSuccessStatusCode, await retry.Content.ReadAsStringAsync());
        }
    }

    private static HttpRequestMessage Request(string operation, string path, long id) => new(
        operation switch { "update" => HttpMethod.Put, "delete" => HttpMethod.Delete, _ => HttpMethod.Post },
        operation switch { "create" => path, "command" => $"/api/command/catalogue/RenameBrand/{id}", _ => $"{path}/{id}" })
    {
        Content = operation == "delete" ? null : new StringContent(operation switch
        {
            "create" => "{\"name\":\"Another\"}",
            "command" => "{\"value\":\"Command\"}",
            _ => "{\"name\":\"Updated\"}"
        }, Encoding.UTF8, "application/json")
    };
}
