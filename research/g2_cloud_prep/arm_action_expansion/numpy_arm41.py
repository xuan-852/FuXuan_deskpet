"""NumPy-only deterministic loader for the versioned 199 -> 41 export."""
import numpy as np


class Arm41Policy:
    def __init__(self, path):
        with np.load(path, allow_pickle=False) as pack:
            if pack["format"].item() != "arm41-deterministic-v1":
                raise ValueError("Unsupported Arm41 NPZ")
            self.mean = pack["obs_mean"].astype(np.float32)
            self.scale = np.sqrt(pack["obs_var"].astype(np.float32) + np.float32(1e-8))
            self.positive = pack["positive_indices"]
            self.layers = tuple((pack[f"w{i}"], pack[f"b{i}"]) for i in range(3))
        sizes = ((64, 199), (64, 64), (41, 64))
        if (self.mean.shape != (199,) or self.scale.shape != (199,)
                or not np.array_equal(self.positive, (0, 27, 28))
                or not np.isfinite(self.mean).all() or not np.isfinite(self.scale).all()
                or np.any(self.scale <= 0)
                or any(w.shape != shape or b.shape != (shape[0],)
                       or not np.isfinite(w).all() or not np.isfinite(b).all()
                       for (w, b), shape in zip(self.layers, sizes, strict=True))):
            raise ValueError("Invalid Arm41 parameter layout")

    def __call__(self, observations):
        obs = np.asarray(observations, dtype=np.float32)
        if not obs.ndim or obs.shape[-1] != 199 or not np.isfinite(obs).all():
            raise ValueError("Expected finite 199-dimensional policy observations")
        x = np.clip((obs - self.mean) / self.scale, -10., 10.)
        for i, (weight, bias) in enumerate(self.layers):
            x = x @ weight.T + bias
            if i < 2:
                x = np.tanh(x)
        action = np.tanh(np.float32(.5)*x)
        z = np.clip(np.float32(2)*x[..., self.positive] - np.float32(5), -80., 80.)
        action[..., self.positive] = 1. / (1. + np.exp(-z))
        return action
