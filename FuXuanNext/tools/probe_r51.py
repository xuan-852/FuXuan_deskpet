"""Check selected unmodified R51 compilation units outside Unity. No stubs or loading/execution."""
import argparse
import json
from pathlib import Path
import subprocess

SCRIPTS = Path(__file__).resolve().parents[2] / "code/desktop_unity/Assets/Scripts"
ACTIVITY = ["Soul/Activity47", "Soul/Activity47Contracts", "Soul/Activity47Offers"]
# Probe groups are independent. A miss identifies a direct boundary of this exact source set.
GROUPS = {
    "activity": (ACTIVITY, None),
    "graph": (["FxGraph"], None),
    "receipt": (ACTIVITY + ["Core/M4/ActivityExecution51"], "M18Plan"),
    "sense": (["FxGraph", "Core/M4/StageSense49"], "IDesktopSense"),
    "startup": (["Core/M4/Startup50"], "FxPort"),
    "profile": (["FxProfile"], "Newtonsoft"),
    "export": (["FxExports"], "UnityEngine"),
    "attention": (["R51Attention"], "UnityEngine"),
    "arm": (["R51ArmSolver"], "UnityEngine"),
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bin", type=Path)
    parser.add_argument("compiler", type=Path)
    args = parser.parse_args()
    compiler = args.compiler.resolve(strict=True)
    binary = args.bin.resolve(strict=True)
    dest = binary / "legacy-probes"
    dest.mkdir(exist_ok=False)
    base = (binary / "Next.Runtime.rsp").read_text(encoding="utf-8").splitlines()
    refs = [flag for flag in base if flag.startswith("/reference:")]
    command = (["dotnet"] if compiler.suffix.lower() == ".dll" else []) + [str(compiler), "/noconfig"]
    findings = {}
    for name, (files, expected) in GROUPS.items():
        flags = ["/nostdlib+", "/nologo", "/target:library", "/langversion:12",
                 "/define:FX_DAILY", f'/out:"{dest / name}.dll"', *refs]
        paths = [(SCRIPTS / f"{item}.cs").resolve(strict=True) for item in files]
        response = dest / f"{name}.rsp"
        response.write_bytes("\n".join(flags + [f'"{path}"' for path in paths]).encode())
        result = subprocess.run(command + ["@" + str(response)], stdout=subprocess.PIPE,
                                stderr=subprocess.STDOUT, timeout=30, check=False)
        if expected is None:
            valid = result.returncode == 0 and (dest / f"{name}.dll").is_file()
        else:
            valid = (result.returncode != 0 and b"CS0246" in result.stdout
                     and expected.encode() in result.stdout)
        if not valid:
            raise RuntimeError(f"Unexpected boundary in {name}: {result.stdout[:500]!r}")
        findings[name] = dict(files=files, compiled=result.returncode == 0, missing=expected)
    (dest / "results.json").write_text(json.dumps(findings, indent=2), encoding="utf-8")
    print(f"Legacy probe groups={len(findings)}. See {dest / 'results.json'}")


if __name__ == "__main__":
    main()
