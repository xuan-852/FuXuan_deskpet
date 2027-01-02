"""Read-only architecture review of the index AND working tree against a commit.

Looks for explicit source-level violations introduced by a change. Family builds,
runtime graph checks and visual review still cover indirection and semantics.
"""
import argparse
from collections import Counter
from pathlib import Path
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
NEXT = "FuXuanNext/"
SCRIPTS = "code/desktop_unity/Assets/Scripts/"
PROFILES = "code/desktop_unity/Assets/StreamingAssets/Profiles/"
SCOPES = (NEXT, SCRIPTS, PROFILES)
FROZEN = re.compile(re.escape(PROFILES) + r"r\d{2,}[a-z0-9_-]*\.ya?ml$", re.I)

# Keep offsets (including line breaks) while skipping comments and C# literals.
# This is a lexical guard, not a C# parser. Interpolation expressions, reflection
# and indirect calls need the separate compiler and integration checks.
NON_CODE = re.compile(
    r'//[^\n]*|/\*[\s\S]*?(?:\*/|\Z)|"{3}[\s\S]*?"{3}'
    r'|@(?:"(?:[^"]|"")*")|"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\\n])*\''
)
QUALIFIED = re.compile(r"\b(?:Next|Examples)\s*\.\s*(\w+)")
HOST = re.compile(r"(?:Model3DRenderer|FxGraph|FxRuntime|FxNextResident)(?:\.|$)")
VERSIONED = re.compile(r"(?:^R\d{2}|[A-Za-z]\d{2}(?:\.|$))")
BRANCH = re.compile(r"\b(?:if|switch|case)\b|\?\s+[^?:;\n]+\s*:")
CHARACTER = re.compile(r"character(?:id|name|pack)?|avatar(?:id|name)?|packid|fuxuan|firefly|dragon|符玄|流萤|龙娘", re.I)
BONE_ALIAS = re.compile(r"\b(\w+)\s*=(?!=)[^;{}]*?\bGetBoneTransform\s*\(")
BONE_WRITE = re.compile(
    r"(?:(?P<target>\b\w+)(?:\s*\[[^\]]+\])?|\bGetBoneTransform\s*\([^;{}]*?\))"
    r"\s*!?\s*\??\.\s*(?:(?:(?:local)?(?:rotation|position|eulerAngles)|localScale)\s*[-+*/]?=(?!=|>)"
    r"|(?:Set(?:Local)?PositionAndRotation|Rotate|Translate|LookAt)\s*\()", re.I
)
RIG_API = re.compile(r"\.\s*(?:SetBoneLocalRotation|SetHumanPose|SetIKRotation|SetIKPosition)\s*\(")
FRAME_COMMIT = re.compile(r"\b(?:_?frame|_?poseFrame|_?draft)\s*\??\.\s*Commit\s*\(\s*\)", re.I)
MOTOR_WRITE = re.compile(
    r"(?:\.\s*SetGoal|\b(?:FxRuntime|_?m17|_?motor|_?worker)\s*\??\.\s*Submit|\bSubmitBodyGoal)\s*\("
    r"|\.\s*Run\s*\(\s*FxDomain\s*\.\s*Command\b"
)
POSE_WRITERS = {SCRIPTS + "Model3D/" + name for name in ("BodyPoseCommit.cs", "PoseFrame.cs")}
MOTOR_WRITERS = {SCRIPTS + name for name in (
    "FxMind.Motion.cs", "FxRuntime.Daily.cs", "Core/M4/M17Backend.cs", "Model3DRenderer.M17.cs",
)}


def code(text):
    return NON_CODE.sub(lambda m: re.sub(r"[^\n]", " ", m[0]), text)


def checks(path, src):
    """Yield (match, rule, guidance) for explicit boundary crossings."""
    family = re.match(r"FuXuanNext/Components/([^/]+)/", path)
    core = re.match(r"FuXuanNext/(Runtime|Contracts|Host/Core)/", path)
    if family or core:
        for m in re.finditer(r"\b(?:UnityEngine|UnityEditor|FuXuanPet)\b", src):
            yield m, "NX001", "Pass engine facts via value ports. Keep Unity references in the host."
        # Component namespaces mirror their directories except Examples.World.
        allowed = {"Runtime", "Contracts"}
        if family:
            allowed.add("World" if family[1] == "WorldScenes" else family[1])
        elif core[1] == "Host/Core":
            allowed.add("Host")
        else:
            allowed = {core[1]}
        for m in QUALIFIED.finditer(src):
            if m[1] not in allowed:
                yield m, "NX002", "Cross-family or inverted dependency. Use a declared contract or query."
    if not path.startswith(SCRIPTS):
        return
    if path not in POSE_WRITERS:
        aliases = set(BONE_ALIAS.findall(src))
        for m in BONE_WRITE.finditer(src):
            target = m["target"]
            if not target or target in aliases or re.search(r"bones?$", target, re.I):
                yield m, "BODY001", "Direct bone write. Propose a pose through BodyPoseCommit."
        for rule in (RIG_API, FRAME_COMMIT):
            for m in rule.finditer(src):
                yield m, "BODY001", "Only the pose owner may commit the rig."
    if path not in MOTOR_WRITERS:
        for m in MOTOR_WRITE.finditer(src):
            yield m, "BODY002", "Direct motor command. Submit a goal through the authorized command stage."


