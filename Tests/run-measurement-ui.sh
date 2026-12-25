#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
check_script=Assets/AnkleRecorder/Editor/MeasurementUiChecks.cs
if [ -e "$check_script" ]; then exit 1; fi
trap 'rm -f "$check_script" "$check_script.meta"' EXIT HUP INT TERM
cp Tests/MeasurementUiChecks.cs "$check_script"
mkdir -p Builds/UIPreview
"${UNITY_EDITOR_PATH:-/Applications/Unity/Hub/Editor/6000.0.23f1/Unity.app/Contents/MacOS/Unity}" -batchmode -projectPath "$PWD" -executeMethod MeasurementUiChecks.Run -logFile "$PWD/Builds/UIPreview/measurement.log"
