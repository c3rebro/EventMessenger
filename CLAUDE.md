# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

EventMessenger adds notifications to the SimonsVoss **LSM (Locking System Management) Basic Online** software. LSM's "Simplified Event Management" can only launch an external command when a lock event occurs (unlocking, door opened/closed/too long open, input change, ...). EventMessenger is the receiving side: it turns those events into Telegram messages, e-mails, KMTronic web-relay switching, etc. Door-monitoring events only arrive if the lock hardware supports them.

The app has run on the owner's own server for years. It predates AI tooling and has never been refactored. Current goals are a code review and refactor (bugs, code style), then publishing to the **Microsoft Store**.

**It has never been used by customers, so breaking changes are acceptable and backward compatibility is not a goal.** The `database.xml` / `settings.xml` formats, the legacy WiX installer, `arc.exe`, the self-updater and the pipe protocol between `event_cmd.exe` and the app (including its handshake token) may all be changed or deleted. The only hard external contract is what **LSM** does: it runs `event_cmd.exe` from its config folder and passes the `;`-separated argument string described below. The owner's server instance has its own `database.xml`; recreate it or migrate it by hand if the schema changes.

Characterization tests for the legacy logic exist in `tests/` (see Build); there is no linter and no `.editorconfig`. Code is Windows-only. UI strings and many comments are German/English mixed.

**Roadmap and status:** `REFACTOR_PLAN.md` (phases 0-5 are done: snapshot + MSIX spike, characterization tests, dead-code purge, net10 port with Core library and JSON configuration, new pipe protocol + `event_cmd` rewrite + event simulator, Telegram rebuilt on Telegram.Bot 22; next is phase 6, the other responses: MailKit, KMTronic via HttpClient, RunApp).

## Build

SDK-style projects on `net10.0-windows10.0.19041.0` (WPF); .NET SDK 10 is installed, so plain `dotnet build` / `dotnet test` work. Only `src\event_cmd` (C++) needs Visual Studio's MSBuild (v143 toolset, workload "Desktop development with C++"); `tools\build-event-cmd.ps1` finds it.

```powershell
# app and tests (default globbing: new .cs/.xaml files are picked up automatically)
dotnet build src\EventMessenger.App -c Release

# connector (plain Win32 C++, static CRT; writes src\event_cmd\bin\<Win32|x64>\Release\event_cmd.exe)
.\tools\build-event-cmd.ps1
```

- `EventMessenger.sln` (root) lists Core, the app, the tests and `src\event_cmd`. Build the .NET projects by path (`dotnet` cannot build the C++ project that is also in the solution).
- NuGet: plain PackageReference (global package cache); there is no `packages` folder any more.
- The only vendored code left is `src\EventMessenger.App\3rdParty\MVVMDialogs` and `3rdParty\Presenters` (the dialog framework behind the `{x:Type vm:...}` resources in `App.xaml`).

**Tests** (`tests/EventMessenger.Tests`, xUnit on net10, 352 tests): they pin down the *legacy* behaviour that the refactor must reproduce or change deliberately. Tests named `Quirk_*` document behaviour that is probably unintended. Run:

```powershell
dotnet test tests\EventMessenger.Tests -c Release   # add --filter "FullyQualifiedName~Scheduler" to select
```

The tests reach pure seams that were moved *unchanged* out of the WPF-bound code (`internal`, exposed via `InternalsVisibleTo`): `EventObjectHandler.BuildDynamicEvent` (LSM message -> event), `CountMatches` (rule vs event, number of response firings), `RenderTelegramMessage`/`RenderEmailMessage` (`$placeholders`), `Scheduler.IsOnTime(DateTime now)`. `tests/.../TestData/legacy/*.xml` are sanitized copies of the owner's real server databases (made by `tools/sanitize-legacy-database.ps1`, which refuses to write a file that still contains an original value). The raw server copy with real tokens lives **outside the repo** in `C:\dev\_private\SERVER_COPY` - never commit it, never print its tokens. Assumption not yet verified: the exact shape of a real `WNGetStatCMD` message (the tests use `1;0;ADDR:0x0048;RSSI:-70;BATT:3012;TMPC:21.5;`).

**Pipe tests:** `Pipe/PipeServerTests` (protocol, garbage/stalled/vanishing clients, full queue, security), `Pipe/LsmEventDispatcherTests` and `Pipe/EventCmdTests`, which run the **real `event_cmd.exe`** against the real server code on the fixed pipe name `EA2pipe` (umlauts/quotes unchanged, 10 concurrent processes, no server, NAK, hung server, fallback file). They are skipped with a reason when the exe is not built (`tools\build-event-cmd.ps1`; or set `EVENT_CMD_EXE`) or when something already listens on `EA2pipe` (a running EventMessenger). Always pass `--blame-hang --blame-hang-timeout 60s` when changing pipe code: a pipe deadlock hangs the test host silently.

