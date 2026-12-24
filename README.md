# my-tui

<img src="images/logo.jpg" alt="my-tui" width="160" />

<img src="images/screenshot.png" alt="my-tui running pi, with the session list on the left and the terminal on the right." width="720" />

A minimal, terminal-first session orchestrator for bring-your-own CLI agent harnesses.

## Non-goals

- No native agent harness or model integration
- No accounts, login, upgrade prompts, or telemetry
- No git integration, worktrees, or branching UI
- No embedded browser
- No commercial upsell surface
- No attempt to replace Ghostty or iTerm or Warp as a daily terminal

## Install

### NuGet tool (macOS, Linux, and Windows)

Install directly from [nuget.org](https://www.nuget.org/packages/my-tui), without Homebrew or a release download.

#### Prerequisites

- **Apple silicon macOS, Linux x64, or Windows x64.** Intel Macs, Linux ARM, and native Windows ARM64 are not shipped yet (Windows 11 ARM64 can run the `win-x64` build under x64 emulation).
- The **[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** for your operating system and CPU architecture. It includes the .NET 10 runtime required to run the tool.
- A terminal and a shell (`zsh`/`bash` on macOS/Linux; PowerShell or `cmd.exe` inside Windows Terminal on Windows).
- Any CLI agent tools you want to run must be installed and configured separately; my-tui does not include an agent harness or model.

#### Install and launch

```sh
dotnet tool install --global my-tui
my-tui
```

The install command downloads the latest stable version from nuget.org. The package includes the native VT library and the macOS PTY shim.

If `my-tui` is not found, add `~/.dotnet/tools` to your PATH in your shell startup file (for example, `~/.zshrc` or `~/.bashrc`), then open a new terminal:

```sh
export PATH="$PATH:$HOME/.dotnet/tools"
```

Press **F9** to open the Command Palette and choose **New session** or **Open folder**. Press **F10** to quit.

#### Update

```sh
dotnet tool update --global my-tui
```

### Homebrew (macOS)

Apple silicon:

```
brew trust rogerwcpt/my-tui
brew install rogerwcpt/my-tui/my-tui
```

Homebrew asks for trust once. The formula keeps `libmytui_pty.dylib` next to the real binary and symlinks `my-tui` onto your PATH.

The release archive is the other route. Download `my-tui-<version>-osx-arm64.tar.gz` (macOS), `my-tui-<version>-linux-x64.tar.gz` (Linux), or `my-tui-<version>-win-x64.zip` (Windows) from the [latest release](https://github.com/rogerwcpt/weissdigital-my-tui/releases/latest), unpack it, and put the folder on your PATH. On macOS, leave `libmytui_pty.dylib` next to `my-tui`; a browser download is quarantined by Gatekeeper and can be cleared with `xattr -d com.apple.quarantine my-tui`. On Windows, Windows Terminal is recommended.

## Run from source

```
dotnet run --project src/MyTui
```

### Commands

Host terminals and agent CLIs swallow most key chords, so most commands are in the palette only. my-tui keeps these Norton Commander-style keys, plus Ctrl+Shift+C and Ctrl+Shift+V for copy and paste when your host terminal passes them through:

| Key | Sessions panel focused | Files panel focused | Terminal or Preview focused |
| --- | --- | --- | --- |
| F1 | Toggle Sessions Panel | Toggle Sessions Panel | Toggle Sessions Panel |
| F2 | Toggle Terminal Panel | Toggle Terminal Panel | Toggle Terminal Panel |
| F3 | Toggle Files Panel | Toggle Files Panel | Toggle Files Panel |
| F4 | Toggle Preview | Toggle Preview | Toggle Preview |
| F5 | Duplicate the selected session | Copy the selected file or folder | Leave the key to the focused view/program |
| F6 | Leave the key to the session list | Move the selected file or folder | Leave the key to the focused view/program |
| F7 | Leave the key to the session list | Create a folder | Leave the key to the focused view/program |
| F8 | Remove the selected session, after confirmation | Delete the selected file or folder, after confirmation | Leave the key to the focused view/program |
| F9 | Command Palette | Command Palette | Command Palette |
| Cmd+K | Command Palette | Command Palette | Command Palette |
| F10 | Quit my-tui | Quit my-tui | Quit my-tui |
| F11 | Maximize or restore the focused panel | Maximize or restore the focused panel | Maximize or restore the focused panel |
| F12 | Restore layout | Restore layout | Restore layout |
| Ctrl+Option+1 … 9 | Focus sessions 1–9 | Focus sessions 1–9 | Focus sessions 1–9 |
| Ctrl+Option+0 | Focus session 10 | Focus session 10 | Focus session 10 |
| Ctrl+Option+N | Jump to next waiting session | Jump to next waiting session | Jump to next waiting session |
| Ctrl+Shift+Left | Focus previous split terminal | Focus previous split terminal | Focus previous split terminal |
| Ctrl+Shift+Right | Focus next split terminal | Focus next split terminal | Focus next split terminal |

| Group | Command | What it does |
| --- | --- | --- |
| Go to | Session name (Ctrl+Option+number) | Focus that session and close the palette. 1–9 and 0 do this while the filter is empty. |
| Session | Close the session (F8 in Sessions) | Close the selected session after confirmation, stopping its terminal or script if running. |
| Session | Duplicate session (F5 in Sessions) | Start a fresh copy of the selected session. |
| Session | Run the selected text in a duplicate session | Start a fresh copy of the selected session and send the selected text to it, so a shell runs it. |
| Session | Edit the session | Edit the selected session's settings. |
| Session | Force stop terminal | Forcefully terminate the selected terminal after confirmation, keeping the session so it can be restarted. |
| Session | New session | Create a session. The command defaults to `$SHELL` and can be edited before starting. |
| Session | Next waiting session (Ctrl+Option+N) | Cycle focus to the next session flagged as needing attention, wrapping around to the top. Silent no-op when none are waiting. |
| Session | Open folder | Choose a folder and start a new shell session there. |
| Session | Refresh Terminal Output | Redraw the terminal my-tui already has. A program waiting at a prompt has sent nothing new, and this still paints that screen. The program's input is left alone. |
| Session | Rename the session | Change the selected session's name. |
| Session | Sort Sessions by Name | Sort sessions alphabetically, keeping the selected session and saving the order. |
| Session | Start the session | Start a stopped session. Enter in the session list does the same. |
| Session | Templates | Apply a saved template in the new-session dialog. |
| Layout | Close Split Terminal | Close the focused split terminal pane. The last remaining terminal in a session cannot be closed. |
| Layout | Maximize/Restore (F11) | Maximize the focused panel or undo its maximization. |
| Layout | Next Split Terminal (Ctrl+Shift+Right) | Move focus to the next split terminal pane, wrapping around. |
| Layout | Previous Split Terminal (Ctrl+Shift+Left) | Move focus to the previous split terminal pane, wrapping around. |
| Layout | Restore layout (F12) | Return to the default layout: Sessions and Terminal visible, Files and Preview closed, Sessions, Files, and Preview at their default widths, and split terminal panes equalized. |
| Layout | Show Files | Show and focus the Files panel; restore the default layout first if Sessions or Preview is maximized. |
| Layout | Show Terminal | Show and focus the Terminal panel; restore the default layout first if Sessions or Preview is maximized. |
| Layout | Split Terminal | Split the current terminal side-by-side with a new shell started in the session's initial folder. Also available via `[◫]` on the terminal border, with `[×]` to close splits. |
| Layout | Toggle Center Panel | Hide or show the session's center area containing Terminal, Files, and Preview. |
| Layout | Toggle Files Panel (F3) | Hide or show the dedicated Files panel, always positioned after the last terminal pane and before Preview. |
| Layout | Toggle Preview Panel (F4) | Toggle the preview panel on the right; it stays open while you use the terminal. |
| Layout | Toggle Terminal Panel (F2) | Hide or show the Terminal panel. |
| Layout | Toggle Sessions Panel (F1) | Hide or show the session list. |
| Files | Copy selected file or folder (F5 in Files) | Copy the selected item into a folder you choose inside the session directory. |
| Files | Create folder (F7 in Files) | Create a folder inside the selected folder, or beside the selected file. |
| Files | Delete selected file or folder (F8 in Files) | Permanently delete the selected item after confirmation. Folders include all contents. |
| Files | Move selected file or folder (F6 in Files) | Move the selected item into a folder you choose inside the session directory. |
| Files | Rename selected file or folder | Rename the selected item in place without overwriting an existing item. |
| Files | Open selected file | Open the selected file in its system-default application while Files is active. |
| Files | Refresh Files | Refresh the file tree. |
| Files | Reveal in Finder / Explorer / File Manager | Reveal the selected file or folder in Files, or open the session folder when Terminal is active. |
| Files | Run selected script | Run the highlighted script (`.sh` on macOS/Linux; `.ps1`, `.cmd`, `.bat`, or `.sh` on Windows) while Files is active; stream its output to Preview. |
| Files | Show script output | Reopen the current session's latest script output, even after browsing other files. |
| Files | Stop script | Stop the current session's running script and its child processes, keeping the output. |
| Clipboard | Copy selection or screen (Ctrl+Shift+C) | Copy selected text from the focused preview or terminal; with no selection, copy the preview contents or visible terminal screen. |
| Clipboard | Paste (Ctrl+Shift+V) | Paste clipboard text into the terminal. |
| App | About | Show application information. |
| App | Quit (F10) | Quit my-tui, asking first if any terminal session or script is running. Sessions executing a command are named in the question. |
| App | Theme | Choose and save the UI theme. |

Drag in a preview to select text; releasing copies it, as in the terminal. The copy mark on a code block copies that block. Either one shows Copied. Double-click selects a word and triple-click a line in plain-text previews. In plain-text previews, Ctrl+A selects all and Shift+Left/Right extends the selection. Previews are read-only: Ctrl+Shift+V pastes into the session's terminal, not the file.

File previews check for external changes every half second while visible. Text and Markdown refresh without jumping to the top or following appended content. The scroll position is preserved, or clamped to the remaining content if the file becomes shorter.

Drag the vertical border between Sessions and the main panel, the left border of Files, or the left border of Preview to resize them. All widths are kept while you hide or maximize panels, and saved for the next launch. Restore layout returns Sessions, Files, and Preview to their default widths and equalizes split terminal panes without closing them. Each panel keeps a minimum width, and the terminal resizes to fit.

Click `[◫]` on the terminal frame border (or run **Split Terminal** from F9) to split the current terminal side-by-side with a fresh shell started in the session's initial folder. Drag the vertical divider between panes to resize them live, and switch focus with **Ctrl+Shift+Left** / **Ctrl+Shift+Right** (wrapping around) or by clicking a pane or its header. Close a split pane with `[×]` on the frame border, the `×` on that pane's header, or **Close Split Terminal** from F9; the last terminal standing in a session cannot be closed.

Alt+Up and Alt+Down reorder sessions in the list. **Sort Sessions by Name** sorts the list case-insensitively on demand; manual reordering still works afterward. Either change renumbers the Ctrl+Option session chords. Shift+PageUp and Shift+PageDown scroll terminal history; Shift+Home goes to the top and Shift+End returns to the prompt. The mouse wheel scrolls shell history or is passed to a full-screen program.

Ctrl+C is passed to the running program to interrupt it. Child terminals start with default, unblocked signals rather than inheriting the host's ignored interrupts. If a program still will not exit, choose **Force stop terminal** from F9; this kills the shell and foreground job, discards their terminal output, and keeps the saved session. Unsaved work may be lost. Press Enter or choose **Start the session** to restart it.

The **New session** and **Edit session** dialogs include a **Browse** button to pick a folder visually, and automatically normalize pasted paths containing quotes or shell escapes. The folder browser also includes a **Goto** prompt to jump straight to a typed or pasted path. Escape cancels the **Open Folder** dialog without creating a session.

Sessions executing a foreground command show a static filled circle (`●`) in the session list. A session you are not viewing shows `●` after new output and `!` when it signals attention (`BEL`, `OSC 777;notify`, or `OSC 9`, ignoring ConEmu `9;4` progress and `9;9` CWD sequences). Unfocused attention signals also forward a rate-limited bell to the host terminal so native Dock bounce or taskbar flash works without OS dependencies. Press **Ctrl+Option+N** (or choose **Next waiting session** from F9) to cycle through flagged sessions and clear each one on focus. Sessions are restored from `~/.config/my-tui/state.json` but are not started automatically; select one and press Enter. A session entry in `state.json` may define an optional `"resumeCommand"` string: focusing that dormant session shows `[Enter] Resume: <resumeCommand>  [n] Fresh shell`, letting you press Enter to run `resumeCommand` or `n`/`Esc` to start its regular command instead. Templates are stored in `~/.config/my-tui/templates.json`.

Open the command palette with F9 and choose **Duplicate session** to immediately start a fresh terminal using the selected session’s folder, command, arguments, and environment. The copy is named `<original>-2`, then `-3`, and so on, skipping names already in use. The original session keeps running unchanged.

**Run the selected text in a duplicate session** does the same, then types the selected text into the copy and presses Enter. Select the text in the terminal or in Preview first. The selection can be a single command or several lines. The original session is left as it was.

While Files is active, open the command palette with F9 and choose **Open selected file** to launch the selected file in its system-default application (`open` on macOS, `xdg-open` on Linux, default shell association on Windows). Select a file rather than a folder.

To run a script, highlight a `.sh` file on macOS/Linux (or a `.ps1`, `.cmd`, `.bat`, or `.sh` file on Windows) in **Files**, then choose **Run selected script** from F9. Highlighting alone never executes it. Preview opens with live stdout/stderr and the final exit code; the session's terminal is left alone. The script runs from the session's working directory with its environment overrides. On macOS/Linux, `.sh` files use their shebang interpreter (or `/bin/sh` without a shebang) and do not need executable permission. On Windows, `.ps1` runs with PowerShell (`-NoProfile -ExecutionPolicy Bypass -File`), `.cmd`/`.bat` runs with `cmd.exe /d /c`, and `.sh` uses `bash.exe` or `sh.exe` if installed. Only run scripts you trust: they have your normal user permissions.

One script can run per session. **Stop script** stops it and its child processes; you can then run it again. Selecting another file returns Preview to file contents; **Show script output** returns to the latest run. Output follows the bottom unless you scroll up or select text, and is capped at 256K characters while the script continues running. Output is plain text, and stdin is closed: use Terminal for interactive scripts. Closing the session or quitting also stops its script. Script output is not saved across app launches.

**Reveal in Finder** selects the Files panel's selected item in macOS Finder. On Windows, **Reveal in Explorer** opens File Explorer with the selected file highlighted (`/select,`) or opens the selected folder. On Linux, **Reveal in File Manager** uses `xdg-open` to open a selected directory or a file's containing directory; selecting the file itself is not portable. With Terminal active, Reveal opens the session's folder instead.

## Configuration

Settings live in `~/.config/my-tui/config.json`. Every key is optional.

```json
{
  "theme": "Terminal",
  "terminalPalette": "vscode"
}
```

- `theme` sets the chrome colors. Pick it from the command palette, which saves it here.
- `terminalPalette` sets the 16 ANSI colors inside sessions. Presets are `vscode` (VS Code Dark+, the default), `xterm`, and `tomorrow-night`. An array of up to 16 `#RRGGBB` strings sets colors 0–15 in order (black, red, green, yellow, blue, magenta, cyan, white, then the bright versions); entries you leave out keep VS Code Dark+. An unknown name or a bad color falls back to VS Code Dark+. Colors 16–255 and 24-bit colors are not affected. Restart my-tui after changing it.

```json
{
  "terminalPalette": ["#000000", "#FF5555", "#50FA7B", "#F1FA8C", "#6272FF"]
}
```

## Publish

A push to `main` publishes the next patch release. The assets are `my-tui-<version>-osx-arm64.tar.gz`, `my-tui-<version>-linux-x64.tar.gz`, and `my-tui-<version>-win-x64.zip`, plus `SHA256SUMS`. The Mac archive includes `libmytui_pty.dylib`, which has to stay next to `my-tui`.

A local folder build uses the same runtime identifiers:

```
dotnet publish src/MyTui -c Release -r osx-arm64 --self-contained
dotnet publish src/MyTui -c Release -r linux-x64 --self-contained
dotnet publish src/MyTui -c Release -r win-x64 --self-contained
```

On macOS the publish step ad-hoc signs `my-tui` and the dylib. If Gatekeeper blocks a copied binary, `xattr -d com.apple.quarantine my-tui`. The Linux build is `linux-x64`, which is the RID the VT library ships. It does not need libicu.

### NuGet publishing setup

`.github/workflows/nuget.yml` runs after a successful `release` workflow on `main`. It checks out the released commit, uses the matching release tag as the package version (for example, `v0.1.18` becomes `0.1.18`), and packs and publishes `my-tui` to nuget.org. Release downloads and Homebrew are unchanged. It uses `workflow_run` because releases created with GitHub's `GITHUB_TOKEN` do not trigger another workflow's `release` event.

Configure this before merging the NuGet workflow:

1. In the repository's **Settings > Environments**, create an environment named `nuget`. Add required reviewers if you want to approve each publication.
2. In **Settings > Secrets and variables > Actions > Variables**, add `NUGET_USER` with your **nuget.org username**, not your email or GitHub username unless they are the same.
3. On **nuget.org > your username > Trusted Publishing**, add a GitHub policy with repository owner `rogerwcpt`, repository `weissdigital-my-tui`, workflow file **`nuget.yml`** (filename only), and environment **`nuget`**. Select the NuGet account or organization that should own the package. If package scopes are shown, allow **new packages and new versions** for **`my-tui`**; the first publication creates the package.

No `NUGET_API_KEY` repository secret is needed: `NuGet/login@v1` exchanges GitHub's OIDC token for a short-lived API key immediately before pushing. The job has `id-token: write`, while repository access is read-only.

After merging, the next successful release automatically starts NuGet publishing. To retry or publish an existing release, open **Actions > NuGet > Run workflow**, run from `main`, and enter its exact tag, such as `v0.1.18`. An already-published package version is skipped; nuget.org does not allow replacing its contents.

For a local package build, use **macOS on Apple silicon** so the signed PTY shim is included:

```sh
dotnet pack src/MyTui/MyTui.csproj -c Release -p:Version=0.1.18 --output ./artifacts/nuget
dotnet tool install my-tui --tool-path ./artifacts/tools --add-source ./artifacts/nuget --version 0.1.18
./artifacts/tools/my-tui
```

A Linux-only local pack can run on Linux but lacks the macOS shim; do not publish it as the cross-platform package. The workflow checks for both supported platforms' native libraries and installs the packed tool before publishing. Its package artifact is also available from the workflow run.
