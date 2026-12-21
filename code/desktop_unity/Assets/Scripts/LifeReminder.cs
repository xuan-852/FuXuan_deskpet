#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.Perception;
using UnityEngine;

/// <summary>Opt-in desktop focus timer. No chat, tools, notifications or access to reminder contents.</summary>
public sealed class LifeReminder : MonoBehaviour
{
    [Serializable]
    public struct Timer
    {
        public long startUtc, dueUtc;
        // Account-local, inherited by the next clock even if this one ends.
        public bool hideLight, stayNearby, muteWindows;
        // Dismissing the surface releases the character. The expired time is
        // still available on intentional hover and never silently acknowledged.
        [SerializeField] bool dismissed;
        public bool Dismissed => dismissed && Armed;
        public void Dismiss(long now) { if (IsDue(now)) dismissed = true; }

        // One aggregate for the local day, no session history or app activity.
        // A completed interval belongs to the date of its deadline, even when
        // the user comes back another day. Only a finished timer can count.
        [SerializeField] int localDay, minutes;
        static int Day(long ticks) => (int)(new DateTime(ticks,DateTimeKind.Utc)
            .ToLocalTime().Ticks / TimeSpan.TicksPerDay);
        int Credited(int day) => day==localDay ? Mathf.Clamp(minutes,0,1500) : 0;
        public int Today(long now)
        {
            int day = Day(now);
            int pending = IsDue(now) && day==Day(dueUtc) ? (int)((dueUtc-startUtc)/TimeSpan.TicksPerMinute) : 0;
            return Mathf.Min(1500,Credited(day)+pending);
        }
        void Credit(long now)
        {
            int sum = Today(now);
            localDay = Day(now);
            minutes = sum;
        }
        public bool Armed => startUtc > 0 && dueUtc > startUtc && dueUtc <= DateTime.MaxValue.Ticks &&
                             dueUtc - startUtc <= 45 * TimeSpan.TicksPerMinute;
        public bool IsDue(long now) => Armed && now >= dueUtc;
        public float Fraction(long now) => !Armed ? -1f : IsDue(now) ? 1f :
            Mathf.Clamp01((float)((now - startUtc) / (double)(dueUtc - startUtc)));
        public string Remaining(long now)
        {
            if (!Armed) return string.Empty;
            long s = (Math.Max(0, dueUtc - Math.Max(now, startUtc)) + TimeSpan.TicksPerSecond - 1)
                     / TimeSpan.TicksPerSecond;
            return $"{s / 60:00}:{s % 60:00}";
        }

        // A stale button release must never replace a live timer or clear a newly due one.
        public bool Apply(string action, long now, int seconds = 0)
        {
            if (action == "light") { hideLight = !hideLight; return true; }
            if (action == "windows") { muteWindows = !muteWindows; return true; }
            if (action == "roam") { stayNearby = !stayNearby; return true; }
            if (action == "ack" && IsDue(now) || action == "cancel" && Armed && !IsDue(now))
            {
                if (action=="ack") Credit(now);
                startUtc = dueUtc = 0;
                dismissed = false;
                return true;
            }
            if (action == "extend" && IsDue(now)) seconds = 300;
            else if (action != "start" || Armed) return false;
            if (seconds < 1 || seconds > 2700 || now <= 0 ||
                now > DateTime.MaxValue.Ticks - seconds * TimeSpan.TicksPerSecond) return false;
            if (action=="extend") Credit(now);
            startUtc = now;
            dueUtc = now + seconds * TimeSpan.TicksPerSecond;
            dismissed = false;
            return true;
        }
    }

    // A moving character under a parked mouse is not an invitation. A real
    // movement on her silhouette buys one reveal after the pointer settles.
    public struct HoverIntent
    {
        Vector2 _anchor;
        float _movedAt, _sampledAt;
        bool _tracked, _candidate;

