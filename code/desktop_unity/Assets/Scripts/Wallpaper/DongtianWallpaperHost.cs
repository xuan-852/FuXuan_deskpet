using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace FuXuan.Wallpaper
{
    /// <summary>
    /// 洞天壁纸独立 Player 主控：把「四季 / 昼夜 / 风雨 / 光影」四个解耦模块合成到一张全屏 quad 上。
    /// 支持：桌面壁纸模式（WorkerW 背景层）、沉浸窗口/全屏预览、F1 中文控制面板、
    /// CLI 参数、文件 IPC 控制、纯 RT 画廊截图与 ScreenCapture UI 截图。
    /// 不引用、不修改任何桌宠行为代码，不接触身体与工具链。
    /// </summary>
    public sealed class DongtianWallpaperHost : MonoBehaviour
    {
        public readonly SeasonModule Season = new SeasonModule();
        public readonly DayNightModule DayNight = new DayNightModule();
        public readonly WeatherModule Weather = new WeatherModule();
        public readonly LightingModule Lighting = new LightingModule();

        private Camera _cam;
        private Transform _quad;
        private Material _mat;
        private float _simTime = 8f;
        private bool _clockPaused;
        private bool _panelVisible;
        private bool _parallaxEnabled = true;
        private bool _isDesktop;
        private bool _borderlessFull;
        private bool _captureMode;
        private bool _saveOnExit;
        private string _currentMoodName = "自定义";
        private string _currentMoodId = "custom";
        private Vector2 _parallaxSmooth = Vector2.zero;
        private string _osdText = "";
        private float _osdUntil;
        private string _settingsPath;
        private string _statusPath;
        private string _ipcPath;
        private float _nextIpcCheck, _nextStatusWrite, _nextDesktopStyleCheck, _nextWriteErrLog;
        private float _nextUpdateErrLog, _nextIpcErrLog;
        private int _frameCount;
        private bool _keyPrevPanel, _keyPrevEsc, _keyPrevF5, _keyPrevF8;
        private readonly bool[] _globalPrev = new bool[256];

        // 供状态输出与测试读取
        public bool IsDesktop => _isDesktop;
        public float SimTime => _simTime;

        private void Start()
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;

            _settingsPath = DefaultSettingsPath();
            string cliMode = "window", moodId = null, shotPath = null, galleryDir = null;
            int reqW = 1920, reqH = 1080, fps = 0;
            float shotSimTime = 12f;
            bool fullscreenFlag = false, panelFlag = false, explicitDesktop = false, noParallax = false;

            // 1. 先应用持久化配置（若存在）
            var args = Environment.GetCommandLineArgs();
            string earlyCfg = ArgValue(args, "--config");
            if (!string.IsNullOrEmpty(earlyCfg)) _settingsPath = earlyCfg;
            LoadSettings(_settingsPath, false);

            // 2. 解析 mood（在单项覆盖之前）
            moodId = ArgValue(args, "--mood");
            if (!string.IsNullOrEmpty(moodId)) ApplyMoodById(moodId);

            // 3. 解析并应用所有单项模块覆盖
            ApplyCliOverrides(args, ref cliMode, ref fullscreenFlag, ref panelFlag, ref explicitDesktop, ref noParallax,
                ref shotPath, ref galleryDir, ref reqW, ref reqH, ref shotSimTime, ref fps);

            DesktopWallpaperWin32.SetAttachModeByName(ArgValue(args, "--attachmode"));
            _panelVisible = panelFlag;
            if (noParallax) _parallaxEnabled = false;
            if (fps > 0) Application.targetFrameRate = Mathf.Clamp(fps, 5, 144);
            else Application.targetFrameRate = cliMode == "desktop" ? 30 : 60;

            _statusPath = ArgValue(args, "--status");
            _ipcPath = ArgValue(args, "--ipc");
            if (string.IsNullOrEmpty(_ipcPath))
            {
                string lroot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _ipcPath = Path.Combine(lroot, "FuXuan", "DongtianWallpaper", "cmd_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".txt");
            }
            _saveOnExit = !HasArg(args, "--no-save-on-exit");

            InitStage();

            if (!string.IsNullOrEmpty(galleryDir))
            {
                _captureMode = true;
                StartCoroutine(RunGallery(galleryDir, reqW, reqH));
                return;
            }
            if (!string.IsNullOrEmpty(shotPath))
            {
                _captureMode = true;
                StartCoroutine(RunSingleShot(shotPath, reqW, reqH, shotSimTime));
                return;
            }

            Debug.Log($"[DongtianWP] start mode={cliMode} season={Season.Mode} hour={DayNight.Hour:F2} weather={Weather.Preset} mood={_currentMoodName}");
            StartCoroutine(InitialDisplayDeferred(cliMode == "desktop" || explicitDesktop, !fullscreenFlag, fullscreenFlag));
        }

        private IEnumerator InitialDisplayDeferred(bool desktop, bool normalWindow, bool borderless)
        {
            // 让项目自带 StartupWindowGuard 完成前 2 帧隐藏揭窗（零白屏），随后由壁纸接管窗口层级
            for (int i = 0; i < 5; i++) yield return null;
            if (desktop) SetDesktopMode(true);
            else SetupWindowPreview(normalWindow, borderless);
            yield return new WaitForSeconds(0.8f);
            if (desktop && _isDesktop)
            {
                var h = DesktopWallpaperWin32.FindOwnMainWindow();
                string info;
                DesktopWallpaperWin32.AttachAsDesktopWallpaper(h, out info);
                Debug.Log("[DongtianWP] reattach verify: " + info);
            }
        }

        private void InitStage()
        {
            var shader = Resources.Load<Shader>("Wallpaper/DongtianWallpaper");
            if (shader == null)
            {
                Debug.LogError("[DongtianWP] missing shader Resources/Wallpaper/DongtianWallpaper");
                Application.Quit(2);
                return;
            }
            _mat = new Material(shader) { name = "DongtianWallpaperMaterial" };
            _mat.SetTexture("_FarTex", LoadTex("WallFar"));
            _mat.SetTexture("_RoomTex", LoadTex("WallRoom"));
            _mat.SetTexture("_Branch0", LoadTex("WallBranch_Spring"));
            _mat.SetTexture("_Branch1", LoadTex("WallBranch_Summer"));
            _mat.SetTexture("_Branch2", LoadTex("WallBranch_Autumn"));
            _mat.SetTexture("_Branch3", LoadTex("WallBranch_Winter"));
            _mat.SetFloat("_TexAspect", 1672f / 941f);

            var camGo = new GameObject("WallpaperCamera") { tag = "MainCamera" };
            _cam = camGo.AddComponent<Camera>();
            _cam.orthographic = true;
            _cam.orthographicSize = 0.5f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.05f, 0.05f, 0.1f, 1f);
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 100f;
            camGo.transform.position = new Vector3(0, 0, -10f);

            var quadGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quadGo.name = "WallpaperQuad";
            var col = quadGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _quad = quadGo.transform;
            _quad.position = Vector3.zero;
            quadGo.GetComponent<MeshRenderer>().sharedMaterial = _mat;
            _quad.localScale = new Vector3((float)Screen.width / Mathf.Max(1, Screen.height), 1f, 1f);
        }

        private static Texture2D LoadTex(string name)
        {
            var t = Resources.Load<Texture2D>("Wallpaper/" + name);
            if (t == null) Debug.LogError("[DongtianWP] missing texture " + name);
            else { t.wrapMode = TextureWrapMode.Clamp; t.filterMode = FilterMode.Bilinear; }
            return t;
        }

        private void SetupWindowPreview(bool normalWindow, bool borderless)
        {
            _isDesktop = false;
            _borderlessFull = borderless;
            int sw, sh;
            DesktopWallpaperWin32.GetScreenSize(out sw, out sh);
            var hwnd = DesktopWallpaperWin32.FindOwnMainWindow();
            if (hwnd != IntPtr.Zero)
            {
                if (borderless) DesktopWallpaperWin32.ConfigurePreviewWindow(hwnd, sw, sh, true);
                else DesktopWallpaperWin32.ConfigurePreviewWindow(hwnd, Mathf.Min(1280, sw - 80), Mathf.Min(720, sh - 120), false);
            }
        }

        public void SetDesktopMode(bool desktop)
        {
            var hwnd = DesktopWallpaperWin32.FindOwnMainWindow();
            if (hwnd == IntPtr.Zero) { Debug.LogWarning("[DongtianWP] hwnd not ready"); return; }

            if (desktop)
            {
                _isDesktop = true;
                _panelVisible = false;
                string info;
                bool ok = DesktopWallpaperWin32.AttachAsDesktopWallpaper(hwnd, out info);
                if (_swapchainRebindCo != null) StopCoroutine(_swapchainRebindCo);
                if (!_captureMode) _swapchainRebindCo = StartCoroutine(RebindSwapchainAfterDesktopAttach());
                Application.targetFrameRate = 30;
                Debug.Log("[DongtianWP] attach ok=" + ok + " " + info);
                ShowOsd("洞天壁纸已铺到桌面 · 按 Ctrl+Alt+F8 回到预览窗，Ctrl+Alt+F9 退出壁纸");
            }
            else
            {
                _isDesktop = false;
                _borderlessFull = false;
                int sw, sh;
                DesktopWallpaperWin32.GetScreenSize(out sw, out sh);
                int w = Mathf.Min(1280, Mathf.Max(960, sw - 160)), h = Mathf.Min(720, Mathf.Max(540, sh - 200));
                DesktopWallpaperWin32.DetachToWindow(hwnd, w, h, false);
                Application.targetFrameRate = 60;
                ShowOsd("已回到沉浸预览窗口 · F1 打开控制面板");
            }
            Debug.Log("[DongtianWP] desktopMode=" + _isDesktop);
        }

        private Coroutine _swapchainRebindCo;

        /// <summary>
        /// 跨进程 SetParent 成桌面 WorkerW 子窗口后，Unity 的 D3D11 Flip-Model 交换链仍绑定旧顶层输出目标，
        /// 必须主动触发一次 Screen.SetResolution 让交换链在新父窗口链上重绑定，再由 Win32 样式看门狗归位全屏。
        /// </summary>
        private System.Collections.IEnumerator RebindSwapchainAfterDesktopAttach()
        {
            yield return null;
            int sw, sh;
            DesktopWallpaperWin32.GetScreenSize(out sw, out sh);
            // ResizeBuffers 复用旧顶层窗口交换链绑定；切换 FullScreenMode 会迫使 Unity 销毁并重建整个 DXGI swapchain 对象
            Screen.SetResolution(sw, sh, FullScreenMode.FullScreenWindow);
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            Screen.SetResolution(sw, sh, FullScreenMode.Windowed);
            yield return new WaitForEndOfFrame();
            var hwnd = DesktopWallpaperWin32.FindOwnMainWindow();
            DesktopWallpaperWin32.EnsureDesktopWallpaperStyle(hwnd, IntPtr.Zero, false);
            yield return new WaitForEndOfFrame();
            Screen.SetResolution(sw, sh, FullScreenMode.Windowed);
            yield return new WaitForEndOfFrame();
            DesktopWallpaperWin32.EnsureDesktopWallpaperStyle(hwnd, IntPtr.Zero, false);
            Debug.Log("[DongtianWP] swapchain full recreate done screen=" + Screen.width + "x" + Screen.height);
            _swapchainRebindCo = null;
        }

        private void Update()
        {
            if (_captureMode || _mat == null) return;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            _simTime += dt;

            // 模块推进（时钟暂停只冻结昼夜推进，环境风雾与飘落继续自然呼吸）
            DayNight.Tick(_clockPaused ? 0f : dt);
            Season.Tick(dt, _simTime);
            Weather.Tick(dt, _simTime);
            _frameCount++;
            try
            {
                PollHotkeys();

                Vector2 cursorTarget = Vector2.zero;
                if (_parallaxEnabled)
                {
                    Vector3 mp = Input.mousePosition;
                    if (mp.x >= 0 && mp.x <= Screen.width && mp.y >= 0 && mp.y <= Screen.height)
                        cursorTarget = new Vector2(mp.x / Mathf.Max(1, Screen.width) - 0.5f, mp.y / Mathf.Max(1, Screen.height) - 0.5f) * 2f;
                }
                _parallaxSmooth = Vector2.Lerp(_parallaxSmooth, cursorTarget, 1f - Mathf.Exp(-dt * 3.5f));

                var frame = WallpaperComposer.Compose(Season, DayNight, Weather, Lighting, _simTime, _parallaxEnabled ? _parallaxSmooth : Vector2.zero);
                frame.ScreenAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
                frame.ApplyTo(_mat, _simTime);

                // 视口比例随窗口尺寸更新（裁切由 shader 内 cover 处理，quad 铺满相机即可）
                _quad.localScale = new Vector3((float)Screen.width / Mathf.Max(1, Screen.height), 1f, 1f);

                if (Time.unscaledTime >= _nextIpcCheck)
                {
                    _nextIpcCheck = Time.unscaledTime + 0.25f;
                    PollIpc();
                }
                if (!string.IsNullOrEmpty(_statusPath) && Time.unscaledTime >= _nextStatusWrite)
                {
                    _nextStatusWrite = Time.unscaledTime + 0.4f;
                    WriteStatus();
                }

                // 壁纸层 Z 序与样式看门狗：保持非置顶、置底、鼠标穿透（不主动改前台焦点）
                if (_isDesktop && Time.unscaledTime >= _nextDesktopStyleCheck)
                {
                    _nextDesktopStyleCheck = Time.unscaledTime + 0.5f;
                    var h = DesktopWallpaperWin32.FindOwnMainWindow();
                    DesktopWallpaperWin32.EnsureDesktopWallpaperStyle(h, IntPtr.Zero, false);
                }
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= _nextUpdateErrLog)
                {
                    _nextUpdateErrLog = Time.unscaledTime + 5f;
                    Debug.LogError("[DongtianWP] Update exception: " + ex);
                }
            }
        }

        // ---------------- 热键与 IPC ----------------

        private void PollHotkeys()
        {
            // 全局快捷键（Ctrl+Alt 组合，桌面壁纸模式下无焦点也可用）
            bool ctrl = DesktopWallpaperWin32.IsKeyDown(0x11) || DesktopWallpaperWin32.IsKeyDown(0xA2) || DesktopWallpaperWin32.IsKeyDown(0xA3);
            bool alt = DesktopWallpaperWin32.IsKeyDown(0x12);
            if (ctrl && alt)
            {
                if (ConsumeGlobal(0x31)) { SetSeason(SeasonKind.Spring); }
                if (ConsumeGlobal(0x32)) { SetSeason(SeasonKind.Summer); }
                if (ConsumeGlobal(0x33)) { SetSeason(SeasonKind.Autumn); }
                if (ConsumeGlobal(0x34)) { SetSeason(SeasonKind.Winter); }
                if (ConsumeGlobal(0x35)) { SetSeason(SeasonKind.Auto); }
                if (ConsumeGlobal('Q')) { SetWeather(WeatherPreset.Clear); }
                if (ConsumeGlobal('W')) { SetWeather(WeatherPreset.Breeze); }
                if (ConsumeGlobal('E')) { SetWeather(WeatherPreset.Rain); }
                if (ConsumeGlobal('R')) { SetWeather(WeatherPreset.Storm); }
                if (ConsumeGlobal('T')) { SetWeather(WeatherPreset.Snow); }
                if (ConsumeGlobal('Y')) { SetWeather(WeatherPreset.Mist); }
                if (ConsumeGlobal('A')) { ToggleDayNightCycle(); }
                if (ConsumeGlobal('S')) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.SystemClock; ShowOsd("昼夜：已同步系统真实时间 " + HourText(DayNight.Hour)); }
                if (ConsumeGlobal('L')) { CycleLighting(); }
                if (ConsumeGlobal(0x77)) { SetDesktopMode(!_isDesktop); } // Ctrl+Alt+F8 切预览/桌面壁纸
            }

            // Ctrl+Alt+F9 退出
            if (ctrl && alt && DesktopWallpaperWin32.TryConsumeKey(ref _globalPrev[0x78], 0x78))
            {
                SaveSettings(_settingsPath);
                Application.Quit(0);
                return;
            }

            // 窗口预览模式快捷键
            if (_isDesktop || !Application.isFocused) return;
            if (DesktopWallpaperWin32.TryConsumeKey(ref _keyPrevPanel, 0x70)) _panelVisible = !_panelVisible; // F1
            if (DesktopWallpaperWin32.TryConsumeKey(ref _keyPrevEsc, 0x1B))
            {
                if (_panelVisible) _panelVisible = false; else { SaveSettings(_settingsPath); Application.Quit(0); }
            }
            if (DesktopWallpaperWin32.TryConsumeKey(ref _keyPrevF5, 0x74)) ToggleBorderlessFullscreen(); // F5
            if (DesktopWallpaperWin32.TryConsumeKey(ref _keyPrevF8, 0x77)) SetDesktopMode(true); // F8

            if (Input.GetKeyDown(KeyCode.Alpha1)) SetSeason(SeasonKind.Spring);
            if (Input.GetKeyDown(KeyCode.Alpha2)) SetSeason(SeasonKind.Summer);
            if (Input.GetKeyDown(KeyCode.Alpha3)) SetSeason(SeasonKind.Autumn);
            if (Input.GetKeyDown(KeyCode.Alpha4)) SetSeason(SeasonKind.Winter);
            if (Input.GetKeyDown(KeyCode.Alpha5)) SetSeason(SeasonKind.Auto);
            if (Input.GetKeyDown(KeyCode.Q)) SetWeather(WeatherPreset.Clear);
            if (Input.GetKeyDown(KeyCode.W)) SetWeather(WeatherPreset.Breeze);
            if (Input.GetKeyDown(KeyCode.E)) SetWeather(WeatherPreset.Rain);
            if (Input.GetKeyDown(KeyCode.R)) SetWeather(WeatherPreset.Storm);
            if (Input.GetKeyDown(KeyCode.T)) SetWeather(WeatherPreset.Snow);
            if (Input.GetKeyDown(KeyCode.Y)) SetWeather(WeatherPreset.Mist);
            if (Input.GetKeyDown(KeyCode.A)) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.SystemClock; ShowOsd("同步真实时间 " + HourText(DayNight.Hour)); }
            if (Input.GetKeyDown(KeyCode.S)) ToggleDayNightCycle();
            if (Input.GetKeyDown(KeyCode.Space)) { _clockPaused = !_clockPaused; ShowOsd(_clockPaused ? "昼夜时刻已暂停（环境风雾继续流动）" : "昼夜时刻继续推进"); }
            if (Input.GetKeyDown(KeyCode.LeftBracket)) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = Mathf.Repeat(DayNight.Hour - 0.5f, 24f); ShowOsd("时刻：" + HourText(DayNight.Hour)); }
            if (Input.GetKeyDown(KeyCode.RightBracket)) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = Mathf.Repeat(DayNight.Hour + 0.5f, 24f); ShowOsd("时刻：" + HourText(DayNight.Hour)); }
            if (Input.GetKeyDown(KeyCode.L)) CycleLighting();
            if (Input.GetKeyDown(KeyCode.P)) { _parallaxEnabled = !_parallaxEnabled; ShowOsd("鼠标视差：" + (_parallaxEnabled ? "开" : "关")); }
            if (Input.GetKeyDown(KeyCode.F2)) { SaveSettings(_settingsPath); ShowOsd("已保存当前壁纸设置"); }
        }

        private bool ConsumeGlobal(int vKey)
        {
            int idx = vKey & 0xFF;
            if (idx >= _globalPrev.Length) return false;
            return DesktopWallpaperWin32.TryConsumeKey(ref _globalPrev[idx], vKey);
        }

        private void SetSeason(SeasonKind k)
        {
            Season.Enabled = true;
            Season.Mode = k;
            string label = k == SeasonKind.Spring ? "春 · 樱" : k == SeasonKind.Summer ? "夏 · 竹与紫藤" : k == SeasonKind.Autumn ? "秋 · 银杏" : k == SeasonKind.Winter ? "冬 · 雪梅" : "四季自动流转";
            ShowOsd("四季：" + label);
        }

        private void SetWeather(WeatherPreset p)
        {
            Weather.Enabled = true;
            Weather.ApplyPreset(p);
            string[] names = { "晴 · 万里无云", "清风 · 枝叶摇曳", "细雨/中雨 · 涟漪满廊", "雷雨 · 惊鸿闪电", "飞雪 · 寒天飘絮", "云雾 · 云海漫廊", "自定义" };
            ShowOsd("天气：" + names[(int)p]);
        }

        private void ToggleDayNightCycle()
        {
            DayNight.Enabled = true;
            DayNight.Mode = DayNight.Mode == DayNightMode.Cycle ? DayNightMode.FixedHour : DayNightMode.Cycle;
            ShowOsd(DayNight.Mode == DayNightMode.Cycle ? "昼夜加速流转已开启（约 3 分钟一昼夜）" : "昼夜时刻已定格：" + HourText(DayNight.Hour));
        }

        private void CycleLighting()
        {
            if (!Lighting.Enabled) { Lighting.Enabled = true; Lighting.ApplyStyle(LightingStyle.Full); ShowOsd("光影模块：开启（完整）"); return; }
            if (Lighting.Style == LightingStyle.Full) { Lighting.ApplyStyle(LightingStyle.Soft); ShowOsd("光影模块：柔和"); }
            else if (Lighting.Style == LightingStyle.Soft) { Lighting.ApplyStyle(LightingStyle.Dramatic); ShowOsd("光影模块：戏剧光效"); }
            else { Lighting.Enabled = false; ShowOsd("光影模块：已关闭（模块独立解耦演示）"); }
        }

        private void ToggleBorderlessFullscreen()
        {
            var hwnd = DesktopWallpaperWin32.FindOwnMainWindow();
            _borderlessFull = !_borderlessFull;
            if (hwnd != IntPtr.Zero)
            {
                int sw = Screen.currentResolution.width, sh = Screen.currentResolution.height;
                if (_borderlessFull)
                {
                    DesktopWallpaperWin32.ConfigurePreviewWindow(hwnd, sw, sh, true);
                    Screen.SetResolution(sw, sh, FullScreenMode.Windowed);
                }
                else
                {
                    DesktopWallpaperWin32.DetachToWindow(hwnd, 1280, 720, false);
                    Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
                }
            }
        }

        private void PollIpc()
        {
            if (string.IsNullOrEmpty(_ipcPath) || !File.Exists(_ipcPath)) return;
            string content;
            try
            {
                using (var fs = new FileStream(_ipcPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8)) content = sr.ReadToEnd();
                File.Delete(_ipcPath);
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= _nextIpcErrLog)
                {
                    _nextIpcErrLog = Time.unscaledTime + 10f;
                    Debug.LogWarning("[DongtianWP] PollIpc failed: " + ex.Message);
                }
                return;
            }
            foreach (var raw in content.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                HandleCommandLine(line);
            }
        }

        public void HandleCommandLine(string line)
        {
            var parts = line.Split(new[] { ' ' }, 2);
            string cmd = parts[0].ToLowerInvariant();
            string val = parts.Length > 1 ? parts[1].Trim() : "";
            switch (cmd)
            {
                case "mood": ApplyMoodById(val); break;
                case "season":
                    Season.Enabled = val != "off";
                    if (val == "auto") Season.Mode = SeasonKind.Auto;
                    else if (Enum.TryParse<SeasonKind>(val, true, out var sk) && val != "off") Season.Mode = sk;
                    ShowOsd("四季模块：" + (Season.Enabled ? Season.Mode.ToString() : "已关闭"));
                    break;
                case "time":
                    if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float h))
                    { DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = Mathf.Repeat(h, 24f); }
                    break;
                case "clock": DayNight.Enabled = true; DayNight.Mode = DayNightMode.SystemClock; break;
                case "cycle": DayNight.Enabled = true; DayNight.Mode = DayNightMode.Cycle; break;
                case "daynight": DayNight.Enabled = val != "off"; break;
                case "weather":
                    Weather.Enabled = val != "off";
                    if (val != "off" && Enum.TryParse<WeatherPreset>(val, true, out var wp) && wp != WeatherPreset.Custom) Weather.ApplyPreset(wp);
                    break;
                case "wind": if (TryF(val, out float wv)) { Weather.WindTarget = Mathf.Clamp(wv, -1f, 1f); Weather.MarkCustom(); } break;
                case "rain": if (TryF(val, out float rv)) { Weather.RainTarget = Mathf.Clamp01(rv); Weather.MarkCustom(); } break;
                case "snow": if (TryF(val, out float sv)) { Weather.SnowTarget = Mathf.Clamp01(sv); Weather.MarkCustom(); } break;
                case "mist": if (TryF(val, out float mv)) { Weather.MistTarget = Mathf.Clamp01(mv); Weather.MarkCustom(); } break;
                case "cloud": if (TryF(val, out float cv)) { Weather.CloudTarget = Mathf.Clamp01(cv); Weather.MarkCustom(); } break;
                case "light":
                    if (val == "off") Lighting.Enabled = false;
                    else
                    {
                        Lighting.Enabled = true;
                        if (Enum.TryParse<LightingStyle>(val, true, out var ls)) Lighting.ApplyStyle(ls);
                    }
                    break;
                case "dim": if (TryF(val, out float dv)) Lighting.Dim = Mathf.Clamp(dv, 0f, 0.6f); break;
                case "exposure": if (TryF(val, out float ev)) Lighting.Exposure = Mathf.Clamp(ev, 0.5f, 1.6f); break;
                case "parallax": _parallaxEnabled = val != "off" && val != "0"; break;
                case "panel": _panelVisible = val == "1" || val == "on" || val == "true"; break;
                case "desktop": SetDesktopMode(true); break;
                case "window": SetDesktopMode(false); break;
                case "fullscreen": ToggleBorderlessFullscreen(); break;
                case "simtime": if (TryF(val, out float st)) _simTime = st; break;
                case "screenshot":
                    if (!string.IsNullOrEmpty(val)) StartCoroutine(CaptureScreenTo(val));
                    break;
                case "save": SaveSettings(_settingsPath); break;
                case "quit": SaveSettings(_settingsPath); Application.Quit(0); break;
            }
            // 立即把模块状态推到材质，避免同一帧指令状态读取延迟
            Season.Tick(0.01f, _simTime);
            DayNight.Tick(0f);
            Weather.Tick(0.01f, _simTime);
            WriteStatus();
        }

        private IEnumerator CaptureScreenTo(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("[DongtianWP] screenshot saved: " + path);
        }

        // ---------------- 离线 RT 画廊与单张截图 ----------------

        private IEnumerator RenderRtToPng(string path, int width, int height)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var prevTarget = _cam.targetTexture;
            _cam.targetTexture = rt;
            _quad.localScale = new Vector3((float)width / height, 1f, 1f);
            Season.TickImmediate(_simTime);
            DayNight.Tick(0f);
            Weather.Tick(0f, _simTime, true);
            var frame = WallpaperComposer.Compose(Season, DayNight, Weather, Lighting, _simTime, Vector2.zero);
            frame.ScreenAspect = (float)width / Mathf.Max(1, height);
            frame.ApplyTo(_mat, _simTime);

            yield return null;
            _cam.Render();
            var prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = prevActive;
            _cam.targetTexture = prevTarget;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            rt.Release();
            Destroy(rt);
            Destroy(tex);
            Debug.Log("[DongtianWP] RT shot -> " + path + " (" + width + "x" + height + ")");
        }

        private void ShrinkWindowForCapture()
        {
            var hwnd = DesktopWallpaperWin32.FindOwnMainWindow();
            if (hwnd != IntPtr.Zero)
                DesktopWallpaperWin32.PlaceWindow(hwnd, 8, 8, 320, 180);
        }

        private IEnumerator RunSingleShot(string path, int w, int h, float simTime)
        {
            for (int i = 0; i < 5; i++) yield return null;
            ShrinkWindowForCapture();
            _simTime = simTime;
            yield return RenderRtToPng(path, w, h);
            yield return null;
            Application.Quit(0);
        }

        private sealed class GalleryItem
        {
            public string File, Title, Note;
            public float SimTime = 12f;
            public Action Setup;
        }

        private IEnumerator RunGallery(string dir, int w, int h)
        {
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 5; i++) yield return null;
            ShrinkWindowForCapture();

            // 中性基线（关闭模块时使用的中性参考小时设为 11:30 上午）
            DayNight.ReferenceHour = 11.5f;
            float lightningT = FindLightningTime();

            var items = new List<GalleryItem>();
            void Add(string file, string title, string note, Action fn, float simT = 12f)
            {
                items.Add(new GalleryItem { File = file, Title = title, Note = note, Setup = fn, SimTime = simT });
            }

            Action neutral = () =>
            {
                Season.Enabled = false; Season.TickImmediate(0f);
                DayNight.Enabled = false; DayNight.Hour = 11.5f; DayNight.Tick(0f);
                Weather.Enabled = false; Weather.ApplyPreset(WeatherPreset.Clear);
                Weather.WindTarget = 0f; Weather.MistTarget = 0f; Weather.CloudTarget = 0.15f;
                Weather.SetImmediate();
                Lighting.Enabled = false; Lighting.Dim = 0.04f;
                _parallaxEnabled = false;
            };

            // A. 每个模块单独开启的体验（其余模块全关）
            Add("01_module_season_spring.png", "单模块·四季：春", "仅开四季模块，其余模块全关", () => { neutral(); Season.Enabled = true; Season.SetImmediate(SeasonKind.Spring); });
            Add("02_module_season_summer.png", "单模块·四季：夏", "仅开四季模块（夏竹紫藤）", () => { neutral(); Season.Enabled = true; Season.SetImmediate(SeasonKind.Summer); });
            Add("03_module_season_autumn.png", "单模块·四季：秋", "仅开四季模块（秋银杏红枫）", () => { neutral(); Season.Enabled = true; Season.SetImmediate(SeasonKind.Autumn); });
            Add("04_module_season_winter.png", "单模块·四季：冬", "仅开四季模块（冬雪梅枝）", () => { neutral(); Season.Enabled = true; Season.SetImmediate(SeasonKind.Winter); });

            Add("05_module_daynight_dawn.png", "单模块·昼夜：晨曦 06:30", "仅开昼夜模块，固定 06:30", () => { neutral(); DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = 6.5f; DayNight.Tick(0f); });
            Add("06_module_daynight_noon.png", "单模块·昼夜：正午 12:30", "仅开昼夜模块，固定 12:30", () => { neutral(); DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = 12.5f; DayNight.Tick(0f); });
            Add("07_module_daynight_dusk.png", "单模块·昼夜：黄昏 18:15", "仅开昼夜模块，固定 18:15 绯霞", () => { neutral(); DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = 18.25f; DayNight.Tick(0f); });
            Add("08_module_daynight_night.png", "单模块·昼夜：子夜 00:30", "仅开昼夜模块，固定 00:30 星河满月", () => { neutral(); DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = 0.5f; DayNight.Tick(0f); });

            Add("09_module_weather_rain.png", "单模块·风雨：清雨", "仅开天气模块（中雨 + 微风），无季节无日夜无光束", () => { neutral(); Weather.Enabled = true; Weather.ApplyPreset(WeatherPreset.Rain); Weather.WindTarget = 0.35f; Weather.SetImmediate(); });
            Add("10_module_weather_storm_lightning.png", "单模块·风雨：雷雨闪电", "仅开天气模块（雷雨），定格在闪电照亮云海的一瞬", () => { neutral(); Weather.Enabled = true; Weather.ApplyPreset(WeatherPreset.Storm); Weather.SetImmediate(); }, lightningT);
            Add("11_module_weather_snow.png", "单模块·风雨：飞雪", "仅开天气模块（飞雪 + 微风），中性光照下雪片近景大小层次", () => { neutral(); Weather.Enabled = true; Weather.ApplyPreset(WeatherPreset.Snow); Weather.WindTarget = 0.3f; Weather.SetImmediate(); });
            Add("12_module_weather_mist.png", "单模块·风雨：云海大雾", "仅开天气模块（浓雾 + 缓风）", () => { neutral(); Weather.Enabled = true; Weather.ApplyPreset(WeatherPreset.Mist); Weather.SetImmediate(); });

            Add("13_lighting_off_reference.png", "对照·光影模块关闭", "中午柔光基准（四季春、晴风微风、关闭光影模块）", () => { neutral(); Season.Enabled = true; Season.SetImmediate(SeasonKind.Spring); DayNight.Enabled = true; DayNight.Hour = 12.0f; DayNight.Tick(0f); Weather.Enabled = true; Weather.ApplyPreset(WeatherPreset.Clear); Weather.WindTarget = 0.15f; Weather.SetImmediate(); });
            Add("14_lighting_on_full.png", "对照·光影模块开启", "同样参数开启光影模块：体积光束、地板天空反射、竹影斑驳、光尘", () => { neutral(); Season.Enabled = true; Season.SetImmediate(SeasonKind.Spring); DayNight.Enabled = true; DayNight.Hour = 12.0f; DayNight.Tick(0f); Weather.Enabled = true; Weather.ApplyPreset(WeatherPreset.Clear); Weather.WindTarget = 0.15f; Weather.SetImmediate(); Lighting.Enabled = true; Lighting.ApplyStyle(LightingStyle.Dramatic); Lighting.Dim = 0.04f; });

            // B. 八套意境组合（四模块协同）
            foreach (var mood in MoodLibrary.All)
            {
                var captured = mood;
                Add("mood_" + captured.Id + ".png", "组合·" + captured.Name, captured.Desc, () =>
                {
                    MoodLibrary.Apply(captured, Season, DayNight, Weather, Lighting);
                    _currentMoodName = captured.Name; _currentMoodId = captured.Id;
                }, 12f);
            }

            var manifest = new StringBuilder();
            manifest.Append("{\n  \"resolution\": \"").Append(w).Append('x').Append(h).Append("\",\n  \"items\": [\n");
            for (int i = 0; i < items.Count; i++)
            {
                items[i].Setup();
                _simTime = items[i].SimTime;
                Weather.Tick(0f, _simTime, true);
                string path = Path.Combine(dir, items[i].File);
                yield return RenderRtToPng(path, w, h);
                manifest.Append("    {\"file\": \"").Append(items[i].File)
                    .Append("\", \"title\": \"").Append(items[i].Title)
                    .Append("\", \"note\": \"").Append(items[i].Note).Append("\"}");
                if (i < items.Count - 1) manifest.Append(',');
                manifest.Append("\n");
            }
            manifest.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(dir, "gallery.json"), manifest.ToString(), new UTF8Encoding(false));
            Debug.Log("[DongtianWP] gallery complete count=" + items.Count + " lightningT=" + lightningT.ToString("F2", CultureInfo.InvariantCulture));
            Application.Quit(0);
        }

        private static float FindLightningTime()
        {
            var probe = new WeatherModule();
            probe.ApplyPreset(WeatherPreset.Storm);
            probe.SetImmediate();
            for (float t = 1f; t < 60f; t += 0.01f)
            {
                probe.Tick(0.01f, t);
                if (probe.Lightning > 0.85f) return t;
            }
            return 12f;
        }

        // ---------------- 状态与配置持久化 ----------------

        private void WriteStatus()
        {
            if (string.IsNullOrEmpty(_statusPath)) return;
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\"desktop\":").Append(_isDesktop ? "true" : "false")
                    .Append(",\"panel\":").Append(_panelVisible ? "true" : "false")
                    .Append(",\"frames\":").Append(_frameCount)
                    .Append(",\"hour\":").Append(DayNight.Hour.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(",\"effectiveHour\":").Append(DayNight.EffectiveHour.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(",\"dayNightMode\":\"").Append(DayNight.Mode).Append('"')
                    .Append(",\"dayNightEnabled\":").Append(DayNight.Enabled ? "true" : "false")
                    .Append(",\"seasonEnabled\":").Append(Season.Enabled ? "true" : "false")
                    .Append(",\"seasonMode\":\"").Append(Season.Mode).Append('"')
                    .Append(",\"weatherEnabled\":").Append(Weather.Enabled ? "true" : "false")
                    .Append(",\"weatherPreset\":\"").Append(Weather.Preset).Append('"')
                    .Append(",\"wind\":").Append(Weather.GustWind.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(",\"rain\":").Append(Weather.Rain.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(",\"mood\":\"").Append(_currentMoodName).Append('"')
                    .Append(",\"screenW\":").Append(Screen.width)
                    .Append(",\"screenH\":").Append(Screen.height)
                    .Append('}');
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_statusPath)));
                File.WriteAllText(_statusPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= _nextWriteErrLog)
                {
                    _nextWriteErrLog = Time.unscaledTime + 10f;
                    Debug.LogWarning("[DongtianWP] WriteStatus failed: " + ex.Message + " path=" + _statusPath);
                }
            }
        }

        private static string DefaultSettingsPath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(root, "FuXuan", "DongtianWallpaper", "settings.cfg");
        }

        public void SaveSettings(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string[] lines =
                {
                    "season.enabled=" + (Season.Enabled ? "1" : "0"),
                    "season.mode=" + Season.Mode,
                    "season.autoSec=" + Season.AutoSeasonSeconds.ToString("F1", CultureInfo.InvariantCulture),
                    "daynight.enabled=" + (DayNight.Enabled ? "1" : "0"),
                    "daynight.mode=" + DayNight.Mode,
                    "daynight.hour=" + DayNight.Hour.ToString("F3", CultureInfo.InvariantCulture),
                    "daynight.cycleSec=" + DayNight.CycleSecondsPerDay.ToString("F1", CultureInfo.InvariantCulture),
                    "weather.enabled=" + (Weather.Enabled ? "1" : "0"),
                    "weather.preset=" + Weather.Preset,
                    "weather.wind=" + Weather.WindTarget.ToString("F3", CultureInfo.InvariantCulture),
                    "weather.rain=" + Weather.RainTarget.ToString("F3", CultureInfo.InvariantCulture),
                    "weather.snow=" + Weather.SnowTarget.ToString("F3", CultureInfo.InvariantCulture),
                    "weather.mist=" + Weather.MistTarget.ToString("F3", CultureInfo.InvariantCulture),
                    "weather.cloud=" + Weather.CloudTarget.ToString("F3", CultureInfo.InvariantCulture),
                    "light.enabled=" + (Lighting.Enabled ? "1" : "0"),
                    "light.style=" + Lighting.Style,
                    "light.rays=" + Lighting.GodRays.ToString("F3", CultureInfo.InvariantCulture),
                    "light.lamp=" + Lighting.LampGlow.ToString("F3", CultureInfo.InvariantCulture),
                    "light.reflect=" + Lighting.Reflection.ToString("F3", CultureInfo.InvariantCulture),
                    "light.dapple=" + Lighting.Dapple.ToString("F3", CultureInfo.InvariantCulture),
                    "light.motes=" + Lighting.Motes.ToString("F3", CultureInfo.InvariantCulture),
                    "light.parallax=" + Lighting.Parallax.ToString("F3", CultureInfo.InvariantCulture),
                    "light.dim=" + Lighting.Dim.ToString("F3", CultureInfo.InvariantCulture),
                    "light.exposure=" + Lighting.Exposure.ToString("F3", CultureInfo.InvariantCulture),
                };
                File.WriteAllLines(path, lines, new UTF8Encoding(false));
            }
            catch (Exception e) { Debug.LogWarning("[DongtianWP] save failed: " + e.Message); }
        }

        private void LoadSettings(string path, bool forceDefault)
        {
            if (!File.Exists(path)) return;
            try
            {
                var kv = new Dictionary<string, string>();
                foreach (var l in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = l.IndexOf('=');
                    if (eq > 0) kv[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
                }
                string S(string k) { string v; return kv.TryGetValue(k, out v) ? v : null; }
                if (S("season.enabled") != null) Season.Enabled = S("season.enabled") == "1";
                if (S("season.mode") != null && Enum.TryParse<SeasonKind>(S("season.mode"), out var sm)) Season.Mode = sm;
                if (TryF(S("season.autoSec"), out float asv)) Season.AutoSeasonSeconds = asv;
                if (S("daynight.enabled") != null) DayNight.Enabled = S("daynight.enabled") == "1";
                if (S("daynight.mode") != null && Enum.TryParse<DayNightMode>(S("daynight.mode"), out var dm)) DayNight.Mode = dm;
                if (TryF(S("daynight.hour"), out float hv)) DayNight.Hour = hv;
                if (TryF(S("daynight.cycleSec"), out float csv)) DayNight.CycleSecondsPerDay = csv;
                DayNight.Tick(0f);
                Season.SetImmediate(Season.Mode);

                if (S("weather.enabled") != null) Weather.Enabled = S("weather.enabled") == "1";
                if (S("weather.preset") != null && Enum.TryParse<WeatherPreset>(S("weather.preset"), out var wp) && wp != WeatherPreset.Custom) Weather.ApplyPreset(wp);
                if (TryF(S("weather.wind"), out float w1)) Weather.WindTarget = w1;
                if (TryF(S("weather.rain"), out float w2)) Weather.RainTarget = w2;
                if (TryF(S("weather.snow"), out float w3)) Weather.SnowTarget = w3;
                if (TryF(S("weather.mist"), out float w4)) Weather.MistTarget = w4;
                if (TryF(S("weather.cloud"), out float w5)) Weather.CloudTarget = w5;
                Weather.SetImmediate();

                if (S("light.enabled") != null) Lighting.Enabled = S("light.enabled") == "1";
                if (S("light.style") != null && Enum.TryParse<LightingStyle>(S("light.style"), out var ls)) Lighting.ApplyStyle(ls);
                if (TryF(S("light.rays"), out float l1)) Lighting.GodRays = l1;
                if (TryF(S("light.lamp"), out float l2)) Lighting.LampGlow = l2;
                if (TryF(S("light.reflect"), out float l3)) Lighting.Reflection = l3;
                if (TryF(S("light.dapple"), out float l4)) Lighting.Dapple = l4;
                if (TryF(S("light.motes"), out float l5)) Lighting.Motes = l5;
                if (TryF(S("light.parallax"), out float l6)) Lighting.Parallax = l6;
                if (TryF(S("light.dim"), out float l7)) Lighting.Dim = l7;
                if (TryF(S("light.exposure"), out float l8)) Lighting.Exposure = l8;
            }
            catch (Exception e) { Debug.LogWarning("[DongtianWP] config parse skipped: " + e.Message); }
        }

        private void OnApplicationQuit()
        {
            if (!_captureMode && _saveOnExit) SaveSettings(_settingsPath);
        }

        // ---------------- CLI 解析 ----------------

        private void ApplyMoodById(string id)
        {
            var m = MoodLibrary.Find(id);
            if (m == null) { Debug.LogWarning("[DongtianWP] unknown mood " + id); return; }
            MoodLibrary.Apply(m, Season, DayNight, Weather, Lighting);
            _currentMoodName = m.Name;
            _currentMoodId = m.Id;
        }

        private void ApplyCliOverrides(string[] args, ref string cliMode, ref bool fullscreenFlag, ref bool panelFlag,
            ref bool explicitDesktop, ref bool noParallax, ref string shotPath, ref string galleryDir,
            ref int reqW, ref int reqH, ref float shotSimTime, ref int fps)
        {
            string S(string k) { return ArgValue(args, k); }
            if (S("--mode") != null) { cliMode = S("--mode").ToLowerInvariant(); explicitDesktop = cliMode == "desktop"; }
            if (HasArg(args, "--fullscreen")) fullscreenFlag = true;
            if (S("--panel") == "1") panelFlag = true;
            if (HasArg(args, "--no-parallax")) noParallax = true;
            shotPath = S("--shot");
            galleryDir = S("--gallery");
            if (S("--width") != null) int.TryParse(S("--width"), out reqW);
            if (S("--height") != null) int.TryParse(S("--height"), out reqH);
            if (S("--simtime") != null) float.TryParse(S("--simtime"), NumberStyles.Float, CultureInfo.InvariantCulture, out shotSimTime);
            if (S("--fps") != null) int.TryParse(S("--fps"), out fps);
            if (reqW < 320) reqW = 1920;
            if (reqH < 180) reqH = 1080;

            if (S("--season") != null)
            {
                string v = S("--season").ToLowerInvariant();
                if (v == "off") Season.Enabled = false;
                else
                {
                    Season.Enabled = true;
                    if (v == "auto") Season.Mode = SeasonKind.Auto;
                    else if (Enum.TryParse<SeasonKind>(v, true, out var sk)) Season.Mode = sk;
                    Season.SetImmediate(Season.Mode);
                }
            }
            if (S("--time") != null && TryF(S("--time"), out float th)) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = th; DayNight.Tick(0f); }
            if (HasArg(args, "--clock")) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.SystemClock; DayNight.Tick(0f); }
            if (HasArg(args, "--cycle")) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.Cycle; }
            if (S("--dayspeed") != null && TryF(S("--dayspeed"), out float ds)) DayNight.CycleSecondsPerDay = Mathf.Max(10f, ds);
            if (S("--season-speed") != null && TryF(S("--season-speed"), out float ss)) Season.AutoSeasonSeconds = Mathf.Max(10f, ss);
            if (S("--weather") != null)
            {
                string v = S("--weather").ToLowerInvariant();
                if (v == "off") Weather.Enabled = false;
                else
                {
                    Weather.Enabled = true;
                    if (Enum.TryParse<WeatherPreset>(v, true, out var wp) && wp != WeatherPreset.Custom) Weather.ApplyPreset(wp);
                }
                Weather.SetImmediate();
            }
            if (S("--wind") != null && TryF(S("--wind"), out float wv)) { Weather.WindTarget = Mathf.Clamp(wv, -1f, 1f); Weather.MarkCustom(); Weather.SetImmediate(); }
            if (S("--rain") != null && TryF(S("--rain"), out float rv)) { Weather.RainTarget = Mathf.Clamp01(rv); Weather.MarkCustom(); Weather.SetImmediate(); }
            if (S("--snow") != null && TryF(S("--snow"), out float sv)) { Weather.SnowTarget = Mathf.Clamp01(sv); Weather.MarkCustom(); Weather.SetImmediate(); }
            if (S("--mist") != null && TryF(S("--mist"), out float mv)) { Weather.MistTarget = Mathf.Clamp01(mv); Weather.MarkCustom(); Weather.SetImmediate(); }
            if (S("--cloud") != null && TryF(S("--cloud"), out float cv)) { Weather.CloudTarget = Mathf.Clamp01(cv); Weather.MarkCustom(); Weather.SetImmediate(); }
            if (S("--light") != null)
            {
                string v = S("--light").ToLowerInvariant();
                if (v == "off") Lighting.Enabled = false;
                else { Lighting.Enabled = true; if (Enum.TryParse<LightingStyle>(v, true, out var ls)) Lighting.ApplyStyle(ls); }
            }
            if (S("--dim") != null && TryF(S("--dim"), out float dv)) Lighting.Dim = Mathf.Clamp(dv, 0f, 0.6f);
            if (S("--exposure") != null && TryF(S("--exposure"), out float ev)) Lighting.Exposure = Mathf.Clamp(ev, 0.5f, 1.6f);
        }

        private static bool TryF(string s, out float v) { return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v); }
        private static bool HasArg(string[] args, string name) { foreach (var a in args) if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true; return false; }
        private static string ArgValue(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }
        private static string HourText(float h)
        {
            int hh = Mathf.FloorToInt(Mathf.Repeat(h, 24f));
            int mm = Mathf.FloorToInt((Mathf.Repeat(h, 24f) - hh) * 60f);
            return hh.ToString("00") + ":" + mm.ToString("00");
        }
        private void ShowOsd(string text) { _osdText = text; _osdUntil = Time.unscaledTime + 3.0f; }

        // ---------------- IMGUI 中文控制面板（预览模式 F1） ----------------

        private Font _uiFont;
        private GUIStyle _titleStyle, _subStyle, _textStyle, _btnStyle, _activeBtnStyle, _smallStyle;
        private Texture2D _whiteTex;
        private bool _stylesReady;

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;
            _whiteTex = new Texture2D(1, 1);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();

            Font font = null;
            try { font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "DengXian", "Arial" }, 14); } catch { }
            _uiFont = font;

            GUIStyle Make(int size, FontStyle st, Color col, TextAnchor anchor = TextAnchor.MiddleLeft)
            {
                var g = new GUIStyle { font = font, fontSize = size, fontStyle = st, alignment = anchor, richText = false, wordWrap = false };
                g.normal.textColor = col;
                g.hover.textColor = col;
                g.active.textColor = col;
                return g;
            }
            _titleStyle = Make(17, FontStyle.Bold, new Color(0.99f, 0.88f, 0.65f));
            _subStyle = Make(13, FontStyle.Bold, new Color(0.88f, 0.80f, 1.0f));
            _textStyle = Make(13, FontStyle.Normal, new Color(0.94f, 0.94f, 0.98f));
            _smallStyle = Make(11, FontStyle.Normal, new Color(0.72f, 0.73f, 0.82f));
            _btnStyle = Make(12, FontStyle.Normal, new Color(0.92f, 0.92f, 0.97f), TextAnchor.MiddleCenter);
            _activeBtnStyle = Make(12, FontStyle.Bold, new Color(1.0f, 0.90f, 0.62f), TextAnchor.MiddleCenter);
        }

        private void DrawRect(Rect r, Color c)
        {
            var prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _whiteTex);
            GUI.color = prev;
        }

        private bool Btn(Rect r, string label, bool active = false)
        {
            Color bg = active ? new Color(0.36f, 0.25f, 0.50f, 0.95f) : new Color(0.16f, 0.16f, 0.25f, 0.92f);
            if (r.Contains(Event.current.mousePosition)) bg = new Color(bg.r + 0.08f, bg.g + 0.07f, bg.b + 0.08f, 0.98f);
            DrawRect(r, bg);
            GUI.Label(r, label, active ? _activeBtnStyle : _btnStyle);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private float SliderRow(float x, ref float y, float w, string label, float val, float min, float max, string fmt = "0.00")
        {
            GUI.Label(new Rect(x, y, w * 0.64f, 20), label, _textStyle);
            GUI.Label(new Rect(x + w * 0.64f, y, w * 0.36f, 20), val.ToString(fmt, CultureInfo.InvariantCulture), _textStyle);
            y += 20;
            DrawRect(new Rect(x + 2, y + 8, w - 4, 2), new Color(0.4f, 0.36f, 0.55f, 0.8f));
            float nv = GUI.HorizontalSlider(new Rect(x + 2, y, w - 4, 18), val, min, max);
            y += 24;
            return nv;
        }

        private void ToggleRow(float x, ref float y, float w, string label, bool val)
        {
            if (Btn(new Rect(x, y, w, 24), label + "：" + (val ? "开启" : "已关闭（解耦）"), val)) val = !val;
            y += 29;
        }

        private void OnGUI()
        {
            if (_captureMode || _mat == null) return;
            EnsureStyles();

            // 桌面模式或键操作后的淡出的轻提示
            if (Time.unscaledTime < _osdUntil && !string.IsNullOrEmpty(_osdText))
            {
                float remain = _osdUntil - Time.unscaledTime;
                float alpha = Mathf.Clamp01(remain / 0.8f);
                string txt = _osdText;
                float wBox = Mathf.Clamp(txt.Length * 14f + 40f, 260f, Screen.width * 0.7f);
                Rect r = new Rect((Screen.width - wBox) * 0.5f, 20f, wBox, 34f);
                DrawRect(r, new Color(0.10f, 0.09f, 0.18f, 0.72f * alpha));
                var st = new GUIStyle(_textStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
                var c = st.normal.textColor; c.a = alpha; st.normal.textColor = c;
                GUI.Label(r, txt, st);
            }

            if (_isDesktop || !_panelVisible) return;

            // 防背后透明窗口误穿透：面板区域在窗口模式下是普通窗口，可直接点击
            float panelW = Mathf.Min(Screen.width - 24f, 1240f);
            float panelH = Mathf.Min(Screen.height - 24f, 560f);
            float px = 12f, py = 12f;
            DrawRect(new Rect(px - 2, py - 2, panelW + 4, panelH + 4), new Color(0.76f, 0.62f, 0.92f, 0.35f));
            DrawRect(new Rect(px, py, panelW, panelH), new Color(0.09f, 0.08f, 0.15f, 0.91f));

            GUI.Label(new Rect(px + 16, py + 10, 700, 26), "洞天壁纸 · 四季 / 昼夜 / 风雨 / 光影 解耦实验室", _titleStyle);
            GUI.Label(new Rect(px + panelW - 370, py + 13, 250, 22), "当前意境：" + _currentMoodName, _subStyle);
            if (Btn(new Rect(px + panelW - 116, py + 10, 102, 26), "收起面板 F1")) _panelVisible = false;

            float colW = (panelW - 60f) / 4f;
            float top = py + 44f;

            // ① 四季
            float x1 = px + 14f, y1 = top;
            ToggleRow(x1, ref y1, colW, "① 四季模块", Season.Enabled);
            string[] sNames = { "春", "夏", "秋", "冬", "自动" };
            SeasonKind[] sVals = { SeasonKind.Spring, SeasonKind.Summer, SeasonKind.Autumn, SeasonKind.Winter, SeasonKind.Auto };
            for (int i = 0; i < 5; i++)
            {
                float bw = (colW - 24f) / 5f;
                bool act = Season.Mode == sVals[i] && Season.Enabled;
                if (Btn(new Rect(x1 + i * (bw + 6f), y1, bw, 26), sNames[i], act))
                {
                    Season.Enabled = true; Season.Mode = sVals[i]; _currentMoodName = "四季单模块预览";
                    if (sVals[i] != SeasonKind.Auto) Season.SetImmediate(sVals[i]);
                }
            }
            y1 += 32;
            Season.AutoSeasonSeconds = SliderRow(x1, ref y1, colW, "自动换季时长(秒/季)", Season.AutoSeasonSeconds, 20f, 240f, "0");
            GUI.Label(new Rect(x1, y1, colW, 20), "季节权重（粉=春 绿=夏 金=秋 蓝=冬）", _smallStyle);
            y1 += 20;
            DrawRect(new Rect(x1, y1, colW * Season.Weights.x, 8), new Color(1f, 0.55f, 0.70f));
            DrawRect(new Rect(x1 + colW * Season.Weights.x, y1, colW * Season.Weights.y, 8), new Color(0.45f, 0.85f, 0.50f));
            DrawRect(new Rect(x1 + colW * (Season.Weights.x + Season.Weights.y), y1, colW * Season.Weights.z, 8), new Color(0.98f, 0.72f, 0.22f));
            DrawRect(new Rect(x1 + colW * (Season.Weights.x + Season.Weights.y + Season.Weights.z), y1, colW * Season.Weights.w, 8), new Color(0.55f, 0.75f, 1.0f));
            y1 += 16;
            GUI.Label(new Rect(x1, y1, colW, 36), "关掉后垂枝与季节飘落隐去", _smallStyle);

            // ② 昼夜
            float x2 = x1 + colW + 10f, y2 = top;
            ToggleRow(x2, ref y2, colW, "② 昼夜模块", DayNight.Enabled);
            DayNightMode[] dModes = { DayNightMode.FixedHour, DayNightMode.SystemClock, DayNightMode.Cycle };
            string[] dNames = { "固定时刻", "真实时钟", "加速流转" };
            for (int i = 0; i < 3; i++)
            {
                float bw = (colW - 16f) / 3f;
                bool act = DayNight.Mode == dModes[i] && DayNight.Enabled;
                if (Btn(new Rect(x2 + i * (bw + 8f), y2, bw, 26), dNames[i], act))
                {
                    DayNight.Enabled = true; DayNight.Mode = dModes[i]; _currentMoodName = "昼夜单模块预览";
                }
            }
            y2 += 32;
            float newHour = SliderRow(x2, ref y2, colW, "当前时刻 " + HourText(DayNight.Hour), DayNight.Hour, 0f, 24f, "0.00");
            if (Mathf.Abs(newHour - DayNight.Hour) > 0.001f) { DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = Mathf.Repeat(newHour, 24f); _currentMoodName = "昼夜单模块预览"; }
            DayNight.CycleSecondsPerDay = SliderRow(x2, ref y2, colW, "一昼夜秒数", DayNight.CycleSecondsPerDay, 30f, 600f, "0");
            float bw3 = (colW - 18f) / 4f;
            string[] hNames = { "晨曦", "正午", "黄昏", "子夜" };
            float[] hVals = { 6.5f, 12.5f, 18.2f, 0.3f };
            for (int i = 0; i < 4; i++)
            {
                if (Btn(new Rect(x2 + i * (bw3 + 6f), y2, bw3, 25), hNames[i]))
                {
                    DayNight.Enabled = true; DayNight.Mode = DayNightMode.FixedHour; DayNight.Hour = hVals[i];
                }
            }
            y2 += 30;
            if (Btn(new Rect(x2, y2, colW, 25), _clockPaused ? "继续昼夜时钟（空格）" : "暂停昼夜时刻（环境继续呼吸）", _clockPaused))
                _clockPaused = !_clockPaused;

            // ③ 风雨
            float x3 = x2 + colW + 10f, y3 = top;
            ToggleRow(x3, ref y3, colW, "③ 风雨天气模块", Weather.Enabled);
            WeatherPreset[] wPres = { WeatherPreset.Clear, WeatherPreset.Breeze, WeatherPreset.Rain, WeatherPreset.Storm, WeatherPreset.Snow, WeatherPreset.Mist };
            string[] wNames = { "晴", "微风", "中雨", "雷雨", "飞雪", "云雾" };
            for (int i = 0; i < 6; i++)
            {
                int row = i / 3, c = i % 3;
                float bw = (colW - 14f) / 3f;
                bool act = Weather.Preset == wPres[i] && Weather.Enabled;
                if (Btn(new Rect(x3 + c * (bw + 7f), y3 + row * 30f, bw, 25), wNames[i], act))
                {
                    Weather.Enabled = true; Weather.ApplyPreset(wPres[i]); _currentMoodName = "天气单模块预览";
                }
            }
            y3 += 64;
            float wv = SliderRow(x3, ref y3, colW, "风向风力(负向右/正向室内吹)", Weather.WindTarget, -1f, 1f);
            float rv = SliderRow(x3, ref y3, colW, "雨量", Weather.RainTarget, 0f, 1f);
            float sv = SliderRow(x3, ref y3, colW, "雪量", Weather.SnowTarget, 0f, 1f);
            float mv = SliderRow(x3, ref y3, colW, "雾霭浓度", Weather.MistTarget, 0f, 1f);
            float cv = SliderRow(x3, ref y3, colW, "云量(遮星月)", Weather.CloudTarget, 0f, 1f);
            if (Mathf.Abs(wv - Weather.WindTarget) > 1e-4f || Mathf.Abs(rv - Weather.RainTarget) > 1e-4f ||
                Mathf.Abs(sv - Weather.SnowTarget) > 1e-4f || Mathf.Abs(mv - Weather.MistTarget) > 1e-4f ||
                Mathf.Abs(cv - Weather.CloudTarget) > 1e-4f)
            {
                Weather.WindTarget = wv; Weather.RainTarget = rv; Weather.SnowTarget = sv; Weather.MistTarget = mv; Weather.CloudTarget = cv;
                Weather.MarkCustom();
            }

            // ④ 光影
            float x4 = x3 + colW + 10f, y4 = top;
            ToggleRow(x4, ref y4, colW, "④ 光影模块", Lighting.Enabled);
            LightingStyle[] lStyles = { LightingStyle.Full, LightingStyle.Soft, LightingStyle.Dramatic };
            string[] lNames = { "完整", "柔和", "戏剧" };
            for (int i = 0; i < 3; i++)
            {
                float bw = (colW - 16f) / 3f;
                bool act = Lighting.Style == lStyles[i] && Lighting.Enabled;
                if (Btn(new Rect(x4 + i * (bw + 8f), y4, bw, 26), lNames[i], act))
                {
                    Lighting.Enabled = true; Lighting.ApplyStyle(lStyles[i]); _currentMoodName = "光影单模块预览";
                }
            }
            y4 += 32;
            float gRays = SliderRow(x4, ref y4, colW, "体积光束(丁达尔)", Lighting.GodRays, 0f, 1f);
            float gLamp = SliderRow(x4, ref y4, colW, "灯笼暖光光池", Lighting.LampGlow, 0f, 1.5f);
            float gRef = SliderRow(x4, ref y4, colW, "漆面天空反射", Lighting.Reflection, 0f, 1f);
            float gDap = SliderRow(x4, ref y4, colW, "竹影叶影斑驳", Lighting.Dapple, 0f, 1f);
            float gMot = SliderRow(x4, ref y4, colW, "浮尘与微光", Lighting.Motes, 0f, 1f);
            float gPar = SliderRow(x4, ref y4, colW, "鼠标景深视差", Lighting.Parallax, 0f, 1.5f);
            float gDim = SliderRow(x4, ref y4, colW, "图标可读性压暗", Lighting.Dim, 0f, 0.5f);
            if (Mathf.Abs(gRays - Lighting.GodRays) > 1e-4f || Mathf.Abs(gLamp - Lighting.LampGlow) > 1e-4f ||
                Mathf.Abs(gRef - Lighting.Reflection) > 1e-4f || Mathf.Abs(gDap - Lighting.Dapple) > 1e-4f ||
                Mathf.Abs(gMot - Lighting.Motes) > 1e-4f || Mathf.Abs(gPar - Lighting.Parallax) > 1e-4f ||
                Mathf.Abs(gDim - Lighting.Dim) > 1e-4f)
            {
                Lighting.GodRays = gRays; Lighting.LampGlow = gLamp; Lighting.Reflection = gRef;
                Lighting.Dapple = gDap; Lighting.Motes = gMot; Lighting.Parallax = gPar; Lighting.Dim = gDim;
            }

            // 底部：意境组合 + 桌面壁纸切换 + 快捷键说明
            float bottomY = py + panelH - 128f;
            GUI.Label(new Rect(px + 14, bottomY - 4, 600, 22), "意境组合（一键搭配四个模块，之后仍可单独微调任意模块）", _subStyle);
            for (int i = 0; i < MoodLibrary.All.Length; i++)
            {
                int row = i / 4, c = i % 4;
                float bw = (panelW - 44f) / 4f;
                var m = MoodLibrary.All[i];
                bool act = _currentMoodId == m.Id;
                if (Btn(new Rect(px + 14 + c * (bw + 6f), bottomY + 20f + row * 30f, bw, 25), m.Name, act))
                {
                    MoodLibrary.Apply(m, Season, DayNight, Weather, Lighting);
                    _currentMoodName = m.Name; _currentMoodId = m.Id;
                }
            }
            float footY = bottomY + 84f;
            GUI.Label(new Rect(px + 14, footY, panelW - 480, 38),
                "快捷键：1-4季节 / 5自动季节 · Q W E R T Y 晴/风/雨/雷雨/雪/雾 · [ ] 调时刻 · A 真实时钟 · S 昼夜流转 · L 光影风格 · 空格 时钟暂停", _smallStyle);
            if (Btn(new Rect(px + panelW - 462, footY, 146, 30), "铺为桌面壁纸 F8", _isDesktop)) SetDesktopMode(true);
            if (Btn(new Rect(px + panelW - 310, footY, 100, 30), "全屏预览 F5")) ToggleBorderlessFullscreen();
            if (Btn(new Rect(px + panelW - 204, footY, 92, 30), "保存 F2")) { SaveSettings(_settingsPath); ShowOsd("已保存当前壁纸设置"); }
            if (Btn(new Rect(px + panelW - 106, footY, 92, 30), "退出壁纸", false)) { SaveSettings(_settingsPath); Application.Quit(0); }
        }

    }
}
