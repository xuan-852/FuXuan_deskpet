"""Reopen each serialized rig independently in offline Blender and pose it.

Usage: blender -b --factory-startup --disable-autoexec --offline-mode
 --python-exit-code 1 -P scripts/role_pack/check_gpt47.py -- <rig_gpt47 output>
This check writes only to a new checks/ directory. It does not import a
character into the application, create an animation, or simulate cloth.
"""
import argparse
import json
import math
from pathlib import Path
import shutil
import sys

import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from rig_gpt47 import VIEW_HASH, FRONT, contour_v4, horn_mask, BODY, MESHES, HEIGHT, PACK, SOURCE_HASH, SLOTS, build_bones, clearance, digest, points, regions, write


def reference(folder, fitted):
    bpy.ops.wm.open_mainfile(filepath=str(folder/"source.blend"), load_ui=False, use_scripts=False)
    xyz = {o.name:points(o) for o in bpy.context.scene.objects if o.type == "MESH"}
    labels, adj = regions(bpy.data.objects[BODY], xyz[BODY])
    bottom = xyz[BODY][:, 2].min()
    scale = HEIGHT / np.ptp(xyz[BODY][:, 2])
    for name, raw in xyz.items():
        x, y, z = raw.T
        xyz[name] = np.column_stack((y, 112-x, z-bottom)) * scale
        xyz[name] += clearance(xyz[name], labels if name == BODY else name)
        if fitted:
            horns = horn_mask(adj, xyz[name]) if name == BODY else None
            xyz[name] = contour_v4(xyz[name], labels if name == BODY else name, horns)
    # The deliberate geometry changes are performed before any pose probe.
    # Reconstruct them separately from the source, including ordered UV islands.
    original = xyz[BODY]
    xyz[BODY] = np.concatenate((original[labels != "RightHand"],
                                original[labels == "LeftHand"] * [-1., 1., 1.]))
    labels = np.concatenate((labels[labels != "RightHand"], np.full(403, "RightHand")))
    return xyz, labels


def contact_counts(objects, xyz, labels, roots=False):
    # Broad visual triage, not a no-clipping guarantee. Adjacent faces
    # spanning a region boundary are excluded. The original has overlap.
    data = objects[BODY].data
    data.calc_loop_triangles()
    faces = np.array([p.vertices for p in data.loop_triangles])
    trees = {}
    pairs = [("tail", "skirt"), ("tail", "torso"), ("hair", "tail")]
    for side, wing in (("Left","Wing_L"), ("Right","Wing_R")):
        pairs.extend([(side+"Arm", side+"Sleeve"), (side+"Arm", "hair"),
                      (side+"Leg", "skirt"), (side+"Sleeve", "skirt"), ("hair", wing)])
        if roots:
            # The separate ivory sockets are meant to overlap both the torso
            # and the wing spars. Count these and their hair contacts separately
            # so a clearer membrane doesn't hide clipping closer to the back.
            socket = wing+"_Root"
            pairs.extend([(key, socket) for key in (wing, "torso", "hair", side+"Arm")])
    for key in sorted(set(sum((list(p) for p in pairs), []))):
        mesh = key if key in objects else BODY
        if mesh == BODY:
            triangles = faces[np.all(labels[faces] == key, axis=1)]
        else:
            data = objects[mesh].data
            data.calc_loop_triangles()
            triangles = np.array([p.vertices for p in data.loop_triangles])
        trees[key] = BVHTree.FromPolygons(xyz[mesh].tolist(), triangles.tolist(), all_triangles=True)
    return {a+"/"+b:len(trees[a].overlap(trees[b])) for a,b in pairs}


