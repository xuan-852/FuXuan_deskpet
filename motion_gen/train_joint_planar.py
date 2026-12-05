"""Research-only planar and heading goals for the existing joint policy."""
import argparse
import json
from pathlib import Path
import sys

import torch
from torch.nn import functional as F

from schema import CORE_BONES, POSE_DIM, ROT_DIM
from train_joint_control import JointControl, TRAIN_CHUNKS, STEPS, load_splits, windows
from train_joint_turn import (GOALS_DEG, LOOKAHEAD, TEST_CHUNKS, YAW_INDEX, YAW_SCALE,
                              TARGET_FPS, plan_goal, sampling_weights, turn_loss, turn_rollout)

PLANAR_SCALE = .35


class ShoeGeometry:
    """Differentiable FK for the same heel/toe proxies used in the audit."""

    def __init__(self):
        root = Path(__file__).resolve().parents[1]
        sys.path.insert(0, str(root/'tools/motion_pipeline/scripts'))
        from retarget import Retargeter
        from rig import load_rig

        rig = load_rig(root/'tools/motion_pipeline/config/fuxuan_rig.json')
        solver = Retargeter(rig)
        self.floor = rig.mesh_min_y
        self.markers = {rig.human[name]: torch.tensor(offset, dtype=torch.float32)
                        for name, offset in solver.offsets.items()}
        indices = set(self.markers)
        for marker in self.markers:
            parent = rig.bones[marker].parent
            while parent >= 0:
                indices.add(parent)
                parent = rig.bones[parent].parent
        channels = {rig.human[name]: i for i, name in enumerate(CORE_BONES)}
        self.chain = [(i, rig.bones[i].parent, channels.get(i),
                       torch.tensor(rig.bones[i].local_position, dtype=torch.float32),
                       torch.tensor(solver.rest_local_rotation[i], dtype=torch.float32)) for i in sorted(indices)]

    def world(self, poses):
        first, second = poses[..., :ROT_DIM].reshape(*poses.shape[:-1], -1, 6).split(3, -1)
        x = F.normalize(first, dim=-1)
        y = F.normalize(second - (x*second).sum(-1, keepdim=True)*x, dim=-1)
        matrices = torch.stack((x, y, torch.cross(x, y, dim=-1)), -1)
        cache = {}
        for index, parent, channel, rest_position, rest_rotation in self.chain:
            position, rotation = cache.get(parent, (0., torch.eye(3)))
            local = poses[..., ROT_DIM:ROT_DIM+3] if channel == 0 else rest_position
            orient = rest_rotation if channel is None else matrices[..., channel, :, :]
            cache[index] = (position + (rotation @ local.unsqueeze(-1)).squeeze(-1), rotation @ orient)
        feet = torch.stack([cache[i][0] + cache[i][1] @ v for i, v in self.markers.items()], -2)
        feet = feet.reshape(*poses.shape[:2], 2, 2, 3)
        path = path_of(poses)
        px, pz, yaw = [a[..., None, None] for a in path.unbind(-1)]
        c, s = yaw.cos(), yaw.sin()
        fx, fy, fz = feet.unbind(-1)
        return torch.stack((fx*c + fz*s + px, fy, -fx*s + fz*c + pz), -1)

    def support_loss(self, predicted, truth):
        # Use fixed recorded labels, so the policy cannot avoid the loss by
        # claiming that both feet are in swing. Heel/toe supervision follows
        # recorded height because a planted heel need not imply a planted toe.
        reference = self.world(truth)
        support = (truth[..., POSE_DIM-2:POSE_DIM, None] >= .5) & (reference[..., 1] <= self.floor+.035)
        actual = self.world(predicted)
        valid = support[:, 1:] & support[:, :-1]
        speed = (actual[:, 1:, ..., (0, 2)]-actual[:, :-1, ..., (0, 2)]) * TARGET_FPS
        slide = (F.smooth_l1_loss(speed, torch.zeros_like(speed), beta=.12, reduction='none').sum(-1)*valid).sum()/valid.sum().clamp_min(1)
        clearance = (F.relu(actual[..., 1]-self.floor-.02)*support).sum()/support.sum().clamp_min(1)
        penetration = F.relu(self.floor-.012-actual[..., 1]).mean()
        return slide + 8*(clearance + penetration)


def path_of(pose, origin=None):
    yaw = pose[..., YAW_INDEX].cumsum(1) / TARGET_FPS
    if origin is not None:
        yaw = yaw + origin[:, None, 2]
    vx, vz = pose[..., YAW_INDEX-2:YAW_INDEX].unbind(-1)
    c, s = yaw.cos(), yaw.sin()
    position = torch.stack((vx*c + vz*s, -vx*s + vz*c), -1).cumsum(1) / TARGET_FPS
    if origin is not None:
        position = position + origin[:, None, :2]
    return torch.cat((position, yaw[..., None]), -1)


def rollout(model, history, target, chunks):
    current = torch.zeros_like(target[:, 0])
    output = []
    for chunk in range(chunks):
        frames = [min(chunk*STEPS+h, target.shape[1])-1 for h in LOOKAHEAD]
        error = target[:, frames] - current[:, None]
        x, z, yaw = error.unbind(-1)
        c, s = current[:, 2:].cos(), current[:, 2:].sin()
        control = torch.cat((yaw/YAW_SCALE, (x*c-z*s)/PLANAR_SCALE, (x*s+z*c)/PLANAR_SCALE), -1)
        prediction = model(history, control)
        current = path_of(prediction, current)[:, -1]
        output.append(prediction)
        history = torch.cat((history[:, STEPS:], prediction), 1)
    return torch.cat(output, 1)


