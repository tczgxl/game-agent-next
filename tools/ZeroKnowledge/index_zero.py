"""Produce the desktop's detailed six-table catalog from a local vanilla installation."""

import csv
import json
from pathlib import Path
import re


TABLES = ("weapon", "ammo", "medication", "backpack", "armor", "consumable")


def detailed_index(vm: Path, build_id: str) -> bytes:
    """The loader authenticates exact UTF-8 bytes, including table order and final LF."""
    base = vm / "ZS_vanilla"
    data = base / "gamedata"
    with (data / "alias_map.csv").open(encoding="utf-8-sig", newline="") as stream:
        aliases = {row[0]: row[1] for row in csv.reader(stream) if len(row) == 2}
    lang = base / "languages" / "chinese_simplified" / "chinese_simplified.csv"
    with lang.open(encoding="utf-8-sig", newline="") as stream:
        zh = {row["Descriptor"]: row["Text"] for row in csv.DictReader(stream)}

    items = {}
    for table in TABLES:
        raw = (data / f"{table}.json").read_text(encoding="utf-8-sig")
        # Some tables contain trailing commas. Leave sequences inside quoted text alone.
        cleaned = re.sub(r'("(?:[^"\\]|\\.)*")|,(?=\s*[\]}])', lambda m: m[1] or "", raw)
        for item_id, obj in json.loads(cleaned)["data"].items():
            if table == "weapon" and item_id in {"no_item", "no_weapon"}:
                continue
            if item_id in items:
                raise ValueError("发现重复物品 ID")
            basic = obj["basic"]
            name = basic["name"]
            row = {
                "table": table,
                "name": zh.get(aliases.get(name)) or name,
                "nameOriginal": name,
                "canSell": basic.get("can_be_sold"),
                "stackMax": basic.get("stack_max"),
                "weightKg": basic.get("weight"),
                "baseValue": basic.get("value"),
            }
            if table in ("weapon", "ammo"):
                row["caliberId"] = obj[table].get("caliber")
            if table == "weapon":
                row["baseMagazine"] = obj[table].get("magazine")
                row.update({field: obj[table].get(field) for field in ("damage", "ergo", "recoil")})
            items[item_id] = row

    payload = {
        "gameId": "steam:1782120", "build": build_id, "profile": "vanilla",
        "source": "local-items", "items": items,
    }
    return (json.dumps(payload, ensure_ascii=False, indent=2, allow_nan=False) + "\n").encode("utf-8")
