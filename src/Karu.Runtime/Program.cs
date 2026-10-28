using Karu.Runtime;

try
{
    var options = RuntimeOptions.Parse(args, Environment.GetEnvironmentVariable);
    var app = RuntimeHost.Build(options, args);
    app.Run();
    return 0;
}
catch (RuntimeStartupException e)
{
    foreach (var message in e.Messages) Console.Error.WriteLine(message);
    return e.ExitCode;
}

public partial class Program;
