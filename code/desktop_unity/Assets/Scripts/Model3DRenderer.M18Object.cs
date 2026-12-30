#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    private M18StarView _m18Star;
    private AstralView _astralView;
    private float _astralEngagement, _astralAccord;
    private M21Proximity _m21Touch;
    private M18ObjectSense _m18Item;
    private int _m18Origin, _m18Inside;
    private Vector3 _m18StarWorld;
    private bool _m18Visible;
    private float _m18Ppm;
    private Vector3 _m18Relative;
    private bool _m18HaveRelative, _m18ResetSweep;

    private bool _m22Pinned;
    private Vector2 _m22PinnedPixel;

    // The prop belongs to the stage during a drag. Keep the last observed
    // projection without advancing contact or feeding the frozen sample to RTOS.
    private void PresentSuspendedItem()
    {
        if (_lifeEnabled) { HideLifeLight(); return; }
        if (_m18Star == null || _overlayCamera == null) return;
        var rect = _overlayDrawRect;
        if (rect.width <= 0 || rect.height <= 0) return;
        var pixel = _m22PinnedPixel;
        float depth = _overlayCamera.WorldToViewportPoint(_m18StarWorld).z;
        var world = _overlayCamera.ViewportToWorldPoint(new Vector3(
            (pixel.x - rect.x) / rect.width, 1 - (pixel.y - rect.y) / rect.height, depth));
        _astralEngagement = _astralAccord = 0;
        _astralView?.Suspend(world, _m18Star.Body, depth > 0);
        _m18Star.Present(world - _m18Star.Body.Position, depth > 0 && _astralView == null);
    }

    private void OpenM18Object()
    {
        _m18Star = new M18StarView();
        if (!_m18Star.Available) throw new InvalidOperationException("Missing object shader");
        _m21Touch = new M21Proximity
        {
            CanTouch = () => M17Active && _lifeEnabled && _life.Active &&
                _m18Visible && _m18Item.InSight && !_m18Flow && !_m18Cancel &&
                !_m17Call && !DailyUserActive && !ScreenOwnsPose &&
                _screenAttention.CurrentControl.Authority == FuXuanPet.Core.M0.ControlAuthority.Autonomous
        };
        _bodyPoseCommit.RegisterLayer(_m21Touch, FxPose.Role.Proximity);
        _astralView = new AstralView();
        if (!_astralView.Ready) throw new InvalidOperationException("Missing astrolabe shader");
    }

    private void CloseM18Object()
    {
        if(_m21Touch!=null && _bodyPoseCommit!=null) _bodyPoseCommit.UnregisterLayer(_m21Touch);
        _m21Touch=null;
        _astralEngagement = _astralAccord = 0;
        _m22Pinned = false;
        _astralView?.Dispose();
        _astralView = null;
        _m18Star?.Dispose();
        _m18Star = null;
        _m18Visible = false;
        _m18Ppm = 0;
        _m18HaveRelative = false;
        _m18Item = default;
    }

    // The clothing extends below the hip joint. A narrow, fully opaque
    // strip at the centre of the presented torso wins over a projected
    // trail. Do not turn the whole interaction rectangle into a hit target.
    public static bool LifeSolidCentre(Vector2 point, Rect input, byte opacity)
    {
        if (opacity<250 || !input.Contains(point)) return false;
        var d = point - input.center;
        return Mathf.Abs(d.x) < input.width*.115f && d.y>=-input.height*.26f && d.y<input.height*.066f;
    }

    private bool M18PassThrough(Vector2 point)
    {
#if !UNITY_EDITOR
        if (_lifeEnabled && _nativeOverlay != null && _inputBounds.Contains(point) &&
            _nativeOverlay.TryReadPresentedAlpha(point,out byte opacity) &&
            LifeSolidCentre(point,_inputBounds,opacity)) return false;
#endif
        // Decorations may cross the torso in the camera projection. An
        // opaque patch on the actor keeps priority over the halo above it.
        // Outside this narrow capsule the actual effect stays click-through.
        if (_lifeEnabled && _animator && _m18Ppm > 0 &&
            (_m18Visible || _lifeWing.Flying) && _inputBounds.Contains(point))
        {
            var hips = _animator.GetBoneTransform(H.Hips);
            var head = _animator.GetBoneTransform(H.Head);
            if (hips && head)
            {
                Vector2 basePoint = M0AnchorScreenPoint(hips.position);
                Vector2 body = M0AnchorScreenPoint(head.position) - basePoint;
                float t = Mathf.Clamp01(Vector2.Dot(point-basePoint, body) / Mathf.Max(1, body.sqrMagnitude));
                float core = .118f * _m18Ppm;
                if ((point - basePoint - t * body).sqrMagnitude < core * core) return false;
            }
        }
        if (LifeSceneryAt(point)) return true;
        if (!_m18Visible || _m18Star == null || _overlayCamera == null) return false;
        float radius = 2 + 1.25f * M18Star.Radius * _m18Ppm;
        if ((point - M0AnchorScreenPoint(_m18StarWorld)).sqrMagnitude < radius * radius) return true;
        var rect = _overlayDrawRect;
        if (_astralView == null || !rect.Contains(point)) return false;
        var viewport = new Vector3((point.x - rect.x) / rect.width, 1 - (point.y - rect.y) / rect.height, 0);
        return _astralView.Covers(_overlayCamera.ViewportPointToRay(viewport));
    }

    private M18ObjectSense ReadM18Object()
    {
        var item = _m18Item;
        // Velocity is measured in the same moving frame as the visual
        // bearing. A translating torso must not look like a new impulse.
        if (_m18HaveRelative && item.InSight)
            item.Velocity = (item.Position - _m18Relative) * 4f;
        _m18Relative = item.Position;
        _m18HaveRelative = item.InSight;
        _m18Item.HitSide = 0;
        _m18Item.Impulse = 0;
        return item;
    }

    private void MeasureM18Object()
    {
        if (_m18Star == null) return;
        float ppm = FuXuan3DDefaults.BasePixelHeight * modelScale / _modelHeightMeters;
        var b = _m18Star.Body;
        if (!b.Ready || Mathf.Abs(_m18Ppm - ppm) > .01f)
        {
            _m18Ppm = ppm;
            _m18Origin = StageCenter;
            _m18Inside = StageCenter < Screen.width * .5f ? 1 : -1;
            b.Reset();
            _m18HaveRelative = false;
            _m18Item = default;
        }
        if (StageCenter < ppm * .51f) _m18Inside = 1;
        if (StageCenter > Screen.width - ppm * .51f) _m18Inside = -1;
        // Undo window travel before taking derivatives. Avoid converting a
        // shoulder swing or a resize into a non-physical impulse.
        Vector3 origin = isolatedWorldOrigin - Vector3.right * ((StageCenter - _m18Origin) / ppm);
        Vector3 Read(H bone) => _animator.GetBoneTransform(bone).position - origin;
        var chest = (_animator.GetBoneTransform(H.Chest) ?? _animator.GetBoneTransform(H.Spine)).position - origin;
        var lw = Read(H.LeftHand);
        var rw = Read(H.RightHand);
        var stage = StageSpace;
        var head = Read(H.Head);
        var elbowL = Read(H.LeftLowerArm);
        var elbowR = Read(H.RightLowerArm);
        var palmL=_m21Touch==null ? default : M21Hand.Read(_animator,origin,lw,true);
        var palmR=_m21Touch==null ? default : M21Hand.Read(_animator,origin,rw,false);
        // Keep the object's stage position. The first committed pose after a
        // transfer only primes the sweep; the dragged distance is not a strike.
        float step = _m18ResetSweep ? 0f : Time.deltaTime;
        _m18ResetSweep = false;
        if (_lifeEnabled && !ShowLifeLight(b, step, chest, head, elbowL, lw, elbowR, rw, palmL, palmR)) return;
        bool guiding = _m18.Reading?.Engaged == true && !_m18Cancel && !_m18Flow &&
            _m18Visible && !_m17Call && !DailyUserActive && !ScreenOwnsPose &&
            _screenAttention.CurrentControl.Authority == FuXuanPet.Core.M0.ControlAuthority.Autonomous;
        bool left = _m18Plan.Side > 0;
        float engagement = 0;
        Vector3 force = guiding ? AstralField.Guide(b.Position, b.Velocity, head,
            left ? palmL : palmR, left ? palmR : palmL, left ? _m18Left : _m18Right,
            _m18Plan.Pair, out engagement) : default;
        _astralEngagement = Mathf.Lerp(_astralEngagement, engagement, 1 - Mathf.Exp(-step * 10));
        float matched = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.45f, .97f, engagement));
        _astralAccord = Mathf.Lerp(_astralAccord, matched, 1 - Mathf.Exp(-step * (matched > _astralAccord ? 2.5f : 1.3f)));
        b.FieldAcceleration = force;
        b.FieldInfluence = engagement;
        b.Step(step, _m18Inside, chest, head, elbowL, lw, elbowR, rw, true, true,
            (stage.Left - _m18Origin) / ppm, (stage.Right - _m18Origin) / ppm, Vector2.zero, palmL, palmR);
        _m18StarWorld = origin + b.Position;
        if (_m21Touch!=null) _m21Touch.Centre=_m18StarWorld;
        Vector2 pixel = M0AnchorScreenPoint(_m18StarWorld);
        float rim = M18Star.Radius * ppm + 3;
        _m18Visible = b.Ready && pixel.x > _overlayDrawRect.xMin + rim && pixel.x < _overlayDrawRect.xMax - rim &&
            pixel.y > _overlayDrawRect.yMin + rim && pixel.y < _overlayDrawRect.yMax - rim;
        _m18Star.Present(origin, _m18Visible && _astralView == null);
        if (_astralView != null)
        {
            if (!_m18Visible) _astralView.Hide();
            else
            {
                float room = Mathf.Min(pixel.x - _overlayDrawRect.xMin,
                    _overlayDrawRect.xMax - pixel.x) / ppm - .026f;
                Vector3 eyes = head + .062f * Vector3.up;
                var eyeL = _animator.GetBoneTransform(H.LeftEye);
                var eyeR = _animator.GetBoneTransform(H.RightEye);
                if (eyeL && eyeR) eyes = (eyeL.position + eyeR.position) * .5f - origin;
                _astralView.Present(step, _m18StarWorld, eyes, b, _m18Plan, palmL, palmR,
                    _m18Left, _m18Right, !_m18Flow && !_m18Cancel && !_m17Call &&
                    !DailyUserActive && !ScreenOwnsPose &&
                    _screenAttention.CurrentControl.Authority == FuXuanPet.Core.M0.ControlAuthority.Autonomous,
                    _astralEngagement, room, _lifeEnabled ? _lifeLight : 1);
            }
        }
        Quaternion local = Quaternion.Euler(0, -Mathf.DeltaAngle(_frontFacingYaw, _smoothYaw), 0);
        Vector3 Body(Vector3 vector)
        {
            var p = local * vector;
            return new Vector3(p.x, p.y, -p.z);
        }
        _m18Item.Visible = _m18Visible && (!_lifeEnabled || _life.Active);
        _m18Item.Position = Body(b.Position - chest);
        _m18Item.Velocity = Body(b.Velocity);
        var l = _m18Item.LeftWrist = Body(lw - chest);
        var r = _m18Item.RightWrist = Body(rw - chest);
        _m18Item.LeftPalm=palmL.Active ?
            new M21ReachOrigin(Body(Read(H.LeftUpperArm)-chest),l,Body(palmL.Knuckle-chest)) : default;
        _m18Item.RightPalm=palmR.Active ?
            new M21ReachOrigin(Body(Read(H.RightUpperArm)-chest),r,Body(palmR.Knuckle-chest)) : default;
        _m18Item.LeftGap = b.LeftGap;
        _m18Item.RightGap = b.RightGap;
        if (b.HitSide != 0) _m18Item.HitSide = b.HitSide;
        _m18Item.Impulse += b.ImpactDelta.magnitude;
        if (_m18Visible && b.HitSide != 0 && !_m18Flow)
        {
            float impulse = Mathf.Clamp01(b.ImpactDelta.magnitude / .30f);
            bool aimed=_m18Plan.Focus==M18Focus.Object && _m18Plan.Reach>0;
            bool expected=_m21Touch==null ? aimed : M21Hand.Intended(_m18Plan,b.HitSide,b.HitSegment);
            if (_m19 != null && _screenAttention.CurrentControl.Authority == FuXuanPet.Core.M0.ControlAuthority.Autonomous &&
                !DailyUserActive && !_m18Cancel && !ScreenOwnsPose)
                _m19?.Impact(impulse, expected, b.HitSide);
            _m18Alert = Mathf.Max(_m18Alert, impulse);
            if (_m21Touch==null ? _m18Plan.Focus==M18Focus.Object : expected)
                _m18Relief = Mathf.Clamp01(_m18Relief + impulse * .87f);
        }
    }
}
#endif
