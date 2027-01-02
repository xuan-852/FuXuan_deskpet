"""R36 ceiling test. python ceiling_run.py ROOT A|B|C|D seconds label quiet|work|r46work|r47work|r47pulse|twoscreens|secondwork|far|window|fallback|cross [seed] [profile] [normalizedX]. Private Win32 desktop. No desktop switching or screenshot access."""
import os, sys, time, json, subprocess, uuid, socket
from pathlib import Path
import ctypes as C
from ctypes import wintypes as W
K=C.WinDLL('kernel32',use_last_error=True); U=C.WinDLL('user32',use_last_error=True)
H=W.HANDLE
U.CreateDesktopW.restype=K.CreateJobObjectW.restype=H
class Startup(C.Structure):
    _fields_=[("cb",W.DWORD),("reserved",W.LPWSTR),("desktop",W.LPWSTR),("title",W.LPWSTR),("opts",W.DWORD*8),("show",W.WORD),("res2",W.WORD),("res3",C.c_void_p),("handles",H*3)]
class Process(C.Structure):
    _fields_=[('process',H),('thread',H),('pid',W.DWORD),('tid',W.DWORD)]
class Limits(C.Structure):
    _fields_=[("times", C.c_int64 * 2), ("flags", W.DWORD), ("workingSet", C.c_size_t * 2),
                ("active", W.DWORD), ("affinity", C.c_size_t), ("priority", W.DWORD),
                ("scheduling", W.DWORD), ("io", C.c_uint64 * 6), ("memory", C.c_size_t * 4)]
def require(v):
    if not v: raise C.WinError(C.get_last_error())
import shutil
root=Path(sys.argv[1]).resolve(strict=True)
if root.parent!=Path('E:/FuXuanLab/scratch') or not (root/'MANIFEST.json').is_file():
    raise ValueError('require isolated task root and manifest')
if shutil.disk_usage(root).free < 40*2**30: raise OSError('insufficient disk space')
source=root
# A previous isolated Player can be used without copying another installation.
if 'CEILING_PLAYER_TASK' in os.environ:
    label_source=os.environ['CEILING_PLAYER_TASK']
    if not label_source or any(not (ch.isalnum() or ch in '-_') for ch in label_source):
        raise ValueError('expected a bare scratch task name')
    source=root.parent/label_source
    if source.resolve(strict=True)!=source or not (source/'MANIFEST.json').is_file():
        raise ValueError('expected an isolated build with manifest')
build=source/('xpack' if os.environ.get('CEILING_XPACK')=='1' else 'checkpack' if os.environ.get('CEILING_CHECKPACK')=='1' else 'player')
engine=os.environ.get('CEILING_ENGINE')
if engine:
    import re
    if source!=root or not re.fullmatch('engine-[a-f0-9]{32}',engine):
        raise ValueError('expected current task engine output')
    folder=root/engine
    build=folder/'Player'
    if (build.resolve(strict=True)!=build or not (folder/'COMPLETE').is_file()
            or not (build/'DesktopPet_Data/Managed/FuXuan.Next.dll').is_file()):
        raise ValueError('incomplete Next Player')
exe=build/'DesktopPet.exe'
if not exe.is_file() or exe.resolve()!=exe: raise ValueError('isolated player required')
p=sys.argv[7] if len(sys.argv)>7 else 'daily'
if p not in ('daily','r36','r37focus','r37space','r37pose','r37ctx','r37dyn','r37dynoff','r45','r46','r47','r47silent','r48','r49','r50','r51','next','nextcheck','nextflow','r47pace','r47nostars','r47dragon','r47eyes',
             'r38a','r38fork','r38empty','r38b','r38rest','r38c','r39wing','r39moon','r40orbit','r41study','r41still','r42focus','r42near','r42pearl','r42night','r42mist','r43fireflies','r43dew','r44follow','r44float','r44silk','r44resume'):
    raise ValueError('unknown comparison profile')
if p in ('next','nextcheck','nextflow') and not engine:
    raise ValueError('Next profile requires CEILING_ENGINE')
mode=sys.argv[2]
duration=int(sys.argv[3])
label=sys.argv[4]
scenario=sys.argv[5]
seed=int(sys.argv[6]) if len(sys.argv)>6 else 247
position=float(sys.argv[8]) if len(sys.argv)>8 else None
if position is not None and not (0<=position<=1):
    raise ValueError('invalid normalized position')
boot=mode=='boot'
if boot:
    if (p not in ('r49','r50','r51','next','nextcheck','nextflow') or scenario not in ('clean','gaps','after','retry')
            or not label.isalnum() or not 15<=duration<=120 or seed<=0):
        raise ValueError('invalid startup test')
