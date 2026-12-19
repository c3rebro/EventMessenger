# Notes for certification

*Partner Center: Submission options > Notes for certification (max. 2000 characters; the short version is below, the rest is background for you).*

## Short version (paste into Partner Center)

```
EventMessenger is a notification companion for the SimonsVoss LSM (Locking System Management) software. LSM starts a small program (event_cmd.exe, the "connector") for every lock event; EventMessenger receives it through a local named pipe and sends Telegram messages, e-mails or relay commands. No account or login is needed. The testers' machines will not have LSM installed, so the app has a built-in event simulator.

How to test without LSM:
1. Start the app. Because LSM's folder (C:\ProgramData\SimonsVoss\LockSysMgr\config) does not exist, no connector hint is shown. Options > Connector... shows that LSM's folder is missing; nothing is installed or written outside the app's storage unless you press "Install" there.
2. Help > Send test event... : choose a sample (for example "Unlocking") and press Send. Result: "Sent: EventMessenger accepted the message." This goes through the same pipe as the real connector.
3. Help > Open data folder, open log\log.txt: the line "LSM event ... received, 0 matching rule(s)" shows that the event was processed.
4. To see a rule fire: right-click the empty list > Add new Event... and set up an unlocking event; right-click the new row > Add or Edit Response... and add a response (for example a KMTronic relay with host 127.0.0.1). Send the sample again: the log shows the matching rule and what the response did (a connection error, because no device listens). Telegram and e-mail responses need your own bot token or SMTP server.
5. Options > Start with Windows switches the startup task (off by default).
6. Closing the window asks whether to keep running in the notification area; File > Exit ends the app.

The restricted capability runFullTrust is explained in the dedicated field.
```

## Background for you (not pasted)

### Why a tester cannot see more

The visible outcome of a rule is a message in Telegram, an e-mail or a relay click: three things a certification tester has no accounts for. The simulator plus the log is the independent proof that the chain works; a tester who wants more can use a bot token of their own (the Telegram dialog explains how to create one).

### The connector in LSM's folder

- The program writes `event_cmd.exe` into `C:\ProgramData\SimonsVoss\LockSysMgr\config` **only when the user presses Install** in the connector dialog (once, a one-time hint offers it if LSM's folder exists). It never creates that folder, and never touches anything else in it. Updating the connector with a new version of the app happens only if the user installed it before. *Remove* restores the folder (an `event_cmd.exe` of another program that was there is kept as `event_cmd.exe.original` and put back).
- MSIX has no uninstall hook, so uninstalling the app leaves the connector in LSM's folder. The privacy policy and the dialog say so; the connector is harmless without the app (it only appends the event to `event_cmd_exe.txt` next to itself and exits).
- The copy is a plain, **unsigned** exe, and Smart App Control (Windows 11 only) has **no exception list**: it blocks a program that is not signed by a trusted publisher and not well known to Microsoft. The program therefore checks for it: the connector dialog shows a warning when Smart App Control is on or evaluating (with the way out: switch it off, or an App Control for Business policy for the file's SHA-256 on a company PC) and starts the installed connector once without arguments as a test (exit code 3 = it runs); at every program start the same test runs and a tray balloon appears when Windows blocks the connector. The only real fix is a code-signed `event_cmd.exe` (a certificate the owner has decided not to buy); sign it with `signtool` before `tools\build-msix.ps1` if that changes. Windows Server has no Smart App Control, and the planned service for LSM Business and above (see `REFACTOR_PLAN.md`) runs there.
- Why not "install into LSM's folder by the package": a package cannot write outside its own folders at install time, and files that the *app* writes there are real files (verified), which is why the app does the copy on request.

### Where the data is

`%LOCALAPPDATA%\EventMessenger` as seen by the app is redirected by Windows into the package's private storage (`%LOCALAPPDATA%\Packages\<package family>\LocalCache\Local\EventMessenger`). *Help > Open data folder* opens the right one.

### Start with Windows

The startup task is declared `Enabled="false"`; the user switches it on in the Options menu or in Settings > Apps > Startup. If the user (or a policy) switched it off, the menu item is disabled and says where to change it. On a start by the startup task the app starts without a window in the notification area; if Windows does not report the start reason the window is simply shown.

### Running WACK yourself

`appcert.exe` needs an elevated shell and an installable (signed, trusted) package; see the command in [README.md](README.md). The things it is most likely to flag: the unsigned executables of the self-contained .NET runtime (fine for Store packages, which Microsoft signs on ingestion), and the x86 connector in an x64 package (a data file, not code the package runs).

### Other points a reviewer may ask about

- *Network:* outbound HTTPS to api.telegram.org, SMTP to the user's server, HTTP to the user's relays on the local network; nothing inbound except the local named pipe `EA2pipe` (default access: the user who runs the app; "Allow all local users to send events" opens it to other local accounts and is off).
- *Start a program* (response type) is off until the user switches it on, runs only programs approved by file hash, never through a shell, and kills them after a timeout. It exists because users want to trigger their own scripts or tools from a door event.
- *Content:* the app has none of its own; it relays text that the user composed.
