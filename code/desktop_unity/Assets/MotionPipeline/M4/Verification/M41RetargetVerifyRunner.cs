using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// Used only by the generated M4.1 review player.
public sealed class M41RetargetVerifyRunner : MonoBehaviour
{
    [SerializeField] private AnimationClip[] clips;
    [SerializeField] private TextAsset verifyData;
    [SerializeField] private Transform ground;

    [Serializable] private sealed class ClipData
    {
        public string name;
        public float duration;
        public bool loop;
        public float[] rootYaw;
        public float[] rootTranslation;
    }

    [Serializable] private sealed class VerifyData
    {
        public ClipData[] clips;
        public string[] bodyPaths;
        public string hipsPath;
    }

    private readonly Dictionary<string, Transform> _body = new Dictionary<string, Transform>();
    private readonly Dictionary<string, Transform> _sample = new Dictionary<string, Transform>();
    private PlayableGraph _graph;
    private Camera _camera;
    private Transform _model;
    private string _captureDir;
    private int _frame;
    private RenderTexture _captureTarget;
    private Texture2D _readback;
    private const int FPS = 30;
    private const int Width = 960;
    private const int Height = 1040;

    public void Configure(AnimationClip[] clipList, TextAsset data, Transform floor)
    {
        clips = clipList;
        verifyData = data;
        ground = floor;
    }

    private IEnumerator Start()
    {
        var data = JsonUtility.FromJson<VerifyData>(verifyData.text);
        var prefab = Resources.Load<GameObject>("FuXuan_Official");
        if (prefab == null || data.clips.Length != 4)
        {
            Debug.LogError("[M4.1] expected an official rig and four generated clips");
            Application.Quit(2);
            yield break;
        }

        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-m41capture") _captureDir = args[i + 1];
        if (!string.IsNullOrEmpty(_captureDir))
        {
            Directory.CreateDirectory(_captureDir);
            _captureTarget = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            _captureTarget.antiAliasing = 4;
            _captureTarget.Create();
            _readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            Time.captureFramerate = FPS;
        }
        Application.targetFrameRate = FPS;
        QualitySettings.vSyncCount = 0;

        _camera = Camera.main;
        _model = Instantiate(prefab).transform;
        var driver = _model.GetComponentInChildren<Animator>();
        driver.enabled = false;
        var copy = Copy(driver.transform, null).gameObject;
        copy.hideFlags = HideFlags.HideInHierarchy;
        var sampleAnimator = copy.AddComponent<Animator>();
        sampleAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        sampleAnimator.applyRootMotion = false;
        foreach (string path in data.bodyPaths)
        {
            _body.Add(path, driver.transform.Find(path));
            _sample.Add(path, copy.transform.Find(path));
            if (_body[path] == null || _sample[path] == null)
                throw new InvalidOperationException("Unbound body path: " + path);
        }

        _camera.transform.position = new Vector3(.35f, .99f, 3.30f);
        _camera.transform.LookAt(Vector3.up * .72f);
        Vector3 origin = Vector3.zero;
        Vector3 lastPosition = Vector3.zero;
        Vector3 visualVelocity = Vector3.zero;
        FuXuanSpringBone cloth = null;
        float heading = 0f;
        foreach (string name in new[] { "m41_idle", "m41_walk", "m41_turn_left", "m41_turn_right" })
        {
            var clip = Array.Find(clips, item => item.name == name);
            var motion = Array.Find(data.clips, item => item.name == name);
            if (_graph.IsValid()) _graph.Destroy();
            _graph = PlayableGraph.Create("M4.1 actual AnimationClip");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var playable = AnimationClipPlayable.Create(_graph, clip);
            playable.SetSpeed(0);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            AnimationPlayableOutput.Create(_graph, "review", sampleAnimator).SetSourcePlayable(playable);
            _graph.Play();

            var prior = new Dictionary<string, Quaternion>();
            foreach (var pair in _body) prior[pair.Key] = pair.Value.localRotation;
            Vector3 priorHips = _body[data.hipsPath].localPosition;
            float seconds = clip.length * (name == "m41_walk" ? 3 : name == "m41_idle" ? 3 : 1);
            Debug.Log($"[M4.1] play {name} at frame={_frame}, length={clip.length:F3}, rate={clip.frameRate:F0}, loop={motion.loop}");
            float elapsed = 0f;
            while (true)
            {
                int cycles = motion.loop ? Mathf.FloorToInt(elapsed / clip.length) : 0;
                float time = motion.loop ? elapsed % clip.length : Mathf.Min(clip.length, elapsed);
                float phase = time / clip.length;
                playable.SetTime(time);
                _graph.Evaluate(0f);
                float mix = name == "m41_idle" ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / .16f));
                foreach (var pair in _body)
                    pair.Value.localRotation = Quaternion.Slerp(prior[pair.Key], _sample[pair.Key].localRotation, mix);
                _body[data.hipsPath].localPosition = Vector3.Lerp(priorHips, _sample[data.hipsPath].localPosition, mix);

                Vector3 displacement = Translation(motion, phase) + Translation(motion, 1f) * cycles;
                float yaw = Sample(motion.rootYaw, phase, 1, 0) + motion.rootYaw[motion.rootYaw.Length - 1] * cycles;
                var initialFacing = Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f);
                Vector3 position = origin + initialFacing * displacement;
                // The desktop uses a camera-local rig. Move the metric floor by
                // the inverse root translation and feed acceleration into cloth.
                ground.position = -position;
                _model.rotation = Quaternion.Euler(0f, (heading + yaw) * Mathf.Rad2Deg, 0f);
                if (cloth != null && Time.deltaTime > 0f)
                {
                    Vector3 measured = Vector3.ClampMagnitude((position - lastPosition) / Time.deltaTime, 4f);
                    Vector3 next = Vector3.Lerp(visualVelocity, measured, 1f - Mathf.Exp(-Time.deltaTime * 18f));
                    cloth.AddExternalImpulse(Vector3.ClampMagnitude(visualVelocity - next, .42f));
                    visualVelocity = next;
                }
                lastPosition = position;