        public bool Observe(Vector2 point, float now, bool eligible)
        {
            if (!_tracked || now < _sampledAt || now - _sampledAt > .4f)
            {
                _anchor = point;
                _tracked = true;
                _candidate = false;
            }
            _sampledAt = now;
            if ((point - _anchor).sqrMagnitude >= 9f)
            {
                _anchor = point;
                _movedAt = now;
                _candidate = eligible;
            }
            if (!eligible) _candidate = false;
            if (!_candidate || now - _movedAt < .55f) return false;
            _candidate = false;
            return now - _movedAt <= 1f;
        }
    }

    static LifeReminder _live;
    static long Now => DateTime.UtcNow.Ticks;
    public static bool Active => _live != null && _live.isActiveAndEnabled;
    public static bool Due => Active && !_live._timer.Dismissed && _live._timer.IsDue(Now);
    public static float Progress => Active && !_live._timer.Dismissed ? _live._timer.Fraction(Now) : -1f;
    public static bool PanelOpen => Active && _live._open;
    public static bool HideLight => Active && _live._timer.hideLight;
    public static bool CanObserveWindows => Active && _live._restored && !_live._timer.muteWindows;
    public static bool StayNearby => Active && _live._timer.stayNearby;
    public static void Tray(string action)
    {
        if (Active && (action=="light" || action=="roam" || action=="windows" || action=="open"))
            _live.InvokeAction(action);
    }
    public static Rect PresentedBounds => !Active ? default :
        VerifiedBounds(_live._bounds, _live._presented, _live._target != null);

    public static Rect VerifiedBounds(Rect layout, Rect actual, bool ownsTexture) =>
        ownsTexture && actual.size == layout.size && actual.width > 0 && actual.height > 0 ? actual : default;
    public static bool IsSurface(NativeLive2DOverlay overlay, RenderTexture source) =>
        Active && source != null && overlay != null &&
        ReferenceEquals(_live._presenter, overlay) && ReferenceEquals(_live._target, source);

    Timer _timer;
    DragHandler _drag;
    string _file;
    int _minutes = 25;
    HoverIntent _hover;
    float _visibleUntil, _closeAt, _scale = 1f;
    bool _restored, _open, _confirmCancel, _dueShown, _saveError, _bodyShown;
    internal static void BodyShown()
    {
        if (!Active) return;
        _live._bodyShown = true;
        if (_live._timer.Armed && !_live._timer.Dismissed)
            _live._visibleUntil = Time.unscaledTime + 4f;
    }
    string _pressed;
    Vector2 _pointer;
    Rect _bounds, _presented;
    NativeLive2DOverlay _presenter;
    RenderTexture _target;
    Font _font;
    GUIStyle _text;

