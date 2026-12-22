"""Read explicit isolated night-evidence files and emit a machine-readable report.

Usage:
    python -B scripts/daily/check_night.py MANIFEST.json [--output REPORT.json]

The manifest (JSON, UTF-8 or UTF-8-BOM) describes at least two takes:

{
  "schema": "fx-night-evidence/v1",
  "expected_changed": ["occlusion", "daylight"],
  "takes": [
    {
      "id": "A",
      "version": "build-id-or-sha",
      "build_info": "A.build.json",        # optional actual sidecar record
      "build_artifact": "A.dll",           # optional explicit binary in evidence root
      "build_sha256": "...",               # optional expected hash
      "input_source": "native",             # native | injected | none
      "input_trace": "A.inputs.jsonl",      # optional explicit event trace
      "recording": "A.life.bin",            # required M17B recording
      "movie": "A.mp4",                     # optional encoded movie
      "duration_s": 15.0,
      "requested_s": 15,                    # optional recording request
      "fps": 30,
      "variables": {"occlusion": "none", "daylight": 0.6}
    }
  ]
}

Only files explicitly named by the manifest are opened. Relative paths must
stay inside the manifest directory (the isolated evidence root); directories
are never scanned. The recording itself is parsed with film.scan to verify
duration, footer completion, lost frames and gaps. Input provenance is checked
against the attached trace when present; it is never claimed to be proven by
recording pixels alone. input_source "none" is valid for no-input recordings:
without a trace it is explicitly unverifiable, and a trace containing actual
input events is reported as a source conflict. Build identity is compared across
takes using one anchor kind uniformly: the measured SHA-256 of an explicit
build_artifact when supplied, otherwise the sha256 read from an explicit
build_info sidecar. Mixed anchor kinds or differing same-kind hashes are never
treated as the same build. --output never overwrites the manifest, any checked
evidence file, or any existing file. Exit code is 0 when no hard failure is
found, 1 for a hard failure (the report is still printed), and 2 for an
unreadable manifest or refused output path.
"""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import re
import struct
import sys

if __package__:
    from . import film
else:
    import film


SCHEMA = "fx-night-evidence/v1"
REPORT_SCHEMA = "fx-night-evidence-report/v1"
SOURCE_KEYS = {
    "source", "input_source", "input", "kind", "event", "type", "action",
    "origin", "channel", "method", "via", "mode", "provenance", "driver",
    "injector", "injected", "simulated", "synthetic", "native", "none",
    "no_input", "no-input", "input_event",
}
INJECTED_WORDS = (
    "inject", "simulat", "synthetic", "inbox", "@@sim", "script",
    "xdotool", "sendinput", "postmessage", "wparam", "lparam", "automation",
)
NATIVE_WORDS = (
    "native", "hardware", "physical", "rawinput", "raw_input", "win32",
)
INPUT_PATTERN = re.compile(
    r"(?<![a-z0-9_])(mouse|keyboard|key|click|move|scroll|button|cursor|"
    r"pointer|text|drag|wheel|touch)(?![a-z0-9_])")
NONE_PATTERN = re.compile(
    r"(?<![a-z0-9_])(none|no_input|no-input|noinput|empty|idle|untouched)"
    r"(?![a-z0-9_])")
LIMITATIONS = [
    "Recording pixels and M17B frames do not embed a build identifier; version identity is "
    "checked against manifest fields and any explicit build_info/build_artifact.",
    "Input origin cannot be proven from pixels; source checks use the manifest and any "
    "explicit input_trace, and an untraced declaration is reported as unverifiable.",
    "This checker reads only the explicit files named by the manifest; it does not prove "
    "that no other experiment, edit or desktop activity occurred outside those files.",
    "Cross-take build identity requires the same anchor kind in every take: measured "
    "build_artifact SHA-256 when an artifact is supplied, otherwise the sha256 recorded "
    "in an explicit build_info sidecar. Mixed anchor kinds or differing hashes are not "
    "the same build.",
]


