"""Publish time-aligned, local-only courtyard takes into the existing site."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import re

if __package__:
    from . import h43_review as previous
else:
    import h43_review as previous


ROLES = {'home': ('符玄', 'FuXuan'), 'guest': ('流萤', 'firefly')}
WORLDS = {'quiet': '独处', 'visit': '有来访'}
MAIN = {f'{r}-{s}' for r in ROLES for s in WORLDS}
CONTROLS = {
    'uniform': ('格心取样', '改为看每格中心。比较她真正对准的画面有没有可辨认的细节。'),
    'repeat': ('同设置再录', '用相同的世界、身体和开场条件独立再录一次，检查每次运行本身的差异。'),
    'porch': ('换到檐下', '她从亭檐下开始这一段独处。初始位置不同，观察她在另一侧会发现什么。'),
    'noprogress': ('忽略接近进展', '保留原有注意力竞争，暂时忽略手或身体接近目标的实测变化。'),
    'completion': ('身体反馈后再选', '双肩连续达到这次自主表达的幅度后，再决定接下来做什么。保持着同一姿势时，先让其他想法参与选择。'),
    'carry': ('回眸衔接', '重新看见目标时，参照上一刻实际的转头速度，减轻起步时短促的反向跳动。'),
    'acuity': ('余光与正视', '挑选新目标时，画面细节的分量随眼睛实际朝向变化。余光仍能感知运动。'),
    'face': ('神情放松', '肩部动作得到确认后，让嘴角和上半脸逐渐放松。眨眼仍由原来的身体控制。'),
    'bearing': ('复查方向', '回看前，从现在的眼睛位置复查旧方向。已被遮住的目标不再发起这次回望。'),
    'light': ('感受光影', '给注意力增加同一画面位置的亮度变化估计。它只能估计部分表面，无法辨认物体。'),
    'freeze': ('固定亮度读数', '画面里的光照照常变化。只固定传给注意力的亮度读数，与「感受光影」对照。'),
    'release': ('肩臂卸力', '双肩达到意图幅度，心智层也收到反馈后，再逐渐减小维持姿势的力道。'),
    'unbound': ('旧观察重试', '未完成的观察可以在没见到原目标的情况下重新提出。'),
    'legacylanding': ('旧站位', '仍可穿过台阶，但停下时只看遮雨程度和到达距离。'),
    'legacydigits': ('旧手指交接', '任务松手时直接回到自由手姿态。两边都测量最终提交的指节角度。'),
    'linear': ('横向估距对照', '只用左右余量估计走了多远，其他条件保持一致。'),
    'legacyray': ('旧版视线确认', '庭院照常记录她看的位置。只把心智层接收注视的方式换回旧版。'),
    'noposture': ('不记录舒展', '肩背照常活动，但已经实际做过的姿势不会影响下一次选择。'),
    'shadow': ('关闭预测直控', '仍把预测传给灵魂层。只关闭预测建议直接发起的转向和移步，普通转身仍然保留。'),
    'nojepa': ('关闭预测', '保留同一块景物、注意力和动作能力，观察选择位置的差异。'),
    'nophase': ('关闭协调', '保留视线、手部接管和环境，仅停用参考动作的重心与收势配合。'),
    'noexpression': ('关闭开合', '保留原有身体协调，但停用从灵魂层传向肩背和垂手的姿态开合。'),
    'legacyglance': ('旧版注视', '比较普通一瞥也保留未完成权重时，她会看多久。'),
    'legacyreach': ('旧版接手', '保留同版服装避让，对照手臂抬起和回落的路径。'),
    'norefine': ('旧版避让', '保留手腕目标，对照姿态修正范围的变化。'),
    'noclaim': ('关闭续看', '保留景物感知和动作，撤掉继续看同一处的支持。'),
    'world': ('仅环境', '保留环境感知，停用本轮新增的身体联动。'),
    'acting': ('仅身体', '保留身体联动，停用本轮静景感知。'),
    'base': ('基础版', '保留相同角色和底层动作，关闭本轮新增的观察与协调。'),
}
HINTS = {'affect': '姿态表达', 'orient': '转向', 'watch': '随视线观察',
         'pending': '等待提交', 'withdraw': '收回'}
STAGE = {'inspect': '停步看景', 'recall': '回看原处', 'orient': '转向景物',
         'approach': '换位置看', 'verify': '停步确认', 'propose': '考虑换位'}
FIELD = previous.SITE_DATA
ATLAS = FIELD.with_name('atlas.json')


def describe(row):
    state = previous.describe(row)
    if row['motorMotive'] in HINTS:
        state[1] = HINTS[row['motorMotive']]
    if row['owner'] == 'scene':
        state[3] = '庭院静景' if row['witness45'] == '1' else '转向静景'
        if row['aligned'] == '1' and row['witness45'] == '1':
            state[3] = '已对准静景'
    if row['owner'] == 'orient':
        state[3] = '回看原处' if row['stage45'] == 'recall' else '转向中'
    if row['stage45'] in STAGE and row['intent'] in ('rest', 'observe', 'stroll'):
        state[2] = STAGE[row['stage45']]
    if row.get('armPurpose45') == 'LostCue' and state[-1] == '无专项控制':
        state[4] = '目标消失，未伸手'
    if (row.get('armPurpose45') == 'Style' and row.get('owner') == 'none'
            and state[-1] == '无专项控制' and row.get('posture45') == '1'):
        # Match the current wish. A prior receipt is never evidence that
        # this posture was seen, or that the expression is finished.
        if int(row['soulGoal']) > 0 and row['shownGoal45'] == row['soulGoal']:
            state[-1] = '双肩已反馈'
        elif abs(float(row['measuredOpening45'])) >= .10:
            state[-1] = '肩部在表达'
    return state


def sight(row):
    if row['owner'] != 'scene' or row['aligned'] != '1' or row['witness45'] != '1':
        return None
    u, v = float(row['aimU45']), float(row['aimV45'])
    if not (math.isfinite(u) and math.isfinite(v)):
        raise ValueError('视线坐标无效')
    if 0 <= u <= 1 and 0 <= v <= 1:
        return [round(u*10000), round((1-v)*10000)]
    return None


def changes(rows, role):
    trace, aim = [], []
    prior = marker = None
    for tick, row in enumerate(rows):
        body = role if role else ('guest' if 2700 <= tick < 6000 else 'home')
        if (row['source'] != 'M17' or row['policy'] != 'C' or row['role45'] != ROLES[body][1]
                or row['lens45'] != '1' or int(row['frame']) != tick
                or not abs(float(row['time']) - tick/60) < .001):
            raise ValueError(f'第 {tick} 帧的身体、时钟或镜头不一致')
        state = describe(row)
        if role is None:
            state[0] = ROLES[body][0]+' · '+state[0]
        if state != prior:
            trace.append([tick, *state])
            prior = state
        # The movie has one frame for every two simulation ticks. Keep the
        # actual centre to a pixel on a 1920-wide screen, including exits.
        xy = sight(row)
        if xy is None and marker is not None:
            aim.append([tick])
            marker = None
        elif xy is not None and (marker is None or
                abs(marker[0]-xy[0]) >= 5 or abs(marker[1]-xy[1]) >= 9):
            aim.append([tick, *xy])
            marker = xy
    return trace, aim


def checked(folder, slug, stat):
    role, world, *_ = slug.split('-')
    if role not in ROLES or world not in (*WORLDS, 'exchange'):
        raise ValueError('未知角色或外界')
    if (stat['audit']['violations'] or stat['body']['role45'] != ROLES[role][1]
            or stat['camera']['missing'] or not stat['camera']['frames'] == 4500
            or stat['camera']['seconds'] != 150 or stat['camera']['fps'] != 30
            or (stat['camera']['width'], stat['camera']['height']) != (1920, 1080)
            or (('-h41quiet' in stat['inputs']['flags']) != (world == 'quiet'))
            or (('-h42exchange' in stat['inputs']['flags']) != (world == 'exchange'))):
        raise ValueError('证据不完整或与情境不符 · '+slug)
    for ext in ('mp4','csv','webp'):
        src = folder / f'{slug}.{ext}'
        if src.resolve().parent != folder.resolve() or not src.stat().st_size:
            raise ValueError('缺失片段 · '+slug)
        with src.open('rb') as stream:
            if hashlib.file_digest(stream, 'sha256').hexdigest() != stat[ext+'_sha256']:
                raise ValueError('片段与实录清单校验不一致 · '+slug)
    with (folder / f'{slug}.csv').open('r', encoding='utf-8-sig', newline='') as stream:
        rows = list(csv.DictReader(stream))
    if len(rows) != 9000 or any(rows[-1][k] != '600' for k in ('brainTicks','soulTicks','m18Ticks')):
        raise ValueError('需要连续两分半的决策记录 · '+slug)
    if world == 'quiet' and any(r['owner'] in ('point','caller') or r['call'] != '0'
                                or r['point'] != '0' or float(r['rain'])>0 for r in rows):
        raise ValueError('独处场次含有来访事件')
    return rows

def quiet_marks(stat, rows):
    marks = {0: '开场'}
    def add(time, label):
        t = max(0, math.floor(time))
        if 3 <= t <= 147 and all(abs(t-other) >= 8 for other in marks):
            marks[t] = label
            return True
        return False
    for step in stat['observation']['steps']:
        if add(step['start']-1, '移步前'):
            break
    for recall in stat['audit']['recalls']:
        if recall['acquired'] == recall['sought'] and add(recall['start']-1, '回看前'):
            break
    # Surface the longest stretch in which the same acknowledged shoulder
    # intention still occupied the body. Keep the quiet take intact.
    spans = []
    first = None
    for i, r in enumerate(rows):
        held = (r.get('posture45') == '1' and r.get('armPurpose45') == 'Style'
                and r.get('owner') == 'none' and int(r['soulGoal']) > 0
                and r['soulGoal'] == r['shownGoal45'])
        if first is not None and (not held or rows[first]['soulGoal'] != r['soulGoal']):
            spans.append((i-first, first))
            first = None
        if held and first is None:
            first = i
    if first is not None:
        spans.append((len(rows)-first, first))
    for duration, start in sorted(spans, key=lambda pair: -pair[0]):
        if duration >= 120 and add(start/60-1, '肩部反馈前'):
            break
    for t in (4, 40, 78, 113, 134):
        if len(marks) >= 6:
            break
        for i in range(60*t, min(60*(t+28),len(rows)),30):
            if sight(rows[i]) is not None and add(i/60, '看向静景'):
                break
    return [[t, marks[t]] for t in sorted(marks)]


def film(folder, slug, stat):
    role, world, *mode = slug.split('-')
    name = ROLES[role][0]
    rows = checked(folder, slug, stat)
    trace, aim = changes(rows, role)
    label = name+' · '+WORLDS.get(world,'换景')
    if world == 'quiet':
        marks = quiet_marks(stat, rows)
        note = '庭院里只有她。没有光蝶、呼唤和雨。'
    elif world == 'exchange':
        marks = [[0,'开场'],[29,'初访'],[40,'换景前'],[43,'换景后']]
        note = '第 42 秒撤去来访，保留同一具身体。观察未完成的动作和视线如何收回。'
    else:
        marks = [[0,'开场'],[29,'初访'],[58,'初唤前'],[76,'再访'],[105,'起雨'],[133,'再唤前']]
        note = '两次光蝶来访，雨前和雨中各一次呼唤。呼唤是外部信号，原片静音。'
    if mode:
        label, note = CONTROLS[mode[0]]
        same = stat.get('matched')
        if same:
            if same['same_start'] and same['fixed_preroll']:
                start = same['common_start_s']
                if start == 150:
                    note += ' 两片记录的朝向、姿势和决策字段全程一致。'
                elif start >= 1:
                    note += f' 前 {start:.1f} 秒的姿势和决策采样相同。'
            else:
                note += ' 两次起录的预热或姿势有差异，只供比较整体效果。'
    base = folder.parent.name+'/'+folder.name+'/'+slug
    clip = dict(slug='h45-'+slug, label=label, src=base+'.mp4',
                poster=base+'.webp', note=note, marks=marks)
    if slug in MAIN:
        clip.update(policy=name, world=WORLDS[world])
    clip.update(trace=trace)
    if aim:
        clip.update(aim=aim)
    return clip


def statistics(stat, role):
    obs = stat['observation']
    framing = stat['audit']['framing']
    n = framing['confirmed_frames']
    portion = f'{framing["together_frames"]/n:.0%}' if n else '无记录'
    moved = len(obs['steps'])
    better = obs['outcomes'].get('improved',0)
    return (f'{role}独处时，有 {n/60:.1f} 秒对准庭院静景，其中 {portion} 的时间人与目标同框。'
            f'为改善视野发起 {moved} 次移步，{better} 次测得观测质量提高。')


def check_switch(meta, cohort):
    ref = cohort['guest-visit']
    seats = meta['receipts']
    if (meta['inputs']['assembly'] != ref['inputs']['assembly'] or
            meta['inputs']['body'] != ref['inputs']['body'] or
            meta['world_sha256'] != ref['world_sha256'] or
            '-h45swap' not in meta['inputs']['flags'] or
            meta['totals'] != {'fuxuan':380, 'firefly':220} or
            [s['pack'] for s in seats] != ['fuxuan','firefly','fuxuan'] or
            [int(s['tick']) for s in seats] != [0,2700,6000] or
            [int(s['brainBefore']) for s in seats] != [0,0,180] or
            len({s['actor'] for s in seats}) != 3 or
            any(int(s['activeBodies']) != 1 or not 0<=float(s['seconds'])<120 for s in seats) or
            meta['camera']['missing'] or meta['camera']['frames'] != 4500 or
            (meta['camera']['width'],meta['camera']['height'],meta['camera']['seconds'],
             meta['camera']['fps']) != (1920,1080,150,30)):
        raise ValueError('角色切换与本组实录不一致')


def switch_program(folder, cohort):
    src = folder / 'switch.json'
    if src.resolve() != src:
        raise ValueError('无效的换人记录')
    meta = json.loads(src.read_bytes())
    check_switch(meta,cohort)
    for ext in ('mp4','roles.csv','csv','webp'):
        src=folder/('switch.'+ext)
        if src.resolve()!=src or not src.stat().st_size:
            raise ValueError('换人素材丢失')
        with src.open('rb') as f:
            if hashlib.file_digest(f,'sha256').hexdigest() != meta[ext+'_sha256']:
                raise ValueError('换人证据与实录不一致')
    with (folder/'switch.roles.csv').open(encoding='utf-8-sig',newline='') as f:
        if list(csv.DictReader(f)) != meta['receipts']:
            raise ValueError('角色切换记录不一致')
    with (folder/'switch.csv').open(encoding='utf-8-sig',newline='') as f:
        rows = list(csv.DictReader(f))
    if len(rows)!=9000:
        raise ValueError('换人实录不完整')
    for i,(first,last) in enumerate(((0,2700),(2700,6000),(6000,9000))):
        seat=meta['receipts'][i]
        for tick in range(first,last):
            r=rows[tick]
            count=int(seat['brainBefore'])+1+(tick-first)//15
            if (int(r['epoch'])!=i+1 or r['actorId']!=seat['actor']
                    or not all(int(r[k])==count for k in ('brainTicks','m18Ticks','soulTicks'))):
                raise ValueError('切换时继承了另一位角色的进度')
    trace,aim=changes(rows,None)
    base=folder.parent.name+'/'+folder.name+'/switch'
    s1,s2=(float(r['seconds']) for r in meta['receipts'][1:])
    clip=dict(slug='h45-switch',label='符玄 → 流萤 → 符玄',src=base+'.mp4',poster=base+'.webp',
              marks=[[0,'开场'],[43,'换人前'],[45,'流萤'],[58,'初唤前'],[98,'回来前'],[100,'符玄'],[133,'再唤前']],
              note=f'第 45 秒换到流萤，第 100 秒换回符玄。录像暂停了两次加载，分别用时 {s1:.1f} 秒和 {s2:.1f} 秒。',trace=trace,aim=aim)
    return dict(name='她回来的时候',kind='H45 · 角色切换',title='她回来的时候',scene='life',
                clips=[clip],
                result='同一间庭院里，流萤接到第一声呼唤，符玄回来后听见第二声。切回时恢复符玄自己的决策进度。',
                limit=f'两次加载和预热分别用了 {s1:.1f} 秒、{s2:.1f} 秒，期间录像时钟暂停。这里验证角色接续，日用版尚未开放这个操作。',
                evidence=['一条实录，一个进程。每次重建身体、清空上一个人的视线和动作目标。',
                          '离开前符玄已做过 180 次决策。流萤从零开始，做了 220 次。回来后符玄从第 181 次接着走，累计 380 次。',
                          '只核对庭院内的角色状态。聊天记忆和跨进程存档另行验证。'])


def local_trial(root, assembly):
    """Publish a path only after the same local player survived a real probe."""
    play = root/'Play'
    marker = play/'ready.txt'
    if not marker.is_file():
        return None
    if marker.resolve(strict=True) != marker.absolute():
        raise ValueError('体验入口不能跳出本机目录')
    code = marker.read_text('ascii').strip()
    if not re.fullmatch('[0-9a-f]{32}',code):
        raise ValueError('无效的本机复核记录')
    def read(path):
        if path.resolve(strict=True) != path.absolute() or not path.is_file():
            raise ValueError('本机体验缺少验证记录')
        return path.read_bytes()
    catalog = json.loads(read(play/'trial.json'))
    run = play/'Runs'/code/'stage'
    proof = json.loads(read(run/'probe.json'))
    if catalog.get('assembly')!=assembly or proof.get('assembly')!=assembly:
        return None
    filename = '池畔的午后.pyw'
    views = proof.get('view_hashes',{})
    if (catalog.get('local_only') is not True or proof.get('ticks',0)<9180
            or proof.get('actions') != 14
            or [r.get('pack') for r in proof['roles']] != ['fuxuan','firefly','fuxuan']
            or any(int(r.get('activeBodies',0))!=1 for r in proof['roles'])
            or set(views) != {'120','1500','3500','4480','7050'}
            or len(set(views.values())) != 5
            or any(hashlib.sha256(read(run/f'view-{i}.png')).hexdigest()!=v for i,v in views.items())
            or hashlib.sha256(read(play/filename)).hexdigest()!=catalog['files'][filename]
            or hashlib.sha256(read(play/'Garden/Rain_Data/Managed/Assembly-CSharp.dll')).hexdigest()!=assembly):
        raise ValueError('本机体验与实机复核不匹配')
    link=play/'池畔的午后.lnk'
    entry=json.loads(read(play/'entry.json'))
    if entry.get('run')!=code or hashlib.sha256(read(link)).hexdigest()!=entry.get('sha256'):
        raise ValueError('本机体验入口已变更')
    return str(link)


def snapshot(plan, folder):
    if (not re.fullmatch(r'[0-9]{8}-H45-show',folder.parent.name)
            or not re.fullmatch(r'r[0-9]{1,3}-wide(?:-open(?:-spot(?:-ground)?)?)?',folder.name)
            or folder.resolve(strict=True) != folder.absolute()):
        raise ValueError('只允许发布本机 H45 实录')
    data = json.loads((folder/'h45.json').read_text('utf-8-sig'))
    if not MAIN.issubset(data) or len({x['inputs']['assembly'] for x in data.values()}) != 1:
        raise ValueError('同一构建的四条主片缺失或混用')
    scenes, bodies = {}, {}
    groups = {}
    for slug, stat in data.items():
        role, world, *mode = slug.split('-')
        if (role not in ROLES or world not in (*WORLDS, 'exchange')
                or mode and (len(mode)!=1 or mode[0] not in CONTROLS)):
            raise ValueError('未知对照项 · '+slug)
        if (stat['world_sha256'] != scenes.setdefault(world,stat['world_sha256']) or
                stat['body'] != bodies.setdefault(role,stat['body'])):
            raise ValueError('外界输入或角色配置不一致 · '+slug)
        if slug not in MAIN:
            groups.setdefault((role,world),[]).append(slug)
    if len(set(scenes.values())) != len(scenes):
        raise ValueError('独处、来访、换景需要不同的外界输入')
    main = [film(folder, f'{r}-{t}', data[f'{r}-{t}']) for r in ROLES for t in WORLDS]
    if any(not c.get('aim') for c in main):
        raise ValueError('缺少已对准静景的同框证据')
    notes = [statistics(data[r+'-quiet'],ROLES[r][0]) for r in ROLES]
    top = dict(name='她在看什么', kind='H45 · 双角色', title='池畔的午后', scene='life',
               axisLabel='角色', syncFrom=0, clips=main,
               result='把光蝶和呼唤拿走，留她独自在庭院里。再换一个人，看看同一阵雨里，她们怎样回头。',
               limit='四条原片各自启动录制。站内切换只对齐外界时钟。日用版仍是 R31。',
               evidence=['同一版 M17 和灵魂层、M18，各用自己的骨架、衣物与接触参数。每段连续 150 秒，画面每秒 30 帧，动作记录每秒 60 次。', *notes,
                         '镜头跟随已经对准的位置。视线标记显示的是图像区域，不能证明她知道那是什么，也不能据此判断喜好。',
                         '预测次数包含未执行的建议。移步后复测的是可见度、视角和细节，不代表主观满足。'])
    program=[top]
    if (folder/'switch.json').is_file():
        program.append(switch_program(folder,data))
    for (role, world), slugs in groups.items():
        caption = ROLES[role][0]+' · '+WORLDS.get(world,'换景')
        if world=='exchange':
            program.append(dict(name='客人离开后',kind='H45 · 原地换景',title='同一具身体，另一段午后',
                scene='life',supplement=True,clips=[film(folder,key,data[key]) for key in slugs],
                result='在来访途中切到独处，保留同一位庭院居民和已经过的时间。',
                limit='只验证庭院内的外界切换。日用桌面与洞天的来回仍待验证。',
                evidence=['世界切换时清理已经离开的目标，再从当下景物取样。切换前后共用同一部录像。']))
            continue
        title = '停下脚步之后' if world=='quiet' else '一场雨的距离'
        ref = next(c for c in main if c['slug']=='h45-'+role+'-'+world)
        # Use an explicit link to the same media for the comparison clock.
        full = {k:v for k,v in ref.items() if k not in ('policy','world')}
        full.update(slug=ref['slug']+'-reference',label='完整接入')
        program.append(dict(name=caption,kind='H45 · 单项对照',title=title,scene='life',
            supplement=True,syncFrom=0,clips=[full]+[film(folder,key,data[key]) for key in slugs],
            result='在同一时刻切换，比较不同条件下的选择与动作。',
            limit='外界输入相同。角色一旦改变站位，后续能看到的景物也会变，不能把每一帧的差异都归给一个开关。',
            evidence=['各段使用同一版程序和角色资源，控制项见片段下方。可暂停后切换，保留时间。']))
    review=plan['review']
    launcher=local_trial(folder.parent,data['home-quiet']['inputs']['assembly'])
    review.pop('rehearsal',None)
    if launcher:
        review['rehearsal']=launcher
    review['program']=program+[part for part in review['program'] if not part['clips'][0]['slug'].startswith('h45-')]
    titles = {'h43-c-visit':'谁在做决定', 'resident-afternoon':'庭院与日用的共用身体',
              'pond-afternoon':'第一次等到光蝶'}
    for part in review['program']:
        first = part['clips'][0]['slug']
        if first in titles:
            part['listTitle'] = titles[first]
    integration=plan['integration']
    rows=[
        ['庭院静景','H45 · 自我与世界','从背景采样能看见的区域，用眼睛和身体的实际朝向确认，再根据观测质量决定是否换位。','没有为云、树或池水指定动作。只能说明她对准了某处，不能证明她理解景物。'],
        ['转身与收势','H45 · 身体表达','从可用的 MMD 数据估计各部分的先后关系，实时配合视线、肩背与空闲的双手。','没有训练新运动模型。转动顺滑度和衣物穿插仍需看连续录像。'],
        ['第二个身体','H45 · 本机验证','两套角色资源复用同一运动程序。流萤单独校准比例、材质和物理参数。','原始模型不随分发包提供。新角色仍需转换、绑定和实机复核。']]
    # Keep the daily record and the other releases in their original positions.
    existing = integration['rows']
    at = next((i for i, r in enumerate(existing) if r[1].startswith('H45 · ')), len(existing))
    existing[:] = [r for r in existing if not r[1].startswith('H45 · ')]
    existing[at:at] = rows
    return previous.format_plan(plan)


def update(folder, check=False):
    old = FIELD.read_text('utf-8')
    text = snapshot(json.loads(old), folder)
    if old != text:
        if check:
            raise ValueError(FIELD.name+' 与证据不一致')
        FIELD.write_bytes(text.encode('utf-8'))


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('--check',action='store_true')
    opts=parser.parse_args()
    update(opts.folder,opts.check)
