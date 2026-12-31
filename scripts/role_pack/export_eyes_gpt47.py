"""Local v4 -> v5 White Dragon socket study. Blender 5.1 offline only.

blender -b --factory-startup --disable-autoexec --offline-mode --python-exit-code 1
  -P scripts/role_pack/export_eyes_gpt47.py -- <v4> <HD three-view> <v5>
Reopen the FBX, compare its actual color stream, and test eye bones and blink.
No player, production installation, network, or Unity invocation.
"""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import sys

import bpy
from mathutils import Matrix, Vector
import numpy as np
from io_scene_fbx import parse_fbx

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import eyes_gpt47 as eye
import rig_gpt47 as rig


BASE = "2f4d1bc553ad3c89137ae94fd52d3db8f221788522aca8bb051901874835ca5d"
BLINK = "まばたき"
PAINT = "COLOR"
TINTED = ("WD_Eye", "WD_Lid", "WD_Lash")
GLOBES = {side: name+"EyeGlobe" for side, name in eye.SIDES.items()}


def read(path):
    return json.loads(path.read_text(encoding="utf8"))


def alignment(folder):
    """Recover the v4 hand repair permutation and exact upper-head transform.
    v4 fits the entire face by a similarity about the horn-tip height.
    The unmodified original hand vertices are never rewritten in v4 or v5.
    """
    bpy.ops.wm.open_mainfile(filepath=str(folder/"source.blend"), load_ui=False, use_scripts=False)
    body = bpy.data.objects[eye.BODY]
    source = rig.points(body)
    labels, _ = rig.regions(body, source)
    keep = np.flatnonzero(labels != "RightHand")
    ids = dict(zip(map(int, keep), range(len(keep))))
    assert len(keep) == len(source)-278
    scale = 1000*rig.HEIGHT/np.ptp(source[:, 2])
    basis = (Matrix.Translation((0., 0., .10*rig.HEIGHT)) @ Matrix.Scale(.90*scale, 4)
             @ Matrix.Rotation(-math.pi/2, 4, "Z")
             @ Matrix.Translation((-.112, .012, -source[:, 2].min()*.001)))
    expected = {ids[i]: basis @ eye.world(source[i]) for i in
                [9063, 8997, 21478]+eye.RIMS[1]+eye.RIMS[-1]}
    return basis, ids, expected


def add_bones(arm, basis):
    bpy.ops.object.select_all(action="DESELECT")
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bones = arm.data.edit_bones
    for side, label in eye.SIDES.items():
        assert label+"Eye" not in bones
        b = bones.new(label+"Eye")
        b.parent = bones["Head"]
        b.use_connect = False
        b.head = basis @ eye.world(eye.center(side))
        b.tail = basis @ eye.world(eye.center(side)+(12., 0., 0.))
        b.align_roll(Vector((0., 0., 1.)))
    bpy.ops.object.mode_set(mode="OBJECT")


