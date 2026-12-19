# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

EventMessenger adds notifications to the SimonsVoss **LSM (Locking System Management) Basic Online** software. LSM's "Simplified Event Management" can only launch an external command when a lock event occurs (unlocking, door opened/closed/too long open, input change, ...). EventMessenger is the receiving side: it turns those events into Telegram messages, e-mails, KMTronic web-relay switching, etc. Door-monitoring events only arrive if the lock hardware supports them.

The app has run on the owner's own server for years. It predates AI tooling and has never been refactored. Current goals are a code review and refactor (bugs, code style), then publishing to the **Microsoft Store**.

**It has never been used by customers, so breaking changes are acceptable and backward compatibility is not a goal.** The `database.xml` / `settings.xml` formats, the legacy WiX installer, `arc.exe`, the self-updater and the pipe protocol between `event_cmd.exe` and the app (including its handshake token) may all be changed or deleted. The only hard external contract is what **LSM** does: it runs `event_cmd.exe` from its config folder and passes the `;`-separated argument string described below. The owner's server instance has its own `database.xml`; recreate it or migrate it by hand if the schema changes.

Characterization tests for the legacy logic exist in `tests/` (see Build); there is no linter and no `.editorconfig`. Code is Windows-only. UI strings and many comments are German/English mixed.

**Roadmap and status:** `REFACTOR_PLAN.md` (phases 0-3 are done: snapshot + MSIX spike, characterization tests, dead-code purge, net10 port with Core library and JSON configuration; next is phase 4, the pipe server and `event_cmd` rewrite).

## Build

SDK-style projects on `net10.0-windows10.0.19041.0` (WPF); .NET SDK 10 is installed, so plain `dotnet build` / `dotnet test` work. Only `event_cmd` (C++) needs Visual Studio's MSBuild, which is not on PATH: `C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe`.

```powershell
# app and tests (default globbing: new .cs/.xaml files are picked up automatically)
dotnet build src\EventMessenger.App -c Release

# connector (not verified here)
MSBuild.exe event_cmd\event_cmd.vcxproj -p:Configuration=Release -p:Platform=Win32   # needs VS C++ workload, v143 toolset, static MFC
```

- `EventMessenger.sln` (root) lists Core, the app, the tests and `event_cmd`. Build the .NET projects by path (`dotnet` cannot build the C++ project that is also in the solution).
- NuGet: plain PackageReference (global package cache); there is no `packages` folder any more.
- The only vendored code left is `src\EventMessenger.App\3rdParty\MVVMDialogs` and `3rdParty\Presenters` (the dialog framework behind the `{x:Type vm:...}` resources in `App.xaml`).

**Tests** (`tests/EventMessenger.Tests`, xUnit on net10, 145 tests): they pin down the *legacy* behaviour that the refactor must reproduce or change deliberately. Tests named `Quirk_*` document behaviour that is probably unintended. Run:

```powershell
dotnet test tests\EventMessenger.Tests -c Release   # add --filter "FullyQualifiedName~Scheduler" to select
```

The tests reach pure seams that were moved *unchanged* out of the WPF-bound code (`internal`, exposed via `InternalsVisibleTo`): `EventObjectHandler.BuildDynamicEvent` (LSM message -> event), `CountMatches` (rule vs event, number of response firings), `RenderTelegramMessage`/`RenderEmailMessage` (`$placeholders`), `Scheduler.IsOnTime(DateTime now)`. `tests/.../TestData/legacy/*.xml` are sanitized copies of the owner's real server databases (made by `tools/sanitize-legacy-database.ps1`, which refuses to write a file that still contains an original value). The raw server copy with real tokens lives **outside the repo** in `C:\dev\_private\SERVER_COPY` - never commit it, never print its tokens. Assumption not yet verified: the exact shape of a real `WNGetStatCMD` message (the tests use `1;0;ADDR:0x0048;RSSI:-70;BATT:3012;TMPC:21.5;`).

To exercise the pipeline without LSM, enable the debug console (`hasDebugConsole` in `%LOCALAPPDATA%\EventMessenger\settings.xml`). `PipeServer.ShowConsole` then offers canned LSM events (options 1-13, `G1`) and injects them into the same Messenger path as real events.

Command-line switches of the app: `runSilent` (start minimised to tray, used by the autostart entry), `IAmNotified_DoUpdate` (second launch by the updater flow). A named mutex (`"App"`) enforces a single instance.

## Architecture

Layout: `src/EventMessenger.Core` (net10.0, no UI: configuration model, JSON store, legacy import), `src/EventMessenger.App` (WPF), `tests/EventMessenger.Tests`, `event_cmd` (C++). Paths below are relative to `src/EventMessenger.App/` unless they start with `src/` or `event_cmd/`.

