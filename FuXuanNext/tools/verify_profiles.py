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
    # Real YAML files on both sides of the adapter seam, each in a fresh process.
    for name in ("desktop", "geometry"):
        records = run(name, "--ticks", "48", "--trace")
        require(len(records) == 49 and records == run(name, "--ticks", "48", "--trace"),
                f"Non-deterministic world replay: {name}")
        stats = records.pop()
        require(stats["State"] == "stopped" and stats["NextTick"] == 48, "Incomplete world replay")
        require([n["Spec"] for n in stats["Order"]] == [n["Spec"] for n in inspect(name)["Order"]],
                "World assembly changed after inspection")
        require(all(n["Executions"] > 0 and not n["Skipped"] for n in stats["Order"]),
                "World component is inert")
        timeline = []
        for i, frame in enumerate(records):
            out = {p["Port"]: p["Value"] for p in frame["Publications"]}
            require(i == frame["Tick"] and out["world.sample"]["Input"]["Now"] == i / 4, "Stale world")
            require(out["world.sample"]["Input"]["Target"] == out["attention.focus"]["Id"],
                    "Unexpected target change at activity boundary")
            timeline.append({"tick": i, "work": out["workspace.result"]["State"],
                             "request": out["workspace.result"]["RequestPixels"],
                             "source": out["attention.focus"]["Kind"],
                             "ticket": out["planner.decision"]["Choice"]["Ticket"]})
        if name == "desktop":
            require(not stats["Warnings"], "Unused input on full response path")
            require(any(frame["request"] for frame in timeline), "No workspace request")
        report[name] = {"sha256": digest(records), "timeline": timeline, "graph": stats}
    # Async completion timing may vary. Verify authority and dry-run semantics, not a trace hash.
    guarded = inspect("guarded")
    require({n["Spec"]["Domain"] for n in guarded["Order"]} ==
            {"feed", "vision", "perception", "focus", "mind", "body"}, "Unexpected failure domains")
    require([o["Channel"] for n in guarded["Order"] for o in n["Outputs"] if o.get("Proposal")] ==
            ["/boundary/body"], "Unexpected proposal topology")
    require([i["Source"] for n in guarded["Order"] for i in n["Inputs"] if i.get("DispatchOnly")] ==
            ["exit.intent"] * 4, "Missing dispatch feedback")
    records = run("guarded", "--ticks", "40", "--trace")
    stats = records.pop()
    require(len(records) == 40 and not stats["Exits"] and not stats["Faults"] and
            any("unbound proposal" in w for w in stats["Warnings"]), "Unreported dry run or degraded graph")
    ports = {p["Port"] for f in records for p in f["Publications"]}
    require("exit.intent" in ports and "source.measured" not in ports, "Unbound exit invented evidence")
    report["guarded"] = {"graph": stats}
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve(strict=True))
