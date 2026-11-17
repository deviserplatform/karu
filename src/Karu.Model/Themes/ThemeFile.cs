using Karu.Model.Diagnostics;

namespace Karu.Model.Themes;

/// <summary>The theme the manifest selects (<c>theme: backoffice</c> in app.yaml): the slug and the position of its value.
/// A selection is plain data; it is validated by <see cref="ThemeFiles.Read"/>, which is also what the runtime calls on every
/// <c>GET /theme.css</c> request.</summary>
/// <param name="Name">The slug, matching <c>^[a-z][a-z0-9-]*$</c>.</param>
/// <param name="File">The manifest path relative to the model root (app.yaml).</param>
/// <param name="Line">One-based line of the <c>theme</c> value.</param>
/// <param name="Col">One-based column of the <c>theme</c> value.</param>
public sealed record ThemeSelection(string Name, string File, int Line, int Col)
{
    /// <summary>The model-relative stylesheet path, always with forward slashes: <c>themes/&lt;name&gt;/theme.css</c>.</summary>
    public string RelativePath => ThemeFiles.RelativePath(Name);
}

/// <summary>A selected theme stylesheet that was read safely and passed the line grammar (<see cref="ThemeCss"/>). It lives on
/// <see cref="LoadedModel.Theme"/>, never on the application metamodel, UI metadata or migration snapshots.</summary>
/// <param name="Name">The selected slug.</param>
/// <param name="RelativePath">The model-relative path, <c>themes/&lt;name&gt;/theme.css</c> (never absolute).</param>
/// <param name="Text">The validated stylesheet as UTF-8 text with a leading byte-order mark removed; line endings are kept.</param>
/// <param name="File">Manifest file of the selection (app.yaml).</param>
/// <param name="Line">One-based line of the manifest <c>theme</c> value.</param>
/// <param name="Col">One-based column of the manifest <c>theme</c> value.</param>
public sealed record ThemeFile(string Name, string RelativePath, string Text, string File, int Line, int Col)
{
    /// <summary>The selection this file was read for; pass it to <see cref="ThemeFiles.Read"/> to read it again.</summary>
    public ThemeSelection Selection => new(Name, File, Line, Col);
}

/// <summary>The outcome of <see cref="ThemeFiles.Read"/>. Exactly one of two shapes: <see cref="Theme"/> is set and
/// <see cref="Diagnostics"/> is empty, or <see cref="Theme"/> is null and <see cref="Diagnostics"/> holds at least one error
/// (one KARU607, or one or more KARU608). Diagnostic files are model-relative; messages carry no absolute path or exception text.</summary>
public sealed record ThemeReadResult(ThemeFile? Theme, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool Succeeded => Theme != null;
}
