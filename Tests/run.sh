#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
mono_dir=/Applications/Unity/Hub/Editor/2021.3.45f1/Unity.app/Contents/MonoBleedingEdge
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
"$mono_dir/bin/mono" "$mono_dir/lib/mono/4.5/csc.exe" /nologo /out:"$out/tests.exe" Assets/AnkleRecorder/Recording.cs Assets/AnkleRecorder/CsvRecords.cs Assets/AnkleRecorder/SamplingRateAnalyzer.cs Tests/RecordingTests.cs
"$mono_dir/bin/mono" "$out/tests.exe" "$out/fixtures"
python3 Tests/check_csv.py "$out/fixtures"
