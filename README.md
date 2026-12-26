# QuickSnip

A small screenshot tool for Windows 10 and 11. Press **Ctrl+~**, drag over an area, then crop, blur, copy or open it in Paint.
Each snip is saved to `Pictures\QuickSnip` automatically; the folder is created if it is missing. Nothing is uploaded; QuickSnip makes no network connections.

> Developed by SP. Vibe-coded with [Claude Code](https://claude.com/claude-code), Anthropic's AI coding assistant.

![QuickSnip editor with two blurred fields (demo data)](docs/screenshots/editor.png)

## Download

Get `QuickSnip-Setup-1.2.0.exe` from the [latest release](https://github.com/spdeveloper1993/QuickSnip/releases/latest).

Run it and accept the administrator prompt. It installs to `C:\Program Files\QuickSnip`, registers the QuickSnip
service (automatic start) and starts it. The installer is not code-signed, so SmartScreen may show
"Windows protected your PC": choose **More info > Run anyway**.

Remove it from Settings > Apps. Your screenshots are kept.

Needs 64-bit Windows with .NET Framework 4.8, which Windows 11 and current Windows 10 already include.

## Use

| Where | Keys |
| --- | --- |
| Anywhere | Ctrl+~ takes a snip (with or without Shift) |
| Selecting | Drag an area, Enter for the full screen, Esc or right-click to cancel |
| Editor | C crop, B blur, P open in Paint, Ctrl+Z undo, Ctrl+Y redo, Ctrl+C copy, Ctrl+N new, F1 about, Esc close |

Edits overwrite the saved file, so blurred content is not left readable on disk.
Changes saved in Paint are loaded when you switch back to QuickSnip, and can be undone there.

Ctrl+~ is also the terminal shortcut in VS Code; QuickSnip takes it over while it is running.

## How the service works

Windows services have no desktop, so they can't show windows or receive hotkeys. The service starts
`QuickSnip.exe --background` as the signed-in user in their session, and restarts it if it crashes.
Choosing Exit in the tray stops it until the next sign-in; the Start menu shortcut starts it again.

## Build

```powershell
dotnet build src -c Release -o dist
.\dist\QuickSnip.exe             # run without installing
.\dist\QuickSnip.exe --install   # install the service
```

Needs the .NET SDK 6 or later. The setup file is the same exe, renamed to `QuickSnip-Setup-<version>.exe`.

## License

MIT - see [LICENSE](LICENSE).
