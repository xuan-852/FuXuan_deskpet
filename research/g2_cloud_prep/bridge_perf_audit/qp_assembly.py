"""Optimize QP assembly while preserving the frozen objective and rows."""
from collections import defaultdict
import inspect
from time import perf_counter_ns

from benchmark import np, physics


class SparseColumns:
    def __init__(self):
        self.structures = {}

    def __call__(self, matrix):
        mask = matrix.T != 0.
        key = (matrix.shape, np.packbits(mask).tobytes())
        if key not in self.structures:
            columns, rows = np.nonzero(mask)
            ptr = np.r_[0, np.bincount(columns, minlength=matrix.shape[1]).cumsum()].astype(np.int32)
            flat = rows * matrix.shape[1] + columns
            self.structures[key] = ptr, rows.astype(np.int32), flat, np.empty(len(flat))
        ptr, rows, flat, values = self.structures[key]
        np.take(matrix, flat, out=values)
        return ptr, rows, values


def vector_assembly(active, dof, ends, config, com):
    n_c = len(active)
    n_f = n_c * 3
    frames = np.asarray([c.frame_on_robot for c in active]).transpose(0, 2, 1)
    pos = np.asarray([c.point for c in active]) - com
    cross = np.cross(pos[:, None, :], frames.transpose(0, 2, 1)).transpose(0, 2, 1)
    jac = np.asarray([c.jacobian for c in active])[:, :, dof]
    torque = (jac.transpose(0, 2, 1) @ frames).transpose(1, 0, 2).reshape(len(dof), n_f)
    wrench = np.concatenate((frames, cross), axis=1).transpose(1, 0, 2).reshape(6, n_f)
    endpoint = np.zeros((len(ends), n_f))
    for slot, end in enumerate(ends):
        endpoint[slot, ::3] = [c.end == end for c in active]
    rays = config.cone_rays
    directions = np.pi * (2. * np.arange(rays) + 1.) / rays
    mu = np.asarray([c.mu[:2] for c in active])
    coeff = np.broadcast_to(np.column_stack((np.full(rays, -np.cos(np.pi / rays)),
                                            np.cos(directions), np.sin(directions))),
                            (n_c, rays, 3)).copy()
    coeff[:, :, 1:] /= mu[:, None, :]
    cone = np.zeros((n_c, rays, n_f + len(ends)))
    slots = np.arange(n_c)
    for axis in range(3):
        cone[slots, :, 3*slots + axis] = coeff[:, :, axis]
    force_weights = np.tile((config.qp_w_fn, config.qp_w_ft, config.qp_w_ft), n_c)
    return wrench, torque, endpoint, frames, force_weights, cone.reshape(n_c*rays, -1)


def vectorize(code):
    start = code.index("            wrench_map_f =")
    end = code.index("            # Stateless strictly-convex QP", start)
    code = code[:start] + """
            (wrench_map_f, torque_map_f, endpoint_map_f, _frames, wf_diag, cone_rows) = _assemble(
                active, dof, ends, config, np.asarray(snapshot.com, dtype=float))
""" + code[end:]
    code = code.replace("forces = (force_world_map_f @ f_sol).reshape(-1, 3)",
                        "forces = (_frames @ f_sol.reshape(-1, 3, 1)).reshape(-1, 3)")
    return code


def highs_vector_controller(samples, warm=False):
    code = vectorize(inspect.getsource(physics.g.control))
    code = code.replace("            n_c = len(active)", "            _qp_start = _clock()\n            n_c = len(active)")
    code = code.replace("                pass_status = solver.passModel(qp_model)\n",
                        "                _solve_start = _clock()\n"
                        "                pass_status = solver.passModel(qp_model)\n"
                        "                _key = tuple((c.index, c.end) for c in active), a_all.shape\n"
                        "                if _warm and _key in _previous:\n"
                        "                    solver.setSolution(n_var, np.arange(n_var, dtype=np.int32), _previous[_key])\n")
    code = code.replace("                reported_ok =", "                _solve_elapsed = _clock() - _solve_start\n                reported_ok =")
    code = code.replace("                if finite:\n                    ax =", "                _kkt_start = _clock()\n                if finite:\n                    ax =")
    code = code.replace("                info = solver.getInfo()", "                _samples['highs_plus_kkt'].append(_solve_elapsed + _clock() - _kkt_start)\n"
                                                              "                info = solver.getInfo()")
    code = code.replace("                if solver_success:\n                    raw = candidate_raw",
                        "                if solver_success:\n"
                        "                    if _warm:\n"
                        "                        _previous[_key] = x_sol.copy()\n"
                        "                    raw = candidate_raw")
    code = code.replace("        else:\n            fallback_reason = 'no_measured_loaded_contacts'",
                        "            _samples['qp_allocation_total'].append(_clock() - _qp_start)\n"
                        "        else:\n            fallback_reason = 'no_measured_loaded_contacts'")
    ns = dict(vars(physics.g), _assemble=vector_assembly, sparse_columns=SparseColumns(),
              _clock=perf_counter_ns, _samples=samples, _warm=warm, _previous={})
    exec(compile(code, inspect.getsourcefile(physics.g.control), "exec"), ns)
    return ns["control"]
