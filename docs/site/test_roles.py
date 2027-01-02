"""The release manual previews sample dialogue without installing anything."""
import json
import os
import re
import unittest

if __package__:
    from . import build
else:
    import build


class RolePreviewTests(unittest.TestCase):
    def test_examples_are_public_fields_from_current_templates(self):
        data = build.role_previews()
        self.assertEqual(set(data['templates']), {'fuxuan', 'firefly'})
        for role, item in data['templates'].items():
            pack = build.REPO / 'characters' / 'templates' / role / 'character.json'
            original = json.loads(pack.read_text(encoding='utf-8-sig'))
            self.assertEqual(item['examples'], original['persona']['examples'])
            self.assertEqual(item['packId'], original['memory']['namespace'])
            self.assertEqual(item['format'], original['model']['format'])
            self.assertNotIn('corePrompt', item)
            self.assertNotIn('memory', item)
        self.assertTrue(data['starterTemplate']['model']['assetlessTemplate'])

    def test_release_code_never_contacts_the_desktop_client(self):
        src = (build.SRC / 'roles.js').read_text(encoding='utf8')
        self.assertNotRegex(src, r'\b(fetch|XMLHttpRequest|WebSocket|localStorage|sessionStorage|innerHTML|document\.cookie)\b')
        self.assertNotIn('corePrompt', (build.SRC / 'app.js').read_text(encoding='utf8'))
        art = (build.ASSETS / 'role-pond.webp').read_bytes()
        self.assertEqual(art[:4], b'RIFF')
        self.assertEqual(art[8:12], b'WEBP')
        self.assertLess(len(art), 1024 * 1024)

    @unittest.skipUnless(os.environ.get('FUXUAN_ATLAS_BROWSER') == '1', 'requires a built manual and Edge')
    def test_offline_role_switch_and_local_clear(self):
        from playwright.sync_api import sync_playwright
        errors = []
        requests = []
        with sync_playwright() as api:
            browser = api.chromium.launch(channel='msedge', headless=True,
                                          args=['--disable-background-networking', '--disable-gpu'])
            try:
                page = browser.new_page(offline=True, viewport={'width': 1440, 'height': 900})
                page.on('pageerror', lambda e: errors.append(str(e)))
                page.on('request', lambda req: requests.append(req.url.split(':', 1)[0]))
                page.set_default_timeout(5000)
                manual = (build.HERE / 'dist/manual.html').as_uri()
                page.goto(manual + '#roles:firefly')
                page.wait_for_selector('#page-roles .rp-scene')
                self.assertTrue(page.locator('#page-roles + #site-footer').count())
                self.assertEqual(page.locator('.rp-sample b').text_content(), '流萤')
                self.assertGreater(page.locator('.rp-scene img').evaluate('img=>img.naturalWidth'), 2000)
                page.locator('.rp-choice[data-pack="fuxuan"]').press('Enter')
                self.assertEqual(page.locator('.rp-sample b').text_content(), '符玄')
                first = page.locator('.rp-sample').text_content()
                page.locator('.rp-another').press('Enter')
                self.assertNotEqual(first, page.locator('.rp-sample').text_content())
                for width in (320, 390, 740, 1280):
                    page.set_viewport_size({'width': width, 'height': 844})
                    self.assertTrue(page.evaluate("""() => document.documentElement.scrollWidth <= innerWidth &&
                        [...document.querySelectorAll('.rp-choice')].every(b => b.getBoundingClientRect().right <= innerWidth)"""))
                page.locator('.rp-guide summary').last.press('Enter')
                page.locator('#rp-demo-btn').press('Enter')
                page.wait_for_selector('#rp-report[data-ok=true] #rp-add-preview-btn')
                pack = build.REPO / 'characters/templates/firefly/character.json'
                item = json.loads(pack.read_text(encoding='utf-8-sig'))
                item['displayName'] = '本机预览'
                item['persona']['examples'][-1]['assistant'] = '<i>本机文本样本</i>'

                def send(obj):
                    page.locator('#rp-json-input').set_input_files({
                        'name': 'character.json', 'mimeType': 'application/json',
                        'buffer': json.dumps(obj).encode('utf8'),
                    })
                send(item)
                page.wait_for_function("() => document.querySelector('#rp-add-preview-btn')?.textContent.includes('本机预览')")
                page.locator('#rp-add-preview-btn').press('Enter')
                self.assertEqual(page.locator('.rp-sample b').text_content(), '本机预览')
                self.assertFalse(page.locator('.rp-sample i').count())
                self.assertNotIn('本机预览', page.url)
                page.locator('#rp-clear-btn').press('Enter')
                self.assertTrue(page.locator('.rp-local').is_hidden())
                self.assertNotIn('本机文本样本', page.locator('#page-roles').text_content())
                page.locator('.rp-choice[data-pack="firefly"]').press('Enter')
                self.assertEqual(page.locator('.rp-sample b').text_content(), '流萤')
                item['memory']['namespace'] = 'fuxuan'
                send(item)
                page.wait_for_selector('#rp-report[data-ok=false]')
                self.assertIn('memory.namespace', page.locator('#rp-report').text_content())
                self.assertFalse(page.locator('#rp-add-preview-btn').count())
                page.evaluate("location.hash='#roles:constructor'")
                page.wait_for_function("document.querySelector('.rp-sample b').textContent==='符玄'")
                self.assertFalse(errors)
                self.assertTrue(set(requests).issubset({'file', 'data', 'blob'}), requests)
            finally:
                browser.close()
