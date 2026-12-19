# Age rating (IARC questionnaire)

*Partner Center: Age ratings. Category: **Utility / productivity tool**. These are the answers that match the program; answer the questionnaire yourself on the day (it changes), and correct anything below that is no longer true.*

| Question | Answer | Why |
|---|---|---|
| Violence, blood, fear | No | none |
| Sexual content or nudity | No | none |
| Profanity, crude humor | No | none |
| Controlled substances (drugs, alcohol, tobacco) | No | none |
| Gambling, simulated gambling | No | none |
| Users can interact with each other / user-generated content | **No** | the program has no chat, forum or sharing; it sends automated notifications that the owner configured. (People who write to the Telegram bot get a status reply; that is Telegram, not a feature of the program.) |
| Shares the user's location with others | No | none |
| Allows purchases of digital goods | No | free, no in-app purchases, no ads |
| Unrestricted internet access / browser | No | it contacts only the services the user configured |
| Collects personal information | See the privacy policy | processed data stays on the user's PC and goes only to the user's own services |

Expected result: the lowest rating of every system (PEGI 3, ESRB Everyone, USK 0, IARC 3+).

Other submission settings that go with it:

- Price: free (decision of the owner), no in-app products, no ads.
- Category: Utilities & tools (or Productivity).
- Availability: Windows 10 and 11 desktop (min. build 19041), x64 (an arm64 package is possible with `tools\build-msix.ps1 -Architecture arm64` but untested).
- "App uses the Windows Store's restricted capability": yes, [restricted-capability.md](restricted-capability.md).
- Support for Windows 10 S mode / Windows Server: **not possible** (full-trust app; the Store client does not exist on Windows Server; LSM servers that run the program without a signed-in user are not served by the Store build, see the README of the repository).