def review(path, before, after):
    """Yield severity, rule, path, line, guidance. Never print matched code."""
    if before is not None and FROZEN.fullmatch(path) and before != after:
        yield "ERROR", "CFG001", path, 1, "Preserve the archived profile. Select a new profile instead."
    if not path.endswith(".cs"):
        return
    old, new = code(before or ""), code(after or "")
    if old == new:
        return
    # Existing debt must not block unrelated edits. Count occurrences, including
    # repeated calls on a line, so a second copy of an old violation is new.
    prior = Counter((rule, m[0]) for m, rule, _ in checks(path, old))
    for match, rule, hint in checks(path, new):
        key = rule, match[0]
        if prior[key]:
            prior[key] -= 1
        else:
            yield "ERROR", rule, path, new.count("\n", 0, match.start()) + 1, hint

    if not path.startswith((SCRIPTS, NEXT + "Host/Core/", NEXT + "Runtime/")):
        return
    name = Path(path).name
    host = HOST.match(name) or path.startswith(NEXT + "Host/Core/")
    adapter = "Adapter" in name or name == "FxNextResident.cs"
    versioned = before is not None and VERSIONED.search(name)
    remaining = Counter(line.strip() for line in old.splitlines())
    seen = set()
    raw = (after or "").split("\n")
    for n, line in enumerate(new.split("\n"), 1):
        key = line.strip()
        if not key:
            continue
        if remaining[key]:
            remaining[key] -= 1
            continue
        marks = {}
        if versioned:
            marks["OLD"] = "Check the installed provider before changing a versioned implementation."
        if adapter:
            marks["ADAPTER"] = "Keep adapter changes to protocol conversion."
        if BRANCH.search(line):
            if host:
                marks["HOST"] = "Check this host branch for scenario or policy logic."
            if CHARACTER.search(raw[n-1]):
                marks["ROLE"] = "Prefer pack data for character-specific behavior."
        for label, hint in marks.items():
            if label not in seen:
                seen.add(label)
                yield "REVIEW", label, path, n, hint


def git(*args):
    proc = subprocess.run(["git", "--no-optional-locks", *args], cwd=ROOT,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if proc.returncode:
        raise ValueError(f"git {args[0]} failed. Check checkout and base ref availability.")
    return proc.stdout


def diff(base, cached):
    args = ["diff", "--no-renames", "--no-ext-diff", "--no-textconv", "--name-status", "-z"]
    if cached:
        args.append("--cached")
    fields = git(*args, base, "--", *SCOPES).decode().split("\0")[:-1]
    if len(fields) % 2:
        raise ValueError("Malformed Git change list.")
    result = {p: s for s, p in zip(fields[::2], fields[1::2])}
    if not cached:
        new = git("ls-files", "--others", "--exclude-standard", "-z", "--", *SCOPES)
        for path in new.decode().split("\0")[:-1]:
            result[path] = "M" if result.get(path) == "D" else "A"
    return result


def workspace(path):
    local = ROOT / path
    if local.resolve() != local or not local.is_file():
        raise ValueError(f"Expected regular file in worktree: {path!r}")
    return local.read_bytes()


def collect(ref):
    base = git("rev-parse", "--verify", "--end-of-options", f"{ref}^{{commit}}").decode().strip()
    if not re.fullmatch("[0-9a-f]{40,64}", base):
        raise ValueError("Expected one Git commit.")
    index, files = diff(base, True), diff(base, False)
    for path in sorted(index.keys() | files.keys()):
        if not path.endswith(".cs") and not FROZEN.fullmatch(path):
            continue
        if any(ord(c) < 32 for c in path):
            raise ValueError("Unexpected control character in path.")
        previous, seen = None, set()
        for label, changes in (("worktree", files), ("index", index)):
            if path not in changes:
                continue
            state = changes[path]
            if state not in ("A", "M", "D"):
                raise ValueError(f"Unmerged or type-changed file: {path!r}")
            if state != "A" and previous is None:
                previous = git("cat-file", "blob", f"{base}:{path}").decode("utf-8-sig")
            after = None
            if state != "D":
                content = workspace(path) if label == "worktree" else git("cat-file", "blob", f":{path}")
                after = content.decode("utf-8-sig")
            for issue in review(path, previous, after):
                if issue not in seen:
                    seen.add(issue)
                    yield label, issue


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default="HEAD", help="base commit, e.g. the pull request base SHA")
    args = parser.parse_args()
    errors = reviews = 0
    try:
        for layer, (severity, rule, path, n, message) in collect(args.base):
            print(f"{severity} {rule} [{layer}] {path}:{n} {message}")
            errors += severity == "ERROR"
            reviews += severity == "REVIEW"
    except (OSError, ValueError) as exc:
        print(f"ERROR changes: {exc}", file=sys.stderr)
        return 2
    print(f"Changes: {errors} errors, {reviews} review items.")
    return int(errors != 0)


if __name__ == "__main__":
    raise SystemExit(main())
