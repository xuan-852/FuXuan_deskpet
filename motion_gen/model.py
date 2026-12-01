"""ONNX-friendly Conditional Flow-Matching Transformer for Fu Xuan infinite motion generation."""
import math
import torch
import torch.nn as nn
from schema import POSE_DIM, COND_DIM, HIST_LEN, FUT_LEN


class SinusoidalTimeEmbedding(nn.Module):
    def __init__(self, dim: int):
        super().__init__()
        half = dim // 2
        freqs = torch.exp(-math.log(10000.0) * torch.arange(half, dtype=torch.float32) / max(1, half - 1))
        self.register_buffer("freqs", freqs, persistent=False)
        self.mlp = nn.Sequential(
            nn.Linear(dim, dim),
            nn.SiLU(),
            nn.Linear(dim, dim),
        )

    def forward(self, t: torch.Tensor) -> torch.Tensor:
        # t: (B, 1) in [0, 1]
        angles = t * self.freqs[None, :] * 100.0
        emb = torch.cat([torch.sin(angles), torch.cos(angles)], dim=-1)
        return self.mlp(emb)


class FuXuanCFM(nn.Module):
    """
    Lightweight (~3.8M params) autoregressive Conditional Flow-Matching motion model.
    Uses only standard ONNX-compatible ops (Linear, LayerNorm, MultiheadAttention, GELU)
    for zero-Python deployment on DirectML GPU and low-end CPU laptops.
    """

    def __init__(
        self,
        pose_dim: int = POSE_DIM,
        cond_dim: int = COND_DIM,
        hist_len: int = HIST_LEN,
        fut_len: int = FUT_LEN,
        d_model: int = 256,
        nhead: int = 8,
        num_layers: int = 6,
        ffn_dim: int = 768,
        dropout: float = 0.05,
    ):
        super().__init__()
        self.pose_dim = pose_dim
        self.cond_dim = cond_dim
        self.hist_len = hist_len
        self.fut_len = fut_len
        self.d_model = d_model

        self.hist_proj = nn.Linear(pose_dim, d_model)
        self.fut_proj = nn.Linear(pose_dim, d_model)
        self.cond_proj = nn.Sequential(
            nn.Linear(cond_dim, d_model),
            nn.GELU(),
            nn.Linear(d_model, d_model),
        )
        self.time_emb = SinusoidalTimeEmbedding(d_model)
        self.pos_emb = nn.Parameter(torch.randn(1, hist_len + fut_len, d_model) * 0.02)
        self.type_emb = nn.Parameter(torch.randn(1, 2, d_model) * 0.02)

        layer = nn.TransformerEncoderLayer(
            d_model=d_model,
            nhead=nhead,
            dim_feedforward=ffn_dim,
            dropout=dropout,
            activation="gelu",
            batch_first=True,
            norm_first=True,
        )
        self.encoder = nn.TransformerEncoder(layer, num_layers=num_layers, enable_nested_tensor=False)
        self.out_norm = nn.LayerNorm(d_model)
        self.out_head = nn.Linear(d_model, pose_dim)

    def forward(
        self,
        x_t: torch.Tensor,   # (B, fut_len, pose_dim)
        hist: torch.Tensor,  # (B, hist_len, pose_dim)
        cond: torch.Tensor,  # (B, cond_dim)
        t: torch.Tensor,     # (B, 1)
    ) -> torch.Tensor:
        c_vec = self.cond_proj(cond) + self.time_emb(t)  # (B, d_model)
        h_tok = self.hist_proj(hist) + self.type_emb[:, 0:1, :]
        f_tok = self.fut_proj(x_t) + self.type_emb[:, 1:2, :] + c_vec[:, None, :]
        seq = torch.cat([h_tok, f_tok], dim=1) + self.pos_emb
        enc = self.encoder(seq)
        fut_out = self.out_norm(enc[:, self.hist_len:, :])
        return self.out_head(fut_out)


class FuXuanCFMSampler(nn.Module):
    """Unrolled N-step ODE sampler for single-call ONNX inference in Unity C#."""

    def __init__(self, core: FuXuanCFM, steps: int = 4):
        super().__init__()
        self.core = core
        self.steps = steps

    def forward(
        self,
        hist: torch.Tensor,   # (B, hist_len, pose_dim)
        cond: torch.Tensor,   # (B, cond_dim)
        noise: torch.Tensor,  # (B, fut_len, pose_dim)
    ) -> torch.Tensor:
        x = noise
        dt = 1.0 / float(self.steps)
        bsz = hist.shape[0]
        for s in range(self.steps):
            t_val = torch.full((bsz, 1), s * dt, dtype=hist.dtype, device=hist.device)
            v = self.core(x, hist, cond, t_val)
            x = x + v * dt
        return x
