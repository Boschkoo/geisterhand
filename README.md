<img src="docs/icon.png" width="96" alt="">

# Geisterhand

> [!IMPORTANT]
> **Geisterhand has moved on.** The current version is **[Geisterhand Ultra](https://github.com/Boschkoo/geisterhand-ultra)** (from 0.14.0): faster, it tells the AI after every step what changed, and it protects passwords and access keys from the start. Download it there or at [geisterhand.tech](https://geisterhand.tech/). To update, put the new `geisterhand.exe` where the old one was; the connection to your AI stays as it is. This repository holds the first Geisterhand up to 0.13.6 and is no longer developed.

**Give your AI assistant its own hidden Windows screen, and keep your mouse, keyboard and game to yourself.**

[Deutsche Fassung](README.de.md) · [geisterhand.tech](https://geisterhand.tech/)

![You play on your screen while the AI fills in a spreadsheet on its hidden screen](docs/demo.gif)

**Video:** [30 seconds](https://github.com/Boschkoo/geisterhand/raw/main/video/geisterhand-short.mp4) · [full version, 98 seconds](https://github.com/Boschkoo/geisterhand/raw/main/video/geisterhand.mp4)

Geisterhand ("ghost hand") gives your AI an invisible Windows desktop of its own. There it opens programs and websites, reads buttons and fields as text, clicks and types. You keep playing or working undisturbed. It works with Claude and other AI apps that support MCP.

Geisterhand is new and has only been tested on one PC with Windows 11 so far. If something does not work, please [open an issue](https://github.com/Boschkoo/geisterhand/issues).

## Download

[**Download geisterhand.exe**](https://github.com/Boschkoo/geisterhand/releases/latest/download/geisterhand.exe) (70 MB, version 0.13.6). Put it in a folder of your choice and start it. It includes .NET, so there is nothing to install. The file is not signed, so Windows may warn you the first time you start it.

## What it does

- **Hidden screen.** A separate Windows desktop with its own Edge profile. Nothing there can pop up in front of you.
- **Step in yourself.** Show the hidden screen full size on one of your monitors and use it with your own mouse and keyboard. F11 leaves it.
- **A screen of its own, if you like.** On first start you choose which of your monitors belongs to Geisterhand. It either shows the hidden screen there or works there in the open. One monitor is enough; the hidden screen is virtual.
- **Windows as text.** Reads buttons, fields and lists through Windows UI Automation, so screenshots are rarely needed.
- **Full-screen guard (off by default).** When switched on: while you are in a game, film or presentation, anything that could steal your focus is postponed.
- **Stop switch.** `Ctrl + Alt + Pause` stops the assistant at once (while the Geisterhand window is running).
- **Cancel works.** If you cancel in your AI app, Geisterhand stops waiting and skips the remaining steps. A single click that is already on its way still goes through.
- **Tells the AI what happened.** After a step it reports new or closed windows and changed titles, so the AI does not have to read everything again. Errors say whether the step may have arrived.
- **Block list.** Programs the assistant may not read, operate or capture. Empty by default.
- **History.** Every step is listed with time and program. Typed text is logged only as a length.

## Please read before using it

Geisterhand gives an AI wide access to your PC. By default it can reach every window you can.

- Password fields are neither read nor filled in by the assistant. You sign in yourself.
- The block list matches program names and window titles. It protects against accidents. **It is not a sandbox**: an assistant that can also start programs or run commands has other ways in.
- After you sign in to a website on the hidden screen, the assistant can use that session too.
- Windows security prompts (administrator rights, sign-in) can never be answered by the assistant.
- **Admin mode** is off by default and ends after an hour or as soon as Geisterhand is closed. While it is on, any program running under your account could use Geisterhand to reach administrator windows. Command lines and the registry editor stay blocked there. Switch it on only for as long as you need it.
- History and error reports stay on your PC in `%LOCALAPPDATA%\Geisterhand`. Nothing is sent anywhere. The program already asks whether it may send error reports in a later version; so far nothing is sent, even if you agree.

## Build

You need Windows 10 or 11 (64 bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download). There are no other dependencies. Geisterhand itself uses about 100 MB of memory (measured on one PC with Windows 11); the programs it opens come on top. Windows 10 has not been tested yet.

On Linux the MCP server starts, but only so that directories can list its tools. It cannot run any of them there; every call answers that Windows is needed.

```
dotnet publish Geisterhand.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o programm
```

## Connect your assistant

Claude Code:

```
claude mcp add --scope user geisterhand -- "C:\path\to\geisterhand.exe" mcp
```

Claude Desktop: add this to `%APPDATA%\Claude\claude_desktop_config.json` with your own path, then quit the app completely and start it again.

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

Grok CLI, Codex CLI, Gemini CLI, Cursor and VS Code: see [docs/ANBINDUNG.md](docs/ANBINDUNG.md). It also says which steps have been checked. The assistant has to run on your PC; a chat that only runs on a website cannot reach Geisterhand.

## Plugin for Claude Code

The [Geisterhand plugin](https://github.com/Boschkoo/geisterhand-plugin) sets up the connection and the skill in one go. Put `geisterhand.exe` in place first, then run this in Claude Code:

```
/plugin marketplace add Boschkoo/geisterhand-plugin
/plugin install geisterhand@boschkoo
```

Claude Code asks where `geisterhand.exe` is.

## Skill for Claude Code

`skills/geisterhand` is a short guide that tells Claude when and how to use Geisterhand. Copy the folder to `%USERPROFILE%\.claude\skills\geisterhand`, or to `.claude\skills\geisterhand` in a project. The MCP server above must be connected as well.

## Commands

- `geisterhand.exe` opens the window with stop switch, live view, history and block list
- `geisterhand.exe vollbild` shows the hidden screen full size
- `geisterhand.exe mcp` runs the MCP server (`mcp --sprache en` or `de` sets the language of the tool descriptions)
- `geisterhand.exe hilfe` lists all tools

## Known limits

- Games and programs that only react to the real mouse cannot be operated.
- Programs running as administrator are out of reach unless you switch on admin mode.

## License

Made by [Boschkoo](https://github.com/Boschkoo). [MIT license](LICENSE): use, change and share it, as long as the copyright notice stays with it.
