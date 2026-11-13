using System.Net.Http.Headers;
using System.Net.Http.Json;
using Karu.Extensions.Sdk;

namespace Customers.Extensions;

/// <summary>Calls a real tax registry: <c>POST {baseUrl}/verify</c> with the bearer key, the call's idempotency key, the
/// request id and the input as JSON; it reads <c>{ "valid": ..., "taxNumber": ... }</c>. A non-success status fails the
/// call with the status code only (never the response body).</summary>
[PortSetting("baseUrl")]
[PortSetting("apiKey")]
public sealed class HttpTaxRegistry : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        var url = context.Settings["baseUrl"].TrimEnd('/') + "/verify";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(input) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.Settings["apiKey"]);
        request.Headers.Add("Idempotency-Key", context.IdempotencyKey);
        request.Headers.Add("X-Request-Id", context.RequestId);
        using var response = await context.Http.SendAsync(request, context.CancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"The tax registry answered {(int)response.StatusCode}.", null, response.StatusCode);
        var answer = await response.Content.ReadFromJsonAsync<TaxNumberCheck>(context.CancellationToken);
        return answer ?? throw new HttpRequestException("The tax registry sent an empty answer.");
    }
}