    public static void Install()
    {
        if (Active || Application.isBatchMode || !DailyMotion.Enabled) return;
        try
        {
            string state = Path.GetFullPath(DataPathConfig.DataRoot);
            for (var d = new DirectoryInfo(state); d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return;
            var pet = FindObjectOfType<DesktopPet>();
            if (pet == null) return;

            var view = new GameObject("Life · Focus");
            view.transform.SetParent(pet.transform, false);
            _live = view.AddComponent<LifeReminder>();
            _live._drag = FindObjectOfType<DragHandler>();
            _live._presenter = view.AddComponent<NativeLive2DOverlay>();
#if !UNITY_EDITOR
            _live._presenter.G0SurfacePresented += _live.SurfacePresented;
#endif
            _live._file = Path.Combine(state, "life-focus.json");
            _live.Restore();
            Debug.Log("[LifeReminder] ready");
        }
        catch (Exception e) { Debug.LogWarning("[LifeReminder] unavailable " + e.GetType().Name); }
    }

    static string ReadSmallFile(string path)
    {
        var f = new FileInfo(path);
        if ((f.Attributes & FileAttributes.ReparsePoint) != 0 || f.Length > 512) throw new InvalidDataException();
        return File.ReadAllText(path).Trim();
    }

    void Restore()
    {
        if (!File.Exists(_file)) { _restored = true; return; }
        try
        {
            var saved = JsonUtility.FromJson<Timer>(ReadSmallFile(_file));
            if (!saved.Armed && (saved.startUtc != 0 || saved.dueUtc != 0)) throw new InvalidDataException();
            _timer = saved;
            _restored = true;
            _dueShown = _timer.Dismissed;
        }
        catch (Exception e)
        {
            _timer.muteWindows = true;
            Debug.LogWarning("[LifeReminder] invalid state " + e.GetType().Name);
        }
    }

    bool Save(Timer next)
    {
        string temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            if (File.Exists(_file) && (File.GetAttributes(_file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException();
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using (var writer = new StreamWriter(stream)) writer.Write(JsonUtility.ToJson(next));
            }
            if (File.Exists(_file)) File.Replace(temp, _file, null);
            else File.Move(temp, _file);
            return true;
        }
        catch (Exception e)
        {
            if (created) { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            Debug.LogWarning("[LifeReminder] save failed " + e.GetType().Name);
            return false;
        }
    }

    void SetOpen(bool open)
    {
        if (open != _open) _presented = default;
        _open = open;
        _saveError = _confirmCancel = false;
        _pressed = null;
        _closeAt = Time.unscaledTime + 15f;
        _hover = default;
        if (!open)
        {
            _visibleUntil = 0;
            Hide();
        }
    }

    void InvokeAction(string action, int seconds = 0)
    {
        switch (action)
        {
            case "open": SetOpen(true); return;
            case "close":
                if (Due)
                {
                    var quiet = _timer;
                    quiet.Dismiss(Now);
                    if (!Save(quiet)) { SetOpen(true); _saveError = true; return; }
                    _timer = quiet;
                }
                SetOpen(false);
                return;
            case "select:5": case "select:25": case "select:45":
                if (_open && !_timer.Armed) _minutes = int.Parse(action.Substring(7));
                return;
            case "confirm": _confirmCancel = true; return;
        }
        var next = _timer;
        if (!next.Apply(action, Now, seconds == 0 ? _minutes * 60 : seconds)) return;
        // A failed write must never keep observation enabled against a veto.
        if (action=="windows" && next.muteWindows) _timer.muteWindows = true;
        if (!Save(next)) { SetOpen(true); _saveError = true; return; }
        _timer = next;
        if (action=="windows") _restored = true;
        if (action=="light" || action=="roam" || action=="windows")
        {
            Debug.Log($"[LifeReminder] light={!HideLight} roam={!StayNearby} windows={CanObserveWindows}");
            return;
        }
        _dueShown = false;
        SetOpen(false);
        if (next.Armed) _visibleUntil = Time.unscaledTime + 4f;
        Debug.Log("[LifeReminder] " + action);
    }

#if !UNITY_EDITOR
    // The HWND can lag layout by a frame. Never turn a planned or released
    // rectangle into a body target or a reason to take over desktop input.
    void SurfacePresented(long token, DesktopRect actual, DesktopRect visible)
    {
        _presented = actual.Valid && visible.Equals(actual) && _target != null
            ? new Rect(actual.Left, actual.Top, actual.Width, actual.Height) : default;
    }

    void OnDestroy()
    {
        if (_presenter != null) _presenter.G0SurfacePresented -= SurfacePresented;
    }
#endif

    public static bool Hit(Rect bounds, Vector2 point, float radius, byte alpha)
    {
        if (!bounds.Contains(point) || alpha < 32) return false;
        float x = Mathf.Clamp(point.x, bounds.xMin + radius, bounds.xMax - radius);
        float y = Mathf.Clamp(point.y, bounds.yMin + radius, bounds.yMax - radius);
        return (point - new Vector2(x, y)).sqrMagnitude <= radius * radius;
    }

    bool OverSurface(Vector2 point)
    {
        Rect actual = PresentedBounds;
        if (!actual.Contains(point)) return false;
        byte alpha = 255;
#if !UNITY_EDITOR
        if (_presenter == null || !_presenter.TryReadPresentedAlpha(point, out alpha)) return false;
#endif
        return Hit(actual, point, (_open ? 17 : 18) * _scale, alpha);
    }

    void OnApplicationFocus(bool focus)
    {
        if (focus) return;
        _hover = default;
        _pressed = null;
    }

    public static bool RoutePointer(Vector2 point, bool overPet)
    {
        if (!Active) return false;
        var view = _live;
        float now = Time.unscaledTime;
        view._pointer = point;
        bool onStage = point.x >= 0 && point.y >= 0 && point.x < Screen.width && point.y < Screen.height;
        bool overTimer = onStage && view.OverSurface(point);
        bool free = !Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2);
        if (view._hover.Observe(point, now, onStage && overPet && !overTimer && !view._open && free))
            view._visibleUntil = now + 2.5f;
        if (!overTimer)
        {
            view._pressed = null;
            if (view._open && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)))
                view.InvokeAction("close");
            return false;
        }
        view._visibleUntil = now + 2.5f;
        view._closeAt = now + 1.6f;
        if (Input.GetMouseButtonDown(1))
        {
            view.InvokeAction("close");
            return true;
        }
        string hit = view.Layout(false);
        if (Input.GetMouseButtonDown(0)) view._pressed = hit;
        if (Input.GetMouseButtonUp(0))
        {
            if (hit != null && hit == view._pressed)
            {
                view.InvokeAction(hit);
                if (view._open) view._closeAt = now + 1.6f;
            }
            view._pressed = null;
        }
        return true;
    }

