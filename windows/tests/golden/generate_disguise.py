"""用 Pro 5 自己的代码生成反弹窗拦截的标准答案：uv run --frozen python windows/tests/golden/generate_disguise.py

`plans` 是每次启动时换不换名、上次换名日期该记成哪天（空的是不动），`names` 是该叫什么、和磁盘上的名字对不对得上，
`customs` 是自己填的名字收不收，`tips` 是反拦截提示显不显示，`words` 是随机名由哪些词拼成。
诚实名换成 Pro 6 的。
"""

import itertools
import json
import sys
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from app.common import anti_popup_block as block  # noqa: E402

block.HONEST_PRODUCT_NAME = HONEST = "电教猫 Pro"
TODAY = date(2026, 11, 27)


def plans():
    rotated = ("", "garbage", "2026-11-27", "2026-11-26", "2026-11-25", "2026-11-24", "2026-11-24T08:00:00", "2026-10-01", "2027-01-01")
    for enabled, mode, days, on in itertools.product((False, True), (block.MODE_AUTO, block.MODE_MANUAL), (1, 3, 30), rotated):
        rotate, baseline = block.startupRotationPlan(enabled, mode, days, on, TODAY)
        yield {"enabled": enabled, "mode": mode, "days": days, "rotatedOn": on, "rotates": rotate, "baseline": baseline and baseline.isoformat()}


def names():
    for enabled, name, current in itertools.product((False, True), ("SmartClass 4", "", " SmartClass 4 "), ("SmartClass 4", "DJCat Pro", HONEST, None)):
        yield {
            "enabled": enabled,
            "name": name,
            "current": current,
            "desired": block.desiredProductName(enabled, name),
            "isLost": block.needsReapply(enabled, name, current),
        }


golden = {
    "honest": HONEST,
    "today": TODAY.isoformat(),
    "plans": list(plans()),
    "names": list(names()),
    "customs": [{"text": text, "name": block.normalizeCustomName(text)} for text in ("SmartClass 4", "  SmartClass 4\t", "", "   ", HONEST, f" {HONEST} ", "课堂助手", "DJCat Pro")],
    "tips": [
        {"enabled": enabled, "forever": forever, "now": now, "shown": block.tipShouldShow(enabled, forever, now)}
        for enabled, forever, now in itertools.product((False, True), repeat=3)
    ],
    "words": [block._FIRST_WORDS, block._SECOND_WORDS, block._THIRD_WORDS],
}
Path(__file__).with_name("disguise.json").write_text(json.dumps(golden, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
