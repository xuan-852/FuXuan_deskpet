"""Attach V2 motion execution constraints to an existing single-file ONNX pack."""
import argparse
import hashlib
import io
import json
import math
from pathlib import Path

import numpy as np
import onnx
from onnx import compose, helper, TensorProto
import torch
from torch import nn
from torch.nn import functional as F

from schema import (
    COND_DIM_V2, CONDITION_SCHEMA_V2, DEFAULT_DAILY_COND, FUT_LEN,
    NUM_BONES, POSE_DIM, ROT_DIM,
)

EXECUTION_POLICY = "stationary_root_pose_continuity_v1"
MAX_JOINT_STEP_DEG = 16.0
STANDING_HIP_RANGE_METERS = .018


def rotation_quaternions(values):
    """Decode the first two columns of a rotation to scalar-first quaternions."""
    x = F.normalize(values[..., :3], dim=-1)
    y = F.normalize(values[..., 3:] - (x * values[..., 3:]).sum(-1, keepdim=True) * x, dim=-1)
    z = torch.cross(x, y, dim=-1)
    a, d, g = x.unbind(-1)
    b, e, h = y.unbind(-1)
    c, f, i = z.unbind(-1)
    magnitudes = torch.sqrt(torch.stack((1+a+e+i, 1+a-e-i, 1-a+e-i, 1-a-e+i), -1).clamp_min(1e-8))
    candidates = torch.stack((
        torch.stack((magnitudes[..., 0].square(), h-f, c-g, d-b), -1),
        torch.stack((h-f, magnitudes[..., 1].square(), b+d, c+g), -1),
        torch.stack((c-g, b+d, magnitudes[..., 2].square(), f+h), -1),
        torch.stack((d-b, g+c, h+f, magnitudes[..., 3].square()), -1),
    ), -2)
    best = magnitudes.argmax(-1, keepdim=True).unsqueeze(-1).expand(-1, -1, -1, 1, 4)
    return F.normalize(candidates.gather(-2, best).squeeze(-2), dim=-1)


def rotation_columns(q):
    w, x, y, z = q.unbind(-1)
    return torch.stack((1-2*(y*y+z*z), 2*(x*y+z*w), 2*(x*z-y*w),
                        2*(x*y-z*w), 1-2*(x*x+z*z), 2*(y*z+x*w)), -1)


class MotionExecution(nn.Module):
    def __init__(self, standing_hips_y):
        super().__init__()
        self.standing_hips_y = standing_hips_y

    def forward(self, predicted, history, condition):
        proposed = rotation_quaternions(predicted[..., :ROT_DIM].reshape(-1, FUT_LEN, NUM_BONES, 6))
        previous = rotation_quaternions(history[:, -1:, :ROT_DIM].reshape(-1, 1, NUM_BONES, 6))[:, 0]
        # The terminal horizon can remain still after the planner has decelerated.
        # Translation and turning are separate so a turn in place keeps its yaw.
        translate = (condition[:, 8:10] - condition[:, 4:6]).square().sum(-1, keepdim=True) > .006**2
        turn = (condition[:, 10:12] - condition[:, 6:8]).square().sum(-1, keepdim=True) > .02**2
        standing = ~translate & ~turn & (condition[:, 12:13] >= .90)
        root_planar = torch.where(translate.unsqueeze(-1), predicted[..., 129:131], 0.)
        root_yaw = torch.where(turn.unsqueeze(-1) | translate.unsqueeze(-1), predicted[..., 131:132], 0.)

        hips = predicted[..., ROT_DIM:129]
        y = hips[..., 1:2]
        y = torch.where(standing.unsqueeze(-1), y.clamp(self.standing_hips_y - STANDING_HIP_RANGE_METERS,
                                                         self.standing_hips_y + STANDING_HIP_RANGE_METERS), y)
        target_hips = torch.cat((hips[..., :1], y, hips[..., 2:3]), -1)
        previous_hips = history[:, -1, ROT_DIM:129]
        rotations, positions = [], []
        max_angle = math.radians(MAX_JOINT_STEP_DEG) / 2
        for j in range(FUT_LEN):
            q = proposed[:, j]
            dot = (previous * q).sum(-1, keepdim=True)
            q = torch.where(dot < 0, -q, q)
            dot = dot.abs().clamp(0, .999999)
            angle = torch.acos(dot)
            bounded = (previous * torch.sin(angle - max_angle) + q * math.sin(max_angle)) / torch.sin(angle)
            previous = F.normalize(torch.where(angle > max_angle, bounded, q), dim=-1)
            rotations.append(rotation_columns(previous).flatten(1))
            previous_hips = previous_hips + (target_hips[:, j] - previous_hips).clamp(-.025, .025)
            positions.append(previous_hips)
        return torch.cat((torch.stack(rotations, dim=1), torch.stack(positions, dim=1),
                          root_planar, root_yaw, predicted[..., 132:]), dim=-1)


