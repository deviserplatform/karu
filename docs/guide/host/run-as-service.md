# Running the runtime as a service

On a server, `karu-runtime` should start at boot, run as its own unprivileged user, and restart if it stops. Karu has no service manager of its own; this page shows how to run it under systemd on Linux, launchd on macOS, and Task Scheduler on Windows. The examples assume the layout from the [Overview](overview.md#what-runs-where): the bundle under `/opt/karu/current`, the app checkout in `/srv/backoffice`, the database and working directory in `/var/lib/karu`.

Three rules apply on every platform:

- **Give the process a small working directory of its own.** ASP.NET Core watches the working directory and everything under it for `appsettings.json` changes. On Linux, started from `/`, the runtime crashes with `Stack overflow.` Service managers start programs in `/` (on Windows, often `C:\Windows\System32`) unless you set a directory, so always set it, or pass `--contentRoot`.
- **Use absolute paths** for `--model`, `--database` and `--web-root`. Relative paths are resolved against the working directory.
- **Keep secrets out of world-readable files.** Put them in a file only the service user can read.

The runtime writes its log to standard output, stops cleanly on Ctrl+C or SIGTERM, and exits with 2 or 3 when its configuration or database is wrong (see [Configuration](configuration.md#exit-codes)). Restarting does not fix those; the systemd example below does not restart on them.

## Linux: systemd

Create the user and folders, and the environment file:

```bash
sudo useradd --system --create-home --home-dir /var/lib/karu --shell /usr/sbin/nologin karu
sudo install -d -o root -g karu -m 750 /etc/karu
sudo install -o root -g karu -m 640 /dev/null /etc/karu/backoffice.env
sudoedit /etc/karu/backoffice.env
```

```bash
# /etc/karu/backoffice.env
ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
Identity__Authority=https://login.example.com/realms/karu
Identity__ClientId=karu-backoffice
KARU_OIDC_CLIENT_SECRET="<the client secret>"
# PostgreSQL instead of SQLite:
# KARU_DATASOURCE=postgres
# KARU_POSTGRES_CONNECTION="Host=db.internal;Port=5432;Username=backoffice;Password=...;Database=backoffice"
```

The home directory matters: ASP.NET Core keeps its data-protection keys, which protect the sign-in and antiforgery cookies, under the service user's profile (`/var/lib/karu/.aspnet/DataProtection-Keys`).

Create `/etc/systemd/system/karu-backoffice.service`:

```ini
[Unit]
Description=Karu backoffice
After=network-online.target
Wants=network-online.target

[Service]
User=karu
Group=karu
WorkingDirectory=/var/lib/karu
EnvironmentFile=/etc/karu/backoffice.env
ExecStart=/opt/karu/current/bin/karu-runtime --model /srv/backoffice --database /var/lib/karu/backoffice.db --urls http://127.0.0.1:5180
Restart=on-failure
RestartSec=5
RestartPreventExitStatus=2 3

[Install]
WantedBy=multi-user.target
```

Apply the migrations as the service user, then start the service and follow its log:

```bash
sudo -u karu /opt/karu/current/bin/karu migrate /srv/backoffice --database /var/lib/karu/backoffice.db
sudo systemctl daemon-reload
sudo systemctl enable --now karu-backoffice
journalctl -u karu-backoffice -f
```

The service user needs read access to `/srv/backoffice` (including the extension build output) and write access to `/var/lib/karu`. An `appsettings.json` in `/var/lib/karu` is read too; it is a good place for log levels (see [Configuration](configuration.md#settings-and-secrets)).

**Model commit.** The runtime runs `git` in the model folder as the service user. If the checkout belongs to another user, git refuses to work in it and the log shows `... is not inside a Git repository; model commit is unknown.` Either allow the folder for git, or set the commit at deploy time:

```bash
sudo git config --system --add safe.directory /srv/backoffice
# or, in /etc/karu/backoffice.env, written by your deploy script:
KARU_MODEL_COMMIT=<output of git -C /srv/backoffice rev-parse HEAD>
```

## macOS: launchd

Release binaries are not signed. Clear the quarantine flag on the unpacked bundle once, or macOS refuses to run it:

```bash
sudo xattr -dr com.apple.quarantine /usr/local/karu/karu-0.1.0-osx-arm64
```

A launchd plist is readable by every local user, so keep secrets in an environment file and start the runtime through a small script. `/usr/local/karu/current` is a link to the unpacked bundle, as on Linux. Create `/usr/local/karu/run-backoffice.sh` (mode 755) and `/usr/local/karu/backoffice.env` (owned by the service user, mode 600, same contents as the Linux example; keep the double quotes, since the script reads the file as shell code):

```bash
#!/bin/sh
set -a
. /usr/local/karu/backoffice.env
set +a
exec /usr/local/karu/current/bin/karu-runtime --model /Users/Shared/backoffice \
  --database /usr/local/var/karu/backoffice.db --urls http://127.0.0.1:5180
```

Create the folders for the database and the log, owned by the user the runtime runs as (here an existing user `karu`):

```bash
sudo mkdir -p /usr/local/var/karu /usr/local/var/log
sudo chown karu /usr/local/var/karu
```

Create `/Library/LaunchDaemons/com.example.karu-backoffice.plist` (owned by `root:wheel`, mode 644):

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>             <string>com.example.karu-backoffice</string>
  <key>UserName</key>          <string>karu</string>
  <key>WorkingDirectory</key>  <string>/usr/local/var/karu</string>
  <key>ProgramArguments</key>
  <array><string>/usr/local/karu/run-backoffice.sh</string></array>
  <key>RunAtLoad</key>         <true/>
  <key>KeepAlive</key>         <dict><key>SuccessfulExit</key><false/></dict>
  <key>StandardOutPath</key>   <string>/usr/local/var/log/karu-backoffice.log</string>
  <key>StandardErrorPath</key> <string>/usr/local/var/log/karu-backoffice.log</string>
</dict>
</plist>
```

```bash
sudo launchctl bootstrap system /Library/LaunchDaemons/com.example.karu-backoffice.plist
sudo launchctl kickstart -k system/com.example.karu-backoffice   # restart after a deploy
```

`KeepAlive` with `SuccessfulExit` false restarts the runtime when it exits with an error, including exit codes 2 and 3, so watch the log after a deploy.

## Windows

`karu-runtime.exe` is a console program. It does not implement the Windows service protocol, so registering it directly with `sc.exe create` does not work: the service manager waits for a start signal that never comes and stops it. Run it from Task Scheduler at startup instead. If you need a real Windows service, an open-source service wrapper can host the console program; Karu does not ship or require one.

Release binaries are not signed, so Windows SmartScreen may ask for confirmation the first time (see [Install](../install.md)).

Create the folders `C:\karu\data` and `C:\karu\logs`, then a start script, `C:\karu\run-backoffice.cmd`, and make it readable only by administrators and the service account, since it sets the secret:

```bat
@echo off
set "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true"
set "Identity__Authority=https://login.example.com/realms/karu"
set "Identity__ClientId=karu-backoffice"
set "KARU_OIDC_CLIENT_SECRET=<the client secret>"
C:\karu\current\bin\karu-runtime.exe --model C:\apps\backoffice --database C:\karu\data\backoffice.db ^
  --contentRoot C:\karu\data --urls http://127.0.0.1:5180 >> C:\karu\logs\backoffice.log 2>&1
exit /b %ERRORLEVEL%
```

Register it to run at startup as a dedicated local account (here `karu-svc`), with no time limit (Task Scheduler stops tasks after 72 hours by default):

```powershell
$action    = New-ScheduledTaskAction -Execute "C:\karu\run-backoffice.cmd" -WorkingDirectory "C:\karu\data"
$trigger   = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId "karu-svc" -LogonType S4U
$settings  = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero)
Register-ScheduledTask -TaskName "Karu backoffice" -Action $action -Trigger $trigger `
  -Principal $principal -Settings $settings
Start-ScheduledTask -TaskName "Karu backoffice"
```

Task Scheduler is not a supervisor: check `C:\karu\logs\backoffice.log` after every start, and start the task again if the runtime stopped. Before you migrate or upgrade, stop it with `Stop-ScheduledTask -TaskName "Karu backoffice"`, then check with `Get-Process karu-runtime` that the runtime has exited (end it with `Stop-Process -Name karu-runtime` if not). A junction keeps the path stable across Karu versions: `New-Item -ItemType Junction -Path C:\karu\current -Target C:\karu\karu-0.1.0-win-x64`.
