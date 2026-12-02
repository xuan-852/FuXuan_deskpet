"""Compare two ONNX rollout audits on identical held-out histories and seeds."""
import argparse
import json
from math import isfinite
from pathlib import Path
from statistics import median


METRICS = {
    'idle': ('distant_upper_body_repeat_fraction', 'peak_displacement_m'),
    'slow_walk': ('speed_mae_mps', 'peak_heading_error_deg'),
    'start_turn_stop': ('peak_heading_error_deg', 'tail_speed_mps'),
}
SUPPLEMENTAL_METRICS = {
    'left_turn_recovery': ('peak_heading_error_deg', 'tail_speed_mps'),
    'right_turn_recovery': ('peak_heading_error_deg', 'tail_speed_mps'),
    'recorded_stop': ('tail_speed_mps',),
}


def index_cases(report, scenario):
    rows = report[scenario]
    cases = {(row['history_offset'], row['seed']): row for row in rows}
    if not cases or len(cases) != len(rows):
        raise ValueError(f'{scenario}: empty audit or repeated history/seed pair')
    return cases


def compare(baseline, candidate):
    result = {}
    scenarios = dict(METRICS)
    scenarios.update({name: metrics for name, metrics in SUPPLEMENTAL_METRICS.items()
                      if name in baseline or name in candidate})
    for scenario, metrics in scenarios.items():
        if scenario not in baseline or scenario not in candidate:
            raise ValueError(f'{scenario}: scenario must appear in both audits')
        old = index_cases(baseline, scenario)
        new = index_cases(candidate, scenario)
        if old.keys() != new.keys():
            raise ValueError(f'{scenario}: audits must use identical histories and seeds')
        result[scenario] = {'paired_cases': len(old)}
        for metric in metrics:
            before = [old[key][metric] for key in old]
            after = [new[key][metric] for key in old]
            if not all(isfinite(value) for value in before + after):
                raise ValueError(f'{scenario}/{metric}: non-finite value in audit')
            result[scenario][metric] = {
                'baseline_median': median(before), 'candidate_median': median(after),
                'baseline_worst': max(before), 'candidate_worst': max(after),
                'improved_cases': sum(b > a for b, a in zip(before, after)),
            }
        before_gates = baseline.get('gated_repetition', {}).get(scenario)
        after_gates = candidate.get('gated_repetition', {}).get(scenario)
        if before_gates is not None and after_gates is not None:
            if before_gates['limits'] != after_gates['limits']:
                raise ValueError(f'{scenario}: repetition gates must match')
            result[scenario]['gated_repetition'] = {'baseline': before_gates, 'candidate': after_gates}
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('baseline', type=Path)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    result = compare(json.loads(args.baseline.read_text(encoding='utf-8')),
                     json.loads(args.candidate.read_text(encoding='utf-8')))
    report = json.dumps(result, indent=2)
    args.output.write_text(report + '\n', encoding='utf-8')
    print(report)
