"""R37 context37 comparison metrics. Read isolated run folders only; never touch production input.

Usage: python -B scripts/daily/dyn37_metrics.py OUT_JSON FOLDER1 FOLDER2 ...
Durations use zero-order-hold integration of trace rows (dt clamped to [0, .5]s).
Direction ground truth uses nose projection (faceFwdX px) vs matched-body-yaw non-glance controls,
never eyeYaw Euler sign alone (positive eyeYaw turns a -Z-facing head toward screen-left).
"""
from pathlib import Path
import csv
import json
import sys


def fnum(row, key, default=0.0):
    try:
        return float(row.get(key) or default)
    except (ValueError, TypeError):
        return default


def rows_of(folder):
    with (Path(folder) / "trace.csv").open(newline="", encoding="utf-8") as stream:
        return list(csv.DictReader(stream))


def integrate(rows, pred):
    total = 0.0
    for i, r in enumerate(rows):
        t = fnum(r, "elapsed")
        dt = fnum(rows[i + 1], "elapsed") - t if i + 1 < len(rows) else 0.0
        dt = min(max(dt, 0.0), 0.5)
        if pred(r):
            total += dt
    return round(total, 3)


def episodes(rows, predicate, max_gap=.6):
    out, cur = [], None
    for r in rows:
        t = fnum(r, "elapsed")
        if predicate(r):
            if cur is not None and t - cur["last_t"] > max_gap:
                out.append(cur)
                cur = None
            if cur is None:
                cur = dict(start=round(t, 3), last_t=t, items=[r])
            else:
                cur["last_t"] = t
                cur["items"].append(r)
        elif cur is not None:
            out.append(cur)
            cur = None
    if cur is not None:
        out.append(cur)
    summary = []
    for ep in out:
        its = ep["items"]
        duration = sum(min(max(fnum(its[i + 1], "elapsed") - fnum(r, "elapsed"), 0.0), .5)
                       for i, r in enumerate(its[:-1]))
        post = [r for r in its if fnum(r, "elapsed") - ep["start"] >= .3] or its
        mean = lambda key, subset=post: round(sum(fnum(r, key) for r in subset) / len(subset), 3)
        kinds = {}
        for r in its:
            k = r.get("ctxKind") or "other"
            kinds[k] = kinds.get(k, 0) + 1
        dom_kind = max(kinds.items(), key=lambda kv: kv[1])[0]
        x = sum(fnum(r, "finalX") for r in its) / len(its)
        y = sum(fnum(r, "finalY") for r in its) / len(its)
        hx = mean("headX", its)
        lateral = round(x - hx, 4)
        nose_glance = mean("faceFwdX", post)
        mean_yaw = sum(fnum(r, "yaw") for r in post) / len(post)
        mid_t = fnum(post[len(post) // 2], "elapsed")
        pool = [r for r in rows if r.get("ctxActive") != "1" and r.get("finalDesktop") != "1"
                and abs(fnum(r, "elapsed") - mid_t) <= 45 and abs(fnum(r, "yaw") - mean_yaw) <= 2.5]
        if len(pool) < 8:
            pool = [r for r in rows if r.get("ctxActive") != "1" and r.get("finalDesktop") != "1"
                    and abs(fnum(r, "elapsed") - mid_t) <= 45]
        nose_shift = nose_match = yaw_err = None
        if pool and abs(lateral) > 0.004:
            pool_nose = sum(fnum(r, "faceFwdX") for r in pool) / len(pool)
            yaw_err = round(abs(sum(fnum(r, "yaw") for r in pool) / len(pool) - mean_yaw), 2)
            nose_shift = round(nose_glance - pool_nose, 2)
            nose_match = ((nose_shift > 0) == (lateral > 0))
        summary.append(dict(
            start=ep["start"], duration_s=round(duration, 3), kind=dom_kind,
            aimX=round(x, 4), aimY=round(y, 4), lateral=lateral,
            eyeYaw_mean=mean("eyeYaw"), eyeYaw_max_abs=round(max(abs(fnum(r, "eyeYaw")) for r in its), 3),
            headYaw_mean=mean("headYaw"), headYaw_max_abs=round(max(abs(fnum(r, "headYaw")) for r in its), 3),
            chestYaw_mean=mean("chestYaw"),
            nose_shift_px=nose_shift, nose_ctrl_yaw_err=yaw_err, nose_dir_match=nose_match,
            witness_delta=int(fnum(its[-1], "ctxWitnessed")) - int(fnum(its[0], "ctxWitnessed")),
            flow_at_start=its[0].get("flow") == "1",
            window_kind_at_start=its[0].get("winKind"),
        ))
    return summary


def window_count(eps, a, b, kind=None):
    part = [e for e in eps if a <= e["start"] < b]
    if kind is not None:
        part = [e for e in part if e["kind"] == kind]
    return dict(count=len(part), starts=[e["start"] for e in part],
                durations=[e["duration_s"] for e in part],
                kinds=[e["kind"] for e in part])


def cross_windows(rows):
    out = []
    for a, b in [(18, 24), (50, 68), (88, 106)]:
        part = [r for r in rows if a <= fnum(r, "elapsed") < b]
        if not part:
            continue
        first = lambda pred: next((round(fnum(r, "elapsed"), 3) for r in part if pred(r)), None)
        out.append(dict(
            start=a, endCovered=part[-1].get("wsCovered") == "1",
            request=first(lambda r: int(fnum(r, "wsRequest")) != 0),
            clear=first(lambda r: r.get("wsState") == "Cleared" and r.get("wsCovered") == "0"),
            covered_s=integrate(part, lambda r: r.get("wsCovered") == "1"),
            blocked_hands=sum(1 for r in part if r.get("wsCovered") == "1" and
                              ("reach" in r.get("wsBlockers", "") or "brace" in r.get("wsBlockers", "") or "vigil" in r.get("wsBlockers", ""))),
        ))
    return out


def report(folder):
    folder = Path(folder)
    case = json.loads((folder / "case.json").read_text())
    asm = json.loads((folder / "runtime-assembly.json").read_text(encoding="utf-8-sig"))
    dec = json.loads((folder / "decode.json").read_text())
    assert asm["profile"] == case["profile"] and case["mode"] == "C", (folder, asm["profile"], case)
    assert dec["complete"] and dec["fully_decoded"] and not dec["dropped"], (folder, dec)
    rows = rows_of(folder)
    sig = asm.get("signals", {})
    sc = case["scenario"]
    eps = episodes(rows, lambda r: r.get("finalDesktop") == "1" and r.get("finalLook") == "Horizon" and
                   (r.get("move_motive") == "glimpse" or r.get("ctxActive") == "1"))
    look_eps = episodes(rows, lambda r: r.get("move_look") not in (None, "", "None"))
    glance_s = integrate(rows, lambda r: r.get("finalDesktop") == "1" and r.get("finalLook") == "Horizon")
    locus_eps = [e for e in eps if e["kind"] == "WorkLocus"]
    vis_eps = [e for e in eps if e["kind"] == "VisualChange"]
    out = dict(
        label=folder.name, profile=case["profile"], scenario=sc, seconds=case["seconds"], seed=case["seed"],
        mvid=asm.get("build"), units=len(asm["components"]),
        video=dict(seconds=dec["seconds"], frames=dec["frames"], source_seconds=round(dec["source_seconds"], 3),
                   max_gap_ms=dec["max_gap_ms"], missing_slots=dec["missing_slots"], dropped=dec["dropped"],
                   file_bytes=dec["file_bytes"], canvas=dec["canvas"]),
        glance_s=round(glance_s, 3),
        glance_episode_count=len(eps), episodes=eps,
        eye_active_s=integrate(rows, lambda r: abs(fnum(r, "eyeYaw")) > 3),
        head_active_s=integrate(rows, lambda r: abs(fnum(r, "headYaw")) > 3),
        stationary_s=integrate(rows, lambda r: r.get("operation") == "hold" and r.get("walking") == "0"),
        sideways_stationary_s=integrate(rows, lambda r: r.get("operation") == "hold" and r.get("walking") == "0"
                                        and 66 <= abs(fnum(r, "yaw")) <= 124),
        locus_glance_s=integrate(rows, lambda r: r.get("ctxKind") == "WorkLocus" and r.get("ctxActive") == "1"),
        shared_look_offered=sig.get("shared-look", {}).get("count", 0),
        shared_glance_witnessed=sig.get("shared-glance", {}).get("count", 0),
        ctx_witnessed=int(fnum(rows[-1], "ctxWitnessed")) if rows else 0,
        look_episode_count=len(look_eps),
        windows=cross_windows(rows) if sc == "cross" else [],
    )
    out["ctx_active_s"] = integrate(rows, lambda r: r.get("ctxActive") == "1")
    out["pix_det"] = rows[-1].get("pixDet")
    out["pix_timing_ms"] = dict(avg=round(fnum(rows[-1], "pixAvgMs"), 4), max=round(fnum(rows[-1], "pixMaxMs"), 4))
    motives = {}
    for m in sorted(set(r.get("move_motive") or "" for r in rows)):
        if not m:
            continue
        sec = integrate(rows, lambda r, mm=m: r.get("finalDesktop") == "1" and r.get("move_motive") == mm)
        if sec > 0:
            motives[m] = sec
    out["finalDesktop_by_motive"] = motives
    reasons = {}
    for k in ("none", "warmup", "not-ready", "occupied", "budget", "out-of-arc", "unauthorized", "reset"):
        sec = integrate(rows, lambda r, kk=k: r.get("ctxActive") != "1" and r.get("ctxReason") == kk)
        if sec > 0:
            reasons[k] = sec
    out["ctx_inactive_reason_seconds"] = reasons
    kinds_break = {}
    for k in ("WorkLocus", "WindowOpen", "WindowResize", "WindowMove", "VisualChange"):
        s = integrate(rows, lambda r, kk=k: r.get("ctxKind") == kk and r.get("ctxActive") == "1")
        if s > 0:
            kinds_break[k] = s
    out["ctx_kind_seconds"] = kinds_break
    nose_known = [e for e in eps if e.get("nose_dir_match") is not None and abs(e.get("nose_shift_px") or 0) >= 1.5]
    out["nose_dir_summary"] = dict(
        evaluated=len(nose_known), matched=sum(1 for e in nose_known if e["nose_dir_match"]),
        rate=round(sum(1 for e in nose_known if e["nose_dir_match"]) / len(nose_known), 3) if nose_known else None)

    if sc == "fixedwork":
        out["locus_window_A"] = window_count(locus_eps, 0, 74, "WorkLocus")
        out["locus_window_B"] = window_count(locus_eps, 74, 160, "WorkLocus")
        out["non_locus_glances"] = [e for e in eps if e["kind"] != "WorkLocus"]
        out["mid_pause_glances"] = window_count(eps, 15.5, 20, None)["count"] + \
            window_count(eps, 26.5, 33, None)["count"] + window_count(eps, 41.5, 47, None)["count"]
    elif sc == "transfer":
        out["locus_A1"] = window_count(locus_eps, 0, 36, "WorkLocus")
        out["locus_B"] = window_count(locus_eps, 41, 80, "WorkLocus")
        out["locus_A2"] = window_count(locus_eps, 83, 116, "WorkLocus")
        out["weak_no_caret_glances"] = window_count(eps, 118, 160, None)
        out["weak_no_caret_ctx_glances"] = window_count([e for e in eps if e["kind"] != "other"], 118, 160, None)
    elif sc == "events":
        out["events_timeline"] = {
            "open1": window_count(eps, 13.5, 17.5),
            "resize": window_count(eps, 35.5, 39.5),
            "move": window_count(eps, 55.5, 68),
            "open2": window_count(eps, 83.5, 87.5),
            "vanish_negative": window_count(eps, 112.5, 130.5),
            "open_late": window_count(eps, 131.5, 136.5),
        }
    elif sc == "cross":
        part = [r for r in rows if 92 <= fnum(r, "elapsed") <= 108]
        out["cross_92_108_glance_s"] = integrate(part, lambda r: r.get("finalDesktop") == "1" and r.get("finalLook") == "Horizon")
        out["cross_95_105_busy_s"] = integrate(part, lambda r: r.get("move_motive") == "busy")
    elif sc == "fallback":
        out["no_caret_locus_glances"] = len(locus_eps)

    def seg_stats(a, b):
        part = [r for r in rows if a <= fnum(r, "elapsed") < b]
        if not part:
            return dict(count=0)
        sub_eps = [e for e in eps if a <= e["start"] < b]
        v_eps = [e for e in vis_eps if a <= e["start"] < b]
        l_eps = [e for e in locus_eps if a <= e["start"] < b]
        first = lambda k: int(fnum(part[0], k))
        last = lambda k: int(fnum(part[-1], k))
        def counter_delta(k):
            # Counter value at segment end minus counter value at last trace row BEFORE
            # segment start: exact non-overlapping increment attribution for contiguous windows.
            prior = [r for r in rows if fnum(r, "elapsed") < a]
            ref = int(fnum(prior[-1], k)) if prior else 0
            return max(0, last(k) - ref)
        return dict(
            episodes=len(sub_eps), visual_eps=len(v_eps), locus_eps=len(l_eps),
            ep_brief=[dict(start=e["start"], dur=e["duration_s"], kind=e["kind"], aimX=e["aimX"],
                           lateral=e["lateral"], nose_shift_px=e.get("nose_shift_px"),
                           nose_dir_match=e.get("nose_dir_match"), eyeYaw=e["eyeYaw_mean"],
                           headYaw=e["headYaw_mean"]) for e in sub_eps],
            pixSamples_d=counter_delta("pixSamples"),
            pixProduced_d=counter_delta("pixProduced"),
            pixHits_d=counter_delta("pixHits"),
            pixDrained_d=counter_delta("pixDrained"),
            pixAuth_off_s=integrate(part, lambda r: r.get("pixAuth") != "1"),
            flow_frac=round(sum(1 for r in part if r.get("flow") == "1") / len(part), 3),
            wsCaret_true_frac=round(sum(1 for r in part if r.get("wsCaret") == "1") / len(part), 3),
            visSample_s=integrate(part, lambda r: r.get("visSample") == "1"),
            ctx_locus_s=integrate(part, lambda r: r.get("ctxKind") == "WorkLocus" and r.get("ctxActive") == "1"),
        )

    def totals():
        return dict(
            samples=int(fnum(rows[-1], "pixSamples")), produced=int(fnum(rows[-1], "pixProduced")),
            accepted_into_desktophit=int(fnum(rows[-1], "pixHits")),
            drained_by_formal_canObserve=int(fnum(rows[-1], "pixDrained")),
            visual_episode_count=len(vis_eps), visual_glance_s=round(sum(e["duration_s"] for e in vis_eps), 3))

    if sc == "disjoint":
        out["disjoint"] = {
            "phaseA_mouseLeft_locusRight_0_64": seg_stats(0, 64),
            "phaseA_evidence_gone_64_114": seg_stats(64, 114),
            "phaseB_mouseRight_locusLeft_114_130": seg_stats(114, 130),
            "phaseB_evidence_gone_130_160": seg_stats(130, 160),
        }
    elif sc == "pixchange":
        out["pixel_totals"] = totals()
        out["segments"] = {
            "still_0_10_negative": seg_stats(0, 10),
            "left_change_static_10_26": seg_stats(10, 26),
            "left_removed_26_28": seg_stats(26, 28),
            "right_change_static_28_48": seg_stats(28, 48),
            "flicker_adapt_48_72": seg_stats(48, 72),
            "quiet_72_90": seg_stats(72, 90),
            "pixel_revoked_90_104": seg_stats(90, 104),
            "reauth_fresh_base_104_108": seg_stats(104, 108),
            "reauth_left_color_change_108_119": seg_stats(108, 119),
            "reauth_right_color_change_119_126": seg_stats(119, 126),
            "static_hold_126_138": seg_stats(126, 138),
            "flow_keyboard_pixel_138_160": seg_stats(138, 160),
        }
    elif sc == "pixheld":
        segs = {}
        labels = [
            ("static_0_12", 0, 12, "negative static image"),
            ("irregular_patch_12_28", 12, 28, "non-grid-aligned 98x64 patch at (283,137)"),
            ("thin_bar_28_44", 28, 44, "thin 317x11 bar at y=211 (aliasing-prone)"),
            ("stripes_shift_44_62", 44, 62, "4px stripes every 10px shifting phase by 4px twice"),
            ("local_scroll_62_84", 62, 84, "local vertical scroll 22px/s inside fixed sub-rect"),
            ("static_tail_84_160", 84, 160, "static recovery tail after scroll stops"),
        ]
        for key, a, b, desc in labels:
            st = seg_stats(a, b)
            st["description"] = desc
            st["screenChanges_detection"] = "perceived" if st.get("pixProduced_d", 0) > 0 else "missed_by_ScreenChanges"
            segs[key] = st
        out["pixel_totals"] = totals()
        out["heldout_segments"] = segs
    elif sc == "pixsep":
        out["pixel_totals"] = totals()
        segs = {}
        labels = [
            ("static_negative_0_10", 0, 10, "pure static negative, region authorized"),
            ("left_appear_10_20", 10, 20, "left block appears at 10s (was not-ready failure in B4)"),
            ("left_vanish_20_30", 20, 30, "left block vanishes at 20s"),
            ("right_appear_30_40", 30, 40, "right block appears at 30s"),
            ("scroll_40_62", 40, 62, "local scroll 40-58s (16px/s) then frozen 58-62s"),
            ("flicker_62_88", 62, 88, "same-spot A/B flicker every 1.2s in 62-86s then frozen B 86-88s"),
            ("noise_negative_88_102", 88, 102, "sparse 0.5% random pixel noise negative"),
            ("gap_static_102_106", 102, 106, "static gap between segments"),
            ("jump_106_122", 106, 122, "equal-brightness L<->R jumps at 110, 114, 118s"),
            ("heldout_diagonal_124_148", 124, 148, "held-out diagonal band 124-144s, frozen 144-148s"),
            ("flow_pixel_148_160", 148, 160, "keyboard-only Flow 148-158s + new pixel block at 150s"),
        ]
        for key, a, b, desc in labels:
            st = seg_stats(a, b)
            st["description"] = desc
            st["finalDesktop_s"] = round(integrate([r for r in rows if a <= fnum(r, "elapsed") < b],
                                                   lambda r: r.get("finalDesktop") == "1"), 3)
            st["observe_s"] = round(integrate([r for r in rows if a <= fnum(r, "elapsed") < b],
                                              lambda r: r.get("finalDesktop") == "1" and r.get("move_motive") == "observe"), 3)
            segs[key] = st
        out["pixsep_segments"] = segs
        jumps = {}
        for label_j, tj, new_x, old_x in [
            ("appear_L_106", 106, .123, .373),
            ("jump_L_to_R_110", 110, .373, .123),
            ("jump_R_to_L_114", 114, .123, .373),
            ("jump_L_to_R_118", 118, .373, .123),
            ("appear_flow_150", 150, .589, .123),
        ]:
            part = [r for r in rows if tj - .2 <= fnum(r, "elapsed") < tj + 1.8]
            landings = []
            for i in range(1, len(part)):
                if fnum(part[i], "pixProduced") > fnum(part[i - 1], "pixProduced"):
                    landings.append(dict(t=round(fnum(part[i], "elapsed"), 3),
                                         x=round(fnum(part[i], "pixHitX"), 4),
                                         y=round(fnum(part[i], "pixHitY"), 4)))
            first_x = landings[0]["x"] if landings else None
            jumps[label_j] = dict(expected_new_x=new_x, expected_old_x=old_x, landings=landings,
                                  first_near_new=(first_x is not None and abs(first_x - new_x) < abs(first_x - old_x)))
        out["jump_landings"] = jumps
    elif sc == "visualonly":
        out["visualonly_negative"] = dict(
            visual_episode_count=len(vis_eps), visual_glance_s=round(sum(e["duration_s"] for e in vis_eps), 3),
            pixel_totals=totals(),
            pixAuth_off_s=integrate(rows, lambda r: r.get("pixAuth") != "1"),
            flow_s=integrate(rows, lambda r: r.get("flow") == "1"))
    return out


def main(argv):
    out_path = Path(argv[0])
    reports = [report(Path(a)) for a in argv[1:]]
    payload = {r["label"]: r for r in reports}
    by_group = {}
    for p, a in zip(reports, argv[1:]):
        rows = rows_of(Path(a))
        grid = {}
        for sec in range(int(p["seconds"])):
            sub = [r for r in rows if sec <= fnum(r, "elapsed") < sec + 1]
            if sub:
                grid[sec] = (sum(fnum(r, "wsX") for r in sub) / len(sub),
                             sum(1 for r in sub if r.get("flow") == "1") / len(sub))
        by_group.setdefault(str((p["scenario"], p["seed"])), []).append((p["profile"], grid))
    input_alignment = {}
    for key, items in by_group.items():
        if len(items) < 2:
            continue
        base_name, base_grid = items[0]
        for name, g in items[1:]:
            common = sorted(set(base_grid) & set(g))
            max_dx = max((abs(base_grid[s][0] - g[s][0]) for s in common), default=0)
            mean_flow_diff = sum(abs(base_grid[s][1] - g[s][1]) for s in common) / max(1, len(common))
            input_alignment[f"{key} {base_name} vs {name}"] = dict(
                compared_seconds=len(common), max_abs_cursor_x_diff=round(max_dx, 4),
                mean_flow_rate_diff=round(mean_flow_diff, 4))
    out_path.write_text(json.dumps(dict(reports=payload, input_alignment=input_alignment), ensure_ascii=False, indent=2),
                        encoding="utf-8")
    for r in reports:
        print(r["label"], r["profile"], r["scenario"], "mvid=", r["mvid"][:8], "glance_s=", r["glance_s"],
              "ctx_active_s=", r["ctx_active_s"], "nose_dir=", r["nose_dir_summary"])


if __name__ == "__main__":
    main(sys.argv[1:])
