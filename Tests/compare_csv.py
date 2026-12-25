#!/usr/bin/env python3
"""Compare legacy/compact outputs from the exact same deterministic input sequence."""
import argparse
from collections import Counter
import csv
import json
from pathlib import Path


def read(path):
    with path.open(encoding='utf-8-sig', newline='') as stream:
        reader = csv.DictReader(stream)
        header = reader.fieldnames
        rows = list(reader)
    assert all(None not in row and None not in row.values() for row in rows), 'column mismatch'
    return header, rows


def compare(before, after):
    before_header, old = read(before)
    after_header, new = read(after)
    meta, new = new[0], new[1:]
    assert meta['Record_Type'] == 'META'
    config = json.loads(meta['Session_Config_JSON'])
    assert config['Save_Label'] == '速歩' and config['SDK_Angular_Velocity_Acquired'] is False
    assert len(old) == len(new) == 5590
    fields = ['Record_Type', 'Row_Index', 'Sensor_Number', 'Sensor_Timestamp_Raw', 'Receive_Timestamp_s',
              'Acc_X', 'Acc_Y', 'Acc_Z', 'Qx', 'Qy', 'Qz', 'Qw', 'Marker_ID', 'Marker_Side', 'Marker_Source']
    for index, (a, b) in enumerate(zip(old, new)):
        assert {k: a[k] for k in fields} == {k: b[k] for k in fields}, f'row {index+1} changed'
        assert not b['Session_Config_JSON']
    assert config['Measurement'] == json.loads(old[0]['Session_Config_JSON']), 'settings changed'
    assert Counter(r['Record_Type'] for r in new) == {'SAMPLE': 5582, 'MARKER': 8}
    assert Counter(r['Marker_Side'] for r in new if r['Record_Type'] == 'MARKER') == {'左前': 4, '右前': 4}
    sensors = Counter(r['Sensor_Number'] for r in new if r['Record_Type'] == 'SAMPLE')
    assert len(sensors) == 6 and sensors['3047A'] > 0 and sensors['2F0C9'] > 0
    samples = [r for r in new if r['Record_Type'] == 'SAMPLE']
    sample_times = {r['Receive_Timestamp_s'] for r in samples}
    assert samples[-1]['Receive_Timestamp_s'] == '9.2'
    assert int(samples[0]['Sensor_Timestamp_Raw']) == 9007199254740993
    assert all(r['Receive_Timestamp_s'] not in sample_times for r in new if r['Record_Type'] == 'MARKER')
    return dict(condition='synthetic identical input; 9.2 s; 5582 samples; 8 markers',
                before_bytes=before.stat().st_size, after_bytes=after.stat().st_size,
                reduction_percent=round((1-after.stat().st_size/before.stat().st_size)*100, 2),
                before_columns=len(before_header), after_columns=len(after_header),
                samples=5582, markers=8, samples_per_sensor=dict(sensors),
                preserved='all 15 shared data columns match exactly as strings, in the same order')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('before', type=Path)
    parser.add_argument('after', type=Path)
    parser.add_argument('--report', type=Path)
    args = parser.parse_args()
    result = json.dumps(compare(args.before, args.after), ensure_ascii=False, indent=2)
    print(result)
    if args.report:
        args.report.write_text(result+'\n', encoding='utf-8')
