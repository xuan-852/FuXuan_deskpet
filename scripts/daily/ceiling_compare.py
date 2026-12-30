"""Synchronous native-size review of the three controlled probes. Original films stay intact."""
import json
import subprocess
import sys
from pathlib import Path

import imageio_ffmpeg
from ceiling_film import decode


def compare(root):
    root = Path(root).resolve(strict=True)
    if root.parent != Path('E:/FuXuanLab/scratch') or not (root/'MANIFEST.json').is_file():
        raise ValueError('require an isolated task folder')
    args = [imageio_ffmpeg.get_ffmpeg_exe(), '-v', 'error', '-nostdin', '-n']
    filters = []
    for i, (name, title) in enumerate([('A','A   上身参考'), ('B','B   同时段目标经 M17'), ('D','D   上身参考与错步')]):
        j = json.loads((root/name/'decode.json').read_text())
        if not (j['fully_decoded'] and j['frames']==4500 and j['canvas'][2:]==[480,428]):
            raise ValueError(f'{name}: need a checked native-size take')
        args.extend(['-i',str(root/name/'film.mp4')])
        filters.append(f"[{i}:v]pad=480:488:0:60:color=0x141b2a,"
                       f"drawtext=fontfile='C\\:/Windows/Fonts/msyh.ttc':text='{title}':"
                       f"fontcolor=0xf4e9d8:fontsize=21:x=(w-text_w)/2:y=18[l{i}]")
    filters.append("[l0][l1][l2]hstack=inputs=3[v]")
    out = root/'comparison.mp4'
    subprocess.run(args+['-filter_complex_threads','1','-filter_complex',';'.join(filters),'-map','[v]',
                         '-an','-c:v','libx264','-preset','veryfast','-threads','3','-crf','15',
                         '-pix_fmt','yuv420p','-movflags','+faststart',str(out)],check=True,cwd=root)
    n,d,images = decode(out,[0,210,2250,2400,4499],4500,(1440,488))
    for idx in [210,2400]:
        images[idx].save(root/f'compare-{idx}.png')
    print(n,d)



def pair(root):
    import csv
    root = Path(root).resolve(strict=True)
    if root.parent != Path('E:/FuXuanLab/scratch') or not (root/'MANIFEST.json').is_file():
        raise ValueError('require an isolated task folder')
    args = [imageio_ffmpeg.get_ffmpeg_exe(), '-v', 'error', '-nostdin', '-n']
    filters = []
    font = "fontfile='C\\:/Windows/Fonts/msyh.ttc'"
    for i, name in enumerate(('Cross','Timing')):
        with (root/name/'trace.csv').open() as f:
            observed = [row for row in csv.DictReader(f) if 18 <= float(row['elapsed']) < 24]
        if not observed:
            raise ValueError('missing caret transfer observations')
        if any(row['wsState']=='Cleared' for row in observed):
            title = '已让开'
        elif all(row['wsCovered']=='1' and row['move_motive']=='ponder' for row in observed):
            title = '继续托手'
        else:
            title = '插入点移入对照'
        j = json.loads((root/name/'decode.json').read_text())
        case = json.loads((root/name/'case.json').read_text())
        if not (j['fully_decoded'] and j['frames']>=900 and j['canvas'][3]==428 and case['scenario']=='cross'):
            raise ValueError(f'{name}: need verified transfer')
        with (root/name/'r32-gait.csv').open() as f:
            start = float(next(csv.DictReader(f))['stagePx'])
        x = round(start - j['canvas'][0])
        if x<10 or x>590:
            raise ValueError('unexpected anchor')
        args.extend(['-i',str(root/name/'film.mp4')])
        filters.append(f"[{i}:v]trim=end_frame=900,setpts=PTS-STARTPTS,pad=620:528:0:54:color=0x141b2a,"
                       f"drawtext={font}:text='{title}   ·   {name}':fontcolor=0xf4e9d8:fontsize=21:x=28:y=15,"
                       f"drawbox=x={x-2}:y=467:w=5:h=33:color=0xffcc68:t=fill:enable='between(n,540,719)',"
                       f"drawtext={font}:text='模拟插入点移入':fontcolor=0xffcc68:fontsize=18:x={x+14}:y=485:enable='between(n,540,719)',"
                       f"drawtext={font}:text='远处持续输入':fontcolor=0xb8cdf1:fontsize=18:x=28:y=485:enable='between(n,180,539)',"
                       f"drawtext={font}:text='输入结束':fontcolor=0xb8cdf1:fontsize=18:x=28:y=485:enable='gte(n,720)'[l{i}]")
    filters.append("[l0][l1]hstack=inputs=2[v]")
    out = root/'workspace.mp4'
    subprocess.run(args+['-filter_complex_threads','1','-filter_complex',';'.join(filters),'-map','[v]',
                         '-an','-c:v','libx264','-preset','veryfast','-threads','3','-crf','15',
                         '-pix_fmt','yuv420p','-movflags','+faststart',str(out)],check=True,cwd=root)
    n,d,images = decode(out,[0,450,690,899],900,(1240,528))
    images[690].save(root/'workspace-23.png')
    print(n,d)


if __name__ == '__main__':
    (pair if '--pair' in sys.argv else compare)(sys.argv[1])
