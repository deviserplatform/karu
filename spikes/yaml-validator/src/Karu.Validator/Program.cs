using Karu.Validator;

if (args.Length < 2 || args[0] != "validate")
{
    Console.Error.WriteLine("usage: dotnet run -- validate <app-folder>");
    return 2;
}
var folder = args[1];
if (!Directory.Exists(folder))
{
    Console.Error.WriteLine($"folder not found: {folder}");
    return 2;
}

var diags = ModelValidator.Validate(folder);
foreach (var d in diags) Console.WriteLine(d);
var errors = diags.Count(d => d.Severity == Severity.Error);
var warnings = diags.Count - errors;
Console.WriteLine(errors == 0 && warnings == 0 ? "model is valid" : $"{errors} error(s), {warnings} warning(s)");
return errors > 0 ? 1 : 0;
