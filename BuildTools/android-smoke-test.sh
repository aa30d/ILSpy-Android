#!/usr/bin/env bash
# Runs an ILSpy APK on the connected emulator: it has to start, open an assembly that another
# application passes to it, and survive being sent to the background and brought back.
# Usage: android-smoke-test.sh <apk> <assembly> <output directory>
set -uo pipefail

apk=$1
assembly=$2
out=$3
package=net.icsharpcode.ilspy
name=$(basename "$assembly" .dll)
mkdir -p "$out"

capture() {
	adb exec-out screencap -p > "$out/$1.png"
	adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1
	adb pull /sdcard/ui.xml "$out/$1.xml" > /dev/null 2>&1
}

fail() {
	capture failure
	adb logcat -d > "$out/logcat.txt"
	echo "FAILED: $1"
	grep -E "FATAL|AndroidRuntime|DOTNET|monodroid|mono-rt|Unhandled|Exception|   at " "$out/logcat.txt" | cut -c1-300 | head -60
	exit 1
}

# wait_for <text> <seconds> <description>: until the accessibility tree contains the text.
wait_for() {
	local end=$((SECONDS + $2))
	while [ $SECONDS -lt $end ]; do
		adb shell pidof $package > /dev/null || fail "$3: the process ended"
		adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1
		[[ $(adb shell cat /sdcard/ui.xml 2> /dev/null) == *"$1"* ]] && return
		sleep 3
	done
	fail "$3: '$1' did not appear"
}

# tap <text>: on the first element whose text or description starts with it.
tap() {
	local at
	wait_for "$1" 30 "looking for '$1'"
	at=$(adb shell cat /sdcard/ui.xml | python3 -c '
import re, sys
import xml.etree.ElementTree as ET
for node in ET.fromstring(sys.stdin.read()).iter("node"):
    if any(node.get(a, "").replace("_", "").startswith(sys.argv[1]) for a in ("text", "content-desc")):
        left, top, right, bottom = map(int, re.findall(r"-?\d+", node.get("bounds")))
        print((left + right) // 2, (top + bottom) // 2)
        break
' "$1")
	[ -n "$at" ] || fail "'$1' cannot be tapped"
	adb shell input tap $at
	sleep 3
}

adb install -r "$apk" || fail "installation"
adb logcat -c
adb shell monkey -p $package -c android.intent.category.LAUNCHER 1 > /dev/null || fail "launch"
sleep 5
wait_for "Assemblies" 120 "startup"
capture started

adb push "$assembly" "/sdcard/Download/$name.dll" || fail "push"
adb shell content call --uri content://media --method scan_volume --arg external_primary > /dev/null
id=$(adb shell "content query --uri content://media/external/file --projection _id --where \"_display_name='$name.dll'\"" \
	| tr -d '\r' | sed -n 's/.*_id=\([0-9]*\).*/\1/p' | head -1)
[ -n "$id" ] || fail "the pushed assembly has no content URI"
adb shell am start -a android.intent.action.VIEW -d "content://media/external/file/$id" \
	-t application/octet-stream --grant-read-uri-permission -p $package || fail "file intent"
wait_for "$name" 60 "opening an assembly"
capture opened

adb shell input keyevent KEYCODE_HOME
sleep 3
adb shell monkey -p $package -c android.intent.category.LAUNCHER 1 > /dev/null
wait_for "$name" 60 "returning from the background"

# The tree is shown at first; a tap on the row leads to the decompiled code.
tap "$name"
sleep 10
capture code
adb shell input keyevent KEYCODE_BACK
sleep 2
tap "File"
capture menu
tap "Open from NuGet"
capture dialog
adb shell input keyevent KEYCODE_BACK
sleep 2
wait_for "$name" 30 "closing a dialog"

adb logcat -d > "$out/logcat.txt"
echo "PASSED"
