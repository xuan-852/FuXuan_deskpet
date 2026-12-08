"""Limit the synchronous control input to fields actually consumed by Mode A."""
from types import SimpleNamespace
from typing import NamedTuple

from benchmark import mj, np
from qp_observer import compact_observer


class QPContact(NamedTuple):
    index: int
    end: str
    point: np.ndarray
    frame_on_robot: np.ndarray
    mu: np.ndarray
    normal_n: float
    jacobian: np.ndarray

    @property
    def solved(self):
        return True


def input_contacts(model, data, rig):
    named = {int(geom): (side + "_foot", rig.floor) for geom, side in rig.foot_side.items()}
    named[rig.hand] = "L_palm", rig.pad
    contacts = []
    wrench = np.empty(6)
    for index in range(data.ncon):
        contact = data.contact[index]
        if contact.efc_address < 0:
            continue
        a, b = map(int, contact.geom)
        end, surface = named.get(a, ("", -1))
        if surface == b:
            geom, sign = a, -1.
        else:
            end, surface = named.get(b, ("", -1))
            if surface != a:
                continue
            geom, sign = b, 1.
        mj.mj_contactForce(model, data, index, wrench)
        normal = max(0., float(wrench[0]))
        if normal == 0.:
            continue
        jac = np.zeros((3, model.nv))
        mj.mj_jac(model, data, jac, None, contact.pos, int(model.geom_bodyid[geom]))
        contacts.append(QPContact(index, end, contact.pos.copy(), sign * contact.frame.reshape(3, 3),
                                  contact.friction[:2].copy(), normal, jac))
    return contacts


def runtime_inputs():
    def trim(code):
        # Preserve the native state/mass calculations and touchdown geometry.
        a = code.index("    hand_geoms = ")
        b = code.index("    right_foot_candidates = []", a)
        code = code[:a] + "    contacts = _input_contacts(model, data, rig)\n" + code[b:]
        a = code.index("    active_left_palm =")
        code = code[:a] + """
    return SimpleNamespace(
        generation=generation, qpos=data.qpos, qvel=data.qvel, bias=data.qfrc_bias,
        pelvis_rotation=data.xmat[root].reshape(3, 3), pelvis_omega=omega,
        com=com, com_velocity=velocity, contacts=contacts, legacy_hand_jacobian=hand_jac,
        right_foot_height=foot_height - floor_z, right_foot_normal_velocity=foot_normal_velocity,
        right_foot_normal_jacobian=normal_jacobian, right_leg_driven_dofs=tuple(sorted(right_leg_dofs)),
        left_arm_driven_dofs=tuple(sorted(left_arm_dofs)),
        right_foot_normal_acceleration_per_torque=normal_acceleration_per_torque,
        left_palm_xy_acceleration_per_torque=(),
    ), inertia
"""
        return code

    observe = compact_observer(transform=trim)
    observe.__globals__["_input_contacts"] = input_contacts
    observe.__globals__["SimpleNamespace"] = SimpleNamespace
    return observe
