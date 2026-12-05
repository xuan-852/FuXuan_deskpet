"""Replay both ONNX policies on shared histories and prepare official-rig frames."""
import argparse
import json
from pathlib import Path

import numpy as np
import onnxruntime as ort
import torch

from curation.prepare_character_review import frames_from_poses
from curation.prepare_joint_control import RIG_PATH
from bvh import matrix_to_quaternion
from retarget import Retargeter, yaw_basis
from rig import load_rig
from schema import HIST_LEN, POSE_DIM, ROT_DIM, rot6d_to_matrix
from train_joint_planar import rollout
from train_joint_turn import GOALS_DEG, TEST_CHUNKS, plan_goal, turn_rollout


def predictor(path):
    options = ort.SessionOptions()
    options.intra_op_num_threads = options.inter_op_num_threads = 1
    session = ort.InferenceSession(str(path), options, providers=['CPUExecutionProvider'])
    condition = session.get_inputs()[1].name
    return lambda history, goal: torch.from_numpy(session.run(None, {
        'history': history.numpy(), condition: goal.numpy(),
    })[0])


def prepare(baseline, candidate):
    torch.set_num_threads(2)
    metadata = json.loads((baseline/'report.json').read_text(encoding='utf-8'))
    rig = Retargeter(load_rig(RIG_PATH))
    bones = list(rig.human_index)
    paths = {'heading': predictor(baseline/'joint_turn.onnx'),
             'planar': predictor(candidate/'joint_planar.onnx')}
    clips, metrics, samples = [], [], []
    with np.load(candidate/'paired.npz', allow_pickle=False) as archive:
        for subject in metadata['new_performers']:
            i = next(i for i, row in enumerate(metadata['independent_seeds']) if row['subject'] == subject)
            history = torch.from_numpy(archive['history'][i:i+1])
            for name, predict in paths.items():
                for degrees, tag in zip(GOALS_DEG, ('left', 'hold', 'right'), strict=True):
                    yaw = plan_goal(torch.deg2rad(torch.tensor([[degrees]], dtype=history.dtype)), TEST_CHUNKS)
                    target = torch.stack([torch.zeros_like(yaw), torch.zeros_like(yaw), yaw], -1)
                    result = (turn_rollout(predict, history, yaw, TEST_CHUNKS) if name == 'heading' else
                              rollout(predict, history, target, TEST_CHUNKS))[0].numpy()
                    key = f'{"heading_only" if name == "heading" else "planar_heading"}_{tag}'
                    replay_difference = float(np.abs(result - archive[key][i]).max())
                    pose = np.concatenate((history[0].numpy(), result))
                    frames = frames_from_poses(pose[:, :POSE_DIM])
                    fingers = rot6d_to_matrix(pose[:, POSE_DIM:].reshape(-1, 30, 6))
                    quats = np.array([matrix_to_quaternion(m) for m in fingers.reshape(-1, 3, 3)])
                    for frame, hand in zip(frames, quats.reshape(len(pose), 120), strict=True):
                        frame['q'].extend(hand.tolist())
                    cid = f'{name}-{subject}-{tag}'
                    clips.append(dict(id=cid, frames=frames))
                    soles = rig.measure_soles(np.array([f['q'] for f in frames]).reshape(len(pose), 51, 4),
                                             pose[:, ROT_DIM:ROT_DIM+3])
                    root = np.array([list(f['root'].values()) for f in frames])
                    turned = np.array([s @ yaw_basis(np.deg2rad(f['yaw'])).T for f,s in zip(frames,soles,strict=True)])
                    world = turned + root[:, None, None]
                    samples.append(dict(id=cid, frames=[dict(points=[dict(zip(('x','y','z'), point.tolist()))
                                                                     for point in frame.reshape(4,3)]) for frame in world]))
                    contact = pose[:, POSE_DIM-2:POSE_DIM] >= .5
                    support = contact[1:] & contact[:-1]
                    support[:HIST_LEN-1] = False
                    def slip(positions):
                        speed = np.linalg.norm(np.diff(positions[..., [0,2]], axis=0), axis=-1)*30
                        return float(np.percentile(speed[support],95)*100) if support.any() else None
                    metrics.append(dict(id=cid, goal_deg=degrees,
                        yaw_2s_deg=frames[-1]['yaw']-frames[HIST_LEN-1]['yaw'],
                        root_displacement_cm=float(np.linalg.norm(root[-1]-root[HIST_LEN-1])*100),
                        shoe_proxy_speed_p95_cm_s=slip(world),
                        shoe_proxy_speed_without_root_p95_cm_s=slip(turned),
                        predicted_support_steps=int(support.sum()), physical_contact=None, measured_load=None,
                        pose_source=f'{name} ONNX', replay_max_abs_difference=replay_difference))
    render = candidate/'render'
    render.mkdir(exist_ok=True)
    (render/'frames.json').write_text(json.dumps(dict(bones=bones, clips=clips, fps=30.,
        views=[0.,60.],sampleStride=2),allow_nan=False),encoding='utf-8')
    (candidate/'preview-metrics.json').write_text(json.dumps(metrics,indent=2,allow_nan=False),encoding='utf-8')
    (candidate/'sole-probes.json').write_text(json.dumps(dict(clips=samples, floor_y=rig.rig.mesh_min_y),
                                                        allow_nan=False),encoding='utf-8')
    print(f'{len(clips)} paired clips; max ONNX rollout delta {max(r["replay_max_abs_difference"] for r in metrics):.3g}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('baseline',type=Path)
    parser.add_argument('candidate',type=Path)
    args = parser.parse_args()
    prepare(args.baseline,args.candidate)
