"""Export official FuXuan PMX to a clean Unity-ready FBX + physics spec JSON via Blender 4.2 + mmd_tools.

Usage:
  blender --background --python scripts/blender/export_fuxuan_fbx.py
"""
import argparse
import json
import math
import os
import sys
from pathlib import Path

import addon_utils
import bpy
from mathutils import Vector

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_PMX = (
    REPO_ROOT
    / "code/desktop_unity/Assets/Models/Fuxuan"
    / "星穹铁道—符玄_by_崩坏：星穹铁道_ec490043e06acfd189c43a5d5453c2d4"
    / "符玄（鞋+发饰补差145cm）(目修).pmx"
)
DEFAULT_OUT = REPO_ROOT / "code/desktop_unity/Assets/Models/FuxuanOfficial/FuXuan_Official.fbx"
DEFAULT_PHYSICS_OUT = (
    REPO_ROOT / "code/desktop_unity/Assets/Models/FuxuanOfficial/Resources/FuXuan_Physics.json"
)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--pmx", default=str(DEFAULT_PMX))
    parser.add_argument("--out", default=str(DEFAULT_OUT))
    parser.add_argument("--physics-out", default=str(DEFAULT_PHYSICS_OUT))
    parser.add_argument("--scale", type=float, default=0.08)
    return parser.parse_args(argv)


def _to_unity_vec(v: Vector) -> dict:
    # Blender -Y faces Unity +Z with default FBX exporter axis_forward='-Z', axis_up='Y'
    return {
        "x": round(-float(v.x), 6),
        "y": round(float(v.z), 6),
        "z": round(-float(v.y), 6),
    }


def _classify_category(name: str) -> str:
    if "飄帶" in name:
        return "ribbon"
    if "外袖" in name:
        return "outer_sleeve"
    if "袖環" in name or "內袖" in name or "袖_" in name or name.startswith(("右袖", "左袖")):
        return "sleeve"
    if "裙掛" in name or "裙飾" in name:
        return "ornament"
    if "裙" in name:
        return "skirt"
    if "耳" in name or "星盤" in name or "簪穗" in name or "髮穗" in name:
        return "ornament"
    if "馬尾" in name:
        return "twintail"
    if "劉海" in name or "碎髮" in name:
        return "bangs"
    if "髮" in name or "髪" in name or "髻" in name:
        return "hair"
    return "other"


