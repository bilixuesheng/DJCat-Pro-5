import os
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import Mock, patch

import requests

from PySide6.QtCore import QAbstractAnimation, QEvent, QRect, QSize
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication
from qfluentwidgets import PrimaryPushButton
from shiboken6 import delete

from app.common import update_download as updateDownloadModule
from app.common.update_download import (
    DOWNLOAD_RETRY_COUNT,
    DownloadCanceled,
    DownloadSegment,
    INITIAL_THREAD_COUNT,
    MAX_RETRIES,
    MIN_REASSIGN_SIZE,
    SMART_THREAD_STEP,
    SmartAccelerationController,
    UpdateDownloadWorker,
    clearUpdateDirectory,
    restoreUpdaterBinary,
    takeUpdateFailure,
    validateClientUpdateZip,
)
from app.config.cfg import cfg
from app.config.paths import APP_DIR
from app.config.constants import (
    DOWNLOAD_URL,
    PREVIEW_UPDATE_API,
    UPDATE_API,
    normalizeReleaseVersion,
)
from app.view.components.update_toast import UpdateToast
from app.view.pages.setting_page import SettingPage
from app.view.windows.main_window import (
    InstallerLaunchDialog,
    MainWindow,
    UpdateWorker,
)


def downloadWorker(url, target, **kwargs):
    kwargs.setdefault("validator", lambda _path: None)
    return UpdateDownloadWorker(url, target, **kwargs)


class FakeResponse:
    def __init__(
        self,
        chunks,
        contentLength=None,
        statusCode=200,
        headers=None,
        url=DOWNLOAD_URL,
    ):
        self.chunks = chunks
        self.headers = dict(headers or {})
        if contentLength is not None:
            self.headers["Content-Length"] = str(contentLength)
        self.status_code = statusCode
        self.url = url
        self.closed = False

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()

    def raise_for_status(self):
        if self.status_code >= 400:
            raise RuntimeError(f"HTTP {self.status_code}")

    def iter_content(self, chunk_size):
        self.chunkSize = chunk_size
        yield from self.chunks

    def close(self):
        self.closed = True


class SignalStub:
    def __init__(self):
        self.callbacks = []

    def connect(self, callback):
        self.callbacks.append(callback)

    def emit(self, *args):
        for callback in tuple(self.callbacks):
            callback(*args)


class LayoutStub:
    def addSpacing(self, _):
        pass


class InfoBarStub:
    instances = []

    def __init__(self, *_, **__):
        self.widgetLayout = LayoutStub()
        self.destroyed = SignalStub()
        self.widgets = []
        self.closed = False
        self.shown = False
        self.instances.append(self)

    def addWidget(self, widget):
        self.widgets.append(widget)

    def close(self):
        self.closed = True

    def show(self):
        self.shown = True

    @classmethod
    def info(cls, *args, **kwargs):
        infoBar = cls(*args, **kwargs)
        infoBar.show()
        return infoBar


class ButtonStub:
    def __init__(self, *_, **__):
        self.clicked = SignalStub()


class DownloadWorkerStub:
    def __init__(self, url, targetPath):
        self.url = url
        self.targetPath = targetPath
        self.progressChanged = SignalStub()
        self.retrying = SignalStub()
        self.finished = SignalStub()
        self.canceled = False
        self.deleted = False

    def run(self):
        pass

    def cancel(self):
        self.canceled = True

    def deleteLater(self):
        self.deleted = True


class ThreadStub:
    def __init__(self, target, daemon):
        self.target = target
        self.daemon = daemon
        self.started = False

    def start(self):
        self.started = True


class InlineThreadStub:
    """Runs the worker on the calling thread.

    `UpdateApplyWorker` emits `finished` as a Qt signal, so running it inline
    drives `_onUpdateApplyFinished` synchronously and the whole apply path can
    be asserted without a real thread. A stub that only records `start()` would
    leave the worker unrun and test nothing.
    """

    instances = []

    def __init__(self, target=None, daemon=None, **_kwargs):
        self.target = target
        self.daemon = daemon
        self.started = False
        InlineThreadStub.instances.append(self)

    def start(self):
        self.started = True
        if self.target is not None:
            self.target()


class InstallerLaunchDialogStub:
    def __init__(self):
        self.shown = False
        self.finished = False

    def show(self):
        self.shown = True

    def finish(self):
        self.finished = True


