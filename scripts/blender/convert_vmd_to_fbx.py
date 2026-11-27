"""
Convert any MMD .vmd (Vocaloid Motion Data 0002) onto FuXuan's official PMX armature
using Blender 4.2 + mmd_tools (full MMD IK, append-parent *D leg chains, Bezier curves,
twist bones, and 30 finger bones solved natively!), bake visual pose keyframes cleanly,
and export BOTH:
  1. Unity-ready animation-only FBX:
       code/desktop_unity/Assets/Models/FuxuanOfficial/Animations/<name>.fbx
  2. Companion 30fps facial morph tracks JSON (all original MMD facial morphs):
       code/desktop_unity/Assets/Models/FuxuanOfficial/Animations/<name>.morphs.json

Example (converting 三角洲行动得吃舞):
    blender.exe -b --python scripts/blender/convert_vmd_to_fbx.py -- ^
        --vmd "E:\\FuXuanLab\\examble\\三角洲行动得吃舞_by_可爱的绯玉丸_a67bedbd37f9cfc09e119107b1eba2e2\\得吃舞.vmd" ^
        --out "code/desktop_unity/Assets/Models/FuxuanOfficial/Animations/dance_dechi.fbx"
"""

import argparse
import json
import struct
import sys
from pathlib import Path

import addon_utils
import bpy

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_PMX = (
    REPO_ROOT
    / "code/desktop_unity/Assets/Models/Fuxuan"
    / "星穹铁道—符玄_by_崩坏：星穹铁道_ec490043e06acfd189c43a5d5453c2d4"
    / "符玄（鞋+发饰补差145cm）(目修).pmx"
)


def enable_mmd_tools():
    for mod_name in ("bl_ext.blender_org.mmd_tools", "mmd_tools"):
        try:
            addon_utils.enable(mod_name, default_set=False, persistent=False)
            return True
        except Exception:
            pass
    return False


def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for block in (bpy.data.meshes, bpy.data.armatures, bpy.data.materials, bpy.data.images, bpy.data.actions):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


def parse_vmd_summary_and_morphs(path: str):
    """Read max bone frame and all facial morph keyframes from standard VMD 0002."""
    with open(path, "rb") as f:
        data = f.read()
    if not data[:30].startswith(b"Vocaloid Motion Data"):
        raise ValueError(f"Invalid VMD file: {path}")

    off = 50 if b"0002" in data[:30] else 40
    bone_count = struct.unpack_from("<I", data, off)[0]
    off += 4
    max_frame = 1
    for _ in range(bone_count):
        fn = struct.unpack_from("<I", data, off + 15)[0]
        off += 111
        if fn > max_frame:
            max_frame = fn

    morph_tracks = {}
    if off + 4 <= len(data):
        morph_count = struct.unpack_from("<I", data, off)[0]
        off += 4
        for _ in range(morph_count):
            if off + 23 > len(data):
                break
            raw_name = data[off : off + 15].split(b"\x00")[0]
            try:
                name = raw_name.decode("cp932", errors="replace").strip()
            except Exception:
                name = raw_name.decode("utf-8", errors="replace").strip()
            fn, weight = struct.unpack_from("<If", data, off + 15)
            off += 23
            if not name or name.lower().startswith("mmd_sdef_"):
                continue
            morph_tracks.setdefault(name, []).append((int(fn), float(weight)))
            if fn > max_frame:
                max_frame = fn

    return max_frame, morph_tracks


def export_morphs_json(morph_tracks: dict, max_frame: int, out_json: Path):
    """Export linearly interpolated 30fps facial morph tracks for Unity baking."""
    tracks = []
    for name, keys in sorted(morph_tracks.items()):
        keys.sort(key=lambda item: item[0])
        # Deduplicate same frame keeping last value
        dedup = []
        for fn, w in keys:
            w_clamped = max(0.0, min(1.0, w)) * 100.0
            if dedup and dedup[-1][0] == fn:
                dedup[-1] = (fn, w_clamped)
            else:
                dedup.append((fn, w_clamped))
        # Skip completely zero tracks
        if not any(w > 0.25 for _, w in dedup):
            continue
        tracks.append({
            "name": name,
            "frames": [fn for fn, _ in dedup],
            "weights": [round(w, 2) for _, w in dedup],
        })

    payload = {
        "fps": 30.0,
        "frameCount": int(max_frame) + 1,
        "tracks": tracks,
    }
    out_json.parent.mkdir(parents=True, exist_ok=True)
    out_json.write_text(json.dumps(payload, ensure_ascii=False), encoding="utf-8")
    print(f"[convert_vmd_to_fbx] MORPHS -> {out_json} | nonZeroTracks={len(tracks)}")


