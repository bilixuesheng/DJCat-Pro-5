"""用 Pro 5 自己的代码生成设置项的标准答案：uv run --frozen python windows/tests/golden/generate_settings.py

`schema` 是每一项的组、名字和默认值；`cases` 是设置文件里的某个值被 Pro 5 读进来再存回去的样子。
Pro 5 对读不懂的值取第一个选项，Pro 6 取默认值，所以这里只收合法的和会被截到范围里的值。
"""

import json
import os
import sys
from pathlib import Path

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from PySide6.QtGui import QColor  # noqa: E402
from qfluentwidgets import ConfigItem, Theme, qconfig  # noqa: E402
from qfluentwidgets.common.style_sheet import ThemeColor  # noqa: E402

from app.config import cfg as module  # noqa: E402
from app.view.components.window_background import closeButtonColors  # noqa: E402

cfg = module.cfg
DROPPED_GROUPS = {"Experimental", "QFluentWidgets"}
DROPPED = {"ReceiveWinUIPreview"}  # 只在 Pro 5 里有用


def items():
    for name in dir(type(cfg)):
        item = getattr(type(cfg), name)
        if isinstance(item, ConfigItem) and item.group not in DROPPED_GROUPS and item.name not in DROPPED:
            yield item


def values(item):
    kind = type(item.validator).__name__
    if kind == "BoolValidator":
        return [True, False]
    if kind == "OptionsValidator":
        return list(item.validator.options)
    if kind == "RangeValidator":
        low, high = item.validator.range
        return [low, high, low - 1, high + 1, (low + high) // 2]
    if kind == "SecondsValidator":
        return [0, 1.5, -2.25, 0.0005, 0.0015, 12.3456, -12.35, 1e9, -1e9, "3.5"]
    if kind == "ColorValidator":
        return ["#ff102030", "#80abcdef", "#A1b2C3", "#1af"]
    if kind == "GeometryValidator":
        return ["10,20,1100,700", "-8,-8,1920,1040"]
    if kind == "TimeOffsetKindsValidator":
        return [[], ["broadcast"], ["broadcast", "home-card", "shutdown"]]
    if kind == "FontValidator":
        return ["默认", "跟随系统", "Microsoft YaHei UI"]
    if isinstance(item.defaultValue, str):
        return ["", "电教猫 😺 \"引号\" \\反斜杠"]
    return []


def roundTrip(item, value):
    before = item.value
    item.deserializeFrom(value)
    result = item.serialize()
    item.value = before
    return result


def palettes():
    cfg._theme = Theme.LIGHT
    qconfig._cfg = cfg
    for rgb in ((49, 101, 49), (76, 194, 255), (0, 0, 0), (255, 255, 255), (200, 30, 90), (128, 128, 128), (255, 185, 0)):
        cfg.themeColor.value = QColor(*rgb)
        for theme in (Theme.LIGHT, Theme.DARK):
            cfg._theme = theme
            yield {
                "color": "#%02x%02x%02x" % rgb,
                "dark": theme == Theme.DARK,
                "primary": ThemeColor.PRIMARY.color().name(),
                "darker": ThemeColor.DARK_1.color().name(),
            }


def closeColors():
    for rgb in ((49, 101, 49), (76, 194, 255), (0, 0, 0), (255, 255, 255), (200, 30, 90), (128, 128, 128), (255, 185, 0)):
        cfg.themeColor.value = QColor(*rgb)
        colors = closeButtonColors()
        yield {
            "color": "#%02x%02x%02x" % rgb,
            "hover": colors.hover.name(),
            "pressed": colors.pressed.name(),
            "foreground": colors.foreground.name(),
            "edge": colors.edge.name(QColor.NameFormat.HexArgb) if colors.edge is not None else None,
        }


schema = sorted(
    ({"group": i.group, "name": i.name, "default": i.serializer.serialize(i.defaultValue)} for i in items()),
    key=lambda x: (x["group"], x["name"]),
)
# 默认值随 Windows 版本而变，在 Linux 上生成的是 Win11 的。
cases = [
    {"group": i.group, "name": i.name, "stored": v, "expected": roundTrip(i, v)}
    for i in sorted(items(), key=lambda i: i.key)
    for v in values(i)
]
target = Path(__file__).with_name("settings.json")
target.write_text(
    json.dumps({"schema": schema, "cases": cases, "palettes": list(palettes()), "closeButtons": list(closeColors())}, ensure_ascii=False, indent=1) + "\n",
    encoding="utf-8",
)
print(len(schema), "settings,", len(cases), "cases")
