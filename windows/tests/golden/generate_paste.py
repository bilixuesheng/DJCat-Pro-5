"""用 Pro 5 自己的代码生成粘贴图文的标准答案：uv run --frozen python windows/tests/golden/generate_paste.py

每一条是剪贴板里的 HTML 和它转成的 Markdown；null 表示里面没有格式，照纯文字贴。
图片地址只留 https 的和本机盘符的，别的丢掉。Pro 6 有意不同的写法不放在这里，在 RichTextTests 里另外检查。
"""

import json
import os
import sys
from pathlib import Path

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from PySide6.QtWidgets import QApplication  # noqa: E402

from app.common.html_markdown import htmlToMarkdown  # noqa: E402

WORD_LIST = (
    "<p class=MsoListParagraph style='margin-left:18.0pt;text-indent:-18.0pt;mso-list:l0 level1 lfo1'><![if !supportLists]>"
    "<span lang=EN-US style='font-family:Wingdings'><span style='mso-list:Ignore'>{0}<span style='font:7.0pt \"Times New Roman\"'>&nbsp;&nbsp;&nbsp; </span></span></span><![endif]>"
    "<span style='font-family:宋体'>{1}</span></p>"
)

DOCUMENTS = [
    # 段落和换行
    "<p>一段</p><p>两段</p>", "<p><b>一</b></p>\n\n<p>二</p>\n", "<div><b>甲</b></div><div>乙</div><div><br></div><div>丙</div>", "<b>一行</b><br>二行<br><br>三行", "<p><b>甲</b></p><p>&nbsp;</p><p>乙</p>", "<p><b>甲</b></p><p><br></p><p>乙</p>", "<p><b>甲</b></p><p></p><p>乙</p>", "<p><b>甲</b></p><div><div></div></div><p>乙</p>", "<div><b>甲</b><p>乙</p>丙</div>",
    "<b>甲</b>  \n  乙\t丙", "<p>  <b> 前后有空格 </b>  后面</p>", "<p>a <b>b</b> c</p>", "<p><b>a</b>&nbsp;&nbsp;b</p>", "<pre>第一行\n  <b>第二行</b>\n</pre>", "<blockquote><p><b>引用</b></p></blockquote><p>后面</p>", "<section><article><p><b>套</b></p></article></section>",
    # 样式
    "<p><strong>粗</strong><em>斜</em></p>", "<p><b><i>粗斜</i></b></p>", "<p><b>粗<i>粗斜</i></b></p>", "<span style='font-weight:700'>粗</span>", "<span style='font-weight: bold'>粗</span>", "<span style='font-weight:600'>六百</span>", "<span style='font-weight:500'>五百</span>", "<span style='font-style:italic'>斜</span>",
    "<b style='font-weight:normal'><p><span style='font-weight:400'>普通</span><span style='font-weight:700'>粗</span></p></b>", "<b><span style='font-weight:normal'>不粗</span>粗</b>", "<h1>大标题</h1><h3>小标题 <i>斜</i></h3><p>字</p>", "<h2><span style='font-weight:normal'>标题</span></h2>", "<p><u>下划线</u><s>删除</s><b>粗</b><sup>2</sup></p>", "<p><a href='https://a.test'><b>链接</b></a></p>", "<p><font color=red><b>红</b></font></p>", "<p><code>代码</code><b>粗</b></p>",
    # 强调符号贴着字和标点
    "<p><b>注意：</b>明天带校服</p>", "<p>请<b>（注意）</b>明天</p>", "<p>前<b>“引号”</b>后</p>", "<p><b>数学</b>：第 1 题</p>", "<p>第<b>一</b>题</p>", "<p><b>打扫🧹</b>完再走</p>", "<p><b>：</b>后</p>", "<p>a<b> b </b>c</p>", "<p><i>x</i><b>y</b></p>", "<p><b>跨<br>行</b></p>", "<p><b>粗</b> a*b_c [d] `e` \\f # g</p>",
    # 列表
    "<ul><li>一</li><li>二</li></ul>", "<ol><li>一</li><li>二</li></ol><p>后面</p>", "<p>前面</p><ul><li>一<ul><li>一点一<ol><li>深</li></ol></li></ul></li><li>二</li></ul>", "<ul><li><p>段落</p></li><li><p>第二</p></li></ul>", "<ul><li><b>粗</b>字</li></ul><ol><li>甲</li></ol>", "<ul>\n  <li>一</li>\n  <li>二</li>\n</ul>",
    "<ol type=a><li>甲</li><li>乙</li></ol>", "<ul><li>一<br>接着</li></ul>", "<ul><li>一</li></ul><ul><li>另一个</li></ul>", "<ul><li>图<img src='https://a.test/a.png'></li></ul>",
    "<ul><li><p>一</p><p>还是一</p></li><li>二</li></ul>", "<ul><li>一</li><ul><li>直接套着的</li></ul><li>二</li></ul>", "<ul><li></li><li>二</li></ul>", "<ul><li>一<ul><li>一点一</li></ul>一的后半</li></ul>", "<ol><li>一</li></ol><p>中间</p><ol><li>又从一开始</li></ol>", "<ul><li><h3>标题</h3>字</li></ul>",
    # Word 的假列表
    WORD_LIST.format("·", "第一项") + WORD_LIST.format("·", "第二项"), WORD_LIST.format("Ø", "箭头"), WORD_LIST.format("1.", "数字") + WORD_LIST.format("2.", "数字二"), WORD_LIST.format("1)", "括号"), "<p>1、第一题</p><p>2、第二题</p><p>后面</p>", "<p>3.5 不是列表 <b>粗</b></p>", "<p>·没有空格<b>粗</b></p>",
    "<p>标题</p><p>• 一</p><p>• 二</p><p>1. 甲</p><p>2. 乙</p>",
    # Word 整页
    "<html xmlns:o=\"urn:schemas-microsoft-com:office:office\"><head><meta charset=utf-8><title>标题不要</title><style><!--\n /* Font Definitions */\n @font-face {font-family:宋体;}\n p.MsoNormal {margin:0cm; font-size:10.5pt;}\n--></style></head><body lang=ZH-CN><!--StartFragment-->"
    "<p class=MsoNormal><b style='mso-bidi-font-weight:normal'><span style='font-family:宋体'>【语文】</span></b><span lang=EN-US><o:p></o:p></span></p><p class=MsoNormal><span lang=EN-US><o:p>&nbsp;</o:p></span></p>"
    "<p class=MsoNormal><span lang=EN-US><!--[if gte vml 1]><v:shape><v:imagedata src=\"file:///C:/a/clip_image001.png\"/></v:shape><![endif]--><![if !vml]><img width=100 height=50 src=\"file:///C:/a/clip_image002.png\"><![endif]></span></p><!--EndFragment--></body></html>",
    # 表格
    "<table><tr><th>科目</th><th>作业</th></tr><tr><td>语文</td><td><b>背诵</b></td></tr></table>", "<table><tbody><tr><td><p><b>甲</b></p></td><td><p>乙</p><p>丙</p></td></tr></tbody></table><p>后面</p>", "<p>前面</p><table><tr><td colspan=2>合并</td></tr><tr><td>一</td><td>二</td></tr></table>", "<table><tr><td rowspan=2>竖</td><td>一</td></tr><tr><td>二</td></tr></table>",
    "<table><thead><tr><th>A|B</th></tr></thead><tbody><tr><td>1|2</td></tr></tbody></table>", "<table><tr><th>题</th></tr><tr><td>看图<img src='https://a.test/x.png'></td></tr></table>", "<table><tr><td>一</td><td>二</td></tr><tr><td>缺一格</td></tr></table>", "<table><tr><td><ul><li>甲</li><li>乙</li></ul></td></tr></table>",
    "<table><tr><td>一<br>二</td><td></td></tr></table>",
    # Excel 用类名写粗体
    "<html><head><style><!--table {mso-displayed-decimal-separator:\"\\.\";}\n.xl65 {font-weight:700; mso-pattern:auto;}\n.xl66, .xl67\n\t{font-style:italic;}\n--></style></head><body><table><tr><td>科目</td><td>分数</td></tr><tr><td class=xl65>语文</td><td class=xl66>99</td></tr></table></body></html>",
    # 图片
    "<img src='https://a.test/a.png'>", "<p>看图 <img src='https://a.test/a.png'> 后文</p>", "<p><img src='https://a.test/x y.png'><img src='ftp://b/c.png'>文字</p>", "<img src='https://a.test/a(1).png'>", "<p>只有字<img src='ftp://b/c.png'></p>", "<div><img src='https://a.test/a.png'></div><div><img src='https://a.test/b.png'></div>", "<a href='https://a.test'><img src='https://a.test/a.png'></a>",
    # 没有格式
    "<p>纯文字</p>", "<div style='font-family:Consolas'><div><span style='color:#000'>**粗**</span></div><div>- 列表</div></div>", "<span>一</span>", "", "<meta charset='utf-8'><span>字</span>", "<p> </p>",
    # 看不见的
    "<p><b>字</b><script>alert(1)</script><style>b{}</style></p>", "<p><b>字</b></p><hr><p>后面</p>", "<p><b>&lt;标签&gt; &amp; “引号”</b></p>", "<title>题</title><p><b>字</b></p>",
]


def destination(source):
    return source if source.startswith(("https:", "file:///C:")) else None


QApplication([])
answers = [{"html": html, "markdown": htmlToMarkdown(html, destination)} for html in DOCUMENTS]
(Path(__file__).parent / "paste.json").write_text(json.dumps({"documents": answers}, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