class ManifestError(ValueError):
    pass


def _fail(scope, code, detail, failures, take_codes=None):
    failures.append({"scope": scope, "code": code, "detail": detail})
    if take_codes is not None:
        take_codes.append(code)


def _unverified(scope, code, detail, items, take_codes=None):
    items.append({"scope": scope, "code": code, "detail": detail})
    if take_codes is not None:
        take_codes.append(code)


def _sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        while True:
            block = stream.read(1024 * 1024)
            if not block:
                break
            digest.update(block)
    return digest.hexdigest()


def _record_file(checked_files, role, path, take_id=None):
    entry = {
        "role": role,
        "path": str(path),
        "bytes": path.stat().st_size,
        "sha256": _sha256(path),
    }
    if take_id is not None:
        entry["take"] = take_id
    checked_files.append(entry)
    return entry


def _resolve(root, value, field, scope, failures, take_codes):
    if not isinstance(value, str) or not value.strip():
        _fail(scope, "missing_" + field, f"{field} must be a non-empty relative path",
              failures, take_codes)
        return None
    raw = Path(value)
    if raw.is_absolute() or raw.drive:
        _fail(scope, "path_outside_root", f"{field} must be relative to the manifest: {value}",
              failures, take_codes)
        return None
    try:
        target = (root / raw).resolve()
        target.relative_to(root)
    except (OSError, ValueError):
        _fail(scope, "path_outside_root", f"{field} escapes the isolated evidence root: {value}",
              failures, take_codes)
        return None
    if not target.is_file():
        _fail(scope, "missing_" + field, f"{field} does not exist: {value}",
              failures, take_codes)
        return None
    return target


