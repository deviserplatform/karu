using System;
using System.Text.RegularExpressions;

namespace Karu.Shared;

/// <summary>The short field syntax (add-field-types design D3), shared by the model loader and the source generator so
/// that both read <c>Order?</c> the same way: a field written as one name, <c>Name</c> (required) or <c>Name?</c>
/// (optional), where the name is a built-in scalar type, a named type, an entity or a value object.</summary>
internal static class FieldShorthand
{
    /// <summary>The built-in types a short field may name. <c>enum</c> is not one: an enum needs its values.</summary>
    internal static readonly string[] BuiltIns = { "string", "int", "decimal", "bool", "date", "datetime" };

    static readonly Regex Grammar = new Regex(@"^(?<name>string|int|decimal|bool|date|datetime|([A-Z][A-Za-z0-9]*\.)?[A-Z][A-Za-z0-9]*)(?<optional>\?)?$",
        RegexOptions.CultureInvariant);
    static readonly Regex TypeName = new Regex(@"^([A-Z][A-Za-z0-9]*\.)?[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);

    /// <summary>Reads a short field. Returns false when <paramref name="text"/> is not one.</summary>
    internal static bool TryParse(string text, out string name, out bool optional)
    {
        var match = Grammar.Match(text ?? string.Empty);
        name = match.Success ? match.Groups["name"].Value : string.Empty;
        optional = match.Success && match.Groups["optional"].Success;
        return match.Success;
    }

    /// <summary>True for the built-in scalar types of the short form.</summary>
    internal static bool IsBuiltIn(string name) => Array.IndexOf(BuiltIns, name) >= 0;

    /// <summary>True when a long-form <c>type:</c> value names a type from <c>types:</c> (<c>Money</c>,
    /// <c>Tax.TaxClass</c>) rather than a built-in type.</summary>
    internal static bool IsTypeName(string type) => TypeName.IsMatch(type ?? string.Empty);

    /// <summary>The feature and the name of <paramref name="name"/> as seen from <paramref name="feature"/>:
    /// <c>Name</c> is in the same feature, <c>Feature.Name</c> in another (ADR-0015).</summary>
    internal static string Qualify(string feature, string name) => name.IndexOf('.') >= 0 ? name : feature + "." + name;
}