def extract_physics_json(pmx_path: Path, physics_out: Path, scale: float, valid_fbx_bones: set):
    try:
        from bl_ext.blender_org.mmd_tools.core import pmx as mmd_pmx
    except ImportError:
        from mmd_tools.core import pmx as mmd_pmx

    clear_scene()
    bpy.ops.mmd_tools.import_model(
        filepath=str(pmx_path),
        scale=scale,
        types={"ARMATURE", "PHYSICS"},
        clean_model=False,
        remove_doubles=False,
    )
    bpy.context.view_layer.update()

    arm_obj = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm_obj is None:
        raise RuntimeError("Armature missing when extracting PMX physics")

    pmx_data = mmd_pmx.load(str(pmx_path))
    j2b = {pb.mmd_bone.name_j: pb.name for pb in arm_obj.pose.bones if pb.mmd_bone.name_j}

    # Build lookup of Blender rigidbody objects in exact PMX rigidbody order via name + bone
    rigid_objs_by_name = {}
    for o in bpy.data.objects:
        rb = getattr(o, "mmd_rigid", None)
        if rb and rb.name:
            rigid_objs_by_name.setdefault((rb.name, rb.bone), []).append(o)

    colliders = []
    bodies = []
    pmx_rigid_to_fbx_bone = {}
    body_by_bone = {}

    for idx, r in enumerate(pmx_data.rigids):
        pmx_bone_name = pmx_data.bones[r.bone].name if 0 <= r.bone < len(pmx_data.bones) else ""
        fbx_bone = j2b.get(pmx_bone_name, "")
        if not fbx_bone or fbx_bone not in valid_fbx_bones:
            continue

        pmx_rigid_to_fbx_bone[idx] = fbx_bone
        cand_list = rigid_objs_by_name.get((r.name, fbx_bone), [])
        r_obj = cand_list.pop(0) if cand_list else None

        if r_obj is not None:
            center_b = r_obj.matrix_world.translation.copy()
            u_axis_b = (r_obj.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
            radius = float(r_obj.mmd_rigid.size[0])
            half_h = 0.5 * float(r_obj.mmd_rigid.size[1]) if r_obj.mmd_rigid.shape == "CAPSULE" else 0.0
            shape_code = {"SPHERE": 0, "BOX": 1, "CAPSULE": 2}.get(r_obj.mmd_rigid.shape, 0)
        else:
            center_b = Vector((r.location[0] * scale, r.location[2] * scale, r.location[1] * scale))
            u_axis_b = Vector((0.0, 0.0, 1.0))
            radius = float(r.size[0]) * scale
            half_h = 0.5 * float(r.size[1]) * scale if r.type == 2 else 0.0
            shape_code = int(r.type)

        radius = max(0.006, radius)
        p0_u = _to_unity_vec(center_b - u_axis_b * half_h)
        p1_u = _to_unity_vec(center_b + u_axis_b * half_h)

        if r.mode == 0:
            colliders.append({
                "name": r.name,
                "bone": fbx_bone,
                "group": int(r.collision_group_number),
                "shape": shape_code,
                "radius": round(radius, 5),
                "p0": p0_u,
                "p1": p1_u,
            })
        else:
            b_data = arm_obj.data.bones.get(fbx_bone)
            parent_fbx = b_data.parent.name if (b_data is not None and b_data.parent is not None) else ""
            # Primary weighted child bone (non-dummy) if present
            child_fbx = ""
            if b_data is not None:
                for ch in b_data.children:
                    if not ch.name.startswith("_") and ch.name in valid_fbx_bones:
                        child_fbx = ch.name
                        break
            entry = {
                "name": r.name,
                "bone": fbx_bone,
                "parentBone": parent_fbx,
                "childBone": child_fbx,
                "category": _classify_category(r.name),
                "group": int(r.collision_group_number),
                "mask": int(r.collision_group_mask) & 0xFFFF,
                "radius": round(radius, 5),
                "mass": round(float(r.mass), 4),
                "linearDamping": round(float(r.velocity_attenuation), 4),
                "angularDamping": round(float(r.rotation_attenuation), 4),
                "center": _to_unity_vec(center_b),
                "limitAngleDeg": 12.0,
                "springRot": 0.0,
            }
            bodies.append(entry)
            body_by_bone[fbx_bone] = entry

    cross_links = []
    for j in pmx_data.joints:
        b1 = pmx_rigid_to_fbx_bone.get(j.src_rigid, "")
        b2 = pmx_rigid_to_fbx_bone.get(j.dest_rigid, "")
        if not b1 or not b2 or b1 == b2:
            continue

        max_rad = max(abs(float(v)) for v in list(j.minimum_rotation) + list(j.maximum_rotation))
        lim_deg = math.degrees(max_rad)
        spr_rot = sum(abs(float(v)) for v in j.spring_rotation_constant) / 3.0

        bone_obj2 = arm_obj.data.bones.get(b2)
        bone_obj1 = arm_obj.data.bones.get(b1)
        is_parent_child = (
            (bone_obj2 is not None and bone_obj2.parent is not None and bone_obj2.parent.name == b1)
            or (bone_obj1 is not None and bone_obj1.parent is not None and bone_obj1.parent.name == b2)
        )
        if is_parent_child:
            target_bone = b2 if (bone_obj2 is not None and bone_obj2.parent is not None and bone_obj2.parent.name == b1) else b1
            if target_bone in body_by_bone:
                body_by_bone[target_bone]["limitAngleDeg"] = round(lim_deg, 3)
                body_by_bone[target_bone]["springRot"] = round(spr_rot, 3)
        elif b1 in body_by_bone and b2 in body_by_bone:
            pos1 = arm_obj.matrix_world @ bone_obj1.head_local
            pos2 = arm_obj.matrix_world @ bone_obj2.head_local
            rest_dist = float((pos1 - pos2).length)
            if rest_dist > 0.002:
                cross_links.append({
                    "name": j.name,
                    "boneA": b1,
                    "boneB": b2,
                    "restDist": round(rest_dist, 5),
                    "limitAngleDeg": round(lim_deg, 3),
                })

    physics_out.parent.mkdir(parents=True, exist_ok=True)
    payload = {
        "colliders": colliders,
        "bodies": bodies,
        "crossLinks": cross_links,
    }
    physics_out.write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")
    print(
        f"[export_fuxuan_fbx] PHYSICS -> {physics_out} | colliders={len(colliders)} "
        f"| bodies={len(bodies)} | crossLinks={len(cross_links)}"
    )


def enable_mmd_tools():
    for mod_name in ("bl_ext.blender_org.mmd_tools", "mmd_tools"):
        try:
            addon_utils.enable(mod_name, default_set=False, persistent=False)
            return
        except Exception:
            pass
    raise RuntimeError("Could not enable mmd_tools addon in Blender")


def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for block in (bpy.data.meshes, bpy.data.armatures, bpy.data.materials, bpy.data.images):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


def export_clean_fbx(pmx_path: Path, out_path: Path, scale: float):
    if not pmx_path.is_file():
        raise FileNotFoundError(f"PMX not found: {pmx_path}")

    enable_mmd_tools()
    clear_scene()

    # Import only mesh, armature, and morphs; omit rigidbodies/joints so no proxy collider meshes leak.
    bpy.ops.mmd_tools.import_model(
        filepath=str(pmx_path),
        scale=scale,
        types={"MESH", "ARMATURE", "MORPHS"},
        clean_model=True,
        remove_doubles=False,
    )

    arm_obj = None
    mesh_obj = None
    root_obj = None
    extra_objs = []
    for obj in list(bpy.data.objects):
        if obj.type == "ARMATURE":
            arm_obj = obj
        elif obj.type == "MESH" and len(obj.data.vertices) > 1000:
            mesh_obj = obj
        elif obj.type == "EMPTY" and getattr(obj, "mmd_type", "") == "ROOT":
            root_obj = obj
        else:
            extra_objs.append(obj)

    if arm_obj is None or mesh_obj is None:
        raise RuntimeError(f"Unexpected imported objects: arm={arm_obj}, mesh={mesh_obj}")

    for obj in extra_objs:
        bpy.data.objects.remove(obj, do_unlink=True)

    # Detach mmd_tools root Empty cleanly so Unity sees a clean Armature + SkinnedMesh hierarchy.
    bpy.context.view_layer.update()
    for child in (arm_obj, mesh_obj):
        if child.parent is not None:
            world_mat = child.matrix_world.copy()
            child.parent = None
            child.matrix_world = world_mat

    if root_obj is not None:
        bpy.data.objects.remove(root_obj, do_unlink=True)

    arm_obj.name = "FuXuan_Armature"
    arm_obj.data.name = "FuXuan_Skeleton"
    mesh_obj.name = "FuXuan_Body"
    mesh_obj.data.name = "FuXuan_Mesh"

    # Re-parent mesh under armature with identity transform if needed by Unity FBX hierarchy.
    if mesh_obj.parent != arm_obj:
        mesh_obj.parent = arm_obj
        mesh_obj.matrix_parent_inverse = arm_obj.matrix_world.inverted()

    # Remove mmd_tools driver constraints / custom helper modifiers? Keep ONLY Armature modifier.
    for mod in list(mesh_obj.modifiers):
        if mod.type != "ARMATURE":
            mesh_obj.modifiers.remove(mod)
    arm_mod = next((m for m in mesh_obj.modifiers if m.type == "ARMATURE"), None)
    if arm_mod is None:
        arm_mod = mesh_obj.modifiers.new("Armature", "ARMATURE")
    arm_mod.object = arm_obj

    # Remove pose constraints so Unity receives raw clean skeleton transforms without broken MMD IK locks.
    if arm_obj.pose:
        for pb in arm_obj.pose.bones:
            for c in list(pb.constraints):
                pb.constraints.remove(c)
            pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
            pb.rotation_euler = (0.0, 0.0, 0.0)
            pb.location = (0.0, 0.0, 0.0)
            pb.scale = (1.0, 1.0, 1.0)

    # Verify bounds (Z is up in Blender; sole should sit right at Z=0).
    bbox = [mesh_obj.matrix_world @ Vector(c) for c in mesh_obj.bound_box]
    min_z = min(v.z for v in bbox)
    max_z = max(v.z for v in bbox)
    shape_count = len(mesh_obj.data.shape_keys.key_blocks) if mesh_obj.data.shape_keys else 0
    mat_count = len(mesh_obj.data.materials)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    arm_obj.select_set(True)
    mesh_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    # MMD model faces -Y in Blender; axis_forward='-Z', axis_up='Y' maps Blender -Y -> Unity +Z (facing forward)
    # Wait: verify Unity rotation cleanly via apply_unit_scale=True & bake_space_transform=True!
    bpy.ops.export_scene.fbx(
        filepath=str(out_path),
        use_selection=True,
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_space_transform=True,
        bake_space_transform=True,
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=False,
        mesh_smooth_type="OFF",
        use_mesh_edges=False,
        use_tspace=True,
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        use_armature_deform_only=False,
        armature_nodetype="NULL",
        bake_anim=False,
        path_mode="RELATIVE",
        embed_textures=False,
    )

    valid_fbx_bones = {b.name for b in arm_obj.data.bones}
    print(
        f"[export_fuxuan_fbx] OK -> {out_path} | verts={len(mesh_obj.data.vertices)} "
        f"| mats={mat_count} | shape_keys={shape_count} | bones={len(valid_fbx_bones)} "
        f"| z=({min_z:.4f}..{max_z:.4f})"
    )
    return valid_fbx_bones


if __name__ == "__main__":
    args = parse_args()
    valid_bones = export_clean_fbx(Path(args.pmx), Path(args.out), args.scale)
    extract_physics_json(Path(args.pmx), Path(args.physics_out), args.scale, valid_bones)