**Telegram tests** (`tests/.../TelegramBots`): `RegistrationEngineTests` (claim code, approve/deny/ban, forged buttons), `BotSessionTests` (polling loop against a scripted `FakeGateway`: 401/409/429, back-off, offsets, sending, log throttling), `TelegramBotRegistryTests`, `TelegramBotGatewayTests` (the **real Telegram.Bot 22 client** against an in-memory fake Bot API: exact requests, every error mapping, and a whole registration + send through a session), `TelegramServiceTests`/`TelegramDialogTests` (config ownership, saving users, dialog logic) and guards for silent UI failures: `XamlBindingTests` (every `{Binding}` path, command and text key of the four Telegram/simulator dialogs exists) and `TelegramTextsTests`. `Support/TestEnvironment.cs` makes the tests independent of this machine: texts come back as their resource key and `LogWriter` writes to a temp folder (an earlier version of these tests polluted the real `%LOCALAPPDATA%\EventMessenger\log`). Tests that cause log output belong in the xUnit collection `"LogWriter"`.

To exercise the pipeline without LSM use **Help > Send test event...** (`EventSimulatorViewModel`; the 13 old console messages, the G1 case and a WNGetStatCMD message, all in the real LSM format). It sends through the real named pipe, so matching rules **really run their responses**. From a console: `event_cmd.exe 1;9;2026.12.19-10:00:00;0x0000;00FR7LP;15507;20;0;"Eichenstraße 21";"Haustür_00020 / 00FR7LP";" / ";`. The app logs one line per processed event (`LSM event <kind> received, <n> matching rule(s)`) in `log\log.txt`.

Command-line switch of the app: `runSilent` (start minimised to tray). A named mutex (`"App"`) enforces a single instance.

## Architecture

Layout: `src/EventMessenger.Core` (net10.0, no UI: configuration model, JSON store, legacy import, pipe protocol/server/client/dispatcher), `src/EventMessenger.App` (WPF), `src/event_cmd` (C++), `tests/EventMessenger.Tests`. Paths below are relative to `src/EventMessenger.App/` unless they start with `src/`.

Three executables cooperate. The data path is:

```
LSM  --launches-->  event_cmd.exe  --named pipe "EA2pipe"-->  LsmPipeServer  -->  queue  -->  LsmEventDispatcher
                    (Win32 C++)        (framed UTF-16, ACK/NAK)  (Core)                        (one message at a time)
                                                                                               v
                                                    EventObjectHandler.HandleAsync -> EventComparer
                                                                                               v
                                          matching Responses (Telegram / E-Mail / KMTronic / ...)
```

