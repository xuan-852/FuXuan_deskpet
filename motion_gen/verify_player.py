"""Exercise ONNX hot insertion and recovery in the Windows desktop Player."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time


def verify(exe, source, replacement, steady_seconds, fault_model, exercise_heading=False):
    data = Path(tempfile.mkdtemp(prefix="fuxuan_neural_"))
    print(f"Evidence directory: {data}", flush=True)
    (data / ".test_mode").touch()
    pack = data / "MotionModel"
    pack.mkdir()
    log = data / "player.log"
    inbox = data / "inbox.txt"
    player = subprocess.Popen([str(exe), "-logFile", str(log)], cwd=exe.parent,
                              env=dict(os.environ, FU_XUAN_DATA=str(data), FU_XUAN_NEURAL_MOTION="1"))

    def read():
        return log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""

    def await_log(text, after=0, seconds=25):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline and player.poll() is None:
            if text in read()[after:]:
                print(text, flush=True)
                return
            time.sleep(.1)
        raise RuntimeError(f"Missing Player evidence: {text}")

    def command(text):
        offset = len(read())
        inbox.write_text("@@sim:" + text, encoding="utf-8")
        return offset

    def install(directory, valid=True):
        manifest = json.loads((directory / "model_manifest.json").read_text(encoding="utf-8"))
        shutil.copyfile(directory / manifest["model_file"], pack / manifest["model_file"])
        if not valid:
            manifest["sha256"] = "0" * 64
        temporary = pack / "model_manifest.tmp"
        temporary.write_text(json.dumps(manifest), encoding="utf-8")
        temporary.replace(pack / "model_manifest.json")

    try:
        await_log("[DesktopMotion] MotionMatchingProvider")
        offset = len(read())
        install(source, valid=False)
        await_log("SHA-256 mismatch", offset)
        activation = offset = len(read())
        install(source)
        await_log("[NeuralMotion] neural pose committed", offset)
        if replacement:
            activation = offset = len(read())
            install(replacement)
            await_log("[NeuralMotion] neural pose committed", offset)
            offset = len(read())
            install(replacement, valid=False)
            await_log("SHA-256 mismatch", offset)
            if "MotionMatchingProvider restored" in read()[offset:]:
                raise RuntimeError("A rejected replacement displaced the active model")
        if exercise_heading:
            await_log("v1:position accepted=True", command("v1:position"))
            walking = command("v1:edge:right")
            await_log("v1:edge:right accepted=True", walking)
            await_log("[NeuralMotion] straight-walk heading feedback applied", activation)
            if "MotionMatchingProvider restored" in read()[activation:]:
                raise RuntimeError("Neural presentation fell back after model activation")
        offset = len(read())
        deadline = time.monotonic() + steady_seconds
        while time.monotonic() < deadline:
            if player.poll() is not None or "MotionMatchingProvider restored" in read()[offset:]:
                raise RuntimeError("Player did not sustain neural presentation")
            time.sleep(min(.25, max(0, deadline - time.monotonic())))
        print(f"Neural presentation sustained for {steady_seconds:g} seconds", flush=True)
        if steady_seconds >= 60:
            await_log("[NeuralMotion] presented 120 chunks", offset, seconds=5)
        if fault_model:
            offset = len(read())
            install(fault_model)
            await_log("MotionMatchingProvider restored: inference failed or returned an invalid pose", offset)
            offset = len(read())
            install(source)
            await_log("[NeuralMotion] neural pose committed", offset)
        await_log("[NeuralMotion] MotionMatchingProvider restored: disabled by user", command("neural:off"))
        if "Exception:" in read():
            raise RuntimeError("Unexpected exception in Player log")
        print("PASS: packaged CPU inference, hash rejection, hot activation and M4 recovery", flush=True)
    finally:
        if player.poll() is None:
            inbox.write_text("@@test:quit", encoding="utf-8")
            try:
                player.wait(timeout=8)
            except subprocess.TimeoutExpired:
                player.terminate()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--exe", type=Path, default=Path("Build/DesktopPet.exe"))
    parser.add_argument("--model", type=Path, default=Path("motion_gen/exports"))
    parser.add_argument("--replacement", type=Path)
    parser.add_argument("--steady-seconds", type=float, default=0)
    parser.add_argument("--fault-model", type=Path)
    parser.add_argument("--exercise-heading", action="store_true")
    args = parser.parse_args()
    verify(args.exe.resolve(), args.model, args.replacement, args.steady_seconds, args.fault_model, args.exercise_heading)
