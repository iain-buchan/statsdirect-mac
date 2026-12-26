#!/bin/bash
# forget-test-app.sh <test folder>: removes what the test copies of StatsDirect in a folder left in the user's Library: settings, web data, caches
# and application data. The test scripts call it as they end, before they remove the folder. A test copy has an identifier of its own that ends as
# its folder does, or in the 32 digits of Tests/run_beta_feedback.py. Any other identifier is left alone, the app's own above all.
folder="${1%/}"; ending="${folder##*.}"; library="$HOME/Library"
for plist in "$folder"/*.app/Contents/Info.plist; do
  [[ -f "$plist" ]] || continue
  id="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$plist" 2>/dev/null)"
  [[ ( "$ending" =~ ^[A-Za-z0-9]{6}$ && "$id" =~ ^com\.statsdirect\.(viewer\.)?[a-z]+\.$ending$ ) || "$id" =~ ^com\.statsdirect\.feedback\.[0-9a-f]{32}$ ]] || continue
  defaults delete "$id" >/dev/null 2>&1
  rm -rf "$library/Preferences/${id:?}.plist" "$library/Application Support/${id:?}" "$library/Caches/${id:?}" "$library/WebKit/${id:?}" \
    "$library/HTTPStorages/${id:?}" "$library/HTTPStorages/${id:?}.binarycookies" "$library/Saved Application State/${id:?}.savedState"
done
exit 0
