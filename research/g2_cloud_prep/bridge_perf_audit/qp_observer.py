"""Use MuJoCo native equivalents for compact QP inputs."""
import inspect

from benchmark import physics


def compact_observer(transform=None):
    code = inspect.getsource(physics.g.observe)
    start = code.index("    for body in (() if reaction_only")
    end = code.index("    velocity /= mass", start)
    old = code[start:end].replace("for body in (() if reaction_only else bodies)", "for body in bodies")
    code = code[:start] + """
    if compact and not reaction_only:
        mj.mj_subtreeVel(model, data)
        velocity = mass * data.subtree_linvel[root].copy()
    elif not reaction_only:
""" + "".join("    " + line for line in old.splitlines(keepends=True)) + code[end:]
    code = code.replace("        jac, surface_jac = np.zeros((3, model.nv)), np.zeros((3, model.nv))",
                        "        jac = np.zeros((3, model.nv))")
    code = code.replace(
        "        mj.mj_jac(model, data, surface_jac, None, c.pos, int(model.geom_bodyid[surface]))\n"
        "        slip = float(np.linalg.norm(frame[1:] @ (jac - surface_jac) @ data.qvel)) if solved else None",
        "        surface_body = int(model.geom_bodyid[surface])\n"
        "        relative_jac = jac\n"
        "        if surface_body:\n"
        "            surface_jac = np.zeros_like(jac)\n"
        "            mj.mj_jac(model, data, surface_jac, None, c.pos, surface_body)\n"
        "            relative_jac = jac - surface_jac\n"
        "        slip = float(np.linalg.norm(frame[1:] @ relative_jac @ data.qvel)) if solved else None\n"
        "        if compact:\n"
        "            jac.setflags(write=False)")
    code = code.replace("() if reaction_only else matrix(jac))",
                        "() if reaction_only else jac if compact else matrix(jac))")
    a = code.index("    mass_matrix = np.empty(")
    b = code.index("    floor_z =", a)
    code = code[:a] + """
    if compact and not need_palm_null:
        native = np.empty((1, model.nv))
        mj.mj_solveM(model, data, native, np.ascontiguousarray(normal_jacobian[None]))
        normal_acceleration_per_torque = native[0]
    else:
""" + "".join("    " + line for line in code[a:b].splitlines(keepends=True)) + code[b:]
    if transform is not None:
        code = transform(code)
    ns = dict(vars(physics.g))
    exec(compile(code, inspect.getsourcefile(physics.g.observe), "exec"), ns)
    return ns["observe"]
