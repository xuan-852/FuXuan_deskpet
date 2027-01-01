"""Extract the pinned R51 sensor and workspace decisions for offline comparisons."""
import argparse
from hashlib import sha256
from pathlib import Path
import re


SCRIPTS = Path(__file__).resolve().parents[2] / "code/desktop_unity/Assets/Scripts"
EXIT = "Core/M4/R32Workspace.cs"
PRIORITY = "R37Workspace.cs"
CLEAR = "Core/M4/ActivityExecution51.cs"
SENSE = "Core/M4/M14Initiative.cs"
DESKTOP = "Core/M4/M15DesktopSense.cs"
STAGE = "Core/M4/StageSense49.cs"
RHYTHM = "Core/Perception/PerceptionGates.cs"
SHA256 = {
    EXIT: "61c3a6c5d00e095c2d29b24dc9265cd52865f6dd9860488ed0e3dd7da4a060e1",
    PRIORITY: "c18d120927ad530d5c1ec5111a0144b53ca599b1ee4fd4ea270f335f5bd9104f",
    CLEAR: "74094cdd6cea9de9f116f411f6488fcd0989fb678d6e4b8a133d79152390badb",
    SENSE: "48596e8e1bcee691995b22307c48cd29bc29d8ecc5957cc79b78cbde59b569c6",
    DESKTOP: "cf635ec7f444236fad7f14f2e3f578376705f21cd6493d2b581f21fbe83ad275",
    STAGE: "c0d4173675dc12f9b159abeae8f596461662d96b59e552f6092b656878dce5e1",
    RHYTHM: "656646eb040846909fb9728499a59d4139a1e31e4ed63f7482fef3af37a9fdeb",
}


def original(name):
    path = SCRIPTS / name
    if path.resolve(strict=True) != path:
        raise ValueError(f"Unexpected link in original path {name}")
    raw = path.read_bytes()
    actual = sha256(raw).hexdigest()
    if actual != SHA256[name]:
        raise ValueError(f"Workspace source changed in {name} (SHA256 {actual})")
    return raw.decode("utf-8-sig").replace("\r\n", "\n")


def section(text, start, stop):
    first = text.index(start)
    return text[first:text.index(stop, first)]


def sensing():
    sense = section(original(SENSE), "    public readonly struct M14Sense", "\n\n    // Measured")
    rhythm = section(original(RHYTHM), "    public readonly struct InputRhythm", "\n    [Flags]")
    stage = section(original(STAGE), "        double previous=-1", "\n    }\n}")
    sensor = original(DESKTOP)
    fields = (
        section(sensor, "        const int Columns", "        readonly Stopwatch")
        + section(sensor, "        InputRhythmMeter meter;", "        bool disposed,")
        + section(sensor, "        internal StageSense49 StageWork", "        // Opt-in")
        + section(sensor, "        R32Workspace.Sample workspace;", "        LifeWindowMotion")
        + section(sensor, "        public string Status", "        public bool IsSuppressed")
        + section(sensor, "        public int ValidSamples", "        internal HostPauseCause")
        + section(sensor, "        public int Changes", "\n\n")
    )
    # Retain both observation bodies. Replace native caret acquisition with
    # authorized cells and omit the disconnected window metadata path.
    methods = section(sensor, "        M14Sense ObserveAway(", "\n\n        M14Sense Suppress(")
    methods = methods.replace("        M14Sense Observe", "        internal M14Sense Observe")
    methods = methods.replace(section(methods, "DesktopGeometry geometry,", "\n        {"),
                              "float caretX, float caretY)")
    methods = re.sub(r"^ +ClearWindows\(\);\n", "", methods, flags=re.MULTILINE)
    for start, stop in (
            ("            if (windowMotion != null)", "            bool changed ="),
            ("                float caretX=-1", "                workspace=new R32Workspace.Sample"),
            ("                // Opening or resizing", "            }\n            previousX")):
        methods = methods.replace(section(methods, start, stop), "")
    return f"""
{sense}
{rhythm}
    internal sealed class StageSense49
    {{
{stage}
    }}
    internal sealed class M15DesktopSense
    {{
{fields}
{methods}
    }}
"""


def generate():
    gate, priority, clearance = (original(name) for name in (EXIT, PRIORITY, CLEAR))
    # Start at the measured geometry boundary. Omit only the host's stage
    # constructor, attention handoff, component registration and Unity renderer.
    r32 = (
        section(gate, "        public readonly struct Sample", "            // A manually parked")
        + section(gate, "            public bool Valid => Width", "        // A handoff")
        + section(gate, "        void ResetBurst()", "\n    }\n}")
        + "\n"
        + section(priority, "        internal static bool InWorkingZone", "\n    }")
    )
    r37 = (
        section(priority, "        readonly R32Workspace gate", "        [FxExport(")
        + section(priority, "        void Forget()", "        public void Interrupt(")
        + section(priority, "        public void Accepted(", "\n    }\n}")
    )
    clear = section(clearance, "        public static bool ClearForWork(", "\n\n")
    return f"""#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
namespace Oracle.Work
{{
    internal sealed class R32Workspace
    {{
{r32}
    }}
    internal sealed class R37Workspace
    {{
{r37}
    }}
    internal static class ActivityExecution51
    {{
{clear}
    }}
{sensing()}
}}
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("scripts", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.scripts.resolve(strict=True) != SCRIPTS:
        parser.error("Expected this worktree's code/desktop_unity/Assets/Scripts")
    build = args.output.parent.resolve(strict=True)
    manifest = build.parent / "MANIFEST.json"
    if (build != args.output.parent.absolute() or not build.is_dir()
            or not re.fullmatch(r"next-[a-f0-9]{32}", build.name)
            or not re.fullmatch(r"[0-9]{8}-.+", build.parent.name)
            or build.parent.parent != Path(r"E:\FuXuanLab\scratch")
            or not manifest.is_file() or manifest.resolve() != manifest
            or not re.fullmatch(r"[A-Za-z0-9_.-]+\.g\.cs", args.output.name)):
        parser.error("Expected a new .g.cs in an existing Next scratch build directory")
    source = generate().encode("utf-8-sig")
    with args.output.open("xb") as output:
        output.write(source)


if __name__ == "__main__":
    main()
