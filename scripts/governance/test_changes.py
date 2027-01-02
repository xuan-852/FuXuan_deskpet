"""Negative and positive architecture cases without mutating a Git checkout."""
import io
import sys
import unittest
from contextlib import redirect_stdout, redirect_stderr
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes as guard


class SourceRules(unittest.TestCase):
    layer = guard.SCRIPTS + "PoiseLayer.cs"

    def rules(self, path, after, before=None):
        return [item[1] for item in guard.review(path, before, after)]

    def test_core_does_not_own_engine_or_contracts(self):
        core = "FuXuanNext/Runtime/RuntimeGraph.cs"
        self.assertEqual(self.rules(core, "using UnityEngine;\nusing Next.Contracts;"), ["NX001", "NX002"])
        self.assertEqual(self.rules("FuXuanNext/Contracts/Goal.cs", "using Next.Runtime;"), ["NX002"])
        self.assertEqual(self.rules("FuXuanNext/Host/Core/Host.cs", "using UnityEditor;"), ["NX001"])
        self.assertEqual(self.rules("FuXuanNext/Tests/Trace.cs", "using Next.Contracts;"), [])

    def test_family_imports_and_qualified_names(self):
        family = "FuXuanNext/Components/Activities/New.cs"
        good = "using Next.Runtime; using Next.Contracts; namespace Next.Activities;"
        self.assertEqual(self.rules(family, good), [])
        self.assertEqual(self.rules(family, good + "using Next.Selection;"), ["NX002"])
        self.assertEqual(self.rules(family, "using T = global::Examples.Sensors.Track;"), ["NX002"])
        self.assertEqual(self.rules(family, "new Next /*comment*/ .\n Selection.Selector();"), ["NX002"])
        self.assertEqual(self.rules("FuXuanNext/Components/WorldScenes/X.cs", "namespace Examples.World;"), [])

    def test_explicit_bone_writes_and_aliases(self):
        for bad in ("rig.GetBoneTransform(H.Head).localRotation = q;", "bones[k].rotation *= q;",
                    "var t = rig\n .GetBoneTransform(H.Arm);\n t.SetPositionAndRotation(p,q);",
                    "headBone.localPosition += offset;", "Frame.Commit();", "rig.SetBoneLocalRotation(b,q);"):
            with self.subTest(bad=bad):
                self.assertIn("BODY001", self.rules(self.layer, bad))
        self.assertEqual(self.rules(guard.SCRIPTS + "Model3D/BodyPoseCommit.cs", "Frame.Commit();"), [])
        self.assertEqual(self.rules(self.layer, "if (bone.rotation == q) frame.SetRotation(b, q);"), [])

    def test_motor_boundary(self):
        for bad in ("_m17?.SetGoal(goal);", "FxRuntime.Submit(goal, _m17);", "motor.Submit(intent);",
                    "SubmitBodyGoal(default);", "FxRuntime.Current.Run(FxDomain.Command, request);"):
            with self.subTest(bad=bad):
                self.assertIn("BODY002", self.rules(self.layer, bad))
        self.assertEqual(self.rules(self.layer, 'FxMotion.Submit("provider"); cache.Submit(frame);'), [])
        self.assertEqual(self.rules(guard.SCRIPTS + "FxMind.Motion.cs", "worker.SetGoal(goal);"), [])

    def test_omit_non_code_and_preexisting_debt(self):
        old = "bone.rotation = q;\n"
        new = old + '''// Frame.Commit();
/* _m17.SetGoal(goal);
   bone.rotation = q; */
string a = "bone.rotation = q;";
string b = @"_m17.SetGoal(goal);";
string c = """Frame.Commit();""";
'''
        self.assertEqual(self.rules(self.layer, new, old), [])
        self.assertEqual(self.rules(self.layer, new + old, old), ["BODY001"])
        self.assertEqual(self.rules(self.layer, old, "/*" + old + "*/"), ["BODY001"])

    def test_archived_profiles_are_immutable(self):
        frozen = guard.PROFILES + "r51.yaml"
        self.assertEqual(self.rules(frozen, "new", "old"), ["CFG001"])
        self.assertEqual(self.rules(frozen, None, "old"), ["CFG001"])
        self.assertEqual(self.rules(guard.PROFILES + "r53.yaml", "first"), [])
        self.assertEqual(self.rules(guard.PROFILES + "nextflow.yaml", "new", "old"), [])

    def test_role_branch_and_adapter_warn_with_location(self):
        path = guard.SCRIPTS + "FxNextResident.cs"
        issues = list(guard.review(path, "", '\nif (packId == "dragon") Start();'))
        self.assertEqual({i[1] for i in issues}, {"ROLE", "HOST", "ADAPTER"})
        self.assertTrue(all(i[0] == "REVIEW" and i[3] == 2 for i in issues))
        self.assertEqual(self.rules(guard.SCRIPTS + "FxActivity48.cs", "NewScore();", "Score();"), ["OLD"])


class GitInputs(unittest.TestCase):
    def test_index_worktree_and_new_paths(self):
        a = guard.SCRIPTS + "Foo.cs"
        b = guard.SCRIPTS + "New.cs"
        c = guard.PROFILES + "r50.yaml"

        def git(*args):
            if args[0] == "rev-parse":
                self.assertEqual(args[-1], "origin/main^{commit}")
                return b"a" * 40
            if args[0] == "diff":
                return f"M\0{a}\0D\0{c}\0".encode()
            if args[0] == "ls-files":
                return (b + "\0").encode()
            if args[0] == "cat-file":
                return b"Frame.Commit();" if args[-1] == ":" + a else b"old"
            self.fail(args)

        files = {a: b"restored", b: b"\xef\xbb\xbf_m17.SetGoal(default);"}
        with patch.object(guard, "git", side_effect=git), patch.object(guard, "workspace", side_effect=files.get):
            issues = list(guard.collect("origin/main"))
        self.assertCountEqual([(l, i[1]) for l, i in issues], [
            ("index", "BODY001"), ("worktree", "BODY002"), ("worktree", "CFG001")])

    def test_cli_fails_closed_and_never_quotes_source(self):
        with patch.object(sys, "argv", ["changes.py"]), redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()) as out:
            with patch.object(guard, "git", return_value=b"invalid"):
                self.assertEqual(guard.main(), 2)
            bad = guard.review(guard.SCRIPTS + "Test.cs", "", "bone.rotation = privateData;")
            with patch.object(guard, "collect", return_value=[("index", next(bad))]):
                self.assertEqual(guard.main(), 1)
            self.assertNotIn("privateData", out.getvalue())
            self.assertIn("Test.cs:1", out.getvalue())


if __name__ == "__main__":
    unittest.main()
