# Connecting Geisterhand

[English](#english) · [Deutsch](#deutsch)

## English

Geisterhand is a local MCP server. Your AI app starts `geisterhand.exe mcp` on your PC and talks to it over standard input and output (stdio). No network port is opened.

**What does not work:** a chat that only runs on a website cannot start a program on your PC, so it cannot use Geisterhand. You need an app or command line tool on the same Windows PC that supports local MCP servers.

Replace `C:\path\to\geisterhand.exe` with your own path. In JSON files every `\` must be written as `\\`. For English tool descriptions regardless of the setting in the window, use the arguments `mcp --sprache en`.

"Checked" below means: compared with the linked documentation in December 2026. None of these steps has been tried out for this page.

### Claude Code (checked)

```
claude mcp add --scope user geisterhand -- "C:\path\to\geisterhand.exe" mcp
```

- `--scope user` makes it available in all your projects. Without it, the entry only applies to the current project.
- Everything after `--` goes to Geisterhand.
- Check with `claude mcp list`, or `/mcp` inside Claude Code.

Source: [Claude Code: MCP](https://code.claude.com/docs/en/mcp)

### Claude Desktop (checked, but not in Anthropic's own documentation)

1. Open `%APPDATA%\Claude\claude_desktop_config.json`.
2. Add the entry. If `mcpServers` already exists, only add the `geisterhand` part.
3. Quit the app completely (closing the window is not enough) and start it again.

```json
{
  "mcpServers": {
    "geisterhand": {
      "command": "C:\\path\\to\\geisterhand.exe",
      "args": ["mcp"]
    }
  }
}
```

If it does not connect, look in `%APPDATA%\Claude\logs`: `mcp.log` and `mcp-server-geisterhand.log`.

Source: [MCP Python SDK: Connect to a real host](https://py.sdk.modelcontextprotocol.io/v2/get-started/real-host/)

### Gemini CLI (checked)

```
gemini mcp add -s user geisterhand "C:\path\to\geisterhand.exe" mcp
```

- For English descriptions, append `-- --sprache en`.
- Or by hand: the same `mcpServers` block as for Claude Desktop, in `~/.gemini/settings.json`.
- Check with `gemini mcp list`. Local servers only show as connected in folders you trust.
- Leave `trust` off. With it, Gemini runs every tool without asking.

Source: [Gemini CLI: MCP servers](https://geminicli.com/docs/tools/mcp-server/)

### VS Code with GitHub Copilot (partly checked)

VS Code has changed its files. New setups use `~/.copilot/mcp-config.json` (all projects) or `.mcp.json` in the project folder, with the same `mcpServers` block as for Claude Desktop. We could not confirm whether these files need further fields.

The older file, `.vscode/mcp.json`, is marked as deprecated. It uses `servers` and needs a `type`:

```json
{
  "servers": {
    "geisterhand": {
      "type": "stdio",
      "command": "C:\\path\\to\\geisterhand.exe",
      "args": ["mcp"]
    }
  }
}
```

The easiest way is the command palette: **MCP: Add Server**, then **MCP: List Servers** to check.

Source: [VS Code: MCP configuration reference](https://code.visualstudio.com/docs/agents/reference/mcp-configuration)

### Cursor (partly checked)

Create `.cursor/mcp.json` in the project folder with the same `mcpServers` block as for Claude Desktop.

Source: [MCP Python SDK: Connect to a real host](https://py.sdk.modelcontextprotocol.io/v2/get-started/real-host/). Cursor's own page could not be read. **Not confirmed:** `.cursor\mcp.json` in your user folder applies to all projects.

### Codex CLI (not confirmed)

We could not read the relevant part of the official documentation. Please compare with [Codex: MCP](https://learn.chatgpt.com/codex/extend/mcp) first.

```
codex mcp add geisterhand -- "C:\path\to\geisterhand.exe" mcp
```

Or in `~/.codex/config.toml` (single quotes, so `\` stays as it is):

```toml
[mcp_servers.geisterhand]
command = 'C:\path\to\geisterhand.exe'
args = ["mcp"]
tool_timeout_sec = 320
```

### Grok CLI / Grok Build (not confirmed)

We could not read the official page. Please compare with [Grok Build: MCP servers](https://docs.x.ai/build/features/mcp-servers) first.

```
grok mcp add geisterhand -- "C:\path\to\geisterhand.exe" mcp --sprache en
```

### Does it work?

1. Ask the assistant: "Use the Geisterhand tool `fenster` and list my open windows."
2. If no tools appear, run `geisterhand.exe fenster` in a terminal. If that prints a list, the program works and the mistake is in the configuration, usually the path.
3. After an update of Geisterhand, restart the AI app so that it starts the new version.

Good to know:

- `warten` can take up to 120 seconds and `downloads` up to 300. If your app gives up earlier, raise its tool timeout.
- Tools that only look (`fenster`, `lesen`, `text`, `bild`, `warten`, `downloads`) are marked as read-only. Your app may therefore run them without asking. They can still show the AI everything in your windows, except password fields and programs on the block list.

### For developers

Geisterhand speaks MCP revision `2026-07-28` (`server/discover`, version in every request) and the earlier revisions with `initialize`: `2025-11-25`, `2025-06-18`, `2025-03-26` and `2024-11-05`. Tool calls run one after the other. When standard input closes, Geisterhand stops, and calls still in the queue are not run. Specification: [Versioning](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning), [stdio](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio.md).

---

## Deutsch

Geisterhand ist ein lokaler MCP-Server. Deine KI-Anwendung startet `geisterhand.exe mcp` auf deinem PC und redet über die Standard-Ein- und -Ausgabe (stdio) mit ihm. Es wird kein Netzwerkanschluss geöffnet.

**Was nicht geht:** Ein Chat, der nur auf einer Website läuft, kann auf deinem PC kein Programm starten und Geisterhand deshalb nicht benutzen. Du brauchst eine App oder ein Befehlszeilen-Programm auf demselben Windows-PC, das lokale MCP-Server unterstützt.

Ersetze `C:\Pfad\zu\geisterhand.exe` durch deinen eigenen Pfad. In JSON-Dateien muss jedes `\` als `\\` stehen. Mit den Angaben `mcp --sprache de` oder `mcp --sprache en` legst du die Sprache der Werkzeugbeschreibungen fest, egal was im Fenster eingestellt ist.

„Geprüft“ heißt hier: im Dezember 2026 mit der verlinkten Anleitung verglichen. Ausprobiert wurde für diese Seite keiner der Schritte.

### Claude Code (geprüft)

```
claude mcp add --scope user geisterhand -- "C:\Pfad\zu\geisterhand.exe" mcp
```

- Mit `--scope user` gilt es in allen deinen Projekten, ohne nur im aktuellen.
- Alles nach `--` geht an Geisterhand.
- Prüfen mit `claude mcp list` oder mit `/mcp` in Claude Code.

Quelle: [Claude Code: MCP](https://code.claude.com/docs/en/mcp)

### Claude Desktop (geprüft, aber nicht in Anthropics eigener Anleitung)

1. Öffne `%APPDATA%\Claude\claude_desktop_config.json`.
2. Trag den Block ein. Gibt es `mcpServers` schon, füge nur den Teil `geisterhand` hinzu.
3. Beende die App ganz (das Fenster zu schließen reicht nicht) und starte sie neu.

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

Klappt die Verbindung nicht, schau in `%APPDATA%\Claude\logs` nach: `mcp.log` und `mcp-server-geisterhand.log`.

Quelle: [MCP Python SDK: Connect to a real host](https://py.sdk.modelcontextprotocol.io/v2/get-started/real-host/)

### Gemini CLI (geprüft)

```
gemini mcp add -s user geisterhand "C:\Pfad\zu\geisterhand.exe" mcp
```

- Für eine feste Sprache hinten `-- --sprache de` anhängen.
- Oder von Hand: derselbe `mcpServers`-Block wie bei Claude Desktop, in `~/.gemini/settings.json`.
- Prüfen mit `gemini mcp list`. Lokale Server gelten nur in Ordnern als verbunden, denen du vertraust.
- Lass `trust` aus. Sonst führt Gemini jedes Werkzeug ohne Rückfrage aus.

Quelle: [Gemini CLI: MCP servers](https://geminicli.com/docs/tools/mcp-server/)

### VS Code mit GitHub Copilot (teilweise geprüft)

VS Code hat seine Dateien umgestellt. Neu sind `~/.copilot/mcp-config.json` (alle Projekte) oder `.mcp.json` im Projektordner, mit demselben `mcpServers`-Block wie bei Claude Desktop. Ob diese Dateien weitere Angaben brauchen, ließ sich nicht bestätigen.

Die ältere Datei `.vscode/mcp.json` gilt als überholt. Sie benutzt `servers` und braucht ein `type`:

```json
{
  "servers": {
    "geisterhand": {
      "type": "stdio",
      "command": "C:\\Pfad\\zu\\geisterhand.exe",
      "args": ["mcp"]
    }
  }
}
```

Am einfachsten geht es über die Befehlspalette: **MCP: Add Server**, danach zum Prüfen **MCP: List Servers**.

Quelle: [VS Code: MCP configuration reference](https://code.visualstudio.com/docs/agents/reference/mcp-configuration)

### Cursor (teilweise geprüft)

Leg im Projektordner `.cursor/mcp.json` an, mit demselben `mcpServers`-Block wie bei Claude Desktop.

Quelle: [MCP Python SDK: Connect to a real host](https://py.sdk.modelcontextprotocol.io/v2/get-started/real-host/). Cursors eigene Seite ließ sich nicht lesen. **Nicht bestätigt:** `.cursor\mcp.json` in deinem Benutzerordner gilt für alle Projekte.

### Codex CLI (nicht bestätigt)

Der passende Teil der offiziellen Anleitung ließ sich nicht lesen. Bitte vorher mit [Codex: MCP](https://learn.chatgpt.com/codex/extend/mcp) vergleichen.

```
codex mcp add geisterhand -- "C:\Pfad\zu\geisterhand.exe" mcp
```

Oder in `~/.codex/config.toml` (einfache Anführungszeichen, damit `\` so bleiben kann):

```toml
[mcp_servers.geisterhand]
command = 'C:\Pfad\zu\geisterhand.exe'
args = ["mcp"]
tool_timeout_sec = 320
```

### Grok CLI / Grok Build (nicht bestätigt)

Die offizielle Seite ließ sich nicht lesen. Bitte vorher mit [Grok Build: MCP servers](https://docs.x.ai/build/features/mcp-servers) vergleichen.

```
grok mcp add geisterhand -- "C:\Pfad\zu\geisterhand.exe" mcp
```

### Klappt es?

1. Sag der KI: „Benutze das Geisterhand-Werkzeug `fenster` und zeig mir meine offenen Fenster.“
2. Erscheinen keine Werkzeuge, gib im Terminal `geisterhand.exe fenster` ein. Kommt dort eine Liste, läuft das Programm, und der Fehler steckt in der Einrichtung, meist im Pfad.
3. Starte die KI-Anwendung nach einem Update von Geisterhand neu, damit sie die neue Version benutzt.

Gut zu wissen:

- `warten` kann bis zu 120 Sekunden dauern, `downloads` bis zu 300. Gibt deine Anwendung vorher auf, erhöhe dort die Zeitgrenze für Werkzeuge.
- Werkzeuge, die nur nachsehen (`fenster`, `lesen`, `text`, `bild`, `warten`, `downloads`), sind als „nur lesend“ gekennzeichnet. Deine Anwendung fragt dann vielleicht nicht nach. Die KI sieht damit trotzdem alles in deinen Fenstern, außer Passwortfeldern und Programmen auf der Sperrliste.

### Für Entwickler

Geisterhand spricht MCP in der Fassung `2026-07-28` (`server/discover`, Version in jeder Anfrage) und in den früheren Fassungen mit `initialize`: `2025-11-25`, `2025-06-18`, `2025-03-26` und `2024-11-05`. Werkzeugaufrufe laufen nacheinander. Schließt sich die Standard-Eingabe, beendet sich Geisterhand; Aufrufe in der Warteschlange werden nicht mehr ausgeführt. Spezifikation: [Versioning](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning), [stdio](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio.md).
