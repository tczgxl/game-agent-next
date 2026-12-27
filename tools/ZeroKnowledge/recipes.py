"""Compile historical ZERO Sievert ingredient references, optionally compare a redacted ItemGetTracked sample.

Run after build.py. Only reads the specified sample and project files.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent
PACK = HERE.parents[1] / "packs/game-center/steam-1782120"
VERSION = "1.5.2"
VENOM = "https://steamcommunity.com/sharedfiles/filedetails/?id=3835821003"
SOURCES = {
    "base": (VENOM, "旧表 1.4.13，升级前请核对本局建造界面。"),
    "craft": (VENOM, "旧表 1.4.13，部分原料或数量未列全。"),
    "medical": ("https://www.mejoress.com/zero-sievert-medication-guide/",
                "2023 年历史医疗表，现版请核对工作台。"),
    "food": ("https://www.mejoress.com/zero-sievert-cooking-guide/",
             "2023 年历史料理表，现版请核对工作台。"),
    "ammo": ("https://gamerdigest.com/zero-sievert-switch-ammo-type/",
             "2022 年历史弹药表，原料按一批计。现版请核对工作台。"),
}


def read_entries(items: dict, notes: str) -> dict[str, dict]:
    entries = {}
    section = None
    for number, raw in enumerate(notes.splitlines(), 1):
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        if line.startswith("[") and line.endswith("]") and line[1:-1] in SOURCES:
            section = line[1:-1]
            continue
        target, *ingredients = line.split()
        if section is None or target in entries or target not in items or not ingredients:
            raise ValueError(f"第 {number} 行缺少来源、重复产物、未知 ID 或无原料")
        source, condition = SOURCES[section]
        if target in ("grenade_chemical", "ammo_762x25_chemical"):
            condition += "旧表标注完成化学活动任务后解锁。"
        needs = {}
        for pair in ingredients:
            item, _, qty = pair.partition("=")
            if item in needs or item not in items or item == target:
                raise ValueError(f"第 {number} 行原料 ID 无效或重复 {item}")
            if not qty.isascii() or not qty.isdecimal() or not 0 <= int(qty) <= 100000:
                raise ValueError(f"第 {number} 行数量错误")
            count = int(qty)
            note = "旧表单次用量" if count else "仅确认旧版用途，数量待核"
            if target == "water_bottle" and item == "water_bottle_rotten":
                note = "旧表列出 1 至 2 瓶，用量待核"
            needs[item] = {"item": item, "count": count, "note": note}
        entries[target] = {"id": target, "name": items[target]["name"], "condition": condition,
                           "source": source, "needs": list(needs.values()), "verified": False}
    if not entries:
        raise ValueError("资料为空")
    return entries


def compare(entries: dict, items: dict, observed: dict):
    """One explicit, redacted sample. Unobserved edges and quest totals are never imported."""
    if not isinstance(observed, dict) or not observed or len(observed) > len(items):
        raise ValueError("请输入按物品 ID 分组的 ItemGetTracked 采样")
    rows = []
    for item, links in observed.items():
        if item not in items or not isinstance(links, list) or len(links) > 128:
            raise ValueError("物料或关联列表无效")
        seen = set()
        for link in links:
            if not isinstance(link, dict) or link.get("kind") not in ("craft", "quest"):
                raise ValueError("跟踪类型无效")
            if link["kind"] == "quest":
                continue
            product, amount = link.get("makes"), link.get("need")
            if (not isinstance(product, str) or product not in items or product in seen or
                    product == item or type(amount) is not int or not 0 < amount <= 100000):
                raise ValueError("配方目标重复、未知，或用量无效")
            seen.add(product)
            prev = next((n["count"] for n in entries.get(product, {}).get("needs", [])
                         if n["item"] == item), None)
            status = "新用途" if prev is None else "补数" if not prev else "一致" if prev == amount else "差异"
            rows.append((product, item, amount, prev, status))
    return rows


def scan_sample(sample: str) -> dict:
    """Accept exactly one explicit XJPICK/1 scan...done excerpt. Never read a take as a recipe dump."""
    session = None
    observed = {}
    finished = False
    serial = 0
    for line in sample.splitlines():
        if not line.strip():
            continue
        serial += 1
        _, mark, payload = line.partition("XJPICK/1|")
        if not mark or finished or len(payload) > 1800 or serial > 2048:
            raise ValueError("只接受一段完整的基地扫描")
        frame = json.loads(payload)
        if not isinstance(frame, list) or len(frame) != 10:
            raise ValueError("扫描格式无效")
        sid, seq, mode, item, delta, bag, stash, needs, quest, sell = frame
        if (type(sid) is not int or sid <= 0 or type(seq) is not int or seq != serial
                or any(type(x) is not int or x != 0 for x in (delta, bag, stash, quest, sell))):
            raise ValueError("序号或基地扫描字段无效")
        if serial == 1 and mode == "scan":
            session = sid
        if session != sid or mode not in ("scan", "beat", "need", "done") or (serial > 1 and mode == "scan"):
            raise ValueError("批次中断或跨会话")
        if mode != "need":
            if item != "" or needs != []:
                raise ValueError("信号帧包含物品")
            finished = mode == "done"
            continue
        if not isinstance(item, str) or item in observed or not isinstance(needs, list) or not 1 <= len(needs) <= 128:
            raise ValueError("原料重复或缺少关联")
        observed[item] = []
        for n in needs:
            if (not isinstance(n, list) or len(n) != 3 or n[0] not in ("quest", "craft")
                    or not isinstance(n[1], str) or not 1 <= len(n[1]) <= 128
                    or type(n[2]) is not int or not 1 <= n[2] <= 1000000):
                raise ValueError("跟踪关联格式无效")
            if n[0] == "craft":
                observed[item].append({"kind": "craft", "makes": n[1], "need": n[2]})
    if not finished:
        raise ValueError("采样未完成")
    return observed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group()
    action.add_argument("--publish", action="store_true", help="写入旧版配方参考表")
    action.add_argument("--compare", type=Path, help="对照脱敏采样，不写入游戏包")
    action.add_argument("--scan", type=Path, help="对照一段 XJPICK/1 基地扫描，不写入游戏包")
    args = parser.parse_args()
    index = json.loads((PACK / "field-guide.json").read_text(encoding="utf-8-sig"))
    if index["version"] != VERSION or index["app"] != 1782120:
        raise ValueError("游戏版本或物品索引不符")
    items = index["items"]
    entries = read_entries(items, (HERE / "recipes.txt").read_text(encoding="utf-8-sig"))
    needs = [n for row in entries.values() for n in row["needs"]]
    print(f"历史参考 {len(entries)} 个产物，{len(needs)} 组用途，{len(set(n['item'] for n in needs))} 种原料，"
          f"{sum(n['count']==0 for n in needs)} 处用量待核。现版需求以游戏当前追踪为准。")
    path = args.scan or args.compare
    if path:
        if path.stat().st_size > 1024 * 1024:
            raise ValueError("采样文件过大")
        sample = path.read_text(encoding="utf-8-sig")
        observed = scan_sample(sample) if args.scan else json.loads(sample)
        rows = [] if args.scan and not observed else compare(entries, items, observed)
        print(f"样本含 {len(rows)} 组制作关系。未观察到的材料和任务均不参与比较。")
        for product, item, amount, old, status in sorted(rows):
            print(f"{status}  {items[product]['name']}  {items[item]['name']}  采样 {amount}  旧表 {old or '未知'}")
    if args.publish:
        data = {"version": VERSION, "entries": list(entries.values())}
        output = PACK / "recipes.json"
        temp = output.with_suffix(".json.tmp")
        temp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        temp.replace(output)


if __name__ == "__main__":
    main()
