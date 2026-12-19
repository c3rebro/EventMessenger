# Privacy policy / Datenschutzerklärung

*Draft. Fill in the controller and contact details marked `<...>`, then publish this page at a public URL and enter that URL in Partner Center. The statements below describe what the program does; if the program changes, change this page with it.*

---

## English

**Effective:** `<date>`  **Provider:** `<name / company, address>`  **Contact:** `<e-mail>`

### In short

EventMessenger sends **no data to its provider**. It has no account, no analytics, no advertising and no update service. It stores its configuration on your computer and sends notifications only to the services **you** configure.

### What the program processes

EventMessenger receives the events of your SimonsVoss LSM installation from the connector program on the same computer. An event can contain: the time, the type of event (for example "unlocked", "door opened"), the name and serial number of the lock, the name and serial number of the transponder (usually a person), and the result (granted or denied).

### What it stores, and where

On your computer only, in the folder `%LOCALAPPDATA%\EventMessenger` (for the Store version inside the app's private storage, which Windows deletes when the app is uninstalled):

- `config.json`: your rules and responses, Telegram bot names, bot tokens, the Telegram chat IDs and display names of the people who wrote to your bot and their approval status, SMTP and relay settings. Bot tokens and passwords are encrypted for your Windows account (Windows Data Protection API).
- `log\log.txt`: a technical log (start, errors, number of matching rules per event; messages the program could not understand, in shortened form, which may contain lock or transponder names).

### What it sends, and to whom

Only when a rule of yours triggers a response, and only to what you configured:

| Response | Data sent | To | Their privacy terms |
|---|---|---|---|
| Telegram | the message text built from the event (for example lock, person, time, result) | Telegram (api.telegram.org), delivered to the chats you approved | Telegram's privacy policy |
| E-mail | the message text, sender and recipient addresses, your SMTP login | your SMTP server | that of your mail provider |
| KMTronic relay | a switch command with your relay login (the device speaks plain HTTP in your network) | the relay address you entered | none: your own device |
| Start a program | the event data as command line arguments | a program on your computer that you approved | the program's own |

Nothing is sent to the provider of EventMessenger, and the program makes no other network connections. Telegram also sees the messages the people you approved send to your bot (the program reads them to handle registration).

### Your responsibility

If events contain personal data of other people (employees, residents, visitors), you decide who receives it and on what legal basis. Tell the people concerned, and approve only recipients who may see this information.

### Deleting your data

Uninstalling the app deletes its private storage. The connector file `event_cmd.exe` that the program copied into LSM's folder is **not** removed by Windows when the app is uninstalled: use *Options > Connector > Remove* before uninstalling, or delete `C:\ProgramData\SimonsVoss\LockSysMgr\config\event_cmd.exe`. Messages already sent stay with Telegram and the mail servers; delete them there.

### Changes

Changes to this policy are published at this address with a new date.

---

## Deutsch

**Gültig ab:** `<Datum>`  **Anbieter:** `<Name / Firma, Anschrift>`  **Kontakt:** `<E-Mail>`

### Kurz gesagt

EventMessenger sendet **keine Daten an den Anbieter**. Es gibt kein Konto, keine Analyse, keine Werbung und keinen Update-Dienst. Die Konfiguration liegt auf Ihrem Computer, und Benachrichtigungen gehen nur an die Dienste, die **Sie** einrichten.

### Was das Programm verarbeitet

EventMessenger erhält die Ereignisse Ihrer SimonsVoss-LSM-Installation vom Connector-Programm auf demselben Computer. Ein Ereignis kann enthalten: Zeit, Art des Ereignisses (zum Beispiel „geöffnet“, „Tür geöffnet“), Name und Seriennummer der Schließung, Name und Seriennummer des Transponders (meist eine Person) und das Ergebnis (gewährt oder verweigert).

### Was gespeichert wird und wo

Nur auf Ihrem Computer, im Ordner `%LOCALAPPDATA%\EventMessenger` (bei der Store-Version im privaten Speicher der App, den Windows beim Deinstallieren löscht):

- `config.json`: Ihre Regeln und Reaktionen, Namen und Token der Telegram-Bots, Chat-IDs und Anzeigenamen der Personen, die Ihren Bot angeschrieben haben, samt Freigabestatus, SMTP- und Relais-Einstellungen. Bot-Token und Passwörter werden für Ihr Windows-Konto verschlüsselt (Windows-Datenschutz-API).
- `log\log.txt`: ein technisches Protokoll (Start, Fehler, Anzahl passender Regeln je Ereignis; Nachrichten, die das Programm nicht verstanden hat, gekürzt, mit eventuellen Schließungs- oder Transpondernamen).

### Was gesendet wird und an wen

Nur wenn eine Ihrer Regeln eine Reaktion auslöst, und nur an das, was Sie eingerichtet haben:

| Reaktion | Gesendete Daten | An | Datenschutz dort |
|---|---|---|---|
| Telegram | der aus dem Ereignis gebildete Nachrichtentext (zum Beispiel Schließung, Person, Zeit, Ergebnis) | Telegram (api.telegram.org), zugestellt an die freigegebenen Chats | Datenschutzerklärung von Telegram |
| E-Mail | Nachrichtentext, Absender- und Empfängeradressen, Ihre SMTP-Anmeldung | Ihr SMTP-Server | die Ihres Mail-Anbieters |
| KMTronic-Relais | ein Schaltbefehl mit Ihrer Relais-Anmeldung (das Gerät spricht in Ihrem Netz unverschlüsseltes HTTP) | die eingetragene Relais-Adresse | keine: Ihr eigenes Gerät |
| Programm starten | die Ereignisdaten als Argumente der Kommandozeile | ein von Ihnen freigegebenes Programm auf Ihrem Computer | das des Programms |

An den Anbieter von EventMessenger wird nichts gesendet; weitere Netzwerkverbindungen baut das Programm nicht auf. Telegram sieht auch die Nachrichten, die freigegebene Personen an Ihren Bot schreiben (das Programm liest sie, um die Registrierung zu bearbeiten).

### Ihre Verantwortung

Enthalten Ereignisse personenbezogene Daten anderer (Beschäftigte, Bewohner, Besucher), entscheiden Sie, wer sie bekommt und auf welcher Rechtsgrundlage. Informieren Sie die Betroffenen und geben Sie nur Empfänger frei, die diese Informationen sehen dürfen.

### Daten löschen

Beim Deinstallieren wird der private Speicher der App gelöscht. Die Datei `event_cmd.exe`, die das Programm in den Ordner von LSM kopiert hat, wird von Windows beim Deinstallieren **nicht** entfernt: vorher *Optionen > Connector > Entfernen* verwenden oder `C:\ProgramData\SimonsVoss\LockSysMgr\config\event_cmd.exe` löschen. Bereits gesendete Nachrichten bleiben bei Telegram und den Mailservern; dort löschen.

### Änderungen

Änderungen dieser Erklärung werden unter dieser Adresse mit neuem Datum veröffentlicht.
