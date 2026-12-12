#!/usr/bin/env bash
set -euo pipefail
cd /mnt/e/codex-formal-l2
export WANDB_MODE=disabled MUJOCO_GL=egl PYTHONDONTWRITEBYTECODE=1 PYTHONOPTIMIZE=0
exec timeout -k 3 5397 "$HOME/fuxuan_mjwarp/.venv/bin/python" -u _g3_step9c_astra_guard.py formal
