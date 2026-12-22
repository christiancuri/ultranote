#!/usr/bin/env bash
# Signs and packs a release built by build.ps1, on a Mac (docs/windows-release.md). Uploads nothing.
#
# Usage: windows/scripts/pack.sh <build-folder> [--first-release] [--out <folder>]
#
# Leaves in <out> (default build/windows-<version>) exactly what publish.sh uploads:
#   UltraNote-<version>-win-x64-full.nupkg
#   UltraNote-<version>-win-x64-delta.nupkg   (not on the first release)
#   releases.win-x64.json                     (this version plus every entry of the live feed)
#   UltraNote-win-x64-Setup.exe
#   UltraNote-win-x64-checksums.txt
#
# The signing account comes from the gitignored .azure-signing (KEY=value lines):
#   AZURE_SIGN_ENDPOINT   host only, such as <region>.codesigning.azure.net
#   AZURE_SIGN_PROFILE    <account>/<certificate profile>
#   AZURE_SIGN_PUBLISHER  the validated name in the certificate
# Needs: az (logged in), jsign, osslsigncode, jq, .NET, and vpk in the version of windows/Directory.Packages.props.
# Env: FEED_URL  the live feed (tests)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
HERE="$ROOT/windows/scripts"
APP=UltraNote
CHANNEL=win-x64
FEED_URL="${FEED_URL:-https://github.com/christiancuri/ultranote/releases/download/windows-feed}"
JSON="releases.$CHANNEL.json"
SETUP="$APP-$CHANNEL-Setup.exe"
export PATH="$PATH:$HOME/.dotnet:$HOME/.dotnet/tools"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" DOTNET_ROLL_FORWARD=Major DOTNET_CLI_TELEMETRY_OPTOUT=1

step() { printf '\n==> %s\n' "$*"; }
die() { printf 'error: %s\n' "$*" >&2; exit 1; }
sha256() { shasum -a 256 "$1" | cut -d' ' -f1; }
setting() { sed -n "s/^$1=//p" "$ROOT/.azure-signing"; }

# signature <file>: what osslsigncode says. It exits 1 even for good signatures: Microsoft's root is not on a Mac.
signature() { osslsigncode verify -in "$1" 2>&1 || true; }

# signed_by_us <file>: our certificate, and contents that match the signature.
signed_by_us() {
  local text
  text="$(signature "$1")"
  grep -q "Subject: CN=$AZURE_SIGN_PUBLISHER," <<<"$text" || return 1
  awk -F' : ' '/^Current message digest/ {a=$2} /^Calculated message digest/ {b=$2} END {exit !(a != "" && a == b)}' <<<"$text"
}

