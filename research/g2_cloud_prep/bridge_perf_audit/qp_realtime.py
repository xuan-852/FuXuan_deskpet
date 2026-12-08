"""Closed-loop test of OSQP sparse updates and lower QP cadences."""
import argparse
from collections import Counter, defaultdict
from contextlib import ExitStack
import inspect
import json
from time import perf_counter_ns, process_time_ns
from unittest.mock import patch

from benchmark import HERE, PREP, StandingArmEnv, controller_trace, distribution, mj, np, physics, protections, tasks
from cloud_env.train_l2_ppo import NumpyPolicy

from scipy.sparse import csc_matrix
from qp_assembly import highs_vector_controller, vectorize, vector_assembly
from qp_active_set import CertifiedActiveSet
from qp_observer import compact_observer


class SparseWorkspace:
    """Cache CSC structure, value buffers and the native workspace."""
    def __init__(self, P, A, topology):
        n = P.shape[0]
        self.p_cols, self.p_rows = np.tril_indices(n)
        # Structure is independent of momentary zeros of contact Jacobians.
        ar, ac = np.nonzero(topology.T)
        self.a_rows, self.a_cols = ac, ar
        self.hessian = csc_matrix((np.empty(len(self.p_rows)), (self.p_rows, self.p_cols)), shape=P.shape)
        self.constraints = csc_matrix((np.empty(len(ar)), (ac, ar)), shape=(A.shape[0] + n, n))
        self.p_index = self.p_rows * n + self.p_cols
        self.a_index = self.a_rows * n + self.a_cols
        self.stacked = np.vstack((A, np.eye(n)))
        self.low = np.empty(A.shape[0] + n)
        self.high = np.empty_like(self.low)
        import osqp
        self.solver = osqp.OSQP()
        self.initialized = False

    def solve(self, P, q, A, lower, upper, lo, hi, warm):
        m = A.shape[0]
        self.stacked[:m] = A
        self.low[:m], self.low[m:] = lower, lo
        self.high[:m], self.high[m:] = upper, hi
        np.take(P, self.p_index, out=self.hessian.data)
        np.take(self.stacked, self.a_index, out=self.constraints.data)
        if self.initialized:
            self.solver.update(Px=self.hessian.data, Ax=self.constraints.data, q=q, l=self.low, u=self.high)
        else:
            self.solver.setup(P=self.hessian, q=q, A=self.constraints, l=self.low, u=self.high,
                              verbose=False, warm_starting=warm, polishing=True,
                              eps_abs=1.e-9, eps_rel=0., max_iter=4000, check_termination=10)
            self.initialized = True
        result = self.solver.solve(raise_error=False)
        return result.x, -result.y[:m], -result.y[m:], result.info


class OSQPSolver:
    def __init__(self, warm, samples):
        self.warm = warm
        self.samples = samples
        self.workspaces = {}
        self.status = Counter()
        self.iterations = []

    def __call__(self, active, P, q, A, lower, upper, lo, hi, n_cone, n_end, n_torque, iteration_limit=None):
        # Include contact endpoint order and swing-row shape in the cache key.
        key = (tuple(c.end for c in active), A.shape, n_cone, n_end, n_torque)
        if key not in self.workspaces:
            n = len(q)
            mask = np.zeros((A.shape[0] + n, n), dtype=bool)
            force_dims = 3 * len(active)
            rays = n_cone // len(active)
            for i in range(len(active)):
                mask[i*rays:(i+1)*rays, 3*i:3*i+3] = True
            mask[n_cone:n_cone + n_torque, :force_dims] = True
            mask[n_cone + n_torque:A.shape[0], :] = True
            mask[A.shape[0]:] = np.eye(n, dtype=bool)
            self.workspaces[key] = SparseWorkspace(P, A, mask)
        x, y, z, info = self.workspaces[key].solve(P, q, A, lower, upper, lo, hi, self.warm)
        self.status[info.status] += 1
        self.iterations.append(int(info.iter))
        return x, y, z, info.status_val == 1, info.status, info.iter


def replace_once(code, old, new):
    if code.count(old) != 1:
        raise ValueError(f"Frozen source anchor drift: {old!r}")
    return code.replace(old, new)


def adapter_controller(adapter, samples, vector=False, transform=None):
    code = inspect.getsource(physics.g.control)
    if vector:
        code = vectorize(code)
    start = code.index("                qp_model =")
    end = code.index("                f_sol = x_sol[:n_f]")
    code = code[:start] + """
                _solve_start = _clock()
                x_sol, y_dual, z_dual, reported_ok, model_status, _iterations = _solve(
                    active, hess_mat, grad_vec, a_all, row_lower, row_upper, col_lower, col_upper,
                    len(cone_rows), n_ends, len(base_torque), config.qp_iteration_limit)
                _solve_elapsed = _clock() - _solve_start
                pass_status = run_status = model_status
""" + code[end:]
    code = replace_once(code, "                if finite:\n                    ax =",
                        "                _kkt_start = _clock()\n                if finite:\n                    ax =")
    code = replace_once(code, "                info = solver.getInfo()",
                        "                _samples['solver_plus_kkt'].append(_solve_elapsed + _clock() - _kkt_start)")
    code = replace_once(code, "iterations=int(info.qp_iteration_count)", "iterations=int(_iterations)")
    code = replace_once(code, "                method='highs-qp-active-set',", "                method='alternate_qp',")
    code = replace_once(code, "            n_c = len(active)", "            _qp_start = _clock()\n            n_c = len(active)")
    code = replace_once(code, "        else:\n            fallback_reason = 'no_measured_loaded_contacts'",
                        "            _samples['qp_allocation_total'].append(_clock() - _qp_start)\n"
                        "        else:\n            fallback_reason = 'no_measured_loaded_contacts'")
    if transform is not None:
        code = transform(code)
    ns = dict(vars(physics.g), _clock=perf_counter_ns, _solve=adapter, _samples=samples,
              _assemble=vector_assembly)
    exec(compile(code, inspect.getsourcefile(physics.g.control), "exec"), ns)
    return ns["control"]


