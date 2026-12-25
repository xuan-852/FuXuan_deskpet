"""Local, opt-in, single-study prototype. No production chat or profile access."""
import argparse
import json
import math
import os
from pathlib import Path
import re
import subprocess
import sys
from urllib.request import Request, build_opener, ProxyHandler, HTTPRedirectHandler
from uuid import uuid4

ROOT = Path(r"E:\FuXuanLab\scratch\20261224-scroll")
BOOK = ROOT / "last-study.json"
BUILD = ROOT / "player"


def series(data):
    if not 3 <= len(data) <= 8 or any(type(x) not in (int, float) or not -1e9 <= x <= 1e9 for x in data):
        raise ValueError("需要 3 至 8 个有限数值，绝对值不超过十亿")
    lo, hi = min(data), max(data)
    return ",".join(str(round((x-lo)/(hi-lo)*1000) if hi != lo else 500) for x in data)


def study(question):
    match = re.fullmatch(r"(.{1,400}?)\s*[\[【]([^\]】]{1,180})[\]】]\s*", question.strip())
    if not match:
        raise ValueError("请在问题最后用方括号附上数据，例如 这周学习时长有什么变化？[20,45,30,70,55]")
    nums = [float(token) for token in re.split(r"[,，、\s]+", match[2].strip())]
    series(nums)
    return {"question": match[1].strip(), "values": nums, "turns": []}


def facts(book):
    v = book["values"]
    series(v)
    return (f"最小 {min(v):g}，最大 {max(v):g}，末项较首项变化 {v[-1]-v[0]:+g}，"
            f"平均 {math.fsum(v)/len(v):.2f}。")


class LocalOnly(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def ask(book, question):
    if not question.strip() or len(question)>400:
        raise ValueError("问题长度应为 1 到 400 字")
    messages = [{"role": "system", "content":
                 "你是太卜司的符玄。根据这份有序数据回答，中文，简洁克制，有自己的判断。"
                 "不虚构单位、原因或没见过的资料。最多三句话，勿输出工具和命令。"}]
    context = f"原始问题 {book['question']}\n按时间先后 {book['values']}\n核算 {facts(book)}"
    messages.append({"role": "user", "content": context})
    for q, answer in book["turns"][-3:]:
        messages.extend([{"role": "user", "content": q}, {"role": "assistant", "content": answer}])
    if book["turns"] or question != book["question"]:
        messages.append({"role": "user", "content": question})
    body = json.dumps(dict(model="qwen3:8b", messages=messages, think=False, stream=False,
                           options=dict(num_predict=240, temperature=.35, num_ctx=4096))).encode()
    request = Request("http://127.0.0.1:11434/api/chat", body, {"Content-Type": "application/json"})
    with build_opener(ProxyHandler({}), LocalOnly()).open(request, timeout=90) as response:
        result = json.load(response)
    answer = result["message"]["content"].strip()
    if not answer or not result.get("done") or result.get("done_reason") == "length":
        raise ValueError("本地回答不完整，未写入")
    book["turns"] = (book["turns"]+[[question, answer]])[-4:]
    return answer


def save(book, path=BOOK):
    series(book["values"])
    tmp = path.with_suffix(".tmp-"+uuid4().hex)
    with tmp.open("x", encoding="utf8") as f:
        json.dump(book, f, ensure_ascii=False, allow_nan=False)
    tmp.replace(path)


def restore(path=BOOK):
    book = json.loads(path.read_text(encoding="utf8"))
    series(book["values"])
    return book


def room(book, review=None):
    env = {k: v for k,v in os.environ.items() if not k.startswith("FX_")}
    env.update(FX_SHARED_INK=series(book["values"]), FX_ROOM_RESULTS="1")
    if review:
        if not re.fullmatch(r"ink[a-z0-9]{1,16}",review):
            raise ValueError("无效录制编号")
        runner = Path(__file__).with_name("room_review.py")
        return subprocess.run([sys.executable, "-B", runner, BUILD,
            ROOT.parent/"20261223-workshop-night"/review, "--experiment","balance","--choices",
            "--layout","closed","--seed","7951","--day-start","21","--review-width","1024",
            "--auto-seat","--seconds","42"], env=env, check=True)
    account = ROOT/"guest"
    if account.resolve()!=account:
        raise ValueError("账户路径无效")
    account.mkdir(exist_ok=True)
    (account/".test_mode").touch()
    (account/"life-focus.json").write_text('{"muteWindows":true,"hideLight":true,"stayNearby":false}', encoding="ascii")
    env.update(FU_XUAN_DATA=str(account), FU_XUAN_NO_CLOUD="1", TEMP=str(account), TMP=str(account),
               FX_R26_REVIEW="1", FX_R26_EMPTY="1", FX_R26_SEED="7951", FX_COURTYARD="1",
               FX_COURTYARD_STUDY="1", FX_COURTYARD_SEAT="1", FX_SEAT_MODE="auto",
               FX_R38_MODE="balance", FX_NIGHT_START="21", FX_NIGHT_WIDTH="1024",
               FX_ROOM_LOAD="0", FX_STUDY_LAYOUT="closed")
    return subprocess.Popen([BUILD/"FuXuan.exe","--no-cloud","--ollama","-logFile",account/"player.log"],
                            cwd=BUILD, env=env)


def interactive():
    print("太卜司 · 共读一卷   |   本机 8B  ·  隔离演示\n"
          "输入问题和 3–8 个数，例如 这周学习时长有什么变化？[20,45,30,70,55]\n"
          "之后直接追问。/开卷 启动场景，/收卷 关闭场景，/留存 覆盖本机上次记录，/取回 恢复，/忘记 删除，/退出 退出对话。\n"
          "仅留存最后一卷及最近四轮对话，临时目录 12 月 31 日过期。")
    book = None
    opened = False
    while True:
        try:
            q = input("\n你  ").strip()
            if q == "/退出":
                break
            if q == "/忘记":
                BOOK.unlink(missing_ok=True)
                book = None
                print("已清除本机演示记录。已开的场景需单独关闭。")
            elif q == "/取回":
                book = restore()
                print(book["question"], book["values"], facts(book), book["turns"][-1][1])
            elif q == "/留存" and book:
                save(book)
                print("已保存。")
            elif q == "/开卷" and book:
                if opened:
                    print("请先收卷，等场景关闭后再打开。")
                    continue
                room(book)
                opened = True
                print("已启动隔离场景，请等待加载。关闭场景后可重新开卷。")
            elif q == "/收卷":
                account = ROOT/"guest"
                if account.resolve()!=account or not (account/".test_mode").is_file():
                    raise ValueError("未找到演示场景")
                with (account/"inbox.txt").open("x", encoding="ascii") as f:
                    f.write("@@test:quit")
                opened = False
                print("已请求关闭演示场景。")
            elif q.startswith("/"):
                print("请先提问或取回记录，再使用上面的命令。")
            else:
                candidate = study(q) if not book or q.endswith(("]", "】")) else book
                print("符玄  ", ask(candidate, candidate["question"] if candidate is not book else q))
                book = candidate
                print(facts(book))
        except (ValueError, OSError, KeyError, TypeError, IndexError) as exc:
            print("未完成。", exc)
        except (EOFError, KeyboardInterrupt):
            break


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--review", help="record the saved study on a private desktop")
    args = parser.parse_args()
    if args.review:
        room(restore(), args.review)
    else:
        interactive()
