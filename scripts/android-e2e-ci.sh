#!/usr/bin/env bash
# Runs inside reactivecircus/android-emulator-runner (the emulator is booted): starts Appium on 127.0.0.1:4723, waits for
# it, then runs only the Android E2E test (MobileE2ETests) of tests/Bellatrix.Cli.E2E against it.
# Needs in the environment: BELLATRIX_E2E=1, BELLATRIX_E2E_MOBILE=1, BELLATRIX_E2E_EXE (the built bellatrix) and
# BELLATRIX_E2E_APK (absolute path to ApiDemos-debug.apk). Used by .github/workflows/android-e2e.yml.
set -euo pipefail

out="artifacts/android-e2e"
mkdir -p "$out" artifacts/test-results

adb devices
adb shell getprop ro.build.version.release

# A cold-booted emulator can show an "<app> isn't responding" dialog on top of everything. Give the system a moment, then tap
# "Wait" until no such dialog is left (best effort: it never fails the script). uiautomator dump works here because the
# uiautomator2 server is not running yet.
dismiss_anr_dialogs() {
  local xml bounds x1 y1 x2 y2
  for _ in 1 2 3 4 5 6; do
    adb shell uiautomator dump /sdcard/window.xml > /dev/null 2>&1 || return 0
    xml="$(adb shell cat /sdcard/window.xml 2>/dev/null || true)"
    bounds="$(printf '%s' "$xml" | grep -o 'resource-id="android:id/aerr_wait"[^>]*bounds="\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]"' | grep -o '\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]' | head -n 1 || true)"
    [ -z "$bounds" ] && return 0
    x1="$(echo "$bounds" | sed -E 's/\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\]/\1/')"
    y1="$(echo "$bounds" | sed -E 's/\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\]/\2/')"
    x2="$(echo "$bounds" | sed -E 's/\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\]/\3/')"
    y2="$(echo "$bounds" | sed -E 's/\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\]/\4/')"
    echo "Dismissing an application-not-responding dialog (Wait at $(( (x1 + x2) / 2 )),$(( (y1 + y2) / 2 )))"
    adb shell input tap "$(( (x1 + x2) / 2 ))" "$(( (y1 + y2) / 2 ))" || true
    sleep 5
  done
  return 0
}
sleep 20
dismiss_anr_dialogs

appium --address 127.0.0.1 --port 4723 --log-no-colors --log "$out/appium.log" &
appium_pid=$!
stop_appium() { kill "$appium_pid" 2>/dev/null || true; }
trap stop_appium EXIT

ready=0
for _ in $(seq 1 60); do
  if curl --silent --fail http://127.0.0.1:4723/status > "$out/appium-status.json"; then
    ready=1
    break
  fi
  sleep 2
done
if [ "$ready" -ne 1 ]; then
  echo "Appium did not answer /status within 120 s" >&2
  tail -n 50 "$out/appium.log" >&2 || true
  exit 1
fi
cat "$out/appium-status.json"; echo

set +e
dotnet test tests/Bellatrix.Cli.E2E --configuration Release --no-build \
  --filter "FullyQualifiedName~MobileE2ETests" \
  --logger "trx;LogFileName=android.trx" --results-directory artifacts/test-results
test_exit=$?
set -e

# What the device shows after the test (uploaded with the results), whatever the outcome.
adb exec-out screencap -p > "$out/screen.png" || true
adb shell dumpsys window 2>/dev/null | grep -E "mCurrentFocus|mFocusedApp" > "$out/focus.txt" || true
exit "$test_exit"
