"""用 Pro 5 自己的代码生成主页卡片的标准答案：uv run --frozen python windows/tests/golden/generate_home.py

`cards` 是设置文件里的 Custom Home Card 被 Pro 5 整理后的样子，补上的随机 ID 写成 "?"；
`problems` 是每种动作的校验结果；`arguments` 是启动程序时参数怎么拆。
"""

import json
import os
import sys
from pathlib import Path

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from PySide6.QtCore import QProcess  # noqa: E402

from app.common import home_cards  # noqa: E402

RAW = [
    {"id": "a", "title": " 课程表 ", "description": "打开课程表", "icon": {"type": "fluent", "name": "CALENDAR"},
     "actions": [{"id": "1", "type": "url", "target": " example.com "}, {"id": "1", "type": "DELAY", "seconds": "7"}]},
    {"id": "a", "title": "同一个 ID", "actions": [{"type": "path", "target": "D:\\资料"}]},
    {"title": "没有 ID", "icon": {"type": "file", "file": "C:/别处/cat.png"}, "actions": [{"id": "x", "type": "wallpaper", "target": "a.png"}]},
    {"id": "b", "title": "x" * 50, "description": "说" * 130, "icon": {"type": "fluent", "name": "没有这个"},
     "actions": [{"id": "p", "type": "program", "target": "notepad.exe", "arguments": "a b", "working_dir": " C:\\ ", "wait": True, "extra": 1}]},
    {"id": "c", "title": "命令", "icon": "坏的", "actions": [{"id": "s", "type": "shell", "command": "dir", "show_console": True}]},
    {"id": "d", "title": "等待的范围", "actions": [{"id": str(i), "type": "delay", "seconds": s} for i, s in enumerate([0, 99999999, 3.9, "abc", None])]},
    {"id": "e", "title": "", "actions": [{"id": "s", "type": "delay"}]},
    {"id": "f", "title": "没有动作", "actions": [{"type": "以后才有的"}]},
    "坏的",
    {"id": "g", "title": "图片", "icon": {"type": "file", "file": ""}, "actions": [{"id": "s", "type": "path"}]},
]
ACTIONS = [
    {"type": "program"}, {"type": "program", "target": "a"}, {"type": "shell"}, {"type": "shell", "command": "a"},
    *({"type": "url", "target": t} for t in ("", "example.com", "http://a", "HTTPS://A/b?c", "ftp://a", "https://", "https:///a", "a?b=http://c", "javascript:alert(1)", "https://?a")),
    {"type": "path"}, {"type": "path", "target": "a"},
    {"type": "wallpaper"}, *({"type": "wallpaper", "target": t} for t in ("a.JPG", "a.webp", "a", "a.b.bmp")),
    {"type": "delay"},
]
ARGUMENTS = ["", "  ", "a b  c", '"a b" c', 'x="a b"', '"D:\\资料\\"', '"""a"""', '"a""b"', '"" a', "a\tb", '--title="说 ""引号"" 吧"', '"没有收尾 的']


def cards():
    given = {c["id"] for c in RAW if isinstance(c, dict) and "id" in c} | {a["id"] for c in RAW if isinstance(c, dict) for a in c["actions"] if "id" in a}
    result = home_cards.normalizeCustomCards(RAW)
    for value in [*result, *(a for c in result for a in c["actions"])]:
        if value["id"] not in given:
            value["id"] = "?"
    return result


answer = {
    "raw": RAW,
    "cards": cards(),
    "problems": [{"action": a, "problem": home_cards.validateAction(a) or None} for a in ACTIONS],
    "arguments": [{"text": t, "parts": QProcess.splitCommand(t)} for t in ARGUMENTS],
}
Path(__file__).with_name("home.json").write_text(json.dumps(answer, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
print(len(answer["cards"]), "cards")
