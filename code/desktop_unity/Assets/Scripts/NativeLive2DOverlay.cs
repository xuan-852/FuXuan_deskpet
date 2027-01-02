using System;
using System.Runtime.InteropServices;
using FuXuanPet.Core.Perception;
using UnityEngine;

/// <summary>Win32 layered, click-through presentation. Daily 3D follows the player clock.</summary>
public class NativeLive2DOverlay : MonoBehaviour
{
#if FX_NEXT
    // Last completed presentation, identified by renderer frame. No captured pixels.
    internal struct Cost
    {
        public int frame, width, height, spans;
        public float readMs, convertMs, clipMs, windowMs, presentMs;
    }
    internal Cost LastPresent;
    private double _readAt, _convertedAt, _clippedAt, _windowAt;
#endif

    // Little-endian Windows: RGBA32 bytes are 0xAABBGGRR. The character RT
    // already has premultiplied alpha. Flip rows and exchange R/B in one pass,
    // preserving alpha for both UpdateLayeredWindow and cursor hit testing.
    private static int SwapRB(int p) =>
        (p & unchecked((int)0xff00ff00)) | ((p & 255) << 16) | ((p >> 16) & 255);

    private static void ToTopDownBgra(int[] pixels, int width, int height)
    {
        for (int y = 0; y < height / 2; y++)
        {
            int a = y * width, b = (height - 1 - y) * width;
            for (int end = a + width; a < end; a++, b++)
            {
                int bottom = pixels[a];
                pixels[a] = SwapRB(pixels[b]);
                pixels[b] = SwapRB(bottom);
            }
        }
        if ((height & 1) != 0)
            for (int i = height / 2 * width, end = i + width; i < end; i++)
                pixels[i] = SwapRB(pixels[i]);
    }

