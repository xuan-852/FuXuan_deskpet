"""Runtime definitions copied verbatim from signed-off g1_palm_ab.py."""

import json
import xml.etree.ElementTree as ET

import mujoco as mj
import numpy as np


DT = .002


WARMUP = 85


SEED = 101


SIDE = 'L'


LEAN = .35


EVENT = .17  # Historical condition metadata; fixed_keep never removes support.


MAX_STEPS = 3500


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


class Budget:
    def __init__(self):
        self.n = 0

    def step(self, model, data):
        require(self.n < MAX_STEPS, 'CPU physics-step budget exhausted')
        mj.mj_step(model, data)
        self.n += 1


def create_model(xml_bytes, pad_position=None):
    # Literal #496 create_model construction used by #493 Recovery, keep-only.
    root = ET.fromstring(xml_bytes)
    world = root.find('worldbody')
    require(world is not None, 'SOURCE lacks worldbody')
    pelvis = world.find("body[@name='Pelvis']")
    require(pelvis is not None, 'SOURCE lacks worldbody/Pelvis')
    pelvis.set('pos', '0 0 0')
    root.insert(1, ET.Element('option', timestep=str(DT), integrator='implicitfast'))
    for joint in pelvis.iter('joint'):
        if joint.get('type') == 'free':
            continue
        joint.set('stiffness', '0')
        joint.set('damping', '2')
    ET.SubElement(world, 'geom', name='stage_floor', type='box', size='4 4 .05',
                  pos='0 0 -0.05', friction='1 .005 .0001')
    x, y, z = pad_position if pad_position is not None else (0., 0., -8.)
    ET.SubElement(world, 'geom', name='palm_pad', type='box', size='.13 .11 .025',
                  pos=f'{x} {y} {z}', friction='1 .005 .0001')
    return mj.MjModel.from_xml_string(ET.tostring(root, encoding='unicode'))


def body_geom(model, name):
    return int(model.body(name).geomadr[0])


def lower_box(model, data, geom):
    return (data.geom_xpos[geom, 2]
            - np.abs(data.geom_xmat[geom].reshape(3, 3)[2]) @ model.geom_size[geom])


def initial_state(model):
    # #496 initial_state, seed101; these writes occur only during initialization.
    data = mj.MjData(model)
    for side in ('L', 'R'):
        for joint, angle in (('Hip_y', -.23), ('Knee_y', .46), ('Ankle_y', -.23)):
            data.qpos[model.joint(f'{side}_{joint}').qposadr[0]] = angle
    mj.mj_forward(model, data)
    feet = [body_geom(model, f'{s}_{b}') for s in ('L', 'R') for b in ('Ankle', 'Toe')]
    data.qpos[2] += .002 - min(lower_box(model, data, g) for g in feet)
    data.qvel[6:] = np.random.default_rng(SEED).normal(0., .007, model.nv - 6)
    mj.mj_forward(model, data)
    return data.qpos.copy(), data.qvel.copy()


def state_snapshot(data):
    return dict(qpos=data.qpos.copy(), qvel=data.qvel.copy(), ctrl=data.ctrl.copy(),
                qacc_warmstart=data.qacc_warmstart.copy(), time=float(data.time))


def restore_state(data, state):
    # Used only for fresh branch/diagnostic data, never for a running trajectory.
    for key in ('qpos', 'qvel', 'ctrl', 'qacc_warmstart'):
        getattr(data, key)[:] = state[key]
    data.time = state['time']


