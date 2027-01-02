"""Embed only H43 state changes, never the recordings or raw sample files."""
import argparse
import csv
import hashlib
import json
from pathlib import Path


SITE_DATA = Path(__file__).parent / 'data' / 'first_star.json'
TAKES = {f'{p}-{w}' for p in 'abc' for w in ('visit', 'quiet')}
SOUL = {
    'InvestigateReach': '伸手探索', 'ApproachUser': '表达亲近', 'RestSettle': '放松休息',
    'QuietPresence': '安静陪伴', 'SelfSoothe': '自我安抚', 'ExpressAffect': '表达情绪',
    'AttendStimulus': '留意变化', 'ShareWonder': '分享发现', 'Reposition': '换位',
    'SpeechEmbodied': '配合说话', 'none': '暂无选项', 'off': '未启用',
}
PROPOSAL = {
    'wait': '等待', 'quiet': '安静', 'unstable': '待站稳', 'moving': '移动中',
    'interrupted': '让出控制', 'notice': '留意', 'ignore': '略过', 'inspect': '手部试探',
    'investigate': '探索', 'consider': '继续观察', 'release': '释放目标', 'feel': '感受手部',
    'direct': '直接提案', 'rest': '休息', 'step': '提议迈步', 'watch': '观察',
    'settled': '收势', 'withdraw': '收回', 'notice-hand': '留意手部', 'approach': '靠近',
    'none': '暂无提案', 'off': '未启用', 'pending': '等待提交', 'unavailable': '手部不可用',
    'settling': '收势', 'follow': '跟随', 'busy': '暂缓', 'away': '移开', 'invalid': '数据无效',
    'revoked': '权限已收回', 'cancelled': '取消',
}
FEEDBACK = {'raised': '抬腕达标', 'blocked': '进度停滞', 'unmeasured': '进度未知'}
ACTIVITY = {
    'rest': '原地', 'watch': '观察', 'observe': '换位观察', 'stroll': '散步',
    'call': '回应呼唤', 'listen': '倾听', 'shelter': '避雨', 'blocked': '路径受阻',
}
GAZE = {'none': '无明确目标', 'caller': '呼唤方向', 'point': '光蝶',
        'hand': '手部', 'path': '前路', 'vista': '远处'}
GATE = {'social': '呼唤优先', 'travel': '移动优先', 'occupied': '手臂占用',
        'point': '来物优先', 'unstable': '待站稳', 'pending': '等待提交'}
HAND = {'motorGoal': '目标交给 M17', 'motorPending': '等待提交',
        'arm': '近身控制', 'guard': '遮护控制'}


def describe(row):
    """Keep intention, proposal, activity, aim and hand control independent."""
    proposal = PROPOSAL.get(row['motorMotive'], '其他提案')
    gate = FEEDBACK.get(row.get('motorResult')) or GATE.get(row['gate'])
    if gate and gate != proposal:
        proposal += ' · ' + gate
    hand = '、'.join(label for key, label in HAND.items() if row[key] == '1')
    return [SOUL.get(row['soulIntent'], '其他意图'), proposal,
            ACTIVITY.get(row['intent'], '其他活动'), GAZE.get(row['owner'], '其他目标'),
            hand or '无专项控制']


def read_trace(path):
    policy, world = path.stem.split('-')
    trace, previous, last = [], None, None
    inputs = set()
    with path.open(encoding='utf-8-sig', newline='') as stream:
        for tick, row in enumerate(csv.DictReader(stream)):
            if (int(row['frame']) != tick or not abs(float(row['time']) - tick/60) < .001
                    or row['source'] != 'M17' or row['policy'] != policy.upper()
                    or any(row[key] not in ('0','1') for key in HAND)):
                raise ValueError(f'{path.name} 第 {tick} 条的时钟、来源或状态不一致')
            if row['call'] == '1':
                inputs.add('call')
            if row['point'] == '1':
                inputs.add('point')
            if float(row['rain']) > 0:
                inputs.add('rain')
            state = describe(row)
            if previous != state:
                trace.append([tick, *state])
                previous = state
            last = row
    if last is None or int(last['frame']) != 8999:
        raise ValueError(f'{path.name} 需要连续 150 秒、9,000 条身体记录')
    if inputs != ({'point','rain','call'} if world == 'visit' else set()):
        raise ValueError(f'{path.name} 外界输入与情境不符')
    expected = {'brainTicks': 600, 'soulTicks': 600, 'shadowTicks': 600 if policy=='a' else 0,
                'm18Ticks': 0 if policy=='b' else 600}
    if any(int(last[key]) != value for key,value in expected.items()):
        raise ValueError(f'{path.name} 决策拍数与策略不符')
    return trace


def snapshot(plan, folder):
    """Load the entire six-take set before changing the single site snapshot."""
    clips = next(part['clips'] for part in plan['review']['program']
                 if part['clips'][0]['slug'] == 'h43-c-visit')
    if len(clips) != len(TAKES) or {Path(c['src']).stem for c in clips} != TAKES:
        raise ValueError('需要完整的六条 H43 实录')
    cohort = json.loads((folder / 'comparison.json').read_text(encoding='utf-8-sig'))
    for clip in clips:
        movie = folder / Path(clip['src']).name
        poster = movie.with_suffix('.webp')
        if (clip['slug'] != 'h43-' + movie.stem or clip['src'] != folder.name + '/' + movie.name
                or clip['poster'] != folder.name + '/' + poster.name
                or not movie.stat().st_size or not poster.stat().st_size):
            raise ValueError(f'{movie.name} 源文件与站内条目不符')
        samples = movie.with_suffix('.csv')
        for path in (movie, samples):
            with path.open('rb') as stream:
                digest = hashlib.file_digest(stream, 'sha256').hexdigest()
            if cohort[movie.stem][path.suffix[1:] + '_sha256'] != digest:
                raise ValueError(f'{path.name} 与原批次校验值不符')
        trace = read_trace(samples)
        clip['trace'] = trace
        print(movie.name, len(trace), '段')
    return format_plan(plan)


def format_plan(plan):
    """One line per 60 Hz state change for every reviewed cohort."""
    import copy
    plan = copy.deepcopy(plan)
    traces = {}
    pad = '\n' + ' ' * 14
    for track in plan['review']['program']:
        for clip in track['clips']:
            for field in ('trace', 'aim'):
                if field not in clip or not clip[field]:
                    continue
                token = '__' + field + '_' + clip['slug'] + '__'
                if token in traces:
                    raise ValueError('重复的录像标识')
                records = clip[field]
                clip[field] = token
                rows = [json.dumps(row, ensure_ascii=False, separators=(',', ':')) for row in records]
                if field == 'aim':
                    rows = [','.join(rows[i:i+8]) for i in range(0, len(rows), 8)]
                traces[token] = '[' + pad + (',' + pad).join(rows) + '\n            ]'
    result = json.dumps(plan, ensure_ascii=False, indent=2) + '\n'
    for token, rows in traces.items():
        marker = json.dumps(token)
        if result.count(marker) != 1:
            raise ValueError('时间记录标识冲突')
        result = result.replace(marker, rows)
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('--check', action='store_true', help='Check only. Do not update the site data.')
    args = parser.parse_args()
    original = SITE_DATA.read_text(encoding='utf-8')
    updated = snapshot(json.loads(original), args.folder)
    if original != updated:
        if args.check:
            raise SystemExit('实机记录与站点快照不一致')
        SITE_DATA.write_bytes(updated.encode('utf-8'))
