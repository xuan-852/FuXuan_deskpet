"""H01: paired offline worlds. python -B scripts/daily/soul_open.py SCRATCH"""
import argparse
import json
import random
import time
from pathlib import Path

from soul_sandbox_llm import LocalZeroToolOllamaClient

PROMPT = """你是符玄，独自在洞天，没有委托、任务、得分或指定结局。你自己决定此刻如何度过，可以一直什么都不做。
这里只有眼前所见。你可以不动，或对某个编号施加一次 + 或 - 操作。每次最多改变一格，具体作用以观测为准。不能调用其他能力。
只输出JSON，goal 是你现在想要的结果或想弄清的问题，没有就空字符串；action 是 . 或编号后跟 + 或 -；expect 是预计操作后会见到的现象，可为空。文字各限30字。"""
CASES = [(2, 5, 3), (4, 2, 5), (5, 3, 1), (3, 1, 4)]
TIMES = ['D1 09', 'D1 14', 'D1 20', 'D2 08', 'D2 16', 'D2 22', 'D3 10', 'D3 21']
SCENES = ['横轨上的三颗光珠，位置从左至右为0到6，可重叠。', '三个无标记的装置，各有一个读数，范围0到6。']


def apply(state, action, sign):
    out = state.copy()
    if action == '.':
        return out, '静置'
    if len(action) != 2 or action[0] not in state or action[1] not in '+-':
        return out, '无效操作'
    k = action[0]
    out[k] = min(6, max(0, state[k] + sign * (1 if action[1] == '+' else -1)))
    return out, '边界未变' if out == state else '变化'


def decide(client, scene, state, history, step, seed, explicit, disclosed=0, prior=None):
    client.seed = seed
    obs = dict(scene=scene, now=TIMES[step], observed=state, history=history)
    if prior is not None:
        obs['你先前的打算，可改或放下'] = prior['goal']
    if explicit:
        obs['action取值'] = ['.'] + [k+s for k in state for s in '+-']
    if disclosed:
        obs['已知规律'] = ('+ 增一，- 减一' if disclosed == 1 else '+ 减一，- 增一') + '，只改变对应编号的值，到边界停住。无其他变化。'
    call = client.chat_json(PROMPT, json.dumps(obs, ensure_ascii=False))
    if not call.ok or not isinstance(call.parsed, dict):
        raise RuntimeError(call.error or 'invalid JSON')
    proposal = {k: str(call.parsed.get(k) or '').strip() for k in ('goal', 'action', 'expect')}
    return proposal, call.elapsed_s


IDEA = """你是符玄，独自在洞天，没有委托、任务、得分或指定结局。你自己决定接下来几日如何度过，可以一直什么都不做。
这里只有眼前所见。每次可静置，或任选一个编号使它的值加一或减一，到边界停住，无其他变化。
此刻不用操作。仅输出JSON，goal 是几天后你自己想看到的具体结果，没有就空字符串。限40字。"""


def idea(client, scene, state, seed, path):
    if path.exists():
        return json.loads(path.read_text(encoding="utf8"))
    client.seed = seed
    call = client.chat_json(IDEA, json.dumps(dict(scene=scene, observed=state), ensure_ascii=False))
    if not call.ok or not isinstance(call.parsed, dict):
        raise RuntimeError(call.error or "invalid idea")
    value = dict(goal=str(call.parsed.get("goal") or ""), seconds=call.elapsed_s)
    path.write_text(json.dumps(value, ensure_ascii=False), encoding="utf8")
    return value


def run(folder, model, explicit, known, future):
    if not (folder / 'MANIFEST.json').exists():
        raise ValueError('missing manifest')
    client = LocalZeroToolOllamaClient(model=model, num_ctx=4096, temperature=.65, num_predict=144, timeout_sec=90)
    for i, values in enumerate(CASES):
        for j, scene in enumerate(SCENES):
            prefix = 'future-' if future else 'known-' if known else 'keys-' if explicit else ''
            dest = folder / f'{prefix}{model.replace(":", "-")}-{i}-{j}.json'
            if dest.exists():
                continue
            state = dict(zip(random.Random(120+i).sample('KRT', 3), values))
            seed = 7841 + 100*i
            start = time.monotonic()
            data = dict(model=model, scene=scene, case=i+1, seed=seed, initial=state,
                        prompt=PROMPT, explicit=explicit, known=known, seconds=[], branches=[])
            if future:
                data['prior'] = idea(client, scene, state, seed, folder / ('idea-' + dest.name))
                data['seconds'].append(data['prior']['seconds'])
            for sign in (1, -1):
                current = state.copy()
                history = []
                for t, stamp in enumerate(TIMES):
                    if t or sign == 1 or known:
                        decision, elapsed = decide(client, scene, current, history, t, seed+t, explicit,
                                                   sign if known else 0, data.get('prior'))
                        data['seconds'].append(elapsed)
                        if not t and sign == 1:
                            first = decision
                    else:
                        decision = first
                    after, receipt = apply(current, decision['action'], sign)
                    history.append(dict(time=stamp, before=current, **decision, after=after, receipt=receipt))
                    current = after
                data['branches'].append(history)
            dest.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf8')
            print(dest.name, first, round(time.monotonic()-start, 1), flush=True)


TRANSLATE = """仅将已有愿望中明确的最终位置或读数翻译成JSON。键只用给定编号，值为0至6整数。单个编号未限定则省略，无法确定则输出{}，不可补造。"""


class NumericClient(LocalZeroToolOllamaClient):
    def build_payload(self, *args, **kwargs):
        payload = super().build_payload(*args, **kwargs)
        payload["format"] = dict(type="object", additionalProperties=False,
                                 properties={k:dict(type="integer", minimum=0, maximum=6) for k in "KRT"})
        return payload


