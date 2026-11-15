namespace Karu.DevIdentityServer;

/// <summary>Entry point of the development OpenID Connect server (add-oidc-sign-in design D11). No top-level statements, so a test project can host it beside the runtime's global <c>Program</c>.</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            var options = DevServerOptions.Parse(args, Environment.GetEnvironmentVariable);
            var app = DevServerHost.Build(options, args);
            app.Run();
            return 0;
        }
        catch (DevServerStartupException e)
        {
            foreach (var message in e.Messages) Console.Error.WriteLine(message);
            return e.ExitCode;
        }
    }
}
