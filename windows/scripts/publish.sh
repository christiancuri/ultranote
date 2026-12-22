#!/usr/bin/env bash
# Publishes a release packed by pack.sh to the fixed "windows-feed" release (docs/windows-release.md).
#
# Usage: windows/scripts/publish.sh <upload-folder> [--publish] [--first-release]
#
# Without --publish it is a dry run: every check, then the plan, and nothing is written.
#
# The order keeps every client working at each step: packages under new names (never overwritten), checked through the
# public URL; then releases.win-x64.json, the publish moment; then Setup.exe and the checksums; then old full packages go.
# Stopped before the JSON, run it again with the same folder: packages already there and identical are kept.
#
# "latest" belongs to the macOS app: Sparkle reads releases/latest/download/appcast.xml. windows-feed is created with
# --prerelease --latest=false, and "latest" must be the same release afterwards.
#
# Env: GH_REPO   default christiancuri/ultranote
#      FEED_URL  default https://github.com/$GH_REPO/releases/download/windows-feed (tests)
#      RETRY_DELAY  seconds between attempts (default 5)
# Runs on macOS (bash 3.2) and Linux. Needs gh (logged in), jq and curl.
set -euo pipefail

TAG=windows-feed
CHANNEL=win-x64
APP=UltraNote
GH_REPO="${GH_REPO:-christiancuri/ultranote}"
FEED_URL="${FEED_URL:-https://github.com/$GH_REPO/releases/download/$TAG}"
RETRY_DELAY="${RETRY_DELAY:-5}"
JSON="releases.$CHANNEL.json"
SETUP="$APP-$CHANNEL-Setup.exe"
SUMS="$APP-$CHANNEL-checksums.txt"

step() { printf '\n==> %s\n' "$*"; }
die() { printf 'error: %s\n' "$*" >&2; exit 1; }
sha256() { if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }
lower() { tr '[:upper:]' '[:lower:]'; }

# newest <feed.json>: its highest full version, empty when there is none.
newest() { jq -r '[.Assets[] | select(.Type == "Full") | .Version | split(".") | map(tonumber)] | max // [] | join(".")' "$1"; }

# api_or_404 <out> <path>: the API answer. Returns 1 for a 404; any other failure stops the script.
api_or_404() {
  if gh api "$2" >"$1" 2>"$WORK/api.err"; then return 0; fi
  grep -q 'HTTP 404' "$WORK/api.err" && return 1
  die "gh api $2: $(cat "$WORK/api.err")"
}

# The tag GitHub calls "latest"; "none" when the repository has no such release.
latest_tag() { if api_or_404 "$WORK/latest.json" "repos/$GH_REPO/releases/latest"; then jq -r .tag_name "$WORK/latest.json"; else echo none; fi; }

assert_latest() {
  local now
  now="$(latest_tag)"
  [[ "$now" == "$LATEST" ]] || die "\"latest\" changed from $LATEST to $now. If no macOS release was published meanwhile, Mac updates are broken: gh release edit $LATEST --repo $GH_REPO --latest"
  echo "latest is still $LATEST"
}

# fetch <name> <out>: the public file; 1 when absent (404). Other failures stop the script after a few attempts.
fetch() {
  local code="" i
  for i in 1 2 3 4 5; do
    code="$(curl -sSL -o "$2" -w '%{http_code}' "$FEED_URL/$1")" || code=000
    case "$code" in 200) return 0 ;; 404) return 1 ;; esac
    [[ "$i" == 5 ]] || sleep "$RETRY_DELAY"
  done
  die "$FEED_URL/$1 answered $code"
}

# verify <name> <sha256>: the public bytes match. GitHub can repeat an answer from before the upload, such as a 404, for about
# a minute (seen 2026-12-22), so this waits up to three.
verify() {
  local i
  for ((i = 1; i <= 36; i++)); do
    if fetch "$1" "$WORK/verify" && [[ "$(sha256 "$WORK/verify")" == "$2" ]]; then
      echo "verified $1"
      return 0
    fi
    [[ "$i" == 36 ]] || sleep "$RETRY_DELAY"
  done
  return 1
}

