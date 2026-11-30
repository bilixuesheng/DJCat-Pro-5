import os
import tempfile
import time
from pathlib import Path
from unittest import TestCase
from unittest.mock import patch

from PySide6.QtCore import QBuffer, QIODevice, Qt
from PySide6.QtGui import QImage
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication

from app.common import pasted_images
from app.common.pasted_images import (
    PASTED_IMAGE_PREFIX,
    PastedImageStore,
    cleanupPastedImages,
)
from app.config.paths import APP_DATA_DIR, PASTED_IMAGE_DIR


def _image(width=40, height=20):
    image = QImage(width, height, QImage.Format.Format_ARGB32)
    image.fill(Qt.GlobalColor.green)
    return image


def _imageBytes(fmt="PNG"):
    buffer = QBuffer()
    buffer.open(QIODevice.OpenModeFlag.WriteOnly)
    _image().save(buffer, fmt)
    return bytes(buffer.data())


class PastedImageStoreTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = Path(directory.name) / "粘贴图片"
        self.store = PastedImageStore(self.directory)
        self.addCleanup(self.store.shutdown)

    def _waitFor(self, predicate):
        deadline = time.monotonic() + 3
        while time.monotonic() < deadline:
            self.app.processEvents()
            if predicate():
                return
            QTest.qWait(10)
        self.fail("timed out")

    def _file(self, reference):
        self.assertTrue(reference.startswith(PASTED_IMAGE_PREFIX))
        return self.directory / reference[len(PASTED_IMAGE_PREFIX):]

    def testFolderLivesInTheAppDataDirectoryUnderItsShortName(self):
        self.assertEqual(PASTED_IMAGE_DIR.parent, APP_DATA_DIR)
        self.assertEqual(PASTED_IMAGE_PREFIX, f"{PASTED_IMAGE_DIR.name}/")

    def testSavedImagesGetDistinctShortNamesAndLandOnDisk(self):
        first = self.store.saveImage(_image())
        second = self.store.saveImage(_image())

        self.assertNotEqual(first, second)
        self.assertRegex(first, r"^粘贴图片/\d{8}-\d+\.png$")
        self._waitFor(lambda: self._file(first).is_file() and self._file(second).is_file())
        self.assertFalse(QImage(str(self._file(first))).isNull())

    def testCopiedFilesKeepTheirFormat(self):
        source = self.directory.parent / "照片.JPG"
        source.write_bytes(_imageBytes("JPG"))

        reference = self.store.copyFile(str(source))

        self.assertTrue(reference.endswith(".jpg"))
        self._waitFor(lambda: self._file(reference).is_file())
        self.assertEqual(self._file(reference).read_bytes(), source.read_bytes())

    def testDownloadedImagesReportTheirShortNameAndFailuresReportNothing(self):
        results = []
        self.store.downloaded.connect(lambda url, reference: results.append((url, reference)))
        with patch.object(pasted_images, "fetchRemoteImage", return_value=_imageBytes()):
            self.store.download("https://images.example.test/a.png")
            self._waitFor(lambda: len(results) == 1)
        with patch.object(pasted_images, "fetchRemoteImage", side_effect=OSError("offline")):
            self.store.download("https://images.example.test/b.png")
            self._waitFor(lambda: len(results) == 2)
        with patch.object(pasted_images, "fetchRemoteImage", return_value=b"<html>"):
            self.store.download("https://images.example.test/c.png")
            self._waitFor(lambda: len(results) == 3)

        url, reference = results[0]
        self.assertEqual(url, "https://images.example.test/a.png")
        self.assertTrue(self._file(reference).is_file())
        self.assertEqual(results[1], ("https://images.example.test/b.png", ""))
        self.assertEqual(results[2], ("https://images.example.test/c.png", ""))


class PastedImageCleanupTest(TestCase):
    def testRemovesOnlyOldImagesTheSnapshotNoLongerUses(self):
        with tempfile.TemporaryDirectory() as root:
            directory = Path(root) / "粘贴图片"
            directory.mkdir()
            for name in ("20261101-1.png", "20261101-2.png", "20261101-3.jpg", ".20261101-4.png.tmp"):
                (directory / name).write_bytes(b"x")
            old = time.time() - 60
            for path in directory.iterdir():
                os.utime(path, (old, old))
            (directory / "20261129-1.png").write_bytes(b"x")  # 这次启动后才粘贴的

            cleanupPastedImages(
                "**【数学】**\n![](粘贴图片/20261101-1.png)\n![](<粘贴图片/20261101-3.jpg>)",
                before=time.time() - 30,
                directory=directory,
            )

            self.assertEqual(
                sorted(path.name for path in directory.iterdir()),
                ["20261101-1.png", "20261101-3.jpg", "20261129-1.png"],
            )

    def testMissingFolderIsFine(self):
        with tempfile.TemporaryDirectory() as root:
            cleanupPastedImages("", before=time.time(), directory=Path(root) / "粘贴图片")
