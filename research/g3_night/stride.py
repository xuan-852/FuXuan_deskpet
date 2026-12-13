"""Rate-aware turning clock. The version is part of the checkpoint contract."""
from pathlib import Path
import sys
import runpy

def install(version):
    import natural
    import torch
    if version == "9e-v1":
        return
    strength={"turn-v2":.29,"turn-v3":.41}[version]

    def turn_clock(env,cmd):
        delay=natural.turning(cmd)*(strength+.25*(.4-cmd[:,2].abs().clamp_max(.6)))
        env._phase0.sub_(delay*(env.step_dt/natural.PERIOD)).remainder_(1.)

    def clearance(env):
        blend=natural.turning(env.command_manager.get_command("twist"))
        excess=(natural.sole_heights(env)-.037).clamp_min(0).square().sum(1)
        return (1-blend)*natural.feet_swing_clearance(env)-blend*3.0*(1-torch.exp(-excess/.024**2))

    natural.cadence=turn_clock
    natural.clearance=clearance


if __name__=="__main__":
    root=Path(__file__).resolve().parent
    old=root.parent/"g3_step9e"
    sys.path.insert(0,str(old))
    version,script=sys.argv[1:3]
    assert script in ("advance.py","paired.py","video.py","probe.py","holdout.py")
    install(version)
    src=(root if script in ("advance.py","holdout.py") else old)/script
    sys.argv=[str(src),*sys.argv[3:]]
    runpy.run_path(str(src),run_name="__main__")
