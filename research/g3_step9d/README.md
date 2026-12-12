# G3 Step9D

Isolated local flat-ground locomotion research only. Requires the installed
WSL mjlab G3 task, the audited robot XML in the scratch working directory
and the original Step9C model_400 checkpoint. env.sh and train.py check
their SHA256 values. Run from a new scratch directory with MANIFEST.json.
Keep this source directory intact for the lifetime of the run.

After sourcing env.sh, use paired.py before with the checkpoint path as
second argument, then guard.py smoke. The three seeds compare swapped
yaw commands on the same 16 environments after checking reset state.
The 2026-12-13 baseline measured bias -0.035 and gain 0.043. The validated
10-round smoke verified actor and critic weight changes and saved a
checkpoint. These results do not establish generalization.

Formal execution and post-run video validation are not yet verified.
Use timeout -k 30s 5400s python -u guard.py formal from the same working
directory with the appropriate script path. Creating formal/STOP requests
a controlled stop, recorded as interrupted. Check the latest checkpoint
before resuming. VERIFIED indicates execution, not model acceptance.