def build(folder, guide):
    basis, ids, expected = alignment(folder)
    bpy.ops.wm.open_mainfile(filepath=str(folder/"WhiteDragon.blend"), load_ui=False, use_scripts=False)
    bpy.context.preferences.filepaths.save_version = 0
    body = bpy.data.objects[eye.BODY]
    body.data.name = eye.BODY
    arm = body.find_armature()
    assert arm and len(arm.data.bones) == 93
    assert np.allclose(np.asarray(arm.matrix_world), np.eye(4))
    assert np.allclose(np.asarray(body.matrix_world), np.eye(4))
    assert len(body.data.vertices) == 27119 and len(body.data.materials) == 7
    deviation = max((body.data.vertices[i].co-p).length for i, p in expected.items())
    assert deviation < .000002, deviation
    def existing_vertices(excluded):
        return Counter((tuple(v.co), tuple((i.group, i.weight) for i in v.groups))
                       for v in body.data.vertices if v.index not in excluded)

    removed = set.union(*(eye.socket_region(body.data, s, ids) for s in eye.SIDES))
    retained = existing_vertices(removed)
    colors = eye.palette(guide)
    for name in ("Lid", "Lash", "Iris", "Sclera"):
        eye.material(name)
    rims = eye.carve(body, colors, ids, basis.inverted(), synchronized=True)
    assert not retained-existing_vertices(set()), "Unexpected alteration outside sockets"
    for name in ("Lid", "Lash"):
        bpy.data.materials[name].name = "WD_"+name
    add_bones(arm, basis)
    paint = eye.material("WD_Eye")
    for side, name in GLOBES.items():
        obj = eye.globe(arm, side, colors)
        assert obj.name == name
        mesh = obj.data
        mesh.name = name
        pivot = eye.world(eye.center(side))
        rest = (Matrix.Rotation(math.radians(side*eye.REST_YAW), 4, "Z")
                @ Matrix.Rotation(math.radians(eye.REST_TILT), 4, "Y"))
        # Keep the eye bones in neutral anatomical rest. Bake only the pupil's
        # optical axis into the globe so Unity can drive from identity.
        mesh.transform(basis @ Matrix.Translation(pivot) @ rest @ Matrix.Translation(-pivot))
        mesh.materials.clear()
        mesh.materials.append(paint)
        obj.parent = arm
    objects = [body]+[bpy.data.objects[n] for n in sorted(rig.MESHES-{eye.BODY})]
    objects.extend(bpy.data.objects[n] for n in GLOBES.values())
    bpy.context.view_layer.update()
    return basis, rims, arm, objects, deviation


def colors_for(mesh, name):
    layer = mesh.color_attributes[name]
    rgba = np.empty(4*len(layer.data), dtype="f")
    layer.data.foreach_get("color", rgba)
    rgba = rgba.reshape(-1, 4)
    if layer.domain == "POINT":
        iv = np.empty(len(mesh.loops), dtype=np.int32)
        mesh.loops.foreach_get("vertex_index", iv)
        rgba = rgba[iv]
    assert len(rgba) == len(mesh.loops)
    return rgba


def prepare_colors(obj):
    """One sRGB RGB + linear alpha stream. Alpha is the artwork blend mask
    on the main body's original slot only, never material transparency.
    """
    mesh = obj.data
    if obj.name == eye.BODY:
        sizes = np.empty(len(mesh.polygons), dtype=np.int32)
        indices = sizes.copy()
        mesh.polygons.foreach_get("loop_total", sizes)
        mesh.polygons.foreach_get("material_index", indices)
        slots = np.repeat(indices, sizes)
        src = colors_for(mesh, eye.LAYER)
        blend = colors_for(mesh, "RimBlend")
        rgba = np.zeros_like(src)
        rgba[slots == 0] = blend[slots == 0]
        rgba[slots >= 7] = src[slots >= 7]
    elif obj.name in GLOBES.values():
        rgba = colors_for(mesh, eye.LAYER)
    else:
        rgba = None
    for attr in list(mesh.color_attributes):
        mesh.color_attributes.remove(attr)
    if rgba is None:
        return None
    assert np.all(np.isfinite(rgba)) and np.min(rgba) >= 0 and np.max(rgba) <= 1.
    layer = mesh.color_attributes.new(name=PAINT, type="FLOAT_COLOR", domain="CORNER")
    layer.data.foreach_set("color", rgba.ravel())
    mesh.color_attributes.active_color_index = 0
    mesh.color_attributes.render_color_index = 0
    return rgba