class FixedRig:
    def __init__(self, xml_bytes):
        initial = create_model(xml_bytes)
        qpos, qvel = initial_state(initial)
        self.reference = qpos.copy()
        qpos[3:7] = [np.cos(LEAN / 2), -np.sin(LEAN / 2), 0., 0.]
        scratch = mj.MjData(initial)
        scratch.qpos[:] = qpos
        mj.mj_forward(initial, scratch)
        feet = {body_geom(initial, f'{s}_{p}') for s in ('L', 'R') for p in ('Ankle', 'Toe')}
        qpos[2] += .002 - min(lower_box(initial, scratch, foot) for foot in feet)
        scratch.qpos[:] = qpos
        mj.mj_forward(initial, scratch)
        self.hand = body_geom(initial, SIDE + '_Hand')
        self.pad_position = (*scratch.geom_xpos[self.hand, :2],
                             lower_box(initial, scratch, self.hand) - .026)
        self.model = create_model(xml_bytes, self.pad_position)
        model = self.model
        self.pad = model.geom('palm_pad').id
        self.floor = model.geom('stage_floor').id
        self.foot_side = {body_geom(model, f'{s}_{p}'): s
                          for s in ('L', 'R') for p in ('Ankle', 'Toe')}
        joints = model.actuator_trnid[:, 0]
        self.dof = model.jnt_dofadr[joints].copy()
        self.qid = model.jnt_qposadr[joints].copy()
        self.gear = model.actuator_gear[:, 0].copy()
        require(model.nu > 0 and np.min(self.dof) >= 6, 'Root must remain unactuated')
        require(len(set(map(int, self.dof))) == model.nu, 'Duplicate actuator DOFs')
        require(np.all(self.gear != 0), 'Zero actuator gear')
        require(int(model.jnt_type[0]) == int(mj.mjtJoint.mjJNT_FREE), 'Root must be free')
        require(len(model.body('Pelvis').jntadr) == 1, 'Unexpected pelvis joints')
        require(float(model.opt.timestep) == DT, 'Compiled timestep differs from #493')
        require(int(model.opt.integrator) == int(mj.mjtIntegrator.mjINT_IMPLICITFAST),
                'Compiled integrator differs from #493')
        require(model.neq == 0, 'Equality constraints could pin or attach the body')
        require(model.nmocap == 0, 'Mocap bodies are outside the fixed baseline')
        require(model.na == 0, 'Stateful actuators need state beyond the #493 copy contract')
        require(model.nplugin == 0, 'Plugin state is outside the #493 copy contract')
        require(np.all(model.geom_friction[self.pad] == [1., .005, .0001]),
                'Original palm_pad friction is not the fixed baseline')
        require(model.geom_bodyid[self.pad] == model.geom_bodyid[self.floor] == 0,
                'Pad/floor must remain stationary world geometry')
        self.start = mj.MjData(model)
        self.start.qpos[:], self.start.qvel[:] = qpos, qvel

    def drive(self, model, data):
        # Exact Recovery.drive with its zero offset; no learned channels.
        torque = 105. * (self.reference[self.qid] - data.qpos[self.qid]) - 5. * data.qvel[self.dof]
        jac = np.zeros((3, model.nv))
        mj.mj_jac(model, data, jac, None, data.geom_xpos[self.hand], int(model.geom_bodyid[self.hand]))
        torque -= 115. * jac[2, self.dof]
        unclipped = torque.copy()
        torque = np.clip(torque, -95., 95.)
        data.ctrl[:] = torque / self.gear
        return dict(saturated_actuators=int(np.count_nonzero(np.abs(unclipped) >= 95.)),
                    requested_torque_abs_max=float(np.max(np.abs(unclipped))),
                    applied_torque_abs_max=float(np.max(np.abs(torque))),
                    ctrl_abs_max=float(np.max(np.abs(data.ctrl))))


def no_external_force(data):
    require(np.all(data.xfrc_applied == 0) and np.all(data.qfrc_applied == 0),
            'External applied forces are forbidden')


def warmup(rig, budget):
    model, data = rig.model, rig.start
    loads = []
    last_upright = None
    for i in range(WARMUP):
        no_external_force(data)
        mj.mj_forward(model, data)
        rig.drive(model, data)
        if i >= WARMUP - 20:
            # Solve a disposable copy at the exact pre-integration state/control.
            # This recovers #493's last-20 step-solve preload without reading a
            # post-integration pose alongside stale contact/kinematic fields.
            probe = mj.MjData(model)
            restore_state(probe, state_snapshot(data))
            mj.mj_forward(model, probe)
            loads.append(sample(model, probe, rig)['hand_n'])
            last_upright = float(probe.body('Pelvis').xmat[8])
        budget.step(model, data)
    initial_load = float(np.mean(loads))
    require(initial_load >= 35. and last_upright >= .75,
            f'Unqualified #493 initial support: palm {initial_load:.6g} N, upright {last_upright}')
    require(abs(data.time - EVENT) < 1e-9, 'Common warmup did not end at .17 s')
    return dict(initial_palm_n_last20=initial_load,
                final_warmup_solve_upright=last_upright,
                samples=len(loads), phase='pre-integration, freshly solved disposable copies')


def signed_margin(points, center):
    # Literal #493 supporting-edge signed distance, positive inside.
    def cross(a, b, c):
        return (b[0]-a[0])*(c[1]-a[1]) - (b[1]-a[1])*(c[0]-a[0])
    points = sorted(set(map(tuple, points)))
    halves = []
    for chain in (points, points[::-1]):
        hull = []
        for point in chain:
            while len(hull) >= 2 and cross(*hull[-2:], point) <= 1e-10:
                hull.pop()
            hull.append(point)
        halves.extend(hull[:-1])
    if len(halves) < 3:
        return None
    return float(min(cross(a, b, center) / np.linalg.norm(np.subtract(b, a))
                     for a, b in zip(halves, halves[1:] + halves[:1])))