main() {
  local build="" out="" first=0 cmd file name version wanted code newest="" base count=0
  while [[ $# -gt 0 ]]; do
    case "$1" in
      --first-release) first=1 ;;
      --out) out="${2:?--out needs a folder}"; shift ;;
      -*) die "unknown option $1" ;;
      *) [[ -z "$build" ]] || die "one folder only"; build="$1" ;;
    esac
    shift
  done
  [[ -n "$build" && -f "$build/version.txt" && -d "$build/app" ]] || die "usage: pack.sh <folder made by build.ps1> [--first-release] [--out <folder>]"
  for cmd in az jsign osslsigncode jq curl unzip vpk; do command -v "$cmd" >/dev/null || die "'$cmd' is required"; done
  version="$(tr -d '\r\n' <"$build/version.txt")"
  [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "bad version in $build/version.txt"
  out="${out:-$ROOT/build/windows-$version}"
  [[ ! -e "$out" ]] || die "$out already exists"
  wanted="$(sed -n 's/.*Include="Velopack" Version="\([^"]*\)".*/\1/p' "$ROOT/windows/Directory.Packages.props")"
  [[ "$(vpk --skip-updates -h)" == *"Velopack CLI $wanted,"* ]] || die "vpk $wanted is required: dotnet tool update -g vpk --version $wanted"

  [[ -f "$ROOT/.azure-signing" ]] || die "missing .azure-signing (see the top of this script)"
  AZURE_SIGN_ENDPOINT="$(setting AZURE_SIGN_ENDPOINT)"
  AZURE_SIGN_PROFILE="$(setting AZURE_SIGN_PROFILE)"
  AZURE_SIGN_PUBLISHER="$(setting AZURE_SIGN_PUBLISHER)"
  [[ -n "$AZURE_SIGN_ENDPOINT" && -n "$AZURE_SIGN_PROFILE" && -n "$AZURE_SIGN_PUBLISHER" ]] || die ".azure-signing is incomplete"
  AZURE_SIGN_TOKEN="$(az account get-access-token --resource https://codesigning.azure.net --query accessToken -o tsv 2>/dev/null)" \
    || die "no Azure login: az login"
  export AZURE_SIGN_ENDPOINT AZURE_SIGN_PROFILE AZURE_SIGN_TOKEN

  local work
  work="$(mktemp -d)"
  mkdir "$work/pack" "$work/upload" "$work/check"

  step "Reading the live feed"
  code="$(curl -sSL -o "$work/live.json" -w '%{http_code}' "$FEED_URL/$JSON")" || die "cannot reach $FEED_URL"
  if [[ "$code" == 200 ]]; then
    [[ "$first" == 0 ]] || die "there is a live feed: not the first release"
    newest="$(jq -r '[.Assets[] | select(.Type == "Full") | .Version | split(".") | map(tonumber)] | max // [] | join(".")' "$work/live.json")"
    [[ -n "$newest" ]] || die "the live feed lists no full package"
    jq -en --arg a "$newest" --arg b "$version" '($b | split(".") | map(tonumber)) > ($a | split(".") | map(tonumber))' >/dev/null \
      || die "$version is not greater than the live version $newest"
    # vpk makes the delta from the newest full package in its output folder.
    base="$(jq -r --arg v "$newest" 'first(.Assets[] | select(.Type == "Full" and .Version == $v)) | .FileName' "$work/live.json")"
    [[ "$base" == "$APP-$newest-$CHANNEL-full.nupkg" ]] || die "unexpected package name $base"
    curl -fsSL -o "$work/pack/$base" "$FEED_URL/$base" || die "cannot download $base"
    jq -e --arg f "$base" --arg s "$(sha256 "$work/pack/$base")" 'any(.Assets[]; .FileName == $f and (.SHA256 | ascii_downcase) == $s)' \
      "$work/live.json" >/dev/null || die "$base does not match the live feed"
    echo "live version: $newest"
  elif [[ "$code" == 404 ]]; then
    [[ "$first" == 1 ]] || die "no feed at $FEED_URL/$JSON. Only the very first release may start one (--first-release)"
    echo '{"Assets":[]}' >"$work/live.json"
  else
    die "$FEED_URL/$JSON answered $code"
  fi

  step "Signing and packing $version"
  # vpk takes quotes in the template literally, so a path with spaces cannot be written there: find sign.sh through PATH.
  PATH="$HERE:$PATH" vpk '[win]' --skip-updates pack --packId "$APP" --packVersion "$version" --packDir "$build/app" --mainExe "$APP.exe" \
    --packTitle "$APP" --packAuthors "$AZURE_SIGN_PUBLISHER" --icon "$ROOT/windows/Branding/$APP.ico" \
    --channel "$CHANNEL" --runtime "$CHANNEL" --shortcuts StartMenuRoot --noPortable --outputDir "$work/pack" \
    --signTemplate 'sign.sh {{file}}' >"$work/vpk.log" 2>&1 || { tail -20 "$work/vpk.log" >&2; die "vpk failed ($work/vpk.log)"; }
  unset AZURE_SIGN_TOKEN

  step "Checking the signatures"
  unzip -q "$work/pack/$APP-$version-$CHANNEL-full.nupkg" -d "$work/check"
  while IFS= read -r -d '' file; do
    count=$((count + 1))
    [[ "$(signature "$file")" == *"Signature Index: 0"* ]] || die "not signed: ${file#"$work/check/"}"
  done < <(find "$work/check" -type f \( -iname '*.exe' -o -iname '*.dll' \) -print0)
  [[ "$count" -gt 0 ]] || die "the package has no program files"
  while IFS= read -r -d '' file; do
    signed_by_us "$file" || die "not signed by $AZURE_SIGN_PUBLISHER: $(basename "$file")"
  done < <(find "$work/check" -type f \( -name "$APP*.exe" -o -name "$APP*.dll" -o -name 'Squirrel.exe' \) -print0)
  signed_by_us "$work/pack/$SETUP" || die "$SETUP is not signed by $AZURE_SIGN_PUBLISHER"
  echo "$count program files and $SETUP"

  step "Collecting the files to publish"
  # vpk lists only what is in its folder. A client that skipped a release needs every delta since its version.
  jq -c --arg v "$version" --slurpfile live "$work/live.json" '{Assets: ([.Assets[] | select(.Version == $v)] + $live[0].Assets)}' \
    "$work/pack/$JSON" >"$work/upload/$JSON"
  [[ "$(jq --arg v "$version" '[.Assets[] | select(.Version == $v and .Type == "Full")] | length' "$work/upload/$JSON")" == 1 ]] || die "vpk made no full package"
  [[ -z "$newest" || "$(jq --arg v "$version" '[.Assets[] | select(.Version == $v and .Type == "Delta")] | length' "$work/upload/$JSON")" == 1 ]] \
    || die "vpk made no delta package"
  while IFS= read -r name; do cp "$work/pack/$name" "$work/upload/"; done \
    < <(jq -r --arg v "$version" '.Assets[] | select(.Version == $v) | .FileName' "$work/upload/$JSON")
  cp "$work/pack/$SETUP" "$work/upload/"
  (cd "$work/upload" && for name in *; do echo "$(sha256 "$name")  $name"; done) >"$work/sums"
  mv "$work/sums" "$work/upload/$APP-$CHANNEL-checksums.txt"
  mkdir -p "$(dirname "$out")"
  mv "$work/upload" "$out"
  ls -l "$out"
  printf '\nReady to publish: %s\n' "$out"
}

main "$@"