    void Update()
    {
        float now = Time.unscaledTime;
        if (Due && !_dueShown)
        {
            _dueShown = true;
            _pressed = null;
            _confirmCancel = false;
            Debug.Log("[LifeReminder] due");
        }
        if (_open && now >= _closeAt) SetOpen(false);
        if (_drag == null) _drag = FindObjectOfType<DragHandler>();
        if (!_bodyShown || _drag == null || !_drag.isActiveAndEnabled ||
            (SystemTrayManager.Instance != null && SystemTrayManager.Instance.IsMinimizedToTray) ||
            (!_open && !Due && now >= _visibleUntil))
        {
            Hide();
            return;
        }
        Rect pet = _drag.GetDebugPetRect();
        if (pet.height < 1 || pet.xMax <= 0 || pet.xMin >= Screen.width ||
            pet.yMax <= 0 || pet.yMin >= Screen.height) { Hide(); return; }
        // Anchor to the visible desktop projection, never to the model's world-space root.
        // Preserve hit targets while choosing, even if the character takes a step.
        _scale = DisplayScale(Screen.width, Screen.height, Screen.dpi);
        if (_bounds.width != Mathf.Round((_open ? 254 : 110) * _scale) ||
            (!_open && !_bounds.Contains(_pointer)) || _bounds.xMax > Screen.width || _bounds.yMax > Screen.height)
            _bounds = Place(pet, _open, Screen.width, Screen.height, _scale);
    }

    public static float DisplayScale(int width, int height, float dpi)
    {
        // Font sizes and control edges are rounded in the same primary-screen
        // pixel space as the native surface. Avoid a scaled, blurry GUI matrix.
        if (width < 1200 || height < 900) return 1f;
        if (height >= 2000 || dpi >= 168) return 1.5f;
        return height >= 1500 || dpi >= 120 ? 1.25f : 1f;
    }

    public static Rect Place(Rect pet, bool open, int width, int height, float scale = 1f)
    {
        int w = Mathf.RoundToInt((open ? 254 : 110) * scale);
        int h = Mathf.RoundToInt((open ? 146 : 36) * scale);
        float left = pet.xMin - w - 16f, right = pet.xMax + 16f;
        float space = Mathf.Round(254 * scale) + 8;
        float x = right + space <= width || pet.xMin < space + 16 ? right : left;
        float y = pet.yMin + .24f * pet.height - 18 * scale;
        return new Rect(Mathf.Round(Mathf.Clamp(x, 8, width - w - 8)),
            Mathf.Round(Mathf.Clamp(y, 8, height - h - 8)), w, h);
    }

