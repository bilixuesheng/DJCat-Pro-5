from PySide6.QtCore import Qt, QUrl
from PySide6.QtGui import QDesktopServices
from PySide6.QtWidgets import QLabel, QWidget
from qfluentwidgets import SmoothScrollDelegate, isDarkTheme

from app.common.app_font import DEFAULT_CJK_FAMILIES, DEFAULT_LATIN_FAMILIES
from app.config.paths import APP_DATA_DIR
from app.view.components.scroll_area import trackTouchScroller
from pyqt_github_markdown import DARK, LIGHT, MarkdownWidget, Theme

_LARGE_TEXT_QSS = """
#markdown, #markdown QWidget { font-size: 26pt; }
QLabel#h1 { font-size: 49pt; }
QLabel#h2 { font-size: 36pt; }
QLabel#h3 { font-size: 29pt; }
QLabel#h4 { font-size: 26pt; }
QLabel#h5 { font-size: 23pt; }
QLabel#h6 { font-size: 21pt; }
QLabel#paragraph { font-size: 26pt; }
QLabel#code-lang { font-size: 19pt; }
"""
# 列表的圆点是渲染器生成的符号，不跟 App Font：换成别的字体，圆点的大小和高低都跟着变。
_BULLET_QSS = "QLabel#list-marker[kind=\"bullet\"] { font-family: %s; }" % ", ".join(
    f'"{family}"' for family in (*DEFAULT_LATIN_FAMILIES, *DEFAULT_CJK_FAMILIES)
)
_TRANSPARENT_QSS = """
#markdown, #markdown QWidget { background: transparent; }
#markdown #code-block, #markdown QTextEdit#code-editor {
    background: rgba(0, 0, 0, 0.28);
}
#markdown QLabel[role="header"], #markdown QLabel[odd="true"] {
    background: rgba(0, 0, 0, 0.18);
}
#markdown QFrame#hr { background: rgba(255, 255, 255, 0.45); }
"""


class MarkdownView(MarkdownWidget):
    LARGE_TEXT_LINE_HEIGHT = 96

    def __init__(
        self,
        parent: QWidget | None = None,
        largeText: bool = False,
        transparentBackground: bool = False,
        imageRoot=APP_DATA_DIR,
    ):
        # Pasted Image 在正文里只写「粘贴图片/…」这样的短名字，相对 App Data Directory 找。
        super().__init__(DARK if isDarkTheme() else LIGHT, parent, imageRoot)
        self._largeText = largeText
        self._transparentBackground = transparentBackground
        if largeText:
            self._contentLayout.setContentsMargins(4, 4, 4, 4)
            self._contentLayout.setSpacing(0)
        self._scrollDelegate = SmoothScrollDelegate(self._scroll, True)
        trackTouchScroller(self.viewport())
        if transparentBackground:
            for widget in (self._scroll, self._scroll.viewport(), self._content):
                widget.setAttribute(Qt.WidgetAttribute.WA_TranslucentBackground)
                widget.setAutoFillBackground(False)
        self.linkClicked.connect(self._openLink)
        self._applyStyleOverrides()

    def setTheme(self, theme: Theme) -> None:
        if theme == self._theme:
            return
        super().setTheme(theme)
        self._applyStyleOverrides()

    def syncTheme(self) -> None:
        self.setTheme(DARK if isDarkTheme() else LIGHT)

    def _rebuild(self) -> None:
        super()._rebuild()
        if self._largeText:
            for label in self._content.findChildren(QLabel):
                if label.textFormat() == Qt.TextFormat.RichText:
                    label.setText(
                        f'<p style="line-height: {self.LARGE_TEXT_LINE_HEIGHT}%; '
                        f'margin: 0">{label.text()}</p>'
                    )

    def _applyStyleOverrides(self) -> None:
        overrides = [_BULLET_QSS]
        if self._transparentBackground:
            overrides.append(_TRANSPARENT_QSS)
        if self._largeText:
            overrides.append(_LARGE_TEXT_QSS)
        self.setStyleSheet(f"{self.styleSheet()}\n{''.join(overrides)}")

    @staticmethod
    def _openLink(url: str) -> None:
        target = QUrl(url)
        if target.scheme().lower() in {"http", "https"}:
            QDesktopServices.openUrl(target)
