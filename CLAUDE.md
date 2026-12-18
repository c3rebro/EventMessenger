# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

EventMessenger adds notifications to the SimonsVoss **LSM (Locking System Management) Basic Online** software. LSM's "Simplified Event Management" can only launch an external command when a lock event occurs (unlocking, door opened/closed/too long open, input change, ...). EventMessenger is the receiving side: it turns those events into Telegram messages, e-mails, KMTronic web-relay switching, etc. Door-monitoring events only arrive if the lock hardware supports them.

The app has run on the owner's own server for years. It predates AI tooling and has never been refactored. Current goals are a code review and refactor (bugs, code style), then publishing to the **Microsoft Store**.

**It has never been used by customers, so breaking changes are acceptable and backward compatibility is not a goal.** The `database.xml` / `settings.xml` formats, the legacy WiX installer, `arc.exe`, the self-updater and the pipe protocol between `event_cmd.exe` and the app (including its handshake token) may all be changed or deleted. The only hard external contract is what **LSM** does: it runs `event_cmd.exe` from its config folder and passes the `;`-separated argument string described below. The owner's server instance has its own `database.xml`; recreate it or migrate it by hand if the schema changes.

Characterization tests for the legacy logic exist in `tests/` (see Build); there is no linter and no `.editorconfig`. Code is Windows-only. UI strings and many comments are German/English mixed.

## Build

Old-style (non-SDK) `.csproj`, .NET Framework 4.8, WPF. `dotnet build` will not work; use Visual Studio's MSBuild. `msbuild` is not on PATH here. VS 2022 lives at `C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe`.

```powershell
# main app (verified to build; output only CS1591 doc-comment warnings)
MSBuild.exe EventMessenger\EventMessenger.csproj -p:Configuration=Release -p:Platform=AnyCPU
# optionally redirect output so existing bin\ is untouched:
#   -p:OutputPath=C:\TEMP\out\bin\ -p:IntermediateOutputPath=C:\TEMP\out\obj\

# helper projects (not verified here)
MSBuild.exe arc\arc.csproj -p:Configuration=Release
MSBuild.exe event_cmd\event_cmd.vcxproj -p:Configuration=Release -p:Platform=Win32   # needs VS C++ workload, v143 toolset, static MFC

# installer: needs WiX Toolset v3.x; build the three Release outputs above first
MSBuild.exe Setup\Setup.wixproj -p:Configuration=Release
```

