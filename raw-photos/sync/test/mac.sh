#!/bin/bash
# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
#
# On a GitHub runner, with the app built into ../out: an old version under another name updates
# itself and copies the photos of a stand-in phone. Leaves pictures of the window in ../shots.
set -euo pipefail
[ -n "${CI:-}" ] || { echo "this changes your own Raw Photos Sync settings; it is for CI"; exit 1; }
cd "$(dirname "$0")"
version=$(cat ../VERSION)
work=$(mktemp -d); shots=$PWD/../shots; mkdir -p "$work/phone" "$work/photos" "$shots"
settings="$HOME/Library/Application Support/Raw Photos Sync"; mkdir -p "$settings"
fail() { echo "FAILED: $1"; screencapture -x "$shots/failed.png" || true; ls -la "$work/photos"; exit 1; }
wait_for() { local end=$((SECONDS + 60)); while [ $SECONDS -lt $end ]; do if eval "$2"; then return 0; fi; sleep 1; done; fail "$1"; }

for i in 1 2 3; do head -c 5000000 /dev/urandom > "$work/phone/WP_${i}_Raw.dng"; done
dotnet run --project ../../core/test -- serve "$work/phone" 8096 & python3 release.py "$version" ../out/RawPhotosSync-Mac.zip &
trap 'kill $(jobs -p) || true' EXIT
VERSION=0.0.1 RELEASES=http://127.0.0.1:9000/releases OUT="$work" ../mac/build.sh
ditto -x -k "$work/RawPhotosSync-Mac.zip" "$work/photos"
app="$work/photos/My photos.app"; mv "$work/photos/Raw Photos Sync.app" "$app"
wait_for "the stand-in phone" "curl -s http://127.0.0.1:8096/ -o /dev/null"
wait_for "the stand-in release" "curl -s http://127.0.0.1:9000/releases -o /dev/null"
token=$(curl -si -d 123456 http://127.0.0.1:8096/api/pair | tr -d '\r' | sed -n 's/.*raws=\([^;]*\).*/\1/p')
printf '{"address":"127.0.0.1:8096","token":"%s"}' "$token" > "$settings/settings.json"

open "$app"
wait_for "the update" '[ "$(plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist" 2>/dev/null)" = "$version" ]'
wait_for "the photos" '[ "$(ls "$work"/photos/*.dng 2>/dev/null | wc -l)" -eq 3 ]'
wait_for "removing the old version" '[ ! -e "$app.old" ]'
for i in 1 2 3; do cmp "$work/phone/WP_${i}_Raw.dng" "$work/photos/WP_${i}_Raw.dng"; done
codesign --verify --deep --strict "$app"
sleep 2; screencapture -x "$shots/mac-done.png"
[ "$(pgrep -f 'My photos.app/Contents/MacOS/sync-core' | wc -l)" -eq 1 ] || fail "one core should be running"

ui() { osascript - "$@" <<'END'
on run {kind, wanted}
  tell application "System Events" to tell (first process whose bundle identifier is "io.github.younes-mirzaie.rawphotossync")
    if kind is "settings" then
      set frontmost to true
      keystroke "," using command down
      return
    end if
    set seen to ""
    set passed to false
    repeat with w in windows
      set seen to seen & " window " & name of w & ":"
      set everything to entire contents of w
      repeat with i from 1 to count of everything
        try
          set e to item i of everything
          set called to ((name of e) as text) & "/" & ((description of e) as text)
          set seen to seen & " " & (role of e) & " " & called & ","
          -- System Events can't read the names of SwiftUI's buttons, so they are found by the text before them
          if kind is "button after" then
            if passed and role of e is "AXButton" then
              click e
              return
            end if
            if called starts with wanted then set passed to true
          else if role of e is kind and (called starts with wanted or called contains "/" & wanted) then
            click e
            return
          end if
        on error problem
          set seen to seen & " (" & problem & ")"
        end try
      end repeat
    end repeat
    error "no " & kind & " " & wanted & " in" & seen
  end tell
end run
END
}
setting() { plutil -extract "$1" raw "$settings/settings.json" 2>/dev/null; }
ui settings "" || fail "opening the settings"
wait_for "the update switch" 'ui AXCheckBox ""'
wait_for "keeping the update setting" '[ "$(setting noUpdates)" = true ]'
screencapture -x "$shots/mac-settings.png"
wait_for "the unlink button" 'ui "button after" "Linked phone"'
sleep 1; screencapture -x "$shots/mac-unlink.png"
wait_for "the unlink question" 'ui AXButton "Unlink phone"'
wait_for "unlinking" '[ -z "$(setting token)" ]'
[ "$(setting noUpdates)" = true ] || fail "unlinking lost the update setting"
osascript -e 'quit app id "io.github.younes-mirzaie.rawphotossync"'
wait_for "the core to end with the window" '! pgrep -f "My photos.app/Contents/MacOS/sync-core" >/dev/null'

rm "$settings/settings.json"
open "$app"; sleep 15; screencapture -x "$shots/mac-qr.png"
osascript -e 'quit app id "io.github.younes-mirzaie.rawphotossync"'; sleep 2
mkdir -p "$HOME/Applications"; ditto "$app" "$HOME/Applications/Raw Photos Sync.app"
open -n "$HOME/Applications/Raw Photos Sync.app"; sleep 6; screencapture -x "$shots/mac-folder.png"
pgrep -f "$HOME/Applications/Raw Photos Sync.app/Contents/MacOS/sync-core" >/dev/null || fail "the app among the apps isn't running"
[ -z "$(ls "$HOME/Applications" | grep -i dng)" ] || fail "photos among the apps"
echo OK