class HeldControl:
    """Keep last applied command, while sampling every actual physics state."""
    def __init__(self, cadence):
        self.period = 500 // cadence
        self.previous = None
        self.calls = 0

    def should_hold(self, index):
        return self.previous is not None and index % self.period != 0

    def store(self, command):
        self.previous = command
        self.calls += 1

    def frame(self):
        code = inspect.getsource(physics.frame)
        a = code.index("    mj.mj_forward(model, data)")
        b = code.index("    else:\n        torque = np.clip", a)
        code = code[:a] + """
    if mode == "A" and _hold.should_hold(index):
        cmd = _hold.previous
        torque = np.asarray(cmd["joint_torque"])
        data.ctrl[:] = cmd["ctrl"]
    el""" + code[a:b].replace("    if mode == \"A\":\n", "if mode == \"A\":\n        mj.mj_forward(model, data)\n", 1).removeprefix("    mj.mj_forward(model, data)\n") + "        _hold.store(cmd)\n" + code[b:]
        ns = dict(vars(physics), _hold=self)
        exec(compile(code, inspect.getsourcefile(physics.frame), "exec"), ns)
        return ns["frame"]


def run(policy, independent, mode, cadence):
    env = StandingArmEnv(diagnostics=True)
    obs, _ = env.reset(seed=101, options=dict(terrain_mm=(0, 0), task="support", perturbation_seed=101,
                                             independent_stand=independent))
    samples = defaultdict(list)
    adapter = OSQPSolver(mode == "osqp_warm", samples) if mode.startswith("osqp_") else None
    if mode.startswith("certified_"):
        adapter = CertifiedActiveSet()
    if adapter:
        controller = adapter_controller(adapter, samples, vector=mode.startswith("certified_"))
    elif mode.startswith("highs_vector"):
        controller = highs_vector_controller(samples, warm=mode.endswith("_warm"))
    else:
        controller = controller_trace(samples)
    held = HeldControl(cadence)
    rows, steps, decisions = [], 0, 0
    action = np.zeros(41)
    with ExitStack() as stack:
        stack.enter_context(patch.object(physics.g, "control", controller))
        if mode == "certified_native":
            stack.enter_context(patch.object(physics.g, "observe", compact_observer()))
        stack.enter_context(patch.object(physics, "frame", held.frame()))
        wall_start, cpu_start = perf_counter_ns(), process_time_ns()
        for _ in range(150):
            action[:29] = policy(obs)
            obs, _, terminated, truncated, info = env.step(action)
            decisions += 1
            steps += info["substeps"]
            rows.extend(info["physics_frames"])
            if terminated or truncated:
                break
        wall = (perf_counter_ns() - wall_start) / 1.e9
        cpu = (process_time_ns() - cpu_start) / 1.e9
    solve_times = samples["solver_plus_kkt"] if adapter else samples["highs_plus_kkt"]
    feet = tasks.FEET
    minimum = min(r["normal_n"][foot] for r in rows for foot in feet)
    max_slip = max((r["slip_mps"][foot] or 0.) for r in rows for foot in feet) * 1000.
    failures = Counter(r["qp_failure"] or "unspecified" for r in rows
                       if r["frame"] % held.period == 0 and not r["qp_success"])
    count = sum((tasks.recovery_ok(row) if independent else row["qualified"])
                for row in rows if row["frame"] >= 1000)
    peak = max(r["peak_tau"] for r in rows)
    return dict(case="feet_only" if independent else "palm_support", method=mode, control_hz=cadence,
                physical_steps=steps, policy_steps=decisions, wall_s=wall, cpu_s=cpu,
                rtf=wall / (steps*.002), qp=distribution(solve_times), qp_allocation=distribution(samples["qp_allocation_total"]),
                qp_frames=held.calls,
                qp_failures=dict(failures), qp_solver_status=dict(adapter.status) if adapter else {},
                qp_workspaces=len(adapter.workspaces) if adapter else None,
                solver_mean_iterations=float(np.mean(adapter.iterations)) if adapter and adapter.iterations else None,
                terminal_pass_frames=count, min_foot_load_n=minimum, peak_foot_slip_mm_s=max_slip,
                peak_tau_nm=peak, fallen=terminated,
                max_kkt_residual=max((max(r["primal_violation"] or 0., r["dual_stationarity"] or 0.)
                                      for r in rows if r["qp_success"]), default=None),
                safety_pass=steps == 1500 and count == 501 and not failures and not terminated
                and minimum >= 25. and max_slip <= 50. and peak <= 95.)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("variants", nargs="+", help="solver:Hz, e.g. highs:250 osqp_warm:500")
    p.add_argument("--output", required=True)
    args = p.parse_args()
    before = protections()
    with np.load(PREP / "l2_run02_pilot/outputs/cloud_200k/best_policy.npz", allow_pickle=False) as arrays:
        policy = NumpyPolicy(arrays)
    rows = []
    for variant in args.variants:
        name, hz = variant.split(":")
        for independent in (False, True):
            row = run(policy, independent, name, int(hz))
            rows.append(row)
            print(json.dumps(row, allow_nan=False), flush=True)
    assert before == protections()
    (HERE / args.output).write_text(json.dumps(dict(cases=rows, protected=before), indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
