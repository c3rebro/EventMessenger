# Store-Eintrag (Deutsch)

*Entwurf für das Partner Center. Ton prüfen, Kontaktdaten ergänzen und vorher [trademarks.md](trademarks.md) lesen.*

## Produktname

EventMessenger

## Kurzbeschreibung (max. 100 Zeichen)

Telegram-, E-Mail- und Relais-Meldungen für Ereignisse Ihrer SimonsVoss-LSM-Schließanlage.

## Beschreibung

EventMessenger macht aus Ereignissen Ihrer Schließanlage Benachrichtigungen. Neben der SimonsVoss-Software LSM (Locking System Management) installiert, meldet es, wer welche Tür geöffnet hat, wann eine Tür geöffnet, geschlossen oder zu lange offen gelassen wurde und wann sich ein Eingang eines LockNodes geändert hat: als Telegram-Nachricht, als E-Mail oder durch das Schalten eines KMTronic-Web-Relais (zum Beispiel einer Signalleuchte oder einer Hupe).

EventMessenger arbeitet mit LSM zusammen. Es braucht LSM Basic Online (oder eine kompatible Ausgabe mit „Vereinfachter Ereignisverwaltung“) auf demselben Computer und, für Türüberwachungs-Ereignisse, Schließungen mit Türüberwachung. Ohne LSM startet das Programm, lässt sich einrichten und mit einem eingebauten Ereignis-Simulator testen, empfängt aber keine echten Ereignisse.

**So funktioniert es.** LSM kann bei jedem Ereignis ein kleines Programm starten. EventMessenger bringt dieses Programm (den „Connector“) mit und kopiert es auf Wunsch in den Konfigurationsordner von LSM. Der Connector übergibt jedes Ereignis an EventMessenger, das im Infobereich der Taskleiste läuft und entscheidet, was gesendet wird.

**Regeln.** Sie legen Regeln fest: welche Schließung, welcher Transponder (welche Person), welche Art von Ereignis (gewährt oder verweigert, Tür geöffnet, Tür zu lange offen, Eingang geändert) und welche Reaktionen ausgeführt werden. Reaktionen lassen sich auf Zeitfenster beschränken, zum Beispiel „nur nachts“ oder „nur am Wochenende“.

**Reaktionen**
- **Telegram:** Nachrichten über einen Telegram-Bot, den Sie mit @BotFather anlegen. Neue Benutzer schreiben den Bot an und werden per Fingertipp freigegeben; wer nicht freigegeben wird, bekommt nichts.
- **E-Mail:** über beliebige SMTP-Server (STARTTLS oder SSL/TLS).
- **KMTronic-Web-Relais:** einen Relaiskontakt ein-, ausschalten, umschalten oder für einige Sekunden einschalten.
- **Programm starten:** ein Programm Ihrer Wahl mit den Ereignisdaten als Argumenten ausführen. Ausgeschaltet, bis Sie es im Menü Optionen einschalten; jedes Programm muss über seinen Datei-Fingerabdruck freigegeben werden.

**Gut zu wissen**
- Alles bleibt auf Ihrem Computer. EventMessenger hat kein Konto, keinen Cloud-Dienst und keine Telemetrie. Es verbindet sich nur mit Telegram, dem Mailserver und den Relais, die Sie einrichten.
- Passwörter und Bot-Token werden verschlüsselt für Ihr Windows-Konto gespeichert.
- Deutsche und englische Benutzeroberfläche.
- „Mit Windows starten“ ist optional und aus, bis Sie es einschalten.

EventMessenger ist ein unabhängiges Produkt. Es steht in keiner Verbindung zur SimonsVoss Technologies GmbH und wird von ihr weder empfohlen noch unterstützt.

## Produktmerkmale (je max. 200 Zeichen)

- Benachrichtigungen für Öffnungs-, Türüberwachungs- und Eingangs-Ereignisse von SimonsVoss LSM
- Telegram-Nachrichten mit Benutzerfreigabe, E-Mails (SMTP) und Schalten von KMTronic-Web-Relais
- Regeln pro Schließung, Transponder und Ereignisart, mit optionalen Zeitfenstern
- Eingebauter Ereignis-Simulator: die ganze Kette ohne LSM ausprobieren
- Läuft unauffällig im Infobereich der Taskleiste, optional mit Windows starten
- Ihre Daten bleiben auf Ihrem PC: kein Konto, keine Cloud, keine Telemetrie

## Schlüsselwörter (max. 7)

SimonsVoss, LSM, Türmeldung, Telegram, Zutrittskontrolle, Schließanlage, Relais

## Neuigkeiten in dieser Version

Erste Version im Microsoft Store: neuer Connector, neu aufgebaute Telegram-Anbindung, E-Mail mit MailKit, Relais-Schalten über HTTP, optionale Reaktion „Programm starten“, deutsche und englische Oberfläche.

## Screenshots

Siehe [listing.en.md](listing.en.md): mit erfundenen Schließungs- und Personennamen aufnehmen, nichts aus einer echten Anlage.