class UpdateDownloadTest(TestCase):
    def testStartupCleanupRemovesAllUpdateDirectoryContents(self):
        with tempfile.TemporaryDirectory() as tempDir:
            updateDir = Path(tempDir) / "Updata"
            nestedDir = updateDir / "nested"
            nestedDir.mkdir(parents=True)
            (updateDir / "old.exe").write_bytes(b"old")
            (nestedDir / "partial.tmp").write_bytes(b"partial")

            clearUpdateDirectory(updateDir)

            self.assertTrue(updateDir.is_dir())
            self.assertEqual(list(updateDir.iterdir()), [])

    def _clientZip(self, directory, entries):
        import zipfile

        path = Path(directory) / "DJCat-Pro.zip"
        with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
            for name, payload in entries.items():
                archive.writestr(name, payload)
        return path

    def testClientUpdateAcceptsTheReleaseZip(self):
        with tempfile.TemporaryDirectory() as tempDir:
            path = self._clientZip(
                tempDir, {"djcat.exe": b"MZ", "updater.exe": b"MZ", "a/b.dll": b"x"}
            )
            validateClientUpdateZip(path)

    def testClientUpdateAcceptsASingleTopLevelFolder(self):
        with tempfile.TemporaryDirectory() as tempDir:
            path = self._clientZip(
                tempDir, {"DJCat-Pro-5/djcat.exe": b"MZ", "DJCat-Pro-5/x.dll": b"x"}
            )
            validateClientUpdateZip(path)

    def testClientUpdateRejectsTheOldInstallerExe(self):
        with tempfile.TemporaryDirectory() as tempDir:
            path = Path(tempDir) / "DJCat-Pro.zip"
            path.write_bytes(b"MZ" + b"\0" * 64)
            with self.assertRaises(ValueError):
                validateClientUpdateZip(path)

    def testClientUpdateRejectsAZipWithoutTheClient(self):
        with tempfile.TemporaryDirectory() as tempDir:
            path = self._clientZip(tempDir, {"readme.txt": b"hi"})
            with self.assertRaises(ValueError):
                validateClientUpdateZip(path)

    def testClientUpdateRejectsATruncatedZip(self):
        with tempfile.TemporaryDirectory() as tempDir:
            path = self._clientZip(tempDir, {"djcat.exe": b"MZ" * 50_000})
            data = path.read_bytes()
            path.write_bytes(data[: len(data) // 2])
            with self.assertRaises(ValueError):
                validateClientUpdateZip(path)

    def testClientUpdateRejectsACorruptedMember(self):
        with tempfile.TemporaryDirectory() as tempDir:
            import zipfile

            path = Path(tempDir) / "DJCat-Pro.zip"
            # 不压缩，负载原样落在文件里，改一个字节只坏 CRC、不坏目录。
            with zipfile.ZipFile(path, "w", zipfile.ZIP_STORED) as archive:
                archive.writestr("djcat.exe", b"MZ" + b"A" * 4096)
            data = bytearray(path.read_bytes())
            data[data.index(b"AAAA") + 10] ^= 0xFF
            path.write_bytes(bytes(data))
            with self.assertRaises(ValueError):
                validateClientUpdateZip(path)

    def testStartupReadsAndClearsTheUpdaterFailureMarker(self):
        with tempfile.TemporaryDirectory() as tempDir:
            appDir = Path(tempDir)
            # 更新器写的是带 BOM 的 UTF-8，第二行是日志路径。
            (appDir / "update-failed.txt").write_text(
                "更新安装失败，已保留原版本\nC:\\Temp\\updater.log\n",
                encoding="utf-8-sig",
            )

            self.assertEqual(
                takeUpdateFailure(appDir), "更新安装失败，已保留原版本"
            )
            # 只提示一次，读完即清。
            self.assertFalse((appDir / "update-failed.txt").exists())
            self.assertEqual(takeUpdateFailure(appDir), "")

    def testStartupReportsNoFailureWhenTheUpdateLanded(self):
        with tempfile.TemporaryDirectory() as tempDir:
            self.assertEqual(takeUpdateFailure(Path(tempDir)), "")

    def testStartupDropsTheUpdaterBackupWhenTheUpdaterSurvived(self):
        with tempfile.TemporaryDirectory() as tempDir:
            appDir = Path(tempDir)
            (appDir / "updater.exe").write_bytes(b"new")
            (appDir / "updater.exe.old").write_bytes(b"old")

            self.assertFalse(restoreUpdaterBinary(appDir))

            self.assertEqual((appDir / "updater.exe").read_bytes(), b"new")
            self.assertFalse((appDir / "updater.exe.old").exists())

    def testStartupPromotesTheBackupWhenTheUpdaterIsGone(self):
        with tempfile.TemporaryDirectory() as tempDir:
            appDir = Path(tempDir)
            # 更新器改名后复制失败留下的状态：只剩备份。
            (appDir / "updater.exe.old").write_bytes(b"old")

            self.assertTrue(restoreUpdaterBinary(appDir))

            # 无条件删掉备份会让程序目录一个更新器都不剩，之后每次更新都失败。
            self.assertEqual((appDir / "updater.exe").read_bytes(), b"old")
            self.assertFalse((appDir / "updater.exe.old").exists())

    def testStartupIgnoresAMissingUpdaterBackup(self):
        with tempfile.TemporaryDirectory() as tempDir:
            appDir = Path(tempDir)
            (appDir / "updater.exe").write_bytes(b"new")

            self.assertFalse(restoreUpdaterBinary(appDir))

            self.assertEqual((appDir / "updater.exe").read_bytes(), b"new")

    def testStartupCleanupDoesNotFailWhenInstallerStillLocksAFile(self):
        with tempfile.TemporaryDirectory() as tempDir:
            updateDir = Path(tempDir) / "Updata"
            updateDir.mkdir()
            locked = updateDir / "DJCat-Pro.exe"
            locked.write_bytes(b"MZ")

            with patch.object(Path, "unlink", side_effect=PermissionError):
                failed = clearUpdateDirectory(updateDir)

            self.assertEqual(failed, [locked])
            self.assertTrue(locked.exists())

    def testDeclaredOversizedDownloadIsRejectedBeforeAllocation(self):
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
                maxBytes=1024,
            )
            with (
                patch.object(
                    worker,
                    "_probeDownload",
                    return_value=(DOWNLOAD_URL, 1025, True),
                ),
                patch.object(worker, "_downloadRanged") as ranged,
                self.assertRaisesRegex(OSError, "安全大小限制"),
            ):
                worker._downloadAttempt()

            ranged.assert_not_called()

    def testDownloadedFileMustMatchExpectedSha256(self):
        with tempfile.TemporaryDirectory() as tempDir:
            path = Path(tempDir) / "update.exe.part"
            path.write_bytes(b"MZ-test")
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
                expectedSha256="0" * 64,
            )

            with self.assertRaisesRegex(OSError, "SHA-256"):
                worker._validateChecksum(path)

    def testCancelDuringValidatorDoesNotPublishDownloadedFile(self):
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )

            def download(_url, _total):
                worker.partialPath.write_bytes(b"MZ")

            worker.validator = lambda _path: worker.cancel()
            with (
                patch.object(
                    worker,
                    "_probeDownload",
                    return_value=(DOWNLOAD_URL, 2, False),
                ),
                patch.object(worker, "_downloadSingle", side_effect=download),
                self.assertRaises(DownloadCanceled),
            ):
                worker._downloadAttempt()

            self.assertFalse(worker.targetPath.exists())

    def testUnknownLengthDownloadStopsAtSizeLimit(self):
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
                maxBytes=4,
            )
            response = FakeResponse([b"MZ12", b"3"], contentLength=0)
            with (
                patch(
                    "app.common.update_download.requests.get",
                    return_value=response,
                ),
                self.assertRaisesRegex(OSError, "安全大小限制"),
            ):
                worker._downloadSingle(DOWNLOAD_URL, 0)

            self.assertEqual(worker.partialPath.read_bytes(), b"MZ12")

    def testDownloadUsesBucketExeAndAtomicallyStoresValidInstaller(self):
        content = b"MZ" + b"installer-data"
        probe = FakeResponse([], len(content))
        response = FakeResponse([content[:4], content[4:]], len(content))

        with tempfile.TemporaryDirectory() as tempDir:
            target = Path(tempDir) / "Updata" / "DJCat-Pro.exe"
            worker = downloadWorker(DOWNLOAD_URL, target)
            progress = []
            results = []
            worker.progressChanged.connect(lambda *args: progress.append(args))
            worker.finished.connect(lambda *args: results.append(args))

            with patch(
                "app.common.update_download.requests.get",
                side_effect=[probe, response],
            ) as get:
                worker.run()

            self.assertEqual(target.read_bytes(), content)
            self.assertFalse(target.with_suffix(".exe.part").exists())
            self.assertEqual(results, [(str(target), "", False)])
            self.assertEqual(progress[-1][:2], (len(content), len(content)))
            self.assertEqual(progress[-1][3], 1)
            self.assertEqual(get.call_count, 2)
            self.assertEqual(
                get.call_args_list[0].kwargs["headers"]["Range"],
                "bytes=1-1",
            )
            self.assertTrue(DOWNLOAD_URL.endswith("/DJCat-Pro.zip"))

    def testWholeDownloadRetriesThreeTimesBeforeSucceeding(self):
        content = b"MZ" + b"installer-data"
        probe = FakeResponse([], len(content))
        response = FakeResponse([content], len(content))

        with tempfile.TemporaryDirectory() as tempDir:
            target = Path(tempDir) / "Updata" / "DJCat-Pro.exe"
            worker = downloadWorker(DOWNLOAD_URL, target)
            retries = []
            results = []
            worker.retrying.connect(lambda *args: retries.append(args))
            worker.finished.connect(lambda *args: results.append(args))

            with (
                patch(
                    "app.common.update_download.requests.get",
                    side_effect=[
                        requests.ConnectionError("temporary")
                        for _ in range(DOWNLOAD_RETRY_COUNT)
                    ]
                    + [probe, response],
                ) as get,
                patch.object(worker._cancelEvent, "wait", return_value=False),
            ):
                worker.run()

            self.assertEqual(target.read_bytes(), content)
            self.assertEqual(results, [(str(target), "", False)])
            self.assertEqual(
                [retry[:2] for retry in retries],
                [(1, 3), (2, 3), (3, 3)],
            )
            self.assertEqual(get.call_count, 5)

    def testCanceledDownloadDeletesPartialAndFinalFilesBeforeFinishing(self):
        with tempfile.TemporaryDirectory() as tempDir:
            target = Path(tempDir) / "Updata" / "DJCat-Pro.exe"
            worker = downloadWorker(DOWNLOAD_URL, target)

            def chunks():
                yield b"MZ-partial"
                worker.cancel()
                yield b"must-not-be-written"

            response = FakeResponse(chunks())
            probe = FakeResponse([], contentLength=100)
            results = []
            worker.finished.connect(
                lambda *args: results.append(
                    (args, target.exists(), worker.partialPath.exists())
                )
            )

            with patch(
                "app.common.update_download.requests.get",
                side_effect=[probe, response],
            ):
                worker.run()

            self.assertEqual(results, [(('', '', True), False, False)])
            self.assertTrue(response.closed)

    def testDefaultRangeDownloadUsesEightWorkers(self):
        content = b"MZ" + bytes((index % 251 for index in range(2 * 1024 * 1024)))
        state = {"active": 0, "maxActive": 0, "ranges": []}
        stateLock = threading.Lock()

        class RangeHandler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def do_GET(self):
                rangeHeader = self.headers.get("Range")
                if not rangeHeader:
                    self.send_response(200)
                    self.send_header("Content-Length", str(len(content)))
                    self.send_header("Connection", "close")
                    self.end_headers()
                    self.wfile.write(content)
                    return

                startText, endText = rangeHeader.removeprefix("bytes=").split("-")
                start = int(startText)
                end = int(endText) if endText else len(content) - 1
                end = min(end, len(content) - 1)
                body = content[start : end + 1]

                with stateLock:
                    state["active"] += 1
                    state["maxActive"] = max(state["maxActive"], state["active"])
                    state["ranges"].append((start, end))
                try:
                    time.sleep(0.03)
                    self.send_response(206)
                    self.send_header(
                        "Content-Range",
                        f"bytes {start}-{end}/{len(content)}",
                    )
                    self.send_header("Content-Length", str(len(body)))
                    self.send_header("Accept-Ranges", "bytes")
                    self.send_header("Connection", "close")
                    self.end_headers()
                    self.wfile.write(body)
                finally:
                    with stateLock:
                        state["active"] -= 1

            def log_message(self, *_):
                pass

        server = ThreadingHTTPServer(("127.0.0.1", 0), RangeHandler)
        serverThread = threading.Thread(target=server.serve_forever, daemon=True)
        serverThread.start()
        try:
            with tempfile.TemporaryDirectory() as tempDir:
                target = Path(tempDir) / "Updata" / "DJCat-Pro.exe"
                url = f"http://127.0.0.1:{server.server_port}/DJCat-Pro.exe"
                worker = downloadWorker(url, target)
                results = []
                worker.finished.connect(lambda *args: results.append(args))

                # 本地测试服务器只有 HTTP。
                with patch.object(
                    updateDownloadModule, "isHttpsResponseChain", return_value=True
                ):
                    worker.run()

                self.assertEqual(target.read_bytes(), content)
                self.assertEqual(results, [(str(target), "", False)])
        finally:
            server.shutdown()
            server.server_close()
            serverThread.join(timeout=2)

        dataRanges = [item for item in state["ranges"] if item != (1, 1)]
        self.assertEqual(INITIAL_THREAD_COUNT, 8)
        self.assertGreaterEqual(len(dataRanges), INITIAL_THREAD_COUNT)
        self.assertGreater(state["maxActive"], 1)

    def testConcurrentDownloadsShareAGlobalWorkerLimit(self):
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )
            gate = threading.Event()
            saturated = threading.Event()
            state = {"active": 0, "peak": 0}
            stateLock = threading.Lock()
            errors = []

            def downloadSegment(_url, segment):
                with stateLock:
                    state["active"] += 1
                    state["peak"] = max(state["peak"], state["active"])
                    if state["active"] >= 2:
                        saturated.set()
                try:
                    gate.wait(1)
                    with segment.lock:
                        received = segment.remainingBytes
                        segment.receivedBytes += received
                    with worker._progressLock:
                        worker._downloaded += received
                finally:
                    with stateLock:
                        state["active"] -= 1

            def run():
                try:
                    worker._downloadRanged(DOWNLOAD_URL, 32)
                except Exception as error:
                    errors.append(error)

            with (
                patch.object(
                    updateDownloadModule,
                    "_DOWNLOAD_THREAD_SLOTS",
                    threading.BoundedSemaphore(2),
                    create=True,
                ),
                patch.object(
                    worker,
                    "_downloadSegment",
                    side_effect=downloadSegment,
                ),
            ):
                thread = threading.Thread(target=run)
                thread.start()
                self.assertTrue(saturated.wait(1))
                time.sleep(0.05)
                self.assertLessEqual(state["peak"], 2)
                gate.set()
                thread.join(3)

            self.assertFalse(thread.is_alive())
            self.assertEqual(errors, [])
            self.assertEqual(worker._downloaded, 32)

    def testRangeChunksDoNotFloodProgressSignalQueue(self):
        chunks = [b"x" * 64 for _ in range(200)]
        total = sum(map(len, chunks))
        response = FakeResponse(
            chunks,
            statusCode=206,
            headers={"Content-Range": f"bytes 0-{total - 1}/{total}"},
        )

        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )
            segment = DownloadSegment(0, 0, total - 1)
            worker._segments = [segment]
            worker._activeWorkers = 1
            worker.partialPath.touch()
            with worker.partialPath.open("r+b") as file:
                file.truncate(total)
            progress = []
            worker.progressChanged.connect(lambda *args: progress.append(args))

            with patch("app.common.update_download.requests.get", return_value=response):
                worker._downloadSegment(DOWNLOAD_URL, segment)

        self.assertLess(len(progress), len(chunks) // 10)
        self.assertEqual(progress[-1][:2], (total, total))

    def testEmptyPartialRangeResponseStopsAfterBoundedRetries(self):
        responses = [
            FakeResponse(
                [],
                statusCode=206,
                headers={"Content-Range": "bytes 0-9/10"},
            )
            for _ in range(MAX_RETRIES)
        ]
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )
            worker.partialPath.touch()
            worker.partialPath.write_bytes(b"\0" * 10)
            segment = DownloadSegment(0, 0, 9)
            with (
                patch(
                    "app.common.update_download.requests.get",
                    side_effect=responses,
                ) as get,
                patch.object(worker._cancelEvent, "wait", return_value=False),
            ):
                with self.assertRaisesRegex(OSError, "分段下载响应不完整"):
                    worker._downloadSegment(DOWNLOAD_URL, segment)

        self.assertEqual(get.call_count, MAX_RETRIES)
        self.assertTrue(all(response.closed for response in responses))

    def testEveryDownloadResponseMustRemainHttps(self):
        insecureUrl = "http://example.test/update.exe"
        single = FakeResponse([b"MZ"], contentLength=2, url=insecureUrl)
        ranged = FakeResponse(
            [b"MZ"],
            statusCode=206,
            headers={"Content-Range": "bytes 0-1/2"},
            url=insecureUrl,
        )
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )
            worker.partialPath.touch()
            worker.partialPath.write_bytes(b"\0\0")
            with patch(
                "app.common.update_download.requests.get",
                side_effect=[single, ranged],
            ):
                with self.assertRaisesRegex(OSError, "必须保持 HTTPS"):
                    worker._downloadSingle(DOWNLOAD_URL, 2)
                with self.assertRaisesRegex(OSError, "必须保持 HTTPS"):
                    worker._downloadSegment(
                        DOWNLOAD_URL,
                        DownloadSegment(0, 0, 1),
                    )

        self.assertTrue(single.closed)
        self.assertTrue(ranged.closed)

    def testDownloadRejectsHttpInIntermediateRedirect(self):
        response = FakeResponse([b"MZ"], contentLength=2)
        response.history = [Mock(url="http://mirror.example.test/update.exe")]
        with tempfile.TemporaryDirectory() as tempDir:
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )
            with patch(
                "app.common.update_download.requests.get",
                return_value=response,
            ):
                with self.assertRaisesRegex(OSError, "必须保持 HTTPS"):
                    worker._downloadSingle(DOWNLOAD_URL, 2)

        self.assertTrue(response.closed)

    def testSmartAccelerationMatchesCloudGhostPolicy(self):
        controller = SmartAccelerationController()

        additions = [
            controller.sample(1_000_000, 32, second)
            for second in range(1, 6)
        ]

        self.assertEqual(additions[-1], SMART_THREAD_STEP)
        self.assertFalse(controller.disabled)

        controller.sample(1_000_000, 36, 11)
        self.assertTrue(controller.disabled)

    def testCancelWaitsForOpenPartialFileBeforeFinishing(self):
        with tempfile.TemporaryDirectory() as tempDir:
            app = QApplication.instance()
            worker = downloadWorker(
                DOWNLOAD_URL,
                Path(tempDir) / "update.exe",
            )
            started = threading.Event()
            release = threading.Event()
            errors = []
            results = []

            def blockedSegment(_url, _segment):
                with worker.partialPath.open("r+b"):
                    started.set()
                    release.wait(2)

            worker.finished.connect(lambda *args: results.append(args))

            with (
                patch("app.common.update_download.INITIAL_THREAD_COUNT", 1),
                patch.object(
                    worker,
                    "_probeDownload",
                    return_value=(DOWNLOAD_URL, 1024, True),
                ),
                patch.object(worker, "_downloadSegment", side_effect=blockedSegment),
            ):
                thread = threading.Thread(
                    target=lambda: self._captureError(
                        errors,
                        worker.run,
                    )
                )
                try:
                    thread.start()
                    self.assertTrue(started.wait(1))
                    worker.cancel()
                    thread.join(0.4)
                    self.assertTrue(thread.is_alive())
                    self.assertEqual(results, [])
                    self.assertEqual(errors, [])
                finally:
                    release.set()
                    thread.join(2)
                    app.processEvents()

            self.assertFalse(thread.is_alive())
            self.assertEqual(errors, [])
            self.assertEqual(results, [("", "", True)])
            self.assertFalse(worker.partialPath.exists())

    @staticmethod
    def _captureError(errors, callback, *args):
        try:
            callback(*args)
        except Exception as error:
            errors.append(error)

    def testSlowestSegmentSplitKeepsCompleteNonOverlappingCoverage(self):
        worker = downloadWorker(DOWNLOAD_URL, Path("DJCat-Pro.exe"))
        total = 64 * 1024 * 1024
        worker._segments = worker._buildSegments(total, INITIAL_THREAD_COUNT)

        newSegment = worker._splitSlowest()

        self.assertIsNotNone(newSegment)
        self.assertEqual(MIN_REASSIGN_SIZE, 64 * 1024)
        ordered = sorted(worker._segments, key=lambda segment: segment.start)
        self.assertEqual(ordered[0].start, 0)
        self.assertEqual(ordered[-1].end, total - 1)
        for left, right in zip(ordered, ordered[1:]):
            self.assertEqual(left.end + 1, right.start)


class UpdateWindowLifecycleTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        self.quotaPatcher = patch.object(SettingPage, "_refreshAIQuota")
        self.quotaPatcher.start()
        with (
            patch.object(MainWindow, "_startMachineRegistration"),
            patch.object(MainWindow, "checkForUpdates"),
            patch("app.view.windows.main_window.SystemTrayIcon"),
        ):
            self.window = MainWindow(isSilent=True)

    def tearDown(self):
        self.window.tray = None
        self.window._shutdownResources()
        self.window.deleteLater()
        QApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
        self.app.processEvents()
        self.quotaPatcher.stop()

    def testClickingDownloadClosesVersionBarAndStartsUpdateToast(self):
        InfoBarStub.instances.clear()
        self.window.show()
        self.app.processEvents()
        worker = DownloadWorkerStub("", Path())
        thread = ThreadStub(lambda: None, True)

        with (
            patch("app.view.windows.main_window.InfoBar", InfoBarStub),
            patch("app.view.windows.main_window.PrimaryPushButton", ButtonStub),
            patch("app.view.windows.main_window.PushButton", ButtonStub),
            patch(
                "app.view.windows.main_window.UpdateDownloadWorker",
                return_value=worker,
            ) as workerFactory,
            patch(
                "app.view.windows.main_window.threading.Thread",
                return_value=thread,
            ),
        ):
            self.window._onUpdateChecked(
                [{"latest_version": "9999.0.0", "update_note": "note"}],
                "",
                False,
            )
            versionBar = InfoBarStub.instances[-1]
            versionBar.widgets[0].clicked.emit()
            toast = self.window._updateToast
            self.assertIsInstance(toast, UpdateToast)
            self.assertIsNone(toast._progress)
            self._finishToastSlideIn(toast)
            firstGeometry = toast.geometry()
            worker.progressChanged.emit(50, 100, 1024, 32)
            QTest.qWait(120)
            self.app.processEvents()
            self.assertEqual(toast._progress, 50)
            worker.retrying.emit(1, 3, "temporary")
            self.assertIn("正在重试 1/3", toast.contentLabel.text())
            self.assertIsNone(toast._progress)
            worker.progressChanged.emit(60, 100, 2048, 32)
            QTest.qWait(120)
            self.app.processEvents()

        self.assertTrue(versionBar.closed)
        self.assertEqual(self.window._updateInfoBars, [])
        self.assertTrue(thread.started)
        self.assertIs(self.window._updateToast, toast)
        self.assertTrue(toast.isVisible())
        self.assertTrue(toast.closeButton.isHidden())
        self.assertIn("v9999.0.0", toast.titleLabel.text())
        self.assertIn("60%", toast.contentLabel.text())
        self.assertNotIn("线程", toast.contentLabel.text())
        self.assertEqual(toast._progress, 60)
        self.assertEqual(toast.geometry(), firstGeometry)
        self.assertEqual(
            toast.x() + toast.width(),
            self.window.width() - 24,
        )
        workerFactory.assert_called_once()
        self.assertEqual(workerFactory.call_args.args[0], DOWNLOAD_URL)
        self.assertIs(
            workerFactory.call_args.kwargs.get("validator"),
            validateClientUpdateZip,
        )
        self.assertEqual(workerFactory.call_args.kwargs["maxBytes"], 1024**3)

    def testUpdateAlwaysUsesBucketInstaller(self):
        worker = DownloadWorkerStub("", Path())
        thread = ThreadStub(lambda: None, True)
        with (
            patch(
                "app.view.windows.main_window.UpdateDownloadWorker",
                return_value=worker,
            ) as workerFactory,
            patch(
                "app.view.windows.main_window.threading.Thread",
                return_value=thread,
            ),
        ):
            self.window._startUpdateDownload("5.0.0-pre.22")

        self.assertEqual(workerFactory.call_args.args[0], DOWNLOAD_URL)

    @staticmethod
    def _finishToastSlideIn(toast):
        # 直接把 InfoBarManager 的滑入动画拨到终点：整套测试里前面的托盘用例会让全局动画
        # 驱动停摆，按真实时间等永远等不到。
        slide = toast.property("slideAni")
        if slide is not None and slide.state() == QAbstractAnimation.State.Running:
            slide.setCurrentTime(slide.duration())

    def _startStubbedDownload(self, version="9999.0.0"):
        worker = DownloadWorkerStub("", Path())
        with (
            patch(
                "app.view.windows.main_window.UpdateDownloadWorker",
                return_value=worker,
            ),
            patch(
                "app.view.windows.main_window.threading.Thread",
                return_value=ThreadStub(lambda: None, True),
            ),
        ):
            self.window._startUpdateDownload(version)
        return worker

    def testDownloadFailureTurnsTheSameToastIntoRetry(self):
        self.window.show()
        worker = self._startStubbedDownload()
        toast = self.window._updateToast

        with patch("app.view.windows.main_window.InfoBar.error") as showError:
            worker.finished.emit("", "HTTP 503", False)

        showError.assert_not_called()
        self.assertIs(self.window._updateToast, toast)
        self.assertEqual(toast.titleLabel.text(), "更新下载失败")
        self.assertEqual(toast.contentLabel.text(), "HTTP 503")
        self.assertFalse(toast.retryButton.isHidden())
        self.assertTrue(toast.installButton.isHidden())
        self.assertFalse(toast.closeButton.isHidden())

        with (
            patch(
                "app.view.windows.main_window.UpdateDownloadWorker",
                return_value=DownloadWorkerStub("", Path()),
            ) as workerFactory,
            patch(
                "app.view.windows.main_window.threading.Thread",
                return_value=ThreadStub(lambda: None, True),
            ),
        ):
            toast.retryButton.click()

        workerFactory.assert_called_once()
        self.assertIs(self.window._updateToast, toast)
        self.assertIn("v9999.0.0", toast.titleLabel.text())
        self.assertTrue(toast.closeButton.isHidden())
        self.assertTrue(toast._buttonBox.isHidden())
        self.assertIsNone(toast._progress)

    def testInstallButtonAppliesTheDownloadedPackage(self):
        self.window.show()
        worker = self._startStubbedDownload()
        toast = self.window._updateToast
        zipPath = Path(tempfile.gettempdir()) / "DJCat-Pro-update.zip"
        worker.finished.emit(str(zipPath), "", False)

        self.assertFalse(toast.installButton.isHidden())
        self.assertFalse(toast.laterButton.isHidden())
        self.assertTrue(toast.retryButton.isHidden())
        self.assertFalse(toast.closeButton.isHidden())
        # 源码运行时程序目录就是仓库，venv 的 python.exe 启动器就在里面，不替换会弹出确认框卡住。
        with (
            patch("app.view.windows.main_window.processesUnder", return_value=[]),
            patch.object(self.window, "_applyUpdate") as applyUpdate,
        ):
            toast.installButton.click()

        applyUpdate.assert_called_once_with(zipPath)

    def testProgramsRunningFromTheProgramDirectoryAreConfirmedBeforeInstalling(self):
        # 便携模式下 Installed Application 就装在程序目录里，开着时更新器换不了程序目录。
        self.window._downloadedUpdateZip = Path(tempfile.gettempdir()) / "update.zip"
        board = Path("DJCatPro") / "Program" / "Board" / "board.exe"
        for accepted in (False, True):
            with (
                self.subTest(accepted=accepted),
                patch(
                    "app.view.windows.main_window.processesUnder",
                    return_value=[(41, board), (42, board)],
                ) as running,
                patch("app.view.windows.main_window.MessageBox") as box,
                patch.object(self.window, "_applyUpdate") as applyUpdate,
            ):
                box.return_value.exec.return_value = accepted
                self.window._installDownloadedUpdate()

            running.assert_called_once_with(APP_DIR)
            content = box.call_args.args[1]
            self.assertEqual(content.count("board.exe"), 1)
            self.assertIn("强制关闭", content)
            self.assertEqual(applyUpdate.called, accepted)

    def testNothingToConfirmWhenNoProgramRunsFromTheProgramDirectory(self):
        self.window._downloadedUpdateZip = Path(tempfile.gettempdir()) / "update.zip"
        with (
            patch("app.view.windows.main_window.processesUnder", return_value=[]),
            patch("app.view.windows.main_window.MessageBox") as box,
            patch.object(self.window, "_applyUpdate") as applyUpdate,
        ):
            self.window._installDownloadedUpdate()

        box.assert_not_called()
        applyUpdate.assert_called_once_with(self.window._downloadedUpdateZip)

    def testMissingPackageTurnsToastIntoRetry(self):
        self.window.show()
        self.window._downloadVersion = "9999.0.0"
        missing = Path(tempfile.gettempdir()) / "missing-DJCat-Pro-update.zip"
        self.assertFalse(missing.exists())

        self.window._applyUpdate(missing)

        toast = self.window._updateToast
        self.assertEqual(toast.titleLabel.text(), "无法安装更新")
        self.assertFalse(toast.retryButton.isHidden())
        self.assertIsNone(self.window._updateApplyWorker)

    def testSameVersionCheckDoesNotStackOnTheUpdateToast(self):
        self.window.show()
        worker = self._startStubbedDownload("9999.0.0")
        same = [{"latest_version": "9999.0.0", "update_note": "note"}]
        other = [{"latest_version": "9999.1.0", "update_note": "note"}]

        # 下载着的时候，别的版本点「下载更新」也没反应，一样不弹。
        for releases in (same, other):
            self.window._onUpdateChecked(releases, "", True)
            self.assertEqual(self.window._updateInfoBars, [])

        worker.finished.emit(str(Path(tempfile.gettempdir()) / "update.zip"), "", False)
        self.window._onUpdateChecked(same, "", True)
        self.assertEqual(self.window._updateInfoBars, [])
        self.window._onUpdateChecked(same + other, "", True)
        self.assertEqual(self._offeredVersions(), ["9999.1.0"])

    def _offeredVersions(self):
        """右下角的「检测到新版本」，从上到下。"""
        bars = sorted(self.window._updateInfoBars, key=lambda bar: bar.y())
        return [bar.title.rpartition(" v")[2] for bar in bars]

    def testDownloadProgressIsCoalescedBeforeUpdatingToast(self):
        with patch.object(self.window, "_onUpdateDownloadProgress") as update:
            self.window._queueUpdateDownloadProgress(10, 100, 1, 4)
            self.window._queueUpdateDownloadProgress(20, 100, 2, 4)
            QTest.qWait(120)
            self.app.processEvents()

        update.assert_called_once_with(20, 100, 2, 4)

    def testDisposingAlreadyDeletedUpdateToastIsSafe(self):
        toast = UpdateToast(self.window)
        self.window._updateToast = toast
        delete(toast)
        with (
            patch("app.view.windows.main_window.cfg.set"),
            patch("app.view.windows.main_window.QApplication.quit") as quitApp,
        ):
            self.window.requestQuit()

        self.assertIsNone(self.window._updateToast)
        quitApp.assert_called_once_with()

    def testDestroyedUpdateInfoBarClearsCapturedReference(self):
        InfoBarStub.instances.clear()
        self.window.show()
        self.app.processEvents()

        with (
            patch("app.view.windows.main_window.InfoBar", InfoBarStub),
            patch("app.view.windows.main_window.PrimaryPushButton", ButtonStub),
            patch("app.view.windows.main_window.PushButton", ButtonStub),
        ):
            self.window._onUpdateChecked(
                [{"latest_version": "9999.0.0", "update_note": "note"}],
                "",
                False,
            )
            infoBar = InfoBarStub.instances[-1]
            infoBar.destroyed.emit(object())

        self.assertEqual(self.window._updateInfoBars, [])
        with patch("app.view.windows.main_window.QApplication.quit") as quitApp:
            self.window.requestQuit()
        quitApp.assert_called_once_with()

    def testSilentStartupRestoresGeometryWhenFirstShown(self):
        savedGeometry = QRect(80, 60, 900, 520)
        originalGeometry = cfg.geometry.value
        cfg.geometry.value = savedGeometry
        self.addCleanup(setattr, cfg.geometry, "value", originalGeometry)

        self.assertFalse(self.window._geometryApplied)
        self.window.show()
        self.app.processEvents()

        self.assertTrue(self.window._geometryApplied)
        self.assertEqual(self.window.geometry(), savedGeometry)

        self.window.setGeometry(100, 90, 820, 480)
        self.window.hide()
        self.window.show()
        self.app.processEvents()
        self.assertEqual(self.window.geometry(), QRect(100, 90, 820, 480))

    def testHiddenUpdateInfoBarWaitsForTrayShowAndUsesRestoredGeometry(self):
        savedGeometry = QRect(80, 60, 900, 520)
        originalGeometry = cfg.geometry.value
        cfg.geometry.value = savedGeometry
        self.addCleanup(setattr, cfg.geometry, "value", originalGeometry)

        self.window._onUpdateChecked(
            [{"latest_version": "9999.0.0", "update_note": "note"}],
            "",
            False,
        )

        self.assertEqual(self.window._updateInfoBars, [])

        self.window._showMainWindow()
        self.app.processEvents()
        QTest.qWait(250)
        self.app.processEvents()

        (infoBar,) = self.window._updateInfoBars
        self.assertEqual(
            infoBar.x(),
            self.window.width() - infoBar.width() - 24,
        )

    def testVisibleUpdateInfoBarUsesCurrentGeometry(self):
        self.window.show()
        self.app.processEvents()

        self.window._onUpdateChecked(
            [{"latest_version": "9999.0.0", "update_note": "note"}],
            "",
            False,
        )
        self.app.processEvents()
        QTest.qWait(250)
        self.app.processEvents()

        (infoBar,) = self.window._updateInfoBars
        self.assertEqual(
            infoBar.x(),
            self.window.width() - infoBar.width() - 24,
        )

    def testOffscreenGeometryFallsBackToDefaultSize(self):
        originalGeometry = cfg.geometry.value
        cfg.geometry.value = QRect(5000, 5000, 900, 520)
        self.addCleanup(setattr, cfg.geometry, "value", originalGeometry)

        with patch.object(QApplication, "screenAt", return_value=None):
            self.window.show()
            self.app.processEvents()

        self.assertEqual(self.window.size(), QSize(800, 450))

    def testMaximizedWindowDoesNotOverwriteNormalGeometry(self):
        with (
            patch.object(self.window, "isMaximized", return_value=True),
            patch("app.view.windows.main_window.cfg.set") as setConfig,
        ):
            self.window._saveGeometry()

        setConfig.assert_not_called()

    def testClosingWindowDoesNotCancelDownload(self):
        worker = DownloadWorkerStub("", Path())
        self.window._downloadWorker = worker
        self.window.show()

        with patch("app.view.windows.main_window.cfg.set"):
            self.window.close()
            self.app.processEvents()

        self.assertFalse(self.window.isVisible())
        self.assertFalse(worker.canceled)

    def testCompletedDownloadRestoresHiddenWindowBeforeInstallChoice(self):
        worker = self._startStubbedDownload()
        toast = self.window._updateToast
        self.window._downloadWorker = worker
        self.window.hide()

        with tempfile.TemporaryDirectory() as tempDir:
            installer = Path(tempDir) / "DJCat-Pro.zip"
            installer.write_bytes(b"PK")
            self.window._onUpdateDownloadFinished(str(installer), "", False)

        self.assertTrue(self.window.isVisible())
        self.assertTrue(worker.deleted)
        self.assertIs(self.window._updateToast, toast)
        self.assertEqual(toast.titleLabel.text(), "v9999.0.0 下载完成")
        self.assertFalse(toast.installButton.isHidden())

    def testTrayExitCancelsDownloadAndWaitsBeforeQuitting(self):
        worker = DownloadWorkerStub("", Path())
        self.window._downloadWorker = worker

        with (
            patch("app.view.windows.main_window.cfg.set"),
            patch("app.view.windows.main_window.QApplication.quit") as quitApp,
        ):
            self.window.requestQuit()

        self.assertTrue(worker.canceled)
        self.assertTrue(self.window._quitAfterDownload)
        quitApp.assert_not_called()

        with (
            patch("app.view.windows.main_window.clearUpdateDirectory") as clear,
            patch("app.view.windows.main_window.QApplication.quit") as quitApp,
        ):
            self.window._onUpdateDownloadFinished("", "", True)

        clear.assert_called_once_with()
        quitApp.assert_called_once_with()

    def testUpdateWorkerEmitsTheResponse(self):
        response = Mock()
        response.json.return_value = {"latest_version": "9999.0.0"}
        results = []
        worker = UpdateWorker()
        worker.finished.connect(lambda *args: results.append(args))

        with patch.object(requests, "get", return_value=response):
            worker.run()

        self.assertEqual(
            results,
            [([{"latest_version": "9999.0.0"}], "")],
        )
        response.close.assert_called_once_with()

    def testUpdateCheckRetriesThreeTimesBeforeSucceeding(self):
        response = Mock()
        response.json.return_value = {"latest_version": "9999.0.0"}
        results = []
        worker = UpdateWorker()
        worker.finished.connect(lambda *args: results.append(args))

        with (
            patch.object(
                requests,
                "get",
                side_effect=[
                    requests.ConnectionError("temporary")
                    for _ in range(worker.RETRY_COUNT)
                ]
                + [response],
            ) as get,
            patch("app.view.windows.main_window.time.sleep") as sleep,
        ):
            worker.run()

        self.assertEqual(get.call_count, 4)
        self.assertEqual(sleep.call_count, 3)
        self.assertEqual(
            results,
            [([{"latest_version": "9999.0.0"}], "")],
        )
        response.close.assert_called_once_with()

    def testUpdateWorkerRejectsNonObjectJson(self):
        response = Mock()
        response.json.return_value = []
        results = []
        worker = UpdateWorker()
        worker.finished.connect(lambda *args: results.append(args))

        with (
            patch.object(worker, "RETRY_COUNT", 0),
            patch.object(requests, "get", return_value=response),
        ):
            worker.run()

        self.assertEqual(results[0][0], [])
        self.assertIn("格式无效", results[0][1])
        response.close.assert_called_once_with()

    def testUpdateWorkerRejectsHttpInIntermediateRedirect(self):
        response = Mock()
        response.url = "https://api.djcatpro.top/beta/"
        response.history = [Mock(url="http://mirror.example.test/beta/")]
        response.json.return_value = {"latest_version": "9999.0.0"}
        results = []
        worker = UpdateWorker()
        worker.finished.connect(lambda *args: results.append(args))

        with (
            patch.object(worker, "RETRY_COUNT", 0),
            patch.object(requests, "get", return_value=response),
        ):
            worker.run()

        self.assertEqual(results[0][0], [])
        self.assertIn("必须保持 HTTPS", results[0][1])
        response.close.assert_called_once_with()

    PREVIEW = {
        "latest_version": "6.0.0-pre.3",
        "update_note": "预览",
        "url": "https://updata.cn-nb1.rains3.com/preview/DJCat-Pro-6.0.0-pre.3.zip",
        "size": 1,
        "sha256": "a" * 64,
    }

    def _checkBothChannels(self, release, preview):
        """两个更新接口各自的回应；异常代表连不上。"""

        def get(url, **_):
            answer = preview if url == PREVIEW_UPDATE_API else release
            if isinstance(answer, Exception):
                raise answer
            response = Mock()
            response.json.return_value = answer
            return response

        results = []
        worker = UpdateWorker(includePreview=True)
        worker.finished.connect(lambda *args: results.append(args))
        with (
            patch.object(worker, "RETRY_COUNT", 0),
            patch.object(requests, "get", side_effect=get),
        ):
            worker.run()
        return results[0]

    def testBothChannelsAreReportedWhileThePreviewIsNewer(self):
        release = {"latest_version": "5.3.0"}
        offline = requests.ConnectionError("offline")
        self.assertEqual(
            self._checkBothChannels(release, self.PREVIEW), ([release, self.PREVIEW], "")
        )
        self.assertEqual(self._checkBothChannels(offline, self.PREVIEW), ([self.PREVIEW], ""))
        # 转正以后正式版更新，旧的预览版不用再选。
        promoted = {"latest_version": "6.0.0"}
        self.assertEqual(self._checkBothChannels(promoted, self.PREVIEW), ([promoted], ""))
        releases, error = self._checkBothChannels(offline, offline)
        self.assertEqual(releases, [])
        self.assertIn("offline", error)

    def testEitherOfTwoNewVersionsCanBeChosen(self):
        release = {"latest_version": "5.99.0", "update_note": "正式版"}
        self.window.show()
        for chosen, url, sha256 in (
            ("5.99.0", DOWNLOAD_URL, None),
            ("6.0.0-pre.3", self.PREVIEW["url"], "a" * 64),
        ):
            with self.subTest(chosen):
                self.window._onUpdateChecked([release, self.PREVIEW], "", True)
                for bar in self.window._updateInfoBars:
                    self._finishToastSlideIn(bar)
                self.assertEqual(self._offeredVersions(), ["5.99.0", "6.0.0-pre.3"])
                bars = {bar.title.rpartition(" v")[2]: bar for bar in self.window._updateInfoBars}
                self.assertNotIn("C# 通道", bars["5.99.0"].content)
                self.assertIn("重新安装才能退回", bars["6.0.0-pre.3"].content)
                # 默认宽 800 的主窗口里要放得下（右边距 24），标题不能被挤出左边。
                self.assertLessEqual(max(bar.width() for bar in bars.values()), 800 - 24)
                worker = DownloadWorkerStub("", Path())
                with (
                    patch(
                        "app.view.windows.main_window.UpdateDownloadWorker", return_value=worker
                    ) as workerFactory,
                    patch(
                        "app.view.windows.main_window.threading.Thread",
                        return_value=ThreadStub(lambda: None, True),
                    ),
                ):
                    bars[chosen].findChild(PrimaryPushButton).click()
                self.assertEqual(workerFactory.call_args.args[0], url)
                self.assertEqual(workerFactory.call_args.kwargs["expectedSha256"], sha256)
                self.assertIn(chosen, self.window._updateToast.titleLabel.text())
                self.assertEqual(self.window._updateInfoBars, [])
                worker.finished.emit("", "", True)

    def testOnlyTheChannelWithANewVersionIsOffered(self):
        self.window.show()
        self.window._onUpdateChecked([{"latest_version": "5.0.0"}, self.PREVIEW], "", True)
        self.assertEqual(self._offeredVersions(), ["6.0.0-pre.3"])
        self.window._onUpdateChecked([{"latest_version": "9999/evil"}, self.PREVIEW], "", True)
        self.assertEqual(self._offeredVersions(), ["6.0.0-pre.3"])

    def testHiddenWindowKeepsBothVersionsUntilItIsShown(self):
        release = {"latest_version": "5.99.0", "update_note": "正式版"}
        self.window._onUpdateChecked([release, self.PREVIEW], "", False)
        self.assertEqual(self.window._updateInfoBars, [])
        self.window._showMainWindow()
        for bar in self.window._updateInfoBars:
            self._finishToastSlideIn(bar)
        self.assertEqual(self._offeredVersions(), ["5.99.0", "6.0.0-pre.3"])

    def testReleaseCheckSurvivesABrokenPreviewChannel(self):
        release = {"latest_version": "5.3.0"}
        for preview in (
            requests.ConnectionError("offline"),
            {"latest_version": None},
            [],
            {**self.PREVIEW, "latest_version": "6/evil"},
            {**self.PREVIEW, "url": "http://updata.cn-nb1.rains3.com/a.zip"},
            {**self.PREVIEW, "sha256": ""},
        ):
            with self.subTest(preview):
                self.assertEqual(self._checkBothChannels(release, preview), ([release], ""))

    def testReleaseCheckNeverAsksForPreviewsByDefault(self):
        response = Mock()
        response.json.return_value = {"latest_version": "5.3.0"}
        with patch.object(requests, "get", return_value=response) as get:
            UpdateWorker().run()
        self.assertEqual([call.args[0] for call in get.call_args_list], [UPDATE_API])

    def testPreviewIsDownloadedFromItsOwnAddressAndVerified(self):
        with patch.object(self.window, "_showUpdateInfoBar") as showUpdate:
            self.window._onUpdateChecked([self.PREVIEW], "", True)
        self.assertEqual(showUpdate.call_args.args[0], "6.0.0-pre.3")
        with (
            patch(
                "app.view.windows.main_window.UpdateDownloadWorker",
                return_value=DownloadWorkerStub("", Path()),
            ) as workerFactory,
            patch(
                "app.view.windows.main_window.threading.Thread",
                return_value=ThreadStub(lambda: None, True),
            ),
        ):
            self.window._startUpdateDownload("6.0.0-pre.3")
        self.assertEqual(workerFactory.call_args.args[0], self.PREVIEW["url"])
        self.assertEqual(workerFactory.call_args.kwargs["expectedSha256"], "a" * 64)

    def testMalformedRemoteVersionIsRejectedBeforeShowingUpdate(self):
        with (
            patch.object(self.window, "_showUpdateInfoBar") as showUpdate,
            patch("app.view.windows.main_window.InfoBar.error") as showError,
        ):
            self.window._onUpdateChecked(
                [{"latest_version": "9999/evil", "update_note": "bad"}],
                "",
                True,
            )

        showUpdate.assert_not_called()
        showError.assert_called_once()

    def testReleaseVersionNormalizationRejectsMalformedValues(self):
        self.assertEqual(normalizeReleaseVersion("v5.0.0-pre.22"), "5.0.0-pre.22")
        for version in (None, "", "nonsense", "9999/evil"):
            with self.subTest(version=version), self.assertRaises(ValueError):
                normalizeReleaseVersion(version)

    def testOlderRemoteVersionDoesNotShowUpdate(self):
        with (
            patch("app.view.windows.main_window.VERSION", "5.0.0"),
            patch.object(self.window, "_showUpdateInfoBar") as showUpdate,
        ):
            self.window._onUpdateChecked(
                [{"latest_version": "4.9.0", "update_note": "old"}],
                "",
                False,
            )

        showUpdate.assert_not_called()
        self.assertEqual(self.window._pendingUpdates, [])

    def testEscapedUpdateNoteDoesNotCorruptExistingChinese(self):
        with patch.object(self.window, "_showUpdateInfoBar") as showUpdate:
            self.window._onUpdateChecked(
                [
                    {
                        "latest_version": "9999.0.0",
                        "update_note": r"更新 \u4f60\u597d",
                    }
                ],
                "",
                True,
            )

        self.assertEqual(showUpdate.call_args.args[1], "更新 你好")

    def testManualCheckClosesPendingBarBeforeShowingResult(self):
        order = []
        checkBar = Mock()
        checkBar.close.side_effect = lambda: order.append("close")
        worker = Mock()
        self.window._updateCheckInfoBar = checkBar
        self.window._updateJob = (worker, True)

        with patch.object(
            self.window,
            "_onUpdateChecked",
            side_effect=lambda *_: order.append("result"),
        ):
            self.window._onUpdateCheckFinished(
                [{"latest_version": "9999.0.0"}],
                "",
            )

        self.assertEqual(order, ["close", "result"])
        self.assertIsNone(self.window._updateCheckInfoBar)

    def testRepeatedUpdateChecksReuseTheInFlightRequest(self):
        worker = Mock()
        worker.finished = SignalStub()
        thread = ThreadStub(worker.run, True)
        with (
            patch("app.view.windows.main_window.InfoBar", InfoBarStub),
            patch(
                "app.view.windows.main_window.UpdateWorker",
                return_value=worker,
            ) as workerFactory,
            patch(
                "app.view.windows.main_window.threading.Thread",
                return_value=thread,
            ) as threadFactory,
        ):
            self.window.checkForUpdates(False)
            self.window.checkForUpdates(True)

        self.assertEqual(workerFactory.call_count, 1)
        self.assertEqual(threadFactory.call_count, 1)
        self.assertEqual(self.window._updateJob, (worker, True))
        self.assertIsNotNone(self.window._updateCheckInfoBar)
        self.window._updateJob = None

    def testUpdateDialogIsScheduledForDeletionAfterClosing(self):
        dialog = Mock()
        dialog.exec.return_value = False
        with patch(
            "app.view.windows.main_window.UpdateDialog",
            return_value=dialog,
        ):
            self.window._showUpdateLog("9999.0.0", "note")

        dialog.deleteLater.assert_called_once_with()

    def testShutdownResourcesStopsRuntimeWorkOnlyOnce(self):
        downloadWorker = Mock()
        self.window._downloadWorker = downloadWorker
        self.window.scheduleTimer = Mock()
        self.window.tts = Mock()
        self.window.player = Mock()

        with (
            patch.object(self.window, "_cancelPendingEdgeTts") as cancelEdge,
            patch.object(self.window, "_cleanupEdgeTtsFile") as cleanupEdge,
            patch.object(self.window.homePage, "shutdown") as homeShutdown,
            patch.object(self.window.appStorePage, "shutdown") as appStoreShutdown,
            patch.object(
                self.window,
                "_disposeUpdateToast",
            ) as disposeToast,
        ):
            self.window._shutdownResources()
            self.window._shutdownResources()
            self.window.switchTo(self.window.settingPage)

        self.window.scheduleTimer.stop.assert_called_once_with()
        cancelEdge.assert_called_once_with()
        self.window.tts.stop.assert_called_once_with()
        self.window.player.stop.assert_called_once_with()
        cleanupEdge.assert_called_once_with()
        downloadWorker.cancel.assert_called_once_with()
        homeShutdown.assert_called_once_with()
        appStoreShutdown.assert_called_once_with()
        disposeToast.assert_called_once_with()
        self.assertIsNone(self.window._navigationTarget)
        self.assertIsNone(self.window._pendingNavigation)

    def testInstallerLaunchDialogOnlyContainsIndeterminateProgressRing(self):
        dialog = InstallerLaunchDialog(self.window)

        self.assertTrue(dialog.isModal())
        self.assertTrue(dialog.buttonGroup.isHidden())
        self.assertEqual(dialog.viewLayout.count(), 1)
        self.assertIs(dialog.viewLayout.itemAt(0).widget(), dialog.progressRing)

        delete(dialog)

    def _runApplyUpdate(self, tempDir, zipEntries, *, withUpdater=True):
        """Drive _applyUpdate end to end against a throwaway app/staging layout."""
        import zipfile

        root = Path(tempDir)
        appDir = root / "app"
        stagingDir = root / "Updata" / "staging"
        appDir.mkdir(parents=True)
        if withUpdater:
            (appDir / "updater.exe").write_bytes(b"MZ-updater")

        zipFile = root / "DJCat-Pro.zip"
        with zipfile.ZipFile(zipFile, "w") as zf:
            for name, payload in zipEntries.items():
                zf.writestr(name, payload)

        toast = Mock()
        self.window._updateToast = toast
        dialog = InstallerLaunchDialogStub()
        InlineThreadStub.instances.clear()
        with (
            patch("app.view.windows.main_window.APP_DIR", appDir),
            patch("app.view.windows.main_window.UPDATE_STAGING_DIR", stagingDir),
            patch(
                "app.view.windows.main_window.subprocess.DETACHED_PROCESS",
                8,
                create=True,
            ),
            patch(
                "app.view.windows.main_window.subprocess.CREATE_NEW_PROCESS_GROUP",
                512,
                create=True,
            ),
            patch("app.view.windows.main_window.subprocess.Popen") as popen,
            patch(
                "app.view.windows.main_window.InstallerLaunchDialog",
                return_value=dialog,
            ),
            patch("app.view.windows.main_window.threading.Thread", InlineThreadStub),
            patch("app.view.windows.main_window.isValid", return_value=True),
            patch("app.view.windows.main_window.QApplication.quit") as quitApp,
            patch.object(MainWindow, "_shutdownResources"),
        ):
            self.window._applyUpdate(zipFile)

        return SimpleNamespace(
            appDir=appDir,
            stagingDir=stagingDir,
            zipFile=zipFile,
            popen=popen,
            dialog=dialog,
            toast=toast,
            quitApp=quitApp,
        )

    def testUpdateApplyExtractsZipAndLaunchesUpdater(self):
        with tempfile.TemporaryDirectory() as tempDir:
            run = self._runApplyUpdate(
                tempDir,
                {"djcat.exe": b"MZ", "app/assets/logo.png": b"PNG"},
            )

            # 解压真的发生了，且保留了包内目录结构。
            self.assertEqual((run.stagingDir / "djcat.exe").read_bytes(), b"MZ")
            self.assertEqual(
                (run.stagingDir / "app" / "assets" / "logo.png").read_bytes(), b"PNG"
            )

            run.popen.assert_called_once()
            args = run.popen.call_args.args[0]
            self.assertEqual(args[0], str(run.appDir / "updater.exe"))
            self.assertEqual(args[1], str(os.getpid()))
            self.assertEqual(args[2], str(run.appDir))
            self.assertEqual(args[3], str(Path(sys.executable).resolve()))
            self.assertEqual(args[4], str(run.stagingDir))
            self.assertEqual(
                run.popen.call_args.kwargs["creationflags"], 8 | 512
            )

            # 更新器起来之后才丢更新包，任何一步失败都还能重来。
            self.assertFalse(run.zipFile.exists())
            run.quitApp.assert_called_once_with()

        self.assertTrue(run.dialog.shown)
        run.toast.close.assert_called_once_with()
        self.assertIsNone(self.window._updateToast)
        self.assertIsNone(self.window._updateApplyWorker)
        self.assertIsNone(self.window._updateApplyDialog)

    def testProgramsUnderTheProgramDirectoryAreClosedBeforeTheUpdaterStarts(self):
        order = Mock()

        def terminate(directory):
            order.terminate(directory)
            return []

        with (
            tempfile.TemporaryDirectory() as tempDir,
            patch(
                "app.view.windows.main_window.terminateProcessesUnder",
                side_effect=terminate,
            ),
            patch.object(
                self.window.processGuard,
                "holdLaunches",
                side_effect=lambda seconds: order.hold(),
            ),
        ):
            run = self._runApplyUpdate(tempDir, {"djcat.exe": b"MZ"})

        # 进程守护先停手，否则刚关掉的被守护程序可能在更新器动手前又被拉起来。
        self.assertEqual(
            [name for name, *_ in order.mock_calls], ["hold", "terminate"]
        )
        order.terminate.assert_called_once_with(run.appDir)
        run.popen.assert_called_once()

    def testUpdateApplyFlattensASingleTopLevelDirectory(self):
        with tempfile.TemporaryDirectory() as tempDir:
            run = self._runApplyUpdate(
                tempDir,
                {"DJCat-Pro-5/djcat.exe": b"MZ", "DJCat-Pro-5/data.txt": b"NEW"},
            )

            # 打包多了一层根目录时，交给更新器的必须是里面那层。
            args = run.popen.call_args.args[0]
            self.assertEqual(args[4], str(run.stagingDir / "DJCat-Pro-5"))
            self.assertEqual(
                (run.stagingDir / "DJCat-Pro-5" / "djcat.exe").read_bytes(), b"MZ"
            )

    def testUpdateApplyKeepsTheZipWhenTheUpdaterIsMissing(self):
        with tempfile.TemporaryDirectory() as tempDir:
            run = self._runApplyUpdate(
                tempDir, {"djcat.exe": b"MZ"}, withUpdater=False
            )

            run.popen.assert_not_called()
            run.quitApp.assert_not_called()
            # 没有 updater.exe 就不该把更新包也丢掉，否则只能重新下载。
            self.assertTrue(run.zipFile.exists())

        self.assertIsNone(self.window._updateApplyWorker)

    def testUpdateApplyFailureClosesDialogAndKeepsApplicationOpen(self):
        dialog = InstallerLaunchDialogStub()
        thread = ThreadStub(lambda: None, True)
        with tempfile.TemporaryDirectory() as tempDir:
            zipFile = Path(tempDir) / "DJCat-Pro.zip"
            zipFile.write_bytes(b"PK")
            with (
                patch(
                    "app.view.windows.main_window.InstallerLaunchDialog",
                    return_value=dialog,
                ),
                patch(
                    "app.view.windows.main_window.threading.Thread",
                    return_value=thread,
                ),
                patch(
                    "app.view.windows.main_window.isValid",
                    return_value=True,
                ),
                patch(
                    "app.view.windows.main_window.InfoBar.error",
                ) as showError,
                patch(
                    "app.view.windows.main_window.QApplication.quit"
                ) as quitApp,
            ):
                self.window._applyUpdate(zipFile)
                self.window._updateApplyWorker.run()

        self.assertTrue(dialog.finished)
        showError.assert_called_once()
        quitApp.assert_not_called()
