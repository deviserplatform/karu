Karu {version} ({rid})

Karu turns a YAML model into a database, an HTTP API and a web UI.

  bin/karu            the CLI: validate, test, ui, migrations add|check, migrate
  bin/karu-runtime    the runtime: serves the model's API and the web app in web/
  web/                the built web app (the runtime serves it by default)
  schemas/            JSON Schemas for the model files, for editor settings
  LICENSE             MIT
  Microsoft.Data.SqlClient.SNI.LICENSE.txt
                      licence terms of the SQL Server driver's native library (Windows bundles only)

Quick start, from this folder, with a model folder such as samples/backoffice:

  bin/karu validate <model>
  bin/karu migrate <model>
  ASPNETCORE_ENVIRONMENT=Development bin/karu-runtime --model <model> --urls http://localhost:5180

Then open http://localhost:5180. Both executables print their version with --version.

C# extensions are built with the .NET 10 SDK against the Karu.Extensions.* NuGet packages attached to the same
release. User guide: https://github.com/karthicksundararajan/karu/tree/main/docs/guide
