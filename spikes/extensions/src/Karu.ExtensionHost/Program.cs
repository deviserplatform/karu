// Out-of-process extension host: args = <modelRoot> <extension.dll>.
// Protocol: first line {"ready":..}, then one HostResponse line per HostRequest line. Exits on stdin EOF.
// It reuses the in-process invoker, so contracts and extension code are identical on both paths.
using System.Text.Json;
using Karu.Runtime;

var stdout = Console.Out;
Console.SetOut(Console.Error); // extension Console.WriteLine must not corrupt the protocol
InProcessInvoker invoker;
try
{
    var model = AppModel.LoadDirectory(args[0]);
    var set = ExtensionLoader.Load(model, args[1], collectible: false);
    invoker = new InProcessInvoker(model, set);
    stdout.WriteLine(JsonSerializer.Serialize(new HostReady(true, set.Contracts.ToList(), []), Json.Options));
}
catch (ExtensionLoadException e)
{
    stdout.WriteLine(JsonSerializer.Serialize(new HostReady(false, [], e.Errors), Json.Options));
    return 2;
}
stdout.Flush();

while (Console.In.ReadLine() is { } line)
{
    HostResponse response;
    var request = JsonSerializer.Deserialize<HostRequest>(line, Json.Options)!;
    try
    {
        response = new HostResponse(request.Id, await invoker.InvokeAsync(request.Contract, request.Input), null);
    }
    catch (Exception e)
    {
        response = new HostResponse(request.Id, null, e is ExtensionInvocationException ? e.InnerException?.Message ?? e.Message : e.Message);
    }
    stdout.WriteLine(JsonSerializer.Serialize(response, Json.Options));
    stdout.Flush();
}
return 0;
