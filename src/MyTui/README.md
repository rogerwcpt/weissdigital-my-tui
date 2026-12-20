# my-tui

A terminal-first session manager for your shells and CLI agent tools. Keep multiple sessions together, browse project files, and preview text and Markdown without leaving the terminal. Bring your own CLI tools; my-tui does not include an AI model or agent harness.

## Install and run

Requires the **.NET 10 SDK** and **Apple silicon macOS, Linux x64, or Windows x64**. Intel Macs, Linux ARM, and native Windows ARM64 are not shipped yet (Windows 11 ARM64 can run the `win-x64` build under emulation).

```sh
dotnet tool install --global my-tui
my-tui
```

Ensure `~/.dotnet/tools` is on your PATH. The package includes the native terminal libraries; no Homebrew install or separate release download is needed.

## Quick start

1. Run `my-tui` in your terminal.
2. Press **F9** to open the Command Palette and choose **New session**. Enter a name, working directory (`Cwd`), command, and optional arguments. Use your shell or a CLI tool already installed on your PATH.
3. Select a session to work in its terminal. Use **Open folder** from the palette to create a shell session in another project directory.
4. Use **Files** to browse the session's directory and **Preview** to read files. The palette also offers session duplication, templates, themes, and layout controls.

| Key | Action |
| --- | --- |
| F9 | Open the Command Palette |
| F1 / F2 / F3 / F4 | Toggle Sessions / Terminal / Files / Preview |
| F10 | Quit, with confirmation if work is running |
| Ctrl+C | Interrupt the command running in the session |

Sessions are saved in `~/.config/my-tui/state.json`. On the next launch, select a stopped session and press **Enter** to start it again.

## Update

```sh
dotnet tool update --global my-tui
```

See the [full documentation](https://github.com/rogerwcpt/weissdigital-my-tui/blob/main/README.md) for all commands and configuration. Report bugs or request features in [GitHub Issues](https://github.com/rogerwcpt/weissdigital-my-tui/issues).
