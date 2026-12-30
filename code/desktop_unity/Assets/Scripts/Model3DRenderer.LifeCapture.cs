#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using UnityEngine;

public partial class Model3DRenderer
{
    // Only an explicitly timed, isolated daily Player can own the recording.
    // The production instance has neither a writer nor a frame buffer here.
    static LifeCapture _lifeCapture;

    void StartLifeCapture()
    {
        if (_lifeCapture != null ||
            !int.TryParse(Environment.GetEnvironmentVariable("FX_R26_SECONDS"), out int seconds) ||
            seconds < 10 || seconds > 660) return;
        try
        {
            var dir = new DirectoryInfo(DataPathConfig.DataRoot);
            if (!dir.FullName.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(dir.FullName, new DirectoryInfo(DailyMotion.Profile).FullName, StringComparison.OrdinalIgnoreCase) ||
                !DataPathConfig.IsTestMode) return;
            for (var d = dir; d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return;
            var capture = new LifeCapture(this, Path.Combine(dir.FullName, "life.bin"), seconds);
            _lifeCapture = capture;
            StartCoroutine(FinishLifeCapture(capture));
        }
        catch (Exception error)
        {
            StopLifeCapture();
            Debug.LogWarning("[LifeCapture] unavailable " + error.GetType().Name);
        }
    }

    void StopLifeCapture()
    {
        var c = _lifeCapture;
        if (c == null || !ReferenceEquals(c.Owner, this)) return;
        c.Close(Time.realtimeSinceStartupAsDouble, false);
        _lifeCapture = null;
    }

    IEnumerator FinishLifeCapture(LifeCapture c)
    {
        double waitingUntil = Time.realtimeSinceStartupAsDouble + 10;
        double check = 0;
        while (!c.Closing)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if ((c.Live && File.Exists(Path.Combine(DataPathConfig.DataRoot, "visit.exit"))) ||
                c.Error != null || SystemTrayManager.LifeHidden || (c.Seen == 0 && now >= waitingUntil) ||
                (now >= check && !DataPathConfig.IsTestMode))
            {
                c.Close(now, false);
                break;
            }
            if (now >= check) check = now + 1;
            if (now >= c.End)
            {
                c.Close(c.End, true);
                break;
            }
            yield return null;
        }
        while (c.Writer.IsAlive) yield return null;
        if (ReferenceEquals(c, _lifeCapture)) _lifeCapture = null;
        string status = c.Error != null ? c.Error.GetType().Name : c.Complete ? "complete" : "partial";
        Debug.Log($"[LifeCapture] {status} frames={c.Written} dropped={c.Seen - c.Written}");
        if (_pet != null && DataPathConfig.IsTestMode) _pet.QuitFromTestCommand();
    }

    // Only the actor's HWND and its own submitted texture may be captured.
    // A room take rejects even a single intervening bare actor frame.
    internal static void RecordLifeLayer(NativeLive2DOverlay surface, RenderTexture source, int[] raster,
        int x, int y, int width, int height, int left, int right)
    {
        var c = _lifeCapture;
        if (c == null || c.Closing || c.Error != null || c.Owner == null ||
            !c.Owner._overlayOwnerActive || !ReferenceEquals(c.Owner._nativeOverlay, surface) ||
            source == null || !ReferenceEquals(CourtyardRequested ? c.Owner._court?.Output : c.Owner._overlayRT, source)) return;
        try { c.Submit(Time.realtimeSinceStartupAsDouble, raster, x, y, width, height, left, right); }
        catch (Exception error)
        {
            c.Error = error;
            c.Close(Time.realtimeSinceStartupAsDouble, false);
        }
    }

    sealed class LifeCapture
    {
        sealed class Frame
        {
            public double Time;
            public long Epoch, Sequence, Revision;
            public int Index, UnityFrame, X, Y, W, H, Left, Right, Sw, Sh;
            public byte[] Pixels;
        }

        internal readonly Model3DRenderer Owner;
        internal readonly Thread Writer;
        internal volatile Exception Error;
        internal int Seen, Written;
        internal bool Closing, Complete;
        internal double End = double.PositiveInfinity;
        readonly int _seconds;
        readonly string _path;
        internal readonly bool Live = H28VisitSurface.Enabled;
        readonly ConcurrentQueue<Frame> _free = new ConcurrentQueue<Frame>();
        readonly BlockingCollection<Frame> _pending = new BlockingCollection<Frame>(6);
        double _start, _stop;
        int _slot = -1;

        internal LifeCapture(Model3DRenderer owner, string path, int seconds)
        {
            Owner = owner;
            _path = path;
            _seconds = seconds;
            for (int i = 0; i < 6; i++) _free.Enqueue(new Frame());
            Writer = new Thread(Write) { Name = "Life layer writer", IsBackground = true };
            Writer.Start();
        }

        internal void Submit(double now, int[] raster, int x, int y, int w, int h, int left, int right)
        {
            if (Seen == 0)
            {
                _start = now;
                if (CeilingProbe.Mode.Length>0) CeilingProbe.Origin=now;
                End = now + _seconds;
                Debug.Log($"[LifeCapture] first at={now:F3} seconds={_seconds}");
            }
            // At most one real submission per sampling interval. Preserve the
            // real timestamp for playback and never synthesize missing poses.
            int slot = (int)((now - _start) * 30);
            if (now >= End || slot <= _slot) return;
            _slot = slot;
            int index = Seen++;
            if (!_free.TryDequeue(out var f)) return;
            int length = Buffer.ByteLength(raster);
            if (length != checked(w * h * 4)) throw new InvalidDataException();
            if (f.Pixels == null || f.Pixels.Length != length) f.Pixels = new byte[length];
            Buffer.BlockCopy(raster, 0, f.Pixels, 0, length);
            if (Live && Owner._starArray != null)
                Owner._starArray.VisitClock(out f.Epoch, out f.Sequence, out f.Revision);
            f.Time = now; f.Index = index; f.UnityFrame = Time.frameCount;
            f.X = x; f.Y = y; f.W = w; f.H = h; f.Left = left; f.Right = right;
            f.Sw = Screen.width; f.Sh = Screen.height;
            if (!_pending.TryAdd(f)) _free.Enqueue(f);
        }

        internal void Close(double stop, bool complete)
        {
            if (Closing) return;
            Closing = true;
            _stop = stop;
            Complete = complete;
            _pending.CompleteAdding();
        }

        void Write()
        {
            try
            {
                if (Live)
                {
                    using var slot = new H28VisitSurface(Path.GetDirectoryName(_path));
                    foreach (var frame in _pending.GetConsumingEnumerable())
                    {
                        slot.Publish(frame.Pixels, frame.W, frame.H, frame.Epoch, frame.Sequence, frame.Revision);
                        Written++;
                        _free.Enqueue(frame);
                    }
                    return;
                }
                using var file = new BinaryWriter(File.Open(_path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                file.Write(0x4237314D); // M17B, little-endian. Indices count sampling opportunities.
                foreach (var f in _pending.GetConsumingEnumerable())
                {
                    file.Write(f.Time); file.Write(f.Index); file.Write(f.UnityFrame);
                    file.Write(f.X); file.Write(f.Y); file.Write(f.W); file.Write(f.H);
                    file.Write(f.Left); file.Write(f.Right); file.Write(f.Sw); file.Write(f.Sh);
                    file.Write(f.Pixels);
                    Written++;
                    _free.Enqueue(f);
                }
                file.Write(double.NaN);
                file.Write(_stop); file.Write(Seen); file.Write(_seconds); file.Write(Complete);
            }
            catch (Exception error) { Error = error; }
        }
    }
}
#endif