elif not (mode in ('A','B','C','D','base') and 10<=duration<=165 and label.isalnum() and seed>0
        and scenario in ('work','r46work','r47work','r47pulse','twoscreens','secondwork','quiet','window','fallback','far','cross','fixedwork','transfer','events','disjoint','visualonly','pixchange','pixheld','pixsep','pixtrail','dirprobe') and (mode=='C' or scenario=='quiet')):
    raise ValueError('invalid experiment')
if p.startswith(('r38','r39','r40','r41','r42','r43','r44')) and (mode != 'C' or scenario != 'quiet'):
    raise ValueError('R38/R39/R40/R41/R42/R43/R44 requires the private empty stage')
data=root/label;data.mkdir()
(data/'.test_mode').touch()
(data/'MANIFEST.json').write_bytes((root/'MANIFEST.json').read_bytes())
if not boot: (data/'.ceiling-opt-in').touch()
case=dict(mode=mode,seconds=duration,scenario=scenario,seed=seed,profile=p)
if engine: case['engine']=engine
if position is not None:
    # Use the same startup restore path as daily. No pose or travel is requested.
    case['normalizedX']=position
    (data/'pet_position.json').write_text(json.dumps(dict(version=2,normalizedX=position)))
if source!=root:
    case['playerTask']=source.name
(data/'case.json').write_text(json.dumps(case))
if os.environ.get('FX_TEST_MUTE_WINDOWS')=='1':
    (data/'life-focus.json').write_text(json.dumps(dict(startUtc=0,dueUtc=0,hideLight=False,stayNearby=False,muteWindows=True,dismissed=False,localDay=0,minutes=0)))
sockets=[]
def local():
    s=socket.socket()
    s.bind(('127.0.0.1',0))
    sockets.append(s)
    return 'http://127.0.0.1:'+str(s.getsockname()[1])
addr=local()
prefs=dict(weatherUpdateInterval=0, debugHourOverride=-1, cityCode='Nanjing', motionAgentEnabled=True,
           activityCategoryTrackingEnabled=False,apiUrl=addr, model='offline',localApiUrl=addr+'/v1',
           localModel='qwen2.5:3b',chatLocalModel='qwen3:8b',weightLeftEdge=1,weightRightEdge=1,
           weightLeftTime=1,weightRightTime=1,weightStop=6,startX=50,startY=-1)
(data/'pet_config.json').write_text(json.dumps(prefs))
env={k:v for k,v in os.environ.items() if k.upper() in {'SYSTEMROOT','SYSTEMDRIVE','WINDIR','COMSPEC','PROGRAMFILES','PROGRAMFILES(X86)','PROGRAMDATA','PROGRAMW6432','NUMBER_OF_PROCESSORS','PROCESSOR_ARCHITECTURE','PATH'}}
env.update(FU_XUAN_DATA=str(data), FU_XUAN_NO_CLOUD='1', FU_XUAN_PHASE2_TEST_URL=local(),FX_R26_REVIEW='1',
    FX_R26_SEED='247',FX_R26_EMPTY='1', FX_R32_PROBE='1', FU_XUAN_VISUAL_CAPTURE='0',TEMP=str(data),TMP=str(data),
    LOCALAPPDATA=str(data),APPDATA=str(data),USERPROFILE=str(data),PYTHONDONTWRITEBYTECODE='1',NO_PROXY='localhost,127.0.0.1')
env.update(FX_R26_SECONDS=str(duration),FX_R26_SEED=str(seed),FX_CEILING=mode,FX_CEILING_INPUT=scenario,FX_R32_GAIT='1')
if boot:
    # No scripted input, poses, camera or capture in a cold start replay.
    for key in tuple(env):
        if key.startswith(('FX_CEILING','FX_R26_','FX_R32_')):
            del env[key]
if p.startswith('r39') and os.environ.get('FX_TOUCH39_CONTROL')=='1':
    env['FX_TOUCH39_CONTROL']='1'
    (data/'touch39-control.txt').write_text('index restriction 7..15s, suspend 23..29s')
if p in ('r41study','r41still','r42focus','r42near','r42pearl','r42night','r42mist','r43fireflies','r43dew','r44follow','r44float','r44silk','r44resume'):
    trial = os.environ.get('FX_STUDY41','explore')
    if trial not in ('explore','change','interrupt'):
        raise ValueError('Invalid private R41 condition')
    env['FX_STUDY41'] = trial
    (data/'study41-control.txt').write_text(trial)
