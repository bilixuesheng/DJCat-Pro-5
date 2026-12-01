import http.client
import ipaddress
import math
import os
import queue
import re
import socket
import sys
import threading
import time
from pathlib import Path
from urllib.parse import unquote, urljoin, urlsplit, urlunsplit

from PySide6.QtCore import QBuffer, QIODevice, QRect, QSize, Qt, QUrl, Signal
from PySide6.QtGui import QImage, QImageReader, QPainter, QPixmap
from PySide6.QtWidgets import QLabel, QSizePolicy, QVBoxLayout, QWidget

_MAX_BYTES = 10 * 1024 * 1024
_MAX_PIXELS = 20_000_000
_MAX_DIMENSION = 8192
_MAX_LOCAL_BYTES = 100 * 1024 * 1024
_MAX_LOCAL_PIXELS = 100_000_000
_MAX_LOCAL_DIMENSION = 30_000
# 解码后的上限：按正文宽度缩小显示，不再固定 760 宽；4K 全屏也够清楚，8 张图合计不过 128 MB。
_MAX_RENDER_WIDTH = 3840
_MAX_RENDER_DIMENSION = 4096
_MAX_RENDER_PIXELS = 4_000_000
_TIMEOUT_MS = 10_000
_TOTAL_TIMEOUT_SECONDS = 30
_PARTIAL_WAIT_SECONDS = 30
_MAX_REDIRECTS = 5
_READ_CHUNK_SIZE = 64 * 1024
_REMOTE_THREAD_SLOTS = threading.BoundedSemaphore(8)
_DNS_THREAD_SLOTS = threading.BoundedSemaphore(4)


class _RemoteCanceled(Exception):
    pass


_DEFAULT_PORTS = {"http": 80, "https": 443}


def _remoteParts(url: str) -> tuple[str, str, str, int, str]:
    encoded = bytes(QUrl(url).toEncoded()).decode("ascii")
    parsed = urlsplit(encoded)
    scheme = parsed.scheme.lower()
    if (
        scheme not in _DEFAULT_PORTS
        or not parsed.hostname
        or parsed.username is not None
        or parsed.password is not None
    ):
        raise OSError("远程图片链接无效")
    try:
        port = parsed.port or _DEFAULT_PORTS[scheme]
        host = parsed.hostname.rstrip(".").encode("idna").decode("ascii").lower()
    except (UnicodeError, ValueError) as error:
        raise OSError("远程图片链接无效") from error
    target = urlunsplit(("", "", parsed.path or "/", parsed.query, ""))
    return encoded, scheme, host, port, target


def _lookupPublicAddresses(host: str, port: int) -> tuple[str, ...]:
    addresses = []
    for _family, _type, _protocol, _name, socketAddress in socket.getaddrinfo(
        host,
        port,
        type=socket.SOCK_STREAM,
        proto=socket.IPPROTO_TCP,
    ):
        value = socketAddress[0].split("%", 1)[0]
        try:
            address = ipaddress.ip_address(value)
        except ValueError as error:
            raise OSError("远程图片地址无效") from error
        if not address.is_global or address.is_multicast:
            raise OSError("远程图片地址不安全")
        normalized = str(address)
        if normalized not in addresses:
            addresses.append(normalized)
    if not addresses:
        raise OSError("无法解析远程图片地址")
    return tuple(addresses)


def _resolvePublicAddresses(
    host: str,
    port: int,
    deadline: float | None = None,
    cancelEvent=None,
) -> tuple[str, ...]:
    deadline = deadline or time.monotonic() + _TOTAL_TIMEOUT_SECONDS
    if not _DNS_THREAD_SLOTS.acquire(blocking=False):
        raise OSError("远程图片解析任务已满")
    resultQueue = queue.Queue(maxsize=1)

    def resolve():
        try:
            result = _lookupPublicAddresses(host, port), None
        except Exception as error:
            result = None, error
        finally:
            _DNS_THREAD_SLOTS.release()
        resultQueue.put_nowait(result)

    try:
        threading.Thread(
            target=resolve,
            daemon=True,
            name="markdown-image-dns",
        ).start()
    except Exception:
        _DNS_THREAD_SLOTS.release()
        raise

    while True:
        if cancelEvent is not None and cancelEvent.is_set():
            raise _RemoteCanceled()
        try:
            addresses, error = resultQueue.get(
                timeout=min(0.05, _remainingSeconds(deadline))
            )
        except queue.Empty:
            continue
        if error is not None:
            raise error
        return addresses


