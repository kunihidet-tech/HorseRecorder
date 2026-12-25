#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
mono_dir=/Applications/Unity/Hub/Editor/2021.3.45f1/Unity.app/Contents/MonoBleedingEdge
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
mkdir -p Builds/CsvValidation
metadata=Tests/Fixtures/measurement-settings.json
"$mono_dir/bin/mono" "$mono_dir/lib/mono/4.5/csc.exe" /nologo /out:"$out/compact.exe" Assets/AnkleRecorder/Recording.cs Assets/AnkleRecorder/CsvRecords.cs Tests/CsvBenchmark.cs
"$mono_dir/bin/mono" "$out/compact.exe" Builds/CsvValidation/after.csv "$metadata"
# Optional: supply a copy of Recording.cs from before the compact-format change.
if [ "$#" -gt 0 ]; then
    "$mono_dir/bin/mono" "$mono_dir/lib/mono/4.5/csc.exe" /nologo /out:"$out/before.exe" "$1" Assets/AnkleRecorder/CsvRecords.cs Tests/CsvBenchmark.cs
    "$mono_dir/bin/mono" "$out/before.exe" Builds/CsvValidation/before.csv "$metadata"
    python3 Tests/compare_csv.py Builds/CsvValidation/before.csv Builds/CsvValidation/after.csv --report Builds/CsvValidation/report.json
fi
