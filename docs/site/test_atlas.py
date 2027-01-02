"""Development opening, local media and old links. Never write to the real site."""
import copy
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import build, h43_review, workshop
else:
    import build
    import h43_review
    import workshop


class AtlasTests(unittest.TestCase):
    def setUp(self):
        self.spec = json.loads((build.DATA / 'atlas.json').read_text('utf8'))
        self.plan = json.loads((build.DATA / 'first_star.json').read_text('utf8'))

    def test_growth_does_not_change_acceptance_or_move_a_chapter(self):
        proof = [copy.deepcopy(s["proof"]) for s in self.plan["scenes"]]
        chapters = copy.deepcopy(self.spec["chapters"])
        for i in range(120):
            entry = copy.deepcopy(self.plan["review"]["program"][0])
            for clip in entry["clips"]:
                clip["slug"] += "-" + str(i)
            self.plan["review"]["program"].append(entry)
        result = build.project_atlas(self.spec, self.plan)
        self.assertEqual(proof, [s["proof"] for s in self.plan["scenes"]])
        self.assertEqual(chapters, result["chapters"])
        for key in ("film", "returnFilm"):
            self.assertTrue(result[key].startswith("file:///E:/FuXuanLab/scratch/"))
        self.assertNotEqual(result["film"], result["returnFilm"])

    def test_invalid_anchors_and_paths_rejected(self):
        for key, value in [("film", "https://invalid.example/movie.mp4"),
                           ("returnFilm", "https://invalid.example/back.mp4"),
                           ("returnFilm", "20261229-demo/back.png"),
                           ("film", "20261228-demo/missing.webp"), ("feature", "gone"),
                           ("feature", "resight-before")]:
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                build.project_atlas(dict(self.spec, **{key: value}), self.plan)
        for key, value in [("id", "now"), ("point", [120, 34]),
                           ("link", ["go", "#first-star:review:no-such-film"]),
                           ("link", ["go", "javascript:void(0)"])]:
            item = copy.deepcopy(self.spec)
            item["chapters"][0][key] = value
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                build.project_atlas(item, self.plan)

    def test_unassigned_or_duplicated_scenes_rejected(self):
        for scenes in [[], ["life", "arrival"]]:
            item = copy.deepcopy(self.spec)
            item["streams"][1]["scenes"] = scenes
            with self.assertRaises(ValueError):
                build.project_atlas(item, self.plan)

    def test_h31_has_two_distinct_comparisons(self):
        films = {row["clips"][0]["slug"]: row for row in self.plan["review"]["program"]}
        for slug, expected, seconds in [
                ("resight", ["resight", "resight-pair", "resight-before", "resight-bank"], 60),
                ("kept", ["kept", "withdrawn"], 21)]:
            clips = films[slug]["clips"]
            self.assertEqual([c["slug"] for c in clips], expected)
            self.assertEqual(len(set(c["src"] for c in clips)), len(clips))
            for c in clips:
                if c["slug"] == "resight-pair":
                    self.assertTrue(c["comparison"])
                    self.assertTrue(c["src"].endswith("/gaze-pair.mp4"))
                else:
                    self.assertTrue(c["src"].startswith("20261228-H31-A/"))
                self.assertTrue(all(0 <= t < seconds for t, _ in c["marks"]))
        self.assertIn("film", films)
        self.assertIn("response-turn", films)

    def test_observation_comparisons_have_local_clocks(self):
        groups = {g["clips"][0]["slug"]:g for g in self.plan["review"]["program"]}
        for slug, duration in (("turn-back",20),("pause-pair",20),("water-again",60)):
            g = groups[slug]
            self.assertTrue(0 <= g["syncFrom"] < duration)
            for clip in g["clips"]:
                self.assertTrue(clip["src"].startswith("20261228-H32/"))
                self.assertTrue(all(0 <= t < duration for t,_ in clip["marks"]))
                self.assertTrue(clip["src"].endswith(".mp4"))
        probe = next(c for c in groups["turn-back"]["clips"] if c["slug"] == "turn-probe")
        self.assertEqual(len(probe["readings"]),len(probe["marks"]))
        self.assertEqual(len(set(round(t*30) for t,_ in probe["marks"])),len(probe["marks"]))
        self.assertIn("probe",probe["src"])


    def test_afternoon_policies_share_one_local_clock(self):
        film = next(group for group in self.plan['review']['program']
                    if group['clips'][0]['slug'] == 'h43-c-visit')
        self.assertEqual(film['clips'][0]['slug'], 'h43-c-visit')
        self.assertEqual(0, film['syncFrom'])
        self.assertEqual(6, len(film['clips']))
        self.assertEqual({(p,w) for p in 'ABC' for w in ('有来访','独处')},
                         {(c['policy'][0],c['world']) for c in film['clips']})
        for c in film['clips']:
            stem = c['policy'][0].lower() + ('-quiet' if c['world']=='独处' else '-visit')
            self.assertEqual(c['slug'], 'h43-' + stem)
            self.assertEqual(c['src'], '20261229-H43-show/' + stem + '.mp4')
            self.assertEqual(c['poster'], c['src'].replace('.mp4','.webp'))
            self.assertEqual(c.get('observer', False), stem.startswith('a-'))
            self.assertFalse(c.get('archive') or c.get('edit') or c.get('comparison'))
            self.assertTrue(all(0 <= t < 150 for t,_ in c['marks']))
            if 'trace' in c:
                times = [row[0] for row in c['trace']]
                self.assertEqual(times[0], 0)
                self.assertLess(times[-1], 9000)
                self.assertEqual(times, sorted(set(times)))
                self.assertTrue(all(len(row)==6 for row in c['trace']))

    def test_trace_separates_action_request_and_arm_ownership(self):
        row = dict(soulIntent='InvestigateReach', motorMotive='quiet', intent='rest', owner='none',
                   gate='free', motorGoal='0', motorPending='0', arm='0', guard='0')
        states = [h43_review.describe(row | changes)
                  for changes in ({},{'motorGoal':'1'},{'motorPending':'1'},{'arm':'1'},{'guard':'1'})]
        self.assertEqual(len(set(s[-1] for s in states)), 5)
        self.assertEqual(len(set(s[0] for s in states)), 1)

    def test_h43_import_keeps_the_exact_first_tick_and_refuses_a_swapped_take(self):
        header = ('frame,time,source,policy,motorGoal,motorPending,arm,guard,call,point,rain,'
                  'soulIntent,motorMotive,intent,owner,gate,brainTicks,soulTicks,shadowTicks,m18Ticks\n')
        rows = ''.join(f'{t},{t/60:.6f},M17,C,{int(t>=151)},0,0,0,0,0,0,'
                       f'InvestigateReach,inspect,rest,none,free,{t//15+1},{t//15+1},0,{t//15+1}\n'
                       for t in range(9000))
        with patch.object(Path, 'open', return_value=io.StringIO(header+rows)):
            trace = h43_review.read_trace(Path('c-quiet.csv'))
        self.assertEqual([0,151], [r[0] for r in trace])
        for stem, data in [('a-quiet', rows), ('c-quiet', rows.rsplit('\n',2)[0]), ('c-visit',rows)]:
            with patch.object(Path, 'open', return_value=io.StringIO(header+data)), self.assertRaises(ValueError):
                h43_review.read_trace(Path(stem+'.csv'))

    def test_shared_resident_keeps_the_unforced_control_and_h41(self):
        review = self.plan['review']['program']
        current = next(group for group in review if group['clips'][0]['slug'] == 'resident-afternoon')
        earlier = next(group for group in review if group['clips'][0]['slug'] == 'pond-afternoon')
        self.assertEqual(0, current['syncFrom'])
        self.assertEqual(['resident-afternoon','resident-quiet'], [c['slug'] for c in current['clips']])
        self.assertEqual('pond-afternoon', earlier['clips'][0]['slug'])
        for clip, stem in zip(current['clips'], ('resident','quiet')):
            self.assertEqual('20261229-H42-show/' + stem + '.mp4', clip['src'])
            self.assertEqual('20261229-H42-show/' + stem + '.webp', clip['poster'])
            self.assertFalse(clip.get('edit') or clip.get('comparison'))
            self.assertTrue(all(0 <= t < 150 for t,_ in clip['marks']))
        self.assertIn('R31', self.plan['integration']['caption'])
        self.assertIn('H42', self.plan['integration']['caption'])

    def test_afternoon_is_one_movie_without_an_edit_or_comparison_clock(self):
        group = next(g for g in self.plan['review']['program']
                     if g['clips'][0]['slug'] == 'pond-afternoon')
        self.assertNotIn('syncFrom', group)
        film, = group['clips']
        self.assertFalse(film.get('comparison') or film.get('edit'))
        self.assertEqual(film['src'], '20261229-H41-show/afternoon.mp4')
        self.assertEqual(film['poster'], '20261229-H41-show/afternoon.webp')
        times = [m[0] for m in film['marks']]
        self.assertTrue(all(0 <= i < 150 for i in times))
        self.assertEqual(sorted(set(times)), times)
        self.assertTrue(any(57 <= i <= 60 for i in times) and any(132 <= i <= 135 for i in times))

    def test_turn_comparisons_keep_their_own_clock_and_sources(self):
        by_first = {g['clips'][0]['slug']: g for g in self.plan['review']['program']}
        for key in ('turn-e', 'turn-m17', 'turn-v1', 'turn-arm'):
            group = by_first[key]
            self.assertEqual(2, group['syncFrom'])
            self.assertTrue(group['clips'][0]['comparison'])
            for clip in group['clips']:
                self.assertTrue(clip['src'].startswith('20261229-H40-show/'))
                self.assertEqual(clip['marks'], group['clips'][0]['marks'])
                self.assertTrue(all(0 <= t < 10 for t, _ in clip['marks']))
                self.assertEqual(len(clip['marks']), len(clip['readings']))
        for motor in ('m17', 'v1'):
            files = [c['src'].split('/')[-1] for c in by_first['turn-' + motor]['clips']]
            self.assertEqual(files[2:], [motor + '-' + g + '.mp4' for g in 'bce'])
        self.assertTrue(by_first['turn-arm']['clips'][-1]['src'].endswith('/v1-arm.mp4'))

    def test_rhythm_keeps_same_case_controls_and_original_timing(self):
        groups = {g["clips"][0]["slug"]:g for g in self.plan["review"]["program"]}
        for tag, case in [("call","interrupt"), ("flight","glance"), ("rain","crossing")]:
            group = groups["rhythm-" + tag]
            current, both, before = group["clips"]
            self.assertTrue(both["comparison"])
            self.assertNotIn("comparison",current)
            self.assertNotIn("comparison",before)
            self.assertIn("/on-" + case, current["src"])
            self.assertIn("/off-" + case, before["src"])
            self.assertTrue(both["src"].endswith("/" + case + "-pair.mp4"))
            self.assertEqual(len(both["readings"]),len(both["marks"]))
            self.assertTrue(0 <= group["syncFrom"] < 20)
            for clip in group["clips"]:
                self.assertTrue(clip["src"].startswith("20261228-H37-show/"))
                self.assertTrue(clip["poster"].endswith("/" + clip["slug"] + ".webp"))
                self.assertEqual(clip["marks"], both["marks"])
                self.assertTrue(all(0 <= t < 20 for t,_ in clip["marks"]))

    def test_visitor_goals_do_not_conflate_experience_with_palm_control(self):
        groups = {g["clips"][0]["slug"]:g for g in self.plan["review"]["program"]}
        main, pair = groups["visitor-days"], groups["visitor-pair"]
        self.assertNotIn("syncFrom", main)
        self.assertEqual([c["slug"] for c in main["clips"]],
                         ["visitor-days", "visitor-call", "visitor-moth", "visitor-choice"])
        self.assertEqual([c["slug"] for c in pair["clips"]],
                         ["visitor-pair", "visitor-before", "visitor-cold", "visitor-leaf"])
        self.assertTrue(pair["clips"][0]["comparison"])
        self.assertTrue(main["clips"][3]["comparison"])
        self.assertEqual(pair["syncFrom"], 3)
        self.assertEqual(len(pair["clips"][0]["readings"]), len(pair["clips"][0]["marks"]))
        for group, names in [(main, ["crossing","interrupt","practice"]),
                             (pair, ["distance","cold","transfer"])]:
            for c, name in zip(group["clips"][:3] if group is main else group["clips"][1:], names):
                self.assertIn("/on-" + name, c["src"])
                self.assertNotIn("comparison", c)
            for c in group["clips"]:
                self.assertTrue(c["src"].startswith("20261228-H36-show/"))
                self.assertTrue(c["poster"].endswith("/" + c["slug"] + ".webp"))
                self.assertTrue(all(0 <= t < 20 for t,_ in c["marks"]))
        self.assertTrue(all(c["marks"] == pair["clips"][0]["marks"] for c in pair["clips"]))

    def test_feedback_keeps_goal_and_actuator_controls_separate(self):
        groups = {g["clips"][0]["slug"]: g for g in self.plan["review"]["program"]}
        main, control = groups["rain-call"], groups["rain-loop"]
        self.assertEqual([c["slug"] for c in main["clips"]],
                         ["rain-call", "rain-close", "rain-pair", "rain-before"])
        self.assertEqual([c["slug"] for c in control["clips"]],
                         ["rain-loop", "rain-guided", "rain-open", "rain-wind", "rain-early"])
        self.assertEqual(main["syncFrom"], 4)
        self.assertNotIn("syncFrom", control)
        self.assertTrue(main["clips"][2]["comparison"] and control["clips"][0]["comparison"])
        self.assertNotIn("comparison", main["clips"][0])
        self.assertIn("/on-shelter", main["clips"][0]["src"])
        self.assertIn("/on-detail", main["clips"][1]["src"])
        self.assertIn("/off-shelter", main["clips"][3]["src"])
        self.assertIn("/on-slant", control["clips"][1]["src"])
        self.assertIn("/on-open", control["clips"][2]["src"])
        self.assertIn("/on-dry", control["clips"][3]["src"])
        self.assertIn("/on-step", control["clips"][4]["src"])
        for c in [*main["clips"], *control["clips"]]:
            self.assertTrue(c["src"].startswith("20261228-H35-show/"))
            self.assertTrue(c["poster"].endswith("/" + c["slug"] + ".webp"))
            self.assertTrue(all(0 <= t < 20 for t,_ in c["marks"]))
            if "readings" in c:
                self.assertEqual(len(c["readings"]), len(c["marks"]))

    def test_h34_daily_edit_has_separate_originals_and_a_paired_walk(self):
        groups = {g["clips"][0]["slug"]: g for g in self.plan["review"]["program"]}
        daily = groups["garden-days"]
        self.assertNotIn("syncFrom", daily)
        edit, *sources, sleeve = daily["clips"]
        self.assertTrue(sleeve["archive"] and sleeve["comparison"])
        self.assertEqual(sleeve["slug"], "sleeve-pair")
        self.assertTrue(edit["edit"])
        self.assertEqual([t for t, _ in edit["marks"]], [0, 7, 14, 20])
        self.assertEqual([clip["slug"] for clip in sources],
                         ["outing-stroll", "outing-sky", "outing-breeze", "outing-shelter", "outing-rain"])
        self.assertTrue(all("edit" not in c and "comparison" not in c for c in sources))
        group = groups["look-ahead"]
        pair, on, off = group["clips"]
        self.assertTrue(pair["comparison"])
        self.assertEqual(group["syncFrom"], 4)
        self.assertIn("/on-walk-", on["src"])
        self.assertIn("/off-walk-", off["src"])
        self.assertEqual(pair["marks"], on["marks"])
        self.assertEqual(on["marks"], off["marks"])
        clips = [edit, *sources, sleeve, pair, on, off]
        self.assertEqual(len(clips), len(set(c["src"] for c in clips)))
        for clip in clips:
            self.assertTrue(clip["src"].startswith("20261228-H34-show/"))
            self.assertTrue(clip["poster"].endswith("/" + clip["slug"] + ".webp"))
            self.assertTrue(all(0 <= t < (34 if clip is edit else 20) for t, _ in clip["marks"]))

    def test_garden_acting_pair_and_originals_remain_distinct(self):
        program = self.plan["review"]["program"]
        groups = {row["clips"][0]["slug"]: row for row in program}
        self.assertEqual(program[0]["clips"][0]["slug"], self.spec["feature"])
        for key, stem, length in [("gesture-pair", "walk", 20), ("settle-pair", "bank", 60)]:
            with self.subTest(key=key):
                group = groups[key]
                pair, current, control = group["clips"]
                self.assertTrue(pair["comparison"])
                self.assertNotIn("comparison", current)
                self.assertNotIn("comparison", control)
                self.assertTrue(current["src"].startswith("20261228-H33-show/on-" + stem))
                self.assertTrue(control["src"].startswith("20261228-H33-show/off-" + stem))
                self.assertTrue(all(c["src"].endswith("/rain.mp4") for c in [current, control]))
                self.assertEqual(len(set(c["src"] for c in group["clips"])), 3)
                self.assertTrue(pair["src"].startswith("20261228-H33-show/"))
                self.assertTrue(0 <= group["syncFrom"] < length)
                for clip in group["clips"]:
                    self.assertTrue(clip["poster"].startswith("20261228-H33-show/"))
                    self.assertTrue(all(0 <= t < length for t, _ in clip["marks"]))
                    self.assertEqual(pair["marks"], clip["marks"])

        calls = groups["gesture-calls"]["clips"]
        self.assertTrue(calls[0]["comparison"])
        self.assertEqual([c["src"].split("/")[1].split("-")[1] for c in calls[1:]],
                         ["tap", "walk", "repeat"])
        self.assertEqual(calls[2]["src"], groups["gesture-pair"]["clips"][1]["src"])

    def test_new_release_changes_both_labels_but_not_the_recordings(self):
        board = workshop.snapshot(workshop.load(workshop.DATA / 'workshop.json'), [])
        with tempfile.TemporaryDirectory() as tmp, patch.object(build, 'DIST', Path(tmp)), \
                patch.object(build, 'daily_edition', return_value='R999'):
            html = build.build("dev", board=board, quiet=True).read_text("utf8")
        raw = html.split('<script id="site-data" type="application/json">', 1)[1].split('</script>', 1)[0]
        plan = json.loads(raw)['firstStar']
        self.assertEqual(plan['integration']['daily'], 'R999')
        self.assertEqual(plan['atlas']['edition'], 'R999')
        now = next(c for c in plan['atlas']['chapters'] if c['id'] == 'now')
        self.assertEqual(now['date'], '日用 R999')
        self.assertEqual(plan['integration']['rows'], self.plan['integration']['rows'])
        self.assertEqual([v['kind'] for v in plan['review']['program']],
                         [v['kind'] for v in self.plan['review']['program']])

    def test_local_assets_and_manual_isolation(self):
        for key in ("pond-hd", "water", "hand", "look", "forge", "archive", "reels"):
            data = (build.HERE / "assets" / ("atlas-" + key + ".png")).read_bytes()
            self.assertEqual(data[:8], b"\x89PNG\r\n\x1a\n")
            self.assertGreaterEqual(int.from_bytes(data[16:20], "big"), 1200 if key == "hand" else 1672)
        board = workshop.snapshot(workshop.load(workshop.DATA / 'workshop.json'), [])
        for key in ("sky", "pond"):
            self.assertTrue((build.HERE / "assets" / ("atlas-" + key + ".webp")).is_file())
        with tempfile.TemporaryDirectory() as tmp, patch.object(build, 'DIST', Path(tmp)):
            dev = build.build("dev", board=board, quiet=True).read_text("utf8")
            manual = build.build("release", quiet=True).read_text("utf8")
        for needle in ("function createAlbum47(", "fx_album47_notebook_v1", 'id="page-album"',
                       "function createAtlas(", "pond-pearl.mp4", "sky-return.mp4", "at-sigils",
                       "at-leaf", "at-drawer", "inspect-resight", "turn-probe", "on-renew-v2",
                       "h43-c-visit", "a-quiet.mp4", "fs-paired", "fs-trace"):
            self.assertIn(needle, dev)
            self.assertNotIn(needle, manual)
        self.assertNotIn("data:video/mp4", dev)
        self.assertNotIn("async function atlasFilm(", dev)

    @unittest.skipUnless(os.environ.get("FUXUAN_ATLAS_BROWSER") == "1",
                         "requires the built local site and Edge")
    def test_personal_album_privacy(self):
        """Fresh offline profile, synthetic entries only. Never attach to a running browser."""
        from playwright.sync_api import sync_playwright

        with sync_playwright() as api:
            browser = api.chromium.launch(channel="msedge", headless=True,
                                          args=["--disable-background-networking"])
            try:
                context = browser.new_context(offline=True, reduced_motion="reduce", accept_downloads=False)
                page = context.new_page()
                page.set_default_timeout(6500)
                errors = []
                page.on("pageerror", lambda exc: errors.append(str(exc)))
                page.on("request", lambda req: errors.append("remote request")
                        if req.url.startswith(("http:", "https:")) else None)
                page.add_init_script("""
                    window.accesses = [];
                    for (const method of ['getItem','setItem','removeItem']) {
                        const f = Storage.prototype[method];
                        Storage.prototype[method] = function (key, ...values) {
                            if (key === 'fx_album47_notebook_v1' || key === 'fx_album47_page_personal')
                                accesses.push(method);
                            return f.call(this, key, ...values);
                        };
                    }
                """)
                page.goto((build.HERE / "dist/index.html").as_uri() + "#home")

                def activate(selector):
                    page.locator(selector).first.dispatch_event("click")

                def go(fragment, selector):
                    page.evaluate("""hash => new Promise(resolve => {
                        if(location.hash === hash) return resolve();
                        window.addEventListener('hashchange', () => resolve(), {once: true});
                        location.hash = hash;
                    })""", fragment)
                    page.wait_for_selector(selector)

                def closed():
                    self.assertNotIn("测试册", page.locator("#page-album").inner_html())
                    self.assertEqual(page.locator("#page-album :is(form, dialog, .a47-pin)").count(), 0)
                    self.assertEqual(page.evaluate("accesses"), [])

                def write(title, body):
                    form = page.locator(".a47-form")
                    form.locator('input[type="text"]').fill(title)
                    form.locator("textarea").fill(body)
                    form.evaluate("form => form.requestSubmit()")
                    page.wait_for_function("s => document.querySelector('.a47-body')?.textContent === s", arg=body)

                activate(".at-ask-name")
                page.wait_for_selector(".a47-unseal")
                closed()
                activate(".a47-unseal")
                self.assertNotIn("setItem", page.evaluate("accesses"))
                write("测试册名字", "测试册初见")
                activate(".a47-seal")
                write("测试册回访", "测试册原文")
                reply = page.evaluate("location.hash")
                activate(".a47-seal")
                page.locator("dialog textarea").fill("测试册草稿")
                # Check the very same task, including a delayed submit from a detached form.
                self.assertTrue(page.evaluate("""() => {
                    const old = document.querySelector('dialog form');
                    accesses.length = 0;
                    document.getElementById('cinema-btn').click();
                    old.dispatchEvent(new Event('submit', {cancelable:true}));
                    return document.body.classList.contains('cinema-mode') &&
                        !document.getElementById('fx-toast').textContent &&
                        !document.getElementById('page-album').innerHTML.includes('测试册');
                }"""))
                closed()
                self.assertFalse(page.locator(".a47-unseal").is_visible())
                activate(".a47-unseal")
                closed()
                go("#album:development:yield", ".a47-seal")
                page.go_back()
                page.wait_for_selector(".a47-recording")
                closed()
                go("#home", "body.at-open")
                activate(".at-ask-name")
                page.wait_for_selector(".a47-recording")
                closed()
                page.keyboard.press("Escape")
                page.wait_for_selector(".a47-unseal")
                closed()
                activate(".a47-unseal")
                self.assertEqual(page.locator(".a47-body").text_content(), "测试册原文")
                # An import chosen earlier must not prompt, save or reopen after recording.
                activate(".a47-tools .a47-plain")
                page.evaluate("""async () => {
                    accesses.length = 0;
                    let finish;
                    const result = new Promise(resolve => { finish = resolve });
                    const file = document.querySelector('dialog input[type=file]');
                    Object.defineProperty(file,'files',{value:[{size:80,text:() => result}]});
                    window.confirm = () => { accesses.push('unexpected confirmation'); return false };
                    const pending = file.onchange();
                    document.getElementById('cinema-btn').click();
                    document.getElementById('cinema-exit').click();
                    finish(JSON.stringify({version:1,notes:[
                        {id:'first',name:'测试册替换',day:'2020-01-01',text:''}
                    ]}));
                    await pending;
                }""")
                closed()
                activate("#cinema-btn")
                activate("#cinema-exit")
                go("#album:personal:first", ".a47-unseal")
                closed()
                activate(".a47-unseal")
                self.assertEqual(page.locator(".a47-body").text_content(), "测试册初见")
                go("#album:personal:first:extra", ".a47-prompt a")
                self.assertNotIn("测试册", page.locator("#page-album").inner_html())
                go("#album:development", ".a47-seal")
                page.evaluate("accesses.length = 0")
                page.set_viewport_size({"width": 390, "height": 844})
                go(reply, ".a47-unseal")
                closed()
                page.wait_for_function("() => document.body.scrollWidth <= innerWidth")
                activate(".a47-unseal")
                self.assertEqual(page.locator(".a47-body").text_content(), "测试册原文")
                page.reload()
                page.wait_for_selector(".a47-unseal")
                closed()
                activate(".a47-unseal")
                other = context.new_page()
                other.goto((build.HERE / "dist/index.html").as_uri() + "#home")
                page.evaluate("accesses.length = 0")
                other.evaluate("localStorage.setItem('fx_album47_notebook_v1', 'invalid')")
                page.wait_for_selector(".a47-unseal")
                closed()
                activate(".a47-unseal")
                self.assertIn("暂停写入", page.locator(".a47-body").text_content())
                self.assertNotIn("setItem", page.evaluate("accesses"))
                self.assertEqual(page.locator(".a47-form").count(), 0)
                self.assertFalse(errors)
            finally:
                browser.close()

    @unittest.skipUnless(os.environ.get("FUXUAN_ATLAS_BROWSER") == "1",
                         "requires the built local site, Edge and both films")
    def test_installed_atlas_navigation(self):
        from playwright.sync_api import sync_playwright

        errors = []
        with sync_playwright() as api:
            browser = api.chromium.launch(channel="msedge", headless=True,
                                          args=["--disable-background-networking"])
            try:
                page = browser.new_page(viewport={"width": 1600, "height": 900},
                                        reduced_motion="no-preference", offline=True)
                page.on("pageerror", lambda exc: errors.append(str(exc)))
                page.set_default_timeout(6500)
                page.goto((build.HERE / "dist/index.html").as_uri() + "#home")

                def activate(selector):
                    page.locator(selector).first.dispatch_event("click")

                def settled(target):
                    page.wait_for_function("""target => location.hash === target &&
                        !document.documentElement.hasAttribute('data-at-passage') &&
                        !document.body.classList.contains('at-playing')""", arg=target)

                self.assertEqual(page.locator(".at-sigils [role=img]:visible").count(), 2)
                for button, target, duration in [(".at-enter", "#first-star:sky", 7),
                                                  (".at-back", "#home", 4)]:
                    activate(button)
                    page.wait_for_selector(".at-screen.at-ready")
                    size = page.locator(".at-player").evaluate(
                        "v => [v.videoWidth, v.videoHeight, v.duration]")
                    self.assertEqual(size, [2560, 1440, duration])
                    page.keyboard.press("Space")
                    page.wait_for_function("document.querySelector('.at-player').paused")
                    page.keyboard.press("Escape")
                    settled(target)
                activate("#nav-library")
                page.wait_for_selector(".at-leaf[data-art=archive]")
                activate("#nav-workshop")
                page.wait_for_selector(".at-leaf[data-art=forge]")
                activate("[data-route=films]")
                page.wait_for_selector(".at-leaf[data-art=reels]")
                settled("#first-star:review")
                self.assertFalse(page.locator(".at-sigils").is_visible())
                page.emulate_media(reduced_motion="reduce")
                page.set_viewport_size({"width": 390, "height": 844})
                for route in ("#home", "#workshop", "#library", "#first-star:review"):
                    page.evaluate("hash => {location.hash = hash}", route)
                    page.wait_for_function("() => document.querySelector('.nav a.active').hash === location.hash")
                    self.assertTrue(page.evaluate("document.body.scrollWidth <= innerWidth"))
                activate(".at-jump a")
                page.wait_for_selector("#page-home video:not(.at-player)")
                self.assertFalse(page.locator(".at-leaf").is_visible())
                self.assertFalse(errors)
            finally:
                browser.close()
