"""用 Pro 5 自己的代码生成 Markdown 的标准答案：uv run --frozen python windows/tests/golden/generate_markdown.py

`documents` 是每段正文被 Pro 5 画成了哪些控件：文字写成一段一段的 {t: 字, s: 样式, a: 链接}，样式里 b 粗 i 斜 s 删除线 c 代码。
图片和链接的地址去掉了 % 编码，代码去掉了最后一个换行：Pro 6 不留这些，显示出来没有差别。
`sources` 是图片地址算哪一种。Pro 6 有意不同的写法不放在这里，在 MarkdownTests 里另外检查。
"""

import json
import os
import sys
from html.parser import HTMLParser
from pathlib import Path
from unittest.mock import patch
from urllib.parse import unquote

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

import emoji  # noqa: E402
from PySide6.QtCore import Qt  # noqa: E402
from PySide6.QtWidgets import QApplication, QCheckBox, QFrame, QLabel  # noqa: E402

from pyqt_github_markdown.blocks import BlockQuote, CodeBlock, ImagePlaceholder, ListBlock, TableBlock, image_block  # noqa: E402
from pyqt_github_markdown.markdown_service import markdownService  # noqa: E402
from pyqt_github_markdown.renderer import markdownRenderer  # noqa: E402
from pyqt_github_markdown.theme import LIGHT  # noqa: E402

