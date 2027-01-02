"""Review navigation, trusted local snapshots and evidence independent of video content."""
import json
import unittest

if __package__:
    from . import h45_review as ui
else:
    import h45_review as ui


class H45SiteTests(unittest.TestCase):
    def test_two_roles_two_worlds_and_real_trace_ticks(self):
        plan=json.loads(ui.FIELD.read_bytes())
        group=plan['review']['program'][0]
        self.assertEqual(group['clips'][0]['slug'],json.loads(ui.ATLAS.read_bytes())['feature'])
        self.assertEqual('角色',group['axisLabel'])
        self.assertEqual(0,group['syncFrom'])
        self.assertEqual({c['slug'].removeprefix('h45-') for c in group['clips']},ui.MAIN)
        self.assertEqual(len(group['clips']),4)
        for c in group['clips']:
            role,world=c['slug'][4:].split('-')
            self.assertEqual((ui.ROLES[role][0],ui.WORLDS[world]),(c['policy'],c['world']))
            self.assertTrue(c['src'].endswith('/'+role+'-'+world+'.mp4'))
            self.assertEqual(c['poster'],c['src'][:-4]+'.webp')
            self.assertTrue(c['aim'])
            self.assertEqual(c['trace'][0][0],0)
            self.assertTrue(all(len(row)==6 and all(row[1:]) for row in c['trace']))
            for lane in ('trace','aim'):
                indices=[row[0] for row in c[lane]]
                self.assertEqual(indices,sorted(set(indices)))
                self.assertTrue(all(0<=i<9000 for i in indices))
            for row in c['aim']:
                self.assertIn(len(row),[1,3])
                self.assertTrue(all(0<=v<=10000 for v in row[1:]))
                if len(row)==3:
                    entry=next(a for a in reversed(c['trace']) if a[0]<=row[0])
                    self.assertEqual('已对准静景',entry[4])
            self.assertTrue(all(0<=t<150 for t, caption in c['marks'] if caption))

    @staticmethod
    def base():
        return dict(frame=0,time=0,source='M17',policy='C',role45='FuXuan',lens45='1',
            motorMotive='watch',motorResult='unmeasured',owner='scene',intent='rest',
            gate='free',soulIntent='AttendStimulus',armPurpose45='View',motorPending='0',
            guard='0',arm='0',motorGoal='0',aligned='1',witness45='1',aimU45='.7',aimV45='.21',stage45='inspect')

    def test_marker_exits_and_has_no_access_to_non_committed_aim(self):
        row=self.base()
        edits=[{},dict(aimU45='.7003'),dict(aimU45='.7014'),dict(witness45='0'),dict(aligned='0'),
               dict(owner='caller'),dict(aimV45='1.01'),dict(aimU45='.2')]
        rows=[row|values|dict(frame=i,time=i/60) for i,values in enumerate(edits)]
        states,aim=ui.changes(rows,'home')
        self.assertEqual([[0,7000,7900],[2,7014,7900],[3],[7,2000,7900]],aim)
        self.assertEqual(states[0][4],'已对准静景')
        for bad in (dict(frame=8),dict(time=.4),dict(role45='firefly'),dict(source='fallback'),
                    dict(aimV45='nan'),dict(policy='A'),dict(lens45='0')):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                ui.changes([row|bad],'home')

    def test_shoulder_receipt_matches_active_goal_and_does_not_replace_hands(self):
        row=self.base()|dict(owner='none',gate='free',stage45='quiet',armPurpose45='Style',
            soulIntent='ExpressAffect',soulGoal='19',shownGoal45='18',posture45='1',measuredOpening45='.52')
        self.assertEqual(ui.describe(row)[4],'肩部在表达')
        hit=row|dict(shownGoal45='19')
        self.assertEqual(ui.describe(hit)[4],'双肩已反馈')
        for changes in (dict(owner='caller'),dict(arm='1'),dict(posture45='0'),
                        dict(armPurpose45='View'),dict(soulGoal='0',shownGoal45='0')):
            self.assertNotEqual(ui.describe(hit|changes)[4],'双肩已反馈')
        stat={'observation':{'steps':[]},'audit':{'recalls':[]}}
        before=[row]*1200
        self.assertIn([19,'肩部反馈前'],ui.quiet_marks(stat,before+[hit]*180))
        self.assertEqual([[0,'开场']], ui.quiet_marks(stat,before+[hit]*90+[hit|dict(soulGoal='20',shownGoal45='20')]*80))

    def test_private_launcher_requires_verified_render_and_same_build(self):
        from pathlib import Path
        import hashlib
        import tempfile
        digest=lambda data:hashlib.sha256(data).hexdigest()
        with tempfile.TemporaryDirectory() as root:
            folder=Path(root)
            self.assertIsNone(ui.local_trial(folder,'none'))
            play=folder/'Play'
            run=play/'Runs'/('a'*32)/'stage'
            run.mkdir(parents=True)
            name='池畔的午后.pyw'
            dll=play/'Garden/Rain_Data/Managed/Assembly-CSharp.dll'
            dll.parent.mkdir(parents=True)
            dll.write_bytes(b'fixture')
            asm=digest(b'fixture')
            (play/name).write_bytes(b'launcher')
            (play/'ready.txt').write_text('a'*32,'ascii')
            (play/'trial.json').write_text(json.dumps(dict(local_only=True,
                assembly=asm,files={name:digest(b'launcher')})),'ascii')
            views={}
            for t in ['120','1500','3500','4480','7050']:
                (run/('view-'+t+'.png')).write_bytes(t.encode())
                views[t]=digest(t.encode())
            report=dict(ticks=9210,actions=14,assembly=asm,view_hashes=views,
                roles=[dict(activeBodies='1',pack=k) for k in ['fuxuan','firefly','fuxuan']])
            (run/'probe.json').write_text(json.dumps(report),'ascii')
            lnk=play/'池畔的午后.lnk'
            lnk.write_bytes(b'link')
            (play/'entry.json').write_text(json.dumps(dict(run='a'*32,sha256=digest(b'link'))),'ascii')
            self.assertEqual(str(lnk),ui.local_trial(folder,asm))
            self.assertIsNone(ui.local_trial(folder,'different'))
            (run/'view-7050.png').write_bytes(b'empty')
            with self.assertRaises(ValueError):
                ui.local_trial(folder,asm)
            (play/'ready.txt').write_text('..','ascii')
            with self.assertRaises(ValueError):
                ui.local_trial(folder,asm)

    def test_no_guest_or_receipt_embedded_in_distribution_manual(self):
        text=(ui.FIELD.parent.parent/'dist/manual.html').read_text('utf-8')
        self.assertNotIn('H45-show/',text)
        self.assertNotIn('h45-home-quiet',text)
        self.assertNotIn('armPurpose45',text)

    def test_switch_is_an_external_selection_with_private_clocks(self):
        inputs={'assembly':'unit','body':'fixture','flags':['-h45swap']}
        seats=[dict(pack=p, tick=t, brainBefore=b, actor=i, activeBodies=1, seconds=.2)
               for i,(p,t,b) in enumerate([('fuxuan',0,0),('firefly',2700,0),('fuxuan',6000,180)])]
        meta=dict(receipts=seats,inputs=inputs,world_sha256='rain',totals={'fuxuan':380,'firefly':220},
                  camera=dict(missing=[],frames=4500,width=1920,height=1080,seconds=150,fps=30))
        ref={'guest-visit':dict(inputs=inputs|dict(flags=['-h45guest']),world_sha256='rain')}
        ui.check_switch(meta,ref)
        for bad in (dict(brainBefore=220),dict(pack='firefly'),dict(tick=5999),dict(activeBodies=2),
                    dict(actor=0),dict(seconds='nan')):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                ui.check_switch(meta|dict(receipts=seats[:2]+[seats[-1]|bad]),ref)
        with self.assertRaises(ValueError):
            ui.check_switch(meta|dict(world_sha256='sun'),ref)
        states, _ = ui.changes([self.base()],None)
        self.assertTrue(states[0][1].startswith('符玄 · '))
        with self.assertRaises(ValueError):
            ui.changes([self.base()|dict(role45='firefly')],None)