class _PinnedConnectionMixin:
    """Connects to the address DNS validation returned, never to a fresh lookup."""

    def __init__(
        self,
        host: str,
        address: str,
        port: int,
        timeout: float,
        cancelEvent=None,
    ):
        self._pinnedAddress = address
        self._cancelEvent = cancelEvent
        super().__init__(host, port, timeout=timeout)

    def _connectPinned(self, _address, timeout, sourceAddress):
        if self._cancelEvent is not None and self._cancelEvent.is_set():
            raise _RemoteCanceled()
        connection = socket.create_connection(
            (self._pinnedAddress, self.port),
            timeout,
            sourceAddress,
        )
        self.sock = connection
        if self._cancelEvent is not None and self._cancelEvent.is_set():
            self.close()
            raise _RemoteCanceled()
        return connection


class _PinnedHTTPConnection(_PinnedConnectionMixin, http.client.HTTPConnection):
    # 有的图床和学校内网镜像只给 http；地址校验和各项上限与 https 相同。
    def connect(self):
        try:
            self._connectPinned((self.host, self.port), self.timeout, self.source_address)
        except Exception:
            self.close()
            raise


class _PinnedHTTPSConnection(_PinnedConnectionMixin, http.client.HTTPSConnection):
    def connect(self):
        try:
            self._connectPinned(
                (self.host, self.port),
                self.timeout,
                self.source_address,
            )
            serverHostname = self._tunnel_host or self.host
            if self._tunnel_host:
                self._tunnel()
            encrypted = self._context.wrap_socket(
                self.sock,
                server_hostname=serverHostname,
            )
            self.sock = encrypted
            if self._cancelEvent is not None and self._cancelEvent.is_set():
                self.close()
                raise _RemoteCanceled()
        except Exception:
            self.close()
            raise


def _remainingSeconds(deadline: float) -> float:
    remaining = deadline - time.monotonic()
    if remaining <= 0:
        raise TimeoutError("远程图片加载超时")
    return remaining


def _fetchRemoteImage(url: str, cancelEvent, setConnection) -> bytes:
    currentUrl = url
    deadline = time.monotonic() + _TOTAL_TIMEOUT_SECONDS
    for redirectCount in range(_MAX_REDIRECTS + 1):
        _remainingSeconds(deadline)
        currentUrl, scheme, host, port, target = _remoteParts(currentUrl)
        connectionType = _PinnedHTTPSConnection if scheme == "https" else _PinnedHTTPConnection
        addresses = _resolvePublicAddresses(
            host,
            port,
            deadline,
            cancelEvent,
        )
        _remainingSeconds(deadline)
        connection = None
        response = None
        lastError = None
        for address in addresses:
            if cancelEvent.is_set():
                raise _RemoteCanceled()
            candidate = connectionType(
                host,
                address,
                port,
                min(_TIMEOUT_MS / 1000, _remainingSeconds(deadline)),
                cancelEvent,
            )
            if not setConnection(candidate):
                candidate.close()
                raise _RemoteCanceled()
            if cancelEvent.is_set():
                candidate.close()
                setConnection(None)
                raise _RemoteCanceled()
            try:
                candidate.request(
                    "GET",
                    target,
                    headers={
                        "Accept": "image/*",
                        "Accept-Encoding": "identity",
                        "Connection": "close",
                    },
                )
                response = candidate.getresponse()
                connection = candidate
                break
            except (OSError, http.client.HTTPException) as error:
                lastError = error
                candidate.close()
                setConnection(None)
        if response is None or connection is None:
            raise OSError("无法连接远程图片地址") from lastError

        try:
            if response.status in {301, 302, 303, 307, 308}:
                location = response.getheader("Location")
                if not location or redirectCount >= _MAX_REDIRECTS:
                    raise OSError("远程图片重定向无效")
                currentUrl = urljoin(currentUrl, location)
                continue
            if not 200 <= response.status < 300:
                raise OSError(f"远程图片请求失败（{response.status}）")
            if (response.getheader("Content-Encoding") or "").lower() not in {
                "",
                "identity",
            }:
                raise OSError("远程图片响应编码不受支持")
            contentLength = response.getheader("Content-Length") or ""
            if contentLength.isdigit() and int(contentLength) > _MAX_BYTES:
                raise OSError("远程图片超过大小限制")

            data = bytearray()
            while True:
                if cancelEvent.is_set():
                    raise _RemoteCanceled()
                remaining = _remainingSeconds(deadline)
                if connection.sock is not None:
                    connection.sock.settimeout(
                        min(_TIMEOUT_MS / 1000, remaining)
                    )
                chunk = response.read(_READ_CHUNK_SIZE)
                if not chunk:
                    break
                data.extend(chunk)
                if len(data) > _MAX_BYTES:
                    raise OSError("远程图片超过大小限制")
            if cancelEvent.is_set():
                raise _RemoteCanceled()
            return bytes(data)
        finally:
            response.close()
            connection.close()
            setConnection(None)

    raise OSError("远程图片重定向过多")


