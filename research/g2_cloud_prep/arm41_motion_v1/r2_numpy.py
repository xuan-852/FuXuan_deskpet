"""NumPy-only inference and live goal conditioning for the ARM41 R2 actor."""
from pathlib import Path

import numpy as np

FORMAT = "arm41-motion-r2-numpy-v1"
BASE, INPUT, ARMS = 199, 224, 29
POSITIVE = (0, 27, 28)


def unit(rays):
    return rays / np.maximum(np.linalg.norm(rays, axis=-1, keepdims=True), 1.e-12)


class MotionR2Policy:
    def __init__(self, path):
        with np.load(Path(path), allow_pickle=False) as data:
            if data["format"].item() != FORMAT:
                raise ValueError("Not an ARM41 R2 NumPy archive")
            self.mean = data["obs_mean"]
            self.scale = np.sqrt(data["obs_var"] + np.float32(1e-8))
            self.actor = tuple((data[f"w{i}"], data[f"b{i}"]) for i in range(3))
            self.goal, self.feedback = data["goal"], data["feedback"]
            self.neutral = data["neutral"]
            self.clips = [data[f"clip{i}"] for i in range(3)]
            self.fps, self.loop = data["fps"], data["loop"]

    def __call__(self, obs):
        obs = np.asarray(obs, dtype=np.float32)
        if obs.shape[-1] != INPUT:
            raise ValueError("R2 requires 199 body and 25 motion observations")
        x = np.clip((obs[..., :BASE]-self.mean)/self.scale, -10., 10.)
        for i, (w, b) in enumerate(self.actor):
            x = x @ w.T + b
            if i < 2:
                x = np.tanh(x)
        goal = obs[..., BASE+1:BASE+13] @ self.goal.T
        feedback = np.float32(.12)*np.tanh(obs[..., BASE+13:] @ self.feedback.T)
        x[..., ARMS:] += obs[..., BASE:BASE+1]*np.clip(goal+feedback, -.86, .86)
        action = np.tanh(np.float32(.5)*x)
        z = np.clip(np.float32(2)*x[..., POSITIVE]-np.float32(5), -80., 80.)
        action[..., POSITIVE] = 1. / (1. + np.exp(-z))
        return action

    def target(self, clip, seconds):
        rays = self.clips[clip]
        edge = len(rays)-1
        t = max(seconds, 0.)*self.fps[clip]
        t = float(t % edge if self.loop[clip] else min(t, edge))
        i = int(t)
        return unit((1.-(t-i))*rays[i]+(t-i)*rays[min(i+1, edge)])

    def bind(self, env, clip_at, goal_at=None):
        """Combine the latest physical state with the selected reference phase."""
        arms = np.array([[env.model.body(f"{side}_{joint}").id
                          for joint in ("Shoulder", "Elbow", "Wrist")] for side in ("L", "R")])
        chest = env.model.body("Chest").id

        def infer(obs):
            now = env._index*.002
            clip, seconds = clip_at(now)
            current = self.target(clip, seconds) if goal_at is None else goal_at(now)
            preview = self.target(clip, seconds+.04) if goal_at is None else goal_at(now+.04)
            probe = env.probe
            actual = unit(np.diff(probe.xpos[arms], axis=1)
                          @ probe.xmat[chest].reshape(3, 3)).reshape(4, 3)
            return self(np.r_[obs, 1., (3.*(preview-self.neutral)).ravel(),
                              (3.*(current-actual)).ravel()])

        return infer


def showcase_clip(seconds):
    """Play idle, then repeat each complete 3-second gesture for its 12-second slot."""
    if seconds < 12.:
        return 0, seconds
    if seconds < 24.:
        return 1, (seconds-12.) % 3.
    return 2, (seconds-24.) % 3.


def desktop_goal(policy, seconds):
    """Blend both current and look-ahead reference rays across a 250 ms switch."""
    seconds %= 36.
    clip, phase = showcase_clip(seconds)
    incoming = policy.target(clip, phase)
    if seconds < 12.:
        if seconds >= .25:
            return incoming
        outgoing = policy.target(2, 3.)
        since_switch = seconds
    else:
        since_switch = seconds - 12.*clip
        if since_switch >= .25:
            return incoming
        outgoing = (policy.target(0, seconds) if clip == 1 else policy.target(1, 3.))
    t = since_switch/.25
    blend = t*t*(3.-2.*t)
    return unit((1.-blend)*outgoing+blend*incoming)
