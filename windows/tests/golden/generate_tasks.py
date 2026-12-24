"""用 Pro 5 自己的代码生成自动任务的标准答案：QT_QPA_PLATFORM=offscreen uv run --frozen python windows/tests/golden/generate_tasks.py

`tasks` 是设置文件里的自动任务被 Pro 5 整理后的样子，补上的随机 ID 写成 "?"；`intervals` 是间隔任务的到点；
`rotations` 是轮换到哪张；`paths` 是同一张图的比较键。
"""

import json
import os
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from app.common import home_card_tasks, interval_tasks, wallpaper  # noqa: E402

ZONE = timezone(timedelta(hours=8))
RAW = [
    {"id": "a", "name": " 打开课程表 ", "time": "8:5:3", "weeks": [0, 2, "4", 9, 2], "mode": "existing", "operation": "close", "targetKey": "全屏投送", "targetTitle": "全屏投送", "enabled": False},
    {"id": "a", "name": "同一个 ID", "trigger": "APPLICATION", "event": "silent-startup", "mode": "custom", "actions": [{"id": "x", "type": "url", "target": "a.cn"}, {"type": "坏的"}]},
    {"name": "x" * 60, "targetTitle": "很" * 60, "trigger": "以后才有的", "event": "以后才有的", "mode": "以后才有的", "operation": "以后才有的", "time": "12:00:00"},
    {"id": "g", "trigger": "guard", "program": {"target": " C:\\Class\\App.exe ", "arguments": "--tray", "extra": 1}, "enabled": True},
    {"id": "i", "trigger": "interval", "mode": "wallpaper", "interval": {"value": "3", "unit": "HOUR"}, "start": "2026-10-26 8:00:00",
     "wallpaper": {"mode": "rotation", "fixed": "C:\\f.jpg", "rotation": ["C:\\Pictures\\a.jpg", "c:/pictures/A.JPG", "", None, "C:\\Pictures\\b.png", "C:\\Pictures\\x\\..\\B.png"]}},
    {"id": "m", "trigger": "interval", "mode": "wallpaper", "interval": {"value": 0, "unit": "week"}, "start": "昨天", "wallpaper": {"mode": "shuffle", "fixed": 3, "rotation": "坏的"}},
    {"id": "n", "trigger": "interval", "interval": "坏的", "program": "坏的", "wallpaper": None, "actions": "坏的", "weeks": "坏的"},
    "坏的",
]
INTERVALS = [
    ({"value": 2, "unit": "hour"}, "2026-10-26 08:00:00", ["2026-10-26 09:00:00", "2026-10-27 08:00:00"], ["2026-10-27 09:30:00", "2026-10-27 10:00:00", "2026-10-26 07:59:59"]),
    ({"value": 1, "unit": "day"}, "2026-11-01 07:30:00", ["2026-10-01 00:00:00"], ["2026-10-31 23:00:00", "2026-11-01 07:30:00", "2026-11-04 07:29:59"]),
    ({"value": 45, "unit": "minute"}, "2026-10-26 00:00:07", ["2026-10-26 00:00:07"], ["2026-10-26 00:00:07", "2026-10-26 00:45:07", "2026-12-24 12:00:00"]),
]
ROTATIONS = [
    (["a", "b", "c"], "", "", []), (["a", "b", "c"], "a", "", []), (["a", "b", "c"], "c", "", []), (["c", "a", "b"], "A", "", []),
    (["a", "c"], "b", "c", []), (["a", "c"], "b", "", []), (["a", "b", "c"], "a", "", ["b"]), (["a", "b"], "", "", ["a", "b"]), (["a"], "a", "", []),
]
PATHS = ["", "C:\\A\\b.JPG", "c:/a//./B.jpg", "C:\\x\\..\\a", "C:\\..\\a", "\\\\Server\\Share\\a", "a\\..\\..\\b", "\\a\\..\\b", ".\\a", "C:a"]


def moment(text):
    return datetime.strptime(text, "%Y-%m-%d %H:%M:%S").replace(tzinfo=ZONE)


def text(value):
    return value and value.strftime("%Y-%m-%d %H:%M:%S")


def tasks():
    result = home_card_tasks.normalizeHomeCardTasks(RAW)
    given = {"a", "g", "i", "m", "n", "x"}
    for value in [*result, *(a for t in result for a in t["actions"])]:
        if value["id"] not in given:
            value["id"] = "?"
    return result


def intervals():
    for interval, start, afters, nows in INTERVALS:
        task = {"interval": interval, "start": start}
        for after in afters:
            for now in nows:
                yield {
                    **task, "after": after, "now": now,
                    "latest": text(interval_tasks.latestDue(task, moment(after), moment(now))), "next": text(interval_tasks.nextDue(task, moment(now))),
                }


answer = {
    "raw": RAW,
    "tasks": tasks(),
    "intervals": list(intervals()),
    "rotations": [
        {"rotation": r, "current": c, "successor": s, "gone": gone, "next": wallpaper.nextRotationWallpaper(r, c, s, lambda path, gone=gone: path not in gone)}
        for r, c, s, gone in ROTATIONS
    ],
    "paths": [{"path": p, "key": home_card_tasks.wallpaperKey(p)} for p in PATHS],
}
Path(__file__).with_name("tasks.json").write_text(json.dumps(answer, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
print(len(answer["tasks"]), "tasks")