def portable(objects, folder):
    original = next(i for i in bpy.data.images if i.packed_file and i.size[0] == 4096)
    jpeg = folder/"GPT_Color.jpg"
    jpeg.write_bytes(original.packed_file.data)
    image = bpy.data.images.load(str(jpeg), check_existing=False)
    mapped, expected = {}, {}
    for obj in objects:
        rgba = prepare_colors(obj)
        if rgba is not None:
            expected[obj.name] = rgba
        for slot in obj.material_slots:
            key = "WD_Eye" if obj.name in GLOBES.values() else slot.material.name
            if obj.name.startswith("Wing"):
                key = "WD_Ivory" if obj.name.endswith("Root") else "WD_Wing"
            if key not in mapped:
                if key in bpy.data.materials:
                    bpy.data.materials[key].name += "_Art"
                mat = bpy.data.materials.new(key)
                if mat.node_tree is None:
                    mat.use_nodes = True
                shader = mat.node_tree.nodes["Principled BSDF"]
                shader.inputs["Roughness"].default_value = .82
                if key in TINTED:
                    shader.inputs["Base Color"].default_value = (1., 1., 1., 1.)
                elif key == "WD_Ivory":
                    shader.inputs["Base Color"].default_value = (.84, .78, .91, 1.)
                else:
                    tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
                    tex.image = image
                    mat.node_tree.links.new(tex.outputs["Color"], shader.inputs["Base Color"])
                mapped[key] = mat
            slot.material = mapped[key]
    assert set(mapped) == set(rig.SLOTS) | set(TINTED) | {"WD_Ivory", "WD_Wing"}
    return expected


def fbx_export(arm, objects, file):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects+[arm]:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.export_scene.fbx(
        filepath=str(file), use_selection=True, object_types={"ARMATURE", "MESH"},
        add_leaf_bones=False, use_armature_deform_only=True, use_mesh_modifiers=False,
        bake_anim=False, mesh_smooth_type="OFF", axis_forward="-Z", axis_up="Y",
        path_mode="COPY", embed_textures=True, apply_scale_options="FBX_SCALE_UNITS",
        colors_type="SRGB", prioritize_active_color=True)
    assert file.with_name("GPT_Color.jpg").read_bytes() in file.read_bytes()

def set_pose(arm, body, yaw, pitch, blink):
    # The camera looks along +X in the source coordinate convention.
    # In the v4 rig it looks along -Y, so pitch is about the rig's X axis.
    rotation = Matrix.Rotation(math.radians(yaw), 3, "Z") @ Matrix.Rotation(math.radians(-pitch), 3, "X")
    for prefix in eye.SIDES.values():
        bone = arm.pose.bones[prefix+"Eye"]
        basis = (arm.matrix_world @ bone.bone.matrix_local).to_quaternion().to_matrix()
        bone.rotation_mode = "QUATERNION"
        bone.rotation_quaternion = (basis.inverted() @ rotation @ basis).to_quaternion()
    body.data.shape_keys.key_blocks[BLINK].value = blink
    bpy.context.view_layer.update()


def encoded(file, expected):
    """Check actual FBX doubles, not just Blender exporter settings."""
    tree, version = parse_fbx.parse(str(file))
    nodes = next(n for n in tree.elems if n.id == b"Objects").elems

    def title(n):
        return n.props[1].split(b"\0")[0].decode("utf8")

    order = [title(n) for n in nodes if n.id == b"Model" and n.props[2] == b"Mesh"]
    assert order[0] == eye.BODY, order
    shapes = [title(n) for n in nodes if n.id == b"Geometry" and n.props[2] == b"Shape"]
    assert shapes == [BLINK], shapes
    samples = {}
    for geometry in (n for n in nodes if n.id == b"Geometry"):
        for layer in (n for n in geometry.elems if n.id == b"LayerElementColor"):
            name = title(geometry)
            assert name not in samples
            contents = {k.id:k.props[0] for k in layer.elems}
            table = np.array(contents[b"Colors"]).reshape(-1, 4)
            encoded_values = table[np.asarray(contents[b"ColorIndex"])]
            original = expected[name]
            assert original.shape == encoded_values.shape
            rgb = original[:, :3]
            gamma = np.where(rgb <= .0031308, 12.92*rgb, 1.055*rgb**(1./2.4)-.055)
            error = float(np.max(np.abs(gamma-encoded_values[:, :3])))
            alpha_error = float(np.max(np.abs(original[:, 3]-encoded_values[:, 3])))
            assert error < .0002 and alpha_error < .000001, (name, error, alpha_error)
            samples[name] = {"count": len(original), "sRGBError": error, "alphaError": alpha_error,
                             "firstEncoded": encoded_values[0].tolist(), "firstLinear": original[0].tolist()}
    assert set(samples) == set(expected)
    return {"fbxVersion": version, "order": order, "shapes": shapes, "colors": samples}


