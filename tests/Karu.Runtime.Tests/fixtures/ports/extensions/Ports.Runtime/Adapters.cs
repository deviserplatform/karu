using Karu.Extensions.Sdk;

namespace Ports.Runtime;

public sealed record TaxNumberQuery { public string? TaxNumber { get; init; } public string? Country { get; init; } }
public sealed record TaxNumberCheck { public bool Valid { get; init; } public string? TaxNumber { get; init; } }

static class Normalize
{
    /// <summary>The registry's form: upper case, no spaces ("de 123 456 789" is "DE123456789").</summary>
    public static string? TaxNumber(string? value) => value?.Replace(" ", "").ToUpperInvariant();
}

/// <summary>Answers at once with the normalised number; needs no setting.</summary>
public sealed class EchoAdapter : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) =>
        Task.FromResult(new TaxNumberCheck { Valid = !string.IsNullOrEmpty(input.TaxNumber), TaxNumber = Normalize.TaxNumber(input.TaxNumber) });
}

/// <summary>Answers after 3 seconds (the call is cancelled when the binding's timeout passes first).</summary>
public sealed class SlowAdapter : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        await Task.Delay(TimeSpan.FromSeconds(3), context.CancellationToken);
        return new TaxNumberCheck { Valid = true, TaxNumber = Normalize.TaxNumber(input.TaxNumber) };
    }
}

/// <summary>Always throws; its message contains the value of the secret apiKey, like a service that echoes a refused key.</summary>
[PortSetting("apiKey")]
public sealed class FailingAdapter : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) =>
        throw new InvalidOperationException($"the key {context.Settings["apiKey"]} was refused");
}

/// <summary>Declares apiKey only; answers with the length of the key, never the key.</summary>
[PortSetting("apiKey")]
public sealed class SecretAdapter : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) =>
        Task.FromResult(new TaxNumberCheck { Valid = true, TaxNumber = $"key of {context.Settings["apiKey"].Length} characters" });
}

/// <summary>Gets baseUrl with the apiKey header and answers with the body, so a test can see both values arrive.</summary>
[PortSetting("baseUrl")]
[PortSetting("apiKey")]
public sealed class HttpAdapter : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, context.Settings["baseUrl"]);
        request.Headers.Add("X-Api-Key", context.Settings["apiKey"]);
        using var response = await context.Http.SendAsync(request, context.CancellationToken);
        return new TaxNumberCheck { Valid = response.IsSuccessStatusCode, TaxNumber = (await response.Content.ReadAsStringAsync(context.CancellationToken)).Trim() };
    }
}
