using Karu.Model.Yaml;
using YamlDotNet.Core;

namespace Karu.Model.Diagnostics;

public enum Severity { Error, Warning }

/// <summary>One problem found while loading a model. <see cref="File"/> is relative to the model root.</summary>
public sealed record Diagnostic(string File, int Line, int Col, Severity Severity, string Code, string Message)
{
    public static Diagnostic Error(YNode n, string code, string msg) => new(n.File, n.Line, n.Col, Severity.Error, code, msg);
    public static Diagnostic Warning(YNode n, string code, string msg) => new(n.File, n.Line, n.Col, Severity.Warning, code, msg);
    public static Diagnostic Error(string file, Mark m, string code, string msg) => new(file, (int)m.Line, (int)m.Column, Severity.Error, code, msg);
    public static Diagnostic FileError(string file, string code, string msg) => new(file, 1, 1, Severity.Error, code, msg);
    public static Diagnostic FileWarning(string file, string code, string msg) => new(file, 1, 1, Severity.Warning, code, msg);

    /// <summary>The line format printed by <c>karu validate</c>: file:line:col: severity CODE: message</summary>
    public override string ToString() =>
        $"{File}:{Line}:{Col}: {(Severity == Severity.Error ? "error" : "warning")} {Code}: {Message}";
}
