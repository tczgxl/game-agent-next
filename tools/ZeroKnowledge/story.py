"""Compile reviewed ZERO Sievert campaign notes. Never reads a player save or contacts a server."""
import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import tempfile

PACK = Path(__file__).resolve().parents[2] / "packs/game-center/steam-1782120"
VM = Path(r"C:\Program Files (x86)\Steam\steamapps\common\ZERO Sievert\VM")
ZH_SHA = "a4066c455cb504bd24bd34316bb0e63f652134dc5f6114e5181fe4cc27f1b3c6"
GA, CC = "Green Army", "Crimson Corporation"
WIKI = "https://www.zero-sievert.wiki/quests/zero-sievert-quests"


def compile_story(vm, pack=PACK):
    zh = vm / "ZS_vanilla/languages/chinese_simplified/chinese_simplified.csv"
    if hashlib.sha256(zh.read_bytes()).hexdigest() != ZH_SHA:
        raise ValueError("原版中文表有改动，重新核对任务与定位后再发布")
    with zh.open(encoding="utf-8-sig", newline="") as handle:
        table = {number: row for number, row in enumerate(csv.reader(handle), 1)}
    catalog = json.loads((pack / "field-guide.json").read_text(encoding="utf-8-sig"))
    if catalog["version"] != "1.5.2" or str(catalog["build"]) != "27653889":
        raise ValueError("版本不匹配，当前资料仅适用于 1.5.2 / 27653889")
    entries = {}

    def task(title_row, evidence, condition, *needs, key=None, faction="", repeat=False, extra="", branch=""):
        # Row numbers include the CSV header. Persist Number values, independent of editor line endings.
        ref = table[title_row]
        if not ref[1].startswith(("quest.name.", "ui.ux_barman_letter_name", "quest.objective.")):
            raise ValueError((title_row, ref[1]))
        rows = list(dict.fromkeys([title_row, *evidence]))
        source = "中文表编号 " + "、".join(table[i][0] for i in rows)
        if extra:
            source += " · " + extra
        code = key or ref[1].rsplit(".", 1)[1] + branch
        if code in entries or not re.fullmatch("[a-z0-9_]+", code) or faction not in ("", GA, CC):
            raise ValueError(code)
        result = dict(id=code, name=ref[4], condition=condition, source=source, faction=faction,
                      match="save" if key else "locale", repeat=repeat, needs=[])
        seen = set()
        for item, count, note in needs:
            if item not in catalog["items"] or item in seen or not isinstance(count, int) or count < 0 or not note:
                raise ValueError((code, item))
            seen.add(item)
            result["needs"].append(dict(item=item, count=count, note=note))
        entries[code] = result

    task(4711, [4712, 4654], "序章结束后到地堡酒吧。", ("prologue_letter", 1, "交给酒保，与秘密信件分开。"), key="ux_barman_letter")
    task(1891, [2122], "酒保开场任务，在森林完成战斗与撤离。", key="first_step_1")
    task(1898, [2124], "酒保前期，森林村庄东南院子。", ("toilet_paper_quest", 1, "取回任务专用的高档卫生纸，普通纸不能代替。"), key="valuable_item", extra=WIKI)
    task(3269, [4509, 4524], "按基地界面选模块或升级仓库。各方案的材料由配方另算。", key="base_building")
    task(1912, [2119], "处理森林沿线的敌人，打通临时营地。", key="unlock_makeshift_camp")
    task(3431, [3432], "森林地下电视台，地堡收音机的委托。", ("quest_battery_camera", 1, "取回摄像机电池。AAA 电池不适用。"), key="battery_camera")
    task(2042, [2120, 2044], "临时营地，先检查无线电塔。", key="the_radio_tower")
    task(2050, [2041], "调查无线电塔后在临时营地维修。", ("repair_radio_tower", 1, "任务提供的专用修理箱，已修理就不重复预留。"), key="fix_the_radio_tower")
    task(2090, [2037, 2539], "修复无线电塔后处理旧火车站的奥廖尔。", key="kill_orel")
    task(2116, [1926], "酒保的普通 U 盘委托。", ("usb", 2, "普通 U 盘，锯木厂任务盘和标地图的日常盘不通用。"), key="find_usb", extra="§6.9 https://leilie.top/2026-09-14/Game-ZERO-Sievert")
    task(2058, [2896, 2897], "检查游戏角色的辐射状态，目标是橙色，无物品交付。", key="radiation_effect")
    task(1931, [2125, 2479], "工业区主码头，两艘废船之间。", ("gps_marker", 1, "到目标点放置。已放置就不再需要本次这件。"), key="new_arrivals")
    task(2106, [2040], "工业区西北列车坟场。", ("key_laboratory_rovinata", 1, "把损坏的卡交给酒保复制。"), key="laboratory_key")
    task(2113, [2038, 2237, 2250], "先交损坏的卡，再进临时营地的实验室。",
         ("key_laboratory_makeshift_camp", 1, "进门用，完成前置后可向酒保补买。"),
         ("key_laboratory_doc_room", 1, "实验室里取得的一次性主房间卡。"),
         ("document_quest_lab", 1, "交回实验室文件，与日常的 1 号、2 号文件区分。"), key="laboratory_document", extra="trader.json · laboratory_key")
    task(2093, [2123, 2529], "实验室之后，去沼泽下水道关控制阀。捷径钥匙不是交付物。", key="gate_sewer")
    task(2000, [2036, 2003], "根据直升机坠毁情报去沼泽。", ("scatola_nera", 1, "带回坠机现场的飞行记录仪。"))
    task(2006, [2121, 2008], "黑匣子调查后，夜间配合绿军行动。")
    task(2110, [2127], "沼泽村庄调查。目标是现场的紫水晶，不用交火焰水晶。", key="the_crystal", extra="roaming.json")
    task(3258, [3257, 3768], "沼泽下水道，调查腐牙附近的机器。", ("quest_documents_rotking", 1, "取回化学异常文件。"))
    task(2097, [2126, 2531, 2532, 2533, 2534, 2535], "通往商场的路打通后逐店侦察。")
    task(2794, [2796], "商场首领挑战。护甲是奖励。")
    task(2795, [2981], "商场首领的后续挑战。")
    task(2798, [2799, 2800, 2801, 2802, 2803], "调查商场四处洗手间，不要求上交卫生纸。")
    task(2809, [2810], "商场地下北侧，靠近后门。", ("document_power_grid", 1, "取回电网文件，后续修桥。"))
    task(2804, [2805, 2806], "车库东北角，调查撤离点。实际使用撤离点时另看开门提示。")
    task(2824, [2825, 2823], "提交电网文件后，走商场东北地下通道维修输电塔。",
         ("repair_power_grid", 1, "接任务时提供。只用专用电网修理包。"))
    task(2811, [2812], "恢复电网后侦察城市。")
    task(1264, [2813], "检查各地的撤离点。")
    task(3103, [3104], "前往扎科夫后，重返临时营地处理奥廖尔。", key="kill_orel_2", extra="trader.json")
    task(3109, [3110], "商场地下停车场的战斗任务。")
    task(2840, [2852, 2842], "城北广场附近查看总部入口。")
    task(2974, [2853, 2975], "查看总部入口之后，搜索学校内的遗体。", ("quest_documents_school", 1, "带回学校文件。"))
    task(2841, [2854, 2846, 2851], "取回学校文件后，操作六个开关。")
    task(4097, [4098, 4104], "关闭机器后从观察者总部下方穿过旧铁路。")
    task(4106, [4099, 4100, 4101, 4102, 4103, 4105], "地下铁路后，检查四处开关。夜视仪是装备建议。")

    # Unknown
    task(2826, [2827, 2829], "神秘人支线，去工业区油厂找博士。",
         ("key_laboratory_elevator", 1, "找到电梯钥匙后留给下一步使用，不要重复备两把。"))
    task(2832, [2833, 2237], "找到博士后，重返临时营地实验室。",
         ("key_laboratory_makeshift_camp", 1, "重返实验室用，有剩余次数就沿用。"),
         ("key_laboratory_elevator", 0, "使用上一任务拿到的同一把电梯钥匙。"),
         ("quest_psy_helmet_circuit", 1, "从研究机器取回电路板交给神秘人。"))
    task(2837, [2835, 2836], "完成头盔升级后，回沼泽调查水晶。", ("psy_helmet", 1, "随身装备，进入任务区域前确认佩戴。"))
    task(2838, [2839, 2991, 2992], "外神之后，搜索扎科夫西北办公室与公寓二楼。",
         ("quest_documents_revelations_1", 1, "第一部分，和第二部分各取一份。"),
         ("quest_documents_revelations_2", 1, "第二部分，不能用第一部分代替。"))

    # Independent and pre-membership tasks
    task(2109, [2130], "森林伊戈尔仍在时可做。数量另据社区指南，接单后以 PDA 为准。",
         ("medikit_long", 2, "T-000 医疗包。"), ("bandage", 4, "普通绷带。"), ("raw_meat", 10, "准备生肉。"),
         key="igor_supplies", extra=WIKI)
    task(2098, [2131, 2561], "帮助伊戈尔之后，临时营地。", key="igor_revenge")
    task(709, [2132, 2133], "垃圾佬委托，在沼泽寻找。", ("ring_grigory", 1, "专属指环，别用普通首饰代替。"), key="mr_junk_ring")
    task(2102, [2514, 1965], "绿军入队前，森林锯木厂保险箱。", ("quest_find_usb_sawmill", 1, "带回专用 U 盘。"), key="documents_sawmill", extra=WIKI)
    task(1956, [1957], "绿军关于伊戈尔的委托，注意与伊戈尔支线的选择冲突。", key="old_man")
    task(2118, [2511, 2553], "绿军入队前，检查临时营地汽车旅馆入口。", key="motel_1")
    task(1913, [2510], "清理旅馆外的感染源后搜最深处房间。",
         ("quest_motel_2_document", 1, "从参谋遗体带回文件。同名绝密文件按来源区分。"), key="motel_2")
    task(1945, [2513], "绿军入队前，去沼泽调查侦察队。", key="missing_group_1")
    task(1948, [2507], "调查失踪小队后处理沼泽里的威胁。", key="missing_group_2")
    task(1907, [2505], "深红公司入队前，去森林调查失踪的补给车队。")
    task(1909, [2506], "调查森林补给车队后的战斗任务。")
    task(2108, [2508], "深红公司入队前，工业区港口东南角。", ("quest_crimson_equipment_bag", 1, "带回装着电子元件的任务公文包。"))
    task(2117, [2512], "深红公司入队前，森林村庄北边。", ("quest_retrieve_document_village", 1, "搜猎人遗体，带回对应文件。"))
    task(2087, [2509, 2744], "深红公司入队前，森林村庄警察局。", ("quest_document_2", 1, "处理拉扎尔后取回另一份绝密文件。"))

    # Faction-specific branches. Shared tasks have a single entry.
    task(2115, [2488, 2519], "绿军入队后，调查沼泽遇袭车队。", key="find_convoy_ga", faction=GA)
    task(1962, [2503], "绿军，车队事件后的报复行动。", faction=GA)
    task(2100, [2489], "绿军，报复行动后前往工业区港口西侧。",
         ("quest_concrete_bag", 1, "在混凝土块附近找任务箱。工业区日常水泥箱另算。"), faction=GA)
    task(2105, [2500, 2520, 2521, 2522], "绿军，在地堡拆除三处摄像头。无需提前买摄像头。", faction=GA)
    task(2112, [2494], "绿军，临时营地调查弗拉索夫。", ("quest_dogtag_spy", 1, "带回其身份牌。"), faction=GA)
    task(2095, [2499, 2523], "绿军，调查商场超市装卸区南侧。", faction=GA)
    task(2094, [2501, 2524, 2525], "绿军，选定商场前哨站后。",
         ("gps_marker", 2, "商场东北发电机、地下停车场卡车各放一个。放过的点不用再备。"), faction=GA)
    task(2103, [2495, 2555, 2556, 2557], "绿军，商场战斗任务。", faction=GA)
    task(2815, [2748], "绿军，扎科夫前哨站建立后。",
         ("quest_documents_police_station", 1, "取回扎科夫警察局文件，区别于日常文件。"), faction=GA)
    task(2816, [2817, 2818], "绿军，寻找扎科夫加油站。无需事先囤汽油。", faction=GA)
    task(2091, [2492], "绿军后期冲突。", key="the_war_ga", faction=GA, extra="roaming.json")
    task(2101, [2129, 2072], "深红公司，入队后去绿军地堡区。", ("camera_crimson_quest", 1, "在架子附近放置任务摄像头。"), faction=CC)
    task(2107, [2497], "深红公司，针对绿军士官的战斗任务。", faction=CC)
    task(2114, [2498, 2541], "深红公司，侦察临时营地的绿军前哨站。", ("gps_marker", 1, "在前哨站完成定位。"), faction=CC)
    task(2092, [2493, 2542], "深红公司，到沼泽寻找间谍。", faction=CC)
    task(2099, [2491, 2543, 2544, 2545], "深红公司，找到间谍后部署监控。",
         ("quest_transmitter", 3, "商场正门、东门附近和地下停车场的监控室各放一个。"), faction=CC)
    task(2104, [2502], "深红公司，商场 Keri 鞋店。", ("camera_crimson_quest", 1, "在鞋店装监控，以任务栏为准。"), faction=CC)
    task(2111, [2547], "深红公司，处理商场的绿军前哨站。", faction=CC)
    task(2814, [2749, 2988], "深红公司，扎科夫前哨站建立后。", ("quest_documents_fire_station", 1, "取回扎科夫消防站文件，区别于日常文件。"), faction=CC)
    task(2819, [2750, 2751], "深红公司，寻找扎科夫药店入口。无需交医疗用品。", faction=CC)
    task(2091, [2490], "深红公司后期冲突。", key="the_war_cc", faction=CC, extra="roaming.json")
    task(2096, [2496], "绿军，前往商场枪店。", ("quest_retrieve_equipment_ga", 1, "只取绿军任务的装备箱。"),
         faction=GA, branch="_ga", extra="barter.json")
    task(2096, [2496], "深红公司，前往商场枪店。", ("quest_retrieve_equipment_cc", 1, "只取深红公司任务的装备箱。"),
         faction=CC, branch="_cc", extra="barter.json")
    task(2820, [2745, 2746, 2747], "绿军或深红公司，抵达扎科夫后按所属阵营接一次。",
         ("gps_marker", 1, "城市东南工地中心放一个，两个阵营不要重复累计。"))

    # Nuclear Winter
    task(4527, [4529, 5743], "酒保，前往电厂郊外的检修线。", ("nw_expedition_manifest", 1, "带回侧线附近探险队营地的清单。"), key="nw_line_to_the_plant")
    task(4530, [4532, 5744], "郊外重复委托，每次独立结算。", ("nw_sealed_cargo", 1, "每次取一箱，位置会变。"), repeat=True)
    task(4540, [4541, 4550], "在郊外修复水库边中继小屋。", ("nw_relay_board", 1, "货场车间找备件，安装到机架。"))
    task(4542, [4543, 4552], "郊外水库冰面营地。", ("nw_fisherman_tin", 1, "从渔夫处取回铁皮罐。"))
    task(4544, [4545, 4554], "郊外坎卜斯首次委托。", ("nw_krampus_bell", 1, "首次要交铃铛。后续「狩猎」不再收铃铛。"))
    task(5832, [5833], "重复狩猎，只要求击杀并撤离，铃铛和角归玩家。", repeat=True)
    task(5842, [5843, 5844], "郊外围墙附近的清理人墓地。", ("nw_dosimeter_tag", 3, "收集三块剂量计牌。"))
    task(5846, [5847, 5848], "郊外水库冰钓洞，按次交付。", ("nw_ice_core", 2, "每次带两根冰芯。"), repeat=True)
    # These two DLC quests only use their own quest items. Never add non-catalogue IDs
    # to the vanilla item index or count all puppy breeds as simultaneous requirements.
    for key, stem, title, condition in (
        ("ud_lost_puppy", "puppy", "小逃兵", "Underdogs 扩展。带回一只任务指定的幼犬，品种以 PDA 为准。"),
        ("ud_nina_delivery", "delivery", "给妮娜的货", "Underdogs 扩展。带回工业区码头两台起重机之间的手提箱。"),
    ):
        entries[key] = dict(id=key, name=title, condition=condition, match="save", repeat=False, faction="",
                            source=f"Underdogs/dlc.json · strings.chinese_simplified.quest_{stem}_text", needs=[])
    return {"version": "1.5.2", "entries": list(entries.values())}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vm", type=Path, default=VM)
    parser.add_argument("--publish", action="store_true")
    args = parser.parse_args()
    data = compile_story(args.vm)
    entries = data["entries"]
    needs = [n for row in entries for n in row["needs"]]
    print(f"{len(entries)} 条剧情，{len(needs)} 个用途，{len({n['item'] for n in needs})} 种物品，"
          f"{sum(r['match']=='save' for r in entries)} 个已核对任务编号")
    if args.publish:
        with tempfile.NamedTemporaryFile(dir=PACK, mode="w", encoding="utf-8", delete=False) as handle:
            json.dump(data, handle, indent=2, ensure_ascii=False)
            handle.write("\n")
        os.replace(handle.name, PACK / "story.json")


if __name__ == "__main__":
    main()