DOCUMENTS = [
    # 课堂上的写法
    "**【数学】**\n- \n---\n**⚠️请值日人员到卫生区打扫⚠️**",
    "**【语文】**\n- \n\n**【英语】**\n- \n\n**【物理】**\n- ",
    "**【数学】**\n1. 卷子 1～3 题\n2. 预习\n   - 课本 P20\n   - 笔记\n3. 订正",
    "第一行\n第二行", "第一行  \n第二行\\\n第三行", "  前面有空格\n\n\n\n后面隔了很多行",
    "**注意：**明天", "**注意：** 明天", "*斜体*和**粗体**和***都有***和~~删掉~~和~一个波浪线~", "__粗__ _斜_ snake_case_name", "2*3*4=24", "**没写完",
    "# 一级\n## 二级\n### 三级\n#### 四级\n##### 五级\n###### 六级\n####### 七级", "标题\n===\n小标题\n---", "#没有空格", "# 带 **粗** 和 `代码` 的 #",
    # 引用和 Alert
    "> [!WARNING]\n> 第一行\n> 第二行", "> [!WARNING]\n> 第一行\n\n> 第二行\n\n> 第三行\n\n> [!NOTE]\n> 另一块\n\n> 接着另一块",
    "> 甲\n\n> 乙\n\n正文\n\n> 丙", "> [!TIP]", "> [!IMPORTANT] 同一行的字", "> [!note]\n> 小写", "> [!CAUTION]\n>\n> 隔一行\n>\n> - 列表", "> [!TIP]\n> 看图\n> ![](https://127.0.0.1/a.png)",
    "> 外\n> > 内\n> > 内2\n>\n> 外2", "> 懒惰\n续行", ">没有空格", "> - a\n> - b\n>\n> 1. c", "> **[!NOTE]**\n> 不是", "> [!TIP]\n\n> 正文",
    # 列表
    "- [x] 完成\n- [ ] 待办\n- [X] 也完成\n- [y] 不是\n- 普通", "1. 一\n2. 二\n5. 五", "3. 三\n4. 四", "1) 一\n2) 二", "- 甲\n\n- 乙\n\n  乙的第二段\n- 丙", "* 甲\n+ 乙\n- 丙",
    "- 甲\n  - 乙\n    - 丙\n      1. 丁", "- 甲\n 继续", "-没有空格", "1.没有空格", "文字\n- 接着列表\n1. 接着数字", "文字\n2. 不从 1 开始", "- 甲\n\n\n- 乙", "- [ ] **粗**待办\n- [x]没空格", "10. 十\n11. 十一",
    "- 甲\n\n      代码", "1. 甲\n\n   ```\n   代码\n   ```\n2. 乙", "- # 标题在列表里\n- > 引用在列表里", "1. 一\n- 二\n1. 三",
    # 表格
    "| A | B |\n|---|---|\n| 1 | 2 |", "| 科目 | 作业 |\n|:--|:-:|\n| 语文 | **背诵**<br>默写 |\n| 数学 | `P20` |", "A | B\n--|--:\n1 | 2\n3 | 4", "| A | B |\n|---|---|\n| 1 |\n| 1 | 2 | 3 |",
    "作业：\n| A | B |\n|---|---|\n| 1 | 2 |", "| A | B |\n|---|---|", "| A |\n|---|\n| 1 |", "| 空 | |\n|---|---|\n| | \\| |\n\n之后", "- 列表\n\n  | A | B |\n  |---|---|\n  | 1 | 2 |", "> | A | B |\n> |---|---|\n> | 1 | 2 |",
    "没有表头\n|---|---|", "| a | b |\n\n| c | d |", "| 链接 | 图 |\n|--|--|\n| [百度](https://baidu.com) | ![图](a.png) |", "a | b", "> 作业：\n> | A | B |\n> |---|---|\n> | 1 | 2 |", "- 作业：\n  | A | B |\n  |---|---|\n  | 1 | 2 |", "```\n作业：\n| A | B |\n|---|---|\n```", "| A | B |\n|---|---|\n| 1 | 2 |\n|---|---|", "| `a\\|b` | c |\n|---|---|\n| 1 | 2 |",
    # 代码
    "```python\nprint(1)\n```", "```\n没有语言\n  缩进\n```\n后面", "~~~js title=a\nlet a = 1\n~~~", "    缩进的代码\n    第二行\n\n后面", "```\n没有收尾", "行内 `代码 ` 和 ``带 ` 的``", "文字\n```\n接着代码\n```", "`` ` ``",
    # 链接
    "[链接](https://example.com)", "[带标题](https://example.com \"标题\")", "<https://example.com>", "看 https://example.com/a?b=c&d=1 这里", "https://example.com，请看", "https://example.com/课件 在这", "www.example.com", "访问 example.com 看看",
    "(https://example.com/a_(b))", "[引用][1]\n\n[1]: https://example.com", "[没有]", "[空]()", "[粗**的**](http://a.com)", "a@b.com", "http://192.168.1.1/a", "3.5 和 a.b 和 第1.2节", "https://example.com/a.", "\"https://example.com\"", "**https://example.com**",
    # 图片
    "作业见 ![图](https://127.0.0.1/a.png) 第二页", "![](粘贴图片/20260101-1.png)", "![](<D:\\资料\\作业 1.png>)", "![](D:\\资料\\作业 1.png)", "![图]( \"C:\\Users\\a b\\图.JPG\" )", "![](file:///C:/a b/c.png)", "![](D:\\(1)班\\a.png)", "`![](D:\\a b.png)`", "```\n![](D:\\a b.png)\n```",
    "上面\n![](a.png)\n下面", "![](a.png)![](b.png)", "**![图](a.png)**", "[![图](a.png)](https://a.com)", "- ![](a.png)\n- 字", "# ![图](a.png)", "\n\n".join(f"![第{i}张](a{i}.png)" for i in range(10)), "![没有地址]()", "![换行](a.png \"标题\")",
    # HTML、转义、实体和表情
    "<script>alert(1)</script>", "字<b>粗</b>字", "<div>\n一块\n</div>\n\n后面", "a &amp; b &lt; c &copy; &nbsp;d", "\\*不是斜体\\* \\# \\\\", "1\\. 不是列表", ":smile: :+1: :不是: :warning:", "`:smile:`", "时间 8:30:00", "a\tb", "\t缩进", "***", "* * *", "- - -", "___", "--", "",
    "“引号”**“粗引号”**后面", "字**（粗）**字", "“**粗**”", "**粗**，后面", "a\u00a0b", "行尾空格   \n下一行", "\r\n甲\r\n乙\r\n",
]
SOURCES = [
    ":/a.png", "https://example.com/a.png", "HTTP://example.com/a.png", "http://localhost/a.png", "http://a.local/a.png", "http://127.0.0.1/a.png", "http://10.0.0.1/a.png", "http://8.8.8.8/a.png", "http://[::1]/a.png", "http://[2001:4860:4860::8888]/a.png", "https:///a.png",
    "D:%5C%E8%B5%84%E6%96%99%5C1.png", "D:/a%20b.png", '"D:/a.png"', "C:a.png", "file:///C:/a%20b.png", "file:///C:%5Ca.png", "file://localhost/C:/a.png", "file://server/share/a.png", "file:////server/share/a.png", "\\\\server\\share\\a.png", "%5C%5Cserver%5Ca.png", "//server/a.png", "/\\server/a.png", "\\/server/a.png",
    "%E7%B2%98%E8%B4%B4%E5%9B%BE%E7%89%87/1.png", "a.png", "../a.png", "/a.png", "\\a.png", "", "ftp://a.com/a.png", "data:image/png;base64,AAAA", "a:b.png", "javascript:alert(1)", " a.png ",
]


