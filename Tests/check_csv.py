#!/usr/bin/env python3
"""Validate emitted fixtures with Python's standard CSV/JSON parsers, independently of C#."""
import csv
import json
import re
import struct
import sys
from datetime import datetime
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Tools'))
from analyze import analyze


def read(path):
    with path.open(encoding='utf-8-sig', newline='') as stream:
        records = list(csv.reader(stream, strict=True))
    header, rows = records[0], records[1:]
    assert len(header) == len(set(header)), 'duplicate columns'
    assert all(len(row) == len(header) for row in rows), f'column count: {path}'
    return header, [dict(zip(header, row)) for row in rows]


def validate(root):
    configs = []
    for name in ('mixed', 'no_markers', 'markers_only', 'empty', 'optional_marker'):
        path = root / f'{name}.csv'
        header, rows = read(path)
        assert rows[0]['Record_Type'] == 'META'
        assert sum(r['Record_Type'] == 'META' for r in rows) == 1
        assert sum(bool(r['Session_Config_JSON']) for r in rows) == 1
        assert all(any(r[column] != '' for r in rows) for column in header), f'all-empty column: {name}'
        config = json.loads(rows[0]['Session_Config_JSON'])
        configs.append(config)
        assert config['CSV_Format_Version'] == '2.0'
        assert config['SDK_Angular_Velocity_Acquired'] is False
        assert config['Clock']['Frequency_Hz'] > 0 and isinstance(config['Clock']['Origin_Ticks'], int)
        stamp = config['Session_Start_ISO8601']
        assert re.fullmatch(r'\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{7}[+-]\d{2}:\d{2}', stamp)
        # Python 3.9 accepts microseconds, while .NET's O format retains 100 ns digits.
        assert datetime.fromisoformat(stamp[:19] + stamp[-6:]).tzinfo is not None
        assert config['Save_Label'] in ('常歩', '速歩', '駈歩', '混合', 'ボツ')
        for removed in ('Sensor_Sequence', 'Sensor_Timestamp_s', 'Sample_Index', 'Session_ID', 'Sensor_ID',
                        'Display_Name', 'Limb', 'Mount_Detail', 'Session_Start_ISO8601', 'Receive_Monotonic_Ticks',
                        'Acc_Resultant', 'Gyro_X', 'Gyro_Y', 'Gyro_Z', 'Gyro_Resultant',
                        'Angular_Velocity_Source', 'Angular_Velocity_Frame'):
            assert removed not in header, removed
        assert not any('Estimated_Angular_Velocity' in column for column in header)
        assert [int(r['Row_Index']) for r in rows] == list(range(len(rows)))
    assert len({c['Session_ID'] for c in configs}) == len(configs), 'session isolation'

    header, rows = read(root / 'mixed.csv')
    assert len(header) == 16
    config = configs[0]
    assert config['Save_Label'] == 'ボツ'
    assert config['Measurement']['validFalse'] is False
    assert config['Measurement']['notes'] == '日本語, "引用"\n改行'
    mapping = config['Measurement']['sensorAssignments'][0]
    assert mapping['sensorNumber'] == '3047A' and mapping['mountPosition'] == '未使用'
    samples = [r for r in rows if r['Record_Type'] == 'SAMPLE']
    markers = [r for r in rows if r['Record_Type'] == 'MARKER']
    assert len(samples) == 2 and all(s['Sensor_Number'] == '3047A' for s in samples)
    assert [int(s['Sensor_Timestamp_Raw']) for s in samples] == [2**63-1-17, -2**63+39]
    for name, value in dict(Acc_X=2**-149, Acc_Y=-123.12345, Qy=.123456789, Qw=.987654321).items():
        assert struct.pack('f', float(samples[0][name])) == struct.pack('f', value), name
    assert samples[0]['Acc_Z'] == samples[0]['Qx'] == '0'
    assert [(m['Marker_ID'], m['Marker_Side'], m['Receive_Timestamp_s']) for m in markers] == [
        ('1', '左前', '2.5'), ('2', '右前', '0')]
    assert all(m['Marker_Source'] == 'hoof_contact_manual_observer' for m in markers)
    assert all(m[c] == '' for m in markers for c in ('Sensor_Number', 'Sensor_Timestamp_Raw', 'Acc_X', 'Qw'))
    # Export changes only META; all other cell strings and their input order are untouched.
    _, temporary = read(root / 'mixed.tmp.csv')
    assert temporary[1:] == rows[1:]
    assert json.loads(temporary[0]['Session_Config_JSON'])['Save_Label'] is None

    no_header, no_rows = read(root / 'no_markers.csv')
    assert len(no_header) == 13 and not any(c.startswith('Marker_') for c in no_header)
    assert no_rows[1]['Sensor_Number'] == '2F0C9' and no_rows[1]['Receive_Timestamp_s'] == '0'
    assert read(root / 'empty.csv')[0] == ['Record_Type', 'Row_Index', 'Session_Config_JSON']
    assert 'Marker_ID' in read(root / 'optional_marker.csv')[0]
    assert 'Marker_Side' not in read(root / 'optional_marker.csv')[0]

    report = analyze(root / 'mixed.csv')
    assert report['3047A']['samples'] == 2
    assert report['3047A']['sensor']['mountPosition'] == '未使用'
    # Reordered columns still load, including both legacy forms and compact v2.
    shuffled = root / 'reordered.csv'
    with shuffled.open('w', encoding='utf-8-sig', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=list(reversed(header)))
        writer.writeheader()
        writer.writerows(rows)
    assert analyze(shuffled) == report
    for fields, data in [
        (['Limb', 'Receive_Timestamp_s', 'Sensor_Timestamp_Raw'], [['左前', '0', '9007199254740993'], ['左前', '.01', '9007199254740994']]),
        (['side', 'receive_elapsed_s', 'sensor_timestamp'], [['left', '0', '1'], ['left', '.01', '2']]),
    ]:
        legacy = root / 'legacy.csv'
        with legacy.open('w', encoding='utf-8-sig', newline='') as stream:
            csv.writer(stream).writerows([fields] + data)
        result = analyze(legacy)[data[0][0]]
        assert result['samples'] == 2 and result['mean_hz'] == 100
    print('PASS: Python csv/json, one META, empty-column removal, precision, markers, unused sensor, column-name reader and legacy compatibility')


if __name__ == '__main__':
    validate(Path(sys.argv[1]))
