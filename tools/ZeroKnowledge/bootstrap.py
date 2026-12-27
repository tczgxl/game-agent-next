"""Verify or generate the three local-only ZERO Sievert artifacts. No network or save access."""

import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import tempfile

sys.dont_write_bytecode = True
import build
from index_zero import detailed_index


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
PACK = ROOT / "packs" / "game-center" / "steam-1782120"
MOD = ROOT / "tools" / "ZeroBridge" / "XunjiPickup"
DEFAULT_VM = Path(r"C:\Program Files (x86)\Steam\steamapps\common\ZERO Sievert\VM")

# The two hashes below identify the shipped notes and index script for this version.
# The manifest separately pins the detailed catalog consumed by ZeroPack.
FIELD_HASH = "a66166ea990b5cbfe3584befff491fd3a5c1a0037a3466198d3e7bd5e8bb83fe"
SCRIPT_HASH = "eca2e1f2557b20a168f379cfedf38d1e04f7a77508ca284b7d95397db9e78338"


def generate(vm: Path) -> dict[Path, bytes]:
    if not (vm / "ZS_vanilla" / "gamedata").is_dir() or len(vm.parents) < 3:
        raise ValueError("VM 目录缺少原版数据")
    manifest = json.loads((PACK / "manifest.json").read_text(encoding="utf-8-sig"))
    if manifest["gameId"] != "steam:1782120" or manifest["build"] != build.BUILD:
        raise ValueError("游戏包版本不匹配")

    items = build.catalog(vm)  # Also checks the local Steam app manifest.
    if len(items) != 1013 or not all(re.fullmatch(r"[A-Za-z0-9_]+", key) for key in items):
        raise ValueError("物品 ID 不匹配")
    notes = build.compile_notes([HERE / "notes" / f for f in ("chart.json", "bili.json")], items)
    guide = build.encode({
        "schema": 1, "app": 1782120, "build": build.BUILD,
        "version": "1.5.2", "items": items, "cards": notes,
    })
    script = ("XjpIds = " + json.dumps(sorted(items)) + ";\r\nreturn XjpIds\r\n").encode("ascii")
    targets = {
        PACK / "items.json": (detailed_index(vm, build.BUILD), manifest["hashesLF"]["items.json"]),
        PACK / "field-guide.json": (guide, FIELD_HASH),
        MOD / "items.script": (script, SCRIPT_HASH),
    }
    for path, (payload, expected) in targets.items():
        if path.resolve() != path or path.is_symlink() or path.is_relative_to(vm.parent):
            raise ValueError("输出目录不能是链接或游戏目录")
        if hashlib.sha256(payload).hexdigest() != expected:
            raise ValueError("生成结果与基准不符")
    return {path: payload for path, (payload, _) in targets.items()}


def publish(changes: dict[Path, bytes]) -> None:
    """Stage and verify the entire batch before replacing the first file."""
    staged = {}
    try:
        for path, payload in changes.items():
            with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as tmp:
                staged[path] = Path(tmp.name)
                tmp.write(payload)
            if staged[path].read_bytes() != payload:
                raise OSError("临时文件校验失败")
        for path, tmp in staged.items():
            os.replace(tmp, path)
    finally:
        for tmp in staged.values():
            tmp.unlink(missing_ok=True)


def main() -> int:
    parser = argparse.ArgumentParser(description="本机核验零希沃特 1.5.2 的三个索引。默认只读。")
    parser.add_argument("--vm", type=Path, default=DEFAULT_VM, help="Steam 游戏安装目录下的 VM 文件夹")
    parser.add_argument("--publish", action="store_true", help="将通过核验的三个索引写入项目")
    args = parser.parse_args()
    try:
        targets = generate(args.vm.resolve())
        changes = {}
        for path, data in targets.items():
            present = path.exists()
            same = present and path.read_bytes() == data
            if not same:
                changes[path] = data
            label = "已一致" if same else ("需更新" if present else "待生成")
            print(label, path.relative_to(ROOT).as_posix(), hashlib.sha256(data).hexdigest())
        if args.publish:
            publish(changes)
            next_step = "请重启寻迹。" if (ROOT / "GameAgent.Next.exe").is_file() else "请重新构建桌面程序。"
            print(f"核验通过，更新 {len(changes)} 个文件。{next_step}")
        else:
            print("预检通过，未写入。需要生成时在同一命令后添加 --publish。")
        return 0
    except OSError:
        print("文件访问失败，请检查 --vm、Steam 清单、项目文件与读写权限。", file=sys.stderr)
    except (ValueError, KeyError, TypeError, IndexError, AttributeError, csv.Error):
        print("校验未通过，请核对原版 1.5.2（构建 27653889）、语言表和随附笔记。", file=sys.stderr)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