_DRIVE_PATH_RE = re.compile(r"^[A-Za-z]:[\\/]")


def resolveImageSource(src: str, root) -> tuple[str, str]:
    """Classify an image ``src`` as given by markdown-it (percent-encoded).

    Returns ``(kind, value)``: ``resource`` (a ``:/`` path), ``remote`` (a public http(s) URL),
    ``local`` (a file path) or ``unsupported`` (value is the address for messages).
    """
    if src.startswith(":/"):
        return "resource", src
    if urlsplit(src).scheme.lower() in _DEFAULT_PORTS:
        return ("remote", src) if ImagePlaceholder._isSafeRemote(QUrl(src)) else ("unsupported", src)
    decoded = unquote(src).strip().strip('"').strip()
    if decoded.lower().startswith("file:"):
        parts = urlsplit(decoded)
        # file://server/… 和 file:////server/… 都是网络共享。
        if parts.netloc not in ("", "localhost") or parts.path.startswith("//"):
            return "unsupported", decoded
        decoded = parts.path[1:] if _DRIVE_PATH_RE.match(parts.path[1:]) else parts.path
    # 读网络共享时 Windows 会连那台服务器并递上本机登录凭据的哈希，见 docs/adr/0015。
    if decoded.startswith(("\\\\", "//", "\\/", "/\\")):
        return "unsupported", decoded
    if _DRIVE_PATH_RE.match(decoded):
        return "local", decoded
    if sys.platform != "win32" and decoded.startswith("/"):
        return "local", decoded
    if root is not None and decoded and not decoded.startswith(("/", "\\")) and ":" not in decoded:
        return "local", str(Path(root) / decoded)
    return "unsupported", decoded


def fetchRemoteImage(url: str, cancelEvent=None) -> bytes:
    """Download a public http(s) image under the same limits as a Markdown image."""
    return _fetchRemoteImage(url, cancelEvent or threading.Event(), lambda _connection: True)


def _boundedScale(size: QSize, maxPixels: int) -> float:
    return min(
        1.0,
        _MAX_RENDER_WIDTH / size.width(),
        _MAX_RENDER_DIMENSION / size.height(),
        math.sqrt(maxPixels / (size.width() * size.height())),
    )


def _readImage(reader: QImageReader, maxDimension: int, maxPixels: int) -> QImage | None:
    size = reader.size()
    if not size.isValid() or (
        size.width() > maxDimension
        or size.height() > maxDimension
        or size.width() * size.height() > maxPixels
    ):
        return None
    scale = _boundedScale(size, _MAX_RENDER_PIXELS)
    if scale < 1:
        reader.setScaledSize(
            QSize(max(1, int(size.width() * scale)), max(1, int(size.height() * scale)))
        )
    image = reader.read()
    if (
        image.isNull()
        or image.width() > _MAX_RENDER_WIDTH
        or image.height() > _MAX_RENDER_DIMENSION
        or image.width() * image.height() > _MAX_RENDER_PIXELS
    ):
        return None
    return image


def decodeImageBytes(data: bytes) -> QImage | None:
    buffer = QBuffer()
    buffer.setData(data)
    buffer.open(QIODevice.OpenModeFlag.ReadOnly)
    try:
        return _readImage(QImageReader(buffer), _MAX_DIMENSION, _MAX_PIXELS)
    finally:
        buffer.close()


def _waitWhileWritten(path: str, cancelEvent: threading.Event) -> None:
    # 正在写的图先写成同目录下的「.名字.tmp」再改名（粘贴的图就是这样存的）；
    # 刚粘贴完就投送时等它写完，不当成找不到。
    partial = os.path.join(os.path.dirname(path), f".{os.path.basename(path)}.tmp")
    deadline = time.monotonic() + _PARTIAL_WAIT_SECONDS
    while (
        not os.path.isfile(path)
        and os.path.isfile(partial)
        and not cancelEvent.is_set()
        and time.monotonic() < deadline
    ):
        time.sleep(0.05)