if p in ('r44follow','r44float','r44silk','r44resume'):
    probe = os.environ.get('FX_PROBE44','none')
    if probe not in ('none','lift','touch'):
        raise ValueError('Invalid private R44 intervention')
    env['FX_PROBE44'] = probe
    (data/'probe44.txt').write_text(probe)
if p in ('r43fireflies','r43dew','r44follow','r44float','r44silk','r44resume'):
    air = os.environ.get('FX_AIR43','still')
    if air not in ('still','east','west'):
        raise ValueError('Invalid private air input')
    env['FX_AIR43'] = air
    when = float(os.environ.get('FX_AIR44_AT', '21.75'))
    if not 15 <= when <= 155:
        raise ValueError('Invalid private wind time')
    depth = float(os.environ.get('FX_AIR44_Z', '-0.08'))
    if not -.8 <= depth <= .8:
        raise ValueError('Invalid private wind depth')
    env['FX_AIR44_Z'] = str(depth)
    (data/'depth44.txt').write_text(str(depth))
    env['FX_AIR44_AT'] = str(when)
    (data/'front44.txt').write_text(str(when))
    (data/'air43.txt').write_text(air)
if p == 'r40orbit':
    trial = os.environ.get('FX_ORBIT40','share')
    if trial not in ('share', 'reverse', 'dark'):
        raise ValueError('Invalid private R40 condition')
    env['FX_ORBIT40'] = trial
    (data/'orbit40-control.txt').write_text(trial)
if p in ('r47dragon', 'r47eyes'):
    env['FX_DRAGON47']='1'
envblock=C.create_unicode_buffer('\0'.join(k+'='+v for k,v in sorted(env.items()))+'\0\0')
cmd=[exe,'-h42resident','-r32daily','-r32stance','-r32facing','-r32talk','-r32vpet','--no-cloud','--ollama','-fx-profile',p,'-logFile',data/'player.log']
if engine and not boot: cmd.append('-fx-trace')
name='R36Verify'+uuid.uuid4().hex
desktop=U.CreateDesktopW(name,None,None,0,0xc3,None); require(desktop)
job=K.CreateJobObjectW(None,None);require(job)
proc=Process();info=Startup(cb=C.sizeof(Startup),desktop=name);limits=Limits(flags=0x2000)
try:
    require(K.SetInformationJobObject(H(job),9,C.byref(limits),C.sizeof(limits)))
    args=C.create_unicode_buffer(subprocess.list2cmdline(cmd))
    require(K.CreateProcessW(str(exe),args,None,None,False,0x404,envblock,str(build),C.byref(info),C.byref(proc)))
    if not K.AssignProcessToJobObject(H(job),H(proc.process)):
        K.TerminateProcess(H(proc.process),1)
        raise RuntimeError('could not isolate player')
    require(K.ResumeThread(H(proc.thread))!=-1)
    print('private desktop',label,p,proc.pid,flush=True)
    if boot:
        from boot_replay import replay
        replay(proc,desktop,data,p,scenario,duration,job,player_root=build)
        sys.exit(0)
    start=time.monotonic()
    live=None
    sent=set()
    report=data/'runtime-assembly.json'
    while K.WaitForSingleObject(H(proc.process),500)==258:
        now=time.monotonic()
        if live is None and report.is_file():
            # Windows may temporarily deny reads while the reporter atomically
            # replaces the file. Keep the original deadline even if every read fails.
            try:
                state=json.loads(report.read_text(encoding='utf-8-sig'))
            except (FileNotFoundError,PermissionError):
                if now-start>55: raise
                continue
            if state['signals'].get('motor',{}).get('status')=='m17-presented':
                live=now
                print('decision active',round(live-start,2),flush=True)
        if now-start > duration+70 or (live is None and now-start>55):raise TimeoutError('no complete isolated run')
    code=W.DWORD()
    require(K.GetExitCodeProcess(H(proc.process),C.byref(code)))
    print('player exit',code.value,'time',round(time.monotonic()-start,2))
    assert code.value==0
    state=json.loads(report.read_text(encoding='utf-8-sig'))
    print(state['profile'],state['signals'].get('motor'),state['signals'].get('decision'))
    assert state['profile']==p and live is not None
    if engine:
        traces=list(data.glob('machine-*.jsonl'))
        if len(traces)!=1 or traces[0].stat().st_size < 1000:
            raise ValueError('expected one populated resident trace')
    if mode in ('A','B','C','D'):
        assert (data/('trace.csv' if mode=='C' else 'control.csv')).stat().st_size>100
    assert (data/'r32-gait.csv').stat().st_size>4000
    assert not any(n['failed'] for n in state['components'])
finally:
    for h in (proc.thread,proc.process,job):
        if h:K.CloseHandle(H(h))
    U.CloseDesktop(H(desktop))
