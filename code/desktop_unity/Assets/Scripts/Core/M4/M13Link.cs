#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

internal interface IM17Pipe : IDisposable
{
    bool Busy { get; }
    double LastMs { get; }
    M13Link.Reply Poll();
    void Submit(M13Link.Request request);
}

// Full-duplex local worker. The application selects the install, never a
// scene, a user-authored character pack, IPC or an environment override.
internal sealed class M13Link : IM17Pipe
{
    [Serializable]
    internal sealed class Request
    {
        public int v = 1, seq, parent, at, epoch, tokens = 14;
        public bool direct = true;
        public string phase = "cross", op;
        public float x, z, yaw, speed;
        public bool stay, carry;
        public float shiftMetres;
        // Optional conditioning for sample-free holds. Zero leaves M17 unchanged.
        public int side;
        public float reach, lift, spread, pair, offset, depth, bend, incline, brace;
        public bool extendedHold;
    }

#pragma warning disable 0649
    [Serializable]
    internal sealed class Reply
    {
        public int v, seq, parent, at, epoch, count;
        public bool ok, ready, m19Motion, declined;
        public float scale;
        public string bind, data, error;
        [NonSerialized] public float[] poses;
        public int End => at + count - 1;
    }
#pragma warning restore 0649

    readonly Process child;
    readonly Thread thread;
    readonly AutoResetEvent work = new AutoResetEvent(false);
    readonly Stopwatch clock = Stopwatch.StartNew();
    volatile bool stopping;
    volatile string send, incoming;
    volatile Exception fault;
    Request flight;
    double submitted;
    public double LastMs { get; private set; }
    public bool Busy { get; private set; } = true;