    // RGNDATAHEADER followed by sorted, non-overlapping RECTs. Clip away
    // only zero coverage. Even a black pixel with alpha=1 belongs to the layer.
    private static int[] BuildAlphaRegion(int[] bgra, int width, int height, int left, int right, int[] data)
    {
        const int header = 8;
        if (data == null) data = new int[header + 4 * height];
        int next = header, minX = right, minY = height, maxX = left, maxY = 0;
        for (int y = 0; y < height; y++)
        {
            int row = y * width, x = left;
            while (x < right)
            {
                while (x < right && (uint)bgra[row + x] < 0x01000000u) x++;
                if (x == right) break;
                int start = x++;
                while (x < right && (uint)bgra[row + x] >= 0x01000000u) x++;
                if (next + 4 > data.Length) Array.Resize(ref data, data.Length * 2);
                data[next++] = start;
                data[next++] = y;
                data[next++] = x;
                data[next++] = y + 1;
                minX = Math.Min(minX, start);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = y + 1;
            }
        }
        data[0] = header * sizeof(int);
        data[1] = 1; // RDH_RECTANGLES
        data[2] = (next - header) / 4;
        data[3] = (next - header) * sizeof(int);
        data[4] = next == header ? 0 : minX;
        data[5] = next == header ? 0 : minY;
        data[6] = next == header ? 0 : maxX;
        data[7] = maxY;
        return data;
    }

#if !UNITY_EDITOR
    internal event Action<long, DesktopRect, DesktopRect> G0SurfacePresented;
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out DesktopRect rect);
    private const string ClassName = "FuXuanNativeLive2DOverlay";
    private const uint WS_POPUP = 0x80000000, WS_VISIBLE = 0x10000000;
    private const uint WS_EX_LAYERED = 0x00080000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000, ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
    private const int WM_NCHITTEST = 0x0084, WM_DESTROY = 0x0002, HTTRANSPARENT = -1;
    private const float TargetFrameRate = 45f;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WNDCLASS { public uint style; public WndProc proc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName; [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }
    private delegate IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassW(ref WNDCLASS wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr ExtCreateRegion(IntPtr transform, int bytes, [In] int[] data);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT dst, ref SIZE size, IntPtr hdcSrc, ref POINT src, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool DeleteObject(IntPtr obj);
    private static bool s_registered; private static WndProc s_proc;
    private IntPtr _hwnd, _dc, _bitmap, _oldBitmap, _bits;
    private int _width, _height;
    private bool _premultipliedAlpha;
    private int[] _dailyBgra;
    private bool DailyCharacter => DailyMotion.Enabled && _premultipliedAlpha && G0SurfacePresented != null;
    private float PresentationLimit => DailyCharacter ? Application.targetFrameRate : TargetFrameRate;
    private RenderTexture _source; private Rect _screenRect; private Texture2D _readback; private byte[] _bgraBuffer;
    private RenderTexture _g0MarkedSource;
    private long _g0MarkedToken;
    private float _nextFrame, _lastSuccessfulPresentAt = -1f; private bool _visibleDiagnosticLogged, _failed; private string _lastFailure = "";

    private int _retries;
    private float _retryAt;
    private bool _clipDesktop;
    private int _clipLeft, _clipRight;
    private int _appliedClipLeft = -1, _appliedClipRight = -1;
    private int _presentedX, _presentedY;
    private int[] _alphaRegion;
    private bool _shaped, _revealAfterPresent;
#if FX_DAILY
    private bool? _retainSurface;
#endif
    private static int s_displayGeneration;
    private int _displayGeneration;
    private const uint WM_DISPLAYCHANGE = 0x007E, WM_DWMCOMPOSITIONCHANGED = 0x031E;
    private const uint WM_POWERBROADCAST = 0x0218, PBT_APMRESUMEAUTOMATIC = 0x0012;

    private bool ShapeActor
    {
        get
        {
#if FX_DAILY && UNITY_STANDALONE_WIN
            return _dailyBgra != null && !CourtyardView && !LifeReminder.IsSurface(this, _source);
#else
            return false;
#endif
        }
    }

#if FX_DAILY && UNITY_STANDALONE_WIN
    // An opaque opt-in preview must never pass clicks to a window behind it.
    internal bool CourtyardView;
    // Private test desktop only. Query just our own HWND and the named
    // opaque fixture window. No general desktop capture or title enumeration.
    readonly string _coverName=Environment.GetEnvironmentVariable("FX_ROOM_COVER");
    bool CoverTest => CourtyardView && !string.IsNullOrEmpty(_coverName) &&
                      _coverName.StartsWith("FXCover",StringComparison.Ordinal) && DataPathConfig.IsTestMode;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowW(string cls,string title);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr h,uint cmd);
    internal double CoveredFraction()
    {
        if (!CoverTest || _hwnd==IntPtr.Zero) return 0;
        IntPtr pane=FindWindowW("STATIC",_coverName);
        if (pane==IntPtr.Zero || !GetWindowRect(_hwnd,out var a) ||
            !GetWindowRect(pane,out var b) || a.Width<=0 || a.Height<=0) return 0;
        var prev=_hwnd;
        for (int n=0;n<16;n++)
        {
            prev=GetWindow(prev,3); // GW_HWNDPREV
            if (prev==IntPtr.Zero) break;
            if (prev!=pane) continue;
            double w=Math.Max(0,Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left));
            double h=Math.Max(0,Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top));
            return w*h/a.Width/a.Height;
        }
        return 0;
    }
    private static IntPtr s_courtyard;
    internal static bool LeaveRoom, TapRoom;
    internal static Vector2 TapPixels;
