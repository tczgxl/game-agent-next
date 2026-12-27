"""Offline checks for the bundled story index. No live game or save required."""
import json
import unittest

import story


class StoryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        def read(name):
            return json.loads((story.PACK / name).read_text(encoding="utf-8-sig"))
        cls.pack = read("story.json")
        cls.entries = {q["id"]: q for q in cls.pack["entries"]}
        if (story.PACK / "field-guide.json").is_file():
            cls.items = read("field-guide.json")["items"]
        else:
            cls.items = None

    def test_structure(self):
        self.assertEqual(self.pack["version"], "1.5.2")
        self.assertEqual(len(self.entries), len(self.pack["entries"]))
        for key, q in self.entries.items():
            with self.subTest(task=key):
                self.assertRegex(key, r"^[a-z0-9_]+$")
                self.assertIn(q["match"], {"save", "locale"})
                self.assertIsInstance(q["repeat"], bool)
                self.assertIn(q["faction"], {"", story.GA, story.CC})
                self.assertTrue(q["source"] and q["name"] and q["condition"])
                self.assertEqual(len(set(n["item"] for n in q["needs"])), len(q["needs"]))
                for n in q["needs"]:
                    self.assertRegex(n["item"], r"^[a-z0-9_]+$")
                    if self.items is not None:
                        self.assertIn(n["item"], self.items)
                    self.assertIsInstance(n["count"], int)
                    self.assertGreaterEqual(n["count"], 0)
                    self.assertTrue(n["note"])

    def test_per_quest_scope(self):
        def required(key):
            return {n["item"]: n["count"] for n in self.entries[key]["needs"]}
        self.assertEqual(required("new_arrivals"), {"gps_marker": 1})
        self.assertEqual(required("gate_sewer"), {})
        self.assertEqual(required("nw_line_to_the_plant"), {"nw_expedition_manifest": 1})
        self.assertEqual(required("radiation_effect"), {})
        self.assertEqual(required("find_convoy_ga"), {})
        self.assertEqual(required("find_usb"), {"usb": 2})
        self.assertEqual(required("documents_sawmill"), {"quest_find_usb_sawmill": 1})
        self.assertEqual(required("nw_liquidators_roll"), {"nw_dosimeter_tag": 3})
        self.assertEqual(required("nw_ice_cores"), {"nw_ice_core": 2})
        self.assertTrue(self.entries["nw_ice_cores"]["repeat"])
        self.assertTrue(self.entries["nw_cold_storage"]["repeat"])
        self.assertEqual(required("nw_krampus_hunt"), {})
        self.assertEqual(required("nw_naughty_list"), {"nw_krampus_bell": 1})

    def test_branch_variants(self):
        for faction, gps, suffix in [(story.GA, 2, "ga"), (story.CC, 1, "cc")]:
            ids = [q for q in self.entries.values() if q["faction"] in ("", faction)]
            goals = [(q, n) for q in ids for n in q["needs"]]
            self.assertEqual([n["item"] for q, n in goals if q["name"] == "新装备"],
                             ["quest_retrieve_equipment_" + suffix])
            self.assertEqual(sum(n["count"] for q, n in goals if n["item"] == "gps_marker" and q["faction"]),
                             gps)
            self.assertEqual(len([q for q in ids if q["id"] == "zakov_outpost"]), 1)

    @unittest.skipUnless(story.VM.is_dir() and (story.PACK / "field-guide.json").is_file(),
                         "重建对照需要本机 VM 和生成的物品索引")
    def test_reproducible(self):
        self.assertEqual(self.pack, story.compile_story(story.VM))


if __name__ == "__main__":
    unittest.main()
