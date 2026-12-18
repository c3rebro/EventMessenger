# Phase 0 spike: results (2026-12-18)

Throwaway probe, run on the dev machine (Windows 11, Developer Mode on, LSM installed, Smart App Control **off**).
A stub full-trust exe was registered loose with `Add-AppxPackage -Register` (`packagedClassicApp`, `runFullTrust`,
execution alias `em_spike.exe`) and run packaged; results were then inspected from an **unpackaged** shell.
Reproduce with `spike.ps1 -Step build|pack|register|probe|pipe|cleanup|unregister`. Everything it created was removed afterwards
(the LSM config folder is back to its original 4 files).

| # | Question | Result |
|---|----------|--------|
| a | Can the packaged app copy an exe into `C:\ProgramData\SimonsVoss\LockSysMgr\config\`, and is it a **real** file visible to unpackaged processes? | **Yes.** Copy succeeded without elevation; the file exists on disk when checked from an unpackaged shell. ACL is inherited from the folder (`Users` FullControl). |
| a2 | Are direct writes to `C:\ProgramData\...` virtualized? | **No**, real files (also confirmed from the unpackaged shell). |
| c | `%LOCALAPPDATA%` writes? | **Redirected** to the package-private store (`%LOCALAPPDATA%\Packages\<pfn>\LocalCache\Local\...`); the real path does not get the file. The store is deleted on uninstall. |
| c2 | What does uninstall leave behind? | The copied connector and anything under ProgramData **stay** (orphaned); only the private store goes. Needs a Remove button / documented manual step. |
| b | Can an unpackaged process (the copied exe, running from the LSM folder with no package identity) reach a pipe hosted by the packaged app? | **Yes** (same user): connected, sent a UTF-8 payload containing `Ü`/`ß`, got the ACK. |
| m | Does `makeappx pack` accept the manifest (`runFullTrust`, `uap3:AppExecutionAlias`)? | **Yes**, package creation succeeded. |

**Go/no-go: GO** for "the app copies `event_cmd.exe` into LSM's config folder itself". Phases 4 and 7 may rely on it.
Note a side effect worth using: an `AppExecutionAlias` lets an unpackaged shell start the packaged exe *with* identity and arguments.

## Not covered (still open)
- A second standard user / a different account or session (stand-in for an LSM service) opening the pipe. Only same-user was tested. The explicit `PipeSecurity` (Authenticated Users read/write) was set but is untested across accounts.
- Smart App Control enforcement: it is **off** on this machine (`VerifiedAndReputablePolicyState=0`), so unsigned-connector blocking could not be observed.
- How to detect a `desktop:StartupTask` logon activation (needs the Windows SDK TFM and a real StartupTask extension).
- `appcert.exe` (WACK) run, `uap10:RuntimeBehavior="win32App"`/`mediumIL` variant, Hardcodet tray icon on net10, signed MSIX install, one real LSM event end to end.
