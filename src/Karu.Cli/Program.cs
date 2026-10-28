const string usage = """
    Usage: karu <command>

    Commands:
      validate <model-dir>
      migrations add <name> --model <model-dir>
      migrate --model <model-dir>
    """;

Console.Error.WriteLine(usage);
return 2;
