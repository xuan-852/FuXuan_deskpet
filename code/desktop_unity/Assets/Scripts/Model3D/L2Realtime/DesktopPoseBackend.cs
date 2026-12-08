using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

/// <summary>Owns the local publisher and one bounded reconnect attempt.</summary>
internal sealed class DesktopPoseBackend : IDisposable
{
    private readonly string _python,_entry,_policy,_directory,_session,_pythonPath;
    private readonly bool _trial;
    private readonly double _crashAtSeconds,_durationSeconds;
    private Task<Child> _starting;
    private Child _child;
    private bool _disposed;
    private double _firstExit=-1;
    public int Generation {get;private set;}
    public string MapName => "Local\\FuXuanDesktop_"+_session+"_"+Generation;
    public string BindPath => Path.Combine(_directory,"bind_"+Generation+".json");
    public string ReadyPath => Path.Combine(_directory,"ready_"+Generation+".json");
    public string SignalPath => Path.Combine(_directory,"signal_"+Generation+".txt");
    public readonly List<int> Pids=new List<int>(2);
    public readonly List<int> Exits=new List<int>(2);
    public string LastError {get;private set;}

    public DesktopPoseBackend(string python,string entry,string policy,string directory,bool trial,
        string pythonPath = null, double crashAtSeconds = -1, double durationSeconds = -1)
    {
        _python=python; _entry=entry; _policy=policy; _directory=directory;
        _trial=trial; _pythonPath=pythonPath;
        _crashAtSeconds=crashAtSeconds; _durationSeconds=durationSeconds;
        _session=Guid.NewGuid().ToString("N");
    }

    public void Start(double phase)
    {
        Generation++;
        var generation=Generation;
        string durationArg = _durationSeconds > 0
            ? _durationSeconds.ToString("F3", CultureInfo.InvariantCulture)
            : (_trial ? (generation==1 ? "20" : "23") : "3600");
        var args=new List<string>{
            "-B",_entry,"--case","feet_only","--policy-npz",_policy,"--map-name",MapName,
            "--epoch",generation.ToString(CultureInfo.InvariantCulture),"--realtime","--skip-protections",
            "--desktop-phase-s",phase.ToString("F3",CultureInfo.InvariantCulture),
            "--duration-s",durationArg,
            "--ready-file",ReadyPath,"--start-file",SignalPath,"--render-bind-json",BindPath,
            "--summary-json",Path.Combine(_directory,"publisher_"+generation+".json"),"--hold-after-s","0.5",
        };
        if (generation==1 && (_crashAtSeconds > 0 || _trial))
        {
            double crashSec = _crashAtSeconds > 0 ? _crashAtSeconds : 16.0;
            args.Add("--crash-at-s");
            args.Add(crashSec.ToString("F3", CultureInfo.InvariantCulture));
        }
        _starting=Task.Run(()=>new Child(_python,args,_directory,generation,_pythonPath));
    }

    public bool Poll(double time,bool fallback)
    {
        if (_disposed) return false;
        if (_starting!=null && _starting.IsCompleted)
        {
            if (_starting.Status==TaskStatus.RanToCompletion)
            {
                _child=_starting.Result;
                Pids.Add(_child.Process.Id);
            }
            else LastError=_starting.Exception?.GetBaseException().Message;
            _starting=null;
            if (_child==null && _firstExit<0) _firstExit=time;
        }
        if (_child!=null && _child.Process.HasExited)
        {
            Exits.Add(_child.Process.ExitCode);
            _child.Dispose();
            _child=null;
            if (_firstExit<0) _firstExit=time;
        }
        if (Generation==1 && _child==null && _starting==null && _firstExit>=0 &&
            fallback && time-_firstExit>=.5)
        {
            Start(time);
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        _disposed=true;
        _child?.Dispose();
        if (_starting!=null)
            _starting.ContinueWith(t=>{ if(t.Status==TaskStatus.RanToCompletion) t.Result.Dispose(); },
                                   TaskScheduler.Default);
    }

    private sealed class Child : IDisposable
    {
        public Process Process {get;}
        private IntPtr _job;
        public Child(string python,List<string> arguments,string directory,int generation,string pythonPath)
        {
            var log=Path.Combine(directory,"backend_"+generation+".log");
            var info=new ProcessStartInfo(python,string.Join(" ",arguments.ConvertAll(Quote))) {
                WorkingDirectory=Path.GetDirectoryName(arguments[1]),UseShellExecute=false,
                CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            };
            if (!string.IsNullOrWhiteSpace(pythonPath))
                info.Environment["PYTHONPATH"] = pythonPath;
            _job=CreateJobObject(IntPtr.Zero,null);
            if (_job==IntPtr.Zero) throw new InvalidOperationException("Could not create publisher job");
            var limits=new JobLimits { Basic=new BasicLimits { Flags=0x2000 } };
            if (!SetInformationJobObject(_job,9,ref limits,(uint)Marshal.SizeOf<JobLimits>()))
            {
                CloseHandle(_job);
                throw new InvalidOperationException("Could not set publisher job cleanup");
            }
            try
            {
                Process=Process.Start(info) ?? throw new InvalidOperationException("Publisher did not start");
                if (!AssignProcessToJobObject(_job,Process.Handle))
                {
                    if (!Process.HasExited) Process.Kill();
                    throw new InvalidOperationException("Could not attach publisher to cleanup job");
                }
                object logSync=new object();
                DataReceivedEventHandler writer=(_,e)=>{ if(e.Data!=null) lock(logSync) File.AppendAllText(log,e.Data+"\n"); };
                Process.OutputDataReceived+=writer;
                Process.ErrorDataReceived+=writer;
                Process.BeginOutputReadLine();
                Process.BeginErrorReadLine();
            }
            catch { CloseHandle(_job); _job=IntPtr.Zero; Process?.Dispose(); throw; }
        }
        public void Dispose()
        {
            if(_job!=IntPtr.Zero) {CloseHandle(_job); _job=IntPtr.Zero;}
            try
            {
                if (!Process.HasExited)
                {
                    if (!Process.WaitForExit(200))
                    {
                        try { Process.Kill(); } catch { }
                        try { Process.WaitForExit(200); } catch { }
                    }
                }
            }
            catch { }
            Process.Dispose();
        }
        private static string Quote(string value) => "\""+value+"\"";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcess,PerJob;
        public uint Flags;
        public UIntPtr MinWorkingSet,MaxWorkingSet;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass,SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public BasicLimits Basic;
        public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;
        public UIntPtr ProcessLimit,JobLimit,PeakProcess,PeakJob;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr attributes,string name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job,int kind,ref JobLimits info,uint size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job,IntPtr child);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
