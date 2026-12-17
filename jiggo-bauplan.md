# jiggo – Bauplan für die Desktop-Figur

Stand 17. Dezember 2026 · Zielplattform Windows 11

## 1. Was die erste Version können soll

Eine kleine, selbst gezeichnete Person sitzt unten rechts über den Fenstern auf deinem Desktop. Sie spielt eigene Animationen ab, wenn du sie gerade nicht brauchst. Mit einem Klick auf die Figur öffnest du den Textchat. Der Chat bleibt während der Unterhaltung neben der Figur und lässt sich mit Escape wieder schliessen.

- **Normale Frage.** Du schreibst in den Chat und siehst die Antwort Stück für Stück.
- **Frage zum Bildschirm.** Du drückst «Bildschirm zeigen», wählst ein Fenster oder einen Monitor, siehst eine Vorschau und sendest sie zusammen mit der Frage. Beispiel «Was bedeutet die Fehlermeldung hier?».
- **Chat geschlossen.** Die Figur bleibt in ihrer Ecke. Eine Pause zwischen Animationen gibt ihr Zeit, ruhig zu sitzen.
- **Figur verstecken.** Über das Symbol neben der Windows-Uhr kannst du jiggo anzeigen, ausblenden oder beenden.

Für die Entwicklung reicht eine neutrale Platzhalterfigur. Die endgültige Person, ihr Stil und die konkreten Bewegungen entstehen aus deinen Zeichnungen und Wünschen. Der Platz unten rechts und die Taste zur Bildschirmfreigabe sind Vorschläge für die erste Version.

## 2. Technischer Aufbau

