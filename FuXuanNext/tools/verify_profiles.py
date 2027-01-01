"""Black-box replay checks. Takes a compiled CLI path, writes only a JSON report to stdout."""
from hashlib import sha256
from pathlib import Path
import json
import subprocess
import sys

PROFILES = Path(__file__).resolve().parents[1] / "Profiles"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def main(cli):
    def run(name, *options):
        completed = subprocess.run(
            ["dotnet", str(cli), str(PROFILES / (name + ".yaml")), *options],
            stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=20, check=False,
        )
        require(completed.returncode == 0, completed.stderr.decode("utf-8", errors="replace"))
        return [json.loads(line) for line in completed.stdout.splitlines()]

    def digest(frames):
        data = json.dumps(frames, sort_keys=True, separators=(",", ":")).encode()
        return sha256(data).hexdigest()

    def inspect(name):
        graph, = run(name, "--inspect")
        require(graph["State"] == "compiled" and graph["NextTick"] == 0, "Inspection started a component")
        return graph

    def replay(name):
        frames = run(name, "--ticks", "24", "--trace")
        stats = frames.pop()
        require(stats["NextTick"] == 24 and stats["State"] == "stopped", "Wrong final state")
        require([f["Tick"] for f in frames] == list(range(24)), "Invalid tick sequence")
        require([n["Spec"]["Name"] for n in stats["Order"]] == ["sensor", "policy", "display"], "Bad order")
        require([n["Spec"] for n in stats["Order"]] == [n["Spec"] for n in inspect(name)["Order"]], "Profile changed")
        positions = [p["Value"]["Position"] for f in frames for p in f["Publications"] if p["Port"] == "display.actual"]
        require(len(positions) == 24, "Missing presented samples")
        return {"sha256": digest(frames), "positions": positions, "graph": stats}

    report = {name: replay(name) for name in ["base", "direct", "outage"]}
    base = report["base"]
    require(replay("base") == base, "Separate process is not deterministic")
    paced = run("base", "--paced", "--trace", "--ticks", "24")
    require(digest(paced[:-1]) == base["sha256"] and paced[-1] == base["graph"], "Pacing changed replay")
    require(base["positions"][:4] == [1, 1, 2, 2], "Incorrect feedback behavior")
    require(report["direct"]["positions"][:4] == [2, 4, 6, 8], "Policy replacement failed")
    outage = report["outage"]
    sensor, policy, display = outage["graph"]["Order"]
    require(sensor["Outputs"][0]["Rejected"] == 1, "Late sample accepted")
    require(policy["Skipped"] == 6 and display["Inputs"][0]["Expired"] == 12, "Missing expiry")
    require(outage["positions"][11:18] == [4, 4, 4, 4, 4, 3, 3], "Missing hold/recovery")
    require(len({item["sha256"] for item in report.values()}) == 3, "Identical traces")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve(strict=True))
