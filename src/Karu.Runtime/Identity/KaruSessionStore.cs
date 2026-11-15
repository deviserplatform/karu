using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace Karu.Runtime.Identity;

/// <summary>The server-side session of a provider sign-in (add-oidc-sign-in D1.7, D9): the cookie holds a random key, the
/// ticket lives here in memory. Sign-out removes it, so a copied cookie stops working; a restart signs everyone out.
/// The store owns the cache it is given and disposes it.</summary>
public sealed class KaruSessionStore(IMemoryCache cache, TimeProvider time) : ITicketStore, IDisposable
{
    private const string Prefix = "karu-session:";

    /// <summary>Idle lifetime used for a ticket without an expiry (the cookie handler always sets one).</summary>
    public static readonly TimeSpan IdleLifetime = TimeSpan.FromHours(8);

    private static readonly TimeSpan Backstop = TimeSpan.FromHours(16);

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Guid.NewGuid().ToString("N");
        Set(key, ticket);
        return Task.FromResult(key);
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        Set(key, ticket);
        return Task.CompletedTask;
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!cache.TryGetValue(Prefix + key, out AuthenticationTicket? ticket) || ticket is null) return Task.FromResult<AuthenticationTicket?>(null);
        if (ticket.Properties.ExpiresUtc is { } expires && expires <= time.GetUtcNow())
        {
            cache.Remove(Prefix + key);
            return Task.FromResult<AuthenticationTicket?>(null);
        }
        return Task.FromResult<AuthenticationTicket?>(ticket);
    }

    public Task RemoveAsync(string key)
    {
        cache.Remove(Prefix + key);
        return Task.CompletedTask;
    }

    private void Set(string key, AuthenticationTicket ticket)
    {
        // The ticket's own expiry is judged by the platform clock in RetrieveAsync (tests move it). The cache's real-time expiry
        // is only a memory backstop, longer than any ticket, so it never ends a session early.
        cache.Set(Prefix + key, ticket, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = IdleLifetime + Backstop });
    }

    public void Dispose() => (cache as IDisposable)?.Dispose();
}
