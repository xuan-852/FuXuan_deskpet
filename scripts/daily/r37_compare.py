"""Match two verified R37 experiment timelines at native presentation size."""
import csv
import json
from pathlib import Path
import subprocess
import sys
import imageio_ffmpeg
from ceiling_film import decode


def compare(root, left, right, workspace):
    root = Path(root).resolve(strict=True)
    if root.parent != Path('E:/FuXuanLab/scratch') or not (root/'MANIFEST.json').is_file():
        raise ValueError('isolated task root required')
    if not (left.isalnum() and right.isalnum()):
        raise ValueError('invalid label')
    paths = [root/left,root/right]
    source = [json.loads((p/'decode.json').read_text()) for p in paths]
    cases = [json.loads((p/'case.json').read_text()) for p in paths]
    count = 900 if workspace else 4500
    if cases[0]['seed'] != cases[1]['seed']:
        raise ValueError('seed mismatch')
    w = max(600,*(s['canvas'][2] for s in source))
    h = 532
    args = [imageio_ffmpeg.get_ffmpeg_exe(), '-v', 'error', '-nostdin', '-n']
    filters = []
    for i, (p, s, case) in enumerate(zip(paths,source,cases)):
        if not (s['complete'] and s['fully_decoded'] and not s['dropped'] and s['frames']>=count
                and s['canvas'][3]==428 and case['mode']=='C' and case['scenario']==('cross' if workspace else 'quiet')):
            raise ValueError('need two complete, matching recordings')
        args.extend(['-i',str(p/'film.mp4')])
        title = {'r36':'R36    原配置','daily':'R37    整机','r37pose':'R37    未加舒展反馈',
                 'r37space':'R37    注意与避让','r37focus':'R37    共同注意'}[case['profile']]
        font = "fontfile='C\\:/Windows/Fonts/msyh.ttc'"
        pad = 0
        vf = (f"[{i}:v]trim=end_frame={count},setpts=PTS-STARTPTS,pad={w}:{h}:{pad}:54:color=0x141b2a,"
              f"drawtext={font}:text='{title}':fontcolor=0xf4e9d8:fontsize=21:x=25:y=14")
        if workspace:
            with (p/'r32-gait.csv').open() as f:
                x = round(float(next(csv.DictReader(f))['stagePx'])-s['canvas'][0])+pad
            if x not in range(10,w-10):
                raise ValueError('anchor')
            vf += (f",drawbox=x={x-2}:y=468:w=5:h=45:color=0xffcc68:t=fill:enable='between(n,540,719)',"
                   f"drawtext={font}:text='模拟插入点移入':fontcolor=0xffcc68:fontsize=18:x={x+12}:y=496:enable='between(n,540,719)',"
                   f"drawtext={font}:text='远处持续输入':fontcolor=0xb8cdf1:fontsize=18:x=25:y=496:enable='between(n,180,539)',"
                   f"drawtext={font}:text='输入结束':fontcolor=0xb8cdf1:fontsize=18:x=25:y=496:enable='gte(n,720)'")
        filters.append(vf+f"[l{i}]")
    filters.append("[l0][l1]hstack=inputs=2[v]")
    out = root/('workspace.mp4' if workspace else 'quiet-pair.mp4')
    subprocess.run(args+['-filter_complex_threads','1','-filter_complex',';'.join(filters),'-map','[v]',
                         '-an','-c:v','libx264','-preset','veryfast','-threads','3','-crf','15',
                         '-pix_fmt','yuv420p','-movflags','+faststart',str(out)],check=True,cwd=root)
    marks = [0,270,450,690,899] if workspace else [0,360,2250,2340,4499]
    n,d,images = decode(out,marks,count,(w*2,h))
    for index in marks[1:-1]:
        images[index].save(root/f'{out.stem}-{index}.png')
    print(n,d)


if __name__=='__main__':
    compare(*sys.argv[1:4], '--workspace' in sys.argv)
