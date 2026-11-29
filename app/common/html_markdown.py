"""Turn rich text pasted from a web page or Word into Projection Markdown.

Only what reads well on a classroom screen survives: bold, italic, lists, tables and images.
Headings become a bold line, links keep only their text, and colours, fonts, sizes,
strikethrough and rules are dropped. A single newline is a line break in Projection
Markdown (docs/adr/0015), so lines are never wrapped.
"""

import re
import unicodedata
from collections.abc import Callable

from PySide6.QtGui import QTextBlock, QTextDocument, QTextFormat, QTextListFormat, QTextTable

_OBJECT_REPLACEMENT = "￼"  # 图片在纯文本里的占位字符
_ESCAPE_RE = re.compile(r"([\\`*_\[\]])")
# Word 的项目符号不是真列表：Symbol、Wingdings 字体里的一个字符加几个空格。
_FAKE_BULLET_RE = re.compile(r"^[·•●○◦▪■□◆◇Øø§➢►▶✓✔]\s+")
_FAKE_NUMBER_RE = re.compile(r"^(\d{1,3})[.)、．]\s+")
_ORDERED_STYLES = {
    QTextListFormat.Style.ListDecimal,
    QTextListFormat.Style.ListLowerAlpha,
    QTextListFormat.Style.ListUpperAlpha,
    QTextListFormat.Style.ListLowerRoman,
    QTextListFormat.Style.ListUpperRoman,
}

ImageDestination = Callable[[str], str | None]


def htmlToMarkdown(html: str, imageDestination: ImageDestination) -> str | None:
    """The HTML as Markdown, or None when it carries nothing plain text lacks.

    ``imageDestination`` maps an ``<img src>`` to what goes in ``![](…)``, or None to drop it.
    The editor's own copies, code editors and chat apps put HTML on the clipboard too; with
    no formatting in it, converting would only escape the Markdown the text already holds.
    """
    document = QTextDocument()
    document.setHtml(html)
    writer = _Writer(imageDestination)
    markdown = writer.write(document)
    return markdown if writer.rich else None


def imageMarkdown(destination: str) -> str:
    if re.search(r"[\s()<>]", destination):
        destination = f"<{destination}>"
    return f"![]({destination})"


