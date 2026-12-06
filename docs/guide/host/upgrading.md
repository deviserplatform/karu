# Deploying changes and upgrading Karu

This page covers the two kinds of change a running Karu application gets: a new version of your model (YAML, migrations and extensions), and a new version of Karu itself. Both follow the same pattern: back up, prepare the new files next to the running ones, stop the runtime, migrate, start. The runtime never applies a change while it runs; it reads the model, and checks the migrations, only when it starts ([ADR 0010](../../adr/0010-applying-model-changes.md)).

The commands use the layout from the [Overview](overview.md#what-runs-where) and the systemd service from [Run as a service](run-as-service.md). On Windows, use `Stop-ScheduledTask` and `Start-ScheduledTask` instead of `systemctl`.

## Deploying a model change

1. **Back up the database** (see [Databases](databases.md#backups)).

2. **Update the checkout** to the commit you are deploying:

   ```bash
   cd /srv/backoffice
   git fetch && git checkout <commit-or-tag>      # or: git pull
   ```

3. **Build the extension projects.** Every project under `extensions/` must be built again after its sources change. The build machine needs the .NET 10 SDK (see [Extensions](../build/extensions.md)):

   ```bash
   dotnet build extensions/Catalogue.Extensions -c Release
   dotnet build extensions/Customers.Extensions -c Release
   ```

   The runtime loads `bin/Release/net10.0/<Project>.dll` or `bin/Debug/net10.0/<Project>.dll`, whichever is newer. A DLL that is older than a source file of its project is only a warning (`KARU913`): the runtime starts and runs the old code. Treat that warning as an error on a server.

4. **Check the model and its migrations** with the CLI of the Karu version you run:

   ```bash
   /opt/karu/current/bin/karu validate /srv/backoffice        # model is valid, with no KARU913 warning
   /opt/karu/current/bin/karu migrations check /srv/backoffice  # migrations match the model
   ```

   `migrations check` exits with 1 and lists the differences when the migration scripts do not match the model. Fix that in the app repository, not on the server (see [Migrations](../build/migrations.md)).

5. **Stop, migrate, start:**

   ```bash
   sudo systemctl stop karu-backoffice
   sudo -u karu /opt/karu/current/bin/karu migrate /srv/backoffice --database /var/lib/karu/backoffice.db
   sudo systemctl start karu-backoffice
   ```

   Stop first: the running runtime was built for the old schema, and it checks migrations only at startup.

6. **Check the stamp.** The runtime should report the commit you deployed, without `-dirty`:

   ```bash
   curl -si http://127.0.0.1:5180/api/session | grep -i x-karu-model-commit
   ```

**Going back.** `karu migrate` only applies scripts; there is no command that undoes one. To return to the previous version, stop the runtime, restore the backup from step 1, check out the previous commit, rebuild its extensions and start.

## Upgrading Karu

Install the new release next to the old one, so that switching back is a matter of changing one link.

1. **Download and verify** the bundle for your platform and `SHA256SUMS.txt` from the same release (see below).

2. **Unpack it next to the current version:**

   ```bash
   cd /opt/karu
   tar -xzf ~/karu-0.2.0-linux-x64.tar.gz       # creates karu-0.2.0-linux-x64/
   ```

   On macOS, clear the quarantine flag on the new folder (`xattr -dr com.apple.quarantine <folder>`).

3. **Rebuild the extensions against the matching SDK.** In an app repository, extension projects reference the `Karu.Extensions.*` NuGet packages, which are attached to each release. Update the package version in your app repository to the new Karu version, rebuild, and commit (see [Extensions](../build/extensions.md)). Then deploy that commit as in steps 2 and 3 above.

4. **Validate with the new CLI** before switching:

   ```bash
   /opt/karu/karu-0.2.0-linux-x64/bin/karu validate /srv/backoffice
   /opt/karu/karu-0.2.0-linux-x64/bin/karu migrations check /srv/backoffice
   ```

5. **Back up the database.** The new runtime may add platform migrations to the `karu_*` tables the first time it starts, and an older runtime does not undo them.

6. **Switch and start:**

   ```bash
   sudo systemctl stop karu-backoffice
   sudo ln -sfn /opt/karu/karu-0.2.0-linux-x64 /opt/karu/current
   sudo -u karu /opt/karu/current/bin/karu migrate /srv/backoffice --database /var/lib/karu/backoffice.db
   sudo systemctl start karu-backoffice
   /opt/karu/current/bin/karu-runtime --version
   ```

   On Windows, point the junction at the new folder: `Remove-Item C:\karu\current; New-Item -ItemType Junction -Path C:\karu\current -Target C:\karu\karu-0.2.0-win-x64`.

To go back, stop the runtime, point the link at the old folder, restore the backup from step 5, deploy the commit with the old package version and start.

## Moving the platform tables into a schema

A PostgreSQL install that has run without `platformSchema` keeps its platform tables in the connection's current schema, usually `public`. Setting `platformSchema` afterwards does not move them: the runtime would create a second set in the new schema and the application would lose its users, audit trail and approvals. Instead, the runtime (and `karu migrate`) refuses to start, before it writes anything, and prints the steps to move the tables:

```text
platform tables exist in schema 'public', but data source 'postgres' sets platformSchema 'karu'.
Move them before starting (one transaction, with the runtime stopped):
  CREATE SCHEMA IF NOT EXISTS "karu";
  ALTER TABLE "public"."karu_approval_assignment" SET SCHEMA "karu";
  ... (one line per found table, ordered by name)
or remove platformSchema to keep them where they are.
```

To opt in:

1. Back up the database (see [Databases](databases.md#backups)).
2. Add `platformSchema: karu` to the data source and deploy that change (see [Deploying a model change](#deploying-a-model-change)). Do not start the runtime yet.
3. Stop the runtime. Run `karu migrate`; it prints the message above with one `ALTER TABLE` line for each platform table and journal found, and exits with 1.
4. Run the printed statements in one transaction, for example in `psql` between `BEGIN;` and `COMMIT;`.
5. Run `karu migrate` again, then start the runtime.

If the new schema already holds `karu_platform_migrations`, the install has two platform histories and the message says so:

```text
platform history exists in both schema 'public' and schema 'karu': data source 'postgres' sets platformSchema 'karu', and schema 'karu' already holds karu_platform_migrations.
Merging the two histories is a manual decision; no steps are given.
```

Nothing is moved for you in that case. Decide which history is the real one, with a backup at hand.

**Removing the setting is not detected.** If you delete `platformSchema` from an install that uses it, Karu looks for its tables in the current schema, finds none and creates a new set there; the old schema is not inspected. Move the tables back yourself first (`ALTER TABLE ... SET SCHEMA`), or keep the setting.

## Verifying a download

Each release lists the SHA-256 of every file in `SHA256SUMS.txt`. The binaries are not signed, so this checksum is how you confirm that the archive is the one that was published.

Linux, in the folder that holds the downloads:

```bash
sha256sum -c --ignore-missing SHA256SUMS.txt     # karu-0.2.0-linux-x64.tar.gz: OK
```

macOS:

```bash
shasum -a 256 karu-0.2.0-osx-arm64.tar.gz
grep karu-0.2.0-osx-arm64.tar.gz SHA256SUMS.txt   # the two hashes must be equal
```

Windows (PowerShell):

```powershell
$expected = (Select-String -Path .\SHA256SUMS.txt -Pattern "karu-0.2.0-win-x64.zip").Line.Split(" ")[0]
(Get-FileHash .\karu-0.2.0-win-x64.zip -Algorithm SHA256).Hash -eq $expected   # True
```
