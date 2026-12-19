# Microsoft Store submission

Everything needed for the Partner Center submission that can be prepared in the repository. The fields of Partner Center are named as they appear there.

| File | Goes into |
|---|---|
| [listing.en.md](listing.en.md), [listing.de.md](listing.de.md) | *Store listings*: description, features, keywords, short description |
| [privacy-policy.md](privacy-policy.md) | *Properties > Privacy policy URL* (host it somewhere public, e.g. GitHub Pages; the repository already has a `_config.yml`) |
| [certification-notes.md](certification-notes.md) | *Submission options > Notes for certification*, including how a tester can use the app without LSM |
| [restricted-capability.md](restricted-capability.md) | *Submission options > Restricted capabilities* (`runFullTrust`) |
| [age-rating.md](age-rating.md) | *Age ratings* (IARC questionnaire) |
| [trademarks.md](trademarks.md) | *Properties*, the listing text and the decision about the names SimonsVoss / LSM |
| `assets/` | Placeholder images for the listing (generated from `docs/eventmessenger_logo.png`, **replace with real artwork**) |

## Building the package

```powershell
# one time: the Store identity from Partner Center (Product management > Product identity)
.\tools\build-msix.ps1 -IdentityName '<Package/Identity/Name>' -Publisher '<Package/Identity/Publisher, CN=...>' -PublisherDisplayName '<Package/Properties/PublisherDisplayName>'
```

The result is `artifacts\EventMessenger_<version>_x64.msix`, unsigned: Partner Center signs what is uploaded. The version comes from `<Version>` in `src\EventMessenger.App\EventMessenger.App.csproj` (three parts) plus `.0`; every submission needs a higher version than the last.

For an installable test package: `.\tools\new-test-certificate.ps1`, then `.\tools\build-msix.ps1 -CertificateThumbprint <thumbprint>`; Windows installs it only after the certificate was imported into *Trusted People* by an administrator (the script prints the command). Without any certificate, `.\tools\build-msix.ps1 -LayoutOnly` plus `Add-AppxPackage -Register artifacts\layout-x64\AppxManifest.xml` installs the folder loose (needs Developer Mode).

## What was verified, and what was not

Verified on a Windows 11 machine with LSM installed, with the package registered loose (`Add-AppxPackage -Register`) and driven through UI Automation:

- the package registers with its manifest (`runFullTrust`, startup task), the program runs with package identity, its data goes to the package's private store and the real `%LOCALAPPDATA%\EventMessenger` is never created;
- the connector is installed from the dialog into `C:\ProgramData\SimonsVoss\LockSysMgr\config` **by the packaged program without elevation**, is a real file for unpackaged processes, reaches the packaged program through the pipe (exit code 0), and *Remove* leaves the folder exactly as it was;
- *Start with Windows* switches the real startup task on and off (`Disabled` → `Enabled` → `Disabled`); the one-time connector hint appears once and installs nothing by itself;
- a second start brings the first window back and ends; `--minimized` starts to the tray; File > Exit shuts down in order;
- `makeappx pack` accepts the manifest; the package is self-contained (x64).

**Not verified** (needs something this machine could not do):

- **WACK (`appcert.exe`)** needs an elevated shell. Run it before the first submission, on the *signed* test package (WACK installs the package):
  ```powershell
  & "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe" reset
  & "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe" test -appxpackagepath .\artifacts\EventMessenger_<version>_x64.msix -reportoutputpath .\artifacts\wack.xml
  ```
- **Start at logon**: the program recognizes a startup-task launch through the activation kind (`AppInstance.GetActivatedEventArgs`) and then starts to the tray. That path only runs at a real sign-in; if the recognition fails the program simply shows its window. Check once after enabling *Start with Windows* and signing out and in (the log line `Start: ... started to tray=True` in the data folder says what happened).
- **Smart App Control** (it was off on the test machine, so the block itself was never seen): the connector is copied out of the package as a plain, unsigned exe, and Smart App Control has no exception list. The connector dialog warns when it is on, tests whether the connector runs (exit code 3 without arguments) and the program repeats that test at start; the only real fix is a signed `event_cmd.exe` (decided against for now). Verified: the dialog and the start test run correctly inside the packaged app; **not verified**: what Windows does when it really blocks (the mapping of the error codes 4551/1260 is from documentation).
- **Another Windows account or session** for the pipe (LSM may run as a different user: the option *Allow all local users to send events* exists for that case, but it was only tested for the same user), **ARM64**, **Windows 10**, a machine **without any .NET installed**, and the actual Partner Center upload.

## Owner to-do list

1. Partner Center account, reserve the app name (is `EventMessenger` free?), note the three identity values for `build-msix.ps1`.
2. **Trademarks**: read [trademarks.md](trademarks.md) and decide; the listing mentions SimonsVoss and LSM.
3. Real artwork (the images in `assets/` are generated placeholders), at least one screenshot taken with demo data (no real door or person names), see [listing.en.md](listing.en.md).
4. Host the privacy policy, fill in the contact details marked `<...>` in it and in the listings.
5. Code-signing certificate for the connector: **decided not to buy one** for now. Smart App Control is handled by the warning and the connector test; revisit it if customers report blocked connectors (a signed `event_cmd.exe` is the only real fix).
6. Live checks that need real accounts: a Telegram bot with two Telegram accounts, a real mail server, a KMTronic relay, a RunApp program (the checklists of phases 5 and 6 in `REFACTOR_PLAN.md`), and one real LSM event end to end.
7. The server that has run the old EventMessenger for years: set `autoCheckForUpdates` to `False` in its `settings.xml` while the old program still runs, and never let the old and the new program poll the same Telegram bot token at the same time.
