<img src="docs/icon.png" width="96" alt="">

# Geisterhand

> [!IMPORTANT]
> **Geisterhand geht woanders weiter.** Die aktuelle Fassung ist **[Geisterhand Ultra](https://github.com/Boschkoo/geisterhand-ultra)** (ab 0.14.0): schneller, sie sagt der KI nach jedem Schritt, was sich geändert hat, und schützt Passwörter und Zugangsschlüssel von vornherein. Herunterladen kannst du sie dort oder auf [geisterhand.tech](https://geisterhand.tech/). Zum Umsteigen legst du die neue `geisterhand.exe` an die Stelle der alten; die Verbindung zu deiner KI bleibt. Dieses Repository enthält das erste Geisterhand bis 0.13.6 und wird nicht weiterentwickelt.

**Gib deinem KI-Assistenten einen eigenen, versteckten Windows-Bildschirm. Maus, Tastatur und Spiel bleiben bei dir.**

[English version](README.md) · [geisterhand.tech](https://geisterhand.tech/)

![Du spielst auf deinem Bildschirm, die KI füllt auf ihrem versteckten Bildschirm eine Tabelle aus](docs/demo.gif)

**Video (englisch gesprochen):** [30 Sekunden](https://github.com/Boschkoo/geisterhand/raw/main/video/geisterhand-short.mp4) · [lange Fassung, 98 Sekunden](https://github.com/Boschkoo/geisterhand/raw/main/video/geisterhand.mp4), deutsche Untertitel im Ordner `video`

Geisterhand gibt deiner KI einen eigenen, unsichtbaren Windows-Desktop. Dort öffnet sie Programme und Websites, liest Knöpfe und Felder als Text, klickt und tippt. Du spielst oder arbeitest ungestört weiter. Es läuft mit Claude und anderen KI-Anwendungen, die MCP können.

Geisterhand ist neu und bisher nur auf einem PC mit Windows 11 getestet. Wenn etwas nicht klappt, [melde es bitte](https://github.com/Boschkoo/geisterhand/issues).

## Herunterladen

[**geisterhand.exe herunterladen**](https://github.com/Boschkoo/geisterhand/releases/latest/download/geisterhand.exe) (70 MB, Version 0.13.6). Leg sie in einen Ordner deiner Wahl und starte sie. .NET ist mit drin, du musst nichts installieren. Die Datei ist nicht signiert, deshalb kann Windows beim ersten Start warnen.

## Was es kann

- **Versteckter Bildschirm.** Ein eigener Windows-Desktop mit eigenem Edge-Profil. Von dort kann dir nichts vor die Nase springen.
- **Selbst mitarbeiten.** Zeig den versteckten Bildschirm als Vollbild auf einem deiner Monitore und bediene ihn mit deiner Maus und Tastatur. F11 beendet es.
- **Ein eigener Bildschirm, wenn du willst.** Beim ersten Start wählst du, welcher deiner Monitore Geisterhand gehört. Er zeigt dort den versteckten Bildschirm oder arbeitet offen darauf. Ein Monitor reicht aus, der versteckte Bildschirm ist virtuell.
- **Fenster als Text.** Knöpfe, Felder und Listen kommen über die Windows-Bedienschnittstelle. Bildschirmfotos sind selten nötig.
- **Vollbild-Schutz (von Haus aus aus).** Eingeschaltet gilt: Solange du in einem Spiel, Film oder einer Präsentation bist, wird alles aufgeschoben, was dir den Fokus nehmen könnte.
- **Stopp-Schalter.** `Strg + Alt + Pause` hält die KI sofort an, solange das Geisterhand-Fenster läuft.
- **Abbrechen wirkt.** Brichst du in deiner KI-Anwendung ab, hört Geisterhand auf zu warten und lässt die restlichen Schritte weg. Ein einzelner Klick, der schon unterwegs ist, kommt noch an.
- **Sagt der KI, was passiert ist.** Nach einem Schritt meldet es neue oder geschlossene Fenster und geänderte Titel. So muss die KI nicht alles neu lesen. Bei Fehlern steht dabei, ob der Schritt angekommen sein kann.
- **Sperrliste.** Programme, die die KI nicht lesen, bedienen oder fotografieren darf. Am Anfang ist sie leer.
- **Verlauf.** Jeder Schritt steht mit Uhrzeit und Programm da. Getippter Text wird nur als Länge vermerkt.

## Bitte vorher lesen

Geisterhand gibt einer KI weitreichenden Zugriff auf deinen PC. Ohne Sperrliste erreicht sie jedes Fenster, das du auch erreichst.

- Passwortfelder liest die KI nicht und füllt sie nicht aus. Du meldest dich selbst an.
- Die Sperrliste vergleicht Programmnamen und Fenstertitel. Sie schützt vor Versehen, **ist aber keine Abschottung**: Eine KI, die auch Programme starten oder Befehle ausführen kann, hat andere Wege.
- Meldest du dich auf dem versteckten Bildschirm bei einer Website an, kann auch die KI diese Anmeldung nutzen.
- Sicherheitsabfragen von Windows (Admin-Rechte, Anmeldung) kann die KI nie beantworten.
- **Der Admin-Modus** ist von Haus aus aus und endet nach einer Stunde oder sobald Geisterhand geschlossen wird. Solange er an ist, könnte jedes Programm unter deinem Konto über Geisterhand an Admin-Fenster kommen. Befehlszeilen und die Registrierung bleiben dort gesperrt. Schalte ihn nur so lange ein, wie du ihn brauchst.
- Verlauf und Fehlerberichte bleiben auf deinem PC in `%LOCALAPPDATA%\Geisterhand`. Es wird nichts verschickt. Das Programm fragt zwar schon, ob es in einer späteren Version Fehlerberichte senden darf; bisher wird aber nichts gesendet, auch wenn du zustimmst.

## Bauen

Du brauchst Windows 10 oder 11 (64 Bit) und das [.NET 10 SDK](https://dotnet.microsoft.com/download). Mehr nicht. Geisterhand selbst braucht rund 100 MB Arbeitsspeicher (gemessen auf einem PC mit Windows 11), dazu kommen die Programme, die es öffnet. Auf Windows 10 ist es noch nicht getestet.

Unter Linux startet der MCP-Anschluss zwar, aber nur, damit Verzeichnisse seine Werkzeuge auflisten können. Ausführen kann er dort keins; jeder Aufruf antwortet, dass Windows nötig ist.

```
dotnet publish Geisterhand.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o programm
```

## Mit deiner KI verbinden

Claude Code:

```
claude mcp add --scope user geisterhand -- "C:\Pfad\zu\geisterhand.exe" mcp
```

Claude Desktop: Trag das mit deinem eigenen Pfad in `%APPDATA%\Claude\claude_desktop_config.json` ein. Beende die App danach ganz und starte sie neu.

```json
{
  "mcpServers": {
    "geisterhand": {
      "command": "C:\\Pfad\\zu\\geisterhand.exe",
      "args": ["mcp"]
    }
  }
}
```

Grok CLI, Codex CLI, Gemini CLI, Cursor und VS Code: siehe [docs/ANBINDUNG.md](docs/ANBINDUNG.md#deutsch). Dort steht auch, welche Schritte geprüft sind. Die KI-Anwendung muss auf deinem PC laufen. Ein Chat, der nur auf einer Website läuft, erreicht Geisterhand nicht.

## Plugin für Claude Code

Das [Geisterhand-Plugin](https://github.com/Boschkoo/geisterhand-plugin) richtet Verbindung und Skill in einem Zug ein. Leg zuerst `geisterhand.exe` ab, dann gib in Claude Code ein:

```
/plugin marketplace add Boschkoo/geisterhand-plugin
/plugin install geisterhand@boschkoo
```

Claude Code fragt dabei, wo `geisterhand.exe` liegt.

## Skill für Claude Code

`skills/geisterhand` ist eine kurze Anleitung, die Claude sagt, wann und wie es Geisterhand benutzt. Den Ordner nach `%USERPROFILE%\.claude\skills\geisterhand` kopieren, oder in einem Projekt nach `.claude\skills\geisterhand`. Der MCP-Anschluss von oben muss zusätzlich eingerichtet sein.

## Befehle

- `geisterhand.exe` öffnet das Fenster mit Stopp-Schalter, Live-Bild, Verlauf und Sperrliste
- `geisterhand.exe vollbild` zeigt den versteckten Bildschirm als Vollbild
- `geisterhand.exe mcp` startet den MCP-Server (`mcp --sprache en` oder `de` legt die Sprache der Werkzeugbeschreibungen fest)
- `geisterhand.exe hilfe` listet alle Werkzeuge

## Bekannte Grenzen

- Spiele und Programme, die nur auf die echte Maus reagieren, lassen sich nicht bedienen.
- Programme, die als Administrator laufen, sind nur erreichbar, wenn du den Admin-Modus einschaltest.

## Lizenz

Von [Boschkoo](https://github.com/Boschkoo). [MIT-Lizenz](LICENSE): benutzen, verändern und weitergeben ist erlaubt, solange der Urhebervermerk dabeibleibt.
