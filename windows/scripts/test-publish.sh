#!/usr/bin/env bash
# Tests publish.sh without GitHub: a stand-in `gh` keeps the release in a folder, and a local web server is the public URL.
# Usage: windows/scripts/test-publish.sh    (needs bash, jq, curl and python3)
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
T="$(mktemp -d)"
SERVER=""
trap '[[ -z "$SERVER" ]] || { kill "$SERVER"; wait "$SERVER" 2>/dev/null || true; }; rm -rf "$T"' EXIT
mkdir -p "$T/bin" "$T/www"
export STORE="$T/www" STATE="$T/state" GH_REPO=test/test RETRY_DELAY=0
export PATH="$T/bin:$PATH"

cat >"$T/bin/gh" <<'GH'
#!/usr/bin/env bash
# state: "latest" = tag; "created" exists once windows-feed does; "log" = every write; "fail" = name whose uploads fail.
set -euo pipefail
sha() { shasum -a 256 "$1" | cut -d' ' -f1; }
case "$1 $2" in
  "api repos/test/test/releases/latest") echo "{\"tag_name\":\"$(cat "$STATE/latest")\"}" ;;
  "api repos/test/test/releases/tags/windows-feed")
    [[ -f "$STATE/created" ]] || { echo "gh: Not Found (HTTP 404)" >&2; exit 1; }
    ls "$STORE" | jq -R '{name: ., state: "uploaded"}' | jq -s '{prerelease: true, immutable: false, assets: .}' ;;
  "release create")
    [[ " $* " == *" --prerelease "* && " $* " == *" --latest=false "* ]] || echo windows-feed >"$STATE/latest"
    [[ ! -f "$STATE/steal" ]] || echo windows-feed >"$STATE/latest"
    touch "$STATE/created"; echo create >>"$STATE/log" ;;
  "release upload")
    name="$(basename "$4")"
    if [[ -f "$STORE/$name" ]]; then
      [[ " $* " == *" --clobber "* ]] || { echo "asset exists: $name" >&2; exit 1; }
      rm "$STORE/$name"
    fi
    [[ "$(cat "$STATE/fail" 2>/dev/null)" != "$name" ]] || { echo "upload failed" >&2; exit 1; }
    cp "$4" "$STORE/$name"
    [[ "$(cat "$STATE/corrupt" 2>/dev/null)" != "$name" ]] || echo x >>"$STORE/$name"
    echo "upload $name" >>"$STATE/log" ;;
  "release delete-asset") rm "$STORE/$4"; echo "delete $4" >>"$STATE/log" ;;
  *) echo "unexpected gh $*" >&2; exit 2 ;;
esac
GH
chmod +x "$T/bin/gh"

python3 -u -m http.server 0 --bind 127.0.0.1 --directory "$STORE" >"$T/server.log" 2>&1 &
SERVER=$!
for _ in $(seq 50); do grep -q 'port ' "$T/server.log" && break; sleep 0.1; done
export FEED_URL="http://127.0.0.1:$(sed -n 's/.* port \([0-9]*\) .*/\1/p' "$T/server.log")"

