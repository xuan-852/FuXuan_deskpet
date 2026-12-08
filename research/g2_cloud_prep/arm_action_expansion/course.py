"""Curriculum and a bounded style bonus for the arm experiment."""
import math

from cloud_env.tasks import recovery_ok

POSE_WEIGHT = .03
ANGLE_SCALE_DEG = 20.


def sample_legacy_course(rng, safe_points):
    """Replay only the two already qualified 180k task families."""
    if rng.random() < .65:
        point = safe_points[int(rng.integers(len(safe_points)))]
        return dict(task="support", terrain_mm=point, velocity_scale=1., pulse_y_n=0.)
    return dict(task="disturbance", terrain_mm=(0, 0), velocity_scale=1.,
                pulse_y_n=float(rng.choice((-150., 150.))),
                pulse_time_s=1., pulse_duration_s=.08)


def pose_bonus(row, actual_deg, target_deg):
    """Shape style only while the existing feet-only acceptance gate passes."""
    if not recovery_ok(row):
        return 0.
    # The six-value FK metric has frontal abduction, three-dimensional
    # inclination and elbow flexion per arm. Use abduction and flexion.
    indices = (0, 2, 3, 5)
    squared_error = sum((actual_deg[i] - target_deg[i])**2 for i in indices) / len(indices)
    return POSE_WEIGHT * math.exp(-squared_error / ANGLE_SCALE_DEG**2)
