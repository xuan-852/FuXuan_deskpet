"""Research-only planar and heading goals for the existing joint policy."""
import argparse
import json
from pathlib import Path

import torch
from torch.nn import functional as F

from train_joint_control import JointControl, TRAIN_CHUNKS, STEPS, load_splits, windows
from train_joint_turn import (GOALS_DEG, LOOKAHEAD, TEST_CHUNKS, YAW_INDEX, YAW_SCALE,
                              TARGET_FPS, plan_goal, sampling_weights, turn_loss, turn_rollout)

PLANAR_SCALE = .35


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


def loss(model, history, truth, known):
    target = path_of(truth)
    predicted = rollout(model, history, target, TRAIN_CHUNKS)
    position = F.smooth_l1_loss(path_of(predicted)[..., :2]/PLANAR_SCALE,
                               target[..., :2]/PLANAR_SCALE, beta=.15)
    return turn_loss(model, predicted, truth, known) + 3*position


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
    train_set, validation = [windows(splits[s], STEPS*TRAIN_CHUNKS) for s in ('train','validation')]
    weights, _ = sampling_weights(path_of(train_set[1])[...,2])
    optimizer = torch.optim.AdamW(model.parameters(), lr=.0003)
    best_loss, best, curve = float('inf'), None, []
    for _ in range(args.epochs):
        for batch in torch.multinomial(weights, len(weights), replacement=True).split(96):
            value = loss(model, *(part[batch] for part in train_set))
            optimizer.zero_grad(set_to_none=True)
            value.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.)
            optimizer.step()
        with torch.no_grad():
            score = float(loss(model, *validation))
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
                  best_epoch=curve.index(best_loss)+1, comparisons=results)
    (args.out/'report.json').write_text(json.dumps(report,indent=2,allow_nan=False),encoding='utf-8')
    print(json.dumps(results,indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest',type=Path)
    parser.add_argument('baseline',type=Path)
    parser.add_argument('out',type=Path)
    parser.add_argument('--epochs',type=int,default=28)
    train(parser.parse_args())
