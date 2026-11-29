import socket
import tempfile
import threading
import time
from pathlib import Path
from unittest import TestCase
from unittest.mock import MagicMock, patch

from PySide6.QtCore import QBuffer, QIODevice, QPoint, Qt
from PySide6.QtGui import QImage, QInputDevice, QTextBlockFormat
from PySide6.QtTest import QTest
from PySide6.QtWidgets import (
    QApplication,
    QLabel,
    QScroller,
    QScrollerProperties,
    QTextEdit,
    QWidget,
)

from app.view.components.markdown_view import MarkdownView
from app.view.pages.broadcast_page import BroadcastWindow
from app.view.windows.main_window import UpdateDialog
from pyqt_github_markdown.blocks import BlockQuote, CodeBlock, ListBlock, TableBlock
from pyqt_github_markdown.blocks import image_block as imageBlockModule
from pyqt_github_markdown.blocks.image_block import ImagePlaceholder, resolveImageSource
from pyqt_github_markdown.markdown_service import markdownService
from pyqt_github_markdown.renderer import markdownRenderer
from pyqt_github_markdown.theme import DARK, LIGHT


def _pngBytes() -> bytes:
    image = QImage(12, 8, QImage.Format.Format_ARGB32)
    image.fill(Qt.GlobalColor.red)
    buffer = QBuffer()
    buffer.open(QIODevice.OpenModeFlag.WriteOnly)
    image.save(buffer, "PNG")
    return bytes(buffer.data())


class MarkdownRendererTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def _waitFor(self, predicate):
        deadline = time.monotonic() + 3
        while time.monotonic() < deadline:
            self.app.processEvents()
            if predicate():
                return
            QTest.qWait(10)
        self.fail("timed out waiting for Qt event")

    @staticmethod
    def _render(text):
        return markdownRenderer.buildDocument(markdownService.toTree(text), LIGHT)

    def testThemeUsesReadableAlertStripWidth(self):
        for theme in (LIGHT, DARK):
            self.assertIn("border-left: 6px solid", theme.qss)

    def testRendererSupportsAlertsListsTablesAndCodeCopy(self):
        alert = self._render("> [!WARNING]\n> 注意\n")[0]
        taskList = self._render("- [x] 完成\n- [ ] 待办")[0]
        table = self._render("| A | B |\n|---|---|\n| 1 | 2 |")[0]
        code = self._render("```python\nprint(1)\n```")[0]

        self.assertIsInstance(alert, BlockQuote)
        self.assertEqual(alert.property("kind"), "warning")
        self.assertIsInstance(taskList, ListBlock)
        self.assertIsInstance(table, TableBlock)
        self.assertIsInstance(code, CodeBlock)
        code.onCopyClicked()
        self.assertEqual(QApplication.clipboard().text(), "print(1)\n")

    def testSingleNewlineIsALineBreak(self):
        paragraph = self._render("第一行\n第二行")[0]

        self.assertEqual(paragraph.text(), "第一行<br>第二行")

    def testAlertMarkerLineLeavesNoEmptyFirstLine(self):
        alert = self._render("> [!WARNING]\n> 第一行\n> 第二行")[0]

        body = alert.findChildren(QLabel, "paragraph")
        self.assertEqual([label.text() for label in body], ["第一行<br>第二行"])

    def testBlankLineSeparatedQuotesStayInTheAlertUntilTheNextMarker(self):
        blocks = self._render(
            "> [!WARNING]\n> 第一行\n\n> 第二行\n\n> 第三行\n\n"
            "> [!NOTE]\n> 另一块\n\n> 接着另一块"
        )

        self.assertEqual(
            [block.property("kind") for block in blocks], ["warning", "note"]
        )
        self.assertEqual(
            [label.text() for label in blocks[0].findChildren(QLabel, "paragraph")],
            ["第一行", "第二行", "第三行"],
        )
        self.assertEqual(
            [label.text() for label in blocks[1].findChildren(QLabel, "paragraph")],
            ["另一块", "接着另一块"],
        )

    def testBlankLineSeparatedPlainQuotesAreOneQuote(self):
        blocks = self._render("> 甲\n\n> 乙\n\n正文\n\n> 丙")

        self.assertEqual(
            [type(block).__name__ for block in blocks],
            ["BlockQuote", "QLabel", "BlockQuote"],
        )
        self.assertEqual(len(blocks[0].findChildren(QLabel, "paragraph")), 2)

    def testImageAmongTextGetsItsOwnLine(self):
        blocks = self._render("作业见 ![图](https://127.0.0.1/a.png) 第二页")

        self.assertEqual(
            [type(block).__name__ for block in blocks],
            ["QLabel", "ImagePlaceholder", "QLabel"],
        )
        self.assertEqual(blocks[0].text(), "作业见")
        self.assertEqual(blocks[2].text(), "第二页")
        for block in blocks:
            block.deleteLater()

    def testImageLinesInsideAnAlertStayInTheAlert(self):
        alert = self._render("> [!TIP]\n> 看图\n> ![](https://127.0.0.1/a.png)")[0]

        self.assertIsNotNone(alert.findChild(ImagePlaceholder))
        self.assertEqual(
            [label.text() for label in alert.findChildren(QLabel, "paragraph")
             if label.parent() is alert],
            ["看图"],
        )
        alert.deleteLater()

    def testRendererEscapesRawHtmlAndRendersInlineLinks(self):
        html = self._render("<script>alert(1)</script>")[0]
        link = self._render("[链接](https://example.com)")[0]

        self.assertIn("&lt;script&gt;", html.text())
        self.assertIn('href="https://example.com"', link.text())

    def testMarkdownViewRendersGfmAndEnablesTouchScrolling(self):
        view = MarkdownView()
        view.setMarkdown(
            "# 标题\n\n- [x] 完成\n\n| A | B |\n|---|---|\n| 1 | 2 |\n\n```python\nprint(1)\n```\n\n"
            + "\n\n".join(f"段落 {index}" for index in range(20))
        )

        self.assertEqual(
            QScroller.hasScroller(view.viewport()),
            True,
        )
        self.assertTrue(any(label.objectName() == "h1" for label in view.findChildren(QLabel)))

        view.resize(320, 180)
        view.show()
        self.app.processEvents()
        scrollBar = view._scroll.verticalScrollBar()
        self.assertGreater(scrollBar.maximum(), 0)
        touchDevice = QTest.createTouchDevice(QInputDevice.DeviceType.TouchScreen)
        QTest.touchEvent(view.viewport(), touchDevice).press(
            0,
            QPoint(160, 150),
            view.viewport(),
        ).commit()
        QTest.touchEvent(view.viewport(), touchDevice).move(
            0,
            QPoint(160, 20),
            view.viewport(),
        ).commit()
        QTest.qWait(250)
        QTest.touchEvent(view.viewport(), touchDevice).release(
            0,
            QPoint(160, 20),
            view.viewport(),
        ).commit()
        self.assertGreater(scrollBar.value(), 0)
        view.deleteLater()

    def testRepeatedMarkdownRendersDetachReplacedWidgetsImmediately(self):
        view = MarkdownView()
        self.addCleanup(view.deleteLater)
        view.setMarkdown("[旧链接](https://old.example)")
        previous = view._content.findChild(QLabel)

        view.setMarkdown("[新链接](https://new.example)")

        labels = view._content.findChildren(QLabel)
        self.assertIsNone(previous.parent())
        self.assertEqual(len(labels), 1)
        self.assertIn("new.example", labels[0].text())

    def testUnchangedMarkdownThemeDoesNotRebuildTheDocument(self):
        view = MarkdownView()
        self.addCleanup(view.deleteLater)
        view.setMarkdown("# 标题")

        with patch.object(view, "_rebuild") as rebuild:
            view.syncTheme()

        rebuild.assert_not_called()

    def testReplacingMarkdownCancelsRemoteImageImmediately(self):
        for prefix in ("", "> "):
            with self.subTest(nested=bool(prefix)):
                started = threading.Event()

                def fetch(_url, cancelEvent, _setConnection):
                    started.set()
                    cancelEvent.wait(1)
                    return None

                view = MarkdownView()
                self.addCleanup(view.deleteLater)
                with patch.object(
                    imageBlockModule,
                    "_fetchRemoteImage",
                    side_effect=fetch,
                ):
                    view.setMarkdown(
                        f"{prefix}![图片](https://images.example.test/image.png)"
                    )
                    image = view._content.findChild(ImagePlaceholder)
                    self.assertTrue(started.wait(1))

                    view.setMarkdown("替换后的正文")

                    self.assertTrue(image._cancelEvent.is_set())

    def testMarkdownDisablesSelectionAndUsesBroadcastTypography(self):
        window = BroadcastWindow()
        window.setContent("title", "普通正文", isMarkdown=False)
        plainFont = window.contentEdit.font()
        markdownMargins = window.markdownView._contentLayout.contentsMargins()
        documentMargin = round(window.contentEdit.document().documentMargin())
        self.assertEqual(markdownMargins.left(), documentMargin)
        self.assertEqual(markdownMargins.top(), documentMargin)
        self.assertEqual(window.markdownView._contentLayout.spacing(), 0)
        blockFormat = window.contentEdit.document().firstBlock().blockFormat()
        self.assertEqual(blockFormat.lineHeight(), MarkdownView.LARGE_TEXT_LINE_HEIGHT)
        self.assertEqual(
            blockFormat.lineHeightType(),
            QTextBlockFormat.LineHeightTypes.ProportionalHeight.value,
        )

        window.setContent(
            "title",
            "# 标题\n\n正文\n\n[链接](https://example.com)\n\n"
            "| A | B |\n|---|---|\n| 1 | 2 |\n\n"
            "```python\nprint(1)\n```",
            isMarkdown=True,
        )
        self.app.processEvents()

        paragraph = next(
            label
            for label in window.markdownView.findChildren(QLabel)
            if label.objectName() == "paragraph"
        )
        heading = next(
            label
            for label in window.markdownView.findChildren(QLabel)
            if label.objectName() == "h1"
        )
        self.assertEqual(plainFont.pointSizeF(), 26.0)
        self.assertEqual(paragraph.font().pointSizeF(), 26.0)
        self.assertEqual(heading.font().pointSizeF(), 49.0)
        # 两种正文都跟着 App Font，不各写一套字体。
        self.assertEqual(paragraph.font().families(), plainFont.families())
        self.assertIn(
            f"line-height: {MarkdownView.LARGE_TEXT_LINE_HEIGHT}%", paragraph.text()
        )
        defaultView = MarkdownView()
        self.assertEqual(defaultView._contentLayout.spacing(), 12)

        labels = window.markdownView.findChildren(QLabel)
        self.assertTrue(
            all(
                not label.textInteractionFlags()
                & Qt.TextInteractionFlag.TextSelectableByMouse
                for label in labels
            )
        )
        link = next(label for label in labels if 'href="https://example.com"' in label.text())
        self.assertTrue(
            link.textInteractionFlags() & Qt.TextInteractionFlag.LinksAccessibleByMouse
        )
        editor = window.markdownView.findChild(QTextEdit, "code-editor")
        self.assertIsNotNone(editor)
        self.assertEqual(
            editor.textInteractionFlags(), Qt.TextInteractionFlag.NoTextInteraction
        )
        self.assertIsNotNone(window.markdownView._scrollDelegate)
        self.assertIsNotNone(window.contentScrollDelegate)
        self.assertIsNotNone(editor.parentWidget()._scrollDelegate)
        window.close()

    def testLinksOnlyOpenHttpAndHttps(self):
        view = MarkdownView()
        with patch(
            "app.view.components.markdown_view.QDesktopServices.openUrl",
            return_value=True,
        ) as openUrl:
            view._openLink("https://example.com")
            view._openLink("javascript:alert(1)")

        openUrl.assert_called_once()
        self.assertEqual(openUrl.call_args.args[0].scheme(), "https")
        view.deleteLater()

    def testRemoteImageLoadsAsynchronously(self):
        with patch.object(
            imageBlockModule,
            "_fetchRemoteImage",
            return_value=_pngBytes(),
        ):
            image = ImagePlaceholder(
                "sample",
                "https://images.example.test/image.png",
            )
            image.show()
            self._waitFor(lambda: image.pixmap() is not None)

        pixmap = image.pixmap()
        self.assertFalse(pixmap.isNull())
        self.assertEqual(pixmap.width(), 12)
        image.deleteLater()

    def testRemoteImagesRejectPrivateTargetsAndOtherSchemes(self):
        for url in (
            "http://127.0.0.1/image.png",
            "https://127.0.0.1/image.png",
            "https://localhost/image.png",
            "http://printer.local/image.png",
            "ftp://example.test/image.png",
        ):
            image = ImagePlaceholder("unsafe", url)
            self.assertIsNone(image._remoteThread)
            self.assertIn("unsafe", image.findChild(QLabel).text())
            image.deleteLater()

    def testRemoteImagesRejectDomainsThatResolveToPrivateAddresses(self):
        with patch.object(
            imageBlockModule.socket,
            "getaddrinfo",
            return_value=[
                (
                    socket.AF_INET,
                    socket.SOCK_STREAM,
                    socket.IPPROTO_TCP,
                    "",
                    ("127.0.0.1", 443),
                )
            ],
        ):
            with self.assertRaises(OSError):
                imageBlockModule._fetchRemoteImage(
                    "https://127.0.0.1.nip.io/image.png",
                    threading.Event(),
                    lambda _connection: True,
                )

    def testRemoteImageRedirectsAreDnsCheckedBeforeFollowing(self):
        response = MagicMock(status=302)
        response.getheader.side_effect = lambda name: (
            "https://private.example.test/image.png"
            if name == "Location"
            else None
        )
        connection = MagicMock()
        connection.getresponse.return_value = response

        with (
            patch.object(
                imageBlockModule,
                "_resolvePublicAddresses",
                side_effect=[("93.184.216.34",), OSError("private target")],
            ) as resolve,
            patch.object(
                imageBlockModule,
                "_PinnedHTTPSConnection",
                return_value=connection,
            ),
        ):
            with self.assertRaisesRegex(OSError, "private target"):
                imageBlockModule._fetchRemoteImage(
                    "https://example.test/image.png",
                    threading.Event(),
                    lambda _connection: True,
                )

        self.assertEqual(resolve.call_count, 2)

    def testHttpImagesLoadToo(self):
        with patch.object(imageBlockModule, "_fetchRemoteImage", return_value=_pngBytes()) as fetch:
            image = ImagePlaceholder("", "http://images.example.test/image.png")
            self.addCleanup(image.deleteLater)
            self._waitFor(lambda: image.pixmap() is not None)

        self.assertEqual(fetch.call_args.args[0], "http://images.example.test/image.png")

    def testHttpImageConnectionPinsTheValidatedIpWithoutTls(self):
        rawSocket = MagicMock()
        connection = imageBlockModule._PinnedHTTPConnection(
            "images.example.test", "93.184.216.34", 80, 10
        )

        with patch.object(
            imageBlockModule.socket, "create_connection", return_value=rawSocket
        ) as createConnection:
            connection.connect()

        createConnection.assert_called_once_with(("93.184.216.34", 80), 10, None)
        self.assertIs(connection.sock, rawSocket)

    def testRemoteImageFollowsRedirectsBetweenHttpAndHttps(self):
        redirect = MagicMock(status=301)
        redirect.getheader.side_effect = lambda name: (
            "https://cdn.example.test/image.png" if name == "Location" else None
        )
        image = MagicMock(status=200)
        image.getheader.return_value = None
        image.read.side_effect = [_pngBytes(), b""]
        plain = MagicMock()
        plain.getresponse.return_value = redirect
        secure = MagicMock()
        secure.getresponse.return_value = image

        with (
            patch.object(
                imageBlockModule, "_resolvePublicAddresses", return_value=("93.184.216.34",)
            ),
            patch.object(imageBlockModule, "_PinnedHTTPConnection", return_value=plain) as http,
            patch.object(imageBlockModule, "_PinnedHTTPSConnection", return_value=secure) as https,
        ):
            data = imageBlockModule._fetchRemoteImage(
                "http://example.test/image.png", threading.Event(), lambda _connection: True
            )

        self.assertEqual(data, _pngBytes())
        self.assertEqual(http.call_args.args[:3], ("example.test", "93.184.216.34", 80))
        self.assertEqual(https.call_args.args[:3], ("cdn.example.test", "93.184.216.34", 443))

    def testRemoteImageConnectionPinsValidatedIpAndOriginalTlsIdentity(self):
        rawSocket = MagicMock()
        context = MagicMock()
        connection = imageBlockModule._PinnedHTTPSConnection(
            "images.example.test",
            "93.184.216.34",
            443,
            10,
        )
        connection._context = context

        with patch.object(
            imageBlockModule.socket,
            "create_connection",
            return_value=rawSocket,
        ) as createConnection:
            connection.connect()

        createConnection.assert_called_once_with(
            ("93.184.216.34", 443),
            10,
            None,
        )
        context.wrap_socket.assert_called_once_with(
            rawSocket,
            server_hostname="images.example.test",
        )

    def testCanceledRemoteImageCannotReconnectAfterSocketCreation(self):
        cancelEvent = MagicMock()
        cancelEvent.is_set.side_effect = [False, True]
        rawSocket = MagicMock()
        connection = imageBlockModule._PinnedHTTPSConnection(
            "images.example.test",
            "93.184.216.34",
            443,
            10,
            cancelEvent,
        )

        with patch.object(
            imageBlockModule.socket,
            "create_connection",
            return_value=rawSocket,
        ):
            with self.assertRaises(imageBlockModule._RemoteCanceled):
                connection._connectPinned(("images.example.test", 443), 10, None)

        rawSocket.close.assert_called_once_with()

    def testRemoteImageDnsResolutionHonorsTheOverallDeadline(self):
        release = threading.Event()

        def blockedLookup(*_args, **_kwargs):
            release.wait(1)
            return []

        started = time.monotonic()
        try:
            with patch.object(
                imageBlockModule.socket,
                "getaddrinfo",
                side_effect=blockedLookup,
            ), patch.object(
                imageBlockModule,
                "_TOTAL_TIMEOUT_SECONDS",
                0.02,
            ):
                with self.assertRaises(TimeoutError):
                    imageBlockModule._fetchRemoteImage(
                        "https://images.example.test/image.png",
                        threading.Event(),
                        lambda _connection: True,
                    )
        finally:
            release.set()

        self.assertLess(time.monotonic() - started, 0.5)

    def testMarkdownLimitsRemoteImagesPerDocument(self):
        with patch.object(ImagePlaceholder, "_isSafeRemote", return_value=False):
            widgets = self._render(
                "\n\n".join(
                    f"![image {index}](https://example.com/{index}.png)"
                    for index in range(20)
                )
            )

        self.assertEqual(
            sum(isinstance(widget, ImagePlaceholder) for widget in widgets),
            8,
        )
        self.assertEqual(sum(isinstance(widget, QLabel) for widget in widgets), 12)

    def testRemoteImageDecoderScalesBeforeKeepingThePixmap(self):
        image = QImage(6000, 2000, QImage.Format.Format_ARGB32)
        image.fill(Qt.GlobalColor.red)
        buffer = QBuffer()
        buffer.open(QIODevice.OpenModeFlag.WriteOnly)
        image.save(buffer, "PNG")

        decoded = imageBlockModule.decodeImageBytes(bytes(buffer.data()))

        self.assertIsNotNone(decoded)
        self.assertLessEqual(decoded.width(), 3840)
        self.assertLessEqual(decoded.width() * decoded.height(), 4_000_000)

    def testRemoteImageDecoderRejectsOversizedImages(self):
        image = QImage(8193, 1, QImage.Format.Format_ARGB32)
        image.fill(Qt.GlobalColor.red)
        buffer = QBuffer()
        buffer.open(QIODevice.OpenModeFlag.WriteOnly)
        image.save(buffer, "PNG")

        self.assertIsNone(imageBlockModule.decodeImageBytes(bytes(buffer.data())))

    def testMarkdownImageNeverReadsUncPaths(self):
        with (
            patch("pyqt_github_markdown.blocks.image_block.QPixmap") as pixmap,
            patch("pyqt_github_markdown.blocks.image_block.QImageReader") as reader,
            patch("pyqt_github_markdown.blocks.image_block.os.path.isfile") as isfile,
        ):
            image = ImagePlaceholder("unsafe", r"\\attacker\share\image.png")
            QTest.qWait(50)

        pixmap.assert_not_called()
        reader.assert_not_called()
        isfile.assert_not_called()
        self.assertIn("unsafe", image.findChild(QLabel).text())
        image.deleteLater()

    def testBroadcastSwitchesBetweenPlainAndMarkdownViews(self):
        window = BroadcastWindow()
        window.setContent("title", "# markdown", isMarkdown=True)
        self.assertTrue(window.contentEdit.isHidden())
        self.assertFalse(window.markdownView.isHidden())
        self.assertEqual(
            QScroller.hasScroller(window.markdownView.viewport()),
            True,
        )

        window.setContent("title", "plain", isMarkdown=False)
        self.assertTrue(window.markdownView.isHidden())
        self.assertFalse(window.contentEdit.isHidden())
        self.assertEqual(window.markdownView._content.findChildren(QLabel), [])
        window.close()

    def testBroadcastTextViewsReachWindowBottom(self):
        window = BroadcastWindow()
        self.addCleanup(window.close)
        window.resize(800, 600)
        window.show()

        for windowed in (False, True):
            window.isWindowed = windowed
            for isMarkdown, view in (
                (False, window.contentEdit),
                (True, window.markdownView),
            ):
                with self.subTest(windowed=windowed, isMarkdown=isMarkdown):
                    window.setContent("title", "正文", isMarkdown=isMarkdown)
                    self.app.processEvents()
                    self.assertEqual(view.geometry().bottom(), window.contentsRect().bottom())

    def testClosingBroadcastReleasesItsRenderedDocument(self):
        window = BroadcastWindow()
        window.setContent("title", "# 标题\n\n正文", isMarkdown=True)
        self.assertTrue(window.markdownView._content.findChildren(QLabel))

        window.close()

        self.assertEqual(window.contentEdit.toPlainText(), "")
        self.assertEqual(window.markdownView._content.findChildren(QLabel), [])

    def testDraggingMarkdownTextDoesNotReachTheFullscreenWindow(self):
        window = BroadcastWindow()
        self.addCleanup(window.close)
        window.setContent(
            "title",
            "**【数学】**\n- 尝试拖动这段已经禁用文字选择的正文\n\n"
            "[查看作业](https://example.com)",
            isMarkdown=True,
        )
        window.startBroadcast()
        self.app.processEvents()

        paragraph = next(
            label
            for label in window.markdownView.findChildren(QLabel)
            if label.objectName() == "paragraph"
        )
        start = paragraph.rect().center()

        with (
            patch.object(
                window, "mousePressEvent", wraps=window.mousePressEvent
            ) as mousePress,
            patch.object(
                window, "mouseReleaseEvent", wraps=window.mouseReleaseEvent
            ) as mouseRelease,
        ):
            QTest.mousePress(paragraph, Qt.MouseButton.LeftButton, pos=start)
            QTest.mouseMove(paragraph, start + QPoint(80, 0))
            QTest.mouseRelease(
                paragraph,
                Qt.MouseButton.LeftButton,
                pos=start + QPoint(80, 0),
            )
            self.app.processEvents()

        mousePress.assert_not_called()
        mouseRelease.assert_not_called()
        self.assertIsNone(QWidget.mouseGrabber())

        link = next(
            label
            for label in window.markdownView.findChildren(QLabel)
            if 'href="https://example.com"' in label.text()
        )
        with patch(
            "app.view.components.markdown_view.QDesktopServices.openUrl"
        ) as openUrl:
            QTest.mouseClick(
                link,
                Qt.MouseButton.LeftButton,
                pos=QPoint(
                    link.fontMetrics().horizontalAdvance("查看作业") // 2,
                    link.height() // 2,
                ),
            )
        openUrl.assert_called_once()

        window.btnWin.click()
        # 点击开始一次 Window Transition，切换在动画层盖上之后才执行；直接跳到终点。
        window.transition.finish()
        self.assertTrue(window.isWindowed)

    def testWindowedBroadcastUsesBodyForWindowDragging(self):
        window = BroadcastWindow()
        self.addCleanup(window.close)
        window.contentEdit.setPlainText(
            "\n".join(f"line {index}" for index in range(200))
        )
        window.isWindowed = True
        window._updateContentInteraction()
        window.resize(720, 300)
        window.move(100, 100)
        window.show()
        self.app.processEvents()
        viewport = window.contentEdit.viewport()
        scrollBar = window.contentEdit.verticalScrollBar()
        startScroll = scrollBar.value()
        startPosition = window.pos()
        device = QTest.createTouchDevice(QInputDevice.DeviceType.TouchScreen)
        start = QPoint(viewport.width() // 2, viewport.height() - 30)

        QTest.touchEvent(viewport, device).press(0, start, viewport).commit()
        QTest.touchEvent(viewport, device).move(
            0, start - QPoint(0, 80), viewport
        ).commit()
        QTest.touchEvent(viewport, device).release(
            0, start - QPoint(0, 80), viewport
        ).commit()
        QTest.qWait(100)

        self.assertEqual(scrollBar.value(), startScroll)
        self.assertNotEqual(window.pos(), startPosition)
        self.assertTrue(window._contentDragFilterInstalled)

    def testFullscreenBroadcastRestoresBodyTouchScrolling(self):
        window = BroadcastWindow()
        self.addCleanup(window.close)
        viewports = (
            window.contentEdit.viewport(),
            window.markdownView.viewport(),
        )

        def dragStartDistances():
            return [
                QScroller.scroller(viewport)
                .scrollerProperties()
                .scrollMetric(QScrollerProperties.ScrollMetric.DragStartDistance)
                for viewport in viewports
            ]

        original = dragStartDistances()
        # 抓了又放的循环会在 Qt 的手势管理器里留下残留，之后建任意窗口都可能崩；
        # 切换窗口化只能调拖动阈值。
        with patch.object(QScroller, "grabGesture") as grabGesture, patch.object(
            QScroller, "ungrabGesture"
        ) as ungrabGesture:
            for _ in range(3):
                window.isWindowed = True
                window._updateContentInteraction()
                self.assertTrue(window._contentDragFilterInstalled)
                self.assertTrue(
                    all(distance > 1.0 for distance in dragStartDistances())
                )

                window.isWindowed = False
                window._updateContentInteraction()
                self.assertFalse(window._contentDragFilterInstalled)
                self.assertEqual(dragStartDistances(), original)

        grabGesture.assert_not_called()
        ungrabGesture.assert_not_called()
        for viewport in viewports:
            self.assertGreater(QScroller.grabbedGesture(viewport).value, 0)

    def testWindowedMarkdownBodyDragsWindowButScrollbarDoesNot(self):
        window = BroadcastWindow()
        self.addCleanup(window.close)
        window.setContent(
            "title",
            "[查看作业](https://example.com)\n\n"
            + "\n\n".join(f"正文 {index}" for index in range(80)),
            isMarkdown=True,
        )
        window.isWindowed = True
        window._updateContentInteraction()
        window.resize(720, 300)
        window.move(100, 100)
        window.show()
        self.app.processEvents()

        paragraph = next(
            label
            for label in window.markdownView.findChildren(QLabel)
            if label.objectName() == "paragraph"
        )
        self.assertTrue(window._isContentWidget(paragraph))
        self.assertFalse(window._isContentScrollBar(paragraph))
        self.assertTrue(
            window._isContentScrollBar(
                window.markdownView._scroll.verticalScrollBar()
            )
        )

        startPosition = window.pos()
        start = paragraph.rect().center()
        QTest.mousePress(paragraph, Qt.MouseButton.LeftButton, pos=start)
        QTest.mouseMove(paragraph, start + QPoint(80, 60), delay=20)
        QTest.mouseRelease(
            paragraph,
            Qt.MouseButton.LeftButton,
            pos=start + QPoint(80, 60),
        )
        self.app.processEvents()

        self.assertNotEqual(window.pos(), startPosition)

        link = next(
            label
            for label in window.markdownView.findChildren(QLabel)
            if 'href="https://example.com"' in label.text()
        )
        with patch(
            "app.view.components.markdown_view.QDesktopServices.openUrl"
        ) as openUrl:
            QTest.mouseClick(
                link,
                Qt.MouseButton.LeftButton,
                pos=QPoint(
                    link.fontMetrics().horizontalAdvance("查看作业") // 2,
                    link.height() // 2,
                ),
            )
        openUrl.assert_called_once()

    def testUpdateDialogUsesTouchScrollableMarkdownView(self):
        parent = QWidget()
        parent.resize(800, 600)
        dialog = UpdateDialog("5.0.1", "# 更新\n\n内容", parent)
        self.assertIsInstance(dialog.markdownView, MarkdownView)
        self.assertEqual(
            QScroller.hasScroller(dialog.markdownView.viewport()),
            True,
        )
        dialog.close()
        parent.close()

    def testUpdateDialogMatchesItsSurfaceAndScalesWithLargeWindow(self):
        parent = QWidget()
        parent.resize(1600, 1000)
        dialog = UpdateDialog("5.0.1", "# 更新\n\n内容", parent)

        self.assertIn("background: transparent", dialog.markdownView.styleSheet())
        self.assertGreaterEqual(dialog.markdownView.width(), 800)
        self.assertGreaterEqual(dialog.markdownView.height(), 520)
        self.assertGreaterEqual(
            dialog.widget.minimumWidth(),
            dialog.markdownView.width() + 40,
        )

        dialog.close()
        parent.close()


def _imageSrc(markdown: str) -> str:
    inline = markdownService.toTree(markdown).children[0].children[0]
    images = [node for node in inline.children if node.type == "image"]
    assert images, f"not parsed as an image: {markdown!r}"
    return images[0].attrs["src"]


class MarkdownImageTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def _waitFor(self, predicate):
        deadline = time.monotonic() + 3
        while time.monotonic() < deadline:
            self.app.processEvents()
            if predicate():
                return
            QTest.qWait(10)
        self.fail("timed out waiting for Qt event")

    def _tempDir(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        return Path(directory.name)

    def _placeholderText(self, image):
        return image.findChild(QLabel).text()

    def testDrivePathsQuotesAndFileUrlsResolveToLocalFiles(self):
        cases = {
            r"![](C:\Users\张三\Desktop\作业.png)": r"C:\Users\张三\Desktop\作业.png",
            "![](C:/Users/a/x.png)": "C:/Users/a/x.png",
            "![](file:///C:/Users/a/x.png)": "C:/Users/a/x.png",
            r'![]("C:\a\x.png")': r"C:\a\x.png",
            r"![](C:\Users\a b\作业 1.png)": r"C:\Users\a b\作业 1.png",
            r'![图]("C:\Users\a b\x.JPG")': r"C:\Users\a b\x.JPG",
            r"![](<D:\图片\作业(1).png>)": r"D:\图片\作业(1).png",
            r"![](D:\(1)班\a.png)": r"D:\(1)班\a.png",
            r"![](C:\Users\me\_work\a.png)": r"C:\Users\me\_work\a.png",
        }
        for markdown, expected in cases.items():
            with self.subTest(markdown=markdown):
                self.assertEqual(
                    resolveImageSource(_imageSrc(markdown), None),
                    ("local", expected),
                )

    def testPathsInsideCodeAreLeftAsWritten(self):
        for markdown, expected in (
            ("`![](C:\\x y.png)`", "![](C:\\x y.png)"),
            ("```\n![](C:\\x y.png)\n```", "![](C:\\x y.png)\n"),
        ):
            with self.subTest(markdown=markdown):
                node = markdownService.toTree(markdown).children[0]
                content = node.content if node.type == "fence" else node.children[0].children[0].content
                self.assertEqual(content, expected)

    def testNetworkSharesAreNeverRead(self):
        for markdown in (
            r"![](\\server\share\x.png)",
            "![](//server/share/x.png)",
            "![](file://server/share/x.png)",
            "![](file:////server/share/x.png)",
        ):
            with self.subTest(markdown=markdown):
                self.assertEqual(
                    resolveImageSource(_imageSrc(markdown), Path("D:/data"))[0],
                    "unsupported",
                )

    def testRelativePathsResolveAgainstTheImageRoot(self):
        src = _imageSrc("![](粘贴图片/20261129-1.png)")

        self.assertEqual(
            resolveImageSource(src, Path("D:/data")),
            ("local", str(Path("D:/data") / "粘贴图片" / "20261129-1.png")),
        )
        self.assertEqual(resolveImageSource(src, None)[0], "unsupported")

    def testLocalImageLoadsInTheBackgroundAndShrinksToTheWidth(self):
        root = self._tempDir()
        (root / "粘贴图片").mkdir()
        picture = QImage(400, 200, QImage.Format.Format_ARGB32)
        picture.fill(Qt.GlobalColor.blue)
        picture.save(str(root / "粘贴图片" / "a.png"))
        view = MarkdownView(imageRoot=root)
        self.addCleanup(view.deleteLater)
        view.resize(300, 400)
        view.show()

        view.setMarkdown("![](粘贴图片/a.png)")
        image = view._content.findChild(ImagePlaceholder)
        self._waitFor(lambda: image.pixmap() is not None)
        self.app.processEvents()

        self.assertEqual(image.heightForWidth(200), 100)
        self.assertEqual(image.heightForWidth(800), 200)  # 小图不放大
        self.assertLessEqual(image.displaySize().width(), image.width())
        self.assertLess(image.displaySize().width(), 400)
        # 布局真给了这个高度，而不只是 heightForWidth 算得对。
        self._waitFor(lambda: image.height() == image.displaySize().height() > 0)

        view.resize(900, 400)
        self._waitFor(lambda: image.displaySize().width() == 400)

    def testImageStillBeingWrittenIsWaitedFor(self):
        root = self._tempDir()
        partial = root / ".a.png.tmp"
        partial.write_bytes(b"")
        image = ImagePlaceholder("", "a.png", root=root)
        self.addCleanup(image.deleteLater)
        QTest.qWait(200)
        self.assertIn("⏳", self._placeholderText(image))

        picture = QImage(20, 10, QImage.Format.Format_ARGB32)
        picture.fill(Qt.GlobalColor.blue)
        picture.save(str(root / "a.png"))
        partial.unlink()

        self._waitFor(lambda: image.pixmap() is not None)

    def testFailedImagesSayWhy(self):
        root = self._tempDir()
        (root / "broken.png").write_bytes(b"not an image")
        cases = (
            ("", "C:/没有这个文件/作业.png", "找不到图片：C:/没有这个文件/作业.png"),
            ("坏图", "broken.png", "无法读取图片：坏图"),
            ("", "ftp://example.test/a.png", "不支持的图片地址：ftp://example.test/a.png"),
        )
        for alt, src, message in cases:
            with self.subTest(src=src):
                image = ImagePlaceholder(alt, src, root=root)
                self.addCleanup(image.deleteLater)
                self._waitFor(lambda: message in self._placeholderText(image))

        with patch.object(
            imageBlockModule, "_fetchRemoteImage", side_effect=OSError("offline")
        ):
            image = ImagePlaceholder("", "https://images.example.test/a.png")
            self.addCleanup(image.deleteLater)
            self._waitFor(
                lambda: "图片下载失败：https://images.example.test/a.png"
                in self._placeholderText(image)
            )
