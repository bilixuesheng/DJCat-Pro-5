"""用 Pro 5 自己的代码生成应用市场的标准答案：uv run --frozen python windows/tests/golden/generate_store.py

`versions` 从旧到新排好，同一组里的一样新；`folders`、`entries`、`programs`、`addresses` 是哪些名字、路径和网址能用、用成什么样，
null 是拒绝；`images` 是缓存文件名；`live` 是能不等更新直接打开的动作；`pins` 是固定卡片整理后的样子；`apps` 是目录和本机合起来的样子。
"""

import json
import os
import sys
import tempfile
from functools import cmp_to_key
from pathlib import Path

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from app.common import application_store as store  # noqa: E402
from app.common.application_version import versionKey  # noqa: E402
from app.common.home_cards import normalizePinnedCards  # noqa: E402
from app.view.pages.app_store_page import AppStorePage  # noqa: E402

VERSIONS = ["1.0.0-rc.1", "1.0", "1.0.0", "v1", "1.0.0+build7", "1.0.0-kb1", "1.0.0-rc.2", "1.0.0-rc.10", "1.0.1", "1.1.0", "1.10", "2.0.0", "1.9.0", "5.1.4",
            "5.1.4-kb20260914", "5.1.4-kb20260901", "5.1.4-pre.1", "5.1.4-alpha", "2026.09", "2026.9.0", "r12", "r9", "beta", "abc 3", "1.0b2", "0", "99999999999999999999.1", " V3.0 "]
FOLDERS = ["demo", "Demo App", "../Demo App", "Demo/App", "Demo\\App", "CON", "con", "LPT1.tools", "LPT10", "Demo.", "Demo ", " demo", ".demo", "_demo", "中文", "a" * 64, "a" * 65, "", "a.b-c_d", "COM0"]
ENTRIES = ["root/app.exe", "../escape.exe", "root/CON.txt", "/abs", "C:/x", "C:x", "a\\b.txt", "\\\\server\\x", "./a", "a//b", "a/./b", ".", "", "a/../b", "a:b", "a?.txt", "a/b ", "a/b.", "a/", "目录/程序.exe",
           "a\tb", "nul", "a/aux.d/b", "x/COM5", "é/ü"]
PROGRAMS = ["app.exe", "bin/app.EXE", "bin\\app.exe", "bad?.exe", "CON.exe", "folder./app.exe", "app.bat", "/app.exe", "\\app.exe", "C:\\app.exe", "../app.exe", "a//b.exe", "a/./b.exe", ".exe", "a b/程序.exe", "app.exe ", "a|b.exe"]
ADDRESSES = ["https://example.test/a.png", " HTTPS://Example.test/A?b=c ", "http://example.test", "https://", "https://user@example.test", "https://user:pw@example.test", "https://[", "ftp://a", "example.test", "", "https://a\nb",
             "https://例子.测试/图.png"]
IMAGES = ["https://example.test/icon.png", "https://example.test/icon.ICO?revision=2", "https://example.test/a.webp#x", "https://example.test/icon", "https://example.test/a.tiff", "https://example.test/图标.JPEG?x=a.png"]
ACTIONS = [{"type": "url", "target": "https://example.test/a"}, {"type": "URL", "target": "http://example.test/a"}, {"type": "url", "target": "https://u@example.test"}, {"type": "uri", "target": "classisland://app/a"},
           {"type": "uri", "target": "ClassIsland://app"}, {"type": "uri", "target": "other://app"}, {"type": "program", "target": "https://example.test"}, {"type": "uri"}]
