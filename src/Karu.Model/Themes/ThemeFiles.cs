using System.Text;
using System.Text.RegularExpressions;
using Karu.Model.Diagnostics;

namespace Karu.Model.Themes;

/// <summary>The one safe reader of <c>themes/&lt;name&gt;/theme.css</c>, shared by <see cref="ModelLoader"/> (startup, CLI validate)
/// and the runtime's request-time refresh. It checks, in order, the slug, containment under the model root (OS-appropriate string
/// comparison), that no component below the root is a symbolic link or reparse point and (on Unix, by a path-based no-follow system call, see
/// <see cref="ThemeFileKind"/>) that the file is a regular file, reads the file with a size cap and strict
/// UTF-8, re-checks the chain after the read, and finally runs the line grammar (<see cref="ThemeCss"/>).
/// <para>Every call re-checks everything; nothing is cached. Trust boundary: this protects against a model that contains links or
/// odd names, not against an adversary who replaces directories concurrently between two system calls (there is no handle-based
/// no-follow open in the portable .NET API). The post-read check detects replacements still present then, but cannot close
/// the check-to-open race or guarantee detection of a replacement that was already restored.</para></summary>
public static class ThemeFiles
{
    /// <summary>The permitted theme names: the manifest schema pattern <c>^[a-z][a-z0-9-]*$</c>, anchored with <c>\z</c> because
    /// .NET's <c>$</c> would also accept a trailing line feed.</summary>
    public static readonly Regex NamePattern = new("^[a-z][a-z0-9-]*\\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Largest stylesheet read, in raw bytes (inclusive: a file of exactly this size is read); a larger file is refused as unreadable.</summary>
    public const int MaxBytes = 262144;

    /// <summary>KARU607 reason: the file or one of its folders does not exist.</summary>
    public const string ReasonMissing = "missing";
    /// <summary>KARU607 reason: the file cannot be opened or read, is a directory or other non-regular file (FIFO, socket, device), too large or not valid UTF-8.</summary>
    public const string ReasonUnreadable = "unreadable";
    /// <summary>KARU607 reason: a folder or the file below the model root is a symbolic link or reparse point.</summary>
    public const string ReasonSymlink = "symbolic links are not allowed";
    /// <summary>KARU607 reason: the resolved path is not under the model root (or the name is not a valid slug).</summary>
    public const string ReasonOutside = "path is outside model";

    public static bool IsValidName(string? name) => name != null && NamePattern.IsMatch(name);

    /// <summary>The model-relative path of a theme: <c>themes/&lt;name&gt;/theme.css</c> (forward slashes).</summary>
    public static string RelativePath(string name) => $"themes/{name}/theme.css";

    /// <summary>Reads and validates the selected theme under <paramref name="root"/>. Never throws for file-system problems.
    /// Success: <c>Theme</c> set. Failure: one KARU607 at the manifest position of <paramref name="selection"/>, or the KARU608 errors
    /// of the stylesheet (positioned in the model-relative stylesheet file).</summary>
    /// <example><code>var read = ThemeFiles.Read(model.Root, model.Theme!.Selection);
    /// if (read.Succeeded) body = read.Theme!.Text; else foreach (var d in read.Diagnostics) log(d.ToString());</code></example>
    public static ThemeReadResult Read(string root, ThemeSelection selection)
    {
        var fail = Check(root, selection, out var text);
        if (fail != null) return Failed(selection, fail);

        var css = ThemeCss.Validate(selection.RelativePath, text!);
        if (css.Count > 0) return new ThemeReadResult(null, css);
        // Validate the original decoded text so the grammar accepts at most one leading BOM.
        // Only then remove that optional encoding marker from the text returned to the runtime.
        if (text!.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        return new ThemeReadResult(new ThemeFile(selection.Name, selection.RelativePath, text!, selection.File, selection.Line, selection.Col), []);
    }

    /// <summary>The KARU607 message for <paramref name="reason"/>.</summary>
    public static string Message(string name, string reason) => $"theme '{name}': cannot read {RelativePath(name)} ({reason})";

    static ThemeReadResult Failed(ThemeSelection s, string reason) =>
        new(null, [new Diagnostic(s.File, s.Line, s.Col, Severity.Error, Codes.ThemeResource, Message(s.Name, reason))]);

    static string? Check(string root, ThemeSelection selection, out string? text)
    {
        text = null;
        if (!IsValidName(selection.Name)) return ReasonOutside;

        string rootFull;
        try { rootFull = Path.GetFullPath(root); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return ReasonUnreadable; }

        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var rootPrefix = Path.TrimEndingDirectorySeparator(rootFull) + Path.DirectorySeparatorChar;
        string file;
        try { file = Path.GetFullPath(Path.Combine(rootFull, "themes", selection.Name, "theme.css")); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return ReasonUnreadable; }
        if (!file.StartsWith(rootPrefix, comparison)) return ReasonOutside;

        var chain = Walk(rootFull, selection.Name);
        if (chain != null) return chain;

        byte[] bytes;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int n;
            while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxBytes) return ReasonUnreadable;
            }
            bytes = buffer.ToArray();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ReasonMissing; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException) { return ReasonUnreadable; }

        // A folder or the file swapped for a link while it was being read: refuse the bytes.
        chain = Walk(rootFull, selection.Name);
        if (chain != null) return chain;

        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return ReasonUnreadable; }
        return null;
    }

    /// <summary>Inspects themes, themes/&lt;name&gt; and themes/&lt;name&gt;/theme.css (without following links); returns a reason or null.</summary>
    static string? Walk(string rootFull, string name)
    {
        var current = rootFull;
        string[] parts = ["themes", name, "theme.css"];
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileAttributes attrs;
            try { attrs = File.GetAttributes(current); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ReasonMissing; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException) { return ReasonUnreadable; }

            if ((attrs & FileAttributes.ReparsePoint) != 0) return ReasonSymlink;
            var isDir = (attrs & FileAttributes.Directory) != 0;
            if (i < parts.Length - 1 && !isDir) return ReasonMissing;
            if (i == parts.Length - 1 && isDir) return ReasonUnreadable;
            if (i == parts.Length - 1 && !OperatingSystem.IsWindows())
            {
                // FIFOs, sockets and devices cannot be told from regular files by portable attributes, and opening a FIFO blocks:
                // ask the OS for the file type by path, before anything opens the file.
                switch (ThemeFileKind.Of(current))
                {
                    case ThemeFileKind.Kind.Regular: break;
                    case ThemeFileKind.Kind.Missing: return ReasonMissing;
                    default: return ReasonUnreadable;
                }
            }
        }
        return null;
    }
}
