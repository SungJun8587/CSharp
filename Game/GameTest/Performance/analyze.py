"""Analyze 7E-4 cumulative client CSVs without assuming synchronized clocks."""
import argparse
import csv
import json
from pathlib import Path

FIELDS = ('elapsed_ms', 'zone_id', 'connected', 'move_attempts', 'rx_packets', 'rx_bytes')


def analyze(path):
    groups = {}
    with open(path, newline='', encoding='utf-8-sig') as stream:
        reader = csv.DictReader(stream)
        if tuple(reader.fieldnames or ()) != FIELDS:
            raise ValueError(f'{path}: unexpected header')
        for row in reader:
            if None in row:
                raise ValueError(f'{path}: extra columns')
            t, z, n, *counts = (int(row[k]) for k in FIELDS)
            if min(t, n, *counts) < 0 or z <= 0:
                raise ValueError(f'{path}: invalid counter')
            history = groups.setdefault(z, [])
            if history and (t <= history[-1][0] or any(a < b for a, b in zip(counts, history[-1][2:]))):
                raise ValueError(f'{path}: nonmonotonic sample for zone {z}')
            history.append((t, n, *counts))
    if not groups:
        raise ValueError(f'{path}: no samples')
    result = []
    for z, rows in sorted(groups.items()):
        t, n, moves, packets, size = rows[-1]
        if t <= 0:
            raise ValueError(f'{path}: zero duration')
        result.append(dict(zone_id=z, duration_ms=t, samples=len(rows), connected_min=min(r[1] for r in rows), connected_max=max(r[1] for r in rows), connected_final=n, move_attempts=moves, rx_packets=packets, rx_bytes=size, rx_packets_per_sec=packets*1000/t, rx_bytes_per_sec=size*1000/t))
    return dict(file=str(path), zones=result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('files', nargs='+', type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    try:
        paths = [p.resolve() for p in args.files]
        if len(set(paths)) != len(paths):
            raise ValueError('duplicate input files')
        workers = [analyze(p) for p in paths]
        report = dict(workers=workers, total_rx_packets=sum(z['rx_packets'] for w in workers for z in w['zones']), total_rx_bytes=sum(z['rx_bytes'] for w in workers for z in w['zones']), synchronized=False, note='Totals span independent worker windows; no aggregate concurrent throughput or pass verdict.')
        with args.output.open('x', encoding='utf-8') as stream:
            json.dump(report, stream, indent=2)
        print(args.output)
    except (OSError, ValueError, TypeError, KeyError) as exc:
        parser.exit(1, f'{exc}\n')


if __name__ == '__main__':
    main()
