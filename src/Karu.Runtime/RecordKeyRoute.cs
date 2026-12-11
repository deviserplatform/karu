using System.Text;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Microsoft.AspNetCore.Http.Features;

namespace Karu.Runtime;

/// <summary>Reads a record key from a request path (design D10). ASP.NET matches the route on <c>{id}</c>, but the value
/// comes from the raw request target: Kestrel decodes every escape except <c>%2F</c>, so the route value of <c>A%2FB</c>
/// and of <c>A%252FB</c> would be the same text.</summary>
public static class RecordKeyRoute
{
    /// <summary>Reads the path segment <paramref name="segmentFromEnd"/> (1 is the last) of the raw request target,
    /// unescapes it once and parses it as a key of <paramref name="entity"/>. False when the segment is missing or empty,
    /// holds a <c>%</c> that is not followed by two hex digits or an escape that is not UTF-8, or is not a canonical key.</summary>
    public static bool TryRead(HttpContext context, int segmentFromEnd, EntityDef entity, out RecordKey key)
    {
        key = null!;
        var segments = RawPath(context).Split('/');
        if (segmentFromEnd < 1 || segmentFromEnd > segments.Length) return false;
        if (!TryUnescape(segments[^segmentFromEnd], out var text)) return false;
        if (!RecordKey.TryParse(text, [.. entity.Key.PartTypes.Select(KeyValues.PartType)], out var parsed) || parsed is null) return false;
        key = parsed;
        return true;
    }

    /// <summary>The path of the raw request target without its query string or fragment. A host that gives no raw
    /// target falls back to the escaped path.</summary>
    private static string RawPath(HttpContext context)
    {
        var target = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(target)) return context.Request.Path.ToUriComponent();
        var end = target.AsSpan().IndexOfAny('?', '#');
        return end < 0 ? target : target[..end];
    }

    /// <summary>One percent-decoding pass; <c>+</c> stays a plus. False for a malformed escape or invalid UTF-8.</summary>
    public static bool TryUnescape(string segment, out string text)
    {
        text = segment;
        if (!segment.Contains('%')) return true;
        var bytes = new List<byte>(segment.Length);
        for (var i = 0; i < segment.Length;)
        {
            if (segment[i] != '%')
            {
                var length = char.IsHighSurrogate(segment[i]) && i + 1 < segment.Length ? 2 : 1;
                bytes.AddRange(Encoding.UTF8.GetBytes(segment.Substring(i, length)));
                i += length;
                continue;
            }
            if (i + 2 >= segment.Length || !Uri.IsHexDigit(segment[i + 1]) || !Uri.IsHexDigit(segment[i + 2]))
                return false;
            bytes.Add(Convert.ToByte(segment.Substring(i + 1, 2), 16));
            i += 3;
        }
        try
        {
            text = new UTF8Encoding(false, true).GetString([.. bytes]);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
