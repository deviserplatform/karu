using System.Text;
using Karu.Model.Themes;

namespace Karu.Runtime;

/// <summary>The model theme stylesheet endpoint (add-backoffice-shell design D9): exactly <c>GET /theme.css</c>.
/// <para>It is a terminal middleware, not a routed endpoint: <c>UseStaticFiles</c> runs before endpoint routing, so a routed
/// <c>MapGet</c> would lose to a physical <c>theme.css</c> in the web root. The middleware is added before authentication, the
/// access gate and the static files, so it answers signed out, with or without a web root, and never falls through to a web-root
/// file or the SPA fallback. No query or path argument selects a theme: the one selected in the manifest at startup is read.</para>
/// <para>Every request reads and validates the stylesheet again through <see cref="ThemeFiles.Read"/> before any byte is written; nothing
/// is cached and the startup text is never served. A refusal answers 422 with an empty CSS body and logs the positioned diagnostics
/// (model-relative, no absolute path or exception text).</para></summary>
public static class ThemeEndpoints
{
    public const string Path = "/theme.css";
    public const string ContentType = "text/css; charset=utf-8";
    public const string CacheControl = "no-store";
    public const string ContentTypeOptions = "nosniff";

    /// <summary>Adds the middleware. <paramref name="selection"/> is the manifest selection loaded at startup (null: no theme).</summary>
    public static void Use(WebApplication app, string root, ThemeSelection? selection, ILogger logger)
    {
        app.Use(async (context, next) =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) || !context.Request.Path.Equals(Path, StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            var status = StatusCodes.Status200OK;
            byte[] body = [];
            if (selection is not null)
            {
                var read = ThemeFiles.Read(root, selection);
                if (read.Theme is { } theme) body = new UTF8Encoding(false).GetBytes(theme.Text);
                else
                {
                    status = StatusCodes.Status422UnprocessableEntity;
                    foreach (var d in read.Diagnostics) logger.LogWarning("theme.css refused: {Diagnostic}", d.ToString());
                }
            }

            var response = context.Response;
            response.StatusCode = status;
            response.ContentType = ContentType;
            response.Headers.CacheControl = CacheControl;
            response.Headers["X-Content-Type-Options"] = ContentTypeOptions;
            response.ContentLength = body.Length;
            if (body.Length > 0) await response.Body.WriteAsync(body, context.RequestAborted);
        });
    }
}