# replace <file>: upload over the old asset. gh deletes the old one first, so a failure must be retried here.
replace() {
  local i
  for i in 1 2 3 4 5; do
    gh release upload "$TAG" "$1" --repo "$GH_REPO" --clobber && return 0
    sleep "$RETRY_DELAY"
  done
  die "could not upload $(basename "$1"); it may be missing from the release now. Run this again with the same folder"
}

has_asset() { jq -e --arg n "$1" 'any(.assets[]; .name == $n)' "$WORK/release.json" >/dev/null; }

main() {
  local dir="" publish=0 first=0 arg cmd
  for arg in "$@"; do
    case "$arg" in
      --publish) publish=1 ;;
      --first-release) first=1 ;;
      -*) die "unknown option $arg" ;;
      *) [[ -z "$dir" ]] || die "one folder only"; dir="$arg" ;;
    esac
  done
  [[ -d "$dir" ]] || die "usage: publish.sh <upload-folder> [--publish] [--first-release]"
  for cmd in gh jq curl; do command -v "$cmd" >/dev/null || die "'$cmd' is required"; done
  WORK="$(mktemp -d)"
  trap 'rm -rf "$WORK"' EXIT

  step "Checking the packed files"
  local file name sum version
  for file in "$JSON" "$SETUP" "$SUMS"; do [[ -s "$dir/$file" ]] || die "$dir has no $file"; done
  while read -r sum name; do
    [[ -f "$dir/$name" && "$(sha256 "$dir/$name")" == "$sum" ]] || die "$name does not match $SUMS"
  done <"$dir/$SUMS"
  version="$(newest "$dir/$JSON")"
  [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "$JSON lists no version"
  local packages=() size
  while IFS=$'\t' read -r name sum size; do
    [[ "$name" == "$APP-$version-$CHANNEL-full.nupkg" || "$name" == "$APP-$version-$CHANNEL-delta.nupkg" ]] || die "unexpected package name $name"
    [[ -f "$dir/$name" ]] || die "$JSON lists $name, which is not in $dir"
    [[ "$(sha256 "$dir/$name")" == "$(lower <<<"$sum")" && "$(wc -c <"$dir/$name" | tr -d ' ')" == "$size" ]] || die "$name does not match $JSON"
    packages+=("$name")
  done < <(jq -r --arg v "$version" '.Assets[] | select(.Version == $v) | [.FileName, .SHA256, .Size] | @tsv' "$dir/$JSON")
  [[ ${#packages[@]} -gt 0 ]] || die "$JSON lists no package of $version"
  echo "version $version: ${packages[*]}"

  step "Checking the live feed"
  local exists=0 previous="" live="$WORK/live.json"
  LATEST="$(latest_tag)"
  echo "latest release: $LATEST"
  if api_or_404 "$WORK/release.json" "repos/$GH_REPO/releases/tags/$TAG"; then
    exists=1
    [[ "$(jq -r .prerelease "$WORK/release.json")" == true ]] || die "$TAG is not marked as a prerelease: gh release edit $TAG --repo $GH_REPO --prerelease --latest=false"
    [[ "$(jq -r .immutable "$WORK/release.json")" != true ]] || die "$TAG is immutable: turn immutable releases off and create it again"
    name="$(jq -r '[.assets[] | select(.state != "uploaded") | .name] | join(" ")' "$WORK/release.json")"
    [[ -z "$name" ]] || die "unfinished upload of $name: delete it with gh release delete-asset $TAG <name> --repo $GH_REPO, then run this again"
  else
    echo '{"assets":[]}' >"$WORK/release.json"
  fi
  if fetch "$JSON" "$live"; then
    # An interrupted run can leave this version live with the last steps missing: finish them.
    if ! cmp -s "$live" "$dir/$JSON"; then
      previous="$(newest "$live")"
      [[ "$first" == 0 ]] || die "there is a live feed: not the first release"
      jq -en --arg a "$previous" --arg b "$version" '($b | split(".") | map(tonumber)) > ($a | split(".") | map(tonumber))' >/dev/null \
        || die "$version is not greater than the live version $previous"
      jq -en --slurpfile l "$live" --slurpfile n "$dir/$JSON" --arg v "$version" \
        '($n[0].Assets | map(select(.Version != $v)) | sort_by(.FileName)) == ($l[0].Assets | sort_by(.FileName))' >/dev/null \
        || die "the live feed changed since this was packed: pack again"
      jq -e --arg v "$version" 'any(.Assets[]; .Version == $v and .Type == "Delta")' "$dir/$JSON" >/dev/null || die "no delta package"
    else
      previous="$(jq --arg v "$version" '.Assets |= map(select(.Version != $v))' "$live" >"$WORK/older.json"; newest "$WORK/older.json")"
      echo "$version is already live: finishing the remaining steps"
    fi
  else
    # Also the state after a failed JSON upload, when the old file is already gone.
    if [[ "$first" == 0 ]]; then
      [[ "$exists" == 1 ]] && has_asset "${packages[0]}" || die "no live feed at $FEED_URL/$JSON. The very first release needs --first-release"
      echo "the feed file is missing but $version was being published: continuing"
    fi
    previous="$(jq --arg v "$version" '.Assets |= map(select(.Version != $v))' "$dir/$JSON" >"$WORK/older.json"; newest "$WORK/older.json")"
    if [[ "$first" == 1 ]]; then
      [[ -z "$previous" ]] || die "$JSON has older versions: not the first release"
      jq -e --arg v "$APP-$version-" 'all(.assets[].name | select(endswith(".nupkg")); startswith($v))' \
        "$WORK/release.json" >/dev/null || die "$TAG has packages of other versions: not the first release"
    fi
  fi
  echo "live version: ${previous:-none}"

  local upload=() old=()
  for name in "${packages[@]}"; do
    if has_asset "$name"; then
      sum="$(sha256 "$dir/$name")"
      fetch "$name" "$WORK/existing" && [[ "$(sha256 "$WORK/existing")" == "$sum" ]] \
        || die "$name is already published with other contents. Never replace a package: use a new version number"
      echo "already there and identical: $name"
    else
      upload+=("$name")
    fi
  done
  # Only clients one version behind can use a delta built from the previous full package, so two are enough.
  while read -r name; do
    [[ "$name" == "$APP-$version-"* || ( -n "$previous" && "$name" == "$APP-$previous-"* ) ]] || old+=("$name")
  done < <(jq -r --arg re "^$APP-[0-9]+\\.[0-9]+\\.[0-9]+-$CHANNEL-full\\.nupkg\$" '.assets[].name | select(test($re))' "$WORK/release.json")

  step "Plan"
  [[ "$exists" == 1 ]] || echo "- create the release $TAG (prerelease, never latest)"
  for name in ${upload[@]+"${upload[@]}"}; do echo "- upload $name ($(wc -c <"$dir/$name" | tr -d ' ') bytes) and verify it"; done
  echo "- replace $JSON: $version goes live"
  echo "- replace $SETUP and $SUMS"
  for name in ${old[@]+"${old[@]}"}; do echo "- delete $name"; done
  echo "- check that latest is still $LATEST"
  if [[ "$publish" == 0 ]]; then
    printf '\nDry run: nothing was written. Add --publish to do it.\n'
    return 0
  fi

  if [[ "$exists" == 0 ]]; then
    step "Creating $TAG"
    gh release create "$TAG" --repo "$GH_REPO" --prerelease --latest=false --title "$APP for Windows: update feed" \
      --notes "Files the Windows app updates itself from. To install $APP for Windows, download $SETUP."
    assert_latest
  fi

  step "Packages"
  for name in ${upload[@]+"${upload[@]}"}; do gh release upload "$TAG" "$dir/$name" --repo "$GH_REPO"; done
  for name in "${packages[@]}"; do
    verify "$name" "$(sha256 "$dir/$name")" || die "$name is not what was uploaded. Nothing is live yet"
  done

  step "Publishing $version"
  replace "$dir/$JSON"
  verify "$JSON" "$(sha256 "$dir/$JSON")" || die "the public $JSON is not the new one"

  step "Installer"
  for name in "$SETUP" "$SUMS"; do
    replace "$dir/$name"
    verify "$name" "$(sha256 "$dir/$name")" || die "the public $name is not the new one"
  done

  step "Cleaning up"
  for name in ${old[@]+"${old[@]}"}; do gh release delete-asset "$TAG" "$name" --repo "$GH_REPO" --yes; done
  assert_latest
  printf '\n%s %s for Windows is live: %s/%s\n' "$APP" "$version" "$FEED_URL" "$SETUP"
}

main "$@"
