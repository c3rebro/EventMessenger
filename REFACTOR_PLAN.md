# Refactor plan and status

| Phase | State |
|---|---|
| 0 Snapshot + MSIX spike | done (`spikes/msix-probe/RESULTS.md`; branch `wip/pre-refactor`, tag `legacy-net48`) |
| 1 Characterization tests | done (`tests/EventMessenger.Tests`) |
| 2 Dead-code purge | done (updater, installer, autostart helper, KNX, Task trigger, Itinerary/ANTLR/Quartz, hyperstack references) |
| 3 SDK-style net10.0-windows port + architecture | **done** - SDK-style net10.0-windows app, CommunityToolkit.Mvvm + DI, `src/EventMessenger.Core` with config model, JSON `ConfigStore` (DPAPI secrets), `LegacyDatabaseImporter` (also run automatically on first start), `ConfigMapper`, `ConfigService`, hard-coded passphrase removed from the app, `src/` layout. Deferred: Microsoft.Extensions.Logging (static `LogWriter` kept), moving the matching engine into Core (phases 4-6). Bugs fixed on the way are listed in the commit messages |
| 4 Pipe server + event_cmd rewrite | **done** - new framed UTF-16 protocol with ACK/NAK (`src/EventMessenger.Core/Pipe`: server, client, `LsmEventDispatcher`), `event_cmd` rewritten as plain Win32 C++ (`src/event_cmd`, `tools/build-event-cmd.ps1`, VERSIONINFO, fallback file), in-app event simulator (Help menu) replacing the debug console, `PipeAllowAllUsers` setting, old `PipeServer`/messenger path deleted. Verified end to end with the real app and the real exe. Open for later: connector install/remove UI and signing (phase 7), `FILE_FLAG_FIRST_PIPE_INSTANCE` hardening |
| 5 Telegram on Telegram.Bot 22.x | **done, live test pending** - `src/EventMessenger.Core/TelegramBots` (gateway = only file that knows the library, claim-code registration engine with real button callbacks, one polling session per bot with back-off/409/401/429 handling, registry), bots owned by the configuration, new dialogs (bot picker, add bot, bot settings with users/claim code/test message). Tested against the real client with a fake Bot API; **not yet against real Telegram** |
| 6 Other responses (MailKit, KMTronic, RunApp) | **done, live test pending** - one `MessageTemplate` renderer (the old quirks fixed), `ResponseExecutor` (per-response order, responses side by side, time limits), `EmailSender` on MailKit, `KMTronicRelays` on HttpClient (state, awaited timed switch-off, off at exit), `AppLauncher` + approval dialog for RunApp behind an off-by-default setting. Tested with a fake SMTP server, a scripted relay device and a real helper program; verified end to end with the real app and `event_cmd.exe`. Not yet against a real mail server or relay |
| 7 MSIX + Store | **done, submission and live checks pending** - `package/AppxManifest.template.xml` (full trust, startup task), `tools/build-msix.ps1` (+ `make-store-assets.ps1`, `new-test-certificate.ps1`), self-contained x64 package, `ConnectorInstaller`/`ConnectorService`/dialog (install, update, remove, copy-to, one-time hint), `StartupService` ("Start with Windows"), `SingleInstance`, start-to-tray, *Open data folder*, `store/` documents. Verified on a loose registration with UI Automation (35 checks, `store/README.md`); two bugs found that way (modal dialogs threw when closing since phase 3; a menu underscore). **Not done here:** WACK (needs an elevated shell), logon activation of the startup task, Smart App Control, other accounts, the Partner Center submission |
| 8 Engine into Core | open - the matching engine, `ResponseService`, `TelegramService` and `ConfigService` run on the plain configuration objects (`AppConfig`) instead of the WPF editing models, so that a headless host can use them; `Microsoft.Extensions.Logging` instead of the static `LogWriter` |
| 9 Scheduler + LSM database | open - scheduled triggers in Core (the "Task" trigger of the old program, done properly) and a read-only connection to LSM's database (Advantage Database Server, judging by the sample) for the battery flag and the list of doors for the rule editor; to settle: which table, redistribution and bitness of the Advantage client, account and credentials |
| 10 Service host for LSM Business and above | open - Worker Service on Windows Server 2022+ (no Smart App Control there), unsigned zip/MSI with an install script, the connector placed by the installer at a stable path that is entered in LSM, configuration in `ProgramData` with machine-scope protection, the WPF program as its client |
| 11 Help file, client with a business setup | open - the help file is rewritten; the Store app tells a user with a client/server setup where to get and how to install the server component (public download, or delivered with the package) and can still read the database for the battery state and the doors |
| 12 Cleanup | open - `.editorconfig`, `Directory.Build.props`, CI, README, remove `spikes/`, `FILE_FLAG_FIRST_PIPE_INSTANCE` hardening |

Decisions taken during phase 2: repeating time windows no longer apply before their Begin date and "monthly" means calendar months
(see `SchedulerTests`); the update server hyperstack.de is gone from the code (its domain is parked at a domain marketplace).

