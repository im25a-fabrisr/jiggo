# Jiggo

Jiggo ist ein kleiner 3D-Begleiter für den Windows-Desktop. Du kannst ihn frei über den Bildschirm ziehen, drehen und durch Anklicken einen Textchat öffnen. Beim Loslassen landet er auf der Taskleiste des Hauptbildschirms.

![Jiggo mit geöffnetem Chatfenster](Jiggo%20Chat.png)

## Starten

Auf Windows 11 mit .NET Framework 4.8 kannst du Jiggo in PowerShell bauen und starten.

```powershell
.\build.ps1
.\build\Jiggo.exe
```

Das [fertig exportierte Desktop-Modell](blender/jiggo-companion.model) ist im Repository enthalten.

## Bedienung

| Eingabe | Wirkung |
| --- | --- |
| Klick | Öffnet die Sprechblase. |
| Linke Maustaste halten und ziehen | Trägt Jiggo an seiner Kapuze. Seine Beine baumeln leicht. Beim Loslassen landet er auf der Taskleiste unter der Stelle, an der du ihn losgelassen hast. |
| Mausrad | Dreht die Figur. |
| Strg und Mausrad | Ändert die Größe. Seine Füße bleiben auf Höhe der Taskleiste. |
| Rechtsklick | Öffnet das Menü. Dort lässt sich Jiggo beenden. |
| Esc im Chat | Schließt die Sprechblase. |

Wähle in der Sprechblase **Weiter mit ChatGPT** und bestätige die Freigabe im Browser. Jiggo verwendet die freigegebene ChatGPT-Anmeldung für einen eigenen Textchat. Die Unterhaltung liegt während der Sitzung im Arbeitsspeicher, und Windows schützt die gespeicherte Anmeldung für dein Benutzerkonto. [Offizieller Anmeldeweg](https://developers.openai.com/siwc/token-sharing-open-source)

Über die **Modellauswahl** kannst du ein für dein Konto verfügbares Modell wählen. Jiggo merkt sich deine Auswahl. Wenn GPT-6 Luna verfügbar ist, ist es die sparsame Voreinstellung. [OpenAI-Modellübersicht](https://developers.openai.com/api/docs/models)

**Bildschirm zeigen** nimmt ein einzelnes Bild eines ausgewählten Monitors auf. Du kannst die Vorschau vor dem Senden entfernen. Jiggo übermittelt sie mit der aktuellen Nachricht und hält den Screenshot währenddessen im Arbeitsspeicher.

## Das Modell bearbeiten

Öffne [Jiggo.blend](assets/Jiggo.blend) in Blender 5.3. Die Modelltexturen sind in der Datei enthalten. Verwende nach Änderungen den [Desktop-Exporter](blender/export_desktop.py) und starte den Build erneut.

```powershell
blender -b .\assets\Jiggo.blend --python-exit-code 1 --python .\blender\export_desktop.py -- --companion
.\build.ps1
```

Die Animationen und die Chat-Sprechblase sitzen im [Desktop-Code](blender/). Der [Bauplan](jiggo-bauplan.md) dokumentiert die weiteren Projektideen.