def _readLocalImage(path: str) -> tuple[QImage | None, str]:
    try:
        if not os.path.isfile(path):
            return None, "找不到图片"
        if os.path.getsize(path) > _MAX_LOCAL_BYTES:
            return None, "无法读取图片"
    except OSError:
        return None, "找不到图片"
    reader = QImageReader(path)
    reader.setAutoTransform(True)
    image = _readImage(reader, _MAX_LOCAL_DIMENSION, _MAX_LOCAL_PIXELS)
    return (image, "") if image is not None else (None, "无法读取图片")


def loadImage(src: str, root, cancelEvent: threading.Event | None = None) -> QImage | None:
    """Read the image a Markdown ``src`` points at, the way an ``ImagePlaceholder`` would.

    For callers that need the picture itself rather than a widget. Blocks on files and the
    network, so it belongs on a worker thread; returns None when the image can't be read.
    """
    cancelEvent = cancelEvent or threading.Event()
    kind, value = resolveImageSource(src, root)
    if kind == "resource":
        image = QImage(value)
        return None if image.isNull() else image
    if kind == "local":
        _waitWhileWritten(value, cancelEvent)
        return _readLocalImage(value)[0]
    if kind == "remote":
        try:
            data = fetchRemoteImage(value, cancelEvent)
        except Exception:
            return None
        return decodeImageBytes(data) if len(data) <= _MAX_BYTES else None
    return None


class _ImageView(QWidget):
    """Draws the image no wider than its own width and never larger than the image."""

    # 没有自己的布局：QWidgetItem 遇到带布局的控件只问布局的 heightForWidth，不调这里的。

    def __init__(self, parent: QWidget | None = None):
        super().__init__(parent)
        self.pixmap = None
        self._scaled = None
        policy = QSizePolicy(QSizePolicy.Policy.Preferred, QSizePolicy.Policy.Preferred)
        policy.setHeightForWidth(True)
        self.setSizePolicy(policy)

    def setPixmap(self, pixmap: QPixmap) -> None:
        self.pixmap = pixmap
        self._scaled = None
        self.updateGeometry()
        self.update()

    def displaySize(self, width: int | None = None) -> QSize:
        if self.pixmap is None:
            return QSize()
        natural = self.sizeHint()
        available = self.width() if width is None else width
        if available <= 0 or natural.width() <= available:
            return natural
        return QSize(available, max(1, round(natural.height() * available / natural.width())))

    def sizeHint(self) -> QSize:
        if self.pixmap is None:
            return QSize()
        ratio = self.pixmap.devicePixelRatio() or 1
        return QSize(round(self.pixmap.width() / ratio), round(self.pixmap.height() / ratio))

    def minimumSizeHint(self) -> QSize:
        return QSize(0, 0)

    def heightForWidth(self, width: int) -> int:
        return self.displaySize(width).height()

    def paintEvent(self, event) -> None:
        if self.pixmap is None:
            return
        size = self.displaySize()
        ratio = self.devicePixelRatioF()
        key = (size.width(), size.height(), ratio)
        # 透明正文每滚一帧都整块重画，缩放好的图留着，不每帧重新平滑缩放。
        if self._scaled is None or self._scaled[0] != key:
            scaled = self.pixmap.scaled(
                QSize(round(size.width() * ratio), round(size.height() * ratio)),
                Qt.AspectRatioMode.IgnoreAspectRatio,
                Qt.TransformationMode.SmoothTransformation,
            )
            scaled.setDevicePixelRatio(ratio)
            self._scaled = (key, scaled)
        painter = QPainter(self)
        painter.drawPixmap(QRect(0, 0, size.width(), size.height()), self._scaled[1])


