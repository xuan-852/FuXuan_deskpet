"""Copy the current pose sources into the standalone Tuanjie fixture and build its Player."""
import argparse
from pathlib import Path
from shutil import copyfile
import subprocess

HERE = Path(__file__).resolve().parent
PROJECT = HERE / "unity_probe"
UNITY_SOURCE = HERE.parents[2] / "code" / "desktop_unity" / "Assets" / "Scripts" / "Model3D"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--editor", required=True, type=Path)
    parser.add_argument("--render-assets", type=Path, help="Read-only source Unity Assets path for FuXuan rendering")
    args = parser.parse_args()
    for source_dir, files in (
        (UNITY_SOURCE, ("IPoseSource.cs", "PoseFrame.cs", "BodyPoseCommit.cs")),
        (HERE / "csharp", ("PoseContracts.cs", "SharedMemoryPoseReader.cs", "SharedMemoryPoseSource.cs")),
    ):
        for name in files:
            copyfile(source_dir / name, PROJECT / "Assets" / name)
    render = args.render_assets is not None
    source = args.render_assets if render else UNITY_SOURCE.parents[1]
    for name in ("Model3D/FuXuanSpringBone.cs", "Model3D/FuXuan3DDefaults.cs",
                 "Core/M4/MotionBrainProfile.cs"):
        original = source / "Scripts" / name
        staged = PROJECT / "Assets" / Path(name).name
        if name.endswith("/FuXuanSpringBone.cs"):
            code = original.read_text(encoding="utf-8-sig")
            anchor = "    public void Step(float rawDt)"
            budget = "Mathf.CeilToInt(dt * 120f - 0.001f)"
            if code.count(anchor) != 1 or code.count(budget) != 1:
                raise ValueError("Cloth integration contract changed; review isolated step budget")
            code = code.replace(anchor, "    internal bool FixedStandSubsteps { get; set; }\n\n" + anchor)
            code = code.replace(budget, "(FixedStandSubsteps ? 1 : " + budget + ")")
            staged.write_text(code, encoding="utf-8-sig")
        else:
            copyfile(original, staged)
    dlls = sorted((source.parent / "Library" / "PackageCache").glob(
        "com.unity.nuget.newtonsoft-json@*/Runtime/Newtonsoft.Json.dll"))
    dll = dlls[-1] if dlls else args.editor.parent / "Data" / "Managed" / "Newtonsoft.Json.dll"
    copyfile(dll, PROJECT / "Assets" / dll.name)
    if render:
        stage_render_assets(source)
    log = PROJECT / ("render_build.log" if render else "build.log")
    method = "BuildRenderedBridgePlayer.Build" if render else "BuildBridgePlayer.Build"
    marker = "ARM41_RENDER_BUILD_OK" if render else "ARM41_PLAYER_BUILD_OK"
    result = subprocess.run(
        [str(args.editor.resolve()), "-batchmode", "-nographics", "-quit", "-projectPath",
         str(PROJECT), "-executeMethod", method, "-logFile", str(log)],
        creationflags=subprocess.BELOW_NORMAL_PRIORITY_CLASS | subprocess.CREATE_NO_WINDOW,
        check=False,
    )
    if result.returncode or marker not in log.read_text(encoding="utf-8", errors="replace"):
        raise SystemExit(f"Standalone Player build failed. See {log}")
    print(f"Standalone Player built. See {log}")


def stage_render_assets(source):
    destination = PROJECT / "Assets"
    official = source / "Models" / "FuxuanOfficial"
    files = [official / "FuXuan_Official.fbx",
             official / "Resources" / "FuXuan_Official.prefab",
             official / "Resources" / "FuXuan_Physics.json"]
    files.extend((official / "Materials").glob("*.mat"))
    files.extend((source / "Shaders").glob("*.shader"))
    textures = source / "Models" / "Fuxuan"
    files.extend(file for file in textures.rglob("*") if file.suffix.lower() in (".png", ".jpg"))
    for file in files:
        local = destination / file.relative_to(source)
        local.parent.mkdir(parents=True, exist_ok=True)
        copyfile(file, local)
        copyfile(file.with_name(file.name + ".meta"), local.with_name(local.name + ".meta"))


if __name__ == "__main__":
    main()
