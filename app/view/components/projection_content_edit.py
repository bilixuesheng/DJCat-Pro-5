"""The Projection editor's body text box. The 「粘贴」 button, Ctrl+V and drag-and-drop all
paste through ``pasteFrom()``, so they follow the same rules; 「插入图片」 goes through
``insertImageFiles()``, the same way as image files copied in Explorer."""

import base64
import re
from collections.abc import Callable

from PySide6.QtCore import QMimeData, QUrl, Signal
from PySide6.QtGui import QImage, QPixmap, QTextCursor, QTextDocument
from qfluentwidgets import TextEdit

from app.common.html_markdown import htmlToMarkdown, imageMarkdown
from app.common.pasted_images import PastedImageStore, imageExtension
from pyqt_github_markdown.blocks.image_block import resolveImageSource

MARKDOWN_FIRST_HINT = "图片要先勾上右上角的「使用 Markdown 语法」才能投送"
NOTHING_TO_PASTE_HINT = "剪贴板里没有文字或图片"
_IMG_RE = re.compile(r"<img\b", re.IGNORECASE)


def _localImagePath(src: str) -> str:
    """The local image file ``src`` points at, or "" (network shares included, docs/adr/0015)."""
    kind, path = resolveImageSource(src, None)
    return path if kind == "local" and imageExtension(path) else ""


class ProjectionContentEdit(TextEdit):
    pasteHint = Signal(str)

    def __init__(
        self,
        store: PastedImageStore,
        markdownEnabled: Callable[[], bool],
        parent=None,
    ):
        super().__init__(parent)
        self._store = store
        self._markdownEnabled = markdownEnabled
        self._downloading = set()
        self._pasteRevision = None
        # 编辑器里看到的就是投送出来的：富文本和图片一律经 pasteFrom() 转成文字。
        self.setAcceptRichText(False)
        store.downloaded.connect(self._onDownloaded)

    def canInsertFromMimeData(self, source: QMimeData) -> bool:
        return source.hasText() or source.hasHtml() or source.hasImage() or source.hasUrls()

    def insertFromMimeData(self, source: QMimeData) -> None:
        self.pasteFrom(source)

    def pasteFrom(self, source: QMimeData | None) -> None:
        if self.isReadOnly():
            return
        if source is None:
            self.pasteHint.emit(NOTHING_TO_PASTE_HINT)
            return
        markdown = self._markdownEnabled()
        text = source.text().replace("\r\n", "\n").replace("\r", "\n") if source.hasText() else ""

        # file://server/… 也算 isLocalFile()，要经 _localImagePath() 拦下网络共享。
        files = [url.toLocalFile() for url in source.urls() if url.isLocalFile()]
        images = [path for path in map(_localImagePath, files) if path]
        if files and not images:
            # 资源管理器复制的不是图片：Qt 会把文件地址当文字给出来，那不是用户要贴的。
            self.pasteHint.emit(NOTHING_TO_PASTE_HINT)
            return
        if images:
            if not markdown:
                self.pasteHint.emit(MARKDOWN_FIRST_HINT)
                return
            self._insertLines(
                "\n".join(imageMarkdown(self._store.copyFile(path)) for path in images)
            )
            return

        # 浏览器「复制图片」同时给出 <img> 网址和图片本身：直接用图片，不必再下载。
        bitmapOnly = source.hasImage() and not text.strip()
        if source.hasHtml() and not bitmapOnly:
            html = source.html()
            if markdown:
                converted = htmlToMarkdown(html, self._imageDestination)
                if converted is not None and converted.strip():
                    self._insertLines(converted)
                    return
            elif _IMG_RE.search(html):
                if text.strip():
                    self._insertText(text)
                self.pasteHint.emit(MARKDOWN_FIRST_HINT)
                return

        if bitmapOnly:
            if not markdown:
                self.pasteHint.emit(MARKDOWN_FIRST_HINT)
                return
            image = source.imageData()
            if isinstance(image, QPixmap):
                image = image.toImage()
            if isinstance(image, QImage) and not image.isNull():
                self._insertLines(imageMarkdown(self._store.saveImage(image)))
                return

        if text:
            self._insertText(text)
            return
        self.pasteHint.emit(NOTHING_TO_PASTE_HINT)

    def insertImageFiles(self, paths: list[str]) -> None:
        """「插入图片」: copy the chosen files as Pasted Images, each on a line of its own."""
        if self.isReadOnly():
            return
        images = [path for path in map(_localImagePath, paths) if path]
        if images:
            self._insertLines(
                "\n".join(imageMarkdown(self._store.copyFile(path)) for path in images)
            )

    def _imageDestination(self, src: str) -> str | None:
        if src.lower().startswith("data:"):
            header, _, payload = src.partition(",")
            if ";base64" not in header.lower():
                return None
            try:
                image = QImage.fromData(base64.b64decode(payload))
            except ValueError:
                return None
            return self._store.saveImage(image) if not image.isNull() else None
        if QUrl(src).scheme().lower() in ("http", "https"):
            if src not in self._downloading:
                self._downloading.add(src)
                self._store.download(src)
            return src
        # Word、QQ 粘过来的图是本机临时文件，复制一份；读不读由 resolveImageSource() 定。
        path = _localImagePath(src)
        return self._store.copyFile(path) if path else None

    def _onDownloaded(self, url: str, reference: str) -> None:
        self._downloading.discard(url)
        if not reference:
            return
        document = self.document()
        needle, replacement = imageMarkdown(url), imageMarkdown(reference)
        caseSensitive = QTextDocument.FindFlag.FindCaseSensitively
        cursor = document.find(needle, 0, caseSensitive)
        while not cursor.isNull():
            # 粘贴之后还没动过正文时，换名并进那次粘贴，一次 Ctrl+Z 撤掉整个粘贴，
            # 不先退回网址。
            joined = document.revision() == self._pasteRevision
            if joined:
                cursor.joinPreviousEditBlock()
            else:
                cursor.beginEditBlock()
            cursor.insertText(replacement)
            cursor.endEditBlock()
            if joined:
                self._pasteRevision = document.revision()
            cursor = document.find(needle, cursor, caseSensitive)

    def _insertText(self, text: str) -> None:
        cursor = self.textCursor()
        cursor.beginEditBlock()
        cursor.insertText(text)
        cursor.endEditBlock()
        self._showCursor(cursor)

    def _insertLines(self, text: str) -> None:
        """Insert ``text`` on lines of its own, splitting the current line if needed."""
        cursor = self.textCursor()
        cursor.beginEditBlock()
        cursor.removeSelectedText()
        prefix = "" if cursor.atBlockStart() else "\n"
        suffix = "" if cursor.atBlockEnd() else "\n"
        cursor.insertText(prefix + text + suffix)
        cursor.endEditBlock()
        if suffix:
            cursor.movePosition(QTextCursor.MoveOperation.PreviousCharacter)
        self._showCursor(cursor)

    def _showCursor(self, cursor: QTextCursor) -> None:
        self._pasteRevision = self.document().revision()
        self.setTextCursor(cursor)
        self.ensureCursorVisible()