#endif

    public void SetDesktopClip(int left, int right)
    {
        _clipDesktop = true;
        _clipLeft = left;
        _clipRight = right;
    }

    public void ClearDesktopClip() => _clipDesktop = false;

    public bool TryReadPresentedAlpha(Vector2 screenPoint, out byte alpha)
    {
        alpha = 0;
        if ((_bgraBuffer == null && _dailyBgra == null) || _lastSuccessfulPresentAt < 0f || _hwnd == IntPtr.Zero) return false;
        int x = Mathf.FloorToInt(screenPoint.x) - _presentedX;
#if FX_DAILY && UNITY_STANDALONE_WIN
        if (CourtyardView) return false;
#endif
        int y = Mathf.FloorToInt(screenPoint.y) - _presentedY;
        if (x < 0 || y < 0 || x >= _width || y >= _height) return false;
        int index = y * _width + x;
        alpha = _dailyBgra != null ? (byte)((uint)_dailyBgra[index] >> 24) : _bgraBuffer[index * 4 + 3];
        return true;
    }

    private void ApplyDesktopClip(int x, int width, int height)
    {
        int left = _clipDesktop ? Mathf.Clamp(_clipLeft - x, 0, width) : 0;
        int right = _clipDesktop ? Mathf.Clamp(_clipRight - x, left, width) : width;
        // A layered window can retain its rectangular backing surface even
        // when input hit tests still honor alpha. Bound the actual HWND too.
        bool shape = ShapeActor;
        if (!shape && !_shaped && _appliedClipLeft < 0 && left == 0 && right == width)
        {
            _appliedClipLeft = left;
            _appliedClipRight = right;
            return;
        }
        if (!shape && !_shaped && _appliedClipLeft == left && _appliedClipRight == right) return;

        IntPtr region = IntPtr.Zero;
        if (shape)
        {
            _alphaRegion = BuildAlphaRegion(_dailyBgra, width, height, left, right, _alphaRegion);
            region = _alphaRegion[2] == 0 ? CreateRectRgn(0, 0, 0, 0) :
                ExtCreateRegion(IntPtr.Zero, _alphaRegion[0] + _alphaRegion[3], _alphaRegion);
            if (region == IntPtr.Zero) throw new InvalidOperationException("Cannot create actor region.");
        }
        else if (left != 0 || right != width)
        {
            region = CreateRectRgn(left, 0, right, height);
            if (region == IntPtr.Zero) throw new InvalidOperationException("CreateRectRgn failed.");
        }
        // UpdateLayeredWindow supplies the repaint immediately afterwards.
        if (SetWindowRgn(_hwnd, region, !shape) == 0)
        {
            if (region != IntPtr.Zero) DeleteObject(region);
            throw new InvalidOperationException("SetWindowRgn failed.");
        }

        _shaped = shape;
        _appliedClipLeft = left;
        _appliedClipRight = right;
    }

    internal void MarkG0RenderedSource(RenderTexture source, long token)
    {
        _g0MarkedSource = token != 0 ? source : null;
        _g0MarkedToken = token;
    }

    public void SetSource(RenderTexture source, Rect screenRect, bool premultipliedAlpha = false)
    {
        if (!ReferenceEquals(_source, source) && !ReferenceEquals(_g0MarkedSource, source))
            MarkG0RenderedSource(null, 0);
        _source = source;
        _screenRect = screenRect;
        _premultipliedAlpha = premultipliedAlpha;
    }
    private void LateUpdate()
    {
        if (System.Environment.GetEnvironmentVariable("FU_XUAN_SOUL_SILENT") == "1")
        {
            if (_hwnd != IntPtr.Zero) DisposeOverlay();
            return;
        }
        // The character and timer have independent unowned HWNDs. Hiding
        // only the input host would leave both surfaces visible and inert.
        if (SystemTrayManager.LifeHidden)
        {
            if (_hwnd != IntPtr.Zero) DisposeOverlay();
            return;
        }
        if (_failed || _source == null || !_source.IsCreated() || _retryAt>Time.realtimeSinceStartup) return;
        // Never put a 22.22 ms gate in front of a 16.67 ms character clock.
        // Keep the independent cap for legacy overlays and ancillary surfaces.
        int fps = Application.targetFrameRate;
        if (DailyCharacter || (_premultipliedAlpha && fps > 0 && fps <= TargetFrameRate && QualitySettings.vSyncCount == 0))
            _nextFrame = 0f;
        else
        {
            if (Time.unscaledTime < _nextFrame) return;
            _nextFrame = Time.unscaledTime + 1f / TargetFrameRate;
        }
        try { PresentSync(); _retries = 0; }
        catch (Exception exception) { FailOverlay(exception); }
    }
    private void PresentSync()
    {
        var source = _source;
        long token = ReferenceEquals(source, _g0MarkedSource) ? _g0MarkedToken : 0;
        MarkG0RenderedSource(null, 0);
        int width = source.width, height = source.height;
        if (width < 1 || height < 1) return;
        bool daily = DailyCharacter;
        double started = daily ? Time.realtimeSinceStartupAsDouble : 0;
        EnsureReadback(width, height, daily);
        RenderTexture previous = RenderTexture.active;
        try
        {
            RenderTexture.active = source;
            _readback.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            // GetRawTextureData consumes CPU bytes directly. No texture upload.
            if (!daily) _readback.Apply(false, false);
        }
        finally { RenderTexture.active = previous; }
        if (daily)
        {
#if FX_NEXT
            _readAt = Time.realtimeSinceStartupAsDouble;
#endif
            _readback.GetRawTextureData<int>().CopyTo(_dailyBgra);
            ToTopDownBgra(_dailyBgra, width, height);
#if FX_NEXT
            _convertedAt = Time.realtimeSinceStartupAsDouble;
#endif
            if (PresentBgra(width, height, token))
            {
                double elapsed = (Time.realtimeSinceStartupAsDouble - started) * 1000;
#if FX_NEXT
                LastPresent = new Cost {
                    frame=Time.frameCount, width=width, height=height, spans=_shaped ? _alphaRegion[2] : 0,
                    readMs=(float)((_readAt-started)*1000), convertMs=(float)((_convertedAt-_readAt)*1000),
                    clipMs=(float)((_clippedAt-_convertedAt)*1000), windowMs=(float)((_windowAt-_clippedAt)*1000),
                    presentMs=(float)elapsed
                };
#endif
                PerformanceMonitor.DailyCharacterPresented(elapsed);
            }
            return;
        }
        var pixels = _readback.GetRawTextureData<Color32>();
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            Color32 color = pixels[y * width + x]; int destination = ((height - 1 - y) * width + x) * 4; byte alpha = color.a;
            int rgbMultiplier = _premultipliedAlpha ? 255 : alpha;
            _bgraBuffer[destination] = (byte)(color.b * rgbMultiplier / 255);
            _bgraBuffer[destination + 1] = (byte)(color.g * rgbMultiplier / 255);
            _bgraBuffer[destination + 2] = (byte)(color.r * rgbMultiplier / 255);
            _bgraBuffer[destination + 3] = alpha;
        }
        PresentBgra(width, height, token);
    }
    private void EnsureReadback(int width, int height, bool daily)
    {
        if (_readback == null || _readback.width != width || _readback.height != height) { if (_readback != null) Destroy(_readback); _readback = new Texture2D(width, height, TextureFormat.RGBA32, false, false); }
        if (daily)
        {
            _bgraBuffer = null;
            if (_dailyBgra == null || _dailyBgra.Length != width * height) _dailyBgra = new int[width * height];
            return;
        }
        _dailyBgra = null;
        int byteCount = width * height * 4; if (_bgraBuffer == null || _bgraBuffer.Length != byteCount) _bgraBuffer = new byte[byteCount];
    }
    private bool PresentBgra(int width, int height, long token)
    {
        // Recreate outside WndProc, with fresh pixels available. A display
        // reset can invalidate the composition even when ULW reports success.
        if (ShapeActor && _displayGeneration != s_displayGeneration) DisposeWindow();
        _displayGeneration = s_displayGeneration;
        EnsureWindow(width, height); if (_hwnd == IntPtr.Zero) return false;
#if FX_DAILY && UNITY_STANDALONE_WIN
        if (CourtyardView) s_courtyard = _hwnd;
        else if (_hwnd == s_courtyard) s_courtyard = IntPtr.Zero;
#endif
        if (_dailyBgra != null) Marshal.Copy(_dailyBgra, 0, _bits, _dailyBgra.Length);
        else Marshal.Copy(_bgraBuffer, 0, _bits, _bgraBuffer.Length);
        POINT destination = new POINT { X = Mathf.RoundToInt(_screenRect.x), Y = Mathf.RoundToInt(_screenRect.y) }; SIZE size = new SIZE { CX = width, CY = height }; POINT source = new POINT();
        ApplyDesktopClip(destination.X, width, height);
#if FX_NEXT
        _clippedAt = Time.realtimeSinceStartupAsDouble;
#endif
        BLENDFUNCTION blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
        if (!UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref destination, ref size, _dc, ref source, 0, ref blend, ULW_ALPHA)) throw new InvalidOperationException("UpdateLayeredWindow error=" + Marshal.GetLastWin32Error());