**Vorschlag** Electron mit TypeScript, HTML und CSS. Damit lassen sich sowohl das Desktop-Fenster als auch die Oberfläche bauen. Die erste Version läuft als eigenständige Windows-App und lässt sich mit einem Platzhalter und simulierten Antworten starten. OpenMimicry ist die Referenz für austauschbare Figuren, TheEye für die Auswahl eines Fensters. [Electron BrowserWindow](https://www.electronjs.org/docs/latest/api/browser-window/) · [OpenMimicry](https://github.com/Gabriel382/OpenMimicry) · [TheEye](https://github.com/erentechlabs/The-Eye)

| Bauteil | Aufgabe |
| --- | --- |
| Figurenfenster | Kleines transparentes Fenster im Vordergrund. Zeigt die Figur und reagiert auf Klicks. Richtet sich am nutzbaren Monitorbereich oberhalb der Taskleiste aus. |
| Chatfenster | Separates Fenster neben der Figur. Enthält Verlauf, Eingabe, Stopp-Taste und die Vorschau des gewählten Bilds. |
| Hauptprozess | Steuert Fenster, Monitorwechsel und Tray. Verarbeitet die explizite Bildschirmfreigabe, hält das Bild vorübergehend im Speicher und sendet die Anfrage. |
| Chat-Anbindung | Eine gemeinsame Schnittstelle für den simulierten Chat und die OpenAI-Anbindung. Gibt Textabschnitte, Abschluss, Abbruch und Fehler an die Oberfläche zurück. |
| Figurenpaket | Enthält die gezeichneten Bilder und Angaben zu Reihenfolge, Tempo und Wiederholung. Lässt sich unabhängig vom Chat austauschen. |

Die beiden Fenster laden lokale Oberflächen. Eine kleine Electron-Preload-Schnittstelle verbindet sie mit dem Hauptprozess. Der Chat darf so zum Beispiel «Nachricht senden» und «Aufnahme auswählen» anfragen. API-Schlüssel und die Netzwerkanfrage liegen im Hauptprozess. [Electron Context Isolation](https://www.electronjs.org/docs/latest/tutorial/context-isolation) · [Electron Security](https://www.electronjs.org/docs/latest/tutorial/security)

```mermaid
flowchart TD
    Figur["Desktop-Figur"] -->|Klick| Chat["Chatfenster"]
    Chat -->|Text senden| App["Electron-Hauptprozess"]
    Chat -->|Bildschirm zeigen| Fenster["Fenster oder Monitor auswählen"]
    Fenster --> Vorschau["Bildvorschau mit Entfernen"]
    Vorschau -->|Frage mit Bild senden| App
    App -->|Anfrage| Modell["OpenAI-Modell"]
    Modell -->|Antwort als Stream| App
```

## 3. Reihenfolge beim Bauen

| Etappe | Was wir umsetzen | Fertig, wenn … |
| --- | --- | --- |
| **1. Figur und Fenster** | Electron-Projekt anlegen. Platzhalter unten rechts einblenden, separates Chatfenster per Klick öffnen, Escape und Tray einrichten. | Du kannst jiggo öffnen, verstecken und erneut anzeigen. Beim Sitzen in der Ecke behält das gerade aktive Programm den Fokus. Klicks neben der Figur kommen bei der App darunter an. |
| **2. Chat mit simulierten Antworten** | Freitext, Verlauf im laufenden Chat, neue Unterhaltung, laufende Antwort, Stopp und Fehlermeldung. | Du kannst eine Unterhaltung führen, die Antwort abbrechen und nach einem simulierten Fehler weiterchatten. |
| **3. OpenAI anbinden** | Text über die Responses API senden. Antwort als Stream anzeigen und Anfrage mit der Stopp-Taste abbrechen. | Zwei aufeinanderfolgende Fragen funktionieren, wobei sich die zweite auf die erste beziehen kann. Fehlender Schlüssel, fehlendes Internet und API-Limits werden verständlich angezeigt. |
| **4. Bildschirm zeigen** | Quelle wählen, einen Frame aufnehmen, Vorschau anzeigen und den Frame erst mit der Frage senden. | jiggo erklärt eine absichtlich angezeigte Testfehlermeldung. Nach «Entfernen» oder «Abbrechen» bleibt die nächste Nachricht eine reine Textfrage. |
| **5. Eigene Figur einbauen** | Zeichnungen auf eine einheitliche Bildfläche bringen, Platzhalter ersetzen und die gewünschten Bewegungen einbinden. | Die Figur springt beim Wechsel zwischen Zuständen nicht im Fenster und kehrt nach jeder Einmalanimation zur Sitzpose zurück. |
| **6. Windows-Build** | App mit Electron Forge paketieren, Installieren, Starten und Schliessen auf deinem Laptop durchspielen. | jiggo startet über das Windows-Startmenü, erscheint im Tray und lässt sich vollständig beenden. Ein Neustart der App stellt die Figurenposition wieder her. |

Etappe 4 kann mit einem simulierten Modell neben Etappe 3 vorbereitet werden. Etappe 5 wartet auf die Zeichnungen. Die übrigen Etappen brauchen nur den Platzhalter. [OpenAI Streaming](https://developers.openai.com/api/docs/guides/streaming-responses) · [Electron Forge für Windows](https://www.electronforge.io/config/makers/squirrel.windows)

## 4. ChatGPT-Verbindung

**Stand der Desktop-Beta 6.** Ein Klick auf Jiggo öffnet den Textchat als Sprechblase. Die Schaltfläche «Weiter mit ChatGPT» startet die offizielle Anmeldung im Browser. Jiggo prüft die Rückleitung und speichert die Sitzung verschlüsselt für das Windows-Benutzerkonto. Der Chat nutzt den freigegebenen ChatGPT-Plan. Jiggo hält den eigenen Verlauf im Arbeitsspeicher und zeigt Antworten während des Empfangs. Mit «Stopp» lässt sich eine laufende Antwort abbrechen. [Anmeldung für lokale Apps](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) · [Streaming mit dem ChatGPT-Plan](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)

Für den ersten echten Test ist ein **OpenAI-API-Zugang** der kleinste technische Schritt. Der Entwicklungsprototyp liest den Schlüssel aus einer lokalen Umgebungsvariable. Wenn die installierbare Version einen eigenen Schlüssel abfragt, lässt sich dieser mit Electron `safeStorage` für das Windows-Benutzerkonto verschlüsseln. Der Build enthält keinen API-Schlüssel. Ein bildfähiges Modell erhält Text und optional ein Bild in derselben Anfrage. [OpenAI-Bildeingaben](https://developers.openai.com/api/docs/guides/images-vision?api-mode=responses) · [Electron safeStorage](https://www.electronjs.org/docs/latest/api/safe-storage/)

Die API-Variante führt den jiggo-Verlauf als eigenen Chat. Für die erste Version halten wir den Verlauf der geöffneten Unterhaltung im Arbeitsspeicher. Die API hat eine eigene Abrechnung. Falls für dich der direkte Login mit deinem ChatGPT-Abo wichtig ist, prüfen wir den offiziellen Weg **«Sign in with ChatGPT»** für geeignete Open-Source-Apps. Die Anmeldung und der Zugriff auf den Verlauf dieses konkreten Chats sind zwei verschiedene Anforderungen. Die dokumentierte Anmeldung erlaubt geeigneten Apps, Anfragen über den Plan zu stellen. Die Verfügbarkeit prüfen wir vor der Einbindung. [OpenAI Conversation State](https://developers.openai.com/api/docs/guides/conversation-state) · [OpenAI-Abrechnung](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform) · [Sign in with ChatGPT](https://developers.openai.com/siwc)

## 5. Bildschirmaufnahme im Detail

1. **Quelle auswählen.** Electron listet die verfügbaren Fenster und Monitore. Die App zeigt deren Namen zur Auswahl.
2. **Ein Bild aufnehmen.** jiggo erfasst von der gewählten Quelle einen einzelnen Frame. Für den Prototyp prüfen wir zunächst Electron-Aufnahmen mit grösserer Thumbnail-Auflösung. Falls auf dem Testlaptop kleine Schrift unscharf bleibt, verwenden wir für die ausgewählte Quelle einen kurz geöffneten Capture-Stream und stoppen ihn direkt nach dem Frame.
3. **Vorschau ansehen.** Du siehst den Ausschnitt direkt am Entwurf. Mit «Entfernen» verwirfst du ihn. Falls das gewählte Fenster geschlossen wurde oder Windows die Quelle leer liefert, kannst du eine andere Quelle wählen.
4. **Mit Frage senden.** Erst «Senden» übermittelt das Bild zusammen mit deinem Text an das gewählte Modell. jiggo hält die Datei lokal im Arbeitsspeicher und verwirft sie nach dem Senden oder Abbrechen. Eine weitere Frage kann sich auf die Textantwort beziehen. Für einen neuen Blick auf den Bildschirm wählst du eine neue Aufnahme.

Der erste Praxistest findet mit einer harmlosen Fehlermeldung statt. Wir testen ein einzelnes Fenster, einen ganzen Monitor und unterschiedliche Windows-Skalierungen. Beim Erfassen eines Monitors blenden wir die jiggo-Fenster kurz aus, damit sie den Inhalt der Aufnahme nicht verdecken. [Electron desktopCapturer](https://www.electronjs.org/docs/latest/api/desktop-capturer/) · [Electron screen](https://www.electronjs.org/docs/latest/api/screen)

## 6. Deine Zeichnungen und Animationen

Als Startformat eignen sich transparente PNG-Einzelbilder auf einer gleich grossen Fläche. Die Sitzposition und der Auflagepunkt bleiben pro Bild an derselben Stelle. So können wir die Bilder abspielen, ohne dass die Figur bei jedem Frame im Fenster wackelt. Für die ersten Tests genügt je ein Platzhalterbild pro Zustand. Sobald deine Zeichnungen da sind, entscheiden wir, ob diese Bildtechnik passt oder ob du für feinere, durchgehende Bewegungen ein Live2D-Modell möchtest.

| Zustand | Wann die Figur ihn verwendet |
| --- | --- |
| **Sitzen** | Der Chat ist geschlossen und es läuft gerade keine Bewegung. |
| **Kurze Animation** | Nach einer Ruhepause darf eine Bewegung aus deiner späteren Liste abgespielt werden. Danach geht es zurück zur Sitzpose. |
| **Aufmerksam** | Du öffnest den Chat. |
| **Denken** | Deine Nachricht wurde gesendet und die erste Antwort ist unterwegs. |
| **Antworten** | Der Text erscheint. Nach Abschluss wechselt die Figur zum aufmerksamen Zustand oder zur Sitzpose. |

Du kannst später eine Skizze der Sitzpose und eine Liste der gewünschten Bewegungen schicken. Für jede Bewegung reicht zuerst eine Beschreibung und ungefähr, wie lange sie dauern soll. Die App kann diese Infos in einem kleinen Manifest verwalten, zum Beispiel mit Dateinamen, Bilddauer und Wiederholung.

## 7. Abnahme der ersten Version

- [ ] jiggo sitzt über einem normalen Windows-Fenster und nimmt dem geöffneten Programm beim Erscheinen nicht den Fokus.
- [ ] Klick auf die Figur öffnet den Textchat. Escape schliesst ihn. Das Tray-Menü kann die Figur ausblenden, anzeigen und die App beenden.
- [ ] Ein Fenster oder Monitor lässt sich auswählen. Die Bildvorschau entspricht dem tatsächlich gesendeten Ausschnitt. Entfernen und Abbrechen verhindern eine Übermittlung.
- [ ] Eine Antwort erscheint schrittweise. Abbrechen beendet die laufende Anfrage. Ein Fehler lässt den Chat weiter benutzbar.
- [ ] Die Figur bleibt erreichbar, wenn wir die Monitorauflösung ändern oder einen zweiten Monitor abziehen.
- [ ] Chat und Screenshot funktionieren mit der Platzhalterfigur. Nach dem Einbau deiner Zeichnungen lässt sich dasselbe Verhalten erneut prüfen.

**Erster konkreter Bauabschnitt** Etappen 1 und 2 ergeben einen klickbaren Prototyp. Damit kannst du entscheiden, ob die Grösse, die Ecke und das Öffnen des Chats sich so anfühlen, wie du es dir vorgestellt hast. Danach folgen die echte Modellverbindung und der Bildschirm.