def loss(model, history, truth, known, shoes=None, support_weight=0., position_weight=3.):
    target = path_of(truth)
    predicted = rollout(model, history, target, TRAIN_CHUNKS)
    position = F.smooth_l1_loss(path_of(predicted)[..., :2]/PLANAR_SCALE,
                               target[..., :2]/PLANAR_SCALE, beta=.15)
    score = turn_loss(model, predicted, truth, known) + position_weight*position
    if shoes is not None:
        score = score + support_weight*shoes.support_loss(predicted, truth)
    return score


@torch.no_grad()
def compare(model, prior, history):
    results, sequences = {}, {}
    for name, x, z, degrees in [('left',0,0,-20), ('hold',0,0,0), ('right',0,0,20),
                                ('forward',0,.35,0), ('side',.25,0,0)]:
        yaw = plan_goal(torch.full((len(history),1), torch.deg2rad(torch.tensor(float(degrees))).item()), TEST_CHUNKS)
        progress = plan_goal(torch.ones((len(history),1)), TEST_CHUNKS)
        desired = torch.stack((progress*x, progress*z, yaw), -1)
        results[name] = {}
        for key, body in [('heading_only',turn_rollout(prior,history,yaw,TEST_CHUNKS)),
                          ('planar_heading',rollout(model,history,desired,TEST_CHUNKS))]:
            path = path_of(body)
            error = (path[:, -1, :2]-desired[:, -1,:2]).norm(dim=-1)
            results[name][key] = dict(endpoint_mean_m=float(error.mean()), endpoint_max_m=float(error.max()),
                                     target_hits_5deg=int(((torch.rad2deg(path[:, -1,2])-degrees).abs()<=5).sum()),
                                     mean_end_xz_m=path[:, -1,:2].mean(0).tolist())
            sequences[f'{key}_{name}'] = body.numpy()
    return results, sequences


def train(args):
    import numpy as np
    torch.manual_seed(62)
    torch.set_num_threads(2)
    source, splits = load_splits(args.manifest)
    if any(r['subject'].casefold() in {'p28','p36'} and r['split'] != 'test' for r in source['clips']):
        raise ValueError('Independent performers must stay in test')
    state = torch.load(args.baseline/'joint_turn.pt', map_location='cpu', weights_only=True)
    prior = JointControl(state['mean'], state['scale'], turn_goal_dim=3)
    prior.load_state_dict(state)
    model = JointControl(state['mean'], state['scale'], turn_goal_dim=9)
    model.load_state_dict({**state, 'shared.0.weight': F.pad(state['shared.0.weight'], (0,6))})
    if args.warm_planar:
        model.load_state_dict(torch.load(args.warm_planar, map_location='cpu', weights_only=True))
    shoes = ShoeGeometry() if args.support_weight > 0 else None
    train_set, validation = [windows(splits[s], STEPS*TRAIN_CHUNKS) for s in ('train','validation')]
    weights, _ = sampling_weights(path_of(train_set[1])[...,2])
    optimizer = torch.optim.AdamW(model.parameters(), lr=.0003)
    best_loss, best, curve = float('inf'), None, []
    for _ in range(args.epochs):
        for batch in torch.multinomial(weights, len(weights), replacement=True).split(96):
            value = loss(model, *(part[batch] for part in train_set), shoes, args.support_weight, args.position_weight)
            optimizer.zero_grad(set_to_none=True)
            value.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.)
            optimizer.step()
        with torch.no_grad():
            score = float(loss(model, *validation, shoes, args.support_weight, args.position_weight))
        curve.append(score)
        if score < best_loss:
            best_loss, best = score, {k:v.detach().clone() for k,v in model.state_dict().items()}
    if best is None:
        raise RuntimeError('No finite validation checkpoint')
    model.load_state_dict(best)
    with np.load(args.baseline/'evaluation_histories.npz', allow_pickle=False) as archive:
        history = torch.from_numpy(archive['history'])
    results, sequences = compare(model.eval(), prior.eval(), history)
    args.out.mkdir(parents=True, exist_ok=False)
    torch.save(best,args.out/'joint_planar.pt')
    np.savez_compressed(args.out/'paired.npz', history=history.numpy(), **sequences)
    torch.onnx.export(model, (history[:1], torch.zeros(1,9)), str(args.out/'joint_planar.onnx'),
                      input_names=['history','goal'], output_names=['next_pose'],opset_version=17,dynamo=False)
    report = dict(histories=len(history), train_windows=len(weights), validation_loss=curve,
                  best_epoch=curve.index(best_loss)+1, support_weight=args.support_weight,
                  position_weight=args.position_weight, comparisons=results)
    (args.out/'report.json').write_text(json.dumps(report,indent=2,allow_nan=False),encoding='utf-8')
    print(json.dumps(results,indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest',type=Path)
    parser.add_argument('baseline',type=Path)
    parser.add_argument('out',type=Path)
    parser.add_argument('--epochs',type=int,default=28)
    parser.add_argument('--warm-planar',type=Path)
    parser.add_argument('--support-weight',type=float,default=0.)
    parser.add_argument('--position-weight',type=float,default=3.)
    train(parser.parse_args())