#if FX_DAILY && UNITY_STANDALONE_WIN
        if (!CoverTest)
#endif
        {
            const uint keepBounds = 0x0010 | 0x0001 | 0x0002; // NOACTIVATE | NOSIZE | NOMOVE
            uint flags = _revealAfterPresent ? keepBounds | 0x0040u : keepBounds; // SHOWWINDOW
            if (!SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, flags) && _revealAfterPresent)
                throw new InvalidOperationException("Cannot reveal actor window.");
            _revealAfterPresent = false;
        }
#if FX_DAILY && UNITY_STANDALONE_WIN
#if FX_NEXT
        _windowAt = Time.realtimeSinceStartupAsDouble;
#endif
        if (_dailyBgra != null)
            Model3DRenderer.RecordLifeLayer(this, _source, _dailyBgra, destination.X, destination.Y,
                width, height, _appliedClipLeft, _appliedClipRight);
#endif
        _presentedX = destination.X;
        _presentedY = destination.Y;
        _lastSuccessfulPresentAt = Time.unscaledTime; _lastFailure = "";
        if (!_visibleDiagnosticLogged) { _visibleDiagnosticLogged = true; Debug.Log("[NativeLive2DOverlay] sync visible: rect=(" + destination.X + "," + destination.Y + "," + width + "," + height + "), targetFps=" + PresentationLimit + ", lastSuccess=" + _lastSuccessfulPresentAt.ToString("F2")); }
        if (G0SurfacePresented == null) return true;
