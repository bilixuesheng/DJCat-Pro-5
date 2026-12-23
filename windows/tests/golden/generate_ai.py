"""用 Pro 5 自己的代码生成 Image Marker 的标准答案：uv run --frozen python windows/tests/golden/generate_ai.py

每一条是一篇正文、发给服务端的样子、每张图的标记和地址，以及几种 AI 回答换回图片以后的结果。
"""

import json
import os
import sys
from pathlib import Path
from urllib.parse import unquote

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from PySide6.QtWidgets import QApplication  # noqa: E402

from app.common.ai_markdown import _imageSource, protectImages, restoreImages  # noqa: E402

TEXTS = [
    "没有图片", "", "![](粘贴图片/a.png)", "语文\n![](粘贴图片/a.png)\n数学\n![题目](https://a.test/b.jpg)\n", "![](<C:/作业 图/一 二.png>)", "![](https://a.test/a(1).png)", "![说明 [不行]](https://a.test/a.png)", "![](a.png \"标题\")",
    "老师写了【图1】\n![](a.png)", "【图1】〔图1〕\n![](a.png)", "【图1】〔图1〕〖图1〗\n![](a.png)", "【图1】〔图1〕〖图1〗【图片1】\n![](a.png)", "【图3】\n![](a.png)\n![](b.png)", "![](a.png)![](a.png)", "![没写完](a.png", "[不是图](a.png)", "`![](a.png)`", "\\![](a.png)", "![](file:///C:/a/b.png)", "![](\"C:\\图 片\\a.png\")",
    "\n".join(f"![](第{n}张.png)" for n in range(1, 13)),
]

# {1} 是第一张图的标记。
REPLIES = [
    "{1}", "没写标记", "前\n{1}\n后\n{2}", "{2}\n{1}", "**{1}**", "***{1}*** ~~{2}~~ _{1}_", "*{1}* 又一次 {1}", "__{1}__", "**{1}*", "**看图 {1}**", "{1}{1}{1}", "- {2}\n- {1}",
]


def answer(text):
    protected, images = protectImages(text)
    markers = [images.marker.format(index) for index in range(1, len(images.images) + 1)]
    replies = []
    for reply in REPLIES:
        for index in range(1, 3):
            reply = reply.replace("{%d}" % index, images.marker.format(index))
        replies.append({"reply": reply, "text": restoreImages(reply, images)})
    return {
        "text": text,
        "protected": protected,
        "images": [{"marker": marker, "source": unquote(_imageSource(image))} for marker, image in zip(markers, images.images)],
        "replies": replies,
    }


QApplication([])
(Path(__file__).parent / "ai.json").write_text(json.dumps({"texts": [answer(text) for text in TEXTS]}, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