def load(folder, fmt, output):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if fmt == "blend":
        bpy.ops.wm.open_mainfile(filepath=str(folder/"WhiteDragon.blend"), load_ui=False, use_scripts=False)
    elif fmt == "glb":
        bpy.ops.import_scene.gltf(filepath=str(folder/"WhiteDragon.glb"), disable_bone_shape=True)
    else:
        # Round-trip without relying on any sidecar texture. Some importers
        # extract embedded FBX media alongside the file, so use a clean copy.
        test = output/"fbx"
        test.mkdir()
        copied = test/"WhiteDragon.fbx"
        shutil.copyfile(folder/PACK/"model/WhiteDragon.fbx", copied)
        bpy.ops.import_scene.fbx(filepath=str(copied), use_image_search=False, use_anim=False)
    bpy.context.view_layer.update()
    scene = bpy.context.scene
    rig, = (obj for obj in scene.objects if obj.type == "ARMATURE")
    objects = {obj.name:obj for obj in scene.objects if obj.type == "MESH"}
    assert set(objects) == MESHES, (fmt, list(objects))
    assert any(tuple(i.size) == (4096, 4096) for i in bpy.data.images), fmt
    # The two ivory root covers have no texture by design.
    assert all(o.data.uv_layers.active is not None for n, o in objects.items() if not n.endswith("_Root"))
    assert all(any(m.type == "ARMATURE" and m.object == rig for m in o.modifiers) for o in objects.values())
    assert set(objects[BODY].data.materials.keys()) == set(SLOTS)
    if fmt != "blend":
        assert {slot.name for obj in objects.values() for slot in obj.material_slots} == set(SLOTS) | {"WD_Wing", "WD_Ivory"}
    body = objects[BODY].data
    assert len(set(p.material_index for p in body.polygons)) == len(SLOTS)
    return rig, objects


def weights(rig, objects):
    bones = build_bones()
    assert set(rig.data.bones.keys()) == set(bones), set(bones)-set(rig.data.bones.keys())
    for name, (parent, _, _) in bones.items():
        p = rig.data.bones[name].parent
        assert (p.name if p else None) == parent, (name, p)
    max_error = 0.
    max_channels = 0
    occupied = {}
    for obj in objects.values():
        assert not obj.hide_render
        for v in obj.data.vertices:
            assigned = {obj.vertex_groups[g.group].name:g.weight for g in v.groups if g.weight > 0}
            assert 0 < len(assigned) <= 4 and set(assigned) <= set(bones)
            max_channels = max(max_channels, len(assigned))
            max_error = max(max_error, abs(sum(assigned.values()) - 1))
            for name, w in assigned.items():
                assert 0 < w <= 1
                occupied[name] = occupied.get(name, 0) + 1
    assert max_error < 1e-4, max_error
    assert set(occupied) == set(bones), set(bones)-set(occupied)
    for digit in ("Thumb", "Index", "Middle", "Ring", "Little"):
        for joint in ("Proximal", "Intermediate", "Distal"):
            assert occupied["Left"+digit+joint] == occupied["Right"+digit+joint]
    return {"jointCount":len(bones), "vertices":sum(len(o.data.vertices) for o in objects.values()),
            "maxWeightError":max_error, "maxWeights":max_channels, "boneVertexCounts":occupied}


def positions(objects):
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    coordinates = {}
    for name, o in objects.items():
        sampled = o.evaluated_get(deps)
        xyz = np.array([sampled.matrix_world @ v.co for v in sampled.data.vertices])
        assert np.isfinite(xyz).all()
        coordinates[name] = xyz
    return coordinates


def set_pose(rig, rotations):
    for b in rig.pose.bones:
        b.matrix_basis = Matrix.Identity(4)
    for name, axis, degrees in rotations:
        b = rig.pose.bones[name]
        rest = rig.matrix_world @ b.bone.matrix_local
        local = rest.to_quaternion().inverted() @ Vector({"x":(1,0,0), "y":(0,1,0), "z":(0,0,1)}[axis])
        b.rotation_mode = "QUATERNION"
        b.rotation_quaternion = Quaternion(local, math.radians(degrees)) @ b.rotation_quaternion
    bpy.context.view_layer.update()


