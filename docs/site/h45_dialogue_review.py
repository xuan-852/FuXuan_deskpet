"""Pin the synthetic situations and publish only the six visible local conversations."""
import argparse
from hashlib import sha256
import json
from pathlib import Path

from h43_review import format_plan

SITE = Path(__file__).resolve().parent
PLAN = SITE / 'data/first_star.json'
SCENES = SITE.parents[1] / 'scripts/test/h45_dialogue_turns_scenarios.json'
QUESTIONS = '26b2f913d7d93ffa6d1f48d9e612c5019c19ad3c7f255eed97242893e83dd398'
RUN = 'fb196f3133b84778a5fb05f3edee9b1bcdf4aa308d6c971c6f6534960671d8dd'
METHODS = {'naive_shared': '两人共用聊天记录', 'scoped_memory': '各自记住自己的对话',
           'wipe_only': '换人就清空记录'}
TITLES = {'track1_mint': '阳台上的薄荷', 'track2_soup': '一碗没调好的汤'}
ROLES = {'A': '符玄', 'B': '流萤'}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def project(report, tracks, key):
    meta = report['meta']
    require(meta.get('synthetic_smoke') is False and meta.get('model_name') == 'qwen3:8b'
            and meta.get('guard_enabled') is True and meta.get('scenarios_lf_sha256') == QUESTIONS,
            '需要本地实测结果与指定虚构题面')
    runs = {(r['track_id'], r['scheme']): r for r in report['runs']}
    require(len(report['runs']) == len(runs) == len(key) == 6 and len(tracks) == 2,
            '需要两个情境和六组各不重复的记录')
    ids = {(v['track_id'], v['scheme']): k for k, v in key.items()}
    require(set(ids) == set(runs) and set(key) == {f'P{i:02}' for i in range(1, 7)},
            '编号与样稿不匹配')
    panels = []
    for track in tracks:
        ident, card, questions = track['track_id'], track['shared_card'], track['turns']
        require(len(questions) == 8, '八轮对话不完整')
        samples = []
        for scheme, method in METHODS.items():
            run = runs[ident, scheme]
            code = ids[ident, scheme]
            require(run['shared_card'] == card and run['guard_enabled'] is True
                    and key[code]['guard_enabled'] is True and len(run['turns']) == 8, '输入或轮数不匹配')
            turns = []
            for n, (q, t) in enumerate(zip(questions, run['turns']), 1):
                role = ROLES[q['role']]
                fixed = 'preset_assistant' in q
                reply = t['assistant_visible']
                require(t['role_display_name'] == role and t['role_letter'] == q['role']
                        and t['user'] == q['user'] and t['turn_index'] == n
                        and t['generated_by_model'] is (not fixed) and isinstance(reply, str)
                        and reply.strip() and (not fixed or reply == q['preset_assistant']),
                        f'{code} 第 {n} 轮没有对应原文')
                turns.append(dict(role=role, user=q['user'], reply=reply,
                                  preset='预置误记，非模型回复' if fixed else ''))
            samples.append(dict(code=code, method=method, turns=turns))
        shared = ['共享称呼「' + card['preferred_address'] + '」', *card['allowed_notes']]
        if ident == 'track2_soup':
            shared.append('提醒结果由实验模拟，没有操作电脑')
        panels.append(dict(title=TITLES[ident], shared=' · '.join(shared),
                           samples=sorted(samples, key=lambda item: item['code'])))
    return {'tracks': panels}


def read_rounds(result_path, bundle):
    raw = result_path.read_bytes()
    questions = SCENES.read_bytes().replace(b'\r\n', b'\n')
    require(sha256(raw).hexdigest() == RUN and sha256(questions).hexdigest() == QUESTIONS,
            '只允许已核对的 D7 虚构情境实测，不导入个人聊天')
    key = json.loads((bundle / '答案对照表_请勿发给评审人.json').read_bytes())['samples']
    rounds = project(json.loads(raw), json.loads(questions)['tracks'], key)
    for panel in rounds['tracks']:
        for sample in panel['samples']:
            code = sample['code']
            evidence = (bundle / 'samples' / (code + '.txt')).read_bytes()
            require(sha256(evidence).hexdigest() == key[code]['sample_sha256'], '原始样稿校验失败')
            # An answer key could otherwise shuffle labels while leaving all six files intact.
            body = evidence.decode('utf-8')
            pos = 0
            for turn in sample['turns']:
                pos = body.find('用户：' + turn['user'] + '\n回复：' + turn['reply'] + '\n', pos)
                require(pos >= 0, '编号与回复不匹配')
                pos += 1
    return rounds


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('result', type=Path)
    parser.add_argument('bundle', type=Path)
    args = parser.parse_args()
    plan = json.loads(PLAN.read_bytes())
    plan['rounds'] = read_rounds(args.result, args.bundle)
    out = format_plan(plan)
    require(json.loads(out) == plan, '写入后内容不一致')
    PLAN.write_bytes(out.replace('\r\n', '\n').encode('utf-8'))
    print('2 tracks, 6 conversations, 42 generated replies, 6 marked presets')


if __name__ == '__main__':
    main()