def file_sha(path):
    with path.open('rb') as handle:
        return hashlib.file_digest(handle, 'sha256').hexdigest()


def export(source_dir, dataset, destination):
    pack = json.loads((source_dir / 'model_manifest.json').read_text(encoding='utf-8-sig'))
    source = source_dir / pack['model_file']
    if destination.resolve() == source_dir.resolve():
        raise ValueError('Use a separate destination for the execution pack')
    if (pack['cond_dim'] != COND_DIM_V2 or pack['condition_schema'] != CONDITION_SCHEMA_V2
            or pack.get('execution_policy') or file_sha(source) != pack['sha256']):
        raise ValueError('Expected an original, hash-verified V2 motion pack')

    with np.load(dataset, allow_pickle=False) as data:
        idle = (data['clip_splits'] == 'train') & (data['clip_actions'] == 'idle')
        heights = np.concatenate([data['poses'][a:b, ROT_DIM+1] for a, b in data['clip_bounds'][idle]])
        standing_hips_y = float(np.median(heights))
    model = onnx.load(source)
    output = model.graph.output[0]
    if output.name != 'future_raw' or len(model.graph.output) != 1:
        raise ValueError('Expected one future_raw model output')
    model.graph.output.extend([
        helper.make_tensor_value_info('cond', TensorProto.FLOAT, [1, COND_DIM_V2]),
    ])
    destination.mkdir(parents=True, exist_ok=True)
    path = destination / pack['model_file']
    buffer = io.BytesIO()
    execution = MotionExecution(standing_hips_y).eval()
    torch.onnx.export(execution, (torch.zeros(1, FUT_LEN, POSE_DIM),
                                  torch.zeros(1, 1, POSE_DIM), torch.zeros(1, COND_DIM_V2)),
                      buffer, input_names=['predicted', 'previous_display', 'condition'], output_names=['presented'],
                      opset_version=18, dynamo=False)
    correction = onnx.load_model_from_string(buffer.getvalue())
    correction.ir_version = model.ir_version
    merged = compose.merge_models(model, correction, prefix2='execution/', io_map=[
        ('future_raw', 'predicted'), ('cond', 'condition'),
    ])
    for value in merged.graph.input:
        if value.name == 'execution/previous_display':
            value.name = 'previous_display'
    for node in merged.graph.node:
        for index, name in enumerate(node.input):
            if name == 'execution/previous_display':
                node.input[index] = 'previous_display'
    merged.graph.node.extend([helper.make_node('Identity', ['execution/presented'], ['stabilized_future'])])
    del merged.graph.output[:]
    merged.graph.output.extend([
        helper.make_tensor_value_info(name, TensorProto.FLOAT, [1, FUT_LEN, POSE_DIM])
        for name in ('future_raw', 'stabilized_future')
    ])
    onnx.checker.check_model(merged)
    onnx.save(merged, path)
    pack.update(sha256=file_sha(path), source_sha256=pack['sha256'], execution_policy=EXECUTION_POLICY,
                heading_feedback_v1=True, daily_defaults=DEFAULT_DAILY_COND.tolist(),
                standing_hips_y=standing_hips_y, size_mb=round(path.stat().st_size / 2**20, 3))
    for name in ('cpu_4t_p50_ms', 'cpu_4t_p99_ms', 'onnx_parity_max_err'):
        pack.pop(name, None)  # These measured the original sampler.
    (destination / 'model_manifest.json').write_text(json.dumps(pack, indent=2) + '\n', encoding='utf-8')
    return pack


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('dataset', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    pack = export(args.source, args.dataset, args.destination)
    print(f"{args.destination}: {pack['execution_policy']} ({pack['sha256']})")
