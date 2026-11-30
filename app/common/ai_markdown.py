import base64
import hashlib
import re
import uuid
from typing import NamedTuple

import requests
from PySide6.QtCore import QSysInfo

from app.common.update_download import isHttpsResponseChain
from app.config.constants import AI_MARKDOWN_API

PEAK_HOURS_TEXT = "北京时间 9:00–12:00、14:00–18:00"


def machineId():
    raw = bytes(QSysInfo.machineUniqueId())
    if not raw:
        raw = uuid.getnode().to_bytes(6, "big")
    return hashlib.sha256(raw).hexdigest()


def registerMachine():
    response = None
    try:
        response = requests.post(
            f"{AI_MARKDOWN_API}/register",
            json={"machine_id": machineId()},
            timeout=5,
        )
        response.raise_for_status()
        if not isHttpsResponseChain(response, f"{AI_MARKDOWN_API}/register"):
            raise requests.RequestException("注册接口必须保持 HTTPS")
        machineCode = str(response.json()["machine_code"])
        return machineCode if re.fullmatch(r"DJ-\d{6,}", machineCode) else None
    except (requests.RequestException, KeyError, TypeError, ValueError):
        return None
    finally:
        if response is not None:
            response.close()


def fetchQuota():
    response = None
    try:
        response = requests.get(
            f"{AI_MARKDOWN_API}/quota",
            params={"machine_id": machineId()},
            timeout=5,
        )
        response.raise_for_status()
        if not isHttpsResponseChain(response, f"{AI_MARKDOWN_API}/quota"):
            raise requests.RequestException("额度接口必须保持 HTTPS")
        quota = response.json()
        machineCode = str(quota.get("machine_code", ""))
        return (
            int(quota["remaining"]),
            int(quota["limit"]),
            int(quota.get("cost", 1)),
            bool(quota.get("peak_enabled", True)),
            machineCode if re.fullmatch(r"DJ-\d{6,}", machineCode) else "",
        )
    except (requests.RequestException, KeyError, TypeError, ValueError):
        return None
    finally:
        if response is not None:
            response.close()


# AI 整理时图片那一行常被改写或丢掉：发出去之前换成【图N】（Image Marker），图片本身按编号
# 附在请求里，回来再把标记换回原样；路径不发到服务端。理由见 docs/adr/0016。
_IMAGE_RE = re.compile(
    r"!\[[^\]\n]*\]\((?:<[^>\n]*>|[^()\n]*(?:\([^()\n]*\)[^()\n]*)*)\)"
)


# 老师自己写的「【图1】」不能被当成标记：正文里已有的样式不用。
_MARKER_TEMPLATES = ("【图{}】", "〔图{}〕", "〖图{}〗", "【图片{}】")


class ProtectedImages(NamedTuple):
    images: list[str]
    marker: str  # 标记的样式，如「【图{}】」


def protectImages(text):
    """Swap each Markdown image for a 【图N】 marker; returns the text and what to put back."""
    images = _IMAGE_RE.findall(text)
    marker = next(
        (
            template
            for template in _MARKER_TEMPLATES
            if not any(template.format(index) in text for index in range(1, len(images) + 1))
        ),
        _MARKER_TEMPLATES[-1],
    )
    numbers = iter(range(1, len(images) + 1))
    return _IMAGE_RE.sub(lambda _match: marker.format(next(numbers)), text), ProtectedImages(
        images, marker
    )


def restoreImages(text, protected):
    """Put the images back where the AI left their markers.

    A marker the AI left out means it chose not to show that picture (often because it
    wrote the homework in the picture out as text), so that picture stays out.
    """
    for index, image in enumerate(protected.images, 1):
        marker = re.escape(protected.marker.format(index))
        # 被 AI 包上加粗或斜体的标记整个换掉，否则图片落在强调里只剩说明文字。
        pattern = re.compile(rf"(\*\*\*|___|\*\*|__|~~|\*|_)?{marker}(?(1)\1)")
        text = pattern.sub(lambda _match: image, text, count=1)
        text = pattern.sub("", text)
    return text


MAX_AI_IMAGES = 5
TOO_MANY_IMAGES_HINT = (
    f"AI 整理一次最多看 {MAX_AI_IMAGES} 张图片，请删掉多余的图片后再整理"
)
# 作业照片要看清字：长边留到 2400 px，再压到服务端收的 1.5 MB 以内。
_AI_IMAGE_SIDE = 2400
_AI_IMAGE_BYTES = 1_500_000


def imageCount(text):
    return len(_IMAGE_RE.findall(text))


def _imageSource(markdown):
    """The ``src`` a Markdown view would load for one ``![…](…)``, or ""."""
    from pyqt_github_markdown.markdown_service import MarkdownService

    for node in MarkdownService().toTree(markdown).walk():
        if node.type == "image":
            return node.attrs.get("src", "")
    return ""


def _encodeForAI(image):
    """JPEG bytes of ``image`` small enough to send, or None."""
    from PySide6.QtCore import QBuffer, QIODevice, Qt
    from PySide6.QtGui import QColor, QImage, QPainter

    if max(image.width(), image.height()) > _AI_IMAGE_SIDE:
        image = image.scaled(
            _AI_IMAGE_SIDE,
            _AI_IMAGE_SIDE,
            Qt.AspectRatioMode.KeepAspectRatio,
            Qt.TransformationMode.SmoothTransformation,
        )
    if image.hasAlphaChannel():
        # JPEG 没有透明：透明的截图垫白底，否则透明处会变成黑的。
        flattened = QImage(image.size(), QImage.Format.Format_RGB32)
        flattened.fill(QColor("white"))
        painter = QPainter(flattened)
        painter.drawImage(0, 0, image)
        painter.end()
        image = flattened
    for quality in (85, 75, 65, 55, 45):
        buffer = QBuffer()
        buffer.open(QIODevice.OpenModeFlag.WriteOnly)
        if image.save(buffer, "JPG", quality) and buffer.size() <= _AI_IMAGE_BYTES:
            return bytes(buffer.data())
    return None


def loadImagesForAI(protected, root, cancelEvent):
    """The pictures to send with an AI Markdown Conversion: [{"marker", "data"}, …].

    Read the way the Projection shows them; a picture that can't be read is left out
    and only its marker goes.
    """
    from pyqt_github_markdown.blocks.image_block import loadImage

    images = []
    for index, markdown in enumerate(protected.images[:MAX_AI_IMAGES], 1):
        if cancelEvent.is_set():
            return []
        image = loadImage(_imageSource(markdown), root, cancelEvent)
        data = _encodeForAI(image) if image is not None else None
        if data is not None:
            images.append(
                {
                    "marker": protected.marker.format(index),
                    "data": base64.b64encode(data).decode("ascii"),
                }
            )
    return images
