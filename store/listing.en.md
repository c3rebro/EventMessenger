# Store listing (English)

*Draft text for Partner Center. Check the tone, fill in the contact details, and read [trademarks.md](trademarks.md) first.*

## Product name

EventMessenger

## Short description (max. 100 characters)

Telegram, e-mail and relay notifications for events of your SimonsVoss LSM locking system.

## Description

EventMessenger turns events of your locking system into notifications. Installed next to the SimonsVoss LSM (Locking System Management) software, it reports who unlocked which door, when a door was opened, closed or left open too long, and when a LockNode input changed, as a Telegram message, an e-mail, or by switching a KMTronic web relay (for example a signal light or a horn).

EventMessenger works together with LSM. It needs LSM Basic Online (or a compatible edition with "Simplified Event Management") on the same computer, and, for door monitoring events, locks that support door monitoring. Without LSM the program starts, can be configured and tested with a built-in event simulator, but it will not receive real events.

**How it works.** LSM can start a small program whenever an event happens. EventMessenger brings that program (the "connector") with it and, when you ask for it, copies it to LSM's configuration folder. The connector hands every event to EventMessenger, which runs in the notification area of the taskbar and decides what to send.

**Rules.** You define rules: which lock, which transponder (person), which kind of event (granted or denied, door opened, door left open, input changed), and which responses run. Responses can be limited to time windows, for example "only at night" or "only on weekends".

**Responses**
- **Telegram:** messages to a Telegram bot you create with @BotFather. New users write to the bot and you approve them with a tap; users you do not approve receive nothing.
- **E-mail:** through any SMTP server (STARTTLS or SSL/TLS).
- **KMTronic web relays:** switch a relay contact on, off, toggle it, or switch it on for a number of seconds.
- **Start a program:** run a program of your choice with the event data as arguments. Switched off until you turn it on in the Options menu, and every program has to be approved by its file fingerprint.

**Good to know**
- Everything stays on your computer. EventMessenger has no account, no cloud service and no telemetry. It connects only to Telegram, to the mail server and to the relays you configure.
- Passwords and bot tokens are stored encrypted for your Windows account.
- English and German user interface.
- *Start with Windows* is optional and off until you switch it on.

EventMessenger is an independent product. It is not affiliated with, endorsed by or supported by SimonsVoss Technologies GmbH.

## Product features (each max. 200 characters)

- Notifications for unlocking, door monitoring and input events of SimonsVoss LSM
- Telegram messages with user approval, e-mails (SMTP) and KMTronic web relay switching
- Rules per lock, transponder and event type, with optional time windows
- Built-in test event simulator: try the whole chain without LSM
- Runs quietly in the taskbar notification area, optional start with Windows
- Your data stays on your PC: no account, no cloud, no telemetry

## Keywords (max. 7)

SimonsVoss, LSM, door notification, Telegram, access control, locking system, relay

## What's new in this version

First release in the Microsoft Store: new connector, rebuilt Telegram support, MailKit e-mail, relay switching over HTTP, optional "Start a program" response, English and German interface.

## Screenshots (at least one, 1366×768 or larger; use demo data)

1. Main window with a few rules (for example "Front door unlocked", "Door left open").
2. The rule editor for an unlocking event.
3. The Telegram bot dialog with a pending user.
4. The test event simulator.
5. The connector dialog (Options > Connector).

Take them with invented lock and person names: nothing from a real installation.

## Contact

- Support e-mail: `<e-mail>`
- Website: `<URL>` (for example the GitHub repository)
- Privacy policy: `<URL of privacy-policy.md>`
- Copyright: `© <year> <publisher>`