    // Keep the package entry point and all mutable Python search paths
    // pinned. Worker sources are shipped with LF endings, as in Git.
    static void CheckInstall(string root, string data)
    {
        if (!string.Equals(Path.GetFileName(root), "Motion", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.Combine(root,"sample"), Path.GetFullPath(data), StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathRooted(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid motion installation");

        const FileAttributes link = FileAttributes.ReparsePoint;
        for (var d = new DirectoryInfo(root); d != null; d = d.Parent)
            if (!d.Exists || (d.Attributes & link) != 0)
                throw new InvalidDataException("Redirected motion installation");
        foreach (string name in new[] { "python", "worker", "sample", "deps", "bundle" })
        {
            var d = new DirectoryInfo(Path.Combine(root,name));
            if (!d.Exists || (d.Attributes & link) != 0)
                throw new InvalidDataException("Missing or redirected motion component");
        }

        void Verify(string directory, string file, string digest)
        {
            string path = Path.Combine(root, directory, file);
            if ((File.GetAttributes(path) & (link | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("Redirected motion file");
            using var stream = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (!string.Equals(digest,actual,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected motion file revision: " + file);
        }
        // Reject shadow modules, precompiled bytecode and extra import trees.
        if (Directory.GetFileSystemEntries(Path.Combine(root,"worker")).Length != 11)
            throw new InvalidDataException("Unexpected motion worker layout");
        Verify("python", "python.exe", "ef8f51028ac5329641985112f8efb1c2d4c47c86b8011ddf7e6fae21e2b4e5a1");
        Verify("python", "python313._pth", "ccacd1c92b7e032843f6257b7f915b7c36758dc67fbf7e4a8ccacb1f67faff26");
        Verify("python", "python313.dll", "3a7a6170ea840bf2a2a76d05b687b946fcdc8d0cfedfe159012b38f1e8959a7c");
        Verify("python", "python3.dll", "16f109e8411bc08341497c87704b7cf0d22a2678f1e3a7dca416ea7bff995469");
        Verify("python", "msvcp140.dll", "0f885b509a685d2bbfa652fed26b5fb31d88fbdab0a978c641d1c7b8aa460aa9");
        Verify("python", "msvcp140_1.dll", "bfad5aef4c63a669e3c140655cdfdf395b6c979b400a447bd5dcb65ed8826c3d");
        Verify("python", "vcruntime140.dll", "d5e4d9a3e835fa679450145d6a7d94e36573a509317111904d9b3712c30d9066");
        Verify("python", "vcruntime140_1.dll", "1f2d41c4aa5db0bc33ebf7b66d72943a817d7ce6cbe880502a9403823633093f");
        Verify("sample", ".m17_sample_free", "e2a0cb2307dae3131e677749d91714265ddab67d05a823518c398608bd4279f6");
        Verify("sample", "LICENSE.txt", "8576bac1dc9f045837d8f2d43286f255a85e85200cbc0841afa642ea31b9998a");
        Verify("sample", "stance.json", "6cff6d0128028f61e5021c18242b2cd291a718c14382564a8d0569f2a2f022c2");
        Verify("worker", "m18_motion.py", "81d046991eea537f05577fb2b018586550c8996e53d941a44a94a1f140b7b9da");
        Verify("worker", "m18_motion_body.py", "2381e234b19ef9953cef91906cff75154700d2aa71b18f210abd3c3c43af60f6");
        Verify("worker", "m18_motion_pair.py", "5c0015fa2ba3265016828096b50be93efe396f27b6e75504fc2de32317ed1310");
        Verify("worker", "m21_windows.py", "2e06c0c8730d1211d52b88998f8940af1be9d19a41ed929f2f5323a6f22ea67c");
        Verify("worker", "m21_windows_requirements.txt", "8c6d6a7233be83d9e26ca5b4a08aace5eb61d7807a639391512d5845a43f2403");
        Verify("worker", "phase.py", "44e1e8d61d289a4771d1994a797a5945dc0aafeebcbb572c7938a59e78ec77c8");
        Verify("worker", "pins.json", "3d39db58a552131bc0eb804fa7b41f8c8ddbf9a1dca8564a0c4bbb51513a8835");
        Verify("worker", "reference_free.py", "b61e65a6e5f3f1c61f478d89c3dadd9073a45b589afdc589d103b510c59173ad");
        Verify("worker", "runtime.py", "2ea0b6cdf6bd86def683084f1187caf497543001e007ee737f54acd043e91ba9");
        Verify("worker", "stance.py", "c109c0682e286b28ef2852f794816d9a271dfc147b181967bfa31c408f34a621");
        Verify("worker", "worker.py", "1366292df1e0f4f7a5ead2bc5415050dfd869d69ab72175bce20eef5ae125e93");
    }

    public M13Link(string data)
    {
        if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 4 || !DailyMotion.Enabled)
            throw new InvalidOperationException("Motion requires the Windows desktop runtime");

        string root = Path.GetFullPath(DailyMotion.Root);
        CheckInstall(root,data);
        var spec = new ProcessStartInfo {
            FileName = Path.Combine(root,"python","python.exe"),
            WorkingDirectory = root,
            Arguments = @"-ISBu worker\m21_windows.py",
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        // The companion retains its own bridge credentials. Its numerical
        // child needs no user profile, cloud configuration or test flags.
        var env = spec.EnvironmentVariables;
        env.Clear();
        string windows = Path.GetDirectoryName(Environment.SystemDirectory);
        if (string.IsNullOrEmpty(windows)) throw new InvalidOperationException("Missing Windows directory");
        env["SystemRoot"] = env["WINDIR"] = windows;
        env["SystemDrive"] = Path.GetPathRoot(windows).TrimEnd('\\');
        env["PATH"] = Path.Combine(windows,"System32") + ";" + windows;
        env["OS"] = "Windows_NT";
        // Only the isolated two-wing study opts into the larger unloaded reach.
        if (LifeReview.Wings) env["FX_MOTION_FREE_LEAN"]="1";
        env["PROCESSOR_ARCHITECTURE"] = "AMD64";
        env["NUMBER_OF_PROCESSORS"] = Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        child = Process.Start(spec) ?? throw new InvalidOperationException("Failed to launch motion runtime");
        try
        {
            child.BeginErrorReadLine();
            thread = new Thread(Pump) { IsBackground = true, Name = "Motion stdio" };
            thread.Start();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void Pump()
    {
        try
        {
            var input = child.StandardInput.BaseStream;
            var output = child.StandardOutput.BaseStream;
            var buffer = new byte[131072];
            int used = 0;
            while (!stopping)
            {
                int n = output.Read(buffer,used,buffer.Length-used);
                if (n == 0) throw new EndOfStreamException("incomplete response");
                used += n;
                int end = Array.IndexOf(buffer,(byte)10,0,used);
                if (end < 0) continue;
                if (end != used-1) throw new InvalidDataException("unsolicited response");
                incoming = Encoding.ASCII.GetString(buffer,0,end);
                used = 0;
                work.WaitOne();
                if (stopping) return;
                byte[] next = Encoding.ASCII.GetBytes(send);
                input.Write(next,0,next.Length);
                input.Flush();
            }
        }
        catch (Exception e) { fault = e; }
    }

    public void Submit(Request request)
    {
        if (Busy || stopping) throw new InvalidOperationException("worker busy");
        string payload = JsonUtility.ToJson(request) + "\n";
        if (payload.Length > 1024) throw new InvalidDataException("request");
        flight = request;
        send = payload;
        Busy = true;
        submitted = clock.Elapsed.TotalMilliseconds;
        work.Set();
    }

    public Reply Poll()
    {
        var error = fault;
        if (error != null)
        {
            if (error is IOException) throw new IOException("Motion channel closed", error);
            throw new InvalidDataException("Invalid motion channel response", error);
        }
        if (!Busy) return null;
        string payload = incoming;
        double elapsed = clock.Elapsed.TotalMilliseconds - submitted;
        if (payload == null)
        {
            if (elapsed > (flight == null ? 120000 : 3000)) throw new TimeoutException("worker");
            return null;
        }
        incoming = null;
        var r = JsonUtility.FromJson<Reply>(payload);
        if (r == null || r.v != 1) throw new InvalidDataException("wire version");
        if (flight == null)
        {
            if (!r.ready || !(r.scale > .3f && r.scale < 1.6f)) throw new InvalidDataException("bind");
            if (r.m19Motion) UnityEngine.Debug.Log("[M19] Free arm conditioning available.");
            r.count = 1;
        }
        else if (!r.ok || r.ready || r.count < 2 || r.count > 65 || r.at != flight.at ||
                 r.seq != flight.seq || r.parent != flight.parent || r.epoch != flight.epoch)
            throw new InvalidDataException(r.error ?? "mismatched reply");
        byte[] bytes = Convert.FromBase64String(r.ready ? r.bind : r.data);
        if (bytes.Length != r.count*696) throw new InvalidDataException("pose size");
        r.poses = new float[r.count*174];
        Buffer.BlockCopy(bytes,0,r.poses,0,bytes.Length);
        foreach (float v in r.poses)
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("nonfinite pose");
        LastMs = clock.Elapsed.TotalMilliseconds - submitted;
        Busy = false;
        return r;
    }

    public void Dispose()
    {
        if (stopping) return;
        stopping = true;
        work.Set();
        try
        {
            try { child.StandardInput.Close(); } catch (IOException) { }
            if (!child.WaitForExit(3000) && !child.HasExited)
            {
                child.Kill();
                if (!child.WaitForExit(2000)) throw new IOException("Motion worker still running");
            }
            if (thread != null && thread.IsAlive && !thread.Join(1000))
                throw new IOException("Motion channel still running");
        }
        finally
        {
            child.Dispose();
            work.Dispose();
        }
    }
}
#endif