Decisions taken during phase 4: no handshake token (it protected nothing); the pipe is limited to the current user and SYSTEM unless `PipeAllowAllUsers` is switched on; `event_cmd` returns non-zero exit codes when it could not deliver (LSM's reaction to that is unverified - it ignored exit codes so far); an oversize message cannot occur because a Windows command line is at most 32,767 characters = 65,534 bytes of UTF-16, below the 64 KB cap; the date field of a message is not interpreted (the app uses its own clock).

Decisions taken during phase 5: the first stranger no longer becomes the administrator - the owner proves ownership with a claim code; the polling loop is our own on `getUpdates` instead of the library's receiver; bots (token, users) moved out of the responses into the configuration, so one bot is edited once and its users are saved the moment they change; a response whose bot is deleted is refused (while in use) or dropped on save; group chats cannot register; the sample commands (`/inline`, `/keyboard`, `/photo`, `/request`) and inline-query handling of the old code are gone.

**Live checklist for phase 5** (needs a throwaway bot token from @BotFather and two Telegram accounts; nothing here has been run against the real service):
1. Add the bot (Response dialog > Add Bot...): the name shows as @username, *Bot settings* shows the claim code. Account A sends `/claim CODE`: A becomes administrator, a second `/claim` with the same code is refused.
2. Account B writes to the bot: B is told to wait, A gets a message with three buttons. Press Approve: B is told, A's message turns into "Approved", B appears as registered in *Bot settings*. Repeat with Deny and Ban.
3. Simulate an LSM event with a rule that uses the bot (Help > Send test event): A and B receive it. Block the bot from B and send again: A still receives it, B shows as "blocked the bot".
4. Restart the program: users are still registered, no second claim code, the bot comes online without any message to it.
5. Start a second poller for the same token (e.g. the old program or `curl .../getUpdates`): the status shows the conflict, and it recovers when the other stops.
6. Revoke the token in @BotFather: the status says the token is not accepted, one tray notification appears, the log has one line (not thousands).
7. Leave the program running 24 h with Telegram reachable: log growth stays small, no 409 in the log.

Decisions taken during phase 6: starting programs from events is the most dangerous feature, so it is off until the user switches it on, and a program only runs when the user approved exactly that file (SHA-256), with a second question for shells and interpreters; e-mail never encrypts opportunistically ("SSL" on 465 is implicit TLS, elsewhere STARTTLS is required, unticked means plain, like before); responses run away from the event thread and in order per response; the old placeholder renderers were replaced by one that no longer crashes or corrupts (list in `TemplateRenderingTests`); relay contacts that are still on when the program closes are switched off.

**Live checklist for phase 6** (nothing here has been run against real services):
1. E-mail: a real mailbox on port 587 ("SSL" ticked = STARTTLS) and on 465 (implicit TLS): the mail arrives with umlauts in subject and text, with `Name <address>` as sender and two recipients. A wrong password gives one log line and no crash.
2. Relay: a real KMTronic device: static on/off, toggle over two events, timed (switches off by itself; close the program during the time: the contact goes off). Check whether the device takes POST (otherwise GET is used after a 405).
3. RunApp: Options > allow programs; add a RunApp response for a harmless program, approve it in the dialog (command line and hash shown), fire an event: the log shows the exit code. Replace or update the program file: the next event logs "has changed since it was approved". Try a shell (`cmd.exe`): the second warning appears.
4. Look at the three dialogs on screen (RunApp, relay with the plain-HTTP note, SMTP with the SSL tooltip); the layouts were written without a designer.

Decisions taken during phase 7: the program never installs the connector unasked (a one-time question when LSM's folder exists and no event_cmd.exe is there) and updates it only if the user installed it before; a foreign `event_cmd.exe` is kept as `.original`; the connector is replaced by renaming (it may be running); `runSilent`/`IAmNotified_DoUpdate` are gone, `--minimized` starts to the tray and the startup task is recognized by its activation kind; one instance per Windows session (a second start shows the first window); no execution alias in the manifest; the package is self-contained x64 (the script can build arm64, untested) and is uploaded unsigned; the placeholder artwork puts the semi-transparent logo on a white plate; `runFullTrust` is the only capability. Pushed to phase 8: `FILE_FLAG_FIRST_PIPE_INSTANCE` hardening, removing `spikes/`, the logging move, the engine move into Core.

Decisions taken after phase 7 (the bigger picture, with the owner's answers):
- **Editions.** *Basic*: one Windows 11 PC; LSM's UI (running under the logged-in user) starts the fixed-name `event_cmd.exe` from its config folder, and delivers events only while it runs. *Business and above*: Windows 11 clients plus Windows Server 2022+; a service running as SYSTEM starts the exe, whose name or path is entered in LSM's UI. So: the **Store app** (tray, user session) is the Basic edition, the advertisement and the client tool; a **Windows service** (no Store: the Store client does not exist on Server, MSIX services need restricted capabilities, and an unsigned MSIX cannot be installed) is the Business edition. One engine in Core, two hosts.
- **No certificate.** Smart App Control (Windows 11 only) has no exception list and blocks an unsigned exe; the only real fix is signing, which the owner does not want to buy. So the Store build **detects and warns** (state from the registry, a start test of the connector with exit code 3, a balloon at start when it is blocked), says what helps (switch it off, an App Control for Business policy for the SHA-256) and nothing more. For Basic this stays a risk; on a Server there is no Smart App Control. An unsigned *service* installer would be blocked completely on a Windows 11 PC with Smart App Control, which is why Basic stays on the Store build (the Store-signed app itself is trusted; only the copied connector is not).
- **Evaluated and dropped.** An execution alias for a connector inside the package (works from a user process: exit codes, arguments, +35 ms), but a SYSTEM service cannot use a per-user alias, the package path contains the version, and Basic looks for a fixed name in LSM's folder. A Store app cannot install another Store app (only add-ons/optional packages of itself), and it would not change the trust of the file LSM starts.
- **Server distribution.** An unsigned zip/MSI with an install script is acceptable on the customers' Server 2022+ (owner's answer).

**Live checklist for phase 7** (what this machine could not do; the commands are in `store/README.md`):
1. WACK in an elevated shell on a signed test package (`tools/new-test-certificate.ps1`, trust the certificate once as administrator, `tools/build-msix.ps1 -CertificateThumbprint ...`, then `Add-AppxPackage` the .msix like a user would). Look at the Start menu entry and the taskbar icon in light and dark mode.
2. Options > Start with Windows, sign out and in: the program starts without a window; `log.txt` of the data folder (*Help > Open data folder*) says `started to tray=True`. If it says `False`, the activation detection needs another way.
3. A real LSM event end to end with the connector installed from the dialog (LSM can launch it and does not mind its exit code).
4. Smart App Control in enforcement mode: is the unsigned copied `event_cmd.exe` blocked? If yes, get a code-signing certificate and sign `event_cmd.exe` before packaging.
5. LSM under another Windows account: Options > "Allow all local users to send events", an event reaches the program.
6. Uninstall the app: the connector stays in LSM's folder (documented); Remove first leaves the folder as it was.
7. A clean machine (no .NET, no Visual Studio), Windows 10 if that is to be supported.
8. Partner Center: reserve the name, identity values into `build-msix.ps1`, upload, submit with `store/` texts.

The text below is the plan as approved before implementation started; where it says "delete" for things that are already deleted,
the work is done.

---

# Plan: EventMessenger -> .NET 10, Telegram modernization, Store packaging

## 1. Context

EventMessenger is a WPF/.NET Framework 4.8 tray app that receives SimonsVoss LSM events (via `event_cmd.exe` and the named pipe `EA2pipe`) and forwards them as Telegram / e-mail / KMTronic-relay notifications. It has run on the owner's server for years but was never used by customers, so breaking changes are acceptable (see `CLAUDE.md`). Goals: (a) review/refactor for bugs and style, (b) evaluate and probably do a .NET 10 migration, (c) check whether the Telegram integration still fits the Telegram Bot API and library, (d) publish to the Microsoft Store.

## 2. Findings

### 2.1 Telegram: it works today only because the old API surface is still tolerated

Library: `Telegram.Bot 16.0.2` (2021). Latest is `22.10.5.2` (targets `net6.0` + `netstandard2.0`, README says Bot API 10.5; System.Text.Json instead of Newtonsoft). Telegram's own Bot API is at 10.5 (2026-11-22).

**Server-side API (Telegram) - low risk for our usage.** We only use `getUpdates` long polling, `sendMessage`, `sendChatAction`, `answerCallbackQuery`, `answerInlineQuery`, `getMe`, `deleteWebhook`. Changelog items that touch these:
- Bot API 7.0 (2023-12-29): `disable_web_page_preview` -> `link_preview_options`; `reply_to_message_id` -> `reply_parameters` (the changelog says "replaced"; we use neither, so no impact).
- Bot API 7.0: `forward_*` -> `forward_origin`; `CallbackQuery.message` may be inaccessible; new entity types (`blockquote`, ... `ton_address`) that a strict old deserializer may reject.
- Bot API 10.5 (2026-11-22): `getMe` now returns `BotFullInfo`; fields only returned by getMe left `User`. We read only `.Username`/`Id`.
- Nothing in what I could read changes `getUpdates`. (I did not read changelog entries older than Bot API 6.6; those were outside the fetched text.)

**Library-side - this is the real misfit.** `Telegram.Bot` 17.0.0 (2021-11) *removed* the whole event/polling API the app is built on: `StartReceiving()/StopReceiving()`, `OnMessage/OnMessageEdited/OnCallbackQuery/OnInlineQuery/OnInlineResultChosen/OnReceiveError`, `IsReceiving`. 18 merged polling into the core package; 19 changed `ChatId` conversions and renamed `Thumb*`; 20/21 introduced `ReplyParameters`/`LinkPreviewOptions`, `ParseMode` non-nullable, `MaybeInaccessibleMessage` (then reverted in 21); 22.0 dropped the `Async` suffix (`SendTextMessageAsync` -> `SendMessage`, `GetMeAsync` -> `GetMe`), `Message.MessageId` -> `Id`, `MakeRequestAsync` -> `SendRequest`; 22.3 `File` -> `TGFile`; 22.4 `IReplyMarkup` -> abstract `ReplyMarkup`; 22.5 removed the obsolete `*Async` names. The current polling model: `StartReceiving/ReceiveAsync` with an update handler, or (21.7+) `bot.OnMessage / OnUpdate / OnError` events, started by subscribing and stopped by unsubscribing or a global cancellation token; exceptions in handlers are routed to the error handler (21.3). Rate limiting (HTTP 429) is retried automatically (21.9, `RetryThreshold`). Sources are listed at the end.

Net: upgrading from 16.0.2 is a rewrite of `Service/TelegramBotService.cs` (~360 lines) and the small call sites, not a package bump. 16.0.2 itself keeps working only as long as Telegram stays tolerant of its requests and TLS 1.2 works.

**Defects in our own Telegram code (independent of the library version)** - from `Service/TelegramBotService.cs`, `ViewModel/RespConfDlgTelegramBotVM.cs`, `Model/EventObjects/EventObjectHandler.cs:396-512`, `ViewModel/MainWindowViewModel.cs:883-935`:
1. **Approval flow cannot work.** The admin's "add user"/"block user" inline buttons are created with `Text` only, no `CallbackData` (`TelegramBotService.cs:214-227`), so the `"userAdd"` callback (`:315-330`) is never produced; there is no deny/ban branch and `UserIsBanned` is never assigned.
2. **Multiple pollers per token.** `EventComparer` builds a *new* `TelegramBotService`+client for any token not in `bots` and never adds it (`EventObjectHandler.cs:402-406`); each has `IsReceiving == false`, so `CreateBot()` starts yet another `getUpdates` loop per event. The config dialog also creates an unmanaged client on every Connect click. Concurrent `getUpdates` for one token => HTTP 409 Conflict and lost updates. Nothing is ever stopped/disposed on exit.
3. **Inconsistent auth state.** The service restored at startup gets an empty private `TelegramUsers` list (`TelegramBotService(string token)`), only swapped for the persisted list when an event later fires. Until then any stranger who messages the bot gets the "welcome admin" reply.
4. **Crash-prone code:** `.Single()` on admin/pending lookups throws when there is no admin or two pending users; `async void` handlers with no try/catch; `e.InnerException.InnerException.Message` NREs; `while (Bot?.IsReceiving == true) continue;` busy-wait; `DeleteWebhookAsync(true).Wait()` inside the error handler; `GetMeAsync().Result` blocking; `throw e` resets stack traces; one failing recipient aborts the send loop.
5. **Persistence:** tokens stored in plaintext in `database.xml`; user registrations are only persisted when the user presses Save.
6. **Sample code left in:** `/inline`, `/keyboard`, `/photo`, `/request` handlers (`TelegramBotService.cs:246-309`); `/photo` opens a literal `"<FilePath>"`. No message-length (4096) handling, no ParseMode (all plain text - good, no escaping risk).

### 2.2 .NET 10 readiness
Local toolchain (checked): .NET SDK 10.0.405 (plus 8/9/11 previews), `Microsoft.WindowsDesktop.App` runtime 10.0.16, VS 2022 + VS 18 Professional, Windows SDK `makeappx.exe`/`signtool.exe`/WACK `appcert.exe` present. WiX v3 is NOT installed, so the legacy `Setup/` MSI cannot even be built here.

Scheduler finding: the whole vendored `3rdParty/Itinerary` (ANTLR parser/lexer ~8.8k generated lines, Quartz, Common.Logging, StringTemplate) and `3rdParty/Trader.CalendarCron` are used only by `Model/Scheduler.cs` (`IntervalSchedule` / `BoolNonIntersectionSchedule`: repeat every 1/7/14/21/N days with a duration). That is replaceable by ~30 lines of date arithmetic.

**Verdict: no hard blocker. Most of the dependency weight is dead code.** (Static inspection of assembly metadata/nuspecs; nothing was restored or built.)

| Dependency | Status | Action |
|---|---|---|
| MvvmLight 5.4.1.1 (Core/Extras) | PCL only, restores via NU1701 fallback; 19 ViewModelBase subclasses, 131 `RaisePropertyChanged`, 74 `RelayCommand`, `Messenger.Default` in 4 places, `SimpleIoc` in `ViewModelLocator` | -> CommunityToolkit.Mvvm 8.x + Microsoft.Extensions.DependencyInjection |
| MvvmLight.Platform, System.Windows.Interactivity | referenced, **unused** (no EventToCommand/Interactivity xmlns in any XAML) | drop |
| Hardcodet.NotifyIcon.Wpf 1.1.0 | ships `net5.0-windows7.0` + `netcoreapp3.1` assets, works as is | keep (H.NotifyIcon only if a need appears) |
| Telegram.Bot 16.0.2 | netstandard1.3 works on net10 but old System.* transitive (NU1903 audit warnings) and removed API | -> 22.x rewrite (own step) |
| Knx.Falcon.*, Autofac 3.0, log4net 1.2.10 | only the 4 dead `FalconDemo` files in `DataAccessLayer/` use them | delete (KNX is cut anyway) |
| Quartz, Common.Logging, Antlr3/antlr.runtime, StringTemplate, `TDLParser`, `Expl.Itinerary.Quartz` | **unused** (nobody calls `TDLParser`; Quartz sources not even compiled) | delete |
| Expl.Itinerary core | used by `Model/Scheduler.cs` only | replace by ~30 lines of date maths, delete |
| DotNetZip, RedCell updater (`Fetch.cs:87` disables TLS cert validation globally) | updater only | delete with updater |
| CommonServiceLocator, Microsoft.Practices.ServiceLocation, WebApi.Client, Newtonsoft (direct), BCL shim packages | unused / transitive | drop (Telegram.Bot 22 brings System.Text.Json) |

Mechanical/compat items for the SDK-style port (each is a known trap):
1. SDK default globbing would compile ~25 files that are **not** compiled today (duplicate `Model/*` copies, the `Constants (SFConflict ...).cs`, Quartz/Trader sources, orphan `ResponseConfigurationDialogEMailResponseDataGrid.xaml`) -> delete them *before* the conversion (or `EnableDefaultItems=false` temporarily). Explicit `Page/Resource/EmbeddedResource` items cause NETSDK1022 duplicates once globbing is on.
2. `using System.Windows.Forms;` in `KMTronicModel.cs:15` (unused) breaks compilation; remove it.
3. Two `Process.Start` calls break on .NET (`UseShellExecute` defaults to false): the `.chm` help launch (`MainWindowViewModel.cs:598`) and the `runas` call for `arc.exe` (`:561-576`, verb was silently ignored). Help becomes a link/markdown; `arc.exe` goes away.
4. `AssemblyVersion("0.3.*")`: SDK needs `GenerateAssemblyInfo=false` + `Deterministic=false`, or move to an explicit `<Version>`. (The old `database.xml` version check `DatabaseReaderWriter.cs:101` goes away with the new store.)
5. Keep `AssemblyName=EventMessenger`, the `Resources\` folder and the `.resx` names, or `ResourceLoader`'s `"EventMessenger.Resources.Manifest"` and the pack URIs `/EventMessenger;component/Resources/*.ico` stop resolving.
6. Designer hazard: `ResourceLoader`/`EnumerateExtension` read `settings.xml` in constructors and `SettingsReaderWriter` can call `Environment.Exit` - fix when moving settings to DI.
7. API warnings to clear: `WebRequest` -> `HttpClient` (`RelayContact.cs:71,105`), `AesManaged`/`Rfc2898DeriveBytes(SHA1)` in `Security.cs` (SYSLIB0021/0041; ciphertext stays compatible, which the legacy importer needs to decrypt the old mail password), `PipeServer.cs:72` pipe name `\\.\EA2pipe` -> plain `"EA2pipe"`, `ServicePointManager` (no effect on HttpClient).
8. Fine as is: `XmlSerializer` (only needed by the legacy importer), `ResourceManager`, `SecureString`, `DllImport AllocConsole`, `BackgroundWorker`, `DialogBehavior` (plain attached properties, 15 XAML users), the `{x:Type vm:...}` dialog resource pattern in `App.xaml`, pack URIs, `d:`/`mc:Ignorable`.

### 2.3 Other defects seen while reading (for the refactor backlog)
- `EMailResponseObjectModel.SendMessage`: `FromAddress.Remove(idx, FromAddress.Length)` throws `ArgumentOutOfRangeException` for any "Name,address" input; mail password is encrypted with a hard-coded passphrase (`"1q2w3e4r5t6z7u"`); `async void`.
- `RelayContact.SetRelay/ResetRelay`: `async void` + obsolete `WebRequest`, plain-HTTP basic credentials to the relay.
- `PipeServer`: single instance, `Environment.Exit(0)` on IO error, fixed handshake token duplicated in `event_cmd/Main.cpp`.

## 3. Decisions confirmed by the owner
- Breaking changes are fine (no customers); drop WiX installer, `arc.exe`, RedCell updater.
- Target `net10.0-windows` WPF, published as a full-trust, self-contained MSIX for the Store.
- Telegram: rebuild on **Telegram.Bot 22.x** with a redesigned bot/user model.
- **Delete** the KNX response and the Task trigger + timer. **Keep and finish** the RunApp response.
- `event_cmd.exe`: **rewrite as plain Win32 C++** (no MFC) with a cleaned-up pipe protocol.
- Existing server `database.xml`: keep an isolated **`LegacyDatabaseImporter`** + "Import legacy database..." command, and use a sanitized copy of the real file as a **golden-file test**.
- `event_cmd.exe` placement under the Store: the app copies it into LSM's config folder itself (spike must prove this first; see `CLAUDE.md` / section 6, phase 0).

## 4. Target shape
```
src/EventMessenger.Core/      net10.0          no UI: LSM parser, event matcher, time windows, placeholders, pipe server,
                                               responses (Telegram/SMTP/KMTronic/RunApp), JSON config store + DPAPI, legacy importer
src/EventMessenger.App/       net10.0-windows  WPF views, CommunityToolkit.Mvvm view models, tray icon, DI composition root, connector installer
src/event_cmd/                Win32 C++        the program LSM launches (static CRT, no MFC)
tests/EventMessenger.Tests/   xUnit            parser, matcher, scheduler, persistence/golden, Telegram state machine (fake gateway)
package/                      MSIX manifest + build script (makeappx first; wapproj only if needed)
```
Keep `AssemblyName=EventMessenger`, the `Resources\` folder and `Manifest.{de,en}.resx` names (231 keys each, in sync) so `ResourceLoader` and pack URIs keep resolving.

## 5. Key design points
- **Matching**: today it is a bidirectional, case-insensitive substring match hidden in `EventObjectModel.Equals` (`Model/EventObjects/EventObjectModel.cs:311-472`) with the `"$dont care"` wildcard. Extract to a pure `EventFilter.Matches(LsmEvent)`; characterize the current behavior first, then decide deliberately what to tighten.
- **LSM parsing**: the lambda in `EventObjectHandler.Register()` (`:103-237`) becomes `LsmEventParser.Parse(string)` -> immutable `LsmEvent` (version, eventId, date, wnAddr, serial, p1-p3, saName, lockName/lockPHI, transponderName/PHI), with the 13 canned strings from `PipeServer.ShowConsole` as test vectors.
- **Dispatch**: one `Channel<LsmEvent>` consumed by a single dispatcher loop (removes the shared-mutable-state race in `EventComparer`); each response runs with its own try/catch + timeout; schedule check via `TimeWindow`.
- **Scheduler**: `TimeWindow(begin, duration, repeat)` with plain date arithmetic replaces Itinerary; the old "monthly = DaysInMonth(now)-day interval" is wrong and gets a calendar-month rule (documented behavior change).
- **Placeholders** (`$lockname`, `$lockphi`, `$transpondername`, `$transponderphi`, `$accessresult`, `$datetime`, generic-pipe fields) in one `MessageTemplate.Render` used by Telegram, e-mail and RunApp (today copy-pasted in two places, with different subsets).
- **Persistence**: persistence DTOs (records) separate from view models (today `EventObjectModel : ViewModelBase` is also the XML schema). `config.json` (versioned, polymorphic `[JsonPolymorphic]` responses) in `%LOCALAPPDATA%\EventMessenger\`, atomic write + backup, secrets (bot token, SMTP password) via `ProtectedData` (DPAPI, CurrentUser). A corrupt/newer file shows an error instead of `Environment.Exit`. Settings (language, debug, autoload) move into the same store; `ResourceLoader`/`SettingsReaderWriter` stop doing file I/O in constructors (designer hazard).
- **Legacy import**: `Legacy/` keeps only the old XML shapes (type names, `[XmlInclude]`s, XmlRoot names) and the old `Security.SimpleDecryptWithPassword(..., "1q2w3e4r5t6z7u")` to decrypt the stored mail password; secrets are re-protected with DPAPI on import.
- **Logging**: replace `LogWriter` (swallows everything, un-awaited `WriteAsync`, no rotation) with `Microsoft.Extensions.Logging` + a rolling file sink in `%LOCALAPPDATA%\EventMessenger\logs`.
- **Single instance / tray**: named mutex renamed to a `Local\` per-session name; second launch signals the first to show its window. `runSilent` goes away: a `desktop:StartupTask` passes **no arguments**, so the spike must show how to detect a logon activation (activation kind via `AppInstance`, or a dedicated start-minimized executable alias); otherwise the app simply starts minimized to the tray whenever the logon task launches it.

### Pipe + event_cmd
- Server: a `BackgroundService` around `NamedPipeServerStream("EA2pipe", ...)`: `MaxAllowedServerInstances`, `Asynchronous`, explicit `PipeSecurity`, cancellation, never `Environment.Exit`. Frame = `u16 magic | u8 version | u32 byteLength | UTF-16LE payload`, capped at 64 KB, read timeout, 1-byte ACK reply. Parsed events go into a bounded `Channel<LsmEvent>`. No handshake token (it protects nothing: any local process can read it from either binary).
- Pipe ACL: today it only works because LSM and the app run as the same user (default DACL gives others read only). Grant write to the LSM account / Authenticated Users, scoped as narrowly as the spike allows, because every permitted local user can inject events.
- Client (`src/event_cmd`): `wWinMain`, forward the raw wide `lpCmdLine` (quotes included, never through ANSI); `WaitNamedPipeW` on `ERROR_PIPE_BUSY`, brief retry on not-found; exit 0 only after the ACK. Only when the pipe is unreachable, append to `event_cmd_exe.txt` next to the exe (size-capped, rotated). Static CRT (`/MT`), x86, VERSIONINFO resource (used by the connector status check). **Authenticode-sign it separately**: the copy loses the package's signing trust and Smart App Control may block an unsigned exe.
- Connector installer (in App): status = missing / outdated / current (file version) / LSM not found / access denied; Install copies the packaged `event_cmd.exe` to `C:\ProgramData\SimonsVoss\LockSysMgr\config\`; handles "file in use" while LSM runs it; Remove deletes it. On access denied: show the exact path and manual steps.

### Telegram redesign (Telegram.Bot 22.x)
- `ITelegramGateway` thin wrapper around `TelegramBotClient` (SendMessage, AnswerCallbackQuery, EditMessageText, GetMe, polling start/stop) so the 6-majors-in-5-years churn stays in one file and logic is unit-testable.
- `BotConfig { Id, Name, token (DPAPI) }` is stored once in the config; Telegram responses reference a `BotId`, and the user list belongs to the bot (today every response carries its own `TelegramUsers` copy, which is what makes the lists drift). The legacy importer merges responses that share a token into one `BotConfig`.
- `TelegramBotRegistry` (an `IHostedService`): one `BotSession` per `BotId` with its own client, `CancellationTokenSource` and single polling loop, created at startup and on edit, stopped/disposed on removal and on app exit (`StopAsync` cancels and awaits with a timeout). Polling via the library's current model (`StartReceiving` with an update handler, or the 21.7+ `OnMessage/OnUpdate/OnError` events; choose when implementing against the then-current docs); `AllowedUpdates = message, callback_query` only (drops the unused inline-query handlers). Handler never throws; errors are logged with back-off; HTTP 409 is reported in the UI as "another poller is using this token".
- Pure `TelegramRegistration` state machine (unit-tested): statuses `Pending / Registered / Admin / Banned`; unknown sender -> Pending + admin gets an inline keyboard with `CallbackData` `u:a:<chatId>` (approve), `u:d:<chatId>` (deny), `u:b:<chatId>` (ban); callbacks are only honored from an admin chat; the admin's message is edited to show the outcome and the user is told. **Admin bootstrap**: replace "first message wins" (any stranger who finds the bot name becomes admin) with a one-time claim code shown in the config dialog that the owner sends as `/claim <code>`.
- Users and tokens are part of the persisted config and saved immediately on change (today only on explicit Save).
- Sending: per-recipient try/catch (403 "blocked by user" -> mark unreachable and log), split messages > 4096 chars, plain text only (no ParseMode, so no escaping bugs), library retry for 429 (`RetryThreshold`).
- Remove the sample commands (`/inline`, `/keyboard`, `/photo`, `/request`) and the inline-query handlers.

### Other responses
- **E-mail**: replace `SmtpClient` with MailKit (STARTTLS and implicit TLS on 465, correct address parsing via `MailboxAddress.Parse`, `Name <addr>` syntax instead of the broken "Name,addr" splitting), awaited `Task` instead of `async void`.
- **KMTronic**: `HttpClient` with a Basic auth header; timed relay "switch back" as an awaited, cancellable `Task.Delay` instead of `System.Timers` + `async void`; warn in the UI that the device speaks plain HTTP.
- **RunApp (finish)**: `RunAppConfig { ExePath, ArgTemplate, WorkingDir, TimeoutSec }`; tokenize the template first, then substitute placeholders per token and pass them as `ProcessStartInfo.ArgumentList` with `UseShellExecute=false`, `CreateNoWindow` (no shell, no quoting bugs). Timeout + kill, concurrency cap, exit code logged. The dialog shows the full command line and a SHA-256 of the exe; changing path or hash needs re-approval; interpreters (`cmd`, `powershell`, `wscript`) need an extra confirmation. Today `EventComparer` has no branch for it. Suggested: ship it disabled behind a flag in the first Store submission, since a full-trust app launching arbitrary executables is the likeliest certification question.

## 6. Phased plan
Order is chosen so every phase ends in something that builds and is verifiable. Phases 4, 5, 6 can run in parallel once phase 3 has produced `Core`.

0. **Snapshot + spikes.**
   - *Snapshot:* check that the dirty tree builds (its csproj diff drops the `Microsoft.Extensions.DependencyInjection` references while `packages.config` still lists them), commit it to `wip/pre-refactor`, tag `legacy-net48`, branch `modernize` from it. Do not commit the `SFConflict` files or `event_cmd.7z`. Back up `%LOCALAPPDATA%\EventMessenger\*` outside the repo. Move the working copy out of the Seafile folder (or seafile-ignore `.git`, `bin`, `obj`, `.vs`): sync conflicts have already damaged the tree. Adjust `.gitignore` (`*.exe`, `*.dll` would hide the connector and vendored binaries).
   - *Spike (throwaway, `spikes/`):* hand-written `AppxManifest.xml` + `makeappx` + self-signed cert + `Add-AppxPackage` of a stub full-trust exe plus a tiny connector. It must prove: (a) the package copies `Connector\event_cmd.exe` into `C:\ProgramData\SimonsVoss\LockSysMgr\config\` and the file is visible from an unpackaged `cmd` and to a second standard user, testing both `packagedClassicApp` and `uap10:RuntimeBehavior="win32App"` + `uap10:TrustLevel="mediumIL"` (no virtualization at all); (b) an unpackaged process under another account/session (stand-in for the LSM service) can open the packaged app's pipe; (c) where `%LOCALAPPDATA%` writes land and what uninstall leaves behind (the copied exe is orphaned); (d) how a logon StartupTask activation can be detected; (e) whether an unsigned vs signed copied exe runs on Windows 11 with Smart App Control enforced; (f) what `appcert.exe` (WACK) reports; (g) Hardcodet tray icon on net10. Ideally one real LSM event end to end on the dev machine. Deliverable: a short go/no-go note. Phases 1-3 do not depend on it; phases 4 and 7 do.
1. **Safety net on the current code (net48).** Extract `LsmEventParser` and the matcher/scheduler seams with minimal edits; add an xUnit project (net48) with: the 13 canned LSM strings, `EventObjectModel.Equals` truth tables incl. `$dont care`/quotes/empty strings, `Scheduler.IsOnTime` cases (daily/weekly/2-weekly/3-weekly/monthly, boundaries), XML round-trip of a sanitized copy of the owner's real `database.xml`. Record the outputs: they become the expected values later. Pin these known quirks as *named* tests, then decide each deliberately: the `[^a-zA-Z0-9äöü -]` regex in `EventObjectModel.cs:71,110` strips `ß`, `Ä`, `_`, `é` from names; an empty static name matches everything through `Contains`; the monthly window uses the current month's length as its interval; `Scheduler.IsOnTime` reads `DateTime.Now` directly (add a `now` parameter so it is testable). The parser must ignore field 0 (the debug console prepends `event_cmd.exe 1`) and split names on `" / "`.
2. **Purge (still net48, still builds).** Delete: `Model/*` duplicate copies and the other not-compiled files, `*(SFConflict ...)*`, `DataAccessLayer/{ConfiguredConnections,ConnectionManagerPersister,DemoParameter,Discovery,MemoryType}` + Knx/Autofac/log4net DLLs, KNX response, Task trigger (`TaskObjectHandler`, `TaskObjectModel`, `TaskEditorDialog*`, `TaskConfigurationDialogTimedTask*`, `taskTimer`/`TimerTick`), `3rdParty/{Itinerary,Trader.CalendarCron,RedCell,ProcessAsyncHelper.cs}` plus `.gitmodules` (write the new plain-arithmetic `Scheduler` first, run a **differential test against the Itinerary-based one**, record every divergence as a deliberate decision, then delete the old tree; also remove the commented-out `Exist` code), `arc/`, `Setup/` (+ `update.xml`, `_Setup/`), `event_cmd.7z`, `.chm` F1 launch. Rebuild + run phase-1 tests after each deletion batch.
3. **SDK-style `net10.0-windows` port + architecture**, in three steps that are each green on their own: (i) SDK-style csproj still on net48 (PackageReference, globbing, `GenerateAssemblyInfo=false`); (ii) swap libraries while still on net48 (CommunityToolkit.Mvvm and Microsoft.Extensions.DependencyInjection/Hosting/Logging for MvvmLight/SimpleIoc/ServiceLocator; drop Newtonsoft, WebApi.Client, DotNetZip, Interactivity; keep Hardcodet.NotifyIcon.Wpf 1.1.0 since it already ships a `net5.0-windows` asset); (iii) flip the TFM to `net10.0-windows10.0.19041.0` (the Windows SDK TFM is needed for StartupTask). Then split into `Core`/`App`/`Tests`. Move pure logic to `Core`; `ViewModelBase`->`ObservableObject`, `RelayCommand`/`Messenger` -> toolkit equivalents (131 `RaisePropertyChanged`, 74 `RelayCommand`, 4 `Messenger` sites, `ViewModelLocator` -> DI); remove the WinForms `using`, fix `Process.Start`, `AssemblyVersion`, `WebRequest`; DTO/VM split; JSON store + DPAPI; legacy importer; logging. XAML (26 files) ports mechanically (`DialogBehavior` and the `{x:Type}` dialog resources work unchanged). Tests move to net10 with identical expectations.
4. **Pipe server + `event_cmd` rewrite** (see above), plus an in-app **Send test event** simulator replacing the hidden debug console (also needed so Store certifiers can exercise the app without LSM).
5. **Telegram on 22.x** (see above). Manual live test with a throwaway bot token: two Telegram accounts, approve/deny/ban, restart persistence, simulated LSM event reaches only registered users.
6. **Other responses** (MailKit, KMTronic via HttpClient, RunApp).
7. **MSIX + Store.** Manifest: `runFullTrust`, `desktop:StartupTask` (user-toggled, replaces registry Run key + `arc.exe`), de/en resources, min Windows version to be confirmed against the .NET 10 requirement; **self-contained** publish (the runtime is not a Store framework package) x64 (+ arm64 if wanted), `event_cmd.exe` (x86) bundled as content; connector install/remove UI (never auto-install the first time, auto-update only if the user installed it before, never create the LSM folder, plus an "Export connector to..." fallback because `WindowsApps` is not browsable); IARC age rating; `runFullTrust` justification text; WACK run; Store listing text that states the LSM dependency, a privacy policy (the app talks to Telegram and your SMTP server), notes for certification (how to use the test-event simulator), and a check on using the SimonsVoss/LSM names (trademark permission / nominative use).
8. **Cleanup.** Update `CLAUDE.md` (build/test commands, new layout, delete the "Known hazards" that are resolved), `README.md`, remove temporary spikes; add `.editorconfig`, `Directory.Build.props` (nullable, analyzers) and a CI workflow (test, connector build, `makeappx`).

## 7. Risks / open items
- **Store review**: writing into another vendor's ProgramData folder, mention of third-party trademarks, restricted capability `runFullTrust` needs a justification, and certifiers have no LSM. Mitigations are in phases 0, 4 and 7; fallback is distributing a signed MSIX/installer outside the Store.
- **Signing / Smart App Control**: the connector copied out of the package is a plain exe; sign it (Authenticode) or Windows 11 may block it.
- **Orphaned connector after uninstall**: MSIX has no uninstall hook, so a stale `event_cmd.exe` can remain in LSM's folder; provide a Remove button, and make the connector a silent, cheap no-op when the app is absent.
- **Headless/server use**: a StartupTask only runs at user logon, and the Microsoft Store client is not available on Windows Server. The owner's current server use case is therefore not served by the Store build; keep a sideloadable signed MSIX (or `dotnet publish` zip) as the second distribution channel.
- **Pipe ACL**: granting other accounts write access lets any permitted local user inject events; scope it narrowly and validate frames.
- **`%LOCALAPPDATA%` redirection**: for a packaged app new files go to a per-package private location (reads fall through to the real folder); use a distinct folder name and an "Open data folder" button; the legacy importer reads the old real `%LOCALAPPDATA%\EventMessenger\database.xml`.
- **Telegram.Bot churn**: pin the version and keep all library calls behind `ITelegramGateway`.
- **Behavior changes** in matching/scheduling (monthly rule, admin claim code, per-recipient errors) are deliberate but must be listed in the release notes so the owner's server rules still fire as expected; phase 1 outputs are the reference.
- **Owner inputs needed**: a sanitized copy of the real `database.xml` (tokens/passwords masked), a throwaway Telegram bot token for live tests, Partner Center account / reserved app name, app icon assets, permission for the SimonsVoss/LSM names.
- Not verified here: that `event_cmd.exe` can be replaced while LSM runs it, ARM64 behavior, exact minimum Windows version for .NET 10 self-contained, and whether LSM tolerates a differently built `event_cmd.exe` (should: it only launches it with the argument string).

## 8. Verification (end to end)
1. `dotnet build` + `dotnet test` on the solution (net10); phase-1 expectations pass unchanged.
2. Golden-file test: import sanitized `database.xml`; each canned LSM string selects the same responses as recorded from the old code.
3. Local pipeline: run the app, run `event_cmd.exe "<canned string>"` from a console as a *different* user/elevated shell -> app shows the balloon, Telegram + mail test targets receive the message; kill the app -> `event_cmd_exe.txt` fallback entry appears.
4. Real LSM on the dev machine (config folder exists): connector installed by the app, LSM event fires the new `event_cmd.exe`.
5. Packaged: install the MSIX (`Add-AppxPackage`), toggle StartupTask, reboot -> app starts to tray silently; uninstall -> connector removal path verified; `appcert.exe` passes.
6. Telegram live test (phase 5) and a 24h soak with the app running to confirm a single `getUpdates` loop per token (no 409 in the log).

Additional checks per phase: **phase 4** - a CLI-driven test that runs the new `event_cmd.exe` against the server with `ß`/`ü` in lock names, 10 concurrent clients, and the app not running; **phase 5** - unit tests for the state machine, the 4096-char chunker, recipient selection and 403/429 handling against a fake `ITelegramGateway`; **phase 6** - unit tests for template tokenization/argument quoting and address parsing.

## 9. Critical files
- `EventMessenger/Model/EventObjects/EventObjectHandler.cs` (parse lambda `:103-237`, `EventComparer` `:251-596`) and `EventObjectModel.cs` (`Equals` `:311-472`) - logic to extract.
- `EventMessenger/DataAccessLayer/PipeServer.cs`, `event_cmd/Main.cpp` - protocol rewrite.
- `EventMessenger/Service/TelegramBotService.cs`, `ViewModel/RespConfDlgTelegramBotVM.cs`, `ViewModel/MainWindowViewModel.cs:883-935` (`RestoreFromDB`) - Telegram rewrite.
- `EventMessenger/Model/Scheduler.cs` - replace Itinerary.
- `EventMessenger/Model/ResponseObjects/{EMail,KMTronic,RelayContact,RunApp}*.cs`, `DataAccessLayer/{Security,DatabaseReaderWriter,SettingsReaderWriter,LogWriter,ResourceLoader}.cs` - persistence/secrets/logging.
- `EventMessenger/EventMessenger.csproj`, `App.xaml`, `Resources/Manifest.{de,en}.resx` - port.
- Reusable as is: `3rdParty/MVVMDialogs/*` (`DialogBehavior`), `Resources/*.resx`, the dialog/resource wiring in `App.xaml`.

## 10. Sources
- Telegram.Bot NuGet versions: https://api.nuget.org/v3-flatcontainer/telegram.bot/index.json ; nuspec https://api.nuget.org/v3-flatcontainer/telegram.bot/22.10.5.2/telegram.bot.nuspec
- Telegram.Bot CHANGELOG (to v21): https://github.com/TelegramBots/telegram.bot/blob/master/CHANGELOG.md
- Migration guides: https://telegrambots.github.io/book/migrate/Version-22.x.html , https://telegrambots.github.io/book/migrate/Version-21.x.html
- Bot API changelog: https://core.telegram.org/bots/api-changelog
