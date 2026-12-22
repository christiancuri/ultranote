<div align="center">

<img src="docs/images/icon.png" width="128" alt="UltraNote app icon">

# UltraNote

**A fast, local-first notes app for Mac and Windows. Every note is a plain Markdown file you own.**

[![macOS 26+](https://img.shields.io/badge/macOS-26%2B-5B3FD9?logo=apple&logoColor=white)](#requirements)
[![Apple Silicon](https://img.shields.io/badge/Apple%20Silicon-arm64-5B3FD9)](#requirements)
[![Windows 11](https://img.shields.io/badge/Windows-11%20x64-5B3FD9)](#requirements)
[![Swift 6](https://img.shields.io/badge/Swift-6-F05138?logo=swift&logoColor=white)](https://www.swift.org)
[![Latest release](https://img.shields.io/github/v/release/christiancuri/ultranote?color=7B61FF&label=release)](https://github.com/christiancuri/ultranote/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-lightgrey)](LICENSE)

<img src="docs/images/editor-light.png" alt="UltraNote's main window: the note list on the left and a note with headings, a table, a to-do list, a Mermaid flowchart and a Swift code block" width="100%">

</div>

## Download

### Mac

**[Download the latest release](https://github.com/christiancuri/ultranote/releases/latest)**: open the `.dmg` and drag UltraNote to Applications.

- Signed with a Developer ID and notarized by Apple, so it opens without Gatekeeper warnings.
- Updates itself through [Sparkle](https://sparkle-project.org), checking for a new version every hour. Turn automatic checks off in Settings, or use **UltraNote › Check for Updates…** at any time.

### Windows

**[Download the installer](https://github.com/christiancuri/ultranote/releases/download/windows-feed/UltraNote-win-x64-Setup.exe)** and open it. It needs no administrator rights.

- Signed by Copera LLC. The app is new, so Windows may still show a warning: check the publisher under **More info**, then choose **Run anyway**.
- Updates itself through [Velopack](https://velopack.io), checking for a new version every hour.

Your notes live in the `UltraNote` folder inside Documents until you pick another folder in Settings. Both apps use the same files.

### Requirements

- **Mac:** macOS 26 (Tahoe) or later on Apple Silicon (M1 or newer).
- **Windows:** Windows 11 (22H2 or later), 64-bit Intel or AMD.

## Features

- **Organize only if you want to.** Folders, notes inside notes, and tags, all from a right-click or by dragging. Folders are real folders on disk and tags live in each note's front matter.
- **Trash with a safety net.** Deleted notes and folders can be restored for 30 days, or for as long as you set in Settings.
- **Plain Markdown on disk.** One `.md` file per note in a folder you choose; images go to its `attachments/` folder. Open, sync or back up your notes with any tool. Edits save automatically, and changes made by other apps appear right away.
- **A rich editor that stays out of the way.** Headings, bold, italic, strikethrough, inline code, links, bulleted, numbered and to-do lists, quotes, dividers and tables. Markdown shortcuts work as you type (`# `, `- `, `[ ] `, `` ``` ``).
- **Slash menu.** Type `/` on an empty line to insert any block: text, headings, lists, a to-do list, a table, a code block, a quote, an image or a diagram.
- **Code blocks** with syntax highlighting for common languages.
- **Mermaid diagrams.** Write a flowchart, sequence diagram or chart in a `mermaid` block and see it rendered in place.
- **Images.** Paste or drop images into a note.
- **Ask AI, answered by your own Claude Code or Codex.** Type `/` → **Ask AI**, select text and click **✦ Ask AI**, or press ⌘J: improve, fix grammar, shorten, expand, summarize, translate or explain, or ask anything. UltraNote runs the `claude` or `codex` command-line tool already on your computer with your own subscription: no API key and no UltraNote server.
- **Search and find.** Filter every note from the sidebar search, and find inside the open note with ⌘F.
- **Export and print.** PDF (paginated or one long page), PNG, plain text or Markdown, print, or copy the note as Markdown.
- **Light and dark.** Follows the system or a theme you pick, with an adjustable editor font size. The interface is in English or Brazilian Portuguese.

<table>
  <tr>
    <td width="50%"><img src="docs/images/editor-dark.png" alt="The same note in the dark theme"></td>
    <td width="50%"><img src="docs/images/slash.png" alt="The slash menu open on an empty line, listing Text, Heading 1 to 3, Bullet list, Numbered list, To-do list and Table"></td>
  </tr>
  <tr>
    <td align="center"><sub>Dark theme</sub></td>
    <td align="center"><sub>Type <code>/</code> to insert any block</sub></td>
  </tr>
  <tr>
    <td><img src="docs/images/export.png" alt="The export menu: PDF, PDF (Single Page), PNG Image, Plain Text, Markdown and Print"></td>
    <td><img src="docs/images/settings.png" alt="Settings: notes folder, language, theme and editor font size"></td>
  </tr>
  <tr>
    <td align="center"><sub>Export to PDF, PNG, text or Markdown</sub></td>
    <td align="center"><sub>Settings</sub></td>
  </tr>
</table>

## Keyboard shortcuts

On the Mac. On Windows, most use Ctrl in place of ⌘; text and headings are Ctrl+0 to Ctrl+3, and a code block is Ctrl+Shift+K.

| Shortcut | Action |
| --- | --- |
| ⌘N | New note |
| ⌘F / ⌘G / ⇧⌘G | Find in note, next, previous |
| ⌘J | Ask AI |
| ⌘P | Print |
| ⌥⇧⌘C | Copy as Markdown |
| ⌘B / ⌘I / ⇧⌘X / ⌘E | Bold, italic, strikethrough, inline code |
| ⌘K | Link |
| ⌥⌘0 / ⌥⌘1 / ⌥⌘2 / ⌥⌘3 | Body text, heading 1, 2, 3 |
| ⇧⌘8 / ⇧⌘7 / ⇧⌘9 | Bulleted, numbered, to-do list |
| ⌥⌘C | Code block |
| ⇧⌘B | Quote |
| ⌘Z / ⇧⌘Z | Undo, redo |
| ⌘, | Settings |

Every block, including tables, diagrams and images, is also in the **Format** menu.

## Privacy

UltraNote is local-first. Your notes stay on your computer unless you use Ask AI: there is no account, no cloud service, no analytics and no telemetry. The only network request the app makes on its own is the hourly update check against this repository's GitHub Releases, which you can turn off in Settings. Ask AI only runs when you ask: it hands your request, plus the selection and (unless you turn it off in Settings) the open note, to the Claude Code or Codex tool installed on your computer, which sends them to Anthropic or OpenAI under your own account. Turn AI off in Settings to hide it entirely. Links in your notes open in your browser.

## Build from source

This builds the Mac app; for Windows see [`windows/CLAUDE.md`](windows/CLAUDE.md). Requirements: Xcode 26, [XcodeGen](https://github.com/yonaskolb/XcodeGen), [SwiftLint](https://github.com/realm/SwiftLint) and [pnpm](https://pnpm.io) (for the editor bundle).

```sh
brew install xcodegen swiftlint pnpm
echo "<your team id>" > .team-id   # gitignored; or export TEAM_ID
make run
```

The Makefile reads the team id and never prints it.

| Command | What it does |
| --- | --- |
| `make gen` | Generate `UltraNote.xcodeproj` from `project.yml` (the project is not committed) |
| `make editor` | Build the web editor bundle (Vite) into `build/editor` |
| `make build` | `editor`, `gen`, then a signed Debug build (arm64) into `build/DerivedData` |
| `make run` | `make build`, then open the app |
| `make test` | The `UltraNoteKit` test suite (`swift test`) and the editor's `vitest` suite |
| `make lint` | `swiftlint lint --strict` and the editor's `tsc --noEmit` |
| `make sparkle-key` | Create (first use) and print the Sparkle EdDSA public key |
| `make clean` | Remove `build/`, the generated project and the package build |

Debug builds accept `ULTRANOTE_NOTES_DIR=<folder>` to use a scratch notes folder instead of your real one, and a `--self-test <dir>` switch that loads the editor, round-trips a fixture note and exports every format.

Logs use the subsystem `dev.christiancuri.ultranote`:

```sh
log stream --info --predicate 'subsystem == "dev.christiancuri.ultranote"'
```

## Project structure

```
UltraNote/               The app (SwiftUI + AppKit)
  App/                   Entry point, AppDelegate, models, menus, export, debug hooks
  MainWindow/            Sidebar, editor host and find bar
  Settings/              Settings window
  Updates/               Sparkle updater
  SelfTest/              Debug-only end-to-end self-test
Packages/UltraNoteKit/   All Swift logic and its tests
  EditorBridge           The Swift <-> JavaScript contract (messages, calls, URL policy)
  EditorHost             WKWebView host, app:// scheme handler, async editor API
  AgentKit               Runs your Claude Code or Codex CLI for Ask AI (discovery, streaming, prompts)
  ExportKit              PDF, PNG, text and Markdown export
  NotesCore              Notes on disk, folders, tags, Trash, titles and file names, search, folder watching
Editor/                  The web editor (Vite + TypeScript + React + TipTap)
windows/                 The Windows app (C#, WinUI 3, WebView2), with its tests and release scripts
shared/vectors/          Cases both apps are tested against
Branding/                Icon sources, DMG background and volume icon
scripts/                 release.sh, publish.sh, sparkle-tools.sh
project.yml              XcodeGen spec
```

## Releasing

This is the Mac app; for Windows see [`docs/windows-release.md`](docs/windows-release.md). Releases are tagged `v<x.y.z>` and published as GitHub Releases. The build number is the commit count, so it always grows.

```sh
make release VERSION=0.2.0              # signed, notarized and stapled DMG + zip + checksums in build/release/dist
make publish VERSION=0.2.0 DRY_RUN=1    # preview the whole publish without building or uploading
make publish VERSION=0.2.0              # build, extend the Sparkle appcast, tag, push and create the release
```

Before publishing, add a `## 0.2.0` section to [`CHANGELOG.md`](CHANGELOG.md): it becomes both the GitHub Release notes and the Sparkle update notes. `make publish` runs on a clean `main` that matches `origin/main`.

Every release carries the full Sparkle appcast (`appcast.xml`, all versions, newest first) as an asset, so the app's feed is always `https://github.com/christiancuri/ultranote/releases/latest/download/appcast.xml`. Each item points at that version's DMG and is signed with the EdDSA key.

One-time setup:

- A Developer ID signing identity for your team (`TEAM_ID` or `.team-id`). Xcode's cloud-managed signing works.
- A notarytool keychain profile named `apple-notary` (`xcrun notarytool store-credentials apple-notary ...`). Override it with `NOTARY_PROFILE`.
- The Sparkle EdDSA key in the login keychain under the account `ultranote`. `make sparkle-key` prints the public key (`SUPublicEDKey` in `project.yml`) and creates the key on first use. Back up the private key safely: without it, existing installs can't verify new updates.

See [`scripts/release.sh`](scripts/release.sh) and [`scripts/publish.sh`](scripts/publish.sh) for every step and environment variable.

## Acknowledgements

- [TipTap](https://tiptap.dev) and [ProseMirror](https://prosemirror.net) for the editor.
- [Mermaid](https://mermaid.js.org) for diagrams and [lowlight](https://github.com/wooorm/lowlight) for syntax highlighting.
- [Sparkle](https://sparkle-project.org) for updates.
- [XcodeGen](https://github.com/yonaskolb/XcodeGen) and [SwiftLint](https://github.com/realm/SwiftLint).

## License

[MIT](LICENSE) © Christian Curi