def convert_with_mmd_tools(vmd_path: Path, pmx_path: Path, out_path: Path, scale: float, max_frames: int):
    if not enable_mmd_tools():
        raise RuntimeError("mmd_tools addon could not be enabled in Blender")

    clear_scene()
    vmd_end, morph_tracks = parse_vmd_summary_and_morphs(str(vmd_path))
    if max_frames > 0:
        vmd_end = min(vmd_end, max_frames)

    # Import PMX with full MMD constraints/IK (no physics rigidbodies) so mmd_tools solves leg IK & *D chains accurately
    bpy.ops.mmd_tools.import_model(
        filepath=str(pmx_path),
        scale=scale,
        types={"ARMATURE"},
        clean_model=True,
        remove_doubles=False,
    )

    arm_obj = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    root_obj = next((o for o in bpy.data.objects if o.type == "EMPTY" and getattr(o, "mmd_type", "") == "ROOT"), None)
    if arm_obj is None:
        raise RuntimeError("Armature missing after PMX import")

    bpy.ops.object.select_all(action="DESELECT")
    if root_obj is not None:
        root_obj.select_set(True)
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    bpy.ops.mmd_tools.import_vmd(
        filepath=str(vmd_path),
        scale=scale,
        margin=1,  # Frame 0 = exact PMX rest pose for zero-error calibration; VMD dance starts cleanly at Frame 1
        use_pose_mode=False,
        bone_mapper="PMX",
    )

    scene = bpy.context.scene
    scene.render.fps = 30
    scene.frame_start = 0
    scene.frame_end = vmd_end + 1

    # Bake full visual pose across frames 1..vmd_end+1 (solves all MMD IK, 下半身, 腕捩/手捩, and *D bones into plain FK!)
    bpy.ops.object.select_all(action="DESELECT")
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="POSE")
    bpy.ops.pose.select_all(action="SELECT")
    bpy.ops.nla.bake(
        frame_start=1,
        frame_end=vmd_end + 1,
        step=1,
        only_selected=False,
        visual_keying=True,
        clear_constraints=True,
        clear_parents=False,
        use_current_action=True,
        bake_types={"POSE"},
    )

    # Explicitly stamp EXACT identity PMX rest pose at Frame 0 so Unity rest-alignment has 0.000 deg error!
    scene.frame_set(0)
    for pb in arm_obj.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
        pb.keyframe_insert(data_path="location", frame=0)
        if pb.rotation_mode == "QUATERNION":
            pb.keyframe_insert(data_path="rotation_quaternion", frame=0)
        else:
            pb.keyframe_insert(data_path="rotation_euler", frame=0)
    bpy.ops.object.mode_set(mode="OBJECT")

    bpy.context.view_layer.update()
    if arm_obj.parent is not None:
        world_mat = arm_obj.matrix_world.copy()
        arm_obj.parent = None
        arm_obj.matrix_world = world_mat
    if root_obj is not None:
        bpy.data.objects.remove(root_obj, do_unlink=True)

    arm_obj.name = "FuXuan_Armature"
    arm_obj.data.name = "FuXuan_Skeleton"

    for obj in list(bpy.data.objects):
        if obj != arm_obj:
            bpy.data.objects.remove(obj, do_unlink=True)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    bpy.ops.export_scene.fbx(
        filepath=str(out_path),
        use_selection=True,
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_NONE",
        use_space_transform=True,
        bake_space_transform=False,
        axis_forward="-Z",
        axis_up="Y",
        object_types={"ARMATURE"},
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        use_armature_deform_only=False,
        armature_nodetype="NULL",
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.15,
    )
    print(f"[convert_vmd_to_fbx] OK -> {out_path} | frames=0..{vmd_end} ({vmd_end/30.0:.2f}s @30fps) | bones={len(arm_obj.data.bones)}")

    morph_json_path = out_path.with_suffix(".morphs.json")
    export_morphs_json(morph_tracks, vmd_end, morph_json_path)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    p = argparse.ArgumentParser(description="Convert MMD .vmd to Unity-ready FuXuan .fbx + .morphs.json via Blender mmd_tools")
    p.add_argument("--vmd", required=True, help="Input .vmd motion file path")
    p.add_argument("--pmx", default=str(DEFAULT_PMX), help="Official FuXuan .pmx path")
    p.add_argument("--out", required=True, help="Output .fbx animation path")
    p.add_argument("--scale", type=float, default=0.08, help="MMD scale (matches export_fuxuan_fbx.py = 0.08)")
    p.add_argument("--max-frames", type=int, default=0, help="Optional frame cap (0 = full VMD)")
    return p.parse_args(argv)


def main():
    args = parse_args()
    vmd_path = Path(args.vmd).resolve()
    pmx_path = Path(args.pmx).resolve()
    out_path = Path(args.out).resolve()
    if not vmd_path.is_file():
        raise FileNotFoundError(f"VMD not found: {vmd_path}")
    if not pmx_path.is_file():
        raise FileNotFoundError(f"PMX not found: {pmx_path}")
    convert_with_mmd_tools(vmd_path, pmx_path, out_path, args.scale, args.max_frames)


if __name__ == "__main__":
    main()
