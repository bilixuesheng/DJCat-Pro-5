import tempfile
import threading
import time
import unittest
from pathlib import Path
from unittest.mock import patch

from PySide6.QtCore import QBuffer, QIODevice, QMimeData, Qt, QUrl
from PySide6.QtGui import QImage, QTextCursor
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication

from app.common import pasted_images
from app.common.html_markdown import htmlToMarkdown
from app.common.pasted_images import PastedImageStore
from app.config.cfg import cfg
from app.view.components.projection_content_edit import ProjectionContentEdit
from app.view.pages.broadcast_page import BroadcastEditPage
from tests.support import isolateCfg


def _image():
    image = QImage(30, 20, QImage.Format.Format_ARGB32)
    image.fill(Qt.GlobalColor.red)
    return image


def _pngBytes():
    buffer = QBuffer()
    buffer.open(QIODevice.OpenModeFlag.WriteOnly)
    _image().save(buffer, "PNG")
    return bytes(buffer.data())


class HtmlToMarkdownTest(unittest.TestCase):
    def testKeepsBoldItalicListsTablesAndImagesOnly(self):
        html = (
            "<h2>标题</h2>"
            '<p>普通 <b>加粗</b> <i>斜体</i> <a href="https://x.test">链接</a><br>第二行</p>'
            "<ul><li>一</li><li>二<ul><li>二点一</li></ul></li></ul>"
            "<ol><li>甲</li><li>乙</li></ol>"
            "<table><tr><th>A</th><th>B|C</th></tr><tr><td>1</td><td>2</td></tr></table>"
            '<p>看图 <img src="file:///C:/Temp/clip_image001.png"> 后文</p>'
            '<p><span style="font-weight:700; color:red; font-size:30pt">Word 粗</span></p>'
        )
        destinations = {"file:///C:/Temp/clip_image001.png": "粘贴图片/20261129-1.png"}

        markdown = htmlToMarkdown(html, destinations.get)

        self.assertEqual(
            markdown,
            "**标题**\n"
            "普通 **加粗** *斜体* 链接\n"
            "第二行\n"
            "\n"
            "- 一\n"
            "- 二\n"
            "    - 二点一\n"
            "\n"
            "1. 甲\n"
            "2. 乙\n"
            "\n"
            "| A | B\\|C |\n"
            "| --- | --- |\n"
            "| 1 | 2 |\n"
            "\n"
            "看图\n"
            "![](粘贴图片/20261129-1.png)\n"
            "后文\n"
            "**Word 粗**",
        )

    def testPlainHtmlIsNotConverted(self):
        # 编辑器自己剪切粘贴、VS Code 和聊天软件复制的文字也带着 HTML，里面没有格式就不该转。
        self.assertIsNone(htmlToMarkdown("<p>**【数学】**</p><p>![](粘贴图片/1.png)</p>", lambda _src: None))
        self.assertIsNone(htmlToMarkdown('<p><img src="file://server/x.png">文字</p>', lambda _src: None))

    def testWordQuirksComeOutAsReadableMarkdown(self):
        html = (
            "<p><b>注意：</b>明天带校服</p>"
            "<p>·&nbsp;&nbsp;&nbsp;&nbsp;第一项</p>"
            "<p>Ø&nbsp;&nbsp;&nbsp;第二项</p>"
            "<p>1.&nbsp;&nbsp;&nbsp;第三项</p>"
            "<p><s>删掉</s></p><hr>"
            '<table><tr><th>题</th></tr><tr><td>看图<img src="https://a.test/x.png"></td></tr></table>'
        )

        self.assertEqual(
            htmlToMarkdown(html, lambda src: src),
            "**注意**：明天带校服\n"
            "\n"
            "- 第一项\n"
            "- 第二项\n"
            "\n"
            "1. 第三项\n"
            "\n"
            "删掉\n"
            "\n"
            "| 题 |\n"
            "| --- |\n"
            "| 看图 |\n"
            "\n"
            "![](https://a.test/x.png)",
        )

    def testImagesWithoutADestinationAreDroppedAndOddAddressesWrapped(self):
        markdown = htmlToMarkdown(
            '<p><img src="https://a.test/x y.png"><img src="ftp://b/c.png">文字</p>',
            lambda src: src if src.startswith("https") else None,
        )

        self.assertEqual(markdown, "![](<https://a.test/x y.png>)\n文字")

    def testMarkdownCharactersInTextAreEscaped(self):
        self.assertEqual(
            htmlToMarkdown("<p><b>粗</b> a*b_c [d]</p>", lambda _src: None),
            r"**粗** a\*b\_c \[d\]",
        )


class ProjectionContentEditTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.addCleanup(self._waitForBackgroundWrites)
        self.store = PastedImageStore(self.root / "粘贴图片")
        self.addCleanup(self.store.shutdown)
        self.markdown = True
        self.edit = ProjectionContentEdit(self.store, lambda: self.markdown)
        self.addCleanup(self.edit.deleteLater)
        self.hints = []
        self.edit.pasteHint.connect(self.hints.append)

    def _waitFor(self, predicate):
        deadline = time.monotonic() + 3
        while time.monotonic() < deadline:
            self.app.processEvents()
            if predicate():
                return
            QTest.qWait(10)
        self.fail("timed out")

    def _waitForBackgroundWrites(self):
        # 临时目录删掉之前，等后台把粘贴的图写完。
        self._waitFor(
            lambda: not any(
                thread.name.startswith("pasted-image") for thread in threading.enumerate()
            )
        )

    def _mime(self, **values):
        mime = QMimeData()
        if "text" in values:
            mime.setText(values["text"])
        if "html" in values:
            mime.setHtml(values["html"])
        if "image" in values:
            mime.setImageData(values["image"])
        if "urls" in values:
            mime.setUrls(values["urls"])
        return mime

    def _select(self, start, end):
        cursor = self.edit.textCursor()
        cursor.setPosition(start)
        cursor.setPosition(end, QTextCursor.MoveMode.KeepAnchor)
        self.edit.setTextCursor(cursor)

    def testTextGoesAtTheCursorAsPlainTextReplacingTheSelection(self):
        self.edit.setPlainText("前删掉后")
        self._select(1, 3)

        self.edit.pasteFrom(self._mime(text="中"))

        self.assertEqual(self.edit.toPlainText(), "前中后")
        self.assertEqual(self.edit.textCursor().position(), 2)
        self.edit.undo()
        self.assertEqual(self.edit.toPlainText(), "前删掉后")

    def testWithoutTappingTheBoxTextGoesAtTheStart(self):
        self.edit.setPlainText("原有")

        self.edit.pasteFrom(self._mime(text="新"))

        self.assertEqual(self.edit.toPlainText(), "新原有")

    def testCtrlVAndDropUseTheSameRules(self):
        self.edit.setPlainText("")
        QApplication.clipboard().setMimeData(
            self._mime(text="纯文字", html="<p><b>纯文字</b></p>")
        )
        self.markdown = False

        self.edit.paste()

        self.assertEqual(self.edit.toPlainText(), "纯文字")
        self.assertFalse(self.edit.acceptRichText())

    def testScreenshotBecomesAPastedImageOnItsOwnLine(self):
        self.edit.setPlainText("上一行下一行")
        self._select(3, 3)

        self.edit.pasteFrom(self._mime(image=_image()))

        lines = self.edit.toPlainText().split("\n")
        self.assertEqual(lines[0], "上一行")
        self.assertRegex(lines[1], r"^!\[\]\(粘贴图片/\d{8}-1\.png\)$")
        self.assertEqual(lines[2], "下一行")
        name = lines[1][len("![](粘贴图片/"):-1]
        self._waitFor(lambda: (self.root / "粘贴图片" / name).is_file())

    def testCopiedImageFilesAreCopiedAndOtherFilesIgnored(self):
        picture = self.root / "照片.png"
        picture.write_bytes(_pngBytes())
        document = self.root / "说明.docx"
        document.write_bytes(b"not an image")

        self.edit.pasteFrom(
            self._mime(urls=[QUrl.fromLocalFile(str(picture)), QUrl.fromLocalFile(str(document))])
        )

        self.assertRegex(self.edit.toPlainText(), r"^!\[\]\(粘贴图片/\d{8}-1\.png\)$")
        self.assertEqual(self.hints, [])

    def testCuttingAndPastingInsideTheEditorKeepsTheMarkdown(self):
        self.edit.setPlainText("**【数学】**\n- 做大册103页\n![](粘贴图片/20261129-1.png)")
        self.edit.selectAll()
        mime = self.edit.createMimeDataFromSelection()
        self.assertTrue(mime.hasHtml())
        self.edit.clear()

        self.edit.pasteFrom(mime)

        self.assertEqual(
            self.edit.toPlainText(), "**【数学】**\n- 做大册103页\n![](粘贴图片/20261129-1.png)"
        )

    def testOneUndoRemovesAPasteEvenAfterItsImagesDownloaded(self):
        self.edit.setPlainText("原文")
        self.edit.moveCursor(QTextCursor.MoveOperation.End)
        with patch.object(pasted_images, "fetchRemoteImage", return_value=_pngBytes()):
            self.edit.pasteFrom(
                self._mime(text="作业", html='<p><b>作业</b></p><img src="https://a.test/x.png">')
            )
            self._waitFor(lambda: "粘贴图片/" in self.edit.toPlainText())

        self.edit.undo()

        self.assertEqual(self.edit.toPlainText(), "原文")

    def testManyWebImagesAllDownload(self):
        html = "<p><b>图</b></p>" + "".join(
            f'<img src="https://a.test/{index}.png">' for index in range(10)
        )
        lookups = threading.BoundedSemaphore(1)

        def fetch(_url, _cancelEvent):
            # 像真的 DNS 名额一样：同时来的拿不到就失败。
            if not lookups.acquire(blocking=False):
                raise OSError("远程图片解析任务已满")
            try:
                time.sleep(0.01)
                return _pngBytes()
            finally:
                lookups.release()

        with patch.object(pasted_images, "fetchRemoteImage", side_effect=fetch):
            self.edit.pasteFrom(self._mime(text="图", html=html))
            self._waitFor(lambda: "https://" not in self.edit.toPlainText())

    def testNetworkSharesAreNeverRead(self):
        with patch.object(self.store, "copyFile") as copyFile:
            self.edit.pasteFrom(self._mime(urls=[QUrl("file://server/share/a.png")]))
            self.edit.pasteFrom(
                self._mime(text="题目", html='<p>题目</p><img src="file://server/share/b.png">')
            )

        copyFile.assert_not_called()
        self.assertEqual(self.edit.toPlainText(), "题目")

    def testDownloadedImageOnlyReplacesTheExactAddress(self):
        self.edit.setPlainText("![](https://a.test/X.png)\n![](https://a.test/x.png)")

        self.edit._onDownloaded("https://a.test/x.png", "粘贴图片/20261129-1.png")

        self.assertEqual(
            self.edit.toPlainText(),
            "![](https://a.test/X.png)\n![](粘贴图片/20261129-1.png)",
        )

    def testImagesNeedMarkdownModeFirst(self):
        self.markdown = False
        self.edit.setPlainText("原文")

        self.edit.pasteFrom(self._mime(image=_image()))

        self.assertEqual(self.edit.toPlainText(), "原文")
        self.assertEqual(len(self.hints), 1)
        self.assertIn("Markdown", self.hints[0])

    def testWebContentInPlainModePastesTheTextAndWarnsAboutImages(self):
        self.markdown = False

        self.edit.pasteFrom(
            self._mime(text="作业 看图", html='<p><b>作业</b> 看图<img src="https://a.test/x.png"></p>')
        )

        self.assertEqual(self.edit.toPlainText(), "作业 看图")
        self.assertEqual(len(self.hints), 1)

    def testWebImagesAreInsertedAsLinksThenSwappedForTheDownloadedCopy(self):
        with patch.object(pasted_images, "fetchRemoteImage", return_value=_pngBytes()):
            self.edit.pasteFrom(
                self._mime(
                    text="作业",
                    html='<p><b>作业</b></p><p><img src="https://a.test/x.png"></p>',
                )
            )
            self.assertEqual(self.edit.toPlainText(), "**作业**\n![](https://a.test/x.png)")
            self._waitFor(lambda: "粘贴图片/" in self.edit.toPlainText())

        self.assertRegex(self.edit.toPlainText(), r"^\*\*作业\*\*\n!\[\]\(粘贴图片/\d{8}-1\.png\)$")

    def testHttpWebImagesAreDownloadedToo(self):
        with patch.object(pasted_images, "fetchRemoteImage", return_value=_pngBytes()) as fetch:
            self.edit.pasteFrom(
                self._mime(text="作业", html='<p><b>作业</b></p><img src="http://a.test/x.png">')
            )
            self._waitFor(lambda: "粘贴图片/" in self.edit.toPlainText())

        self.assertEqual(fetch.call_args.args[0], "http://a.test/x.png")

    def testWordImagesAreCopiedFromTheirTemporaryFiles(self):
        temporary = self.root / "clip_image001.png"
        temporary.write_bytes(_pngBytes())

        self.edit.pasteFrom(
            self._mime(
                text="题目",
                html=f'<p>题目</p><p><img src="{QUrl.fromLocalFile(str(temporary)).toString()}"></p>',
                image=_image(),  # Word 还会附上整段内容的截图，不能当成图片贴
            )
        )

        self.assertRegex(self.edit.toPlainText(), r"^题目\n!\[\]\(粘贴图片/\d{8}-1\.png\)$")

    def testBrowserCopyImageUsesTheBitmapWithoutNetwork(self):
        with patch.object(pasted_images, "fetchRemoteImage") as fetch:
            self.edit.pasteFrom(
                self._mime(html='<img src="https://a.test/x.png">', image=_image())
            )

        fetch.assert_not_called()
        self.assertRegex(self.edit.toPlainText(), r"^!\[\]\(粘贴图片/\d{8}-1\.png\)$")

    def testNothingToPasteSaysSo(self):
        self.edit.pasteFrom(QMimeData())

        self.assertEqual(self.edit.toPlainText(), "")
        self.assertEqual(len(self.hints), 1)


class PasteButtonTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        isolateCfg(self)
        cfg.set(cfg.broadcastMarkdownEnabled, False)

    def testPasteButtonSitsRightOfImportAndPastesTheClipboard(self):
        page = BroadcastEditPage()
        self.addCleanup(page.close)
        layout = page.templateBtn.parentWidget().layout()
        buttons = [
            layout.itemAt(index).layout()
            for index in range(layout.count())
            if layout.itemAt(index).layout() is not None
        ]
        row = next(item for item in buttons if item.indexOf(page.templateBtn) >= 0)

        self.assertEqual(row.indexOf(page.pasteBtn), row.indexOf(page.templateBtn) + 1)
        self.assertEqual(page.pasteBtn.text(), "粘贴")

        QApplication.clipboard().setText("剪贴板文字")
        page.pasteBtn.click()

        self.assertEqual(page.contentInput.toPlainText(), "剪贴板文字")

    def testPasteButtonIsDisabledWhileOrganizing(self):
        page = BroadcastEditPage()
        self.addCleanup(page.close)
        page.markdownCheckBox.setChecked(True)
        page.contentInput.setPlainText("作业")

        with patch("app.view.pages.broadcast_page._AIMarkdownRequest.start"):
            page._startInlineAI()
        self.assertFalse(page.pasteBtn.isEnabled())

        page._finishInlineAI()
        self.assertTrue(page.pasteBtn.isEnabled())


class InsertImageButtonTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        isolateCfg(self)
        cfg.set(cfg.broadcastMarkdownEnabled, True)
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)

    def _page(self):
        page = BroadcastEditPage()
        self.addCleanup(page.close)
        page.pastedImages._directory = self.root / "粘贴图片"
        self.addCleanup(
            ProjectionContentEditTest._waitForBackgroundWrites, self
        )
        return page

    _waitFor = ProjectionContentEditTest._waitFor

    def testInsertImageSitsRightOfPasteAndInsertsPastedImages(self):
        page = self._page()
        page.resize(1000, 700)
        page.show()
        QApplication.processEvents()
        # 按位置比，不去取布局项：两个测试各拿一次 QLayoutItem 的包装，回收时会崩溃。
        self.assertEqual(page.insertImageBtn.y(), page.pasteBtn.y())
        self.assertLess(page.pasteBtn.x(), page.insertImageBtn.x())
        self.assertLess(page.insertImageBtn.x(), page.aiBtn.x())
        self.assertEqual(page.insertImageBtn.text(), "插入图片")
        first, second = self.root / "一.png", self.root / "二 2.png"
        for path in (first, second):
            path.write_bytes(_pngBytes())
        page.contentInput.setPlainText("作业")
        page.contentInput.moveCursor(QTextCursor.MoveOperation.End)

        with patch(
            "app.view.pages.broadcast_page.QFileDialog.getOpenFileNames",
            return_value=([str(first), str(self.root / "说明.docx"), str(second)], ""),
        ):
            page.insertImageBtn.click()

        self.assertRegex(
            page.contentInput.toPlainText(),
            r"^作业\n!\[\]\(粘贴图片/\d{8}-1\.png\)\n!\[\]\(粘贴图片/\d{8}-2\.png\)$",
        )
        page.contentInput.undo()
        self.assertEqual(page.contentInput.toPlainText(), "作业")

    def testInsertImageIsGreyInPlainTextModeAndWhileOrganizing(self):
        page = self._page()
        self.assertTrue(page.insertImageBtn.isEnabled())

        page.markdownCheckBox.setChecked(False)
        self.assertFalse(page.insertImageBtn.isEnabled())
        page.markdownCheckBox.setChecked(True)
        page.contentInput.setPlainText("作业")
        with patch("app.view.pages.broadcast_page._AIMarkdownRequest.start"):
            page._startInlineAI()
        self.assertFalse(page.insertImageBtn.isEnabled())

        page._finishInlineAI()
        self.assertTrue(page.insertImageBtn.isEnabled())
