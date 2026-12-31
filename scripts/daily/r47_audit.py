"""Audit the checked-out Activity47 policy without Unity or production data.

python -B scripts/daily/r47_audit.py --seeds 24 --minutes 30
python -B scripts/daily/r47_audit.py --trace E:/FuXuanLab/scratch/20270101-R47/CASE/r47-activity.jsonl

A replay requires one complete session with a line per Step, including idle
ticks. First row: seed, optional candidates and initial. Every row: seq, input,
receipt, choice, state, end. Additional applied fields are not motor evidence.
"""
import argparse
from collections import Counter
from datetime import datetime
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
SOUL = HERE.parents[1] / "code/desktop_unity/Assets/Scripts/Soul"
SCRATCH = Path("E:/FuXuanLab/scratch/20270101-R47")
AUDIT = SCRATCH / "audit"
DEFAULT = ("quiet", "rest", "observe", "move", "starlight", "stretch", "cover", "support")
TOLERANCE = 2e-5
FIELDS = {
    "input": "Now Epoch Target Allowed Revoked Stable HandsFree CanMove CanCreate CanObserve Flow Walking PostureBlocked "
             "Curiosity RestDrive Absorption Load Salience SpaceNeed",
    "receipt": "Ticket Progress Recovery Information Relief Finished Failed",
    "choice": "Id Reason Ticket Target Score Progress Engagement Active Started Resumed Authoritative",
    "state": "Energy Sleepiness Stiffness Interest Engagement Fatigue",
    "end": "Id Reason Ticket Target Progress Recovery Information Relief",
}
FLAGS = set("Allowed Revoked Stable HandsFree CanMove CanCreate CanObserve Flow Walking PostureBlocked Finished Failed "
            "Active Started Resumed Authoritative".split())


def isolated(path):
    path = Path(path).absolute()
    if not path.is_relative_to(SCRATCH) or path.resolve(strict=True) != path:
        raise ValueError("Only local R47 scratch evidence is admitted")
    return path


def compiler():
    for root in ("ProgramFiles", "ProgramFiles(x86)"):
        vs = Path(os.environ[root]) / "Microsoft Visual Studio/2022"
        for exe in sorted(vs.glob("*/MSBuild/Current/Bin/Roslyn/csc.exe")):
            if exe.is_file():
                return exe
    raise FileNotFoundError("VS 2022 Roslyn csc.exe is required")


def fingerprint(source):
    return dict(sha256=sha256(source.read_bytes()).hexdigest(),
                modified=datetime.fromtimestamp(source.stat().st_mtime).isoformat(timespec="seconds"))


def keys(row):
    if not isinstance(row, dict):
        raise ValueError("Expected a record")
    fields = {k.lower(): v for k, v in row.items()}
    if len(fields) != len(row):
        raise ValueError("Ambiguous field casing")
    return fields


def number(value, field):
    if type(value) is not int or not -(1 << 63) <= value < (1 << 63):
        raise ValueError(f"Expected a signed integer for {field}")
    return value


def extract(row, kind):
    """Require every contract field. Never let C# defaults repair a missing measurement."""
    source = keys(row)
    fields = {}
    for name in FIELDS[kind].split():
        v = source[name.lower()]
        if name in ("Id", "Reason"):
            if v is None:
                v = ""
            if not isinstance(v, str) or len(v) > 80:
                raise ValueError(f"Invalid {kind}.{name}")
        elif name in FLAGS:
            if type(v) is not bool:
                raise ValueError(f"Expected a Boolean for {kind}.{name}")
        elif name in ("Epoch", "Target", "Ticket"):
            number(v, name)
        elif type(v) not in (int, float) or not math.isfinite(v):
            raise ValueError(f"Invalid number for {kind}.{name}")
        fields[name] = v
    return fields