reset() { rm -rf "${STORE:?}"/* "$STATE"; mkdir -p "$STATE"; echo v9.9.9 >"$STATE/latest"; : >"$STATE/log"; }
sha() { shasum -a 256 "$1" | cut -d' ' -f1; }

# pack <version> [<previous folder>]: a fake result of pack.sh in $T/<version>.
pack() {
  local dir="$T/$1" kinds="full" older='[]' kind file entries='[]'
  rm -rf "$dir"; mkdir -p "$dir"
  if [[ -n "${2:-}" ]]; then kinds="full delta"; older="$(jq .Assets "$T/$2/releases.win-x64.json")"; fi
  for kind in $kinds; do
    file="UltraNote-$1-win-x64-$kind.nupkg"
    echo "$1 $kind ${CONTENT:-}" >"$dir/$file"
    entries="$(jq --arg v "$1" --arg f "$file" --arg k "$kind" --arg s "$(sha "$dir/$file" | tr a-f A-F)" --argjson z "$(($(wc -c <"$dir/$file")))" \
      '. + [{Version: $v, Type: (if $k == "full" then "Full" else "Delta" end), FileName: $f, SHA256: $s, Size: $z}]' <<<"$entries")"
  done
  jq -n --argjson a "$entries" --argjson b "$older" '{Assets: ($a + $b)}' >"$dir/releases.win-x64.json"
  echo "setup $1" >"$dir/UltraNote-win-x64-Setup.exe"
  (cd "$dir" && for file in *; do echo "$(sha "$file")  $file"; done >"$T/sums" && mv "$T/sums" UltraNote-win-x64-checksums.txt)
}
run() { "$HERE/publish.sh" "$@" >"$T/out" 2>&1; }
ok() { run "$@" || { cat "$T/out"; echo "FAILED: publish.sh $*"; exit 1; }; }
fails() { local text="$1"; shift; if run "$@" || ! grep -q -- "$text" "$T/out"; then cat "$T/out"; echo "FAILED: expected \"$text\""; exit 1; fi; }
# log_is <writes so far, short names>
log_is() {
  local log
  log="$(sed -e 's/UltraNote-//' -e 's/-win-x64-\([a-z]*\)\.nupkg/-\1/' \
    -e 's/releases.win-x64.json/feed/' -e 's/win-x64-Setup.exe/setup/' -e 's/win-x64-checksums.txt/sums/' "$STATE/log" | paste -sd, -)"
  [[ "$log" == "$1" ]] || { cat "$T/out"; echo "FAILED: wrote \"$log\", expected \"$1\""; exit 1; }
}
passed() { echo "ok - $*"; }

pack 1.0.0; pack 1.0.1 1.0.0; pack 1.0.2 1.0.1

reset
fails "needs --first-release" "$T/1.0.0" --publish
ok "$T/1.0.0" --first-release
grep -q "Dry run" "$T/out"; log_is ""
passed "a dry run writes nothing, and a missing feed needs --first-release"

ok "$T/1.0.0" --first-release --publish
log_is "create,upload 1.0.0-full,upload feed,upload setup,upload sums"
passed "first release, in the safe order"

: >"$STATE/log"; ok "$T/1.0.1" --publish
log_is "upload 1.0.1-full,upload 1.0.1-delta,upload feed,upload setup,upload sums"
: >"$STATE/log"; ok "$T/1.0.2" --publish
log_is "upload 1.0.2-full,upload 1.0.2-delta,upload feed,upload setup,upload sums,delete 1.0.0-full"
[[ -f "$STORE/UltraNote-1.0.1-win-x64-delta.nupkg" && -f "$STORE/UltraNote-1.0.1-win-x64-full.nupkg" ]]
passed "the current and previous full packages stay, and every delta"

: >"$STATE/log"
fails "not greater" "$T/1.0.1" --publish
fails "not the first release" "$T/1.0.0" --first-release --publish
pack 1.0.3 1.0.0
fails "changed since this was packed" "$T/1.0.3" --publish
log_is ""
passed "refuses an old version, a second first release and a stale feed"

pack 1.0.3 1.0.2
echo UltraNote-1.0.3-win-x64-delta.nupkg >"$STATE/corrupt"
fails "Nothing is live yet" "$T/1.0.3" --publish
grep -q 1.0.3 "$STORE/releases.win-x64.json" && { echo "FAILED: 1.0.3 went live"; exit 1; }
rm "$STATE/corrupt"
fails "already published with other contents" "$T/1.0.3" --publish
passed "a damaged upload never goes live and is never replaced"

reset
ok "$T/1.0.0" --first-release --publish
echo releases.win-x64.json >"$STATE/fail"
fails "could not upload releases.win-x64.json" "$T/1.0.1" --publish
rm "$STATE/fail"; : >"$STATE/log"
fails "not the first release" "$T/1.0.0" --first-release --publish
ok "$T/1.0.1" --publish
log_is "upload feed,upload setup,upload sums"
passed "a failed feed upload is finished by running again"

: >"$STATE/log"; echo UltraNote-win-x64-Setup.exe >"$STATE/fail"
fails "could not upload UltraNote-win-x64-Setup.exe" "$T/1.0.2" --publish
rm "$STATE/fail"; : >"$STATE/log"
ok "$T/1.0.2" --publish
log_is "upload feed,upload setup,upload sums,delete 1.0.0-full"
passed "a failed installer upload is finished by running again"

# A rollback withdraws 1.0.2 from the feed; its number cannot be used again, the next one works.
jq '.Assets |= map(select(.Version != "1.0.2"))' "$T/1.0.2/releases.win-x64.json" >"$STORE/releases.win-x64.json"
CONTENT=other pack 1.0.2 1.0.1
fails "already published with other contents" "$T/1.0.2" --publish
pack 1.0.3 1.0.1; : >"$STATE/log"; ok "$T/1.0.3" --publish
log_is "upload 1.0.3-full,upload 1.0.3-delta,upload feed,upload setup,upload sums,delete 1.0.2-full"
passed "publishing after a rollback"

echo x >>"$T/1.0.3/UltraNote-win-x64-Setup.exe"
fails "does not match" "$T/1.0.3"
passed "a changed file is refused"

pack 1.0.0; reset; touch "$STATE/steal"
fails "Mac updates are broken" "$T/1.0.0" --first-release --publish
log_is "create"
passed "stops at once when latest changes"
