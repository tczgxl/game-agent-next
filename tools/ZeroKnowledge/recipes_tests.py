"""Offline regression cases for recipes.py. No game or personal data used."""
import json
import unittest

from recipes import HERE, PACK, compare, read_entries, scan_sample

SIGNAL = 'XJPICK/1|[5,1,"scan","",0,0,0,[],0,0]'
NEED = 'XJPICK/1|[5,2,"need","nail",0,0,0,[["craft","base_kitchen_2",31],["craft","base_ammo_4",100],["quest","test",2]],0,0]'
BEAT = 'XJPICK/1|[5,3,"beat","",0,0,0,[],0,0]'
DONE = 'XJPICK/1|[5,4,"done","",0,0,0,[],0,0]'
SCAN = "\n".join([SIGNAL, NEED, BEAT, DONE])


class RecipeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        catalog = PACK / "field-guide.json"
        if catalog.is_file():
            cls.items = json.loads(catalog.read_text(encoding="utf-8-sig"))["items"]
        else:
            # Use the published recipes as the ID vocabulary on a clean checkout.
            # A local catalogue additionally validates every ID and product name.
            rows = json.loads((PACK / "recipes.json").read_text(encoding="utf-8-sig"))["entries"]
            cls.items = {n["item"]: {"name": n["item"]} for row in rows for n in row["needs"]}
            cls.items.update({row["id"]: {"name": row["name"]} for row in rows})
        cls.entries = read_entries(cls.items, (HERE / "recipes.txt").read_text(encoding="utf-8-sig"))

    def test_published(self):
        data = json.loads((PACK / "recipes.json").read_text(encoding="utf-8-sig"))
        self.assertEqual(data, {"version": "1.5.2", "entries": list(self.entries.values())})
        self.assertFalse(any(row["verified"] for row in data["entries"]))

    def test_historical_counts(self):
        by_id = {key: {n["item"]: n["count"] for n in self.entries[key]["needs"]}
                 for key in ("base_kitchen_2", "base_ammo_4", "base_infirmary_3")}
        self.assertEqual(by_id["base_kitchen_2"]["spoon"], 10)
        self.assertEqual(by_id["base_ammo_4"]["scrap_ammo"], 1000)
        self.assertEqual(by_id["base_infirmary_3"]["medikit_long"], 25)
        self.assertEqual(sum(d["scrap_material"] for d in by_id.values()), 450)
        self.assertEqual(len(set().union(*by_id.values())), 25)

    def test_sample(self):
        self.assertEqual(compare(self.entries, self.items, scan_sample(SCAN)), [
            ("base_kitchen_2", "nail", 31, 30, "差异"),
            ("base_ammo_4", "nail", 100, 100, "一致")])

    def test_broken_sample(self):
        for text in ("", NEED, SCAN[:-1], SCAN.split(BEAT)[0], SCAN.replace(BEAT, ""),
                     SCAN.replace('5,4', '6,4'), SCAN + "\n" + SCAN, SCAN.replace("need", "take"),
                     SCAN.replace(",31]", ",0]"), SCAN.replace(",31]", ",true]"),
                     SCAN.replace("[5,2,", "[5,8,"), SCAN.replace("beat", "stop")):
            with self.subTest(text=text):
                with self.assertRaises(ValueError):
                    scan_sample(text)

    def test_bad_data(self):
        for line in ("fake soap=1", "bread bread=2", "bread soap=2 soap=3", "bread soap=-1",
                     "bread soap=2\nbread soap=3", "bread fake=1", "bread"):
            with self.subTest(line=line):
                with self.assertRaises(ValueError):
                    read_entries(self.items, "[craft]\n" + line)
        for target, qty in (("fake_product", 2), ("nail", 4), ("bread", True), ("bread", -1)):
            with self.assertRaises(ValueError):
                compare(self.entries, self.items, {"nail": [{"kind": "craft", "makes": target, "need": qty}]})


if __name__ == "__main__":
    unittest.main()