def sample(model, data, rig):
    """Call only immediately after mj_forward at the sampled qpos/qvel/ctrl/time."""
    hand_n = left_n = right_n = hand_t_sum = left_t_sum = right_t_sum = 0.
    hand_t = np.zeros(3)
    hand_slip, feet_slip, left_slip, right_slip, plane_error = [], [], [], [], []
    foot_points, hand_points, hand_geom, foot_geom = [], [], [], []
    hand_mu, foot_mu, contact_records = [], [], []
    hand_solved = feet_solved = hand_loaded = feet_loaded = 0
    force = np.zeros(6)
    for i in range(data.ncon):
        c = data.contact[i]
        a, b = map(int, c.geom)
        if rig.pad in (a, b) and rig.hand in (a, b):
            geom, surface = rig.hand, rig.pad
        elif rig.floor in (a, b) and (a in rig.foot_side or b in rig.foot_side):
            geom, surface = (a if a in rig.foot_side else b), rig.floor
        else:
            continue
        is_hand = surface == rig.pad
        (hand_geom if is_hand else foot_geom).append(float(c.dist))
        rec = dict(pair=[a, b], distance=float(c.dist), efc_address=int(c.efc_address),
                   friction=[float(x) for x in c.friction], pos=[float(x) for x in c.pos],
                   normal_n=None, tangent_n=None, slip_mps=None)
        contact_records.append(rec)
        if c.efc_address < 0:
            continue
        mj.mj_contactForce(model, data, i, force)
        n = max(0., float(force[0]))
        tangent = float(np.linalg.norm(force[1:3]))
        orient = c.frame.reshape(3, 3)
        require(np.allclose(orient @ orient.T, np.eye(3), atol=1e-6), 'Nonorthogonal contact frame')
        # #493 assertion uses the actual per-contact solved coefficient, also in B.
        require(tangent <= float(c.friction[0]) * n + 1e-6, 'Solved friction bound violated')
        rec.update(normal_n=n, tangent_n=tangent)
        if is_hand:
            hand_solved += 1
            hand_mu.append(float(c.friction[0]))
            hand_n += n
            hand_t += orient[1:].T @ force[1:3] * (1 if geom == b else -1)
            hand_t_sum += tangent
        else:
            feet_solved += 1
            foot_mu.append(float(c.friction[0]))
            if rig.foot_side[geom] == 'L':
                left_n += n
                left_t_sum += tangent
            else:
                right_n += n
                right_t_sum += tangent
        if n <= 1.:
            continue
        jacobian = np.zeros((3, model.nv))
        mj.mj_jac(model, data, jacobian, None, c.pos, int(model.geom_bodyid[geom]))
        slip = float(np.linalg.norm(orient[1:] @ jacobian @ data.qvel))
        rec['slip_mps'] = slip
        if is_hand:
            hand_loaded += 1
            hand_slip.append(slip)
            hand_points.append(c.pos[:2].copy())
        else:
            feet_loaded += 1
            foot_points.append(c.pos[:2].copy())
            feet_slip.append(slip)
            (left_slip if rig.foot_side[geom] == 'L' else right_slip).append(slip)
        top = data.geom_xpos[surface, 2] + model.geom_size[surface, 2]
        plane_error.append(max(0., abs(float(c.pos[2]) - top) - abs(float(c.dist))))
    com = data.subtree_com[model.body('Pelvis').id].copy()
    return dict(hand_n=hand_n, hand_t=float(np.linalg.norm(hand_t)), hand_t_sum=hand_t_sum,
                hand_ratio=float(np.linalg.norm(hand_t) / hand_n) if hand_n else None,
                hand_sum_ratio=hand_t_sum / hand_n if hand_n else None,
                hand_slip=max(hand_slip, default=None), feet_slip=max(feet_slip, default=None),
                left_slip=max(left_slip, default=None), right_slip=max(right_slip, default=None),
                left_n=left_n, right_n=right_n, left_t_sum=left_t_sum, right_t_sum=right_t_sum,
                left_ratio=left_t_sum / left_n if left_n else None,
                right_ratio=right_t_sum / right_n if right_n else None,
                hand_geom_count=len(hand_geom), foot_geom_count=len(foot_geom),
                hand_solved_count=hand_solved, foot_solved_count=feet_solved,
                hand_loaded_count=hand_loaded, foot_loaded_count=feet_loaded,
                min_hand_dist=min(hand_geom, default=None), min_foot_dist=min(foot_geom, default=None),
                solved_hand_mu_min=min(hand_mu, default=None), solved_hand_mu_max=max(hand_mu, default=None),
                solved_foot_mu_min=min(foot_mu, default=None), solved_foot_mu_max=max(foot_mu, default=None),
                com_x=float(com[0]), com_y=float(com[1]), com_z=float(com[2]),
                foot_polygon_margin=signed_margin(foot_points, com[:2]),
                hand_foot_xy_polygon_margin=signed_margin(foot_points + hand_points, com[:2]),
                plane_residual=max(plane_error, default=None),
                upright=float(data.body('Pelvis').xmat[8]), head_z=float(data.body('Head').xpos[2]),
                root_speed=float(np.linalg.norm(data.qvel[:3])),
                foot_points=json.dumps(np.asarray(foot_points).tolist()),
                hand_points=json.dumps(np.asarray(hand_points).tolist()),
                contacts=json.dumps(contact_records, allow_nan=False))
