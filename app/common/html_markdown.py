"""Turn rich text pasted from a web page or Word into Projection Markdown.

Only what reads well on a classroom screen survives: bold, italic, strikethrough, lists,
tables and images. Headings become a bold line, links keep only their text, and colours,
fonts and sizes are dropped. A single newline is a line break in Projection Markdown
(docs/adr/0015), so lines are never wrapped.
"""

import re
from collections.abc import Callable

from PySide6.QtGui import QTextBlock, QTextDocument, QTextFormat, QTextListFormat, QTextTable

_OBJECT_REPLACEMENT = "\ufffc"  # 图片在纯文本里的占位字符
_ESCAPE_RE = re.compile(r"([\\`*_\[\]])")
_ORDERED_STYLES = {
    QTextListFormat.Style.ListDecimal,
    QTextListFormat.Style.ListLowerAlpha,
    QTextListFormat.Style.ListUpperAlpha,
    QTextListFormat.Style.ListLowerRoman,
    QTextListFormat.Style.ListUpperRoman,
}

ImageDestination = Callable[[str], str | None]


def htmlToMarkdown(html: str, imageDestination: ImageDestination) -> str:
    """``imageDestination`` maps an ``<img src>`` to what goes in ``![](…)``, or None to drop it."""
    document = QTextDocument()
    document.setHtml(html)
    return _Writer(imageDestination).write(document)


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

    def write(self, document: QTextDocument) -> str:
        iterator = document.rootFrame().begin()
        while not iterator.atEnd():
            frame = iterator.currentFrame()
            if isinstance(frame, QTextTable):
                self._append("table", self._table(frame))
            elif frame is None:
                self._block(iterator.currentBlock())
            iterator += 1
        return "".join(self._parts).strip("\n")

    def _block(self, block: QTextBlock) -> None:
        if block.blockFormat().hasProperty(QTextFormat.Property.BlockTrailingHorizontalRulerWidth):
            self._append("rule", "---")
            return
        textList = block.textList()
        if textList is not None:
            listFormat = textList.format()
            marker = (
                f"{textList.itemNumber(block) + 1}."
                if listFormat.style() in _ORDERED_STYLES
                else "-"
            )
            indent = "    " * max(0, listFormat.indent() - 1)
            text = " ".join(line for line in self._lines(block) if line)
            self._appendListItem(textList, listFormat.indent(), f"{indent}{marker} {text}")
            return
        lines = self._lines(block, bold=block.blockFormat().headingLevel() > 0)
        if not any(lines):
            # Word 和网页里的空段落是段与段之间的空行。
            self._paragraphBreak = self._previousKind is not None
            return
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
                continue
            text = fragment.text().replace(_OBJECT_REPLACEMENT, "").replace("\u2028", "\n").replace("\xa0", " ")
            style = (False, False, False) if plain else (
                bold or charFormat.fontWeight() >= 600,
                charFormat.fontItalic(),
                charFormat.fontStrikeOut(),
            )
            runs.append((text, style))
        flush()
        return lines

    def _table(self, table: QTextTable) -> str:
        rows = []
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
                    parts.extend(self._lines(block, plain=row == 0))
                    block = block.next()
                cells.append(" ".join(parts).replace("|", "\\|"))
            rows.append(f"| {' | '.join(cells)} |")
        if not rows:
            return ""
        separator = f"| {' | '.join('---' for _ in range(table.columns()))} |"
        return "\n".join([rows[0], separator, *rows[1:]])

    def _appendListItem(self, textList, indent: int, line: str) -> None:
        previousIndent = self._listRun[-1][1] if self._listRun else 0
        continuing = (
            self._previousKind == "list"
            and not self._paragraphBreak
            and (
                any(textList == seen for seen, _ in self._listRun)
                or indent > previousIndent
            )
        )
        if not continuing:
            self._listRun = []
        self._listRun.append((textList, indent))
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
        # 相邻的文字段只隔一个换行（就是换行），列表、表格和分割线前后要空一行，
        # 否则紧跟在列表后的文字会被并进最后一项。
        if self._paragraphBreak or kind != "text" or self._previousKind != "text":
            return "\n\n"
        return "\n"


def _inline(runs: list[tuple[str, tuple[bool, bool, bool]]]) -> str:
    merged = []
    for text, style in runs:
        if merged and merged[-1][1] == style:
            merged[-1] = (merged[-1][0] + text, style)
        else:
            merged.append((text, style))
    return "".join(_styled(text, style) for text, style in merged)


def _styled(text: str, style: tuple[bool, bool, bool]) -> str:
    bold, italic, strike = style
    escaped = _ESCAPE_RE.sub(r"\\\1", text)
    core = escaped.strip()
    if not core or not (bold or italic or strike):
        return escaped
    marker = ("**" if bold else "") + ("*" if italic else "")
    wrapped = f"{marker}{core}{marker[::-1]}"
    if strike:
        wrapped = f"~~{wrapped}~~"
    # 强调符号里侧不能是空格，空格挪到外面。
    leading = escaped[: len(escaped) - len(escaped.lstrip())]
    trailing = escaped[len(escaped.rstrip()):]
    return f"{leading}{wrapped}{trailing}"
