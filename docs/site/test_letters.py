"""Offline site checks with synthetic letters only. Set TEMP and TMP to managed scratch."""
import base64
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import build, workshop
else:
    import build
    import workshop


ATTACHMENTS = "file:///E:/FuXuanLab/scratch/20261227-four-letters/"
TRAP = '<img src="bad" onerror="window.bad=true">\n</script> & **纯文本**'


def fixture(directory):
    def seal(name, data):
        payload = base64.b64encode(json.dumps(data).encode()).decode()
        svg = ('<svg xmlns="http://www.w3.org/2000/svg" width="0" height="0">'
               f'<metadata>{payload}</metadata>'
               '<script>if(parent!==window &amp;&amp; location.protocol==="file:")'
               'parent.postMessage(document.querySelector("metadata").textContent,"*")</script></svg>')
        (directory / (name + ".svg")).write_text(svg, encoding="ascii")

    letters, runs = [], []
    for i, group in enumerate("ABCD"):
        code = str(10 + i)
        letters.append(dict(code=code, text=TRAP + "\n" + "例文。" * (10 + i * 70),
                            ticket="pick-" + code, opened="open-" + code,
                            status=["", "", "截断", "失败"][i]))
        runs.append(dict(code=code, group=group, first=412, total=1234, input=80,
                         output=50, end="stop", sha="test", hits=[[TRAP]], watch=[[]]))
    seal("letters", dict(question="合成问题", letters=letters))
    seal("review", dict(source="合成原答", brief="合成提要", relation="合成摘要",
                        protocol=dict(options={}), points=[["检查", "未给"]],
                        flags=["合成观察"], runs=runs))
    return [letter["text"] for letter in letters]


class Letters(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name)
        board = workshop.snapshot(workshop.load(workshop.DATA / "workshop.json"), [])
        with patch.object(build, "DIST", self.path):
            self.index = build.build("dev", board=board, quiet=True)
            self.manual = build.build("release", quiet=True)

    def test_distribution(self):
        dev = self.index.read_text(encoding="utf-8")
        manual = self.manual.read_text(encoding="utf-8")
        for marker in ["四封回信", "renderLetters", "lt-grid", ATTACHMENTS]:
            self.assertIn(marker, dev, "Missing dev entry")
            self.assertNotIn(marker, manual, "Development material in manual")
        self.assertNotIn("<metadata>", dev)
        self.assertIn("script-src 'unsafe-inline';", dev)

    def test_file_browser(self):
        try:
            from playwright.sync_api import sync_playwright
        except ImportError:
            self.skipTest("Optional offline browser check requires Playwright")
        wanted = fixture(self.path)
        html = self.index.read_text(encoding="utf-8")
        self.assertEqual(html.count(ATTACHMENTS), 1)
        self.index.write_text(html.replace(ATTACHMENTS, self.path.as_uri() + "/"), encoding="utf-8")
        with sync_playwright() as pw:
            exe = Path(os.environ.get("PROGRAMFILES(X86)", "")) / "Microsoft/Edge/Application/msedge.exe"
            opts = {"executable_path": str(exe)} if exe.is_file() else {}
            if not opts and not Path(pw.chromium.executable_path).exists():
                self.skipTest("Install a local Chromium browser for offline checks")
            browser = pw.chromium.launch(**opts)
            page = browser.new_page(offline=True)
            page.set_default_timeout(7000)
            errors, requests = [], []
            page.on("pageerror", lambda e: errors.append(e.name))
            page.on("request", lambda req: requests.append(req.url))
            page.goto(self.index.as_uri() + "#first-star:letters")
            bodies = page.locator(".lt-body")
            bodies.first.wait_for()
            self.assertEqual(bodies.all_text_contents(), wanted)
            self.assertEqual(page.locator(".lt img,.lt script").count(), 0)
            self.assertEqual(page.locator(".lt-warning").all_text_contents(), ["截断", "失败"])
            self.assertTrue(page.locator(".lt-open").is_disabled())
            page.locator(".lt-vote").nth(1).click()
            page.locator(".lt-bar button").first.click()
            self.assertTrue(page.locator(".lt-open").is_disabled())
            page.locator(".lt-vote").first.click()
            page.locator(".lt-vote").nth(2).click()
            page.reload()
            bodies.first.wait_for()
            self.assertEqual(bodies.all_text_contents(), wanted)
            self.assertEqual(page.locator(".lt-picked .lt-body").text_content(), wanted[2])
            self.assertFalse(any("review.svg" in url for url in requests))
            self.assertEqual(page.locator(".lt-result").text_content(), "")
            self.assertNotIn("pick-", page.url)
            page.locator(".lt-open").click()
            page.locator(".lt-result h2").wait_for()
            self.assertIn("C 组", page.locator(".lt-result h2").text_content())
            self.assertEqual(page.locator(".lt-sources .lt-text").first.text_content(), "合成原答")
            self.assertEqual(page.locator(".lt-table .lt-text").first.text_content(), TRAP)
            page.reload()
            page.locator(".lt-result h2").wait_for()
            self.assertEqual(page.locator(".lt-vote:enabled").count(), 0)
            page.locator(".lt-modes button").last.click()
            self.assertTrue(page.locator(".lt-full").is_visible())
            page.set_viewport_size({"width": 390, "height": 844})
            self.assertTrue(page.evaluate("document.documentElement.scrollWidth <= innerWidth"))
            self.assertFalse(page.evaluate("!!window.bad"))
            self.assertFalse(any(url.startswith(("http:", "https:")) for url in requests))
            self.assertFalse(errors)
            browser.close()


if __name__ == "__main__":
    unittest.main()
