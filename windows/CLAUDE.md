# UltraNote for Windows — notes for coding agents

The Windows app: C# / .NET 10, WinUI 3, and the same web editor (`../Editor`) in a WebView2. It behaves like the macOS app
in `../UltraNote` and `../Packages/UltraNoteKit`; when in doubt, the Swift code is the specification.

## Layout

- `src/UltraNote.Core` — port of `NotesCore`. `src/UltraNote.Bridge` — port of `EditorBridge`.
  `src/UltraNote.Agents` — port of `AgentKit`.
- `src/UltraNote.Desktop` — screen models and services without XAML types.
- `src/UltraNote.App` — WinUI 3. The only project that needs Windows to build.
- `tests/` — xUnit, one project per library.
- `../shared/vectors/` — JSON cases read by both the Swift and the C# tests. A behavior both apps must share goes there.

## Commands (repo root)

- `make win-test` — every portable project and its tests, on macOS or Windows.
- `make win-lint` — formatting and analyzers.
- Release: `scripts/build.ps1` on Windows, then `scripts/pack.sh` (signs) and `scripts/publish.sh` on the Mac. Owner only; see
  `../docs/windows-release.md`.
- On Windows: `dotnet build windows/src/UltraNote.App -r win-x64 -p:Platform=x64`.

## Rules

- `../global.json` pins the .NET SDK for the Mac, the build machine and GitHub: a newer one brings new analyzer errors.
- Zero warnings. Files at or under 600 lines; split partial classes as `Type.Feature.cs`.
- Note ids always use `/`, also on Windows. Compare them ignoring case.
- Opening a note must never rewrite its file. Never overwrite silently: keep the conflict copy logic.
- User-facing text exists in English and pt-BR.
- Never start a `.cmd` or `.bat`: resolve the shim to the real program. Child processes run inside a kill-on-close job.
- App data goes to `%LOCALAPPDATA%\UltraNote Data`; Velopack owns `%LOCALAPPDATA%\UltraNote`.
- XAML keyboard accelerators do not fire while the web view has focus: the page forwards app shortcuts.
- Tests never use the network or the real Documents folder.
- Code, comments and docs in English. No commits unless the owner asks.