def _unit(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def _read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def _classify_text(text):
    low = text.strip().lower()
    if not low:
        return None
    injected = any(word in low for word in INJECTED_WORDS)
    if not injected and re.search(r"(?<![a-z0-9_])sim(?![a-z0-9_])", low):
        injected = True
    native = any(word in low for word in NATIVE_WORDS)
    if injected:
        return "injected"
    if native:
        return "native"
    if NONE_PATTERN.search(low):
        return "none"
    if INPUT_PATTERN.search(low):
        return "input"
    return "unknown"


def _walk_objects(value):
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from _walk_objects(child)
    elif isinstance(value, list):
        for child in value:
            yield from _walk_objects(child)


def _inspect_pairs(pairs, counts, examples):
    for key, value in pairs:
        key_low = key.strip().lower() if isinstance(key, str) else ""
        in_source_key = (key_low in SOURCE_KEYS or
                         key_low.endswith(("_source", "_kind", "_origin", "_channel", "_method")))
        if not in_source_key:
            continue
        if isinstance(value, bool):
            if value and key_low in ("injected", "simulated", "synthetic", "sim"):
                counts["injected"] += 1
                if len(examples) < 5:
                    examples.append(f"{key}={value}")
            elif value and key_low in ("native", "hardware", "physical"):
                counts["native"] += 1
                if len(examples) < 5:
                    examples.append(f"{key}={value}")
            elif value and key_low in ("none", "no_input", "no-input"):
                counts["none"] += 1
                if len(examples) < 5:
                    examples.append(f"{key}={value}")
            elif value and key_low in ("input", "input_event", "key", "mouse"):
                counts["input"] += 1
                if len(examples) < 5:
                    examples.append(f"{key}={value}")
            continue
        if isinstance(value, str):
            label = _classify_text(value)
            if label is None:
                continue
            counts[label] += 1
            if len(examples) < 5:
                examples.append(f"{key}={value[:80]}")


def _parse_trace(text):
    counts = {"native": 0, "injected": 0, "input": 0, "none": 0, "unknown": 0}
    examples = []
    stripped = text.lstrip()
    if not stripped:
        return counts, examples, False
    if stripped[0] in "[{":
        try:
            data = json.loads(text)
            for obj in _walk_objects(data):
                _inspect_pairs(list(obj.items()), counts, examples)
            return counts, examples, True
        except json.JSONDecodeError:
            pass
    # JSON Lines, then CSV with optional header, then plain text lines.
    saw_structured = False
    header = None
    for line in text.splitlines():
        line = line.strip()
        if not line:
            continue
        try:
            obj = json.loads(line)
            saw_structured = True
            for item in _walk_objects(obj):
                _inspect_pairs(list(item.items()), counts, examples)
            continue
        except json.JSONDecodeError:
            pass
        cells = next(csv.reader([line]), [])
        if any(cell.strip().lower() in SOURCE_KEYS for cell in cells):
            header = [cell.strip().lower() for cell in cells]
            saw_structured = True
            continue
        if header and len(cells) <= len(header):
            pairs = list(zip(header, cells))
            saw_structured = True
            _inspect_pairs(pairs, counts, examples)
            continue
        label = _classify_text(line)
        if label is not None:
            counts[label] += 1
            if len(examples) < 5:
                examples.append(line[:80])
    return counts, examples, saw_structured


def _check_source(declared, trace_path, root, scope, checked_files, failures,
                  unverifiable, take_codes, take_unverified):
    result = {
        "declared": declared,
        "trace": None,
        "trace_summary": None,
        "consistent": None,
        "basis": "declared_only" if trace_path is None else "trace",
    }
    if trace_path is None:
        _unverified(scope, "source_unverified",
                    "no input_trace supplied; declared source is not independently checked",
                    unverifiable, take_unverified)
        return result
    _record_file(checked_files, "input_trace", trace_path, scope)
    try:
        text = trace_path.read_text(encoding="utf-8-sig")
    except (OSError, UnicodeError) as exc:
        _fail(scope, "input_trace_unreadable", str(exc), failures, take_codes)
        result["trace"] = str(trace_path)
        return result
    counts, examples, saw_structured = _parse_trace(text)
    summary = {
        "native_events": counts["native"],
        "injected_events": counts["injected"],
        "input_events": counts["input"],
        "none_marked": counts["none"],
        "unknown_events": counts["unknown"],
        "examples": examples,
    }
    result["trace"] = str(trace_path)
    result["trace_summary"] = summary
    if declared == "none":
        if counts["native"] + counts["injected"] + counts["input"] > 0:
            _fail(scope, "source_conflict",
                  "manifest declares no input but input_trace contains input events: " +
                  "; ".join(examples[:3]), failures, take_codes)
            result["consistent"] = False
            return result
        result["consistent"] = True
        return result
    if declared == "native" and counts["injected"] > 0:
        _fail(scope, "source_mislabeled",
              "manifest declares native but input_trace contains injected/simulated input: " +
              "; ".join(examples[:3]), failures, take_codes)
        result["consistent"] = False
        return result
    if declared == "injected" and counts["injected"] == 0 and \
            (counts["native"] > 0 or counts["input"] > 0):
        _fail(scope, "source_mismatch",
              "manifest declares injected but input_trace contains only native input",
              failures, take_codes)
        result["consistent"] = False
        return result
    if counts["injected"] > 0 and counts["native"] > 0:
        result["consistent"] = True
        result["mixed_trace"] = True
        return result
    if counts[declared] > 0:
        result["consistent"] = True
        return result
    if not saw_structured and counts["unknown"] == 0:
        _unverified(scope, "source_unverified",
                    "input_trace has no recognisable source fields/events",
                    unverifiable, take_unverified)
    else:
        _unverified(scope, "source_unverified",
                    "input_trace does not confirm the declared source",
                    unverifiable, take_unverified)
    return result


def _check_recording(path, declared_duration, requested, scope, fps, checked_files,
                     failures, take_codes):
    _record_file(checked_files, "recording", path, scope)
    try:
        with path.open("rb") as stream:
            frames, stop, total, complete = film.scan(stream)
    except (ValueError, OSError, struct.error) as exc:
        _fail(scope, "truncated_or_invalid_recording", str(exc), failures, take_codes)
        return {
            "path": str(path), "valid": False, "error": str(exc),
        }
    start = frames[0].timestamp
    duration = stop - start
    footer_lost = max(0, total - len(frames))
    index_missing = 0
    for before, after in zip(frames, frames[1:]):
        index_missing += max(0, after.index - before.index - 1)
    stamps = [frame.timestamp for frame in frames] + [stop]
    gaps = [(b - a, a - start) for a, b in zip(stamps, stamps[1:])]
    long_gaps = sorted((gap for gap in gaps if gap[0] > 2 / fps), reverse=True)
    max_gap = max(gaps)[0]
    info = {
        "path": str(path),
        "valid": True,
        "complete": bool(complete),
        "duration_s": round(duration, 6),
        "first_timestamp": start,
        "stop_timestamp": stop,
        "samples": len(frames),
        "sample_opportunities": total,
        "footer_lost": footer_lost,
        "index_missing": index_missing,
        "max_gap_ms": round(max_gap * 1000, 3),
        "gaps_over_two_frames": len(long_gaps),
        "longest_gaps": [
            {"at_s": round(at, 3), "gap_ms": round(dt * 1000, 3)}
            for dt, at in long_gaps[:8]
        ],
        "fps": fps,
    }
    if not complete:
        _fail(scope, "incomplete_recording", "recording footer marks the take incomplete",
              failures, take_codes)
    if footer_lost or index_missing:
        _fail(scope, "frames_dropped",
              f"footer lost={footer_lost}, missing indices={index_missing}",
              failures, take_codes)
    if long_gaps:
        _fail(scope, "frame_gap",
              f"{len(long_gaps)} gap(s) over two frames; max {max_gap * 1000:.1f} ms",
              failures, take_codes)
    if abs(duration - declared_duration) > .02:
        _fail(scope, "duration_mismatch",
              f"actual {duration:.3f}s != declared {declared_duration:.3f}s",
              failures, take_codes)
    if requested is not None and abs(duration - requested) > .02:
        _fail(scope, "requested_duration_mismatch",
              f"actual {duration:.3f}s != requested {requested:.3f}s",
              failures, take_codes)
    return info


def _check_movie(path, expected_duration, fps, scope, checked_files, failures,
                 unverifiable, take_codes, take_unverified):
    _record_file(checked_files, "movie", path, scope)
    info = {"path": str(path), "checked": False}
    try:
        frames, duration = film.ffmpeg.count_frames_and_secs(str(path))
    except Exception as exc:
        _unverified(scope, "movie_unverified",
                    f"movie metadata could not be read: {exc}",
                    unverifiable, take_unverified)
        info["error"] = str(exc)
        return info
    info.update({"checked": True, "frames": frames, "duration_s": duration})
    expected_frames = round(expected_duration * fps)
    if abs(duration - expected_duration) > 1 / fps + .02:
        _fail(scope, "movie_duration_mismatch",
              f"movie {duration:.3f}s != recording {expected_duration:.3f}s",
              failures, take_codes)
    if abs(frames - expected_frames) > 2:
        _fail(scope, "movie_frame_mismatch",
              f"movie frames {frames} != expected {expected_frames} at {fps} fps",
              failures, take_codes)
    return info


def _check_take(root, raw, index, checked_files, failures, unverifiable):
    take_id = raw.get("id") if isinstance(raw, dict) else None
    if not isinstance(take_id, str) or not take_id.strip():
        take_id = f"take{index + 1}"
        _fail(take_id, "missing_id", "take id is missing", failures)
    scope = take_id
    take_failures = []
    take_unverified = []
    take = {
        "id": take_id,
        "declared_version": None,
        "version_verified": False,
        "build_info": None,
        "build_artifact": None,
        "build_anchor": None,
        "input_source": None,
        "input": None,
        "recording": None,
        "movie": None,
        "duration_s": None,
        "requested_s": None,
        "fps": 30,
        "variables": {},
        "ok": True,
        "failure_codes": take_failures,
        "unverifiable_codes": take_unverified,
    }
    if not isinstance(raw, dict):
        _fail(scope, "invalid_take", "take entry must be an object", failures, take_failures)
        take["ok"] = False
        return take

    version = raw.get("version", raw.get("build_version"))
    if isinstance(version, str) and version.strip():
        take["declared_version"] = version.strip()
    else:
        _fail(scope, "missing_version", "version/build_version is required",
              failures, take_failures)

    # Build metadata: compare declared version with an actual explicit sidecar.
    build_info_path = None
    if raw.get("build_info") is not None:
        build_info_path = _resolve(root, raw["build_info"], "build_info", scope,
                                   failures, take_failures)
    build_artifact_path = None
    if raw.get("build_artifact") is not None:
        build_artifact_path = _resolve(root, raw["build_artifact"], "build_artifact",
                                       scope, failures, take_failures)
    declared_hash = raw.get("build_sha256")
    if declared_hash is not None and (not isinstance(declared_hash, str) or
                                      not re.fullmatch(r"[0-9a-fA-F]{64}", declared_hash.strip())):
        _fail(scope, "invalid_build_sha256", "build_sha256 must be 64 hex characters",
              failures, take_failures)
        declared_hash = None
    sidecar_version = None
    sidecar_hash = None
    if build_info_path is not None:
        try:
            _record_file(checked_files, "build_info", build_info_path, scope)
            info = _read_json(build_info_path)
            if not isinstance(info, dict):
                raise ValueError("build_info must be a JSON object")
            sidecar_version = info.get("version", info.get("build_version"))
            sidecar_hash = info.get("sha256", info.get("build_sha256"))
            take["build_info"] = str(build_info_path)
        except (OSError, ValueError, json.JSONDecodeError) as exc:
            _fail(scope, "build_info_invalid", str(exc), failures, take_failures)
        if sidecar_version is not None:
            if not isinstance(sidecar_version, str) or not sidecar_version.strip():
                _fail(scope, "build_info_invalid", "build_info.version is empty",
                      failures, take_failures)
            elif take["declared_version"] is not None and \
                    sidecar_version.strip() != take["declared_version"]:
                _fail(scope, "version_mismatch",
                      f"manifest version {take['declared_version']!r} != "
                      f"build_info {sidecar_version.strip()!r}", failures, take_failures)
            else:
                take["version_verified"] = True
        elif build_info_path is not None:
            _unverified(scope, "version_unverified",
                        "build_info has no version field", unverifiable, take_unverified)
        if sidecar_hash is not None and (not isinstance(sidecar_hash, str) or
                                         not re.fullmatch(r"[0-9a-fA-F]{64}", sidecar_hash.strip())):
            _fail(scope, "build_info_invalid", "build_info hash is not 64 hex characters",
                  failures, take_failures)
            sidecar_hash = None
    artifact_hash = None
    if build_artifact_path is not None:
        _record_file(checked_files, "build_artifact", build_artifact_path, scope)
        take["build_artifact"] = str(build_artifact_path)
        artifact_hash = _sha256(build_artifact_path)
        expected_hash = declared_hash or sidecar_hash
        if expected_hash is not None and artifact_hash.lower() != expected_hash.strip().lower():
            _fail(scope, "build_hash_mismatch",
                  f"artifact sha256 {artifact_hash} != declared {expected_hash.strip()}",
                  failures, take_failures)
        take["artifact_sha256"] = artifact_hash
    if declared_hash is not None and sidecar_hash is not None and \
            declared_hash.strip().lower() != sidecar_hash.strip().lower():
        _fail(scope, "build_hash_mismatch",
              "manifest build_sha256 != build_info hash", failures, take_failures)
    if artifact_hash is not None:
        take["build_anchor"] = {
            "kind": "build_artifact",
            "sha256": artifact_hash.lower(),
            "source": str(build_artifact_path),
            "measured": True,
        }
    elif build_info_path is not None and sidecar_hash is not None:
        take["build_anchor"] = {
            "kind": "build_info",
            "sha256": sidecar_hash.strip().lower(),
            "source": str(build_info_path),
            "measured": False,
        }
    if take["declared_version"] is not None and not take["version_verified"]:
        if build_info_path is None and build_artifact_path is None:
            _unverified(scope, "version_declared_only",
                        "no build_info/build_artifact supplied; build identity is declared only",
                        unverifiable, take_unverified)
        elif build_info_path is not None and sidecar_version is None:
            pass
        elif build_artifact_path is not None and declared_hash is None and sidecar_hash is None:
            _unverified(scope, "version_unverified",
                        "build_artifact is not bound to a declared hash",
                        unverifiable, take_unverified)

    source = raw.get("input_source")
    if isinstance(source, str) and source.strip().lower() in ("native", "injected", "none"):
        take["input_source"] = source.strip().lower()
    else:
        _fail(scope, "invalid_input_source",
              "input_source must be 'native', 'injected' or 'none'", failures, take_failures)
    trace_path = None
    if raw.get("input_trace") is not None:
        trace_path = _resolve(root, raw["input_trace"], "input_trace", scope,
                              failures, take_failures)
    if take["input_source"] is not None:
        take["input"] = _check_source(take["input_source"], trace_path, root, scope,
                                      checked_files, failures, unverifiable,
                                      take_failures, take_unverified)

    duration = raw.get("duration_s", raw.get("declared_duration_s"))
    if _unit(duration) and duration > 0:
        take["duration_s"] = float(duration)
    else:
        _fail(scope, "invalid_duration", "duration_s must be a positive finite number",
              failures, take_failures)
        duration = None
    requested = raw.get("requested_s")
    if requested is not None:
        if _unit(requested) and requested > 0:
            take["requested_s"] = float(requested)
            if duration is not None and abs(float(requested) - duration) > .02:
                _fail(scope, "duration_declaration_conflict",
                      f"requested_s {requested} != duration_s {duration}",
                      failures, take_failures)
        else:
            _fail(scope, "invalid_requested_duration",
                  "requested_s must be a positive finite number", failures, take_failures)
            requested = None
    fps = raw.get("fps", 30)
    if _unit(fps) and fps > 0:
        take["fps"] = float(fps)
    else:
        _fail(scope, "invalid_fps", "fps must be a positive finite number",
              failures, take_failures)
        take["fps"] = 30
    variables = raw.get("variables", {})
    if isinstance(variables, dict):
        take["variables"] = variables
    else:
        _fail(scope, "invalid_variables", "variables must be an object",
              failures, take_failures)

    recording_path = _resolve(root, raw.get("recording"), "recording", scope,
                              failures, take_failures)
    if recording_path is not None and take["duration_s"] is not None:
        rec = _check_recording(recording_path, take["duration_s"],
                               take["requested_s"], scope, take["fps"],
                               checked_files, failures, take_failures)
        take["recording"] = rec
        if rec.get("valid") and raw.get("movie") is not None:
            movie_path = _resolve(root, raw["movie"], "movie", scope,
                                  failures, take_failures)
            if movie_path is not None:
                take["movie"] = _check_movie(movie_path, rec["duration_s"], take["fps"],
                                             scope, checked_files, failures,
                                             unverifiable, take_failures, take_unverified)
    elif recording_path is not None:
        take["recording"] = {"path": str(recording_path), "valid": False,
                             "error": "duration unavailable"}

    take["ok"] = len(take_failures) == 0
    return take


def _canonical(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def _compare_takes(takes, expected_changed, failures, warnings, unverifiable):
    comparisons = []
    sentinel = "<absent>"
    if len(takes) < 2:
        _fail("manifest", "not_enough_takes", "at least two takes are required", failures)
        return comparisons
    versions = [take["declared_version"] for take in takes]
    distinct = []
    for version in versions:
        if version not in distinct:
            distinct.append(version)
    if len(distinct) > 1:
        _fail("comparison", "mixed_versions",
              "takes declare different versions: " +
              ", ".join(f"{take['id']}={take['declared_version']}" for take in takes),
              failures)
    anchor_kinds = []
    for take in takes:
        anchor = take.get("build_anchor")
        if anchor is not None and anchor["kind"] not in anchor_kinds:
            anchor_kinds.append(anchor["kind"])
    if len(anchor_kinds) > 1:
        _fail("comparison", "mixed_build_anchors",
              "takes must use the same build anchor kind (build_artifact or build_info): " +
              ", ".join(f"{take['id']}={take['build_anchor']['kind']}"
                        for take in takes if take.get("build_anchor") is not None),
              failures)
    for other in takes[1:]:
        changed = {}
        keys = sorted(set(takes[0]["variables"]) | set(other["variables"]))
        for key in keys:
            left = takes[0]["variables"].get(key, sentinel)
            right = other["variables"].get(key, sentinel)
            if _canonical(left) != _canonical(right):
                changed[key] = {
                    takes[0]["id"]: None if left == sentinel else left,
                    other["id"]: None if right == sentinel else right,
                    "absent_a": left == sentinel,
                    "absent_b": right == sentinel,
                }
        left_anchor = takes[0].get("build_anchor")
        right_anchor = other.get("build_anchor")
        same_build = None
        same_build_basis = None
        if left_anchor is not None and right_anchor is not None:
            if left_anchor["kind"] != right_anchor["kind"]:
                same_build = False
            else:
                same_build_basis = ("measured_build_artifact_sha256"
                    if left_anchor["kind"] == "build_artifact"
                    else "build_info_recorded_sha256")
                same_build = left_anchor["sha256"] == right_anchor["sha256"]
                if not same_build:
                    _fail("comparison", "build_identity_mismatch",
                          f"{takes[0]['id']} vs {other['id']}: same declared version but "
                          f"{left_anchor['kind']} sha256 differ "
                          f"({left_anchor['sha256']} != {right_anchor['sha256']})",
                          failures)
        elif left_anchor is None and right_anchor is None:
            _unverified("comparison", "build_anchor_unavailable",
                        f"{takes[0]['id']} vs {other['id']}: no build anchor supplied",
                        unverifiable)
        else:
            missing = takes[0]["id"] if left_anchor is None else other["id"]
            _unverified("comparison", "build_anchor_incomplete",
                        f"{takes[0]['id']} vs {other['id']}: take {missing} has no build anchor; "
                        "same-kind build identity cannot be compared", unverifiable)
        declared_equal = takes[0]["declared_version"] == other["declared_version"]
        comparison = {
            "a": takes[0]["id"],
            "b": other["id"],
            "versions": [takes[0]["declared_version"], other["declared_version"]],
            "declared_version_equal": declared_equal,
            "same_version": declared_equal and same_build is not False,
            "build_anchors": {takes[0]["id"]: left_anchor, other["id"]: right_anchor},
            "build_anchor_kind": (left_anchor["kind"] if left_anchor is not None and
                                  right_anchor is not None and
                                  left_anchor["kind"] == right_anchor["kind"] else None),
            "same_build": same_build,
            "same_build_basis": same_build_basis,
            "changed_variables": changed,
            "changed_keys": sorted(changed),
        }
        if isinstance(expected_changed, list):
            expected = {str(key) for key in expected_changed}
            unexpected = sorted(set(changed) - expected)
            missing = sorted(expected - set(changed))
            comparison["unexpected_changes"] = unexpected
            comparison["expected_but_unchanged"] = missing
            if unexpected:
                warnings.append({
                    "scope": "comparison",
                    "code": "unexpected_variable_difference",
                    "detail": f"{takes[0]['id']} vs {other['id']}: " +
                              ", ".join(unexpected),
                })
            if missing:
                warnings.append({
                    "scope": "comparison",
                    "code": "expected_variable_unchanged",
                    "detail": f"{takes[0]['id']} vs {other['id']}: " +
                              ", ".join(missing),
                })
        comparisons.append(comparison)
    return comparisons


def check(manifest_path):
    """Validate an isolated evidence manifest and return a JSON-ready report."""
    manifest_path = Path(manifest_path)
    root = manifest_path.resolve().parent
    failures = []
    unverifiable = []
    warnings = []
    checked_files = []
    try:
        if not manifest_path.is_file():
            raise ManifestError(f"Manifest not found: {manifest_path}")
        _record_file(checked_files, "manifest", manifest_path.resolve())
        manifest = _read_json(manifest_path)
        if not isinstance(manifest, dict):
            raise ManifestError("Manifest must be a JSON object")
    except (OSError, UnicodeError, json.JSONDecodeError, ManifestError) as exc:
        raise ManifestError(str(exc)) from exc

    schema = manifest.get("schema")
    if schema is not None and schema != SCHEMA:
        _fail("manifest", "unsupported_schema", f"expected {SCHEMA}, got {schema!r}", failures)
    raw_takes = manifest.get("takes")
    if not isinstance(raw_takes, list) or not raw_takes:
        _fail("manifest", "missing_takes", "takes must be a non-empty array", failures)
        raw_takes = []
    seen_ids = set()
    takes = []
    for index, raw in enumerate(raw_takes):
        take = _check_take(root, raw, index, checked_files, failures, unverifiable)
        if take["id"] in seen_ids:
            _fail(take["id"], "duplicate_take_id", "take id must be unique", failures)
        seen_ids.add(take["id"])
        takes.append(take)

    expected_changed = manifest.get("expected_changed")
    if expected_changed is not None and not isinstance(expected_changed, list):
        _fail("manifest", "invalid_expected_changed", "expected_changed must be an array",
              failures)
        expected_changed = None
    comparisons = _compare_takes(takes, expected_changed, failures, warnings, unverifiable)
    return {
        "schema": REPORT_SCHEMA,
        "ok": len(failures) == 0,
        "build_identity_rule": "All takes must use one build anchor kind; compare measured "
                               "build_artifact SHA-256 when supplied, otherwise the sha256 "
                               "read from build_info. Mixed anchor kinds or differing hashes "
                               "are not the same build.",
        "manifest": {
            "path": str(manifest_path.resolve()),
            "sha256": _sha256(manifest_path.resolve()),
        },
        "takes": takes,
        "comparisons": comparisons,
        "failures": failures,
        "unverifiable": unverifiable,
        "warnings": warnings,
        "checked_files": checked_files,
        "limitations": LIMITATIONS,
    }


def _write_new_report(output, text, report):
    target = output.resolve()
    inputs = {Path(item["path"]).resolve() for item in report.get("checked_files", [])}
    if target in inputs:
        raise ManifestError(f"refusing to overwrite manifest or checked evidence: {output}")
    if target.exists():
        raise ManifestError(f"refusing to overwrite existing file: {output}")
    try:
        with target.open("x", encoding="utf-8", newline="\n") as stream:
            stream.write(text)
    except FileExistsError as exc:
        raise ManifestError(f"refusing to overwrite existing file: {output}") from exc
    except OSError as exc:
        raise ManifestError(f"cannot write report: {exc}") from exc


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("manifest", type=Path, help="explicit isolated evidence manifest JSON")
    parser.add_argument("--output", type=Path,
                        help="optional new report JSON path (must not already exist)")
    args = parser.parse_args(argv)
    try:
        report = check(args.manifest)
    except ManifestError as exc:
        print(f"manifest error: {exc}", file=sys.stderr)
        return 2
    text = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
    if args.output is not None:
        try:
            _write_new_report(args.output, text, report)
        except ManifestError as exc:
            print(f"output error: {exc}", file=sys.stderr)
            return 2
    print(text, end="")
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
