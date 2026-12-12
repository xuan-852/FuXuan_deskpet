#!/usr/bin/env bash
set -euo pipefail
cd /mnt/e/codex-formal-l2
log="$PWD/step9c_astra_$(date +%Y%m%d_%H%M%S)_$$.log"
nohup setsid bash "$PWD/_g3_step9c_astra_90m.sh" </dev/null >"$log" 2>&1 &
echo "PID=$! log=$log"
