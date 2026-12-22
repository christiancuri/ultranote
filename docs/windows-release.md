# Releasing UltraNote for Windows

Installer and updates are made with [Velopack](https://velopack.io) and hosted on one GitHub release with a fixed tag,
`windows-feed`. The app reads it 30 seconds after launch and then every hour, downloads a new version in the background,
and installs it when the user clicks "Restart to update" or closes the app.

macOS releases are separate (`make publish`). The two share the repository, so one rule matters above all:
**`windows-feed` must never be "latest"**. Sparkle reads `releases/latest/download/appcast.xml`; if "latest" were a Windows
release, every Mac would stop updating. The release is therefore a prerelease created with `--latest=false`, and
`publish.sh` checks that "latest" is the same before and after.

## What is published

| Asset of `windows-feed` | Rule |
|---|---|
| `releases.win-x64.json` | The feed. Replaced each time; always lists every version |
| `UltraNote-<v>-win-x64-delta.nupkg` | Never replaced, never deleted: a client that skipped versions needs them all |
| `UltraNote-<v>-win-x64-full.nupkg` | Never replaced. The current and the previous one stay |
| `UltraNote-win-x64-Setup.exe` | The download link for users. Replaced each time |
| `UltraNote-win-x64-checksums.txt` | SHA-256 of the files of the newest version. Replaced each time |

Download link:
`https://github.com/christiancuri/ultranote/releases/download/windows-feed/UltraNote-win-x64-Setup.exe`

Keep GitHub's "immutable releases" setting off: it would freeze this release. Never reuse a version number, not even for a
release that was withdrawn or never finished: installed apps patch from their own copy of it.

## A normal release

Windows only builds. Signing, packing and publishing happen on the owner's Mac, so no signing credential reaches GitHub or a
Windows machine.

1. Commit everything to `main` and push. Pick a version greater than the live one (Windows has its own numbers).
2. GitHub › Actions › **Windows build** › Run workflow, on `main`, with the version. It tests, then keeps the unsigned app
   folder as the artifact `ultranote-windows-build-<version>` (14 days).
3. On the Mac, sign and pack it, then try the installer on a Windows PC:

   ```bash
   gh run download <run-id> --name ultranote-windows-build-<version> --dir build/windows-build-<version>
   windows/scripts/pack.sh build/windows-build-<version>          # result in build/windows-<version>
   ```

4. Publish **those same files**:

   ```bash
   windows/scripts/publish.sh build/windows-<version>             # dry run, the default
   windows/scripts/publish.sh build/windows-<version> --publish
   ```

5. On a PC with the previous version, wait 30 seconds after opening the app and check that the update arrives.

Keep `build/windows-<version>` of the last versions: a rollback needs the previous Setup.exe.

`publish.sh` uploads in an order that is safe to stop at any point: packages under new names, verified through the public
URL; then the feed, which is the moment the version goes live; then Setup.exe and the checksums; then old full packages are
deleted. If it stops, run it again with the same folder. While the feed file is being replaced it is missing for a moment;
apps that check right then find no update and try again an hour later.

## The first release

The same, with `--first-release` for both `pack.sh` and `publish.sh`. That creates `windows-feed`. Without the flag, a missing
feed is an error, because starting a new one by accident would drop every older version.

Before it, try the installer on a real Windows 11 PC.

Afterwards, check that `gh release view --repo christiancuri/ultranote --json tagName` still shows the macOS version.

## Signing

Program files and Setup.exe are signed with **Azure Artifact Signing** (publisher: Copera LLC). The key never leaves Azure.

Set up a Mac once:

```bash
brew install azure-cli jsign osslsigncode jq
dotnet tool install -g vpk --version <the Velopack version in windows/Directory.Packages.props>
az login        # a user with the role "Artifact Signing Certificate Profile Signer"
```

and write the gitignored `.azure-signing` in the repo root; `pack.sh` lists its three keys.

- `sign.sh` signs only what has no signature. The .NET, Windows App SDK and WebView2 files keep Microsoft's.
- The certificate lasts three days and Azure renews it. Every signature is timestamped, so it stays valid afterwards.
- `pack.sh` opens the finished package and stops if any program file has no signature, or if one of ours has another publisher
  or was changed. Windows has the last word: `Get-AuthenticodeSignature <file>` must say `Valid`.

## Building without GitHub

On Windows, with the .NET 10 SDK and the editor bundle in `build/editor`:

```powershell
./windows/scripts/build.ps1 -Version 0.1.1        # windows/artifacts/build/0.1.1
```

Copy that folder to the Mac and continue with `pack.sh`. For a public release prefer the GitHub build: it starts from a clean
machine and a known commit.

## Rollback

Apps never go back to a lower version. The fix for people who already have the bad version is always **a new, higher
version** made from the old code (`git revert`, then a normal release). To stop more people from getting the bad one
meanwhile, take it out of the feed:

```bash
R=christiancuri/ultranote; BAD=0.1.2; F=releases.win-x64.json
gh release download windows-feed --repo $R --pattern $F --dir rollback
jq -c --arg v "$BAD" '.Assets |= map(select(.Version != $v))' rollback/$F > rollback/new.json
mv rollback/new.json rollback/$F
gh release upload windows-feed rollback/$F --repo $R --clobber
```

Then put back the previous Setup.exe and checksums, from that version's `build/windows-<version>`:
`gh release upload windows-feed <folder>/UltraNote-win-x64-Setup.exe <folder>/UltraNote-win-x64-checksums.txt --repo $R --clobber`.
Leave the bad version's packages alone. The next release must have a number above the bad one, even though the feed no longer
lists it.

## What users see

Checked on Windows Server 2025 on 2026-12-22, with both files marked as downloaded from the internet: the signed Setup.exe
opened with no warning, while the same installer without a signature was stopped by "Windows protected your PC".

Microsoft does not promise that. SmartScreen also looks at reputation, which a new publisher builds over weeks, so a warning is
still possible, in the browser too. If it shows up, **More info** names Copera LLC as the publisher and offers **Run anyway**.
Always sign with the same certificate profile, because reputation belongs to the publisher. Not checked: Windows 11, Smart App
Control, the browser's own warning and other antivirus programs.

## Install and uninstall

Setup needs no administrator rights and asks nothing: it shows a small progress window for a few seconds. It installs to `%LOCALAPPDATA%\UltraNote`, adds a Start menu shortcut and an entry in
Settings › Apps, and opens the app. Uninstalling removes those three. The notes in `Documents\UltraNote` and the app data in
`%LOCALAPPDATA%\UltraNote Data` stay. The program folder disappears a few seconds after the uninstaller ends; installing
again within those seconds can fail once.

## Tests

- `make win-test` includes `windows/tests/UltraNote.Updates.Tests`.
- `windows/scripts/test-publish.sh` runs `publish.sh` against a stand-in for GitHub.
- `UltraNote.exe --update-feed http://127.0.0.1:<port>/<path>` makes that one launch read updates from a server on the same
  machine, to rehearse an update of the installed app. Only plain `http` to a loopback address is accepted, and it is neither
  stored nor passed on when the app restarts. It opens no door: updates are per user, and whoever can start the app with
  arguments as that user can already replace its files.
- `FEED_URL=http://127.0.0.1:<port> windows/scripts/pack.sh <build> --out <folder>` rehearses a release against a local feed.
- The icon: `swift windows/Branding/make-icon.swift [<folder for previews>]` after changing `Branding/mark.svg`.
