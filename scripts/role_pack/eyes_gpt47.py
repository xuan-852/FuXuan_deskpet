"""R47 isolated socket feasibility study on the user's original dragon.

Blender -b --factory-startup --disable-autoexec --offline-mode --python-exit-code 1
  -P scripts/role_pack/eyes_gpt47.py -- MODEL.blend THREE-VIEW.png EMPTY-OUTPUT
The .blend is a local study. It has a head pivot and two eye bones, not a
complete humanoid. There is no Unity, player, bundle or production integration.
No reference artwork or rendered image is projected on the face. Two new
spherical meshes turn inside openings cut in the original head. The custom
lid topology joins the original rim and closes with two relative shape keys.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree


MODEL = "c61befb33c0cd2c15191b686cb950a459f5cc8179678f0129913134704f29c10"
GUIDE = "3f03ee1ac0d747ad43970dbfbc4b446db40ec780e21da162e9a9fdfdb3e25355"
BODY = "GPT_Body_Hair_Costume"
LAYER = "DragonPortrait"
SIDES = {1: "Left", -1: "Right"}
RADIUS = 16.65
IRIS = 7.55
REST_YAW = 3.
REST_TILT = 3.53
HEIGHT = 363.45
MID = -1.43
EYE_LAT = 20.10
CUT_LAT = 21.65
STEPS = 96

# Original source vertex order. The head includes a raised strip of baked
# lash geometry. Cut around that strip as well as the painted pupils.
RIMS = {
    -1: [8895, 8912, 8911, 8913, 8887, 9631, 9634, 9544, 9545, 9547, 9688, 9159,
         9163, 9158, 9157, 9154, 9124, 9395, 9391, 8966, 8965, 8967, 8954, 8957,
         8859, 8863, 8893, 8894],
    1: [21603, 21610, 21577, 21578, 21579, 21586, 21590, 21549, 22073, 22072,
        21996, 21997, 21986, 9751, 9248, 9218, 9213, 9212, 9240, 9204, 9413,
        21446, 21450, 21456, 21459, 21465, 21501, 21508, 21511]
}


def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def world(point):
    # Coordinates are source Blender units * 1000, with Y centered for
    # landmark editing. Preserve the original scene's size and camera.
    x, y, z = point
    return Vector((x*.001, (y-12.)*.001, z*.001))


def center(side):
    return np.array((136.87, MID+side*EYE_LAT, HEIGHT))


def rgba(c):
    return (float(c[0]), float(c[1]), float(c[2]), 1.)


def mix(a, b, fraction):
    return a+(b-a)*fraction


def tint(text):
    # Linear values for Blender. Hex anchors sampled from the supplied art.
    c = np.array([int(text[i:i+2], 16) for i in (0, 2, 4)])/255.
    return np.where(c <= .04045, c/12.92, ((c+.055)/1.055)**2.4)


def palette(guide):
    # Sample a few palette anchors from the HD drawing. Iris, lashes, skin
    # and pupils are then shaded on the 3D mesh, never pasted over the face.
    ref = bpy.data.images.load(str(guide), check_existing=False)
    assert tuple(ref.size) == (2048, 1152)
    pixels = np.empty(2048*1152*4, dtype="f")
    ref.pixels.foreach_get(pixels)
    sheet = pixels.reshape(1152, 2048, 4)[::-1, :, :3]
    values = {
        "lash": sheet[162, 364].copy(),
        "sky": sheet[166, 368].copy(),
        "pale": sheet[170, 372].copy(),
        "white": sheet[168, 364].copy(),
        "blush": sheet[160, 358].copy(),
    }
    bpy.data.images.remove(ref)
    return values


def material(name):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    nodes = mat.node_tree.nodes
    nodes.clear()
    paint = nodes.new("ShaderNodeVertexColor")
    paint.layer_name = LAYER
    paint.location.x = -320
    light = nodes.new("ShaderNodeEmission")
    surface = nodes.new("ShaderNodeOutputMaterial")
    surface.location.x = 260
    mat.node_tree.links.new(paint.outputs["Color"], light.inputs["Color"])
    mat.node_tree.links.new(light.outputs[0], surface.inputs["Surface"])
    mat.diffuse_color = (.84, .74, .80, 1)
    return mat


def add_object(data, name):
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def eye_armature():
    arm = add_object(bpy.data.armatures.new("EyeStudy"), "EyeStudy")
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    head = arm.data.edit_bones.new("Head")
    head.head, head.tail = world((94, MID, 320)), world((94, MID, 401))
    head.use_deform = False
    for side, prefix in SIDES.items():
        bone = arm.data.edit_bones.new(prefix+"Eye")
        bone.parent = head
        bone.head = world(center(side))
        bone.tail = world(center(side)+(12, 0, 0))
    bpy.ops.object.mode_set(mode="OBJECT")
    arm.show_in_front = False
    arm.data.display_type = "STICK"
    return arm


def iris_shading(y, z, fraction, colors):
    # Spherical iris with a dark limbal ring and a soft lavender crescent.
    # A few tiny embedded highlights follow the mesh like drawn catchlights.
    h = np.clip(.49-z*.067, 0., 1.)
    wine = mix(colors["lash"], tint("413653"), .56)
    lavender = mix(colors["sky"], tint("7869ac"), .77)
    base = mix(wine, lavender, min(1., h**2.02*2.94))
    base = mix(base, mix(colors["pale"], tint("bdb2f0"), .53), max(0., h*2.-1.))
    r = math.hypot(y, z)
    if fraction < .315:
        base = mix(tint("342941"), tint("685a81"), h)
    elif fraction < .36:
        base = mix(tint("554364"), base, .32)
    elif fraction > .91:
        base = mix(base, wine, (.88-.56*h)*(.75 if fraction < .97 else 1.))
    else:
        base *= 1.+.023*math.sin(33*math.atan2(y, z))*min(1., r*.25)
    light = .99*math.exp(-((y+2.9)**2+(z-1.30)**2)/.26)
    light += .73*math.exp(-((y-2.5)**2+(z-.75)**2)/.115)
    light += .58*math.exp(-((y-1.35)**2+(z+3.4)**2)/.33)
    return mix(base, np.ones(3), min(1., 1.55*light))


def globe(arm, side, colors):
    # Each eye is a closed, rigid 3D globe. The iris and pupil are concentric
    # rings in the same watertight topology as the sclera, with a shallow
    # iris depression. There is no second surface floating in front.
    name = SIDES[side]+"Eye"
    pivot = center(side)
    n = 120
    coords, shading, faces, slots = [], [], [], []

    def vertex(offset, color):
        coords.append(world(pivot+offset))
        shading.append(rgba(color))

    def join(a, b, tag):
        for j in range(n):
            faces.append((a+j, b+j, b+(j+1)%n, a+(j+1)%n))
            slots.append(tag)

    angles = np.arange(n)*2*math.pi/n
    vertex((RADIUS-.28, 0., 0.), tint("342941"))
    levels = sorted(set(np.arange(.025, 1.001, .025).round(4)) | {.315, .342, .91, .933, .995})
    for f in levels:
        start = len(coords)
        for a in angles:
            radius = IRIS*f
            k = max(0., 1.-(f-.32)/.42)
            y = radius*math.cos(a)*(1.-.41*min(k, 1.))
            z = radius*math.sin(a)
            x = math.sqrt(RADIUS**2-y*y-z*z)-.28*(1.-f*f)
            vertex((x, y, z), iris_shading(y, z, f, colors))
        if start == 1:
            faces.extend([(0, 1+j, 1+(j+1)%n) for j in range(n)])
            slots.extend([1]*n)
        else:
            join(start-n, start, 1)
    start_angle = math.asin((IRIS+.03)/RADIUS)
    for phi in np.linspace(start_angle, math.pi, 63)[:-1]:
        start = len(coords)
        r = RADIUS*math.sin(phi)
        for a in angles:
            z = r*math.sin(a)
            top = np.clip((z+1.5)*.16, 0., 1.)
            color = mix(colors["white"], tint("c8bfd6"), .60*top+.09)
            vertex((RADIUS*math.cos(phi), r*math.cos(a), z), color)
        join(start-n, start, 0)
    end = len(coords)
    vertex((-RADIUS, 0., 0.), colors["white"])
    faces.extend([(end, end-n+(j+1)%n, end-n+j) for j in range(n)])
    slots.extend([0]*n)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(coords, [], faces)
    mesh.update()
    mesh.materials.append(bpy.data.materials["Sclera"])
    mesh.materials.append(bpy.data.materials["Iris"])
    mesh.polygons.foreach_set("material_index", np.asarray(slots, dtype=np.int32))
    paint = mesh.color_attributes.new(name=LAYER, type="FLOAT_COLOR", domain="POINT")
    paint.data.foreach_set("color", np.asarray(shading, dtype="f").ravel())
    bm = bmesh.new()
    bm.from_mesh(mesh)
    assert all(e.is_manifold and e.is_contiguous for e in bm.edges)
    bm.free()
    obj = add_object(mesh, name+"Globe")
    obj.vertex_groups.new(name=name).add(list(range(len(coords))), 1., "REPLACE")
    obj.modifiers.new("Ocular pivot", "ARMATURE").object = arm
    return obj

def lid_point(side, theta, row, closed):
    u = math.cos(theta)
    s = math.sin(theta)
    top = s >= 0.
    # The outer corner sits higher than the tear duct. Upper and lower
    # lids move to a shared arc on the globe, maintaining both canthi.
    v = abs(s)**1.37
    edge = HEIGHT+.55*u-.04
    opened = edge+v*((2.76+.45*u) if top else -6.23)
    seal = edge-2.00*(1.-u*u)
    z0 = seal if closed else opened
    y0 = CUT_LAT+11.75*u
    yo, zo = CUT_LAT+14.10*u, HEIGHT+9.35*s
    # Root of the lashes has a thickness in local units. Its width does
    # not stretch with a closing lid. Beyond it the upper fold eases out.
    width = (1.34+.86*u if top else .14)*v
    sign = 1. if top else -1.
    y1 = y0+.20*u
    z1 = z0+sign*width
    if row < 2:
        y, z = mix(y0, y1, row), mix(z0, z1, row)
        t = 0.
    else:
        t = (row-1)/8
        y, z = mix(y1, yo, t), mix(z1, zo, t)
    x0 = center(side)[0]
    dz, dy = z-HEIGHT, y-EYE_LAT
    orbital = x0+math.sqrt(max(0., (RADIUS+.77)**2-dz*dz-dy*dy))
    target = 154.09-.364*(yo-CUT_LAT)-.010*(yo-CUT_LAT)**2+.15*(zo-HEIGHT)
    start = x0+math.sqrt((RADIUS+.77)**2-(z0-HEIGHT)**2-(y0-EYE_LAT)**2)
    x = max(orbital, mix(start, target, t))+.11*v*(1.-t)
    return np.array((x, MID+side*y, z))


def lid_color(theta, row, colors):
    s = math.sin(theta)
    u = math.cos(theta)
    skin = tint("f5e2e4")
    if row < 2:
        if s > 0:
            return mix(tint("322337"), colors["lash"], .17+.36*(1-u))
        return mix(tint("704d68"), colors["blush"], .75-.17*u)
    t = (row-1)/8
    shadow = mix(colors["blush"], tint("cd96a7"), .35)
    shade = mix(skin, shadow, math.exp(-t*4.)*(.54 if s > 0 else .34))
    if row == 4 and s > 0:
        return mix(shade, tint("925d72"), (1.-u*u)*.14)
    return shade


def socket_region(mesh, side, ids):
    adj = [set() for _ in mesh.vertices]
    for a, b in (edge.vertices for edge in mesh.edges):
        adj[a].add(b)
        adj[b].add(a)
    stop = {ids[i] for i in RIMS[side]}
    buf = [ids[8997 if side < 0 else 21478]]
    visited = set(buf)
    for i in buf:
        for j in adj[i]:
            if j not in stop and j not in visited:
                buf.append(j)
                visited.add(j)
    assert len(visited) == (131 if side < 0 else 130)
    return visited


def stitch(rim, ring, side, to_source, add_face):
    # The rim has 28 or 29 irregularly spaced vertices and one concave notch.
    # Find the shortest strip with positive projected areas, keeping the
    # original border exactly fixed rather than sorting it by angle.
    def position(v):
        x, y, z = (to_source @ v.co)*1000
        return x, side*(y+12.-MID), z
    first = min(range(len(rim)), key=lambda i:position(rim[i])[1])
    rim = rim[first:]+rim[:first]
    n, m = len(ring), len(rim)
    ring = ring[n//2:]+ring[:n//2]
    outer, inner = rim+[rim[0]], ring+[ring[0]]
    coordinates = {v:position(v) for v in outer+inner}
    score, previous = {(0, 0):0.}, {}
    for i in range(n+1):
        for j in range(m+1):
            if (i, j) not in score:
                continue
            v, w = inner[i], outer[j]
            ax, ay, az = coordinates[v]
            bx, by, bz = coordinates[w]
            cost = score[(i, j)]+(bx-ax)**2+(by-ay)**2+(bz-az)**2
            for node, edge in (((i+1, j), inner), ((i, j+1), outer)):
                k = node[0] if edge is inner else node[1]
                if k >= len(edge):
                    continue
                _, cy, cz = coordinates[edge[k]]
                if (by-ay)*(cz-az)-(bz-az)*(cy-ay) <= .00001:
                    continue
                if cost < score.get(node, math.inf):
                    score[node] = cost
                    previous[node] = ((i, j), (v, w, edge[k]))
    cursor = n, m
    while cursor != (0, 0):
        cursor, triangle = previous[cursor]
        add_face(triangle, 1)


def face_color(y, z):
    # Retain the location and curvature of the original lip seam. Suppress
    # dark atlas fragments beside it and shade the nose without black flecks.
    a = abs(y-MID)
    blush = math.exp(-((a-24.)/11.)**2-((z-349.)/6.1)**2)
    center_light = math.exp(-(a/15.)**2-((z-348.)/18.)**2)
    base = mix(tint("f5e2e4"), tint("ffece9"), center_light*.63)
    base = mix(base, tint("f1bbc0"), .30*blush)
    nose = math.exp(-(a/1.72)**2-((z-343.)/1.28)**2)
    base = mix(base, tint("bd8186"), .28*nose)
    line = math.exp(-(a/4.85)**4-((z-332.27-.006*a*a)/.36)**2)
    base = mix(base, tint("a35e67"), .82*line)
    return base, .985


def blend_boundary(mesh, bm, rims, to_source, lip):
    # Follow surface edges from the incision. The hair and the chin are
    # connected further round the head, so exclude them by depth as well.
    import heapq
    layer = bm.loops.layers.float_color.new("RimBlend")
    for f in bm.faces:
        for corner in f.loops:
            corner[layer] = (0., 0., 0., 0.)
    queue = []
    best = {}
    for rim in rims.values():
        for v in rim:
            best[v] = 0.
            heapq.heappush(queue, (0., v.index, v))
    while queue:
        cost, _, v = heapq.heappop(queue)
        if cost > best[v]:
            continue
        for edge in v.link_edges:
            w = edge.other_vert(v)
            distance = cost+1000.*((to_source @ w.co)-(to_source @ v.co)).length
            if distance < min(14., best.get(w, 14.)):
                best[w] = distance
                heapq.heappush(queue, (distance, w.index, w))
    best.setdefault(lip, 15.)
    cheeks = [lip]
    seen = {lip}
    for v in cheeks:
        for edge in v.link_edges:
            w = edge.other_vert(v)
            if w in seen:
                continue
            seen.add(w)
            x, y, z = (to_source @ w.co)*1000.
            a = abs(y+12.-MID)
            if 308 < z < 366 and a < 43 and 130 < x < 172-.60*a:
                cheeks.append(w)
                best.setdefault(w, 15.)
    assert 390 < len(cheeks) < 460
    cheeks = set(cheeks)
    for v, d in best.items():
        x, y, z = (to_source @ v.co)*1000.
        y += 12.
        radius = 13.7 if abs(y-MID) < 10 else 10.
        t = min(1., d/radius)
        mask = 1-t*t*(3.-2.*t)
        color, keep = face_color(y, z)
        if v in cheeks:
            visibility = min(1., max(0., (x-132.)/10.))
            mask = max(mask, keep*visibility)
        for corner in v.link_loops:
            corner[layer] = (*color, mask)
    graph = mesh.materials[0].node_tree
    source = graph.nodes.get("Emission").inputs["Color"]
    current = source.links[0].from_socket
    blend = graph.nodes.new("ShaderNodeMixRGB")
    values = graph.nodes.new("ShaderNodeVertexColor")
    values.layer_name = "RimBlend"
    graph.links.new(values.outputs["Alpha"], blend.inputs[0])
    graph.links.new(current, blend.inputs[1])
    graph.links.new(values.outputs["Color"], blend.inputs[2])
    graph.links.new(blend.outputs[0], source)


def add_lashes(bm, side, local, rgb, close_positions, slot):
    # Tapered lash bundles grow out of the moving upper lash line. Their bases
    # follow the two lids, so even a half blink still has connected lashes.
    for j, length, lift, width in [(6, 4.10, 1.31, .65), (9, 3.33, 1.60, .39),
                                   (12, 2.42, 1.64, .18), (15, 1.72, 1.38, .08)]:
        theta = math.tau*j/STEPS
        origins = [mix(lid_point(side, theta, 0, state),
                       lid_point(side, theta, 1, state), .55) for state in (False, True)]
        circles = []
        segments = 8
        for t in [0., .22, .48, .72, .92]:
            ring = []
            radius = width*(1.-.99*t**1.5)
            for a in np.arange(segments)*math.tau/segments:
                delta = (.18+1.8*t+.32*radius*math.cos(a), side*length*t,
                         lift*(.56*t+.44*t*t)+radius*math.sin(a))
                v = bm.verts.new(local @ world(origins[0]+delta))
                close_positions.append((v, local @ world(origins[1]+delta)))
                rgb[v] = mix(tint("37253f"), tint("684055"), t*.5)
                ring.append(v)
            circles.append(ring)
        apex = (1.98, side*length, lift)
        tip = bm.verts.new(local @ world(origins[0]+apex))
        close_positions.append((tip, local @ world(origins[1]+apex)))
        rgb[tip] = tint("684055")
        polygons = [tuple(circles[0])]
        last = circles[-1]
        polygons.extend((last[(k+1)%segments], last[k], tip) for k in range(segments))
        for a, b in zip(circles, circles[1:]):
            for k in range(segments):
                l = (k+1)%segments
                polygons.append((a[l], a[k], b[k], b[l]))
        for poly in polygons:
            face = bm.faces.new(poly if side > 0 else tuple(reversed(poly)))
            face.material_index = slot+2
            for corner in face.loops:
                corner[bm.loops.layers.float_color[LAYER]] = rgba(rgb[corner.vert])


def carve(body, colors, ids=None, to_source=None, synchronized=False):
    mesh = body.data
    assert not mesh.shape_keys
    if ids is None:
        assert len(mesh.vertices) == 26994 and len(mesh.materials) == 1
        ids = range(len(mesh.vertices))
    if to_source is None:
        to_source = body.matrix_world
    if mesh.materials[0].users > 1:
        mesh.materials[0] = mesh.materials[0].copy()
    slot = len(mesh.materials)-1
    mesh.materials.append(bpy.data.materials["Lid"])
    mesh.materials.append(bpy.data.materials["Lash"])
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    lip = bm.verts[ids[9063]]
    rims = {side: [bm.verts[ids[i]] for i in order] for side, order in RIMS.items()}
    remove = set.union(*(socket_region(mesh, side, ids) for side in SIDES))
    bmesh.ops.delete(bm, geom=[bm.verts[i] for i in remove], context="VERTS")
    blend_boundary(mesh, bm, rims, to_source, lip)
    paint = bm.loops.layers.float_color.new(LAYER)
    local = to_source.inverted()
    keys = {}
    for side, rim in rims.items():
        assert all(bm.edges.get((v, w)).is_boundary
                   for v, w in zip(rim, rim[1:]+rim[:1]))
        close_positions = []
        rgb = {}
        for v in rim:
            _, y, z = (to_source @ v.co)*1000.
            rgb[v] = face_color(y+12., z)[0]

        def add_face(vertices, mat):
            face = bm.faces.new(vertices if side > 0 else tuple(reversed(vertices)))
            face.material_index = slot+mat
            face.smooth = True
            for corner in face.loops:
                corner[paint] = rgba(rgb[corner.vert])

        rings = []
        for row in range(10):
            ring = []
            for j in range(STEPS):
                theta = math.tau*j/STEPS
                p = local @ world(lid_point(side, theta, row, False))
                q = local @ world(lid_point(side, theta, row, True))
                v = bm.verts.new(p)
                rgb[v] = lid_color(theta, row, colors)
                ring.append(v)
                close_positions.append((v, q))
            rings.append(ring)
        for row, (a, b) in enumerate(zip(rings, rings[1:])):
            for j in range(STEPS):
                k = (j+1)%STEPS
                add_face((a[j], b[j], b[k], a[k]), 2 if row == 0 else 1)
        stitch(rim, rings[-1], side, to_source, add_face)
        assert all(bm.edges.get((v, w)).is_contiguous
                   for v, w in zip(rim, rim[1:]+rim[:1]))
        assert all(e.is_manifold or (e.verts[0] in rings[0] and e.verts[1] in rings[0])
                   for ring in rings for v in ring for e in v.link_edges)
        add_lashes(bm, side, local, rgb, close_positions, slot)
        if synchronized:
            groups = bm.verts.layers.deform.active
            for v, _ in close_positions:
                v[groups][body.vertex_groups["Head"].index] = 1.
        keys[side] = close_positions
    bm.verts.index_update()
    assignments = {s: [(v.index, q) for v, q in seq] for s, seq in keys.items()}
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    body.shape_key_add(name="Basis")
    if synchronized:
        blink = body.shape_key_add(name="まばたき", from_mix=False)
    for side, seq in assignments.items():
        if not synchronized:
            blink = body.shape_key_add(name="Blink"+SIDES[side], from_mix=False)
        blink.value = 0.
        for index, p in seq:
            blink.data[index].co = p
    return {k:[v for v, _ in seq[:STEPS]] for k, seq in assignments.items()}

# Inspection frames only. The player does not read this animation or rig.
CASES = {"forward":(1, 0., 0., 0.), "glance":(13, 14., -1.5, 0.),
         "half":(18, 10., -2., .5), "shut":(20, 8., -1., 1.),
         "reopen":(25, 2., 0., 0.), "other":(35, -12., 2., 0.), "return":(46, 0., 0., 0.)}


def pose(scene, arm, body):
    scene.frame_start, scene.frame_end = 1, 46
    for label, (frame, yaw, pitch, blink) in CASES.items():
        scene.timeline_markers.new(label, frame=frame)
        scene.frame_set(frame)
        for side, prefix in SIDES.items():
            bone = arm.pose.bones[prefix+"Eye"]
            rest = bone.bone.matrix_local
            rot = Matrix.Rotation(math.radians(yaw+side*REST_YAW), 4, "Z") @ Matrix.Rotation(math.radians(REST_TILT-pitch), 4, "Y")
            basis = rest.to_3x3()
            bone.rotation_mode = "QUATERNION"
            bone.rotation_quaternion = (basis.inverted() @ rot.to_3x3() @ basis).to_quaternion()
            bone.keyframe_insert(data_path="rotation_quaternion", frame=frame)
            key = body.data.shape_keys.key_blocks["Blink"+prefix]
            key.value = blink
            key.keyframe_insert(data_path="value", frame=frame)
    scene.frame_set(1)


def camera(scene, angle, scale):
    cam = scene.camera
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = scale
    a = math.radians(angle)
    d = Vector((math.cos(a), math.sin(a), 0))
    target = world((145, MID, HEIGHT))
    cam.location = target+d*.45
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    cam.data.clip_start = .003


def render(scene, output, name, angle, scale=.145):
    camera(scene, angle, scale)
    scene.render.filepath = str(output/(name+".png"))
    bpy.ops.render.render(write_still=True)


def settings(scene):
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 5
    scene.cycles.use_denoising = False
    scene.render.resolution_x, scene.render.resolution_y = 960, 610
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    scene.render.film_transparent = False



def inspect_pose(scene, body, eyes, rims, angles, source_transform=None):
    deps = bpy.context.evaluated_depsgraph_get()

    def evaluated(obj):
        current = obj.evaluated_get(deps)
        geometry = current.data
        coords = np.empty(3*len(geometry.vertices), dtype="f")
        geometry.vertices.foreach_get("co", coords)
        coords = coords.reshape(-1, 3)
        geometry.calc_loop_triangles()
        triangles = np.empty(3*len(geometry.loop_triangles), dtype=np.int32)
        geometry.loop_triangles.foreach_get("vertices", triangles)
        triangles = triangles.reshape(-1, 3)
        mats = np.empty(len(geometry.loop_triangles), dtype=np.int32)
        geometry.loop_triangles.foreach_get("material_index", mats)
        tf = current.matrix_world if source_transform is None else source_transform @ current.matrix_world
        verts = coords @ np.array(tf.to_3x3()).T+np.array(tf.translation)
        return verts, triangles, mats

    head, faces, masks = evaluated(body)
    # Work in the same per-mille scale as the topology landmarks.
    head = head*1000.+(0., 12., 0.)
    select = (head[:, 0] > 101.) & (np.abs(head[:, 1]) < 78.) & (np.abs(head[:, 2]-HEIGHT) < 52.)
    use = np.any(select[faces], axis=1)
    faces = faces[use]
    masks = masks[use]
    shell = BVHTree.FromPolygons(head.tolist(), faces.tolist(), all_triangles=True)
    readings = {}
    for side, eye in eyes.items():
        verts, tris, mats = evaluated(eye)
        verts = verts*1000.+(0., 12., 0.)
        tree = BVHTree.FromPolygons(verts.tolist(), tris.tolist(), all_triangles=True)
        hits = shell.overlap(tree)
        details = {}
        for mat in sorted(set(masks[a] for a, _ in hits)):
            idx = [a for a, _ in hits if masks[a] == mat]
            points = head[faces[idx]].mean(axis=1)
            details[str(mat)] = {"pairs": len(idx),
                                 "centroidBounds": np.array([points.min(0), points.max(0)]).round(3).tolist()}
        edge = head[rims[side]]
        front = verts[0]
        if not np.any(mats):
            # FBX coalesces the two eye materials into a single vertex color
            # material. Measure the visible iris by the angle of the actual
            # sampled triangle centroid to the globe's pupil axis.
            pivot = center(side)
            axis = front-pivot
            assert abs(np.linalg.norm(axis)-(RADIUS-.28)) < .001
            axis /= np.linalg.norm(axis)
            direction = verts[tris].mean(axis=1)-pivot
            direction /= np.linalg.norm(direction, axis=1)[:, None]
            mats = direction @ axis >= math.sqrt(1.-((IRIS+.015)/RADIUS)**2)
        comparison = edge[1:STEPS//2]-edge[-1:STEPS//2:-1]
        data = {"pupil": front.round(4).tolist(), "intersections": details,
                "maxLidSeparation": float(np.max(np.linalg.norm(comparison, axis=1))), "rays": {}}
        for angle in angles:
            a = math.radians(angle)
            normal = Vector((math.cos(a), math.sin(a), 0))
            across = Vector((-math.sin(a), math.cos(a), 0))
            origin = Vector(center(side))+normal*100
            step = .45
            amount, pupil = 0, []
            for j in range(-42, 43):
                x, y, z = origin+across*(step*j)
                for k in range(-28, 29):
                    start = (x, y, z+step*k)
                    _, _, index, dist = tree.ray_cast(start, -normal)
                    if index is None:
                        continue
                    if shell.ray_cast(start, -normal, dist)[2] is None:
                        amount += 1
                        if mats[index] == 1:
                            pupil.append(j*step)
            data["rays"][str(angle)] = {
                "visibleGlobe": amount, "visibleIris": len(pupil),
                "irisMean": float(np.mean(pupil)) if pupil else None}
        readings[SIDES[side]] = data
    return readings



def section(scene, body, eyes, folder, label):
    # Diagnostic profile of the *same evaluated mesh*, showing the real globe
    # behind the lid. Keep the unmodified 90-degree hair occlusion separately.
    deps = bpy.context.evaluated_depsgraph_get()
    source = body.evaluated_get(deps)
    data = bpy.data.meshes.new_from_object(source)
    bm = bmesh.new()
    bm.from_mesh(data)
    remove = [face for face in bm.faces if face.material_index == 0 or
              (body.matrix_world @ face.calc_center_median()).y > -.012]
    bmesh.ops.delete(bm, geom=remove, context="FACES")
    bm.to_mesh(data)
    bm.free()
    patch = add_object(data, "SectionOnly")
    patch.matrix_world = body.matrix_world
    hidden = {o:o.hide_render for o in scene.objects
              if o.type == "MESH" and o not in (patch, eyes[-1])}
    try:
        for obj in hidden:
            obj.hide_render = True
        camera(scene, -79, .071)
        cam = scene.camera
        cam.location += world(center(-1))-world((145, MID, HEIGHT))
        scene.render.filepath = str(folder/("section-"+label+".png"))
        bpy.ops.render.render(write_still=True)
    finally:
        for obj, state in hidden.items():
            obj.hide_render = state
        bpy.data.objects.remove(patch, do_unlink=True)
        bpy.data.meshes.remove(data)


def validate_cases(cases):
    for side in SIDES.values():
        rest, glance, half, shut = [cases[k][side] for k in ("forward", "glance", "half", "shut")]
        for key, item in cases.items():
            assert not item[side]["intersections"], (key, side, item[side]["intersections"])
        assert rest["rays"]["0"]["visibleIris"] > 0
        assert 0 < half["rays"]["0"]["visibleGlobe"] < rest["rays"]["0"]["visibleGlobe"]
        assert shut["maxLidSeparation"] < .001
        assert all(v["visibleGlobe"] == 0 for v in shut["rays"].values())
        assert glance["rays"]["0"]["irisMean"]-rest["rays"]["0"]["irisMean"] > 1.8


def main(model, guide, output, draft):
    if digest(model) != MODEL or digest(guide) != GUIDE:
        raise ValueError("Expected the reviewed original GPT model and HD reference")
    output.mkdir(parents=True, exist_ok=False)
    bpy.ops.wm.open_mainfile(filepath=str(model), load_ui=False, use_scripts=False)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    settings(scene)
    colors = palette(guide)
    body = bpy.data.objects[BODY]
    if not draft:
        render(scene, output, "original", 0)
    for name in ("Sclera", "Iris", "Lid", "Lash"):
        material(name)
    rims = carve(body, colors)
    arm = eye_armature()
    eyes = {side:globe(arm, side, colors) for side in SIDES}
    pose(scene, arm, body)
    report = {}
    for label in ("forward", "glance", "half", "shut"):
        scene.frame_set(CASES[label][0])
        report[label] = inspect_pose(scene, body, eyes, rims, (0, -48, 48, -90, 90) if label == "shut" else (0,))
        render(scene, output, label, 0)
        if label == "forward":
            render(scene, output, "portrait", 0, .29)
        if label != "half":
            render(scene, output, label+"-angle", -48)
            if not draft:
                render(scene, output, label+"-side", -90)
                render(scene, output, label+"-oblique", 65)
                section(scene, body, eyes, output, label)
    (output/"probes.json").write_text(json.dumps(report, indent=2), encoding="utf8")
    validate_cases(report)
    scene.frame_set(1)
    camera(scene, 0, .145)
    if not draft:
        scene.render.filepath = "//inspection.png"
        bpy.ops.wm.save_as_mainfile(filepath=str(output/"EyeStudy.blend"), compress=True)
    assert digest(model) == MODEL and digest(guide) == GUIDE


if __name__ == "__main__":
    args = argparse.ArgumentParser()
    args.add_argument("model", type=Path)
    args.add_argument("guide", type=Path)
    args.add_argument("output", type=Path)
    args.add_argument("--draft", action="store_true")
    opt = args.parse_args(sys.argv[sys.argv.index("--")+1:])
    main(opt.model.resolve(), opt.guide.resolve(), opt.output.resolve(), opt.draft)
