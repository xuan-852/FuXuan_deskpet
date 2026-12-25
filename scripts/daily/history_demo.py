"""Offline R07 practice demo. No model API, no task inbox for actions."""
import json
import os
from pathlib import Path
import subprocess
import time
from shared_scroll import series

ROOT = Path(r"E:\FuXuanLab\scratch\20261224-history")
TODAY = ([10,90,18,100,0],[100,10,84,0,92])


def read_prior(path):
    obj = json.loads(path.read_text(encoding="utf-8-sig"))
    if (not isinstance(obj, dict) or set(obj) != set("xyzw") or
            any(type(v) not in (float,int) or not -1 <= v <= 1 for v in obj.values()) or
            sum(v*v for v in obj.values()) > 1.001):
        raise ValueError("无效的练习记录")
    return json.dumps(obj, separators=(",",":"), allow_nan=False)


def launch(account, left, right, prior):
    if account.resolve()!=account:
        raise ValueError("隔离账户不能重定向")
    account.mkdir(exist_ok=True)
    (account/".test_mode").touch()
    (account/"life-focus.json").write_text('{"muteWindows":true,"hideLight":true,"stayNearby":false}',encoding="ascii")
    env={k:v for k,v in os.environ.items() if not k.startswith("FX_")}
    env.update(FU_XUAN_DATA=str(account),FU_XUAN_NO_CLOUD="1",TEMP=str(account),TMP=str(account),
               FX_R26_REVIEW="1",FX_R26_EMPTY="1",FX_R26_SEED="7951",FX_COURTYARD="1",
               FX_COURTYARD_STUDY="1",FX_COURTYARD_SEAT="1",FX_SEAT_MODE="auto",
               FX_R38_MODE="balance",FX_NIGHT_START="21",FX_NIGHT_WIDTH="1024",
               FX_ROOM_LOAD="0",FX_ROOM_RESULTS="1",FX_PRACTICE="1",FX_PRACTICE_PRIOR=prior,
               FX_STUDY_LAYOUT="open" if right else "closed",FX_SHARED_INK=series(left),
               FX_OTHER_INK=series(right) if right else "")
    build=ROOT/"player"
    return subprocess.Popen([build/"FuXuan.exe","--no-cloud","-logFile",account/"player.log"],cwd=build,env=env)


def close_scene(account):
    box=account/"inbox.txt"
    if box.resolve()!=box or not (account/".test_mode").is_file():
        raise ValueError("无效的隔离账户")
    # The test reader consumes a command by truncating the file.
    with box.open("a+",encoding="utf8") as f:
        f.seek(0)
        if f.read(64).strip():
            raise ValueError("上个请求尚未完成")
        f.write("@@test:quit")


def main():
    print("太卜司 · 昨天与今天   |   本机隔离实验\n1、2 为实机练习记录，0 无历史起步。可以自己练一条折线，再看她选哪边。"
          "\nT 从零练习，完成后覆盖我的记录。M 读取我的记录。重复观察不改写原记录。")
    while True:
        try:
            mode=input("\n选 1 / 2 / 0，或 T 自己练习、M 带上我的练习、Q 退出 > ").strip().upper()
            if mode=="Q": return
            if mode not in ("0","1","2","T","M"):continue
            training=mode=="T"
            if training:
                left=[float(v) for v in input("输入 3–8 个数，用逗号分隔 > ").replace("，",",").split(",")]
                right=None
                series(left)
            else:
                swapped=input("交换新图的位置？输入 Y 交换，回车保持 > ").strip().upper()=="Y"
                left,right=TODAY[::-1] if swapped else TODAY
            account=ROOT/("my-practice" if training else "view")
            path={"1":ROOT/"first.json","2":ROOT/"second.json","M":ROOT/"my-practice"/"practice.json"}.get(mode)
            prior=read_prior(path) if path else ""
            start=time.time()
            launch(account,left,right,prior)
            print("启动中。练习需等她坐下描完，约 50 秒。按回车结束本次观察。")
            try:
                input()
            finally:
                close_scene(account)
            if training:
                earned=account/"practice.json"
                print("新练习已保存" if earned.exists() and earned.stat().st_mtime>=start else "本轮没有完成练习，未更新")
            time.sleep(3)
        except (EOFError,KeyboardInterrupt):
            return
        except (ValueError,OSError) as error:
            print("未完成",error)


if __name__=="__main__":
    main()
