"""Pasted Image: images pasted into the Projection editor, kept in the App Data Directory.

The body only carries a short reference (``粘贴图片/20261129-1.png``) that Markdown views
resolve against the App Data Directory, so a Storage Migration does not break it.
"""

import os
import queue
import shutil
import threading
import time
from pathlib import Path

from loguru import logger
from PySide6.QtCore import QBuffer, QIODevice, QObject, Signal
from PySide6.QtGui import QImage, QImageReader

from app.common.clock import calibratedNow
from app.config.paths import PASTED_IMAGE_DIR

PASTED_IMAGE_PREFIX = f"{PASTED_IMAGE_DIR.name}/"


# MainWindow 启动时就导入本模块做清理，Markdown 渲染器要等真用到时才导入。
def fetchRemoteImage(url: str, cancelEvent) -> bytes:
    from pyqt_github_markdown.blocks.image_block import fetchRemoteImage as fetch

    return fetch(url, cancelEvent)


def _decodable(data: bytes) -> bool:
    from pyqt_github_markdown.blocks.image_block import decodeImageBytes

    return decodeImageBytes(data) is not None


IMAGE_EXTENSIONS = frozenset({"png", "jpg", "jpeg", "gif", "bmp", "webp", "ico", "svg", "tif", "tiff"})


def _normalizedExtension(extension: str) -> str:
    extension = extension.lower().lstrip(".")
    return "jpg" if extension == "jpeg" else extension


def imageExtension(path: str) -> str:
    """The image extension of ``path`` ("png", "jpg"…), or "" when it isn't an image file.

    Decided by name only: the GUI thread must not open files, and a copied file that turns
    out not to be an image just shows 「无法读取图片」 in the Projection.
    """
    extension = _normalizedExtension(Path(path).suffix)
    return extension if extension in IMAGE_EXTENSIONS else ""


def _bytesFormat(data: bytes) -> str:
    buffer = QBuffer()
    buffer.setData(data)
    buffer.open(QIODevice.OpenModeFlag.ReadOnly)
    try:
        return _normalizedExtension(
            bytes(QImageReader.imageFormat(buffer)).decode("ascii", "ignore")
        )
    finally:
        buffer.close()


class PastedImageStore(QObject):
    """Saves pasted images in the background; the short name is decided on the spot."""

    downloaded = Signal(str, str)  # url, short reference ("" when the download failed)

    def __init__(self, directory: Path = PASTED_IMAGE_DIR, parent=None):
        super().__init__(parent)
        self._directory = Path(directory)
        self._lock = threading.Lock()
        self._reserved = set()
        self._cancelEvent = threading.Event()
        self._downloads = queue.Queue()
        self._downloadThread = None

    def saveImage(self, image: QImage) -> str:
        name = self._reserve("png")
        image = image.copy()  # 与剪贴板里的那份分开，后台线程里再编码

        def write(temporary: Path):
            if not image.save(str(temporary), "PNG"):
                raise OSError("无法保存图片")

        self._writeInBackground(name, write)
        return PASTED_IMAGE_PREFIX + name

    def copyFile(self, path: str) -> str:
        name = self._reserve(imageExtension(path))
        self._writeInBackground(name, lambda temporary: shutil.copyfile(path, temporary))
        return PASTED_IMAGE_PREFIX + name

    def download(self, url: str) -> None:
        # 一张一张下：远程图片的 DNS 查询名额只有几个，同时开十张会有一半当场失败。
        with self._lock:
            self._downloads.put(url)
            if self._downloadThread is None:
                self._downloadThread = threading.Thread(
                    target=self._downloadQueued, daemon=True, name="pasted-image-download"
                )
                self._downloadThread.start()

    def _downloadQueued(self) -> None:
        while not self._cancelEvent.is_set():
            with self._lock:
                try:
                    url = self._downloads.get_nowait()
                except queue.Empty:
                    self._downloadThread = None
                    return
            self._download(url)
        with self._lock:
            self._downloadThread = None

    def shutdown(self) -> None:
        self._cancelEvent.set()

    def _download(self, url: str) -> None:
        reference = ""
        try:
            data = fetchRemoteImage(url, self._cancelEvent)
            fmt = _bytesFormat(data)
            if fmt and _decodable(data):
                name = self._reserve(fmt)
                self._write(name, lambda temporary: temporary.write_bytes(data))
                reference = PASTED_IMAGE_PREFIX + name
        except Exception as error:
            logger.info("粘贴的网页图片下载失败 {}: {}", url, error)
        if self._cancelEvent.is_set():
            return
        try:
            self.downloaded.emit(url, reference)
        except RuntimeError:
            pass

    def _reserve(self, extension: str) -> str:
        day = calibratedNow().strftime("%Y%m%d")
        with self._lock:
            number = 1
            while True:
                name = f"{day}-{number}.{extension}"
                if name not in self._reserved and not (self._directory / name).exists():
                    self._reserved.add(name)
                    return name
                number += 1

    def _writeInBackground(self, name: str, write) -> None:
        def run():
            try:
                self._write(name, write)
            except Exception as error:
                logger.warning("无法保存粘贴的图片 {}: {}", name, error)

        threading.Thread(target=run, daemon=True, name="pasted-image-save").start()

    def _write(self, name: str, write) -> None:
        self._directory.mkdir(parents=True, exist_ok=True)
        # 先写到隐藏的临时文件再改名，投送不会读到写了一半的图。
        temporary = self._directory / f".{name}.tmp"
        try:
            write(temporary)
            os.replace(temporary, self._directory / name)
        finally:
            temporary.unlink(missing_ok=True)


def cleanupPastedImages(
    referencedText: str, before: float, directory: Path = PASTED_IMAGE_DIR
) -> None:
    """Delete Pasted Images older than ``before`` that ``referencedText`` no longer uses."""
    try:
        entries = list(Path(directory).iterdir())
    except OSError:
        return
    for path in entries:
        try:
            if not path.is_file() or path.stat().st_mtime >= before:
                continue
            if PASTED_IMAGE_PREFIX + path.name in referencedText:
                continue
            path.unlink()
        except OSError as error:
            logger.warning("无法删除不再使用的粘贴图片 {}: {}", path, error)
