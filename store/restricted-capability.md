# Restricted capability: runFullTrust

*Partner Center: Submission options > Restricted capabilities > "Describe why your app needs this capability". Paste the block below.*

```
EventMessenger is a classic desktop (WPF/.NET) program that cannot run in an app container. It must (1) host a named pipe, "EA2pipe", that a separate, non-packaged process reaches: the helper event_cmd.exe, which the SimonsVoss LSM software starts for every lock event outside of this package; (2) on the user's explicit request, copy that helper into LSM's configuration folder under C:\ProgramData\SimonsVoss\LockSysMgr\config, because LSM looks for it only there; (3) optionally, if the user switches it on, start programs that the user approved. Besides that it makes ordinary outbound connections to Telegram, to the user's SMTP server and to relay devices on the user's network. It has no background service; it runs while the user is signed in (optionally started at sign-in through a user-controlled startup task).
```

Why each point needs full trust, in short:

| Need | Why a packaged AppContainer/UWP app cannot do it |
|---|---|
| Pipe reachable by a non-packaged helper started by LSM | an AppContainer cannot create machine-wide named pipes that arbitrary desktop processes open |
| Writing the helper into `C:\ProgramData\SimonsVoss\...` | writes outside the package/AppData are only possible for full-trust desktop apps (verified: they are real files and visible to LSM) |
| Starting user-approved programs | not available to AppContainer apps |

The capability is declared once in `package/AppxManifest.template.xml` and is the only one. A test (`ManifestTests`) fails if another capability is added.
