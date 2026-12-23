"""把 Pro 5 的图标做成一个字体，主页卡片存的是图标名，名字和样子都不能变。

在仓库根目录运行：QT_QPA_PLATFORM=offscreen uv run --with fonttools python windows/tools/make_icons.py
每个图标占满一格 2048 × 2048 的字身，按顺序从 U+E000 排起；名字的顺序写进 IconLibrary.cs。
"""

import re
from pathlib import Path

from fontTools.fontBuilder import FontBuilder
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.svgLib.path import SVGPath
from PySide6.QtCore import QFile, QIODevice
from qfluentwidgets import FluentIcon, Theme

ROOT = Path(__file__).resolve().parents[2]
APP, CORE = ROOT / "windows/src/DJCat.App", ROOT / "windows/src/DJCat.Core"
EM = 2048


def fluentIcon(icon) -> bytes:
    file = QFile(icon.path(Theme.LIGHT))
    file.open(QIODevice.OpenModeFlag.ReadOnly)
    return bytes(file.readAll())


def asMatrix(match) -> bytes:
    """fontTools 只认 matrix(…)；这些图标只用到平移和缩放，旋转都是 0。"""
    move, zoom = [0.0, 0.0], [1.0, 1.0]
    for name, values in re.findall(r"(\w+)\(([^)]*)\)", match[1].decode()):
        numbers = [float(n) for n in values.split(",")]
        if name == "translate":
            move = [m + z * n for m, z, n in zip(move, zoom, numbers, strict=True)]
        elif name == "scale":
            zoom = [z * n for z, n in zip(zoom, numbers, strict=True)]
        elif name != "rotate" or numbers[0]:
            raise ValueError(match[0])
    return f'transform="matrix({zoom[0]} 0 0 {zoom[1]} {move[0]} {move[1]})"'.encode()


def glyph(svg: bytes):
    svg = re.sub(rb'transform="([^"]*)"', asMatrix, svg)
    head = re.search(rb"<svg[^>]*>", svg)[0].decode()
    box = re.search(r'viewBox="([^"]+)"', head)
    size = re.search(r'width="([\d.]+)', head)
    x, y, w, h = map(float, box[1].split()) if box else (0, 0, float(size[1]), float(size[1]))
    scale = EM / max(w, h)
    pen = TTGlyphPen(None)
    # SVG 的 y 向下，字体的 y 向上；长边占满，短边居中。
    place = (scale, 0, 0, -scale, (EM - w * scale) / 2 - x * scale, EM - (EM - h * scale) / 2 + y * scale)
    SVGPath.fromstring(svg).draw(TransformPen(Cu2QuPen(pen, 1, reverse_direction=True), place))
    return pen.glyph()


sources = {name: fluentIcon(icon) for name, icon in FluentIcon.__members__.items()}
# Pro 5 自己加的，QFluentWidgets 里没有。
sources["SHIFTS"] = (ROOT / "app/assets/icons/Shifts_black.svg").read_bytes()

glyphs = {".notdef": TTGlyphPen(None).glyph(), **{name: glyph(svg) for name, svg in sources.items()}}
builder = FontBuilder(EM, isTTF=True)
builder.setupGlyphOrder(list(glyphs))
builder.setupCharacterMap({0xE000 + i: name for i, name in enumerate(sources)})
builder.setupGlyf(glyphs)
builder.setupHorizontalMetrics({name: (EM, builder.font["glyf"][name].xMin if builder.font["glyf"][name].numberOfContours else 0) for name in glyphs})
builder.setupHorizontalHeader(ascent=EM, descent=0)
builder.setupNameTable({"familyName": "DJCat Icons", "styleName": "Regular"})
builder.setupOS2(sTypoAscender=EM, sTypoDescender=0, sTypoLineGap=0, usWinAscent=EM, usWinDescent=0)
builder.setupPost()
builder.font["head"].modified = builder.font["head"].created = 0
builder.save(APP / "Assets/icons.ttf")

rows = [", ".join(f'"{name}"' for name in list(sources)[i : i + 8]) for i in range(0, len(sources), 8)]
(CORE / "Home").mkdir(exist_ok=True)
(CORE / "Home/IconLibrary.cs").write_text(
    "namespace DJCat.Core.Home;\n\n"
    "/// <summary>图标库里的图标。由 <c>tools/make_icons.py</c> 生成，不要手改；图形在 <c>Assets/icons.ttf</c>。</summary>\n"
    "public static class IconLibrary\n{\n"
    '    public const string Fallback = "APPLICATION";\n\n'
    "    /// <summary>按 U+E000 起的顺序。</summary>\n"
    "    public static readonly string[] Names =\n    [\n        " + ",\n        ".join(rows) + ",\n    ];\n\n"
    "    public static bool Contains(string name) => Array.IndexOf(Names, name) >= 0;\n\n"
    "    /// <summary>这个图标在字体里的字符；没有这个名字时是“应用”。</summary>\n"
    "    public static string Glyph(string name) => ((char)(0xE000 + (Array.IndexOf(Names, name) is >= 0 and var i ? i : Array.IndexOf(Names, Fallback)))).ToString();\n"
    "}\n",
    encoding="utf-8",
)