RELAX = [
    ("Chest", "z", 4), ("Head", "z", -10), ("Head", "y", 3),
    ("LeftUpperArm", "y", 8), ("RightUpperArm", "y", -8),
    ("LeftLowerArm", "x", -11), ("RightLowerArm", "x", -11),
    ("LeftSleeve1", "y", -7), ("RightSleeve1", "y", 7),
    ("LeftWing", "z", 8), ("RightWing", "z", -8), ("Tail02", "z", -4),
    ("LeftHair2", "y", -3), ("RightHair2", "y", 3)
]
REACH = [
    ("LeftUpperArm", "x", -27), ("LeftUpperArm", "y", -8),
    ("LeftLowerArm", "x", -54), ("LeftHand", "z", -11),
    ("RightUpperArm", "y", -8), ("RightLowerArm", "x", -11),
    ("RightSleeve1", "y", 7), ("LeftSleeve1", "x", 24), ("LeftSleeve1", "y", 6),
    ("Head", "z", 13), ("Neck", "x", 5), ("LeftHair1", "x", -4),
    ("HairBack1", "z", -5), ("Tail03", "z", -6), ("LeftWingTip", "y", -8),
    ("LeftIndexProximal", "x", 14), ("LeftRingProximal", "x", 18),
    ("LeftLittleProximal", "x", 15)
]
STEP = [
    ("RightUpperLeg", "x", -9), ("RightLowerLeg", "x", 12), ("RightFoot", "x", -3),
    ("LeftUpperLeg", "x", 3), ("LeftSkirt1", "x", -4), ("RightSkirt1", "x", -8),
    ("RightTrain1", "x", 4), ("Spine", "z", -6), ("Chest", "z", -4),
    ("LeftUpperArm", "x", -12), ("RightUpperArm", "x", 8), ("RightSleeve1", "x", -7),
    ("LeftSleeve1", "x", 10), ("Tail04", "x", -8)
]


def check_independent(rig, objects, neutral):
    result = {}
    for bone, mesh in [("LeftWing", "Wing_L"), ("RightWing", "Wing_R"),
                       ("Tail02", BODY), ("HairBack1", BODY), ("LeftSleeve1", BODY),
                       ("RightSkirt1", BODY), ("LeftHand", BODY), ("RightHand", BODY)]:
        set_pose(rig, [(bone, "x", 12)])
        posed = positions(objects)
        moved = {key: int(np.sum(np.linalg.norm(xyz-neutral[key], axis=1) > .0001))
                 for key, xyz in posed.items()}
        assert moved[mesh] > 10, (bone, moved)
        for key, n in moved.items():
            if key != mesh and key != mesh+"_Root":
                assert n == 0, (bone, moved)
        # Countercheck the full body, not just separate wing mesh objects.
        descendants = {b.name for b in rig.data.bones[bone].children_recursive} | {bone}
        obj = objects[mesh]
        influenced = np.array([any(obj.vertex_groups[g.group].name in descendants and g.weight > 0
                                  for g in v.groups) for v in obj.data.vertices])
        disp = np.linalg.norm(posed[mesh]-neutral[mesh], axis=1)
        assert not np.any((disp > .0001) & ~influenced), bone
        result[bone] = {"movingVertices":moved[mesh], "travelMeters":float(np.max(disp))}
    return result


def stretch(obj, base, moved):
    edges = np.array([e.vertices for e in obj.data.edges])
    a, b = edges.T
    old = np.linalg.norm(base[a]-base[b], axis=1)
    new = np.linalg.norm(moved[a]-moved[b], axis=1)
    mask = old > .001
    ratios = new[mask] / old[mask]
    vi = a[mask][np.argmax(ratios)]
    return {"maxRatio":float(ratios.max()), "p99":float(np.percentile(ratios, 99)),
            "over150pct":int(np.sum(ratios > 1.5)), "under50pct":int(np.sum(ratios < .5)),
            "n":len(ratios), "worstRestVertex":int(vi), "restWorld":base[vi].round(4).tolist()}


def render(directory, fmt, angle, label):
    scene = bpy.context.scene
    if not scene.camera:
        cam = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
        scene.collection.objects.link(cam)
        scene.camera = cam
        for n, direction, power in [("Key", (2,-3,4), 190), ("Fill",(-2,-2,1), 105), ("Rim", (0,3,3), 140)]:
            lamp = bpy.data.lights.new(n, "AREA")
            lamp.energy, lamp.shape, lamp.size = power, "DISK", 4.
            source = bpy.data.objects.new(n, lamp)
            scene.collection.objects.link(source)
            source.location = direction
            source.rotation_euler = (Vector((0,0,.9))-source.location).to_track_quat("-Z","Y").to_euler()
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 4 if fmt == "blend" else 14
    scene.cycles.use_denoising = fmt != "blend"
    scene.cycles.denoiser = "OPENIMAGEDENOISE"
    scene.render.resolution_x, scene.render.resolution_y = 840, 1100
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    if not scene.world or scene.world.name != "Grey-blue":
        scene.world = bpy.data.worlds.new("Grey-blue")
        scene.world.color = (.095,.12,.18)
        if scene.world.node_tree:
            scene.world.node_tree.nodes["Background"].inputs[0].default_value = (.055, .075, .14, 1)
    scene.render.film_transparent = False
    cam = scene.camera
    cam.scale = (1, 1, 1)
    cam.data.type, cam.data.ortho_scale = "ORTHO", 1.81
    center = Vector((.015, .105, HEIGHT/2))
    a = math.radians(angle)
    v = Vector((math.sin(a), -math.cos(a), 0))
    cam.location = center + v*4
    cam.rotation_euler = (-v).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = str(directory / f"{fmt}-{label}.png")
    bpy.ops.render.render(write_still=True)