def slot_alpha(obj, inverse):
    mesh = obj.data
    colors = colors_for(mesh, PAINT)
    points = np.array([v.co[:] for v in mesh.vertices])
    tf = inverse @ obj.matrix_world
    source = points @ np.array(tf.to_3x3()).T+np.array(tf.translation)
    vertices = np.array([loop.vertex_index for loop in mesh.loops])
    slots = np.repeat([f.material_index for f in mesh.polygons], [f.loop_total for f in mesh.polygons])
    assert np.all(colors[(slots > 0) & (slots < 7), 3] == 0.)
    assert np.all(colors[slots >= 7, 3] == 1.)
    picked = np.unique(vertices[(slots == 0) & (colors[:, 3] > 0.)])
    face = source[picked]*1000+(0., 12., 0.)
    assert 300 < len(picked) < 1000, len(picked)
    lo, hi = face.min(0), face.max(0)
    assert np.all(lo > (119., -59., 300.)) and np.all(hi < (187., 59., 400.)), (lo, hi)
    return {"maskVertices": len(picked), "maskBoundsSource": [lo.tolist(), hi.tolist()]}


def check_skin(objects, arm):
    counts = {}
    for obj in objects.values():
        assert obj.find_armature() == arm
        previous = []
        for v in obj.data.vertices:
            weights = [i for i in v.groups if i.weight > 0]
            assert 1 <= len(weights) <= 4 and abs(sum(w.weight for w in weights)-1.) < .0001
            assert all(obj.vertex_groups[w.group].name in arm.data.bones for w in weights)
            previous.append(len(weights))
        counts[obj.name] = {"vertices": len(previous), "maxWeights": max(previous)}
    for side, name in GLOBES.items():
        obj = objects[name]
        bone = eye.SIDES[side]+"Eye"
        assert arm.data.bones[bone].parent.name == "Head"
        assert all(len(v.groups) == 1 and obj.vertex_groups[v.groups[0].group].name == bone
                   for v in obj.data.vertices)
    body = objects[eye.BODY]
    keys = body.data.shape_keys.key_blocks
    assert list(keys.keys()) == ["Basis", BLINK] and keys[BLINK].value == 0.
    moved = [v for v in body.data.vertices
             if (keys[0].data[v.index].co-keys[1].data[v.index].co).length > 1e-6]
    assert len(moved) > 1000
    assert all(len(v.groups) == 1 and body.vertex_groups[v.groups[0].group].name == "Head"
               for v in moved)
    counts[eye.BODY]["blinkVertices"] = len(moved)
    return counts


def display_graph(objects):
    # Render the re-imported FBX with one explicit texture/vertex-color mix.
    # This is a local color check, not a prediction of the Unity shader.
    seen = set()
    for obj in objects.values():
        for mat in obj.data.materials:
            if mat in seen:
                continue
            seen.add(mat)
            graph = mat.node_tree
            tex = next((n for n in graph.nodes if n.type == "TEX_IMAGE" and n.image), None)
            if tex is None:
                graph.nodes.clear()
            paint = graph.nodes.new("ShaderNodeVertexColor")
            paint.layer_name = PAINT
            surface = graph.nodes.new("ShaderNodeEmission")
            output = next((n for n in graph.nodes if n.type == "OUTPUT_MATERIAL"), None)
            output = output or graph.nodes.new("ShaderNodeOutputMaterial")
            if mat.name in TINTED:
                color = paint.outputs["Color"]
            elif mat.name == "WD_Ivory":
                color = graph.nodes.new("ShaderNodeRGB").outputs[0]
                color.default_value = (.84, .78, .91, 1.)
            else:
                assert tex is not None and tuple(tex.image.size) == (4096, 4096), mat.name
                color = tex.outputs["Color"]
                if mat.name == "WD_Body":
                    mix = graph.nodes.new("ShaderNodeMixRGB")
                    graph.links.new(paint.outputs["Alpha"], mix.inputs[0])
                    graph.links.new(color, mix.inputs[1])
                    graph.links.new(paint.outputs["Color"], mix.inputs[2])
                    color = mix.outputs[0]
            graph.links.new(color, surface.inputs["Color"])
            graph.links.new(surface.outputs[0], output.inputs["Surface"])