1. **`src/event_cmd/` (C++)**: `event_cmd.exe` has to be placed in `C:\ProgramData\SimonsVoss\LockSysMgr\config` where LSM finds and runs it. LSM passes one `;`-separated argument string: `version;eventId;date;wnAddr;serNumb;param1;param2;param3;saName;lockName;transName;`. The exe forwards the raw UTF-16 command line unchanged (no parsing) and waits for the ACK. Exit codes: 0 delivered, 2 app not running, 3 no arguments, 4 rejected, 5 communication error (busy/denied/timeout), 6 too long. In every failure case one line goes to `event_cmd_exe.txt` next to the exe (size-capped at 256 KB, rotated to `.old.txt`). The file version in its VERSIONINFO (`event_cmd.rc`, currently 1.0.0.0) is what the app will compare to detect an outdated installed copy: raise it when the exe changes in a way that matters. The pipe name is fixed on purpose (no test override in production code).
2. **Pipe protocol and server (`src/EventMessenger.Core/Pipe/`)**: frame = `'E' 'M'` | version (1) | UInt32 LE payload byte length | UTF-16LE payload (1..65536 bytes, even); the server answers one byte, ACK `0x06` (queued) or NAK `0x15`; one message per connection; no handshake token. Keep `PipeProtocol.cs` and `event_cmd.cpp` in sync. `LsmPipeServer` runs several accept loops (default 4), always keeps a listening instance ready, never ends the process, rejects garbage/stalled clients with NAK, and restricts the pipe to the current user + SYSTEM (never NETWORK); `AppSettings.PipeAllowAllUsers` (menu *Options*) opens it to all local authenticated users for the case that LSM runs under another account. `LsmPipeClient` sends exactly like event_cmd (used by the simulator and tests). **Two pipe pitfalls that caused real deadlocks here:** never create the pipe with buffer size 0 (a write then only completes when the reader has consumed it all), and never call `Flush`/`WaitForPipeDrain` (= `FlushFileBuffers`: blocks until the peer has read everything, cannot be cancelled, keeps the handle alive); the server waits for the client's hang-up with a cancellable read instead.
3. **`LsmEventDispatcher` (Core) and `Model/EventObjects/EventObjectHandler.cs`**: `MainWindowViewModel` opens the pipe at start (`StartListening`, so nothing is lost while the configuration loads) and `StartProcessing` once the rules and bots are restored. The dispatcher hands the queued messages one at a time, in arrival order, to `EventObjectHandler.HandleAsync`, which splits the string on `;`, maps field `[1]` onto the `EventType` enum (`DataAccessLayer/Constants.cs`; values mirror LSM's event ids) and builds a transient "dynamic" `EventObjectModel`. `EventComparer` compares it with every enabled user-defined "static" event. `"$dont care"` is the wildcard in static events. Each match queues that event's `ResponseObjectModel`s, which are filtered by their optional `Scheduler` (time windows) and then executed. Message templates use `$lockname`, `$transpondername`, `$datetime`, etc. A throwing handler is logged and the next message is processed.
4. **Responses** (`Model/ResponseObjects/`): `TelegramBotObjectModel` (only names its bot and carries the message text; see Telegram below), `EMailResponseObjectModel` (SMTP), `KMTronicModel`/`RelayContact` (HTTP calls to KMTronic web relays). `RunAppModel` has a config dialog but `EventComparer` has no branch that executes it.

### Telegram (phase 5)

Everything that talks to Telegram lives in `src/EventMessenger.Core/TelegramBots` (namespace `EventMessenger.TelegramBots` - **not** `EventMessenger.Telegram`, which would shadow the library's `Telegram.Bot` namespace inside this project). Telegram.Bot 22.x is referenced by Core only and used in exactly one file, `TelegramBotGateway`; everything else works with the library-free types of `TelegramModels.cs` and the `ITelegramGateway` interface, so the next API churn (the library changed its API in almost every major version) stays in that file. The polling loop is our own on `getUpdates` (offset, 25 s long poll, only `message` and `callback_query` requested), not the library's receiver, to control back-off, 409 and 401 ourselves. Messages are plain text (no `ParseMode`), split at 4096 characters. Only private chats count.

- **Bots belong to the configuration** (`AppConfig.Bots`: id, name, token as DPAPI secret, users with status/name/unreachable flag), owned and locked by `ConfigService` (`GetBots/AddBot/RemoveBot/SetBotUsers`, `BotsChanged`). A Telegram response only names its bot by id; `ConfigMapper` carries the bot list over on every save and drops a response whose bot is gone (with a warning). `TelegramBotObjectModel` keeps its old `Token`/`TelegramUsers` members **only** so the characterization tests can still deserialize the original program's XML into it - the program never reads them.
- **One session per bot** (`BotSession`, kept by `TelegramBotRegistry`, driven by the App's `TelegramService`): one polling loop per token, started with the program and re-matched to the configuration on every change; stopped on removal, on token change and at exit. A session owns the live user list (`BotUserBook`, thread-safe) and reports every change for saving, so users are persisted at once. Failure handling: 401 stops the session for good (state `TokenRejected`, one tray notification), 409 is `Conflict` (another poller, or a webhook, which is deleted automatically) and retried every 30 s, 429 waits `retry_after`, everything else retries with back-off 1..60 s. The same problem is logged at most once per 10 minutes, and the token is redacted from log lines. A failing recipient never keeps the others from an event.
- **Who gets events** (`RegistrationEngine`, pure logic, returns reactions instead of calling Telegram): the owner takes charge of a new bot with a one-time **claim code** shown in *Bot settings* (`/claim CODE`, 5 wrong tries lock it until a new code is made); writing to a bot without administrator gets only instructions. Once there is an administrator, a new person is `Pending` and the administrator receives a message with Approve / Deny / Ban buttons carrying callback data `u:a|d|b:<chatId>`; only the administrator's own button presses are honoured. At most 20 pending users, banned users are ignored. Approving/banning/removing is also possible in the program (*Bot settings*), which tells an approved user in Telegram. Removing the administrator makes the bot claimable again.
- **UI**: the Telegram response dialog picks a bot, *Add Bot* asks for the token and checks it with `getMe` (then opens *Bot settings*), `TelegramBotSettingsViewModel`/`Dialog` shows status, claim code, users and a test message and removes a bot (refused while responses still use it). All texts are `tg*` resource keys (`TelegramTexts`); the bot's own sentences are `RegistrationText` values (`tg<Name>`).
- **Not verified against the real Telegram**: everything above is tested with a fake Bot API behind the real library client, but nobody has talked to Telegram with a real token yet. Before relying on it, run the live checklist in `REFACTOR_PLAN.md` (phase 5). Note that a legacy server still running the old program and the new program must **not** poll the same bot token at the same time (409).

### UI layer

WPF + CommunityToolkit.Mvvm; `App.Services` (Microsoft.Extensions.DependencyInjection) creates the main view model and `ViewModelLocator.Main` exposes it to XAML (only `MainWindowViewModel` is registered). `MainWindowViewModel` is the god-object: it gets the `ConfigService` injected and creates the mutex, the `LsmEventDispatcher`, `EventObjectHandler` and the tray icon (Hardcodet `TaskbarIcon`, resource key `TrayNotifyIcon` in `App.xaml`, which handlers also look up directly).

Dialogs use the vendored MVVMDialogs pattern: each dialog ViewModel type is mapped to its View by a resource keyed `{x:Type vm:...}` in `App.xaml`. **A new dialog needs an `App.xaml` entry**. Event/response editors each have a `*Dialog.xaml` plus a `*DialogDataGrid.xaml` (the grid is a separate UserControl).

All UI text comes from `Resources/Manifest.de.resx` and `Manifest.en.resx` via `ResourceLoader.getResource(key)`. The language is `ConfigService.Settings.Language`, and a key must exist in both files (`EmbeddedResourceTests` checks parity). A few strings (file dialog filters, some error captions) are still hard-coded English.

### Persistence (all under `%LOCALAPPDATA%\EventMessenger\`)

- **`config.json`** (types in `src/EventMessenger.Core/Configuration`): the whole configuration - settings, Telegram bots with their registered users, event rules with their responses - as plain `AppConfig` objects with a schema version. `ConfigStore` writes it atomically (temp file + replace, the previous version stays as `config.json.bak`). Bot tokens and passwords are `Secret`s, stored as DPAPI-protected `enc:v1:...` values bound to the Windows account. A secret that cannot be decrypted becomes a warning and an empty value; a damaged or newer file switches saving off (`ConfigService.LoadError`) and is never overwritten.
- The editing models the dialogs bind to (`EventObjectModel` and friends in `Model/`) are **not** the file format: `Model/ConfigMapper.cs` converts in both directions (a wildcard is `null` in the config and the literal `"$dont care"` in the editing models). The Telegram bots are not part of the editing models: they live in `AppConfig.Bots` and `ConfigService` (see Telegram).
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

- Telegram has never run against the real service (see above). `TelegramBotObjectModel.Token`/`TelegramUsers` are dead weight kept for the legacy XML tests; they can go when the legacy serialization types move into the test project (phase 8).
- `EventObjectModel.Equals` is overloaded as the *matching* function (bidirectional case-insensitive substring match), not as identity (only `ReferenceEquals` is special-cased); the tests named `Quirk_*` document the surprises.
- Namespaces are inconsistent (`RFiDGear.Model` for `EventAndTaskService` was copied from another project). The editing models still carry XmlSerializer attributes; only the tests need them (they write legacy XML with the original classes).
- `EventObjectHandler.EventComparer` keeps the in-flight event in fields (`dynamicEventObject`, `responseQueue`, `msgFromPipe`). That is safe only because `LsmEventDispatcher` calls `HandleAsync` strictly one message at a time; the matching engine itself is still not re-entrant. A slow response (e.g. a hanging Telegram send) delays the following events; per-response timeouts come with phases 5/6. `MainWindowViewModel.CloseThreads` still ends the process with `Environment.Exit(0)` after saving and stopping the dispatcher.
- Logging is still the static `LogWriter`; `Microsoft.Extensions.Logging` is planned together with the engine move into Core.
- The pipe name `EA2pipe` is fixed and the server does not claim it exclusively (no `FILE_FLAG_FIRST_PIPE_INSTANCE`): a process that creates the pipe before EventMessenger starts could receive LSM events. Hardening is listed in the plan (phase 7/8). Processing starts in `MainWindowViewModel.LoadCompleted`, which is hooked to the window's `Activated` event (as before): if the window were never activated, no event would be processed.