def turntable(directory, objects, label):
    # Render three real evaluated meshes from one pose in a single scene.
    # No pixel compositing or edits to the source.
    scene = bpy.context.scene
    deps = bpy.context.evaluated_depsgraph_get()
    meshes = [bpy.data.meshes.new_from_object(o.evaluated_get(deps)) for o in objects.values()]
    copies = []
    for offset, azimuth in ((-1.21,0), (0,-90), (1.21,180)):
        for mesh in meshes:
            obj = bpy.data.objects.new("Inspection", mesh)
            scene.collection.objects.link(obj)
            obj.matrix_world = (Matrix.Translation((offset,0,0)) @
                                Matrix.Rotation(math.radians(azimuth),4,"Z") @
                                Matrix.Translation((0,-.1,0)))
            copies.append(obj)
    for obj in objects.values():
        obj.hide_render = True
    cam = scene.camera
    cam.location = (0,-4,HEIGHT/2)
    cam.rotation_euler = (math.pi/2,0,0)
    cam.data.ortho_scale = 3.72
    scene.render.resolution_x, scene.render.resolution_y = 2050, 1030
    scene.render.filepath = str(directory / f"{label}-views.png")
    bpy.ops.render.render(write_still=True)
    for obj in copies:
        bpy.data.objects.remove(obj, do_unlink=True)
    for mesh in meshes:
        bpy.data.meshes.remove(mesh)
    for obj in objects.values():
        obj.hide_render = False


def hands(directory, neutral, labels):
    scene = bpy.context.scene
    left = neutral[BODY][labels == "LeftHand"]
    right = neutral[BODY][labels == "RightHand"]
    assert len(left) == len(right) == 403
    assert np.max(np.abs(left * (-1., 1., 1.) - right)) < .00001
    scene.render.resolution_x, scene.render.resolution_y = 620, 620
    cam = scene.camera
    cam.data.ortho_scale = .205
    for side, sign, vertices in (("left",1,left), ("right",-1,right)):
        normal = Vector((.80*sign, -.27, .52)).normalized()
        cam.location = Vector(vertices.mean(0)) + normal*3
        cam.rotation_euler = (-normal).to_track_quat("-Z","Y").to_euler()
        scene.render.filepath = str(directory / ("hand-" + side + ".png"))
        bpy.ops.render.render(write_still=True)


def compare_front(neutral):
    """Orthographic extents in meters, measured on each re-imported mesh.

    The ground silhouette below 10 cm contains only footwear and hem. Horns
    are the top vertices of the two halves of the body. Do not rely on vertex
    order or the Blender-only per-point labels surviving FBX/GLB import.
    """
    body = neutral[BODY]
    halves = [body[body[:, 0]*sign > 0] for sign in (1, -1)]
    wings = [neutral[k] for k in ("Wing_L", "Wing_R")]
    horns = np.array([half[np.argmax(half[:, 2])] for half in halves])
    crests = np.array([wing[np.argmax(wing[:, 2])] for wing in wings])
    tips = np.array([np.min(wing[:, 2]) for wing in wings])
    values = {"wingSpan": np.ptp(np.concatenate(wings)[:, 0]),
              "tipHeight": tips.mean(), "crestHeight": crests[:, 2].mean(),
              "crestSpan": np.ptp(crests[:, 0]),
              "hemWidth": np.ptp(body[body[:, 2] <= .1, 0]),
              "hornSpan": np.ptp(horns[:, 0])}
    assert np.ptp(tips) < .005 and np.ptp(crests[:, 2]) < .005, (tips, crests)
    out = {}
    for key, value in values.items():
        target = HEIGHT*FRONT[key]/FRONT["stature"]
        error = float(value)-target
        out[key] = {"target": target, "actual": float(value), "error": error}
        assert abs(error) < .015, (key, value, target)
    return out