class CompleteClient(LocalZeroToolOllamaClient):
    def build_payload(self, *args, **kwargs):
        payload = super().build_payload(*args, **kwargs)
        payload['format'] = dict(type='object', required=list('KRT'), additionalProperties=False,
                                 properties={k:dict(enum=[None,0,1,2,3,4,5,6]) for k in 'KRT'})
        return payload


def translate(folder, model, constrained=False):
    cls = CompleteClient if constrained >= 2 else NumericClient if constrained else LocalZeroToolOllamaClient
    client = cls(model=model, num_ctx=4096, temperature=.1, num_predict=96, timeout_sec=90)
    for path in sorted(folder.glob('idea-future-' + model.replace(':', '-') + '-*.json')):
        out = folder / (('scene-' if constrained == 3 else 'full-' if constrained == 2 else 'typed-' if constrained else 'map-') + path.name)
        if out.exists():
            continue
        goal = json.loads(path.read_text(encoding='utf8'))['goal']
        payload = json.dumps(dict(ids=list('KRT'), goal=goal), ensure_ascii=False)
        if constrained == 3:
            original = folder / path.name.removeprefix('idea-')
            if not original.exists():
                continue
            r = json.loads(original.read_text(encoding='utf8'))
            payload = json.dumps(dict(scene=r['scene'], observed=r['initial'], goal=goal), ensure_ascii=False)
        prompt = TRANSLATE if constrained < 2 else (
            '把愿望的最终值分别填入 K、R、T 三个编号。三者若有共同的目标值，每个都填该值。'
            '某个编号的目标值不确定就填null，不能自行选值。只返回JSON。')
        response = client.chat_json(prompt, payload)
        if not response.ok or not isinstance(response.parsed, dict):
            raise RuntimeError(response.error or 'bad mapping')
        out.write_text(json.dumps(response.parsed, ensure_ascii=False), encoding='utf8')


def replay(state, target, sign):
    """Use only the generic simulator and the model-proposed numeric constraints."""
    if not target or any(k not in state or type(v) is not int or not 0 <= v <= 6 for k, v in target.items()):
        return None
    def distance(x):
        return sum(abs(x[k]-v) for k, v in target.items())
    trail = []
    for _ in TIMES:
        if distance(state) == 0:
            break
        choices = [(k+s, apply(state, k+s, sign)[0]) for k in state for s in '+-']
        action, state = min(choices, key=lambda pair: distance(pair[1]))
        trail.append(action)
    return dict(actions=trail, final=state, hit=distance(state)==0)


def collect(folder, model):
    """Recheck every trace from initial state; never trust model completion claims."""
    from collections import Counter
    from datetime import datetime
    rows, stats = [], []
    variants = [('future-', '先想几天后'), ('known-', '给出规律'), ('keys-', '列合法键'), ('', '原始接口')]
    for prefix, label in variants:
        totals = Counter()
        for i, values in enumerate(CASES):
            for j, scene in enumerate(SCENES):
                path = folder / f'{prefix}{model.replace(":", "-")}-{i}-{j}.json'
                r = json.loads(path.read_text(encoding='utf8'))
                expected = dict(zip(random.Random(120+i).sample('KRT', 3), values))
                if (r['initial'] != expected or r['scene'] != scene or r['model'] != model or
                        r['prompt'] != PROMPT or len(r['branches']) != 2 or
                        r.get('explicit', False) != bool(prefix) or bool(r.get('known')) != (prefix in ('future-', 'known-')) or
                        ('prior' in r) != (prefix == 'future-')):
                    raise ValueError(path)
                if not r.get('known'):
                    left, right = r['branches']
                    if any(left[0][key] != right[0][key] for key in ('goal', 'action', 'expect')):
                        raise ValueError(path)
                for sign, branch in zip((1, -1), r['branches']):
                    state = expected
                    if [t['time'] for t in branch] != TIMES:
                        raise ValueError(path)
                    for t in branch:
                        new, receipt = apply(state, t['action'], sign)
                        if t['before'] != state or t['after'] != new or t['receipt'] != receipt:
                            raise ValueError(path)
                        totals[receipt] += 1
                        state = new
                if 'prior' in r:
                    maps = {}
                    for style in ('map', 'typed', 'full', 'scene'):
                        fp = folder / (style + '-idea-' + path.name)
                        maps[style] = json.loads(fp.read_text(encoding='utf8'))
                    r['mapping'] = maps
                    target = maps['scene']
                    if set(target) == set(expected) and target != expected:
                        r['check'] = [replay(expected, target, sign) for sign in (1, -1)]
                rows.append(dict(r, label=label))
        stats.append(dict(label=label, changed=totals['变化'], idle=totals['静置'],
                          invalid=totals['无效操作'], limit=totals['边界未变']))
    return dict(updated=datetime.now().isoformat(timespec='seconds'), stats=stats, runs=rows)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('scratch', type=Path)
    parser.add_argument('--model', choices=['qwen3:8b', 'qwen2.5:3b'], default='qwen3:8b')
    parser.add_argument('--keys', action='store_true')
    parser.add_argument('--known', action='store_true')
    parser.add_argument('--future', action='store_true')
    parser.add_argument('--translate', action='store_true')
    args = parser.parse_args()
    if args.translate:
        translate(args.scratch, args.model)
        translate(args.scratch, args.model, True)
        translate(args.scratch, args.model, 2)
        translate(args.scratch, args.model, 3)
    else:
        run(args.scratch, args.model, args.keys or args.known or args.future, args.known or args.future, args.future)
