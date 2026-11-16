using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>Where a sql query's <c>columns</c> key is in its feature's application file, for the startup column check
/// (KARU713, add-sql-queries design D11).</summary>
public static class SqlQueryPositions
{
    /// <summary>The file (relative to the model root), line and column of the <c>columns</c> key of sql query
    /// <paramref name="query"/> in feature folder <paramref name="feature"/>; falls back to the query's own key, then to the
    /// feature's application file at 1:1, then to <c>features/&lt;feature&gt;/&lt;feature&gt;.app.yaml</c> at 1:1.</summary>
    public static (string File, int Line, int Col) ColumnsAt(LoadedModel model, string feature, string query)
    {
        var app = model.Features.FirstOrDefault(f => f.Folder == feature)?.App;
        var path = app?.Path ?? $"features/{feature}/{feature}.app.yaml";
        var body = ((app?.Root as YMap)?["queries"] as YMap)?.Entries.FirstOrDefault(e => e.Key.Value == query);
        var node = (body?.Value as YMap)?.KeyOf("columns") ?? body?.Key;
        return node is null ? (path, 1, 1) : (path, node.Line, node.Col);
    }
}
