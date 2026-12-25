import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import shared_scroll as scroll


class SharedStudyTest(unittest.TestCase):
    def test_round_trip(self):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder)/"book.json"
            book = scroll.study("时长如何？【20，80，25，75，30】")
            book["turns"].append([book["question"], "记录"])
            scroll.save(book, p)
            self.assertEqual(book, scroll.restore(p))
            self.assertEqual("0,1000,83,917,167", scroll.series(book["values"]))
            self.assertIn("46.00", scroll.facts(book))
            self.assertEqual("500,500,500", scroll.series([7]*3))

    def test_reject_unbounded_input(self):
        for raw in ["", "q[2,3]", "q[1,2,nan]", "q[1,inf,0]", "q[1,-1e22,3]",
                    "q[1,2,3,4,5,6,7,8,9]", "q[1,2,walk]"]:
            with self.assertRaises(ValueError):
                scroll.study(raw)

    def test_no_text_to_room(self):
        with patch("shared_scroll.subprocess.run") as launch:
            scroll.room(scroll.study("private-memory[9,2,9]"), "inktest")
        env = launch.call_args.kwargs["env"]
        self.assertEqual("1000,0,1000", env["FX_SHARED_INK"])
        self.assertNotIn("private-memory", str(launch.call_args))
        self.assertNotIn("FX_ROOM_PROBE", env)

