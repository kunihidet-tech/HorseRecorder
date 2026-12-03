#!/usr/bin/env python3
"""Report receiver timing. Nearest arrival differences do not measure sensor clock synchronization."""
import argparse, bisect, csv, json, statistics
from pathlib import Path

def analyze(path):
    groups = {'left': [], 'right': []}
    with path.open(encoding='utf-8-sig', newline='') as f:
        for row in csv.DictReader(f):
            groups[row['side']].append((float(row['receive_elapsed_s']), int(row['sensor_timestamp'])))
    report = {}
    for side, rows in groups.items():
        times = [r[0] for r in rows]
        intervals = [b-a for a,b in zip(times,times[1:])]
        positive = [x for x in intervals if x > 0]
        median = statistics.median(positive) if positive else 0
        report[side] = dict(samples=len(rows), duration_s=times[-1]-times[0] if times else 0,
            mean_hz=(len(rows)-1)/(times[-1]-times[0]) if len(rows)>1 and times[-1]>times[0] else None,
            interval_mean_ms=statistics.mean(intervals)*1000 if intervals else None,
            interval_std_ms=statistics.pstdev(intervals)*1000 if intervals else None,
            interval_max_ms=max(intervals)*1000 if intervals else None,
            suspected_arrival_gaps=sum(x>2.5*median for x in intervals) if median else 0,
            nonincreasing_receive_times=sum(x<=0 for x in intervals),
            nonincreasing_sensor_timestamps=sum(b[1]<=a[1] for a,b in zip(rows,rows[1:])))
    right=sorted(r[0] for r in groups['right']); offsets=[]
    for t,_ in groups['left']:
        pos=bisect.bisect_left(right,t)
        candidates=right[max(0,pos-1):pos+1]
        if candidates: offsets.append(min(abs(x-t) for x in candidates)*1000)
    report['nearest_opposite_arrival_ms'] = dict(median=statistics.median(offsets), maximum=max(offsets)) if offsets else None
    report['limitations'] = 'Arrival differences are not clock synchronization accuracy. Gaps are heuristic; no sequence number or confirmed timestamp unit is available.'
    return report

if __name__=='__main__':
    parser=argparse.ArgumentParser(); parser.add_argument('csv',type=Path); args=parser.parse_args()
    print(json.dumps(analyze(args.csv),ensure_ascii=False,indent=2))
