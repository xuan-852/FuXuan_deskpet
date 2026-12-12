set -eu
source ~/fuxuan_mjwarp/.venv/bin/activate
export FUXUAN_G3_XML="$PWD/robot_mjwarp.xml" PYTHONDONTWRITEBYTECODE=1 MUJOCO_GL=egl WANDB_MODE=disabled
export TMPDIR="$PWD"
echo "f1adaa4722b21244a698f207ae85a9f066cc4bf526b05fa2ffc5f628bdc13a69  robot_mjwarp.xml" | sha256sum -c -
export PYTHONPATH="$PWD/research/g3_step9d:${PYTHONPATH:-}"
