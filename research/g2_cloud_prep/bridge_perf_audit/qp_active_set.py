"""KKT-certified active-set reuse, with same-frame frozen HiGHS fallback."""
from collections import Counter

from benchmark import np, physics
from qp_assembly import SparseColumns


class CertifiedActiveSet:
    def __init__(self):
        self.patterns = {}
        self.pack = SparseColumns()
        self.status = Counter()
        self.iterations = []

    @property
    def workspaces(self):
        return self.patterns

    @staticmethod
    def candidate(P, q, matrix, lower, upper, active, signs):
        B = matrix[active]
        target = np.where(signs > 0., lower[active], upper[active])
        if not np.isfinite(target).all():
            return None
        n, k = len(q), len(active)
        kkt = np.empty((n+k, n+k))
        kkt[:n, :n], kkt[:n, n:], kkt[n:, :n], kkt[n:, n:] = P, B.T, B, 0.
        try:
            value = np.linalg.solve(kkt, np.r_[-q, target])
        except np.linalg.LinAlgError:
            return None
        x, d = value[:n], -value[n:]
        ax = matrix @ x
        primal = max(float(np.max(lower - ax)), float(np.max(ax - upper)))
        stationarity = float(np.max(np.abs(P @ x + q - B.T @ d)))
        complementarity = float(np.max(np.abs(d * (ax[active] - target)))) if k else 0.
        if (not np.isfinite(value).all() or min(d * signs, default=0.) < 0.
                or max(primal, stationarity, complementarity) >= 1.e-8):
            return None
        dual = np.zeros(len(matrix))
        dual[active] = d
        return x, dual

    def __call__(self, active, P, q, A, lower, upper, lo, hi, n_cone, n_end, n_torque,
                 iteration_limit=None):
        del n_cone, n_end, n_torque
        key = tuple((c.index, c.end) for c in active), A.shape
        m, n = A.shape
        if key in self.patterns:
            support, signs = self.patterns[key]
            opt = self.candidate(P, q, np.vstack((A, np.eye(n))), np.r_[lower, lo],
                                 np.r_[upper, hi], support, signs)
            if opt is not None:
                x, dual = opt
                self.status["certified_reuse"] += 1
                return x, dual[:m], dual[m:], True, "certified_reuse", 0

        core = physics.g.highs_core
        model = core.HighsModel()
        lp = model.lp_
        lp.num_row_, lp.num_col_ = m, n
        lp.col_cost_, lp.col_lower_, lp.col_upper_ = q.tolist(), lo.tolist(), hi.tolist()
        lp.row_lower_, lp.row_upper_ = lower.tolist(), upper.tolist()
        lp.a_matrix_.format_ = core.MatrixFormat.kColwise
        lp.a_matrix_.start_, lp.a_matrix_.index_, lp.a_matrix_.value_ = self.pack(A)
        hessian = model.hessian_
        hessian.dim_, hessian.format_ = n, core.HessianFormat.kTriangular
        hessian.start_, hessian.index_, hessian.value_ = self.pack(np.tril(P))
        solver = core._Highs()
        solver.setOptionValue("output_flag", False)
        solver.setOptionValue("threads", 1)
        solver.setOptionValue("qp_regularization_value", 0.)
        if iteration_limit is not None:
            solver.setOptionValue("qp_iteration_limit", iteration_limit)
        for name in ("primal_feasibility_tolerance", "dual_feasibility_tolerance",
                     "primal_residual_tolerance", "dual_residual_tolerance",
                     "kkt_tolerance", "optimality_tolerance"):
            solver.setOptionValue(name, 1.e-11)
        loaded = solver.passModel(model)
        ran = solver.run()
        status = solver.getModelStatus()
        allowed = (core.HighsStatus.kOk, core.HighsStatus.kWarning)
        ok = loaded in allowed and ran in allowed and status == core.HighsModelStatus.kOptimal
        result = solver.getSolution()
        x, y, z = map(np.asarray, (result.col_value, result.row_dual, result.col_dual))
        if ok and np.isfinite(y).all() and np.isfinite(z).all():
            signed = np.r_[y, z]
            indices = np.flatnonzero(np.abs(signed) > 1.e-9)
            self.patterns[key] = indices, np.sign(signed[indices])
        iterations = int(solver.getInfo().qp_iteration_count)
        self.status["fallback:" + str(status)] += 1
        self.iterations.append(iterations)
        return x, y, z, ok, str(status), iterations
