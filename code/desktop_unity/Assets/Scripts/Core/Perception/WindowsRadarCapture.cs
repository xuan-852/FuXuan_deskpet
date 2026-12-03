using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FuXuanPet.Core.Perception
{
    internal enum DesktopFrameStatus { Changed, Idle, Unavailable, Protected, Restart }

    // Desktop Duplication skips unchanged/pointer-only frames and downsamples on D3D11 before readback.
    internal sealed partial class DesktopDuplicationCapture : IDisposable
    {
        private const int NotFound = unchecked((int)0x887A0002), WaitTimeout = unchecked((int)0x887A0027);
        private const int AccessDenied = unchecked((int)0x80070005), SessionDisconnected = unchecked((int)0x887A0028);
        private const int AccessLost = unchecked((int)0x887A0026);
        private static readonly Guid FactoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        private static readonly Guid OutputId = new Guid("00cddea8-939b-4b83-a340-a685226666cc");

        private sealed class Output : IDisposable
        {
            private readonly IntPtr _handle;
            private readonly AcquireFrame _acquire;
            private readonly ReleaseFrame _release;
            private readonly OutputMiniature _image;
            public bool Ready { get; private set; }

            public Output(IntPtr handle, IntPtr device, IntPtr context, DesktopRect bounds)
            {
                _handle = handle;
                _image = new OutputMiniature(device, context, bounds);
                _acquire = Method<AcquireFrame>(handle, 8);  // IDXGIOutputDuplication::AcquireNextFrame
                _release = Method<ReleaseFrame>(handle, 14);
            }

            public DesktopFrameStatus Poll()
            {
                int result = _acquire(_handle, 0, out FrameInfo info, out IntPtr resource);
                if (result == WaitTimeout) return DesktopFrameStatus.Idle;
                if (result < 0) return IsProtected(result) ? DesktopFrameStatus.Protected : DesktopFrameStatus.Restart;
                try
                {
                    if (info.ProtectedContent != 0) return DesktopFrameStatus.Protected;
                    if (info.LastPresent == 0 || info.AccumulatedFrames == 0) return DesktopFrameStatus.Idle;
                    Ready = _image.Sample(resource);
                    return Ready ? DesktopFrameStatus.Changed : DesktopFrameStatus.Unavailable;
                }
                finally
                {
                    Release(resource);
                    _release(_handle);
                }
            }

            public void Composite(DesktopRect desktop, byte[] gray) => _image.Composite(desktop, gray);

            public void Dispose()
            {
                _image.Dispose();
                Release(_handle);
            }
        }

        private readonly List<Output> _outputs = new List<Output>();

        public DesktopFrameStatus Open()
        {
            Guid factoryId = FactoryId;
            int result = CreateDXGIFactory1(ref factoryId, out IntPtr factory);
            if (result < 0) return IsProtected(result) ? DesktopFrameStatus.Protected : DesktopFrameStatus.Unavailable;
            try
            {
                var enumerate = Method<Enumerate>(factory, 12); // IDXGIFactory1::EnumAdapters1
                for (uint index = 0; ; index++)
                {
                    result = enumerate(factory, index, out IntPtr adapter);
                    if (result == NotFound) break;
                    if (result < 0) return DesktopFrameStatus.Unavailable;
                    try
                    {
                        DesktopFrameStatus status = OpenAdapter(adapter);
                        if (status != DesktopFrameStatus.Idle) return status;
                    }
                    finally { Release(adapter); }
                }
                return _outputs.Count == 0 ? DesktopFrameStatus.Unavailable : DesktopFrameStatus.Idle;
            }
            finally { Release(factory); }
        }

        private DesktopFrameStatus OpenAdapter(IntPtr adapter)
        {
            IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
            try
            {
                var enumerate = Method<Enumerate>(adapter, 7); // IDXGIAdapter::EnumOutputs
                for (uint index = 0; ; index++)
                {
                    int result = enumerate(adapter, index, out IntPtr output);
                    if (result == NotFound) return DesktopFrameStatus.Idle;
                    if (result < 0) return DesktopFrameStatus.Unavailable;
                    try
                    {
                        result = Method<GetOutputDescription>(output, 7)(output, out OutputDescription desc);
                        if (result < 0) return DesktopFrameStatus.Unavailable;
                        if (desc.Attached == 0) continue;
                        // A rotated duplication output is stored unrotated. Use the safe desktop
                        // fallback for this layout instead of attributing a hotspot to the wrong point.
                        if (desc.Rotation > 1) return DesktopFrameStatus.Unavailable;
                        if (device == IntPtr.Zero)
                        {
                            result = D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
                                out device, out _, out context);
                            if (result < 0) return ErrorStatus(result);
                        }
                        Guid outputId = OutputId;
                        result = Marshal.QueryInterface(output, ref outputId, out IntPtr output1);
                        if (result < 0) return DesktopFrameStatus.Unavailable;
                        try
                        {
                            result = Method<Duplicate>(output1, 22)(output1, device, out IntPtr duplicate);
                            if (result < 0) return ErrorStatus(result);
                            _outputs.Add(new Output(duplicate, device, context, desc.Rect));
                        }
                        finally { Release(output1); }
                    }
                    finally { Release(output); }
                }
            }
            finally { Release(context); Release(device); }
        }

        public DesktopFrameStatus Sample(DesktopRect desktop, byte[] gray)
        {
            DesktopFrameStatus combined = DesktopFrameStatus.Idle;
            bool allReady = true;
            foreach (Output output in _outputs)
            {
                DesktopFrameStatus status = output.Poll();
                if (status != DesktopFrameStatus.Idle && status != DesktopFrameStatus.Changed) return status;
                if (status == DesktopFrameStatus.Changed) combined = status;
                allReady &= output.Ready;
            }
            if (!allReady || combined == DesktopFrameStatus.Idle) return DesktopFrameStatus.Idle;
            Array.Clear(gray, 0, gray.Length);
            foreach (Output output in _outputs) output.Composite(desktop, gray);
            return combined;
        }

        public void Dispose()
        {
            foreach (Output output in _outputs) output.Dispose();
            _outputs.Clear();
        }

        private static DesktopFrameStatus ErrorStatus(int result) => IsProtected(result) ? DesktopFrameStatus.Protected :
            result == AccessLost ? DesktopFrameStatus.Restart : DesktopFrameStatus.Unavailable;
        private static bool IsProtected(int result) => result == AccessDenied || result == SessionDisconnected;
        private static void Release(IntPtr pointer) { if (pointer != IntPtr.Zero) Marshal.Release(pointer); }
        private static T Method<T>(IntPtr instance, int index) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), IntPtr.Size * index));

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OutputDescription
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public DesktopRect Rect;
            public int Attached, Rotation;
            public IntPtr Monitor;
        }

        [StructLayout(LayoutKind.Sequential)] private struct FrameInfo
        {
            public long LastPresent, LastMouse;
            public uint AccumulatedFrames;
            public int RectsCoalesced, ProtectedContent, PointerX, PointerY, PointerVisible;
            public uint MetadataBytes, PointerBytes;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int AcquireFrame(IntPtr self, uint waitMs, out FrameInfo info, out IntPtr resource);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReleaseFrame(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Duplicate(IntPtr self, IntPtr device, out IntPtr duplicate);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Enumerate(IntPtr self, uint index, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetOutputDescription(IntPtr self, out OutputDescription desc);
        [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid factory, out IntPtr result);
        [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software,
            uint flags, IntPtr featureLevels, uint featureLevelCount, uint sdkVersion, out IntPtr device, out int chosenLevel, out IntPtr context);
    }

    internal sealed class GdiDesktopMiniature : IDisposable
    {
        private readonly int[] _colors = new int[ChangeRadar.PixelCount];
        private IntPtr _dc, _bitmap, _previous, _bits;

        public bool Sample(DesktopRect region, byte[] gray)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            try
            {
                if (_dc == IntPtr.Zero && !Create(screen)) return false;
                if (!StretchBlt(_dc, 0, 0, ChangeRadar.Width, ChangeRadar.Height, screen, region.Left, region.Top,
                    region.Width, region.Height, 0x40CC0020)) return false; // SRCCOPY | CAPTUREBLT
                Marshal.Copy(_bits, _colors, 0, _colors.Length);
                for (int i = 0; i < gray.Length; i++)
                {
                    gray[i] = DesktopDuplicationCapture.PixelLuma(_colors[i]);
                }
                return true;
            }
            finally
            {
                Array.Clear(_colors, 0, _colors.Length);
                if (_bits != IntPtr.Zero) Marshal.Copy(_colors, 0, _bits, _colors.Length);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private bool Create(IntPtr screen)
        {
            _dc = CreateCompatibleDC(screen);
            if (_dc == IntPtr.Zero) return false;
            var header = new BitmapHeader { Size = 40, Width = ChangeRadar.Width, Height = -ChangeRadar.Height, Planes = 1, Bits = 32 };
            _bitmap = CreateDIBSection(screen, ref header, 0, out _bits, IntPtr.Zero, 0);
            _previous = _bitmap == IntPtr.Zero ? IntPtr.Zero : SelectObject(_dc, _bitmap);
            if (_previous == IntPtr.Zero || _previous == new IntPtr(-1)) { Dispose(); return false; }
            SetStretchBltMode(_dc, 3); // COLORONCOLOR
            return true;
        }

        public void Dispose()
        {
            if (_dc != IntPtr.Zero && _previous != IntPtr.Zero && _previous != new IntPtr(-1)) SelectObject(_dc, _previous);
            if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
            if (_dc != IntPtr.Zero) DeleteDC(_dc);
            _dc = _bitmap = _previous = _bits = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader
        {
            public uint Size;
            public int Width, Height;
            public ushort Planes, Bits;
            public uint Compression, ImageSize;
            public int XPerMeter, YPerMeter;
            public uint ColorsUsed, ColorsImportant;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info, uint usage,
            out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int dx, int dy, int width, int height,
            IntPtr source, int sx, int sy, int sourceWidth, int sourceHeight, uint operation);
    }
}
