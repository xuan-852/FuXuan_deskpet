"""Bind a local 03_GPT_V2 copy. Never load scripts or publish/install assets.

Blender 5.1: blender -b --factory-startup --disable-autoexec --offline-mode
 --python-exit-code 1 -P scripts/role_pack/rig_gpt47.py -- <source.blend> <new-folder>
Omit options for v3. Add --reference <HD three-view.png> for v4.
Run check_gpt47.py with identical Blender options and only <new-folder> to verify.
Axes for landmark editing below are the model's original +X forward, +Y left,
Z up in thousandths, centered in Y. Export basis is Blender -Y facing, Z up.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import shutil
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.kdtree import KDTree

SOURCE_HASH = "c61befb33c0cd2c15191b686cb950a459f5cc8179678f0129913134704f29c10"
PACK = "gpt_white_dragon"
BODY = "GPT_Body_Hair_Costume"
MESHES = {BODY, "Wing_L", "Wing_L_Root", "Wing_R", "Wing_R_Root"}
SLOTS = ("WD_Body", "WD_Palm", "WD_Dress", "WD_Sleeve", "WD_Hair", "WD_Trim", "WD_Tail")
HEIGHT = 1.65
SIDES = (("Left", 1), ("Right", -1))
TEMPLATE = Path(__file__).resolve().parents[2] / "characters/templates/character.template.json"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf8")


def points(obj):
    mat = obj.matrix_world
    return np.array([mat @ v.co for v in obj.data.vertices]) * 1000 + (0, 12, 0)


def components(adj, allowed):
    left = set(map(int, allowed))
    groups = []
    for vertex in sorted(left):
        if vertex not in left:
            continue
        queue = [vertex]
        left.remove(vertex)
        for u in queue:
            for v in adj[u]:
                if v in left:
                    queue.append(v)
                    left.remove(v)
        groups.append(np.array(queue))
    return sorted(groups, key=len, reverse=True)


def build_bones():
    bones = {}

    def chain(parent, names, pts):
        assert len(pts) == len(names) + 1
        for name, start, end in zip(names, pts, pts[1:]):
            bones[name] = (parent, start, end)
            parent = name

    chain(None, ["Hips", "Spine", "Chest", "Neck", "Head"],
          [(115, 0, 25), (133, 0, 115), (136, 0, 177), (104, 0, 265),
           (102, 0, 306), (100, 0, 459)])
    tail = [(74, 0, 36), (-40, 0, 14), (-148, 42, -20), (-165, 154, -89),
            (-119, 252, -166), (-108, 270, -247), (-139, 222, -330),
            (-182, 200, -407), (-189, 258, -422), (-204, 299, -392)]
    chain("Hips", ["Tail%02d" % i for i in range(1, len(tail))], tail)
    chain("Head", ["HairBack1", "HairBack2", "HairBack3"],
          [(19, 0, 312), (-44, 0, 199), (-85, 0, 86), (-102, 0, -43)])
    for side, s in SIDES:
        def limb(parent, names, pts):
            chain(parent, [side + name for name in names], [(x, s*y, z) for x, y, z in pts])
        limb("Chest", ["Shoulder", "UpperArm", "LowerArm", "Hand"],
             [(110, 27, 244), (104, 78, 236), (103, 130, 131), (112, 184, 55), (116, 220, 8)])
        limb("Hips", ["UpperLeg", "LowerLeg", "Foot", "Toes"],
             [(118, 40, 26), (115, 47, -162), (89, 50, -415), (139, 47, -478), (179, 47, -488)])
        limb("Chest", ["WingRoot", "Wing", "WingTip"],
             [(89, 61, 231), (29, 91, 209), (-23, 158, 246), (-106, 276, 18)])
        limb("Head", ["Hair1", "Hair2", "Hair3"],
             [(36, 65, 310), (5, 108, 204), (-33, 147, 93), (-72, 160, -38)])
        limb(side + "UpperArm", ["Sleeve1", "Sleeve2", "Sleeve3"],
             [(104, 110, 174), (100, 131, 30), (65, 162, -188), (-33, 151, -420)])
        limb("Hips", ["Skirt1", "Skirt2", "Skirt3"],
             [(153, 62, 68), (166, 70, -113), (154, 102, -310), (115, 132, -481)])
        limb("Hips", ["Train1", "Train2", "Train3"],
             [(62, 55, 57), (31, 80, -119), (3, 121, -311), (-126, 160, -469)])
        # Both hands use the intact left palm and digits as their reference.
        ends = [(158, 207, -13), (141, 257, -20), (120, 257, -28),
                (99, 246, -29), (82, 230, -22)]
        for idx, (digit, tip) in enumerate(zip(("Thumb", "Index", "Middle", "Ring", "Little"), ends)):
            start = np.array([(131, 203, 17), (129, 223, 11), (117, 222, 11),
                              (104, 220, 11), (93, 216, 10)][idx])
            limb(side + "Hand", [digit + j for j in ("Proximal", "Intermediate", "Distal")],
                 [tuple(start * (1-t) + np.array(tip)*t) for t in (0, .41, .72, 1)])
    return bones


def smooth(x, a, b):
    t = max(0., min(1., (x-a)/(b-a)))
    return t*t*(3-2*t)


def mix(a, b, t):
    acc = {}
    for values, factor in ((a, 1-t), (b, t)):
        for key, value in values.items():
            acc[key] = acc.get(key, 0.) + factor*value
    return acc


def pair(a, b, t):
    return {a: 1-t, b: t}


def along(distance, knots, names):
    if distance <= knots[0]:
        return {names[0]: 1}
    for i in range(1, len(knots)):
        if distance <= knots[i]:
            return pair(names[i-1], names[i], smooth(distance, knots[i-1], knots[i]))
    return {names[-1]: 1}


def regions(body, xyz):
    adj = [[] for _ in xyz]
    for edge in body.data.edges:
        i, j = edge.vertices
        adj[i].append(j)
        adj[j].append(i)
    groups = components(adj, range(len(xyz)))
    assert len(groups) == 137 and [len(g) for g in groups[:5]] == [8645, 6592, 1499, 874, 403]
    ids = np.full(len(xyz), "trim", dtype="<U17")
    hair, torso, tail, sleeve, hand = groups[:5]
    _, y, z = xyz.T
    ids[hair] = "head"
    back = components(adj, hair[z[hair] < 310])[0]
    assert len(back) > 4200
    ids[back] = "hair"
    ids[torso] = "torso"
    ids[tail] = "tail"
    ids[sleeve] = "LeftSleeve"
    ids[hand] = "LeftHand"
    ids[groups[17]] = "RightHand"
    # Below the cuff seam both arms disconnect from the hanging fabric.
    # On the right the sleeve is welded to the body higher up.
    cut = components(adj, torso[z[torso] < 158])
    assert len(cut[1]) > 710 and np.max(y[cut[1]]) < 0
    ids[cut[1]] = "RightSleeve"
    ids[cut[2]] = "LeftArm"
    ids[cut[3]] = "RightArm"
    waist = components(adj, torso[z[torso] < 65])
    assert np.min(z[waist[0]]) > -499 and np.min(z[waist[1]]) < -499
    ids[waist[0]] = "skirt"
    for vi in waist[1]:
        ids[vi] = "LeftLeg" if y[vi] >= 0 else "RightLeg"
    for vi in torso:
        if ids[vi] != "torso":
            continue
        if 157 <= z[vi] < 246 and abs(y[vi]) > 70:
            ids[vi] = "LeftArm" if y[vi] > 0 else "RightArm"
    for gi, side in ((7, "Left"), (9, "Right"), (14, "Left"), (13, "Right")):
        ids[groups[gi]] = side + "Arm"
    for gi, side in ((5, "Left"), (6, "Right")):
        ids[groups[gi]] = side + "Leg"
    for gi in (8, 19, 20, 23, 24, 28):
        ids[groups[gi]] = "head"
    # Transfer each small ornament as a unit. A single rose must not be
    # assigned half to a nearby hand or to the tail behind the skirt.
    tree = KDTree(int(np.sum(ids != "trim")))
    for i in np.flatnonzero(ids != "trim"):
        tree.insert(xyz[i], int(i))
    tree.balance()
    for g in groups:
        if ids[g[0]] != "trim":
            continue
        center = xyz[g].mean(axis=0)
        owner = ids[tree.find(center)[1]]
        if owner == "tail":
            owner = "torso"
        if center[2] > 300:
            owner = "head"
        if owner.endswith("Hand"):
            owner = owner[:-4] + "Cuff"
        ids[g] = owner
    assert "trim" not in ids
    return ids, adj


def tail_weights(p, bones):
    names = [k for k in bones if k.startswith("Tail")]
    best = (float("inf"), 0.)
    for i, k in enumerate(names):
        start, end = np.array(bones[k][1:])
        line = end-start
        f = max(0., min(1., float((p-start) @ line / (line @ line))))
        err = p-start-line*f
        best = min(best, (float(err @ err), i+f))
    return along(best[1], [0.] + [i+.5 for i in range(len(names))], ["Hips"] + names)


def hand_weights(p, side, bones):
    x, y, z = p
    palm = side+"Hand"
    best = (float("inf"), "", 0.)
    for finger in ("Thumb", "Index", "Middle", "Ring", "Little"):
        name = side + finger
        a = np.array(bones[name+"Proximal"][1])
        b = np.array(bones[name+"Distal"][2])
        direction = b-a
        t = max(0., min(1., float((p-a) @ direction / (direction @ direction))))
        diff = p-a-direction*t
        best = min(best, (float(diff @ diff), name, t))
    _, name, t = best
    wrist = pair(side+"LowerArm", palm, smooth(z, 61, 36))
    return mix(wrist, along(t, [.18, .55, .88], [name + suffix for suffix in
               ("Proximal", "Intermediate", "Distal")]), smooth(t, 0, .32)*smooth(z, 18, 2))


def skin(p, region, bones):
    x, y, z = p
    side = "Left" if y > 0 else "Right"
    if region.startswith(("Left", "Right")):
        side = "Left" if region.startswith("Left") else "Right"
    a = abs(y)
    if region == "tail":
        return tail_weights(p, bones)
    if region == "head":
        return {"Head": 1}
    if region == "hair":
        def hair(stem):
            return along(-z, [-310, -220, -101, 17], ["Head"] + [stem + str(i) for i in (1, 2, 3)])
        return mix(hair("HairBack"), hair(side+"Hair"), smooth(a, 40, 113))
    if region == "skirt":
        # Parameterize along the flared hem. Each point belongs to two
        # adjacent panels at two heights. Four weights suffice everywhere,
        # including the front split where left and right thigh motion differs.
        center = 109 - 69*smooth(-z, 5, 470)
        phase = (math.atan2(y, x - center) / (math.pi/2) - .5) % 4
        def panel(i):
            stem = ("LeftSkirt", "LeftTrain", "RightTrain", "RightSkirt")[i % 4]
            return along(-z, [-68, 20, 194, 414], ["Hips"] + [stem+str(j) for j in (1, 2, 3)])
        i = math.floor(phase)
        return mix(panel(i), panel(i+1), phase-i)
    if region.endswith("Leg"):
        leg = pair(side+"UpperLeg", side+"LowerLeg", smooth(z, -118, -215))
        foot = pair(side+"Foot", side+"Toes", smooth(x, 124, 161))
        bend = mix(leg, foot, smooth(z, -378, -445))
        return mix({"Hips": 1}, bend, smooth(z, 54, -57))
    if region.endswith("Cuff"):
        return pair(side+"LowerArm", side+"Hand", smooth(z, 61, 36))
    if region.endswith("Hand"):
        return hand_weights(p, side, bones)
    if region.endswith("Sleeve"):
        return along(-z, [-161, -50, 137, 338], [side + k for k in ("UpperArm", "Sleeve1", "Sleeve2", "Sleeve3")])
    if region.endswith("Arm"):
        shoulder = pair(side+"Shoulder", side+"UpperArm", smooth(z, 248, 194))
        lower = pair(side+"LowerArm", side+"Hand", smooth(z, 61, 36))
        forearm = .54 * (a-130) - .84 * (z-131)
        return mix(shoulder, lower, smooth(forearm, -46, 46))
    if region == "torso":
        spine = along(z, [69, 142, 205, 253, 280, 306],
                      ["Hips", "Spine", "Chest", "Chest", "Neck", "Head"])
        return mix(spine, {side+"Shoulder": 1},
                   smooth(a, 38, 90)*smooth(z, 175, 221)*smooth(z, 276, 246))
    if region.startswith("Wing"):
        return along(a, [51, 81, 121, 220],
                     ["Chest", side+"WingRoot", side+"Wing", side+"WingTip"])
    raise ValueError(region)


def clearance(xyz, region):
    """Ease lower sleeves out from the train. Separate the shoulder locks
    from the wing spars. Do not alter the hairline, cuffs or wing joints."""
    def falloff(v, a, b):
        t = np.clip((v-a)/(b-a), 0, 1)
        return t*t*(3-2*t)
    x, _, z = xyz.T
    delta = np.zeros_like(xyz)
    if isinstance(region, str):
        if region in ("Wing_L", "Wing_R"):
            delta[:, 1] = .05*falloff(abs(x), .095, .238)
    else:
        skirt = np.char.endswith(region, "Sleeve")
        hair = region == "hair"
        delta[:, 0] = np.sign(x)*(
            .04*skirt*falloff(z, 1.1, .45) -
            .024*hair*falloff(abs(x), .05, .20)*falloff(z, .82, 1.1)*falloff(z, 1.37, 1.21))
    return delta



# Manual landmarks on the supplied 2048x1152 orthographic guide. The full
# figure occupies y=31..1121. Pixel ratios transfer across display sizes.
VIEW_HASH = "3f03ee1ac0d747ad43970dbfbc4b446db40ec780e21da162e9a9fdfdb3e25355"
FRONT = {"stature": 1090, "wingSpan": 750, "tipHeight": 634, "crestHeight": 897,
         "crestSpan": 350, "hemWidth": 600, "hornSpan": 134}


def wing_lift(x):
    return .042 + .049 * feather(x, .145, .232) + .024 * feather(x, .265, .448)


def feather(values, start, end):
    t = np.clip((values-start)/(end-start), 0., 1.)
    return t*t*(3.-2.*t)


def contour_v4(points, parts, horns=None):
    """One view-independent rest-space fit, applied to mesh and rig alike.
    Keep the face under a similarity transform, including all its UV islands.
    X is across the shoulders, Y recedes, Z measures height above the soles.
    """
    x, y, z = points.T
    side = np.sign(x)
    a = np.abs(x)
    crown = feather(z, 1.26, 1.33)
    # Uniform 0.90 from the neckline through both eyes, hairline and jaw.
    # Transfer the extra height into the legs, leaving the soles untouched.
    lift = np.minimum(.042*feather(z, .06, .83), .10*(HEIGHT-z))
    xx = x * (.905 - .005*crown)
    yy = y * (.94 - .04*crown)
    zz = z + lift
    if isinstance(parts, str) and parts.startswith("Wing"):
        # The ivory covers and the membrane share the root deformation.
        # Let the spars open sideways after leaving the back. Preserve their
        # sweep in profile and move the inner arc behind the shoulder locks.
        xx = side*(.905*a + .348*np.maximum(0., a-.10) + .027*feather(a, .248, .44))
        yy = .94*y + .052*feather(a, .105, .166)*(1-feather(a, .218, .36))
        zz = z + wing_lift(a)
        spread = np.abs(xx)
        xx += side*.074*feather(spread, .081, .148)*(1-feather(spread, .157, .30))
        radius = np.abs(xx)
        sweep = feather(yy, .25, .405)*(1-feather(radius, .326, .56))
        xx += side*.085*sweep
        yy -= .035*sweep
        zz += .015*sweep
        arch = 1.26-.455*(radius-.085)
        zz += (zz-arch)*.35*(1-feather(radius, .15, .221))
        if parts.endswith("_Root"):
            # Taper the ivory socket underneath the first rib. Blend down
            # at the back to avoid a horizontal bar showing in profile.
            xx = side*(.112+.65*(np.abs(xx)-.126)+.015*feather(zz, 1.243, 1.211))
            yy = .080+1.12*(yy-.058)
            zz = 1.24+.78*(zz-1.25)-.040*feather(zz, 1.248, 1.217)*feather(yy, .017, .113)
        else:
            # Stretch the original inboard membrane back towards the arm,
            # keeping its leading edge and the outer scallops distinct.
            inner = feather(radius, .116, .191)*(1-feather(radius, .203, .272))
            web = inner*(.37+.63*feather(zz, 1.24, 1.185))
            xx -= side*(.013*feather(zz, 1.232, 1.356)+.041*web)
            yy -= .016*web
            zz -= .006*web
    else:
        if isinstance(parts, str):
            parts = np.full(len(x), parts)
        hair = parts == "hair"
        # Keep the outer curls clear of the forearms when seen head-on.
        gather = feather(a, .092, .21)*feather(z, 1.35, 1.18)*feather(z, .67, .92)
        xx -= side * .038 * hair * gather
        yy += .018 * hair * gather
        locks = hair*feather(zz, 1.395, 1.190)*feather(zz, .731, 1.045)*feather(np.abs(xx), .075, .150)
        xx -= side*.022*locks
        yy -= .014*locks
        skirt = parts == "skirt"
        hem = feather(z, .62, .035)*skirt
        xx += hem*(.145*x-.022)
        yy -= hem*.046*feather(y, .08, -.11)
        zz[skirt] *= .58+.42*feather(zz[skirt], .042, .23)
        xx[skirt] *= 1-.018*feather(zz[skirt], .62, .035)
        # Set the strip down nearer the hem instead of lifting its lower edge
        # with the waist. Leave the welded seams and upper cuffs intact.
        sleeve = np.char.endswith(parts, "Sleeve")
        border = sleeve * feather(z, .89, .28)
        xx += border * side * .012
        yy += border * .035
        zz -= border * .014
        xx += side*sleeve*.033*feather(zz, .94, .34)
        # Bring the distal curl back toward the centre of the train. Its
        # depth increases behind the fabric rather than cutting through it.
        tail = parts == "tail"
        curl = tail * feather(z, .59, .07)
        xx -= .31*curl
        yy += .13*curl
        zz -= tail * .043 * feather(z, .97, .55)
        zz[tail] += .072*feather(zz[tail], .44, .08)
        h = zz[tail]
        yy[tail] += .061*feather(h, .52, .14)
        xx[tail] -= .096*feather(h, .46, .18)+.037*feather(h, .91, .55)*feather(h, .22, .52)
        yy[tail] -= .58*np.maximum(0., yy[tail]-.362)*feather(h, .49, .245)
        zz[tail] += .036*feather(h, .34, .12)
        if horns is not None:
            # The original horns are separate mesh islands. Retain their
            # scalloped bases. Only lift and open the distal curves.
            tip = feather(z, 1.49, 1.65) * horns
            xx += (.014 + .014*side) * tip
            yy -= .022*tip
    return np.column_stack((xx, yy, zz))


def fitted_bones(bones, transform):
    inverse = transform.inverted()
    fitted = {}
    for name, (parent, start, end) in bones.items():
        region = "torso"
        for stem, group in (("Wing", "Wing"), ("Hair", "hair"), ("Sleeve", "Sleeve"),
                            ("Skirt", "skirt"), ("Train", "skirt"), ("Tail", "tail")):
            if stem in name:
                region = group
                break
        old = np.array([transform @ Vector(p) for p in (start, end)])
        a, b = [tuple(inverse @ Vector(p)) for p in contour_v4(old, region)]
        fitted[name] = (parent, a, b)
    return fitted


def horn_mask(adj, xyz):
    mask = np.zeros(len(xyz), dtype=bool)
    horns = [g for g in components(adj, range(len(xyz)))
             if xyz[g, 2].max() > 1.645 and xyz[g, 2].min() > 1.46]
    assert sorted(map(len, horns)) == [258, 259]
    for g in horns:
        mask[g] = True
    return mask


def repair_hand(obj, labels):
    """Replace only the disconnected malformed palm island. Preserve the
    original UV islands, colors and skin weights of the complete hand."""
    mesh = obj.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    left = [bm.verts[i] for i in np.flatnonzero(labels == "LeftHand")]
    right = [bm.verts[i] for i in np.flatnonzero(labels == "RightHand")]
    assert (len(left), len(right)) == (403, 278)
    edges = {e for v in left for e in v.link_edges}
    faces = {f for v in left for f in v.link_faces}
    assert all(v in left for e in edges for v in e.verts)
    dup = bmesh.ops.duplicate(bm, geom=left + sorted(edges, key=lambda e:e.index) +
                             sorted(faces, key=lambda f:f.index))["geom"]
    deform = bm.verts.layers.deform.active
    opposite = {}
    for g in list(obj.vertex_groups):
        if g.name.startswith("Left"):
            name = g.name.replace("Left", "Right", 1)
            opposite[g.index] = (obj.vertex_groups.get(name) or obj.vertex_groups.new(name=name)).index
    for v in (elem for elem in dup if isinstance(elem, bmesh.types.BMVert)):
        v.co.x *= -1
        weights = v[deform]
        mapped = {opposite[k]:weight for k, weight in weights.items()}
        weights.clear()
        for key, weight in mapped.items():
            weights[key] = weight
    bmesh.ops.reverse_faces(bm, faces=[e for e in dup if isinstance(e, bmesh.types.BMFace)])
    bmesh.ops.delete(bm, geom=right, context="VERTS")
    bm.verts.index_update()
    new = {v.index for v in dup if isinstance(v, bmesh.types.BMVert)}
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    if mesh.has_custom_normals:
        normals = [loop.vector[:] for loop in mesh.corner_normals]
        for loop in mesh.loops:
            if loop.vertex_index in new:
                normals[loop.index] = (0., 0., 0.)
        mesh.normals_split_custom_set(normals)
    assert len(new) == 403


def split_body_materials(obj, xyz, labels, adj):
    # M21 reads material submeshes on the main skinned renderer, including
    # distinct palm samples and a movable dress envelope.
    base = obj.active_material
    obj.data.materials.clear()
    for name in SLOTS:
        copy = base.copy()
        copy.name = name
        obj.data.materials.append(copy)
    slots = np.zeros(len(xyz), dtype=int)
    slots[np.char.endswith(labels, "Hand")] = 1
    slots[labels == "skirt"] = 2
    slots[np.char.endswith(labels, "Sleeve")] = 3
    slots[labels == "hair"] = 4
    slots[labels == "tail"] = 6
    for g in components(adj, range(len(xyz))):
        x, y, z = xyz[g].mean(axis=0)
        if len(g) <= 400 and x > 130 and abs(y) < 118 and -125 < z < 120:
            slots[g] = 5
    for f in obj.data.polygons:
        f.material_index = int(np.bincount(slots[list(f.vertices)]).argmax())


def bind(obj, xyz, arm, bones, transform, fitted=False):
    counts = {}
    if obj.name == BODY:
        ids, adj = regions(obj, xyz)
        split_body_materials(obj, xyz, ids, adj)
    else:
        ids = [obj.name]*len(xyz)
        adj = None
    names = list(bones)
    index = {name: i for i, name in enumerate(names)}
    raw = np.zeros((len(xyz), len(names)))
    for i, (pt, region) in enumerate(zip(xyz, ids)):
        counts[str(region)] = counts.get(str(region), 0) + 1
        for name, value in skin(pt, region, bones).items():
            raw[i, index[name]] += value
    if adj:
        # Blend across welded seams along edges, never through empty space.
        edges = np.array([(i, j) for i, row in enumerate(adj) for j in row])
        src, dst = edges.T
        lengths = np.linalg.norm(xyz[src]-xyz[dst], axis=1)
        gain = 1 / np.maximum(2, lengths)
        gain /= np.bincount(src, gain)[src]
        # Preserve smooth angular interpolation even around tiny edge loops
        # in dense embroidery. Diffusion there would change the strain.
        alpha = np.where(np.char.endswith(ids, "Hand"), .07, .38)
        alpha[(ids == "skirt") & (xyz[:, 2] < 40)] = 0
        alpha = alpha[:, None]
        for _ in range(3):
            blurred = np.zeros_like(raw)
            for i in range(raw.shape[1]):
                blurred[:, i] = np.bincount(src, gain*raw[dst, i], minlength=len(xyz))
            raw += alpha * (blurred-raw)
    groups = {}
    for i, row in enumerate(raw):
        keep = np.argsort(-row, kind="stable")[:4]
        keep = keep[row[keep] > .0001]
        assert len(keep) > 0
        for idx, value in zip(keep, row[keep] / row[keep].sum()):
            if idx not in groups:
                groups[idx] = obj.vertex_groups.new(name=names[idx])
            groups[idx].add([i], float(value), "REPLACE")
    obj.data.transform(transform @ Matrix.Translation((0, 12, 0)) @
                       Matrix.Scale(1000, 4) @ obj.matrix_world)
    coords = np.array([v.co[:] for v in obj.data.vertices])
    offsets = clearance(coords, ids if obj.name == BODY else obj.name)
    if fitted:
        base = coords + offsets
        parts = ids if obj.name == BODY else obj.name
        horns = horn_mask(adj, base) if obj.name == BODY else None
        offsets = contour_v4(base, parts, horns) - coords
    for i in np.flatnonzero(np.any(offsets, axis=1)):
        obj.data.vertices[i].co += Vector(offsets[i])
    if obj.name == BODY:
        repair_hand(obj, ids)
        counts["RightHand"] = counts["LeftHand"]
    obj.matrix_world = Matrix.Identity(4)
    obj.parent = arm
    mod = obj.modifiers.new("Humanoid47", "ARMATURE")
    mod.object = arm
    return counts


def armature(bones, transform):
    data = bpy.data.armatures.new("DragonRig")
    obj = bpy.data.objects.new("DragonRig", data)
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    obj.show_in_front = True
    data.display_type = "STICK"
    bpy.ops.object.mode_set(mode="EDIT")
    for name, (parent, start, end) in bones.items():
        b = data.edit_bones.new(name)
        b.head = transform @ Vector(start)
        b.tail = transform @ Vector(end)
        if parent:
            b.parent = data.edit_bones[parent]
            b.use_connect = (b.head-b.parent.tail).length < 1e-6
        b.align_roll(Vector((0, 0, 1) if abs(b.y_axis.z) < .8 else (0, -1, 0)))
    bpy.ops.object.mode_set(mode="OBJECT")
    return obj


def portable_materials(objects, out):
    # The source uses an artistic emission graph. Keep it in the editable
    # project and temporarily use a renderer-neutral albedo for FBX and GLB.
    texture = next(img for img in bpy.data.images if img.packed_file and img.size[0] == 4096)
    assert texture.file_format == "JPEG" and texture.size[1] == 4096
    jpeg = out / "GPT_Color.jpg"
    jpeg.write_bytes(texture.packed_file.data)
    image = bpy.data.images.load(str(jpeg), check_existing=False)
    replacements = {}
    for o in objects:
        for slot in o.material_slots:
            name = slot.material.name if o.name == BODY else ("WD_Ivory" if o.name.endswith("Root") else "WD_Wing")
            if name in replacements:
                slot.material = replacements[name]
                continue
            if slot.material.name == name:
                slot.material.name += "_Source"
            new = bpy.data.materials.new(name)
            if new.node_tree is None:
                new.use_nodes = True
            nodes = new.node_tree.nodes
            bsdf = nodes.get("Principled BSDF")
            bsdf.inputs["Roughness"].default_value = .82
            if name == "WD_Ivory":
                bsdf.inputs["Base Color"].default_value = (.84, .78, .91, 1)
            else:
                tex = nodes.new("ShaderNodeTexImage")
                tex.image = image
                new.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
            replacements[name] = new
            slot.material = new
        # The original per-vertex lighting mask is not a glTF base color.
        for attr in list(o.data.color_attributes):
            o.data.color_attributes.remove(attr)
    return jpeg


def unity_mapping(out, manifest, digest_manifest):
    bones = build_bones()
    humanoid = list(manifest["model"]["skeleton"]["requiredBones"])
    for side, _ in SIDES:
        for digit in ("Thumb", "Index", "Middle", "Ring", "Little"):
            for segment in ("Proximal", "Intermediate", "Distal"):
                humanoid.append(" ".join((side, digit, segment)))
    human = [{"humanName":name, "boneName":name.replace(" ", "")} for name in humanoid]
    assert len(human) == 51 and all(row["boneName"] in bones for row in human)
    slots = {"schema":1, "localOnly":True, "roleId":PACK, "packId":PACK,
             "sourceKind":"character-pack", "heightMeters":HEIGHT,
             "manifestSha256":digest_manifest, "sourceSha256":manifest["model"]["sha256"],
             "palmSlots":["WD_Palm"], "bodySlots":["WD_Body", "WD_Palm"],
             "clothSlots":["WD_Dress", "WD_Sleeve"], "trimSlots":["WD_Trim"],
             "frontLocks":[], "expressions":[]}
    mats = [{"name":name,"texture":"GPT_Color.jpg","color":"#FFFFFF"} for name in SLOTS + ("WD_Wing",)]
    mats.append({"name":"WD_Ivory","texture":"","color":"#ECE5F5"})
    mapping = {"schema":1,"packId":PACK,"heightMeters":HEIGHT,
               "modelSha256":manifest["model"]["sha256"],
               "modelRelativePath":PACK+"/"+manifest["model"]["relativePath"],
               "textureRelativePath":PACK+"/model/GPT_Color.jpg",
               "textureSha256":digest(out/PACK/"model/GPT_Color.jpg"),
               "humanBones":human,"slots":slots,"materials":mats}
    write(out/"unity47.json", mapping)


def manifest(out):
    directory = out / PACK
    model = directory / "model/WhiteDragon.fbx"
    tree = json.loads(TEMPLATE.read_text(encoding="utf8"))
    tree.update(packId=PACK, displayName="GPT 白龙娘", englishName="GPT White Dragon",
                packVersion="0.1.0-r47", sourceWork="03_GPT_V2 / local user asset",
                author="Local rig adaptation (R47)")
    tree["license"].update(modelProvenance="user_supplied_local_vrm_or_fbx",
                           notes="仅供用户本地测试的外置资产，来自用户提供的 03_GPT_V2。原始权利声明保留，未核实对外分发授权。")
    tree["model"].update(format="fbx_humanoid", assetlessTemplate=False,
                         relativePath="model/WhiteDragon.fbx", sha256=digest(model),
                         heightMeters=HEIGHT)
    tree["memory"].update(namespace=PACK, rootRelativeDir="characters/"+PACK)
    tree["visual"]["theme"].update(accentHex="#9C8BCA", secondaryHex="#ECEAF9", bubbleBadgeText="白龙娘")
    tree["capabilities"]["supportsFestivalSkins"] = False
    tree["expressions"] = {"backend": "blendshape_map", "slots": dict.fromkeys(tree["expressions"]["slots"])}
    write(directory / "character.json", tree)
    return tree


def generate(source, out, reference=None):
    if digest(source) != SOURCE_HASH:
        raise ValueError("This binding requires the reviewed 03_GPT_V2 topology (SHA256 mismatch)")
    if reference and digest(reference) != VIEW_HASH:
        raise ValueError("Expected the supplied HD three-view guide")
    if reference and out.is_dir():
        if any(k.name not in {"MANIFEST.json", "bconfig", "blocal"} and
               not (k.is_file() and k.suffix.lower() == ".png") for k in out.iterdir()):
            raise FileExistsError("Use a fresh v4 output folder")
    else:
        out.mkdir(parents=True, exist_ok=False)
    copy = out / "source.blend"
    shutil.copyfile(source, copy)
    bpy.ops.wm.open_mainfile(filepath=str(copy), use_scripts=False, load_ui=False)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.object.select_all(action="DESELECT")
    objects = sorted((o for o in bpy.context.scene.objects if o.type == "MESH"), key=lambda o:o.name)
    assert {o.name for o in objects} == MESHES
    assert all(not o.vertex_groups and not o.modifiers for o in objects)
    originals = {o.name: points(o) for o in objects}
    lo = originals[BODY][:, 2].min()
    scale = HEIGHT / np.ptp(originals[BODY][:, 2])
    transform = (Matrix.Scale(scale, 4) @ Matrix.Rotation(-math.pi/2, 4, "Z") @
                 Matrix.Translation((-112, 0, -lo)))
    bones = build_bones()
    arm = armature(fitted_bones(bones, transform) if reference else bones, transform)
    counts = {}
    for o in objects:
        counts[o.name] = bind(o, originals[o.name], arm, bones, transform, bool(reference))
        o.select_set(True)
    for o in bpy.context.scene.objects:
        if o.type in ("CAMERA", "LIGHT"):
            o.matrix_world = transform @ Matrix.Translation((0, 12, 0)) @ Matrix.Scale(1000, 4) @ o.matrix_world
    bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=str(out/"WhiteDragon.blend"), compress=True)
    folder = out / PACK / "model"
    folder.mkdir(parents=True)
    texture = portable_materials(objects, folder)
    bpy.ops.export_scene.fbx(filepath=str(folder / "WhiteDragon.fbx"), use_selection=True,
                             object_types={"ARMATURE", "MESH"}, add_leaf_bones=False, bake_anim=False,
                             use_armature_deform_only=True, mesh_smooth_type="OFF", axis_forward="-Z",
                             axis_up="Y", path_mode="COPY", embed_textures=True,
                             apply_scale_options="FBX_SCALE_UNITS")
    bpy.ops.export_scene.gltf(filepath=str(out/"WhiteDragon.glb"), use_selection=True,
                              export_format="GLB", export_skins=True, export_animations=False,
                              export_vertex_color="NONE", export_image_format="AUTO")
    tree = manifest(out)
    unity_mapping(out, tree, digest(out/PACK/"character.json"))
    assert digest(source) == digest(copy) == SOURCE_HASH
    assert set(tree["model"]["skeleton"]["requiredBones"]) <= set(bones)
    report = {"source": SOURCE_HASH, "blender": bpy.app.version_string,
              "heightIncludingHorns": HEIGHT, "joints": list(bones),
              "topology": counts, "jpeg": digest(texture), "fbx": tree["model"]["sha256"],
              "glb": digest(out/"WhiteDragon.glb"), "limitations": [
                  "A-pose, no expression morphs, unverified Unity Humanoid avatar",
                  "Repaired the malformed right hand using the same model's complete mirrored left hand",
                  "Accessory chains are deform bones without collision or physics drivers"]}
    if reference:
        report.update(fitVersion=4, guideSha256=VIEW_HASH, guidePixels=FRONT)
    write(out/"binding.json", report)
    print("R47 BOUND", len(bones), "bones", sum(len(o.data.vertices) for o in objects), "vertices")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("out", type=Path)
    parser.add_argument("--reference", type=Path)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    generate(args.source.resolve(), args.out.resolve(), args.reference)
