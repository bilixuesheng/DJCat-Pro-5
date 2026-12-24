"""用 Pro 5 自己的代码生成报错上报和存储迁移的标准答案：uv run --frozen python windows/tests/golden/generate_diagnostics.py

`scrub` 是 Error Report 里去掉安装位置和用户名以后的文字；`rebase` 是搬了 App Data Directory 以后设置里的路径。
"""

import json
import os
import sys
from pathlib import Path, PureWindowsPath
from unittest.mock import patch

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from app.common import error_report  # noqa: E402
from app.config.paths import rebasePaths  # noqa: E402

APP, HOME = "C:\\Tools\\DJCat Pro", "C:\\Users\\stu"
MESSAGES = [
    "[Errno 2] No such file: 'C:\\\\Users\\\\stu\\\\a.png'",
    "Qt: C:/Users/stu/b.png; log: c:\\users\\STU\\c.log",
    "program: 'C:\\\\Tools\\\\DJCat Pro\\\\DJCatPro\\\\UserConfig.json' C:/tools/djcat pro/app/a.py",
    "C:\\Users\\student\\a.png",
    "C:\\Users\\stu",
    "\"C:\\Users\\stu\" 'C:\\Users\\stu' C:\\Users\\stu 后面",
    "C:\\Tools\\DJCat Pro",
    "没有路径",
]
FROM, TO = "/data/user/DJCatPro", "/data/program/DJCatPro"
SETTINGS = {
    "AppStore": {"InstallLocation": f"{FROM}/Program", "Relocation": {}},
    "HomePage": {"PinnedApplicationCards": [{"icon_path": f"{FROM}/AppStoreCache/图标.png", "id": 7, "url": f"https://a{FROM}"}]},
    "Broadcast": {"Title": FROM, "LastBroadcast": {"content": f"说一说 {FROM}/a", "active": True, "other": None}},
    "Banner": {"BannerImagePath": f"{FROM}2/a.png", "BannerBrightness": 100, "Offset": 1.5},
    "Personalization": {"ApplicationIconPath": "/elsewhere/a.ico", "Empty": ""},
}


def scrub(text):
    with (
        patch.object(error_report, "APP_DIR", PureWindowsPath(APP)),
        patch.object(error_report.os.path, "expanduser", return_value=HOME),
    ):
        return error_report._scrubPaths(text)


answer = {
    "app": APP,
    "home": HOME,
    "scrub": [{"text": text, "scrubbed": scrub(text)} for text in MESSAGES],
    "from": FROM,
    "to": TO,
    "settings": SETTINGS,
    "rebased": rebasePaths(SETTINGS, Path(FROM), Path(TO)),
}
Path(__file__).with_name("diagnostics.json").write_text(json.dumps(answer, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
print(len(MESSAGES), "messages")