class _Writer:
    def __init__(self, imageDestination: ImageDestination):
        self._imageDestination = imageDestination
        self._parts = []
        self._previousKind = None
        self._listRun = []
        self._paragraphBreak = False
        self.rich = False

    def write(self, document: QTextDocument) -> str:
        iterator = document.rootFrame().begin()
        while not iterator.atEnd():
            frame = iterator.currentFrame()
            if isinstance(frame, QTextTable):
                self._table(frame)
            elif frame is None:
                self._block(iterator.currentBlock())
            iterator += 1
        return "".join(self._parts).strip("\n")

    def _block(self, block: QTextBlock) -> None:
        if block.blockFormat().hasProperty(QTextFormat.Property.BlockTrailingHorizontalRulerWidth):
            self._paragraphBreak = self._previousKind is not None
            return
        textList = block.textList()
        if textList is not None:
            listFormat = textList.format()
            marker = (
                f"{textList.itemNumber(block) + 1}."
                if listFormat.style() in _ORDERED_STYLES
                else "-"
            )
            text = " ".join(line for line in self._lines(block) if line)
            self._appendListItem(textList, listFormat.indent(), marker, text)
            return
        lines = self._lines(block, bold=block.blockFormat().headingLevel() > 0)
        if not any(lines):
            # Word 和网页里的空段落是段与段之间的空行。
            self._paragraphBreak = self._previousKind is not None
            return
        first = lines[0]
        if bullet := _FAKE_BULLET_RE.match(first):
            self._appendListItem("bullet", 1, "-", " ".join([first[bullet.end():], *lines[1:]]))
        elif number := _FAKE_NUMBER_RE.match(first):
            text = " ".join([first[number.end():], *lines[1:]])
            self._appendListItem("number", 1, f"{number.group(1)}.", text)
        else:
            self._append("text", "\n".join(lines))

    def _lines(
        self, block: QTextBlock, bold: bool = False, plain: bool = False
    ) -> list[str]:
        """The block as Markdown lines: text runs, with each image on a line of its own."""
        lines, runs = [], []

        def flush():
            text = _inline(runs).strip()
            runs.clear()
            lines.extend(line.strip() for line in text.split("\n") if line.strip())

        fragments = block.begin()
        while not fragments.atEnd():
            fragment = fragments.fragment()
            fragments += 1
            if not fragment.isValid():
                continue
            charFormat = fragment.charFormat()
            if charFormat.isImageFormat():
                destination = self._imageDestination(charFormat.toImageFormat().name())
                flush()
                if destination:
                    lines.append(imageMarkdown(destination))
                    self.rich = True
                continue
            text = (
                fragment.text()
                .replace(_OBJECT_REPLACEMENT, "")
                .replace(" ", "\n")
                .replace("\xa0", " ")
            )
            style = (False, False) if plain else (
                bold or charFormat.fontWeight() >= 600,
                charFormat.fontItalic(),
            )
            if any(style) and text.strip():
                self.rich = True
            runs.append((text, style))
        flush()
        return lines

    def _table(self, table: QTextTable) -> None:
        rows, images = [], []
        for row in range(table.rows()):
            cells = []
            for column in range(table.columns()):
                cell = table.cellAt(row, column)
                if cell.row() != row or cell.column() != column:
                    cells.append("")  # 合并单元格只在左上角写一次
                    continue
                parts = []
                block = cell.firstCursorPosition().block()
                while block.isValid() and block.position() <= cell.lastCursorPosition().position():
                    # 表头本来就加粗显示，<th> 的粗体不再写成 **。
                    for line in self._lines(block, plain=row == 0):
                        # 表格里的图只显示说明文字，挪到表格后面。
                        (images if line.startswith("![") else parts).append(line)
                    block = block.next()
                cells.append(" ".join(parts).replace("|", "\\|"))
            rows.append(f"| {' | '.join(cells)} |")
        if rows:
            separator = f"| {' | '.join('---' for _ in range(table.columns()))} |"
            self.rich = True
            self._append("table", "\n".join([rows[0], separator, *rows[1:]]))
        if images:
            self._append("text", "\n".join(images))

    def _appendListItem(self, key, indent: int, marker: str, text: str) -> None:
        self.rich = True
        previousIndent = self._listRun[-1][1] if self._listRun else 0
        continuing = (
            self._previousKind == "list"
            and not self._paragraphBreak
            and (any(key == seen for seen, _ in self._listRun) or indent > previousIndent)
        )
        if not continuing:
            self._listRun = []
        self._listRun.append((key, indent))
        line = f"{'    ' * max(0, indent - 1)}{marker} {text}"
        self._parts.append(("\n" if continuing else self._separator("list")) + line)
        self._previousKind = "list"
        self._paragraphBreak = False

    def _append(self, kind: str, text: str) -> None:
        if not text:
            return
        self._parts.append(self._separator(kind) + text)
        self._previousKind = kind
        self._listRun = []
        self._paragraphBreak = False

    def _separator(self, kind: str) -> str:
        if self._previousKind is None:
            return ""
        # 相邻的文字段只隔一个换行（就是换行），列表和表格前后要空一行，
        # 否则紧跟在列表后的文字会被并进最后一项。
        if self._paragraphBreak or kind != "text" or self._previousKind != "text":
            return "\n\n"
        return "\n"


def _inline(runs: list[tuple[str, tuple[bool, bool]]]) -> str:
    merged = []
    for text, style in runs:
        if merged and merged[-1][1] == style:
            merged[-1] = (merged[-1][0] + text, style)
        else:
            merged.append((text, style))
    return "".join(
        _styled(
            text,
            style,
            merged[index - 1][0][-1:] if index else "",
            merged[index + 1][0][:1] if index + 1 < len(merged) else "",
        )
        for index, (text, style) in enumerate(merged)
    )


def _isPunctuation(char: str) -> bool:
    return unicodedata.category(char).startswith(("P", "S"))


def _styled(text: str, style: tuple[bool, bool], before: str, after: str) -> str:
    bold, italic = style
    escaped = _ESCAPE_RE.sub(r"\\\1", text)
    core = escaped.strip()
    if not core or not (bold or italic):
        return escaped
    leading = escaped[: len(escaped) - len(escaped.lstrip())]
    trailing = escaped[len(escaped.rstrip()):]
    # CommonMark 只在强调符号外侧是空白或标点时才认「**注意：**明天」这种贴着标点的边界，
    # 中文里常不是；把边上的标点挪到符号外面，否则屏幕上露出星号。
    if not trailing and after and not after.isspace() and not _isPunctuation(after):
        while core and _isPunctuation(core[-1]):
            trailing = core[-1] + trailing
            core = core[:-1]
    if not leading and before and not before.isspace() and not _isPunctuation(before):
        while core and _isPunctuation(core[0]):
            leading += core[0]
            core = core[1:]
    if not core:
        return escaped
    marker = ("**" if bold else "") + ("*" if italic else "")
    return f"{leading}{marker}{core}{marker[::-1]}{trailing}"
