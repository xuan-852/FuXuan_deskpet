using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M1;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FuXuanPet.Core.M4
{
    // Only referenced by the isolated M4.2 review scene.
    [DefaultExecutionOrder(-2)]
    public sealed class M42MotionReview : MonoBehaviour
    {
        private const int Width = 960;
        private const int Height = 1040;
        private const int CaptureFps = 30;
        private const float Duration = 25f;
        private readonly BodyControl _control = new BodyControl();
        private readonly List<double> _frameCosts = new List<double>(1600);
        private readonly List<double> _searchCosts = new List<double>(450);
        private static readonly double TickToMs = 1000d / Stopwatch.Frequency;
        private string _captureDirectory;
        private Camera _camera;
        private Transform _body;
        private ActionChunkBridge _bridge;
        private FuXuanSpringBone _cloth;
        private BodyPoseCommit _poseCommit;
        private MicroLifeLayer _micro;
        private FuXuanLookAtController _look;
        private RenderTexture _target;
        private Texture2D _readback;
        private Vector3 _previousVelocity;
        private Vector3 _cameraCenter;
        private int _captureFrame;
        private int _videoFrame;
        private int _warmup;
        private float _time;
        [SerializeField, Min(1f)] private float stageHalfExtent = 6f;
        private Bounds _stage;
        private bool _called;
        private bool _recovered;
        private Vector3 _callPosition;
        private float _callTime;
        private MotionKind _lastKind;

        private void Start()
        {
            string[] argv = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(argv, "-m42capture");
            if (option >= 0 && option + 1 < argv.Length)
            {
                _captureDirectory = argv[option + 1];
                Directory.CreateDirectory(_captureDirectory);
                _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                _target.Create();
                _readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                Time.captureFramerate = 60;
            }
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            _camera = Camera.main;
            var official = Resources.Load<GameObject>("FuXuan_Official");
            var options = Resources.Load<MotionBrainProfile>("M4/MotionBrainProfile");
            var rigProfile = Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile");
            if (official == null || options == null || rigProfile == null || _camera == null)
                throw new InvalidOperationException("M4.2 review assets missing.");
            var reviewOptions = Instantiate(options);
            reviewOptions.enableMotionMatching = true;
            _body = Instantiate(official).transform;
            Animator animator = _body.GetComponentInChildren<Animator>();
            animator.enabled = false;
            _poseCommit = _body.gameObject.AddComponent<BodyPoseCommit>();
            _poseCommit.Initialize(animator);
            _poseCommit.enabled = false;
            _bridge = new ActionChunkBridge(animator, rigProfile, reviewOptions);
            if (!_bridge.TryEnableConfigured(0))
                throw new InvalidOperationException("Build MotionMatching.bytes before launching the review.");

            var expression = _body.gameObject.AddComponent<FuXuanExpressionController>();
            expression.Initialize(_body.gameObject);
            _look = _body.gameObject.AddComponent<FuXuanLookAtController>();
            _look.Initialize(_body.gameObject, null);
            _look.enableAmbientCuriosity = false;
            _micro = _body.gameObject.AddComponent<MicroLifeLayer>();
            var microProfile = Resources.Load<MicroLifeProfile>("M1/MicroLifeProfile");
            var skin = Array.Find(_body.GetComponentsInChildren<SkinnedMeshRenderer>(true),
                renderer => rigProfile.ResolveMorph(renderer, RigMorph.Blink) >= 0);
            if (microProfile != null && skin != null)
            {
                _micro.Initialize(microProfile, rigProfile, animator, skin, expression, _look, Vector3.forward, Vector3.up);
                _micro.ResetSignals(402, false);
            }

            _bridge.BindFrame(_poseCommit.Frame);
            _poseCommit.Source = _bridge;
            _cloth = _body.gameObject.AddComponent<FuXuanSpringBone>();
            _cloth.Initialize(_body.gameObject);
            _cloth.IsGrounded = true;
            _cloth.ImportedMotionWeight = 1f;
            _cloth.GroundHeight = 0f;
            _cameraCenter = Vector3.up * .74f;
            _stage = new Bounds(Vector3.zero, new Vector3(2 * stageHalfExtent, 0f, 2 * stageHalfExtent));
            _warmup = 90;
            _lastKind = MotionKind.Idle;
            Debug.Log($"[M4.2] ready clothingNodes={_cloth.DynamicNodeCount} colliders={_cloth.ColliderCount}");
            StartCoroutine(CaptureAfterPresentation());
        }

        private void FixedUpdate()
        {
            if (_bridge == null || _called || _time < 17f) return;
            _called = _control.TryTakeControl(ControlAuthority.UserDirectCall);
            _callPosition = _body.position;
            _callTime = _time;
            Debug.Log($"[M4.2] call t={_time:F3} epoch={_control.Current.Epoch} speed={_previousVelocity.magnitude:F3}");
        }

        private void Update()
        {
            if (_bridge == null) return;
            bool visible = _warmup <= 0;
            if (!visible) _warmup--;
            var source = (MotionMatchingProvider)_bridge.Source;
            _micro.BeginFrame(false);
            ControlToken token = _control.Current;
            long started = Stopwatch.GetTimestamp();
            source.ObserveControl(token);
            if (token.Authority == ControlAuthority.Autonomous)
                source.Submit(Intent(_recovered ? _time : Mathf.Min(16.99f, _time), token.Epoch));
            float delta = Time.deltaTime;
            source.Advance(delta);
            long matchAndPose = Stopwatch.GetTimestamp() - started;
            if (visible)
            {
                _frameCosts.Add(matchAndPose * TickToMs);
                if (source.LastSearchTicks > 0) _searchCosts.Add(source.LastSearchTicks * TickToMs);
            }

            var chunk = source.Current;
            Vector3 position = _stage.ClosestPoint(_body.position + chunk.Translation);
            var root = new Pose(position, Quaternion.Euler(0, chunk.Yaw, 0));
            _bridge.AdvanceFootLocks(_poseCommit.Frame, root, delta);
            _poseCommit.CommitPreparedFrame(_bridge, root);

            Vector3 velocity = source.Velocity;
            _previousVelocity = velocity;
            _micro.SetOccupancy(source.Settled ? MicroLifeOccupancy.Free : MicroLifeOccupancy.Body);

            if (visible && _lastKind != source.CurrentKind)
            {
                _lastKind = source.CurrentKind;
                Debug.Log($"[M4.2] motion t={_time:F3} kind={_lastKind} frame={source.Row} yaw={source.Facing:F1}");
            }
            if (_called && !_recovered && _time > 19f && source.Settled &&
                _control.TryRelease(_control.Current) && _control.TryCompleteRecovery(_control.Current))
            {
                _recovered = true;
                _look.SetGazeTarget(null, null);
                Debug.Log($"[M4.2] recovered t={_time:F3} epoch={_control.Current.Epoch} elapsed={_time - _callTime:F2} " +
                          $"distance={Vector3.Distance(_callPosition, _body.position):F3} yaw={source.Facing:F2}");
            }
            if (visible) _time += delta;
        }

        private static LocomotionIntent Intent(float t, long epoch)
        {
            float yaw = 0f;
            float speed = 0f;
            if (t >= 2f && t < 17f)
            {
                if (t < 4f) yaw = -37f;
                else if (t < 6.4f)
                {
                    yaw = -37f;
                    speed = .37f;
                }
                else if (t < 7.2f) yaw = -37f;
                else if (t < 9.3f) yaw = 51f;
                else if (t < 11.1f)
                {
                    yaw = 51f;
                    speed = .43f;
                }
                else if (t < 15.6f)
                {
                    yaw = Mathf.SmoothStep(51f, -54f, (t - 11.1f) / 4.5f);
                    speed = .44f;
                }
                else
                {
                    yaw = -54f;
                    speed = .44f;
                }
            }
            return new LocomotionIntent(Quaternion.Euler(0, yaw, 0) * Vector3.forward * speed, yaw, epoch);
        }

        private IEnumerator CaptureAfterPresentation()
        {
            var end = new WaitForEndOfFrame();
            while (_time < Duration)
            {
                yield return end;
                Vector3 target = _body.position + Vector3.up * .74f;
                _cameraCenter = Vector3.Lerp(_cameraCenter, target, 1f - Mathf.Exp(-7f * Time.deltaTime));
                _camera.transform.position = _cameraCenter + new Vector3(.79f, .27f, 3.25f);
                _camera.transform.LookAt(_cameraCenter);
                if (_warmup <= 0 && _target != null && (_videoFrame++ & 1) == 0) Capture();
            }
            Report();
            Application.Quit(_recovered ? 0 : 3);
        }

        private void Capture()
        {
            var previous = RenderTexture.active;
            try
            {
                _camera.targetTexture = _target;
                _camera.Render();
                RenderTexture.active = _target;
                _readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                File.WriteAllBytes(Path.Combine(_captureDirectory, $"frame_{_captureFrame++:D4}.png"), _readback.EncodeToPNG());
            }
            finally
            {
                _camera.targetTexture = null;
                RenderTexture.active = previous;
            }
        }

        private void Report()
        {
            string json = "{\"fps\":" + CaptureFps + ",\"frames\":" + _captureFrame +
                          ",\"recovered\":" + (_recovered ? "true" : "false") +
                          ",\"search\":" + Stats(_searchCosts) +
                          ",\"providerFrame\":" + Stats(_frameCosts) + "}";
            if (_captureDirectory != null)
                File.WriteAllText(Path.Combine(_captureDirectory, "performance.json"), json);
            Debug.Log("[M4.2] " + json);
        }

        private static string Stats(List<double> costs)
        {
            if (costs.Count == 0) return "{}";
            costs.Sort();
            double total = 0;
            foreach (double cost in costs) total += cost;
            double percentile = costs[Mathf.CeilToInt(costs.Count * .99f) - 1];
            double mean = total / costs.Count;
            double maximum = costs[costs.Count - 1];
            return FormattableString.Invariant($"{{\"samples\":{costs.Count},\"meanMs\":{mean:F5},\"p99Ms\":{percentile:F5},\"maxMs\":{maximum:F5}") + "}";
        }

        private void OnDestroy()
        {
            if (_target != null) _target.Release();
            if (_readback != null) Destroy(_readback);
        }
    }
}