                if (_frame == 0 && elapsed == 0f)
                {
                    cloth = _model.gameObject.AddComponent<FuXuanSpringBone>();
                    cloth.Initialize(_model.gameObject);
                    cloth.IsGrounded = true;
                    cloth.GroundHeight = 0f;
                    Debug.Log($"[M4.1] secondary physics dynamic={cloth.DynamicNodeCount}, colliders={cloth.ColliderCount}");
                    for (int i = 0; i < FPS * 2; i++) yield return null;
                }
                yield return new WaitForEndOfFrame();
                if (_captureTarget != null) Capture();
                _frame++;
                if (elapsed >= seconds)
                {
                    origin = position;
                    heading += yaw;
                    break;
                }
                elapsed = Mathf.Min(seconds, elapsed + Time.deltaTime);
            }
        }
        Debug.Log($"[M4.1] verification complete frames={_frame}");
        Application.Quit(0);
    }

    private static Vector3 Translation(ClipData clip, float phase) =>
        new Vector3(Sample(clip.rootTranslation, phase, 3, 0), 0f, Sample(clip.rootTranslation, phase, 3, 2));

    private static float Sample(float[] values, float phase, int stride, int channel)
    {
        int last = values.Length / stride - 1;
        float frame = phase * last;
        int low = Mathf.FloorToInt(frame);
        return Mathf.Lerp(values[low * stride + channel], values[Mathf.Min(low + 1, last) * stride + channel], frame - low);
    }

    private static Transform Copy(Transform source, Transform parent)
    {
        var node = new GameObject(source.name).transform;
        node.SetParent(parent, false);
        node.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
        node.localScale = source.localScale;
        foreach (Transform child in source) Copy(child, node);
        return node;
    }

    private void Capture()
    {
        RenderTexture prior = RenderTexture.active;
        try
        {
            _camera.targetTexture = _captureTarget;
            _camera.Render();
            RenderTexture.active = _captureTarget;
            _readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            File.WriteAllBytes(Path.Combine(_captureDir, $"frame_{_frame:D4}.png"), _readback.EncodeToPNG());
        }
        finally
        {
            _camera.targetTexture = null;
            RenderTexture.active = prior;
        }
    }

    private void OnDestroy()
    {
        if (_graph.IsValid()) _graph.Destroy();
        if (_captureTarget != null) _captureTarget.Release();
        if (_readback != null) Destroy(_readback);
    }
}