Three executables cooperate. The data path is:

```
LSM  --launches-->  event_cmd.exe  --named pipe "EA2pipe"-->  EventMessenger.exe (PipeServer)
                    (C++/MFC)                                       |
                                                    WeakReferenceMessenger (PipeServerMessage)
                                                                    v
                                              EventObjectHandler.EventComparer
                                                                    v
                                          matching Responses (Telegram / E-Mail / KMTronic / ...)
```

1. **`event_cmd/` (C++)**: `event_cmd.exe` has to be placed in `C:\ProgramData\SimonsVoss\LockSysMgr\config` where LSM finds and runs it. LSM passes one `;`-separated argument string: `version;eventId;date;wnAddr;serNumb;param1;param2;param3;saName;lockName;transName;`. event_cmd connects to the pipe and forwards the string terminated with `\r`. If the pipe is unreachable it only writes `event_cmd_exe.txt` next to itself. Careful: `ConnectToPipeServer` returns `false` on **success** and `true` on failure.
2. **`DataAccessLayer/PipeServer.cs`**: a `BackgroundWorker` hosts a single-instance `NamedPipeServerStream` and is re-armed in `ServerFinished`. It publishes each message as a `PipeServerMessage` (`Messages/Messages.cs`) through the CommunityToolkit `WeakReferenceMessenger`. A fixed handshake token is written to the client first; the same literal is hard-coded in `event_cmd/Main.cpp` and the two must change together.
3. **`Model/EventObjects/EventObjectHandler.cs`** subscribes in `Register()` (called from `MainWindowViewModel`). It splits the string on `;`, maps field `[1]` onto the `EventType` enum (`DataAccessLayer/Constants.cs`; values mirror LSM's event ids) and builds a transient "dynamic" `EventObjectModel`. `EventComparer` compares it with every enabled user-defined "static" event. `"$dont care"` is the wildcard in static events. Each match queues that event's `ResponseObjectModel`s, which are filtered by their optional `Scheduler` (time windows) and then executed. Message templates use `$lockname`, `$transpondername`, `$datetime`, etc.
4. **Responses** (`Model/ResponseObjects/`, `Service/TelegramBotService.cs`): `TelegramBotObjectModel` (Telegram.Bot 16, with its own admin/registered-user approval flow), `EMailResponseObjectModel` (SMTP), `KMTronicModel`/`RelayContact` (HTTP calls to KMTronic web relays). `RunAppModel` has a config dialog but `EventComparer` has no branch that executes it.

### UI layer

WPF + CommunityToolkit.Mvvm; `App.Services` (Microsoft.Extensions.DependencyInjection) creates the main view model and `ViewModelLocator.Main` exposes it to XAML (only `MainWindowViewModel` is registered). `MainWindowViewModel` is the god-object: it gets the `ConfigService` injected and creates the mutex, `PipeServer`, `EventObjectHandler` and the tray icon (Hardcodet `TaskbarIcon`, resource key `TrayNotifyIcon` in `App.xaml`, which handlers also look up directly).

Dialogs use the vendored MVVMDialogs pattern: each dialog ViewModel type is mapped to its View by a resource keyed `{x:Type vm:...}` in `App.xaml`. **A new dialog needs an `App.xaml` entry**. Event/response editors each have a `*Dialog.xaml` plus a `*DialogDataGrid.xaml` (the grid is a separate UserControl).

All UI text comes from `Resources/Manifest.de.resx` and `Manifest.en.resx` via `ResourceLoader.getResource(key)`. The language is `ConfigService.Settings.Language`, and a key must exist in both files (`EmbeddedResourceTests` checks parity). A few strings (file dialog filters, some error captions) are still hard-coded English.

### Persistence (all under `%LOCALAPPDATA%\EventMessenger\`)

- **`config.json`** (types in `src/EventMessenger.Core/Configuration`): the whole configuration - settings, Telegram bots with their registered users, event rules with their responses - as plain `AppConfig` objects with a schema version. `ConfigStore` writes it atomically (temp file + replace, the previous version stays as `config.json.bak`). Bot tokens and passwords are `Secret`s, stored as DPAPI-protected `enc:v1:...` values bound to the Windows account. A secret that cannot be decrypted becomes a warning and an empty value; a damaged or newer file switches saving off (`ConfigService.LoadError`) and is never overwritten.
- The editing models the dialogs bind to (`EventObjectModel` and friends in `Model/`) are **not** the file format: `Model/ConfigMapper.cs` converts in both directions (a wildcard is `null` in the config and the literal `"$dont care"` in the editing models). All responses of one bot share one user list instance.
- `Service/ConfigService.cs` owns loading and saving. The configuration is saved whenever a dialog closes, after deleting a rule and when the program ends. "Open" reads a `config.json` or a legacy `database.xml`; "Save As" exports a `.json`. On the first start without `config.json`, an existing `database.xml`/`settings.xml` of the original program is imported automatically (`src/EventMessenger.Core/Legacy/LegacyDatabaseImporter.cs`: XML read with LINQ to XML, old SMTP passwords decrypted with a port of the original AES/HMAC scheme); the old files are left untouched.
- The engine reacts to `EventObjectHandler.Rules` (a thread-safe `RuleSet`) that follows the grid, so rule changes are live at once and processing works on a snapshot.
- `log\log.txt` (`LogWriter`: complete time-stamped lines, rotated at 1 MB to `log.1.txt`).

### Updates, autostart, installer: removed

The self-updater (RedCell, DotNetZip), `arc.exe` (autostart through the `Run` key), the WiX installer, the `.chm` help launcher and the vendored Itinerary/Quartz/ANTLR scheduler were deleted. Updates and autostart will come from MSIX (Store updates, `desktop:StartupTask`). `Scheduler` is now plain date arithmetic; `tests/.../SchedulerTests.cs` records the two deliberate behaviour changes against the old implementation (windows no longer apply before their Begin, "monthly" is a calendar-month recurrence).

**Legacy server build:** the build still running on the owner's server contains the old updater. Its update host's domain is parked at a domain marketplace, and the updater follows redirects over plain HTTP with TLS validation disabled process-wide. On that server `autoCheckForUpdates` must be `False` in `%LOCALAPPDATA%\EventMessenger\settings.xml` (~7,000 of ~7,900 lines of its log are failed update checks).

## Microsoft Store considerations

The self-updater, `arc.exe` and the MSI are already gone. What is left to design for MSIX:
- Autostart: use `desktop:StartupTask`; it passes no arguments, so the old `runSilent` flag cannot be used to start minimized.
- `event_cmd.exe` must live in LSM's `C:\ProgramData\SimonsVoss\LockSysMgr\config` (LSM finds it by convention; `lsm.ini` has no setting for it) and talks to the app over a named pipe. Per Microsoft's MSIX docs, a full-trust packaged app's writes outside the package and outside the `AppData` folders are not virtualized and succeed if the user has permission. On the dev machine the LSM installer grants `Users` FullControl on that folder, so the packaged app can copy the exe itself at runtime without elevation. This is **proven** by the phase-0 spike (`spikes/msix-probe/RESULTS.md`): the copy was a real file visible to unpackaged processes and a pipe hosted by the packaged app was reachable from the copied exe. Still untested: other accounts/sessions, Smart App Control enforcement, StartupTask detection, WACK. **Do not** let an MSI-to-MSIX conversion map the exe to `VFS\Common AppData\...`: that only overlays the packaged app's own view and LSM would not see it. The `unvirtualizedResources` capability is not needed (it only concerns `AppData`/`HKCU`) and Store approval for it is unlikely.

## Known hazards (as of this review)

- **Telegram is the old design** (Telegram.Bot 16 event polling, removed in v17; rewrite planned in phase 5): a rejected token is retried without back-off (thousands of log lines per minute), each event may start another `getUpdates` loop for the same token, the admin approval buttons carry no callback data (approving a user cannot work), and `.Single()`/`async void` appear throughout `TelegramBotService`. The unhandled-exception handler in `App.xaml.cs` only keeps these from ending the program.
- `EventObjectModel.Equals` is overloaded as the *matching* function (bidirectional case-insensitive substring match), not as identity (only `ReferenceEquals` is special-cased); the tests named `Quirk_*` document the surprises.
- Pipe errors call `Environment.Exit(0)`; `PipeServer` is single-instance and decodes bytes as Latin-1 (phase 4 rewrites it together with `event_cmd`).
- Namespaces are inconsistent (`RFiDGear.Model` for `EventAndTaskService` was copied from another project). The editing models still carry XmlSerializer attributes; only the tests need them (they write legacy XML with the original classes).
- `EventObjectHandler.EventComparer` keeps shared mutable state (`dynamicEventObject`, `responseQueue`, `msgFromPipe`) while being invoked from `Task.Run` per message, so concurrent events can race.
- Logging is still the static `LogWriter`; `Microsoft.Extensions.Logging` is planned together with the engine move into Core.