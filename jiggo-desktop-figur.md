# jiggo – Desktop-Figur mit Chat

Stand 16. Dezember 2026

Eine kleine, selbst gezeichnete Person sitzt in einer Ecke des Windows-Desktops, auch über anderen Programmen. Wenn der Chat geschlossen ist, kann sie dort eigene Animationen abspielen. Der Textchat mit ChatGPT ist die Hauptfunktion. Die Figur soll Fragen zum aktuell sichtbaren Bildschirminhalt beantworten können.

Die Zeichnungen und die gewünschten Animationen entstehen im Lauf des Projekts. Zeichenstil, Posen und Bewegungen lassen sich im Prototyp ausprobieren.

## Vorschlag für die erste Version

Ein Klick auf die Figur öffnet einen kleinen Textchat. Eine Taste «Bildschirm zeigen» fügt der Frage einen aktuellen Schnappschuss des gewählten Fensters oder Monitors hinzu. Bei geschlossenem Chat spielt die Figur ihre Ruheanimationen ab. Ob wir einzelne Animationsbilder oder ein Live2D-Modell verwenden, hängt von den Zeichnungen und Bewegungen ab.

## Ähnliche Projekte

Die Angaben stammen aus der Dokumentation und den Repos. Die Apps wurden nicht lokal getestet.

| Projekt | Was für jiggo relevant ist | Quelle |
| --- | --- | --- |
| ChatGPT Pets | Offizielle Desktop-Funktion für eine schwebende eigene Figur und direkten Chat. Unter Windows öffnen Appshots im Hauptfenster. Über die Figur gestartete Chats liegen ausserhalb von Projekten. | [OpenAI](https://learn.chatgpt.com/docs/pets) |
| Mellow | Animierter Windows-Begleiter mit Bildschirmhilfe auf Anfrage und Codex-Anbindung. AGPL-3.0 mit Vorgaben für Namensnennung und eigene Gestaltung. | [GitHub](https://github.com/Tarun-032/Mellow) |
| Clippy Companion | Windows-Overlay mit Chat und schrittweiser Bildschirmhilfe per Screenshot, über Codex oder Claude. Der eigene App-Code steht unter MIT, die Microsoft-Figur hat eigene Rechte. | [GitHub](https://github.com/KAZUyOTO/clippy-companion) |
| Desktop Kanojo | Windows-Overlay mit eigener Live2D-Figur, lokalem oder Cloud-Chat und optionalen Bildschirmchecks. Frühes Projekt unter Apache-2.0. | [GitHub](https://github.com/lshhhhhhh/desktop-kanojo) |
| OpenMimicry | MIT-lizenzierte Vorlage für 2D-Figuren, Animationen und Textchat. Das Repo dokumentiert eine auf Windows 11 geprüfte Beta. | [GitHub](https://github.com/Gabriel382/OpenMimicry) |
| TheEye | Referenz für die Auswahl eines Windows-Fensters und die Analyse von Screenshot und zugänglichem Text über OpenAI oder Ollama. | [GitHub](https://github.com/erentechlabs/The-Eye) |
| AI Desktop Pet | Animierte Figuren mit Chat und einmaliger Bildschirmfreigabe. Chat läuft über Convai. Das Repo weist MIT und zusätzliche Komponentenlizenzen aus. | [GitHub](https://github.com/AkshitIreddy/AI-Desktop-Pet) |
| Sumikko Mascot | Beispiel für eine Figur in der Ecke, die aus wenigen transparenten PNGs animiert wird. App-Code unter MIT, Figurenbilder mit eigenen Bedingungen. | [GitHub](https://github.com/rotejin/sumikko-mascot/blob/main/README.en.md) |
| Mochi | Windows-Pixelkatze, die je nach Bildschirminhalt ihre Animation ändert. Schickt bei Verhaltensentscheidungen Bildschirmbilder an das konfigurierte Modell. | [GitHub](https://github.com/NatBrian/mochi-llm-pet) |
| Waey | Bildschirmbezogener Chat mit Overlay, Screenshots und Infos zur sichtbaren Windows-Oberfläche. | [GitHub](https://github.com/khaled-dragon/Waey) |
| AIRI | Grössere selbst hostbare Plattform für animierte Live2D- und 3D-Avatare mit Sprachchat. MIT. | [GitHub](https://github.com/moeru-ai/airi) |
| Open-LLM-DeskAgent | Frühes Live2D-Projekt mit OpenAI-Anbindung sowie Aufnahme und OCR des Bildschirms. MIT. | [GitHub](https://github.com/baotri2k6/Open-LLM-DeskAgent) |
| Codex Clippy | Experiment mit ChatGPT-Konto und Chatverlauf. Das Repo beschreibt den dafür verwendeten ChatGPT-Transport als undokumentiert. | [GitHub](https://github.com/xsploit/codex-clippy) |
| VS Code Pets | Vorlage für Animationen und Verhalten innerhalb von VS Code. | [GitHub](https://github.com/tonybaloney/vscode-pets) |

**Vorschlag** Die offizielle ChatGPT-Figur bietet den direktesten Weg für den Chat. Für eine eigenständige App mit frei steuerbaren 2D-Animationen ist OpenMimicry eine passende Vorlage. TheEye und Clippy Companion zeigen Varianten für Bildschirmhilfe auf Anfrage.

**Chat-Verbindung** Die OpenAI Responses API akzeptiert Bild und Text. Eine eigene API-App führt ihren eigenen Verlauf, und die API-Abrechnung wird separat verwaltet. OpenAI dokumentiert auch «Sign in with ChatGPT» für geeignete Open-Source-Apps. [Bildeingaben](https://developers.openai.com/api/docs/guides/images-vision?api-mode=responses) · [Abrechnung](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform) · [Sign in with ChatGPT](https://developers.openai.com/siwc)
