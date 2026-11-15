namespace Karu.Runtime.Identity;

/// <summary>The one check of a post-sign-in redirect target (add-oidc-sign-in D9, spec identity-provider "Local return URL").
/// Used on the way in (<c>/auth/sign-in</c>) and on the way out (the handler's stored redirect and the tests' scheme).</summary>
public static class ReturnUrl
{
    /// <summary>The value when it is a local path: it starts with <c>/</c>, its second character (if any) is neither <c>/</c>
    /// nor <c>\</c>, and it holds no control character; otherwise <c>/</c>. A value starting with <c>/</c> carries no scheme,
    /// so <c>https://evil.example/</c> and <c>javascript:alert(1)</c> become <c>/</c>.</summary>
    public static string Local(string? value)
    {
        if (string.IsNullOrEmpty(value) || value[0] != '/') return "/";
        if (value.Length > 1 && (value[1] == '/' || value[1] == '\\')) return "/";
        foreach (var c in value) if (char.IsControl(c)) return "/";
        return value;
    }
}
