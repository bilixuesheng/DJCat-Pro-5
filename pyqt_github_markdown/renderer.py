import html
import re

from markdown_it.tree import SyntaxTreeNode
from PySide6.QtCore import Qt
from PySide6.QtWidgets import QCheckBox, QFrame, QLabel, QWidget

from pyqt_github_markdown.blocks import (
    BlockQuote,
    CodeBlock,
    ImagePlaceholder,
    ListBlock,
    ListItem,
    TableBlock,
)
from pyqt_github_markdown.icons import toAlertIcon
from pyqt_github_markdown.inline import inlineHtmlOf, inlineHtmlOfNodes
from pyqt_github_markdown.theme import Theme

_TASK_RE = re.compile(r"^\s*\[([ xX])\]\s+")
_ALERT_RE = re.compile(r"^\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]")
_ALERT_STRIP_RE = re.compile(
    r"^\s*\[!(?:NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*(?:<br>\s*)?"
)
_EDGE_BREAKS_RE = re.compile(r"^(?:\s|<br>)+|(?:\s|<br>)+$")
_MAX_DOCUMENT_IMAGES = 8


def _leadingText(node: SyntaxTreeNode) -> str:
    # First text run of a container's first paragraph — enough to spot task/alert markers.
    for child in node.children:
        if child.type == "paragraph" and child.children:
            for token in child.children[0].children:
                if token.type == "text":
                    return token.content
            return ""
    return ""


def _setupTextLabel(label: QLabel) -> None:
    label.setTextFormat(Qt.RichText)
    label.setWordWrap(True)
    label.setTextInteractionFlags(Qt.LinksAccessibleByMouse)


def _cellAlign(cell: SyntaxTreeNode) -> Qt.AlignmentFlag:
    style = cell.attrs.get("style", "")
    if "center" in style:
        return Qt.AlignHCenter
    if "right" in style:
        return Qt.AlignRight
    return Qt.AlignLeft