def replay(exe, lines):
    """Send only exogenous inputs and previous measurements to the fresh policy."""
    discrepancies, actual_ends, first_samples = Counter(), Counter(), []
    starts, resumes, transitions, repeats, ticks = Counter(), Counter(), Counter(), Counter(), Counter()
    first_active = last_active = first_time = None
    last_ticket = elapsed = 0
    previous_seq = previous_time = seed = candidates = spaced = None
    rows = 0
    with subprocess.Popen([exe, "replay"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          text=True, encoding="utf-8") as proc:
        try:
            for index, line in enumerate(lines):
                if len(line) > 65536:
                    raise ValueError("Oversize Step record")
                row = keys(json.loads(line))
                seq = number(row["seq"], "seq")
                if (index == 0 and seq not in (0, 1)) or (index and seq != previous_seq + 1):
                    raise ValueError(f"Missing, repeated or reordered Step at row {index+1}")
                previous_seq = seq
                current = extract(row["input"], "input")
                workshop = keys(row["input"])
                if not index:
                    tracked = "workshopid" in workshop
                if ("workshopid" in workshop) != tracked:
                    raise ValueError("Inconsistent workshop identity contract")
                if tracked:
                    current["WorkshopId"] = number(workshop["workshopid"], "WorkshopId")
                    if current["WorkshopId"] < 0:
                        raise ValueError("Negative workshop identity")
                if previous_time is not None and current["Now"] < previous_time:
                    raise ValueError(f"Non-monotonic clock at row {index+1}")
                previous_time = current["Now"]
                if first_time is None:
                    first_time = previous_time
                elapsed = previous_time - first_time
                packet = dict(Input=current, Receipt=extract(row["receipt"], "receipt"))
                if not index:
                    seed = number(row["seed"], "seed")
                    candidates = row.get("candidates", list(DEFAULT))
                    if not -(1 << 31) <= seed < (1 << 31) or not isinstance(candidates, list) or any(
                            c not in DEFAULT for c in candidates) or len(set(candidates)) != len(candidates):
                        raise ValueError("Invalid seed or unknown or duplicate activity")
                    spaced = row.get("spaced", False)
                    if type(spaced) is not bool:
                        raise ValueError("Expected a pacing flag")
                    packet.update(Seed=seed, Candidates=candidates, Spaced=spaced)
                    if row.get("initial") is not None:
                        packet["Initial"] = extract(row["initial"], "state")
                elif (row.get("seed", seed) != seed or row.get("candidates", candidates) != candidates or
                      row.get("spaced", False) is not spaced):
                    raise ValueError("Trace mixes policies, sessions or candidate banks")
                proc.stdin.write(json.dumps(packet, allow_nan=False) + "\n")
                proc.stdin.flush()
                decision = json.loads(proc.stdout.readline())
                for section in ("choice", "state", "end"):
                    expected = extract(row[section], section)
                    actual = extract(decision[section], section)
                    if section == "end" and actual["Ticket"]:
                        actual_ends[f"{actual['Id']}->{actual['Reason']}"] += 1
                    if section == "choice":
                        active = actual["Id"] if actual["Active"] else "(none)"
                        ticks[active] += 1
                        if actual["Active"] and actual["Ticket"] != last_ticket:
                            if actual["Resumed"]:
                                resumes[active] += 1
                            else:
                                starts[active] += 1
                            if last_active is not None:
                                transitions[f"{last_active}->{active}"] += 1
                                if active == last_active and not actual["Resumed"]:
                                    repeats[active] += 1
                            first_active = first_active or active
                            last_active = active
                        last_ticket = actual["Ticket"]
                    for name, value in expected.items():
                        other = actual[name]
                        if type(value) is float or type(other) is float:
                            matches = abs(value-other) <= TOLERANCE
                        else:
                            matches = value == other
                        if not matches:
                            field = f"{section}.{name}"
                            discrepancies[field] += 1
                            if len(first_samples) < 10:
                                first_samples.append(dict(seq=seq, field=field))
                rows += 1
        finally:
            proc.stdin.close()
    if proc.returncode or not rows:
        raise ValueError("Replay failed or trace was empty")
    return dict(rows=rows, seed=seed, candidates=candidates, discrepancies=discrepancies,
                firstDifferences=first_samples, replayedEnds=actual_ends, absoluteTolerance=TOLERANCE,
                elapsedSeconds=elapsed, firstActive=first_active, starts=starts, resumes=resumes,
                transitions=transitions, repeated=repeats, ticks=ticks)


def self_check(exe):
    # This checks the transport and detector only. It cannot validate a Player.
    lines = subprocess.check_output([exe, "fixture"], text=True).splitlines()
    result = replay(exe, lines)
    if result["discrepancies"]:
        raise ValueError(f"Round-trip drift: {result['firstDifferences']}")
    changed = json.loads(lines[9])
    changed["choice"]["Ticket"] += 47
    lines[9] = json.dumps(changed)
    if replay(exe, lines)["discrepancies"] != {"choice.Ticket": 1}:
        raise ValueError("Did not isolate a corrupted recorded choice")
    try:
        replay(exe, lines[:1]+lines[2:3])
    except ValueError as error:
        if "reordered Step" not in str(error):
            raise
    else:
        raise ValueError("Did not reject a missing record")
    return dict(roundTripRows=len(lines), badTicketDetected=True, gapDetected=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trace", type=Path, help="One isolated JSONL session to replay instead of synthetic cases")
    parser.add_argument("--seeds", type=int, default=24)
    parser.add_argument("--minutes", type=int, default=30, help="Duration per seed per offline condition")
    parser.add_argument("--spaced", action="store_true", help="Use planner.spaced47 for long-run simulations")
    args = parser.parse_args()
    if args.trace and args.spaced:
        parser.error("Replay reads its pace from the recording")
    if not 1 <= args.seeds <= 256 or not 1 <= args.minutes <= 240:
        parser.error("Expected 1..256 seeds and 1..240 minutes")
    if not isolated(SCRATCH / "MANIFEST.json").is_file() or not isolated(AUDIT).is_dir():
        parser.error("R47 scratch manifest and audit directory required")
    os.environ.update(TEMP=str(AUDIT), TMP=str(AUDIT))
    sources = sorted(SOUL.glob("Activity47*.cs")) + [HERE / "r47_audit.cs"]
    before = {p.name: fingerprint(p) for p in sources}
    with tempfile.TemporaryDirectory(dir=AUDIT, prefix="offline-") as build:
        exe = Path(build) / "Audit.exe"
        subprocess.run([compiler(), "/nologo", "/langversion:latest", "/optimize+", "/target:exe",
                        "/r:System.Web.Extensions.dll", f"/out:{exe}", *sources], check=True)
        if before != {p.name: fingerprint(p) for p in sources}:
            raise ValueError("Source changed during compilation")
        report = dict(evidence="offline C# Activity47, no renderer or Player", sources=before)
        if args.trace:
            trace = isolated(args.trace)
            if trace.suffix.lower() != ".jsonl" or not trace.is_file():
                parser.error("Expected an isolated Step trace, JSONL format")
            with trace.open(encoding="utf-8-sig") as lines:
                result = replay(exe, lines)
            report["replay"] = result
            passed = not result["discrepancies"]
        else:
            report["transportOnly"] = self_check(exe)
            report["conditions"] = {
                "steady": "Constant inputs, 20 s hypothetical rest completion",
                "varying": "Periodic targets and blocks, 20 s hypothetical rest completion",
                "steadyCapacity": "Constant, ideal unloaded rest capacity based on Skill47",
                "irregularCapacity": "Uneven targets, flow, blocks, ideal unloaded rest capacity",
                "noStarlightInformation": "Same as steadyCapacity, no information receipt for starlight",
                "scope": "First and transitions count active tickets including resumes, bridging inactive gaps. "
                         "Repeats exclude resumption. Finished is a motor receipt, not proof of benefit.",
            }
            run = subprocess.run([exe, str(args.seeds), str(args.minutes), "spaced" if args.spaced else "base"], stdout=subprocess.PIPE, text=True)
            if run.returncode not in (0, 1):
                run.check_returncode()
            report["syntheticInputsAndReceipts"] = json.loads(run.stdout)
            passed = run.returncode == 0
        report["passed"] = passed
        print(json.dumps(report, ensure_ascii=True, indent=2))
        return int(not passed)


if __name__ == "__main__":
    raise SystemExit(main())
