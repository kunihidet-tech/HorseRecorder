#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
unity_editor=${UNITY_EDITOR_PATH:-/Applications/Unity/Hub/Editor/6000.0.23f1/Unity.app/Contents/MacOS/Unity}
check_script=Assets/AnkleRecorder/Editor/RecorderUiChecks.cs
if [ -e "$check_script" ] || [ -e "$check_script.meta" ]; then
    echo "Temporary UI check script already exists: $check_script" >&2
    exit 1
fi
trap 'rm -f "$check_script" "$check_script.meta"' EXIT HUP INT TERM
cp Tests/RecorderUiChecks.cs "$check_script"
mkdir -p Builds/UIPreview
"$unity_editor" -batchmode -projectPath "$PWD" -executeMethod RecorderUiChecks.Run -logFile "$PWD/Builds/UIPreview/unity.log"