def render(folder, scene, basis, label, angle, scale):
    camera = scene.camera
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = scale*basis.to_scale().x
    a = math.radians(angle)
    toward = Vector((math.sin(a), -math.cos(a), 0.))
    center = basis @ eye.world((145., eye.MID, eye.HEIGHT))
    camera.location = center+toward*2.
    camera.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = str(folder/(label+".png"))
    bpy.ops.render.render(write_still=True)


def inspect(file, folder, basis, rims, expected):
    folder.mkdir()
    report = encoded(file, expected)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(file), colors_type="SRGB", use_anim=False)
    scene = bpy.context.scene
    objects = {o.name:o for o in scene.objects if o.type == "MESH"}
    assert set(objects) == set(rig.MESHES) | set(GLOBES.values())
    body = objects[eye.BODY]
    arm = body.find_armature()
    inverse = basis.inverted()
    assert set(arm.data.bones.keys()) == set(rig.build_bones()) | {"LeftEye", "RightEye"}
    assert list(body.data.materials.keys()) == list(rig.SLOTS)+["WD_Lid", "WD_Lash"]
    report["skin"] = check_skin(objects, arm)
    for name, rgba in expected.items():
        colors = colors_for(objects[name].data, PAINT)
        assert colors.shape == rgba.shape
        error = np.max(np.abs(colors-rgba), axis=0)
        assert np.max(error[:3]) <= .005 and error[3] <= .0021, (name, error)
        report["colors"][name]["linearImportMaxError"] = error.tolist()
    report["colors"][eye.BODY].update(slot_alpha(body, inverse))
    eyes = {side:objects[name] for side, name in GLOBES.items()}
    assert all(obj.data.materials.keys() == ["WD_Eye"] for obj in eyes.values())
    display_graph(objects)
    scene.camera = eye.add_object(bpy.data.cameras.new("Readback"), "Readback")
    scene.world = bpy.data.worlds.new("Local backdrop")
    scene.world.color = (.106, .126, .179)
    eye.settings(scene)
    readings = {}
    for label in ("forward", "glance", "half", "shut", "reopen", "other", "return"):
        set_pose(arm, body, *eye.CASES[label][1:])
        angles = (0, -48, 48, -90, 90) if label == "shut" else (0,)
        readings[label] = eye.inspect_pose(scene, body, eyes, rims, angles, inverse)
        if label not in ("reopen", "return"):
            render(folder, scene, basis, label, 0, .145)
        if label in ("forward", "glance", "shut"):
            render(folder, scene, basis, label+"-angle", -48, .145)
            render(folder, scene, basis, label+"-profile", -90, .145)
        if label == "forward":
            render(folder, scene, basis, "portrait", 0, .29)
    rig.write(folder/"poses.json", readings)
    eye.validate_cases(readings)
    for label in eye.SIDES.values():
        assert readings["return"][label] == readings["forward"][label]
        assert readings["other"][label]["rays"]["0"]["irisMean"] < -1.
    report["probes"] = readings
    rig.write(folder/"verification.json", report)
    return report


