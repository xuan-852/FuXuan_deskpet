"""Screen the two forearms and hands before accepting a bilateral prediction.

The rig pins are checked by runtime.bootstrap. Capsule separations are a coarse
source-skeleton sanity check, not contact forces or a guarantee for rendered
fingers, clothing, meshes or a different rig.
"""
from functools import lru_cache
from xml.etree import ElementTree

import numpy as np
from scipy.spatial.transform import Rotation

from features47 import JOINTS
from guard47 import _clearance
from rig47 import _MODEL
from runtime import STAGE_SCALE
from soma import SOURCE


@lru_cache(maxsize=1)
def _capsules(bundle):
    rig = ElementTree.parse(bundle/"small/soma.xml")

    def capsule(name):
        el = rig.find(f".//body[@name='{name}']/geom[@name='{name}']")
        if el is None or el.get("type") != "capsule":
            raise ValueError("Missing SOMA arm capsule")
        center = np.fromstring(el.get("pos"), sep=" ") @ _MODEL
        q = np.fromstring(el.get("quat"), sep=" ")
        axis = Rotation.from_quat(q[[1, 2, 3, 0]]).as_matrix()[:, 2] @ _MODEL
        radius, half = np.fromstring(el.get("size"), sep=" ")
        return (JOINTS.index(name), SOURCE.index(name),
                center - half*axis, center + half*axis, radius)

    return [[capsule(side + part) for part in ("Hand", "ForeArm")]
            for side in ("Left", "Right")]


def clearance(engine, p, r):
    """Signed surface distance over the entire 30 Hz proposal, in stage metres."""
    def segment(joint, slot, a, b, radius):
        world = r[:, joint] @ engine.offsets[slot]
        return p[:, joint] + world @ a, p[:, joint] + world @ b, radius

    left, right = [[segment(*shape) for shape in arm] for arm in _capsules(engine.bundle)]
    gaps = [_clearance(a, b, c, d) - ra - rb
            for a, b, ra in left for c, d, rb in right]
    minimum = float(np.min(gaps)) * STAGE_SCALE
    if not np.isfinite(minimum):
        raise ValueError("Invalid paired arm geometry")
    return minimum