class Runs(HTMLParser):
    """把 QLabel 的富文本拆成一段一段的字。"""

    def __init__(self, text):
        super().__init__(convert_charrefs=True)
        self.runs, self.styles, self.links = [], [], []
        self.feed(text)
        self.close()

    def handle_starttag(self, tag, attrs):
        if tag == "br":
            self.handle_data("\n")
        elif tag == "a":
            self.links.append(unquote(dict(attrs)["href"]))
        else:
            self.styles.append({"b": "b", "i": "i", "s": "s", "code": "c"}[tag])

    def handle_endtag(self, tag):
        self.links.pop() if tag == "a" else self.styles.pop()

    def handle_data(self, data):
        run = {"t": data}
        if self.styles:
            run["s"] = "".join(sorted(set(self.styles)))
        if self.links:
            run["a"] = self.links[-1]
        if self.runs and {**self.runs[-1], "t": ""} == {**run, "t": ""}:
            self.runs[-1]["t"] += data
        else:
            self.runs.append(run)


def runs(text):
    return Runs(text).runs


def describe(widget):
    if isinstance(widget, BlockQuote):
        return {"quote": widget._kind, "blocks": [describe(w) for w in widget._children]}
    if isinstance(widget, CodeBlock):
        return {"code": widget._code.removesuffix("\n"), "language": widget._lang}
    if isinstance(widget, ImagePlaceholder):
        return {"image": unquote(widget._src), "alt": widget._alt}
    if isinstance(widget, ListBlock):
        return {"list": [{"mark": item._marker.isChecked() if isinstance(item._marker, QCheckBox) else item._marker.text(), "blocks": [describe(w) for w in item._children]} for item in widget._items]}
    if isinstance(widget, TableBlock):
        names = {Qt.AlignLeft: "left", Qt.AlignHCenter: "center", Qt.AlignRight: "right"}
        return {"table": [[runs(c) for c in row] for row in [widget._headers, *widget._rows]], "aligns": [names[a] for a in widget._aligns]}
    if isinstance(widget, QLabel):
        name = widget.objectName()
        return {"text": runs(widget.text()), **({"heading": int(name[1])} if name != "paragraph" else {})}
    assert isinstance(widget, QFrame) and widget.objectName() == "hr"
    return {"rule": True}


def document(text):
    # 只看认成了什么，不去读图、不联网。
    with patch.object(ImagePlaceholder, "_loadRemote"), patch.object(ImagePlaceholder, "_loadLocal"):
        return [describe(w) for w in markdownRenderer.buildDocument(markdownService.toTree(text), LIGHT)]


def source(src):
    with patch.object(image_block.sys, "platform", "win32"):
        kind, value = image_block.resolveImageSource(src, "ROOT")
    return {"source": src, "kind": kind, "value": value}


app = QApplication([])
answer = {"documents": [{"markdown": t, "blocks": document(t)} for t in DOCUMENTS], "sources": [source(s) for s in SOURCES]}
Path(__file__).with_name("markdown.json").write_text(json.dumps(answer, ensure_ascii=False, separators=(",", ":")).replace('{"markdown"', '\n{"markdown"').replace('{"source"', '\n{"source"') + "\n", encoding="utf-8")

# 表情短代码的对照表，程序里带着它。
names = {}
for character, data in emoji.EMOJI_DATA.items():
    for name in [data["en"], *data.get("alias", [])]:
        if emoji.emojize(name, language="alias") == character:
            names[name.strip(":")] = character
target = ROOT / "windows/src/DJCat.Core/Markdown/emoji.txt"
target.parent.mkdir(exist_ok=True)
target.write_text("".join(f"{name}\t{character}\n" for name, character in sorted(names.items())), encoding="utf-8")
print(len(answer["documents"]), "documents,", len(names), "emoji names")
