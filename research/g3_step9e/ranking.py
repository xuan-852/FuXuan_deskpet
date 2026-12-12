"""Single-seed screening for follow-up only. Lower cost is better."""
import math


def assess(row, baseline):
    s, f, r, a, b = (row[k] for k in ("stand","forward","right","plus","minus"))
    reasons = []
    if row["falls"] or row["stopped"] != 16:
        reasons.append("balance_or_stop")
    if abs(s["heading"]) > .05 or math.hypot(s["vx"],s["vy"]) > .03 or s["chest"] > 6:
        reasons.append("stand")
    if abs(f["vx"]-.3) > .08 or abs(r["vy"]+.2) > .07:
        reasons.append("translation")
    cost = abs(f["heading"]) + abs(r["heading"]) + abs(f["vx"]-.3) + abs(r["vy"]+.2)
    for turn, target, key in [(a,.4,"plus"), (b,-.4,"minus")]:
        drift = math.hypot(turn["vx"],turn["vy"])
        if turn["heading"]*target <= 0 or drift > .06:
            reasons.append(key+"_tracking")
        if turn["ankle_speed"] > .09 or turn["steps"] < 2 or turn["clearance_cm"] < 1.5:
            reasons.append(key+"_support")
        if turn["chest"] >= baseline[key]["chest"] or turn["steps"] >= baseline[key]["steps"]:
            reasons.append(key+"_style")
        cost += (3*abs(turn["heading"]-target) + 3*drift + turn["chest"]/40
                 + max(turn["steps"]-16,0)/30 + max(turn["clearance_cm"]-4,0)/10
                 + 2*turn["ankle_speed"])
    cost += abs(a["heading"]+b["heading"])
    if not math.isfinite(cost):
        raise ValueError("nonfinite score")
    return dict(cost=cost, issues=reasons)


def shortlist(rows, baseline):
    scores = {k:assess(v,baseline) for k,v in rows.items()}
    best = min(scores,key=lambda k:(bool(scores[k]["issues"]), bool(rows[k]["falls"]),
                                   -rows[k]["stopped"],scores[k]["cost"]))
    return dict(checkpoint=best.rsplit(":",1)[0], scores=scores,
                status="diagnostic_only" if scores[best]["issues"] else "pending_review")