- `EventMessenger.sln` (root) contains all four projects. `EventMessenger\EventMessenger.sln` is a stray second solution.
- Debug|AnyCPU is forced to **x86** in the csproj; Release|AnyCPU is true AnyCPU.
- **`Compile` items are listed explicitly in the csproj.** A new `.cs`/`.xaml` file is not built until it is added there. Several files on disk are *not* in the csproj (see "Dead code" below).
- NuGet uses `packages.config`, restored to the repo-root `packages\` (gitignored). The KNX Falcon DLLs come from `EventMessenger\packages\Falcon\` (also gitignored, not NuGet-restorable); they are referenced but the KNX response is an unimplemented stub.
- `EventMessenger\3rdParty\Itinerary` is a git submodule (`c3rebro/Itinerary`) *and* is compiled directly into the main assembly; the other `3rdParty` folders (MVVMDialogs, RedCell updater, Trader.CalendarCron, ANTLR parser) are vendored source.

**Tests** (`tests/EventMessenger.Tests`, xUnit on net48, 75 tests): they pin down the *legacy* behaviour that the refactor must reproduce or change deliberately. Tests named `Quirk_*` document behaviour that is probably unintended. They reference the old WPF exe, so build with Visual Studio's MSBuild and run with vstest (`dotnet test` cannot build the old project):

```powershell
MSBuild.exe tests\EventMessenger.Tests\EventMessenger.Tests.csproj -restore -p:Configuration=Release   # Release = AnyCPU; legacy Debug is x86
dotnet vstest tests\EventMessenger.Tests\bin\Release\net48\EventMessenger.Tests.dll [--Tests:<name>]
```

The tests reach pure seams that were moved *unchanged* out of the WPF-bound code (`internal`, exposed via `InternalsVisibleTo`): `EventObjectHandler.BuildDynamicEvent` (LSM message -> event), `CountMatches` (rule vs event, number of response firings), `RenderTelegramMessage`/`RenderEmailMessage` (`$placeholders`), `Scheduler.IsOnTime(DateTime now)`. `tests/.../TestData/legacy/*.xml` are sanitized copies of the owner's real server databases (made by `tools/sanitize-legacy-database.ps1`, which refuses to write a file that still contains an original value). The raw server copy with real tokens lives **outside the repo** in `C:\dev\_private\SERVER_COPY` - never commit it, never print its tokens. Assumption not yet verified: the exact shape of a real `WNGetStatCMD` message (the tests use `1;0;ADDR:0x0048;RSSI:-70;BATT:3012;TMPC:21.5;`).

To exercise the pipeline without LSM, enable the debug console (`hasDebugConsole` in `%LOCALAPPDATA%\EventMessenger\settings.xml`). `PipeServer.ShowConsole` then offers canned LSM events (options 1-13, `G1`) and injects them into the same Messenger path as real events.

Command-line switches of the app: `runSilent` (start minimised to tray, used by the autostart entry), `IAmNotified_DoUpdate` (second launch by the updater flow). A named mutex (`"App"`) enforces a single instance.

## Architecture

Three executables cooperate. The data path is:

```
LSM  --launches-->  event_cmd.exe  --named pipe "EA2pipe"-->  EventMessenger.exe (PipeServer)
                    (C++/MFC)                                       |
                                                    MVVM Light Messenger "PipeServerMessage"
                                                                    v
                                              EventObjectHandler.EventComparer
                                                                    v
                                          matching Responses (Telegram / E-Mail / KMTronic / ...)
```

1. **`event_cmd/` (C++)**: the installer copies `event_cmd.exe` into `C:\ProgramData\SimonsVoss\LockSysMgr\config` where LSM finds and runs it. LSM passes one `;`-separated argument string: `version;eventId;date;wnAddr;serNumb;param1;param2;param3;saName;lockName;transName;`. event_cmd connects to the pipe and forwards the string terminated with `\r`. If the pipe is unreachable it only writes `event_cmd_exe.txt` next to itself. Careful: `ConnectToPipeServer` returns `false` on **success** and `true` on failure.
2. **`DataAccessLayer/PipeServer.cs`**: a `BackgroundWorker` hosts a single-instance `NamedPipeServerStream` and is re-armed in `ServerFinished`. It publishes each message as `NotificationMessage<string>` ("PipeServerMessage") through the GalaSoft MVVM Light `Messenger.Default`. A fixed handshake token is written to the client first; the same literal is hard-coded in `event_cmd/Main.cpp` and the two must change together.
3. **`Model/EventObjects/EventObjectHandler.cs`** subscribes in `Register()` (called from `MainWindowViewModel`). It splits the string on `;`, maps field `[1]` onto the `EventType` enum (`DataAccessLayer/Constants.cs`; values mirror LSM's event ids) and builds a transient "dynamic" `EventObjectModel`. `EventComparer` compares it with every enabled user-defined "static" event. `"$dont care"` is the wildcard in static events. Each match queues that event's `ResponseObjectModel`s, which are filtered by their optional `Scheduler` (time windows) and then executed. Message templates use `$lockname`, `$transpondername`, `$datetime`, etc.
4. **Responses** (`Model/ResponseObjects/`, `Service/TelegramBotService.cs`): `TelegramBotObjectModel` (Telegram.Bot 16, with its own admin/registered-user approval flow), `EMailResponseObjectModel` (SMTP), `KMTronicModel`/`RelayContact` (HTTP calls to KMTronic web relays), `KNXResponseObjectModel` (stub). `RunAppModel` has a config dialog but `EventComparer` has no branch that executes it.

### UI layer

WPF + MVVM Light (`SimpleIoc` via `ViewModelLocator`; only `MainWindowViewModel` is registered). `MainWindowViewModel` is the god-object: it creates the mutex, `Updater`, `SettingsReaderWriter`, `DatabaseReaderWriter`, `PipeServer`, `EventObjectHandler` and the tray icon (Hardcodet `TaskbarIcon`, resource key `TrayNotifyIcon` in `App.xaml`, which handlers also look up directly).

Dialogs use the vendored MVVMDialogs pattern: each dialog ViewModel type is mapped to its View by a resource keyed `{x:Type vm:...}` in `App.xaml`. **A new dialog needs an `App.xaml` entry** in addition to the csproj entries. Event/response/task editors each have a `*Dialog.xaml` plus a `*DialogDataGrid.xaml` (the grid is a separate UserControl).

All UI text comes from `Resources/Manifest.de.resx` and `Manifest.en.resx` via `ResourceLoader.getResource(key)`. Language is chosen from `settings.xml`, and a key must exist in both files. A few strings are still hard-coded (e.g. the German "Neue Aufgabe..." menu item).

### Persistence (all under `%LOCALAPPDATA%\EventMessenger\`)

- `database.xml`: the whole user configuration, serialised with `XmlSerializer` from `Model/EventAndTaskHandler.cs` (`EventAndTaskService`, which holds `ObservableCollection<object>` with `[XmlInclude]` for event/task types). Renaming a type, namespace or public property changes the XML schema. That is acceptable (no customers), but the owner's own server database would then need recreating. `ManifestVersion` is compared by concatenating major+minor+build into an int, so a newer DB refuses to load in an older build.
- `settings.xml`, `update.xml` (rewritten on every `SettingsReaderWriter` construction), `log\log.txt`.
- Mail passwords are stored AES+HMAC encrypted (`DataAccessLayer/Security.cs`) with a **hard-coded passphrase** in `EMailResponseObjectModel`. Telegram tokens are plaintext in the XML.

### Autostart, updating and installer (legacy; candidates for removal)

**Live risk found in the server log:** `hyperstack.de` now uses Sedo (domain parking) nameservers and `http://eventmessenger.hyperstack.de/update.xml` answers `301` to a Sedo sales page, yet the server's `settings.xml` still has `autoCheckForUpdates="True"`. ~7,000 of the ~7,900 server log lines are the updater failing. The updater follows redirects over plain HTTP, `Fetch.cs:87` disables TLS certificate validation process-wide, and its "security token" is a static GUID, not a signature (a download/extract/run only happens after a Yes click in a message box). Set `autoCheckForUpdates` to `False` on the running server.

- `arc/` is a tiny helper started with `runas` by the main app to add/remove the `HKCU\...\Run` entry for `EventMessenger.exe runSilent`.
- `3rdParty/RedCell` is a self-updater polling `http://eventmessenger.hyperstack.de/update.xml` (plain HTTP, with a shared "security token") and downloading `update.zip`/installers. Update URLs are duplicated in `SettingsReaderWriter` and the root `update.xml`.
- `Setup/` is a WiX 3 per-machine MSI that MSIX packaging is meant to replace. It refuses to install unless the LSM config directory exists (`LSM_HAS_EVENT_CMD` directory search) and checks for .NET 4.5.2 (the installer's .NET requirement is older than the app's actual 4.8 target). `Setup/` also holds `NDP452-...exe` and `lsm_setup_basic_3_3.exe`, which the WiX sources do not reference. `Product.wxs` carries its own `VersionNumber` (`0.1.6498`), separate from `AssemblyVersion` (`0.3.*`), so the two drift unless bumped by hand.

## Microsoft Store considerations

These parts of the current design conflict with Store/MSIX packaging. Since nothing has to stay compatible, deleting or replacing them is fine:
- Self-updater (RedCell) and the `update.xml` flow: Store apps may not update themselves.
- `arc.exe` writing the `Run` key with elevation: use an MSIX startup task instead.
- `event_cmd.exe` must live in LSM's `C:\ProgramData\SimonsVoss\LockSysMgr\config` (LSM finds it by convention; `lsm.ini` has no setting for it) and talks to the app over a named pipe. Per Microsoft's MSIX docs, a full-trust packaged app's writes outside the package and outside the `AppData` folders are not virtualized and succeed if the user has permission. On the dev machine the LSM installer grants `Users` FullControl on that folder, so the packaged app can copy the exe itself at runtime without elevation. This is **proven** by the phase-0 spike (`spikes/msix-probe/RESULTS.md`): the copy was a real file visible to unpackaged processes and a pipe hosted by the packaged app was reachable from the copied exe. Still untested: other accounts/sessions, Smart App Control enforcement, StartupTask detection, WACK. **Do not** let an MSI-to-MSIX conversion map the exe to `VFS\Common AppData\...`: that only overlays the packaged app's own view and LSM would not see it. The `unvirtualizedResources` capability is not needed (it only concerns `AppData`/`HKCU`) and Store approval for it is unlikely.
- Per-machine MSI (to be dropped), x86 Debug target, and the .NET 4.5.2 prerequisite.

## Known hazards (as of this review)

- **Dead code / duplicates:** `Model/{ConfiguredConnections,ConnectionManagerPersister,DemoParameter,Discovery,MemoryType}.cs` are byte-identical copies of the `DataAccessLayer/` versions and are not compiled. The same goes for `DataGridModel`, `DoorMonitoringModel`, `EventObjectConfiguration`, `TelegramMessageObjectModel`, `LogFileReaderWriter`, `_old_RelayCommand`, `MainWindowDataGridViewModel` and `ResponseConfigurationDialogEMailResponseDataGrid`. Files named `* (SFConflict ...)` are Seafile sync-conflict leftovers, not source. Delete or reconcile them rather than editing them.
- **Half-built "Task" trigger** (`TaskObjectHandler`, `TaskEditorDialog`, timed tasks): the "new task" menu item is created with `IsEnabled = false`, `taskTimer` is never enabled, and `MainWindowViewModel.TimerTick` has an empty `case`. Treat it as unfinished, not as a working feature. The last substantive upstream commit is titled "Prepare: Add new Trigger: Task".
- Namespaces are inconsistent (`RFiDGear.Model` for `EventAndTaskService` was copied from another project; `EventMessenger._3rdParty`, `EventMessenger.EventObjects`, root `EventMessenger` for DAL classes).
- Error handling: pipe errors call `Environment.Exit(0)`; `SettingsReaderWriter` re-reads `settings.xml` on every property getter; `LogWriter` swallows all exceptions; `EventObjectHandler` builds events with large inline string-slicing expressions on the `/`-separated `lockName`/`transName` fields (`"Name / SerialNumber"`).
- `EventComparer` keeps shared mutable state (`dynamicEventObject`, `responseQueue`, `msgFromPipe`) while being invoked from `Task.Run` per message, so concurrent events can race.