    void Hide()
    {
        _bounds = _presented = default;
        _pressed = null;
        if (_target == null) return;
        if (_presenter != null)
        {
            _presenter.SetSource(null, default);
            _presenter.DisposeOverlay();
        }
        _target.Release();
        Destroy(_target);
        _target = null;
    }

    void OnDisable()
    {
        Hide();
        if (_font != null) Destroy(_font);
        _text = null;
    }

    // Resolve the OS font and pack the small, fixed vocabulary while the native
    // motion backend is starting. No timer, window or rendered panel is needed.
    void PrepareText()
    {
        _font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans SC", "SimHei" }, 16);
        _text = new GUIStyle { font = _font, alignment = TextAnchor.MiddleCenter };
        if (_font == null || !_font.dynamic) return;
        float scale = DisplayScale(Screen.width, Screen.height, Screen.dpi);
        const string digits = "0123456789:";
        void Warm(int size, string text) =>
            _font.RequestCharactersInTexture(text, Mathf.RoundToInt(size * scale), FontStyle.Normal);
        Warm(13, "今日 分" + digits);
        Warm(15, "× 245分钟开始专注时间到了再加结束确认取消计时收起");
        Warm(16, "专注计时中间到了保存失败，请重试");
        Warm(17, "专注" + digits);
        Warm(26, digits);
    }

    // Repaint to a dedicated transparent surface. Never sample the underlying desktop.
    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (_text == null) PrepareText();
        if (_bounds.width != Mathf.Round((_open ? 254 : 110) * _scale)) return;
        int w = (int)_bounds.width, h = (int)_bounds.height;
        if (_target == null || _target.width != w || _target.height != h)
        {
            if (_target != null)
            {
                _presenter.SetSource(null, default);
                _target.Release();
                Destroy(_target);
            }
            _target = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32)
                { name = "Life focus clock", filterMode = FilterMode.Point };
            _target.Create();
        }
        var oldTarget = RenderTexture.active;
        var oldMatrix = GUI.matrix;
        var oldColor = GUI.color;
        var oldContent = GUI.contentColor;
        try
        {
            RenderTexture.active = _target;
            GUI.matrix = Matrix4x4.identity;
            GUI.contentColor = GUI.color = Color.white;
            GL.Clear(false, true, Color.clear);
            Layout(true);
        }
        finally
        {
            GUI.contentColor = oldContent;
            GUI.color = oldColor;
            GUI.matrix = oldMatrix;
            RenderTexture.active = oldTarget;
        }
        _presenter.SetSource(_target, _bounds, premultipliedAlpha: true);
#if UNITY_EDITOR
        _presented = _bounds;