class ImagePlaceholder(QWidget):
    _loaded = Signal(object, str)

    def __init__(
        self, alt: str, src: str, parent: QWidget | None = None, root=None
    ):
        super().__init__(parent)
        self._alt = alt
        self._src = src
        self._kind, self._address = resolveImageSource(src, root)
        self._view = _ImageView()
        self._cancelEvent = threading.Event()
        self._remoteConnectionLock = threading.Lock()
        self._remoteConnection = None
        self._remoteThread = None
        self._label = QLabel()
        self._rootLayout = QVBoxLayout(self)
        self.destroyed.connect(self._cancelEvent.set)
        self._loaded.connect(self._finishLoad, Qt.ConnectionType.QueuedConnection)
        self._initWidget()
        self._initLayout()

    def _initWidget(self) -> None:
        self._view.hide()
        self._label.setTextFormat(Qt.TextFormat.PlainText)
        self._label.setWordWrap(True)
        if self._kind == "resource":
            pixmap = QPixmap(self._address)
            if pixmap.isNull():
                self._fail("无法读取图片")
            else:
                self._showPixmap(pixmap)
        elif self._kind == "remote":
            self._setPlaceholder(f"⏳ {self._name()}")
            self._loadRemote()
        elif self._kind == "local":
            self._setPlaceholder(f"⏳ {self._name()}")
            self._loadLocal()
        else:
            self._fail("不支持的图片地址")

    def _initLayout(self) -> None:
        self._rootLayout.setContentsMargins(0, 0, 0, 0)
        self._rootLayout.addWidget(self._label)
        self._rootLayout.addWidget(self._view)

    def _name(self) -> str:
        return self._alt or (self._address if self._kind != "remote" else self._src)

    @staticmethod
    def _isSafeRemote(url: QUrl) -> bool:
        if url.scheme().lower() not in _DEFAULT_PORTS or not url.host():
            return False
        host = url.host().rstrip(".").lower()
        if host == "localhost" or host.endswith((".localhost", ".local")):
            return False
        try:
            return ipaddress.ip_address(host).is_global
        except ValueError:
            return True

    def pixmap(self) -> QPixmap | None:
        return self._view.pixmap

    def displaySize(self, width: int | None = None) -> QSize:
        return self._view.displaySize(width)

    def _setPlaceholder(self, text: str) -> None:
        self.setObjectName("image-placeholder")
        self._label.setText(text)
        self._label.setObjectName("paragraph")

    def _fail(self, reason: str) -> None:
        self._setPlaceholder(f"\U0001f5bc  {reason}：{self._name()}")

    def _showPixmap(self, pixmap: QPixmap) -> None:
        self.setObjectName("image")
        self._label.hide()
        self._view.setPixmap(pixmap)
        self._view.show()

    def _loadLocal(self) -> None:
        def read():
            _waitWhileWritten(self._address, self._cancelEvent)
            image, reason = _readLocalImage(self._address)
            if self._cancelEvent.is_set():
                return
            try:
                self._loaded.emit(image, reason)
            except RuntimeError:
                pass

        threading.Thread(target=read, daemon=True, name="markdown-image-file").start()

    def _loadRemote(self) -> None:
        if not _REMOTE_THREAD_SLOTS.acquire(blocking=False):
            self._fail("图片下载失败")
            return
        try:
            thread = threading.Thread(
                target=self._downloadRemote,
                daemon=True,
                name="markdown-image",
            )
            self._remoteThread = thread
            thread.start()
        except Exception:
            self._remoteThread = None
            _REMOTE_THREAD_SLOTS.release()
            self._fail("图片下载失败")

    def _downloadRemote(self) -> None:
        image, reason = None, "图片下载失败"
        try:
            data = _fetchRemoteImage(
                self._src,
                self._cancelEvent,
                self._setRemoteConnection,
            )
            if isinstance(data, bytes) and len(data) <= _MAX_BYTES:
                image = decodeImageBytes(data)
                reason = "" if image is not None else "无法读取图片"
        except Exception:
            pass
        finally:
            self._setRemoteConnection(None)
            self._remoteThread = None
            _REMOTE_THREAD_SLOTS.release()
        if self._cancelEvent.is_set():
            return
        try:
            self._loaded.emit(image, reason)
        except RuntimeError:
            pass

    def _setRemoteConnection(self, connection) -> bool:
        with self._remoteConnectionLock:
            if connection is not None and self._cancelEvent.is_set():
                return False
            self._remoteConnection = connection
            return True

    def _finishLoad(self, image, reason: str) -> None:
        if not isinstance(image, QImage) or image.isNull():
            self._fail(reason or "无法读取图片")
            return
        self._showPixmap(QPixmap.fromImage(image))

    def _cancelRemote(self) -> None:
        self._cancelEvent.set()
        with self._remoteConnectionLock:
            connection = self._remoteConnection
            self._remoteConnection = None
        if connection is not None:
            connection.close()

    def closeEvent(self, event) -> None:
        self._cancelRemote()
        super().closeEvent(event)