def run(folder):
    assert digest(folder/"source.blend") == SOURCE_HASH
    manifest = json.loads((folder/PACK/"character.json").read_text(encoding="utf8"))
    fbx = folder/PACK/manifest["model"]["relativePath"]
    assert digest(fbx) == manifest["model"]["sha256"]
    unity = json.loads((folder/"unity47.json").read_text(encoding="utf8"))
    assert unity["modelSha256"] == digest(folder/unity["modelRelativePath"]) == digest(fbx)
    assert unity["textureSha256"] == digest(folder/unity["textureRelativePath"])
    assert unity["slots"]["manifestSha256"] == digest(folder/PACK/"character.json")
    assert len({b["humanName"] for b in unity["humanBones"]}) == 51
    assert all(b["boneName"] in build_bones() for b in unity["humanBones"])
    assert {m["name"] for m in unity["materials"]} == set(SLOTS) | {"WD_Wing", "WD_Ivory"}
    jpg = (fbx.parent/"GPT_Color.jpg").read_bytes()
    assert jpg in fbx.read_bytes() and jpg in (folder/"WhiteDragon.glb").read_bytes()
    checks = folder/"checks"
    trial = 1
    while checks.exists() and any(checks.iterdir()):
        trial += 1
        checks = folder / ("checks-%02d" % trial)
    checks.mkdir(exist_ok=True)
    binding = json.loads((folder/"binding.json").read_text(encoding="utf8"))
    fitted = binding.get("fitVersion") == 4
    if fitted:
        assert binding["guideSha256"] == VIEW_HASH and binding["guidePixels"] == FRONT
    reference_xyz, labels = reference(folder, fitted)
    report = {}
    for fmt in ("blend", "glb", "fbx"):
        rig, objects = load(folder, fmt, checks)
        set_pose(rig, [])
        summary = weights(rig, objects)
        neutral = positions(objects)
        if fmt == "blend":
            deviation = max(float(np.max(np.linalg.norm(neutral[k]-reference_xyz[k], axis=1))) for k in objects)
            summary["bindDeviationMeters"] = deviation
            assert deviation < .00001, deviation
        lo, hi = neutral[BODY].min(0), neutral[BODY].max(0)
        assert abs(lo[2]) < .0001 and abs(hi[2]-HEIGHT) < .0001, (fmt,lo,hi)
        summary["heightMeters"] = float(hi[2]-lo[2])
        if fitted:
            summary["frontMeters"] = compare_front(neutral)
        summary["independent"] = check_independent(rig, objects, neutral)
        for label, pose, angles in [
            ("rest", [], [0,90,180]), ("stand", RELAX, [0,90,180]),
            ("reach", REACH, [0, 55]), ("step", STEP, [0,90])]:
            set_pose(rig, pose)
            xyz = positions(objects)
            summary[label] = stretch(objects[BODY], neutral[BODY], xyz[BODY])
            print(fmt, label, summary[label], flush=True)
            assert summary[label]["p99"] < 1.2 and summary[label]["maxRatio"] < 1.5, summary[label]
            if fmt == "blend":
                contacts = contact_counts(objects, xyz, labels, roots=fitted)
                if fitted:
                    for wing in ("Wing_L", "Wing_R"):
                        assert contacts[wing+"/"+wing+"_Root"] > 0, (label, wing)
                        assert contacts["torso/"+wing+"_Root"] > 0, (label, wing)
                summary[label]["triangleContacts"] = contacts
            if fmt != "blend":
                angles = [0] if label == "stand" else []
            for angle in angles:
                render(checks, fmt, angle, f"{label}-{angle}")
            if fmt == "blend" and label in ("stand","rest"):
                turntable(checks, objects, label)
                if label == "rest":
                    hands(checks, neutral, labels)
        report[fmt] = summary
        write(checks/"verification.json", report)
    print("PASS: Blender project, GLB and FBX; deformation probes only")


if __name__ == "__main__":
    args = argparse.ArgumentParser()
    args.add_argument("folder", type=Path)
    run(args.parse_args(sys.argv[sys.argv.index("--")+1:]).folder.resolve())