def metadata(original, out, fbx, arm_names, error):
    spec = read(original/"unity47.json")
    manifest = read(original/rig.PACK/"character.json")
    assert spec["packId"] == manifest["packId"] == rig.PACK
    assert spec["modelSha256"] == eye.digest(original/rig.PACK/"model"/"WhiteDragon.fbx")
    assert spec["textureSha256"] == eye.digest(fbx.with_name("GPT_Color.jpg"))
    manifest["model"]["sha256"] = spec["modelSha256"] = eye.digest(fbx)
    manifest["expressions"]["slots"]["blink"] = BLINK
    manifest["packVersion"] = "0.1.0-r47-v5"
    path = out/rig.PACK/"character.json"
    rig.write(path, manifest)
    for name in ("LeftEye", "RightEye"):
        spec["humanBones"].append({"humanName": name, "boneName": name})
    assert len({m["humanName"] for m in spec["humanBones"]}) == 53
    assert {m["boneName"] for m in spec["humanBones"]} <= set(arm_names)
    spec["slots"].update(sourceSha256=spec["modelSha256"], manifestSha256=eye.digest(path),
                         expressions=[{"slot": "blink", "morph": BLINK}])
    spec["materials"].extend({"name": name, "texture": "", "color": "#FFFFFF"} for name in TINTED)
    assert len({m["name"] for m in spec["materials"]}) == 12
    assert (out/spec["modelRelativePath"]).resolve() == fbx.resolve()
    assert eye.digest(out/spec["textureRelativePath"]) == spec["textureSha256"]
    info = {"fitVersion": 5, "source": eye.MODEL, "v4Blend": BASE, "guideSha256": eye.GUIDE,
            "joints": arm_names, "blender": bpy.app.version_string, "heightIncludingHorns": rig.HEIGHT,
            "fbx": spec["modelSha256"], "jpeg": spec["textureSha256"],
            "socketAlignmentErrorMeters": error, "globeMeshes": list(GLOBES.values()),
            "morph": BLINK, "vertexColorOnly": list(TINTED),
            "fbxColor": "sRGB RGB, linear alpha. WD_Body alpha mixes vertex RGB over texture, not opacity.",
            "limitations": ["Local Blender study; Unity humanoid, rendering and runtime not tested here.",
                            "No expression beyond bilateral blink.",
                            "Profile occluded by the supplied hair; use oblique views to see gaze."]}
    rig.write(out/"binding.json", info)
    # Publish the input manifest last, only after reading back the final FBX.
    rig.write(out/"unity47.json", spec)


def main(original, guide, out):
    if eye.digest(original/"WhiteDragon.blend") != BASE:
        raise ValueError("Expected the reviewed v4 Blender working copy")
    if eye.digest(original/"source.blend") != eye.MODEL or eye.digest(guide) != eye.GUIDE:
        raise ValueError("Expected the original 03_GPT_V2 model and HD three-view")
    if out == original or original in out.parents:
        raise ValueError("Keep the v4 input directory read-only")
    out.mkdir(parents=True, exist_ok=True)
    for entry in ("WhiteDragon.blend", "checks", rig.PACK, "binding.json", "unity47.json"):
        if (out/entry).exists():
            raise FileExistsError(out/entry)
    basis, rims, arm, objects, error = build(original, guide)
    names = list(arm.data.bones.keys())
    assert len(names) == 95
    assert objects[0].data.shape_keys.key_blocks[BLINK].value == 0.
    bpy.ops.wm.save_as_mainfile(filepath=str(out/"WhiteDragon.blend"), compress=True)
    directory = out/rig.PACK/"model"
    directory.mkdir(parents=True)
    expected = portable(objects, directory)
    fbx = directory/"WhiteDragon.fbx"
    fbx_export(arm, objects, fbx)
    report = inspect(fbx, out/"checks", basis, rims, expected)
    assert eye.digest(original/"WhiteDragon.blend") == BASE
    assert eye.digest(original/"source.blend") == eye.MODEL and eye.digest(guide) == eye.GUIDE
    metadata(original, out, fbx, names, error)
    print("PASS: FBX, Blender reimport, color and eye probes", report["skin"][eye.BODY], eye.digest(fbx))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("v4", type=Path)
    parser.add_argument("guide", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    main(args.v4.resolve(), args.guide.resolve(), args.output.resolve())