ACTION = {"type": "program", "target": "app.exe", "arguments": {"args": ["--课程"]}}
PINS = [
    {"app_id": 7, "preset_id": 0, "title": " 课程 ", "description": "说明", "action": ACTION, "install_dir": "demo", "icon_url": "https://a/b.png", "icon_path": "C:\\a.png"},
    {"app_id": "7", "preset_id": "3", "title": None, "action": {}},
    {"app_id": 7, "preset_id": 0, "title": "重复", "action": ACTION},
    {"app_id": 0, "preset_id": 1, "action": ACTION}, {"app_id": 1, "preset_id": -1, "action": ACTION}, {"app_id": 2, "preset_id": 1}, {"preset_id": 1, "action": ACTION}, "坏的",
]
CATALOG = [
    None, {"id": "bad"},
    {"id": 1, "name": "没有安装包", "packages": [], "presets": "bad"},
    {"id": 2, "name": "别的架构", "version": "1", "packages": {"arm64": {"enabled": True}}},
    {"id": 3, "name": "停用", "packages": {"x86_64": {"enabled": False}}},
    {"id": 4, "name": "装着旧版", "version": "2.0", "install_dir": "four", "manifest_revision": 1, "packages": {"x86_64": {"enabled": True, "sha256": "A" * 64}}, "open_action": ACTION, "presets": [{"id": 1, "title": "新"}]},
    {"id": 5, "name": "只改了说明", "version": "1.0", "install_dir": "five", "manifest_revision": 3, "developer": "电教猫", "packages": {"x86_64": {"enabled": True}}, "open_action": ACTION,
     "presets": [{"id": 9, "title": "加的", "description": "", "action": ACTION}, "坏的"]},
    {"id": 6, "name": "装着但不再支持", "version": "9.0", "install_dir": "six", "packages": {}},
]
INSTALLED = {
    "four": {"id": 4, "name": "旧名字", "version": "1.0", "install_dir": "four", "open_action": {"type": "program", "target": "old.exe"}},
    "four-old": {"id": 4, "name": "更旧", "version": "0.9", "install_dir": "four"},
    "five": {"id": 5, "name": "五", "version": "1.0", "install_dir": "别处", "manifest_revision": 2, "open_action": None, "extra": 1},
    "six": {"id": "6", "name": "六", "version": "1.0", "install_dir": "six"},
    "local": {"id": 8, "name": "只在本机", "version": "3", "description": "离线", "open_action": ACTION, "presets": [{"id": 2, "title": "预设", "action": ACTION}]},
    ".hidden": {"id": 10, "name": "藏起来的"}, "broken": "不是 JSON", "no-id": {"name": "没有编号"},
}


def attempt(function, value):
    try:
        return function(value)
    except store.ApplicationStoreError:
        return None


def versions():
    groups = []
    for version in sorted(VERSIONS, key=cmp_to_key(lambda a, b: (versionKey(a) > versionKey(b)) - (versionKey(a) < versionKey(b)))):
        if groups and versionKey(groups[-1][0]) == versionKey(version):
            groups[-1].append(version)
        else:
            groups.append([version])
    return groups


def apps(root):
    for name, manifest in INSTALLED.items():
        (root / name).mkdir()
        (root / name / store.MANIFEST_NAME).write_text(manifest if isinstance(manifest, str) else json.dumps(manifest, ensure_ascii=False), encoding="utf-8")
    local = store.ApplicationStore("https://api.example.test", root, store.ImageCache(root / ".cache"))
    local.architecture = "x86_64"
    synced = local.syncInstalledMetadata(CATALOG)
    merged = [
        {
            "id": app["id"], "listed": app["catalog_available"], "installed": app["installed_version"] if app["installed"] else None, "supported": app["architecture_supported"], "update": app["update_available"],
            "action": (app["installed_open_action"] or {}).get("target"), "presets": [p["title"] for p in app["presets"]], "installed_presets": [p["title"] for p in app["installed_presets"]],
        }
        for app in local.mergeInstalled(CATALOG)
    ]
    manifest = json.loads((root / "five" / store.MANIFEST_NAME).read_text(encoding="utf-8"))
    local.shutdown()
    return {"catalog": CATALOG, "installed": INSTALLED, "synced": synced, "merged": merged, "manifest": manifest}


with tempfile.TemporaryDirectory() as folder:
    cache = store.ImageCache(Path(folder) / "cache")
    program = Path(folder) / "Program"
    program.mkdir()
    answer = {
        "versions": versions(),
        "folders": {f: attempt(store._safeInstallDir, f) == f for f in FOLDERS},
        "entries": {e: attempt(store._safeZipName, e) for e in ENTRIES},
        "programs": {p: attempt(store._programTargetParts, p) for p in PROGRAMS},
        "addresses": {a: attempt(store._httpsUrl, a) for a in ADDRESSES},
        "images": {i: cache.pathFor(store._httpsUrl(i)).name for i in IMAGES},
        "live": [{"action": a, "live": AppStorePage._catalogExternalAction({"action": a}) is not None} for a in ACTIONS],
        "pins": {"raw": PINS, "cards": normalizePinnedCards(PINS)},
        "apps": apps(program),
    }
Path(__file__).with_name("store.json").write_text(json.dumps(answer, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
print(len(answer["versions"]), "version groups")