class MarkdownRenderer:
    def __init__(self):
        self._imageCount = 0
        self._imageRoot = None

    def buildDocument(
        self, tree: SyntaxTreeNode, theme: Theme, imageRoot=None
    ) -> list[QWidget]:
        self._imageCount = 0
        self._imageRoot = imageRoot
        try:
            return self._buildBlocks(tree.children, theme)
        finally:
            self._imageCount = 0
            self._imageRoot = None

    def _buildBlocks(self, nodes: list[SyntaxTreeNode], theme: Theme) -> list[QWidget]:
        widgets = []
        for group in self._groupQuotes(nodes):
            if isinstance(group, list):
                widgets.append(self.buildBlockQuote(group, theme))
            else:
                widgets.extend(self._buildBlock(group, theme))
        return widgets

    def _groupQuotes(self, nodes: list[SyntaxTreeNode]) -> list:
        # 空行会结束引用，而写 Alert 时每行之间常空一行，照原样渲染就断成一段段的灰色引用。
        # 只隔空行的引用并入上一个，遇到新的 [!KIND] 才另起一块，见 docs/adr/0015。
        groups = []
        for node in nodes:
            if node.type != "blockquote":
                groups.append(node)
            elif groups and isinstance(groups[-1], list) and not self.matchAlert(node):
                groups[-1].append(node)
            else:
                groups.append([node])
        return groups

    def _buildBlock(self, node: SyntaxTreeNode, theme: Theme) -> list[QWidget]:
        match node.type:
            case "heading":
                return [self.buildHeading(node, theme)]
            case "paragraph":
                return self.buildParagraph(node, theme)
            case "fence" | "code_block":
                lang = node.info.split()[0] if node.info else ""
                return [CodeBlock(node.content, lang, theme.codeStyle)]
            case "blockquote":
                return [self.buildBlockQuote([node], theme)]
            case "bullet_list" | "ordered_list":
                return [self.buildList(node, theme)]
            case "table":
                return [self.buildTable(node, theme)]
            case "hr":
                return [self._buildRule()]
            case "html_block":
                return [self._textLabel(html.escape(node.content))]
            case _:
                return []

    def buildHeading(self, node: SyntaxTreeNode, theme: Theme) -> QLabel:
        label = QLabel(inlineHtmlOf(node, theme.inlineCode))
        label.setObjectName(node.tag)
        _setupTextLabel(label)
        return label

    def buildParagraph(self, node: SyntaxTreeNode, theme: Theme) -> list[QWidget]:
        inline = node.children[0] if node.children else None
        if inline is None or not any(child.type == "image" for child in inline.children):
            return [self._textLabel(inlineHtmlOf(node, theme.inlineCode))]
        # 图片和文字写在同一行时，图片单独占一行，前后的文字各成一段。
        widgets = []
        run = []
        for child in [*inline.children, None]:
            if child is not None and child.type != "image":
                run.append(child)
                continue
            text = _EDGE_BREAKS_RE.sub("", inlineHtmlOfNodes(run, theme.inlineCode))
            if text:
                widgets.append(self._textLabel(text))
            run = []
            if child is not None:
                widgets.append(self._buildImage(child))
        return widgets

    def buildBlockQuote(self, nodes: list[SyntaxTreeNode], theme: Theme) -> BlockQuote:
        kind = self.matchAlert(nodes[0])
        children = [w for node in nodes for w in self._buildBlocks(node.children, theme)]
        if kind and children and isinstance(children[0], QLabel):
            # The "[!NOTE]" marker shares the first paragraph; the title row replaces it.
            stripped = _ALERT_STRIP_RE.sub("", children[0].text())
            if stripped.strip():
                children[0].setText(stripped)
            else:
                children[0].deleteLater()
                children = children[1:]
        if not kind:
            return BlockQuote(children, "quote")
        return BlockQuote(children, kind, toAlertIcon(kind, theme.alertColors[kind]))

    def buildList(self, node: SyntaxTreeNode, theme: Theme) -> ListBlock:
        ordered = node.type == "ordered_list"
        start = int(node.attrs.get("start", 1)) if ordered else 1
        items = [
            self.buildListItem(item, ordered, start + offset, theme)
            for offset, item in enumerate(node.children)
        ]
        return ListBlock(items)

    def buildListItem(
        self, node: SyntaxTreeNode, ordered: bool, number: int, theme: Theme
    ) -> ListItem:
        checked = self.matchTask(node)
        children = self._buildBlocks(node.children, theme)
        if checked is not None:
            if children and isinstance(children[0], QLabel):
                children[0].setText(_TASK_RE.sub("", children[0].text()))
            marker = self._taskBox(checked)
        elif ordered:
            marker = self._markerLabel(f"{number}.", "number")
        else:
            marker = self._markerLabel("•", "bullet")
        return ListItem(marker, children)

    def buildTable(self, node: SyntaxTreeNode, theme: Theme) -> TableBlock:
        thead = next(c for c in node.children if c.type == "thead")
        tbody = next((c for c in node.children if c.type == "tbody"), None)
        headerCells = thead.children[0].children
        headers = [inlineHtmlOf(cell, theme.inlineCode) for cell in headerCells]
        aligns = [_cellAlign(cell) for cell in headerCells]
        rows = (
            [[inlineHtmlOf(cell, theme.inlineCode) for cell in row.children] for row in tbody.children]
            if tbody
            else []
        )
        return TableBlock(headers, rows, aligns)

    def matchAlert(self, node: SyntaxTreeNode) -> str:
        match = _ALERT_RE.match(_leadingText(node).strip())
        return match.group(1).lower() if match else ""

    def matchTask(self, node: SyntaxTreeNode) -> bool | None:
        match = _TASK_RE.match(_leadingText(node))
        if not match:
            return None
        return match.group(1) in "xX"

    def _buildImage(self, node: SyntaxTreeNode) -> QWidget:
        if self._imageCount >= _MAX_DOCUMENT_IMAGES:
            return self._textLabel(
                html.escape(f"[图片过多：{node.content or '未命名图片'}]")
            )
        self._imageCount += 1
        return ImagePlaceholder(node.content, node.attrs.get("src", ""), root=self._imageRoot)

    def _textLabel(self, text: str) -> QLabel:
        label = QLabel(text)
        label.setObjectName("paragraph")
        _setupTextLabel(label)
        return label

    def _markerLabel(self, text: str, kind: str) -> QLabel:
        label = QLabel(text)
        label.setObjectName("list-marker")
        label.setProperty("kind", kind)
        label.setAlignment(Qt.AlignRight | Qt.AlignTop)
        return label

    def _taskBox(self, checked: bool) -> QCheckBox:
        box = QCheckBox()
        box.setChecked(checked)
        box.setEnabled(False)
        return box

    def _buildRule(self) -> QFrame:
        rule = QFrame()
        rule.setObjectName("hr")
        rule.setFixedHeight(1)
        return rule


markdownRenderer = MarkdownRenderer()