#if FX_DAILY && UNITY_STANDALONE_WIN
        // The gallery is a separate projection, never a desktop support observation.
        if (CourtyardView) { G0SurfacePresented.Invoke(0, default, default); return true; }
#endif
        var dpi = WindowsDesktopState.UsePhysicalCoordinates();
        try
        {
            if (dpi != IntPtr.Zero && GetWindowRect(_hwnd, out var actual) &&
                actual.Equals(new DesktopRect(destination.X, destination.Y, destination.X + width, destination.Y + height)))
            {
                var region = new DesktopRect(actual.Left + _appliedClipLeft, actual.Top,
                    actual.Left + _appliedClipRight, actual.Bottom);
                G0SurfacePresented.Invoke(token, actual, region);
            }
            else G0SurfacePresented.Invoke(0, default, default);
        }
        finally { WindowsDesktopState.RestoreCoordinates(dpi); }
        return true;
    }
    private void EnsureWindow(int width, int height)
    {
        if (_hwnd != IntPtr.Zero && _width == width && _height == height) return;
#if FX_DAILY
        // An exhibit changes the crop, not the identity of the click-through actor.
        // UpdateLayeredWindow resizes the window on the very same present. Keep the
        // previous visible image until the new DIB and exact alpha region are ready.
        if (_retainSurface == null && FxRuntime.Current != null)
            _retainSurface = Presentation52.Enabled(FxRuntime.Current);
        if (Presentation52.Reuse(_retainSurface == true, ShapeActor, _shaped, _hwnd != IntPtr.Zero,
            _displayGeneration != s_displayGeneration, _revealAfterPresent))
        {
            ReleaseBitmap();
            _width = width; _height = height;
            _appliedClipLeft = _appliedClipRight = -1;
            AllocateBitmap(width, height);
            FxRuntime.Report("surface-resize", "retained");
            return;
        }
#endif
        _visibleDiagnosticLogged = false; DisposeWindow(); _width = width; _height = height;
        _appliedClipLeft = _appliedClipRight = -1;
        if (!s_registered) { s_proc = WindowProc; WNDCLASS wc = new WNDCLASS { proc = s_proc, hInstance = Marshal.GetHINSTANCE(typeof(NativeLive2DOverlay).Module), lpszClassName = ClassName }; ushort atom = RegisterClassW(ref wc); if (atom == 0 && Marshal.GetLastWin32Error() != 1410) throw new InvalidOperationException("RegisterClass error=" + Marshal.GetLastWin32Error()); s_registered = true; }
        _revealAfterPresent = ShapeActor;
        uint style = _revealAfterPresent ? WS_POPUP : WS_POPUP | WS_VISIBLE;
        _hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, ClassName, "", style,
            0, 0, width, height, IntPtr.Zero, IntPtr.Zero, Marshal.GetHINSTANCE(typeof(NativeLive2DOverlay).Module), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx error=" + Marshal.GetLastWin32Error());
        if (!_revealAfterPresent) SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, width, height, 0x0010 | 0x0040);
        AllocateBitmap(width,height);
        Debug.Log("[NativeLive2DOverlay] Win32 layered model window created.");
    }

    private void AllocateBitmap(int width, int height)
    {
        IntPtr screen = GetDC(IntPtr.Zero); _dc = CreateCompatibleDC(screen); ReleaseDC(IntPtr.Zero, screen);
        if (_dc == IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC failed.");
        BITMAPINFO info = new BITMAPINFO { bmiHeader = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32, biCompression = 0 } };
        _bitmap = CreateDIBSection(_dc, ref info, 0, out _bits, IntPtr.Zero, 0); if (_bitmap == IntPtr.Zero || _bits == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection error=" + Marshal.GetLastWin32Error());
        _oldBitmap = SelectObject(_dc, _bitmap);
        if (_oldBitmap == IntPtr.Zero || _oldBitmap == new IntPtr(-1) || _bits == IntPtr.Zero)
            throw new InvalidOperationException("Cannot select actor bitmap.");
    }
    public string GetDiagnostics() { return "mode=sync-" + PresentationLimit + "fps, rect=" + _screenRect + ", size=" + _width + "x" + _height + ", lastSuccess=" + _lastSuccessfulPresentAt.ToString("F2") + ", failed=" + _failed + ", reason=" + _lastFailure; }
    private void FailOverlay(Exception exception)
    {
        _lastFailure = exception.Message;
        DisposeOverlay();
        if (DailyMotion.Enabled && exception is InvalidOperationException && _retries<3)
        {
            // The display can be changing mode. Recreate this surface from
            // fresh pixels. No stale alpha or previously presented clock hit.
            _retryAt = Time.realtimeSinceStartup + .25f * (1 << _retries++);
            Debug.LogWarning("[NativeLive2DOverlay] recreate surface: " + _lastFailure);
            G0SurfacePresented?.Invoke(0, default, default);
            return;
        }
        _failed = true;
        Debug.LogError("[NativeLive2DOverlay] sync present failed: rect=" + _screenRect +
            ", targetFps=" + PresentationLimit + ", lastSuccess=" + _lastSuccessfulPresentAt.ToString("F2") +
            ", reason=" + _lastFailure);
    }
    public void DisposeOverlay() { MarkG0RenderedSource(null, 0); DisposeWindow(); if (_readback != null) { Destroy(_readback); _readback = null; } _bgraBuffer = null; _dailyBgra = null; }
    private void OnDestroy() { DisposeOverlay(); }
    private void ReleaseBitmap()
    {
        if (_dc != IntPtr.Zero && _oldBitmap != IntPtr.Zero && _oldBitmap != new IntPtr(-1))
            SelectObject(_dc, _oldBitmap);
        if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
        if (_dc != IntPtr.Zero) DeleteDC(_dc);
        _dc = _bitmap = _oldBitmap = _bits = IntPtr.Zero;
    }

    private void DisposeWindow()
    {
#if FX_DAILY && UNITY_STANDALONE_WIN
        if (_hwnd == s_courtyard) s_courtyard = IntPtr.Zero;
#endif
        ReleaseBitmap();
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        _width = _height = 0;
        _shaped = false;
    }
    private static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
#if FX_DAILY && UNITY_STANDALONE_WIN
        if (hwnd == s_courtyard && hwnd != IntPtr.Zero)
        {
            if (message == WM_NCHITTEST) return new IntPtr(1); // HTCLIENT
            if (message == 0x0205) { LeaveRoom = true; return IntPtr.Zero; } // WM_RBUTTONUP
            if (message == 0x0202)
            {
                long xy = lParam.ToInt64();
                TapPixels = new Vector2((short)xy, (short)(xy >> 16));
                TapRoom = true;
                return IntPtr.Zero;
            }
        }
#endif
        if (message == WM_DISPLAYCHANGE || message == WM_DWMCOMPOSITIONCHANGED ||
            (message == WM_POWERBROADCAST && wParam.ToInt64() == PBT_APMRESUMEAUTOMATIC))
            unchecked { s_displayGeneration++; }
        if (message == WM_NCHITTEST) return new IntPtr(HTTRANSPARENT);
        if (message == WM_DESTROY) return IntPtr.Zero;
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }
#else
    public void SetSource(RenderTexture source, Rect screenRect, bool premultipliedAlpha = false) { }
    public void DisposeOverlay() { }
    public string GetDiagnostics() { return "editor-no-native-overlay"; }
#endif
}