#endif
    }

    static readonly Color Ink = new Color32(40, 33, 60, 255);
    static readonly Color Cream = new Color32(255, 247, 237, 255);
    static readonly Color Accent = new Color32(255, 198, 207, 255);
    static readonly Color Gold = new Color32(255, 220, 158, 255);
    static readonly Color Soft = new Color32(68, 56, 89, 255);
    static readonly Color Edge = new Color32(141, 111, 151, 255);

    Rect Pixels(Rect r) => Rect.MinMaxRect(Mathf.Round(r.xMin * _scale), Mathf.Round(r.yMin * _scale),
        Mathf.Round(r.xMax * _scale), Mathf.Round(r.yMax * _scale));

    void Fill(Rect rect, Color color, float radius) =>
        GUI.DrawTexture(Pixels(rect), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0f, radius * _scale);

    void Label(Rect rect, string s, int size, Color ink)
    {
        _text.fontSize = Mathf.RoundToInt(size * _scale);
        _text.normal.textColor = ink;
        GUI.Label(Pixels(rect), s, _text);
    }

    void Dial(int x, int y, Color stroke, Color face)
    {
        Fill(new Rect(x, y, 18, 18), stroke, 9);
        Fill(new Rect(x + 2, y + 2, 14, 14), face, 7);
        Fill(new Rect(x + 8, y + 4, 2, 6), stroke, 1);
        Fill(new Rect(x + 8, y + 8, 5, 2), stroke, 1);
    }

    // Paint and hit-test exactly the same controls in physical overlay pixels.
    string Layout(bool paint)
    {
        Vector2 local = _pointer - (paint ? _bounds : _presented).position;
        long time = Now;
        bool due = _timer.IsDue(time);
        Color stroke = due ? Gold : Accent;
        string hit = null;
        void Button(Rect rect, string action, string text, bool primary = false)
        {
            bool hover = Pixels(rect).Contains(local);
            if (hover) hit = action;
            if (!paint) return;
            Color tone = primary ? stroke : Soft;
            if (hover) tone = Color.Lerp(tone, _pressed == action ? Ink : Cream, .17f);
            Fill(rect, tone, 9);
            Label(rect, text, 15, primary ? Ink : Cream);
        }

        if (paint)
        {
            float radius = _open ? 17 : 18;
            int w = _open ? 254 : 110, h = _open ? 146 : 36;
            Fill(new Rect(0, 0, w, h), due ? Gold : Edge, radius);
            Fill(new Rect(1, 1, w - 2, h - 2), Ink, radius - 1);
        }
        if (!_open)
        {
            if (paint)
            {
                Dial(11, 9, stroke, Ink);
                string caption = due ? "时间到了" : _timer.Armed ? _timer.Remaining(time) : "专注";
                Label(new Rect(31, 0, 72, 35), caption, due ? 15 : 17,
                    due || _bounds.Contains(_pointer) ? stroke : Cream);
            }
            return "open";
        }

        if (paint)
        {
            Dial(16, 15, stroke, Ink);
            string title = _saveError ? "保存失败，请重试" : due ? "时间到了" : _timer.Armed ? "专注中" : "专注计时";
            _text.alignment = TextAnchor.MiddleLeft;
            Label(new Rect(43, 4, 162, 39), title, 16, _saveError ? Accent : Cream);
            int total = _timer.Today(time);
            if (!_saveError && total>0)
            {
                _text.alignment = TextAnchor.MiddleRight;
                Label(new Rect(110, 5, 90, 37), $"今日 {total} 分", 13, due ? Gold : Accent);
            }
            _text.alignment = TextAnchor.MiddleCenter;
        }
        Button(new Rect(211, 10, 29, 28), "close", "×");
        if (!_timer.Armed)
        {
            Button(new Rect(14, 50, 70, 34), "select:5", "5 分钟", _minutes == 5);
            Button(new Rect(92, 50, 70, 34), "select:25", "25 分钟", _minutes == 25);
            Button(new Rect(170, 50, 70, 34), "select:45", "45 分钟", _minutes == 45);
            Button(new Rect(14, 96, 226, 36), "start", "开始专注", true);
        }
        else
        {
            if (paint)
            {
                Label(new Rect(14, 39, 226, 38), _timer.Remaining(time), 26, stroke);
                Fill(new Rect(14, 81, 226, 4), Soft, 2);
                Fill(new Rect(14, 81, Mathf.Max(4, 226 * _timer.Fraction(time)), 4), stroke, 2);
            }
            var a = new Rect(14, 96, 109, 36);
            var b = new Rect(131, 96, 109, 36);
            if (due)
            {
                Button(a, "extend", "再加 5 分钟");
                Button(b, "ack", "结束", true);
            }
            else
            {
                Button(a, _confirmCancel ? "cancel" : "confirm", _confirmCancel ? "确认取消" : "取消计时");
                Button(b, "close", "收起", true);
            }
        }
        return hit;
    }
}
#endif
