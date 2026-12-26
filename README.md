# FlowSnip

A small screenshot tool for Windows 10 and 11. Press **Ctrl+~**, drag over an area, then crop, blur, add text, boxes, circles and arrows, copy it or open it in Paint.
Each snip is saved to `Pictures\FlowSnip` automatically; the folder is created if it is missing. Nothing is uploaded; FlowSnip makes no network connections.

> Developed by SP. Vibe-coded with [Claude Code](https://claude.com/claude-code), Anthropic's AI coding assistant.

![FlowSnip editor with blurred fields, a circle, a box, an arrow and a note (demo data)](docs/screenshots/editor.png)

## Download

Get `FlowSnip-Setup-1.4.0.exe` from the [latest release](https://github.com/spdeveloper1993/FlowSnip/releases/latest).

Run it and accept the administrator prompt. It installs to `C:\Program Files\FlowSnip`, registers the FlowSnip
service (automatic start) and starts it. The installer is not code-signed, so SmartScreen may show
"Windows protected your PC": choose **More info > Run anyway**.

Remove it from Settings > Apps. Your screenshots are kept.

FlowSnip was called QuickSnip up to version 1.2. The installer removes QuickSnip if it finds it. Snips taken before version 1.3.1 stay in `Pictures\QuickSnip`.

Needs 64-bit Windows with .NET Framework 4.8, which Windows 11 and current Windows 10 already include.

## Use

| Where | Keys |
| --- | --- |
| Anywhere | Ctrl+~ takes a snip (with or without Shift) |
| Selecting | Drag an area, Enter for the full screen, Esc or right-click to cancel |
| Editor | C crop, B blur, T text, R box, O circle, A arrow, P open in Paint, Ctrl+Z undo, Ctrl+Y redo, Ctrl+C copy, Ctrl+N new, F1 about, Esc close |
| Typing text | Enter to place it, Shift+Enter for a new line, Esc to drop it |

Text and shapes come in eight colours, or any other through More colours, and three sizes.

Edits overwrite the saved file, so blurred content is not left readable on disk.
Changes saved in Paint are loaded when you switch back to FlowSnip, and can be undone there.

Ctrl+~ is also the terminal shortcut in VS Code; FlowSnip takes it over while it is running.

## How the service works

Windows services have no desktop, so they can't show windows or receive hotkeys. The service starts
`FlowSnip.exe --background` as the signed-in user in their session, and restarts it if it crashes.
Choosing Exit in the tray stops it until the next sign-in; the Start menu shortcut starts it again.

## Build

```powershell
dotnet build src -c Release -o dist
.\dist\FlowSnip.exe             # run without installing
.\dist\FlowSnip.exe --install   # install the service
```

Needs the .NET SDK 6 or later. The setup file is the same exe, renamed to `FlowSnip-Setup-<version>.exe`.

## License

MIT - see [LICENSE](LICENSE).
