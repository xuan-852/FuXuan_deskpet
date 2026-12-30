using FuXuanPet.Core.Continuum;
using FuXuanPet.StarMaking;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    private StarSealView _starSealView;
    private TaskWorldSignal _taskWorldSignal = TaskWorldSignal.Idle;
    private float _taskWorldLastHeartbeat = -100f;
    private float _taskSealAlphaSmooth;
    private float _taskSealTrackElapsed;
    private string _taskSealTrackState = TaskWorldSignal.IdleState;

    public string CurrentTaskWorldState => _taskWorldSignal?.state ?? TaskWorldSignal.IdleState;
    public string CurrentTaskSealVisualState => _taskSealTrackState;

    public void ApplyTaskWorldSignal(TaskWorldSignal signal)
    {
        _taskWorldSignal = signal ?? TaskWorldSignal.Idle;
        _taskWorldLastHeartbeat = Time.realtimeSinceStartup;
    }

    private StarSealView EnsureStarSealView()
    {
        if (_starSealView == null || !_starSealView.Available)
            _starSealView = new StarSealView(FuXuan3DDefaults.ModelLayer);
        return _starSealView;
    }

    private void DisposeTrinityVisuals()
    {
        _starSealView?.Dispose();
        _starSealView = null;
        if (_continuumGazeOwned)
        {
            _lookAtController?.SetGazeTarget(null, null);
            _continuumGazeOwned = false;
        }
    }

    private void DrawTaskSealIntoView(StarSealView view, Vector3 right, Vector3 up, Vector3 forward, float dt)
    {
        float freshness = _taskWorldSignal.FreshnessAlpha(Time.realtimeSinceStartup - _taskWorldLastHeartbeat);
        string liveState = freshness > 0.01f ? _taskWorldSignal.state : TaskWorldSignal.IdleState;
        if (liveState != _taskSealTrackState)
        {
            Debug.Log($"[TaskWorld] palm state={liveState} origin={_taskWorldSignal.origin} targetAlpha={freshness:F2}");
            _taskSealTrackState = liveState;
            _taskSealTrackElapsed = 0f;
        }
        else _taskSealTrackElapsed += dt;

        float targetAlpha = freshness;
        _taskSealAlphaSmooth = Mathf.MoveTowards(_taskSealAlphaSmooth, targetAlpha,
            dt * (targetAlpha > _taskSealAlphaSmooth ? 5.5f : 3.5f));
        if (_taskSealAlphaSmooth <= 0.008f || _taskSealTrackState == TaskWorldSignal.IdleState) return;

        if (!TryGetPalmPosition(forward, up, out Vector3 palm, out float unit)) return;
        float alpha = _taskSealAlphaSmooth;
        float t = Time.realtimeSinceStartup;
        Color color = TaskWorldSignal.ColorForState(_taskSealTrackState);
        float r = 0.078f * unit;
        Vector3 haloBack = forward * 0.008f; // halo behind the crisp seal lines

        switch (_taskSealTrackState)
        {
            case "awaiting-approval":
            {
                float breath = 1f + 0.08f * Mathf.Sin(t * 4.4f);
                view.Glow(palm + haloBack, right, up, r * 2.3f, WithAlpha(color, 0.28f * alpha));
                view.Glow(palm + haloBack, right, up, r * 1.05f, WithAlpha(new Color(1f, 0.92f, 0.70f), 0.30f * alpha));
                view.FourStar(palm, right, up, r * breath, r * 0.40f, t * 0.42f, WithAlpha(color, 0.95f * alpha), 0.0038f * unit, forward);
                view.FourStar(palm - forward * 0.002f, right, up, r * breath * 0.86f, r * 0.32f, t * 0.42f,
                    WithAlpha(new Color(1f, 0.97f, 0.84f), 0.92f * alpha), 0.0016f * unit, forward);
                view.Ring(palm, right, up, r * 1.42f, 0.0028f * unit, WithAlpha(color, 0.88f * alpha), 28, -t * 0.75f, 5.2f);
                for (int i = 0; i < 4; i++)
                {
                    float a = t * 1.05f + i * Mathf.PI * 0.5f;
                    Vector3 p = palm + right * (Mathf.Cos(a) * r * 1.68f) + up * (Mathf.Sin(a) * r * 1.68f);
                    view.Mote(p, right, up, 0.008f * unit, WithAlpha(new Color(1f, 0.88f, 0.55f), alpha));
                }
                break;
            }
            case "running":
            {
                view.Glow(palm + haloBack, right, up, r * 2.3f, WithAlpha(color, 0.30f * alpha));
                view.Ring(palm, right, up, r, 0.0034f * unit, WithAlpha(color, 0.9f * alpha), 24, t * 1.6f, 4.6f);
                view.Ring(palm, right, up, r * 1.34f, 0.0026f * unit, WithAlpha(new Color(1f, 0.84f, 0.48f), 0.75f * alpha), 24, -t * 1.1f, 4.2f);
                view.Diamond(palm, right, up, r * 0.30f, WithAlpha(color, 0.85f * alpha));
                for (int i = 0; i < 8; i++)
                {
                    float f = Mathf.Repeat(t * 0.22f + i * 0.125f, 1f);
                    float a = t * 1.8f + i * Mathf.PI * 0.25f;
                    float rad = r * (0.3f + 1.25f * f);
                    Vector3 p = palm + right * (Mathf.Cos(a) * rad) + up * (Mathf.Sin(a) * rad);
                    view.Mote(p, right, up, 0.0065f * unit, WithAlpha(color, alpha * (1f - f * 0.75f)));
                }
                break;
            }
            case "queued":
            {
                view.Glow(palm + haloBack, right, up, r * 1.8f, WithAlpha(color, 0.20f * alpha));
                view.Ring(palm, right, up, r * 0.95f, 0.0028f * unit, WithAlpha(color, 0.8f * alpha), 24, t * 0.5f, 4.8f);
                break;
            }
            case "recorded":
                // A small steady seal, distinct from the completion shower.
                view.Glow(palm + haloBack, right, up, r * 1.4f, WithAlpha(color, 0.22f * alpha));
                view.FourStar(palm, right, up, r * 0.84f, r * 0.36f, 0f, WithAlpha(color, alpha), 0.0038f * unit, forward);
                break;
            case "done":
            {
                float bloom = Mathf.Clamp01(_taskSealTrackElapsed / 1.2f);
                view.Glow(palm + haloBack, right, up, r * (2.2f + bloom * 1.8f), WithAlpha(color, 0.42f * alpha * (1f - bloom * 0.45f)));
                view.FourStar(palm, right, up, r * (0.95f + 0.15f * bloom), r * 0.36f, t * 0.25f, WithAlpha(color, 0.95f * alpha), 0.0042f * unit, forward);
                for (int i = 0; i < 10; i++)
                {
                    float f = Mathf.Repeat(t * 0.42f + i * 0.1f, 1f);
                    float xOff = Mathf.Sin(i * 2.3f + t * 1.4f) * r * (0.3f + 0.8f * f);
                    Vector3 p = palm + right * xOff + up * (r * (0.2f + 2.3f * f));
                    view.Mote(p, right, up, 0.007f * unit, WithAlpha(color, alpha * (1f - f)));
                }
                break;
            }
            case "failed":
            {
                // Honest failure: dim sinking ember and falling ash, never gold.
                Vector3 sink = palm + up * (-Mathf.Min(0.06f, _taskSealTrackElapsed * 0.008f) * unit) - forward * 0.004f;
                view.Glow(sink + haloBack, right, up, r * 1.8f, WithAlpha(color, 0.26f * alpha));
                view.Ring(sink, right, up, r * 0.92f, 0.003f * unit, WithAlpha(color, 0.7f * alpha), 22, t * 0.2f, 3.5f);
                view.Diamond(sink, right, up, r * 0.22f, WithAlpha(color, 0.85f * alpha));
                for (int i = 0; i < 8; i++)
                {
                    float f = Mathf.Repeat(t * 0.38f + i * 0.125f, 1f);
                    float xOff = Mathf.Sin(i * 3.1f) * r * 0.9f + Mathf.Sin(t * 2f + i) * 0.006f;
                    Vector3 p = sink + right * xOff + up * (r * 0.6f - f * r * 2.2f);
                    view.Mote(p, right, up, 0.0055f * unit, WithAlpha(color, alpha * (1f - f) * 0.8f));
                }
                break;
            }
            case "cancelled":
            {
                float expand = 1f + Mathf.Min(2f, _taskSealTrackElapsed) * 0.35f;
                view.Ring(palm, right, up, r * 0.8f * expand, 0.0025f * unit, WithAlpha(color, 0.55f * alpha), 24);
                break;
            }
            default:
            {
                view.Ring(palm, right, up, r * 0.85f, 0.0024f * unit, WithAlpha(color, 0.6f * alpha), 24, t * 0.2f, 5.8f);
                break;
            }
        }
    }

    private bool TryGetPalmPosition(Vector3 forward, Vector3 up, out Vector3 palm, out float unit)
    {
        unit = Mathf.Max(0.5f, _modelHeightMeters) / 1.48f;
        if (_animator != null && _animator.isHuman)
        {
            Transform hand = _animator.GetBoneTransform(H.RightHand);
            Transform middle = _animator.GetBoneTransform(H.RightMiddleProximal);
            if (hand != null)
            {
                Vector3 bonePos = middle != null ? Vector3.Lerp(hand.position, middle.position, 0.55f) : hand.position;
                palm = bonePos - forward * 0.088f + up * (0.036f * unit);
                return true;
            }
        }
        palm = Vector3.zero;
        return false;
    }

    private static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
}
