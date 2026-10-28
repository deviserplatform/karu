namespace Karu.Runtime;

/// <summary>Adds <c>X-Karu-Model-Commit</c> to every <c>/api/</c> response and opens a <c>ModelCommit</c> logging scope for every request.</summary>
public sealed class ModelCommitMiddleware(RequestDelegate next, ILogger<ModelCommitMiddleware> logger, string commit)
{
    public const string HeaderName = "X-Karu-Model-Commit";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.OnStarting(static state =>
            {
                var (ctx, value) = ((HttpContext, string))state;
                ctx.Response.Headers[HeaderName] = value;
                return Task.CompletedTask;
            }, (context, commit));
        }
        using (logger.BeginScope(new Dictionary<string, object> { ["ModelCommit"] = commit }))
            await next(context);
    }
}
