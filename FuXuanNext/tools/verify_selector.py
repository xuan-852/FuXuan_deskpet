"""P2 selector checkpoint. Prove the comparator detects an implementation swap."""
import json
from pathlib import Path
import subprocess
import sys


def main():
    binary = Path(sys.argv[1]).resolve(strict=True)
    profiles = Path(__file__).resolve().parents[1] / "Profiles"
    result = subprocess.run(
        ["dotnet", str(binary), str(profiles / "stars47.yaml")],
        capture_output=True, timeout=60, check=False,
    )
    if result.returncode != 1:
        raise RuntimeError(f"Negative control must diverge, got exit {result.returncode}")
    control = json.loads(result.stdout)
    difference = control["R51SourceDiff"]
    if (control["Source"] != "generated" or control["Frames"] != 16_384
            or not difference["Frames"] or not difference["Fields"].get("choice.Id")):
        raise RuntimeError("A changed implementation must alter at least one activity ID.")
    print(json.dumps(control, sort_keys=True))


if __name__ == "__main__":
    main()
