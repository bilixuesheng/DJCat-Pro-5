import hashlib
import re
import uuid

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


# AI 整理时图片那一行常被改写或丢掉：发出去之前换成【图N】，回来再换回原样，路径也不发到服务端。
_IMAGE_RE = re.compile(
    r"!\[[^\]\n]*\]\((?:<[^>\n]*>|[^()\n]*(?:\([^()\n]*\)[^()\n]*)*)\)"
)


def _imageMarker(index):
    return f"【图{index}】"


def protectImages(text):
    """Swap each Markdown image for a 【图N】 marker; returns the text and the images."""
    images = []

    def mark(match):
        images.append(match.group(0))
        return _imageMarker(len(images))

    return _IMAGE_RE.sub(mark, text), images


def restoreImages(text, images):
    """Put the images back where the AI left their markers; lost ones go at the end."""
    missing = []
    for index, image in enumerate(images, 1):
        marker = re.escape(_imageMarker(index))
        # 被 AI 包上加粗或斜体的标记整个换掉，否则图片落在强调里只剩说明文字。
        pattern = re.compile(rf"(\*\*\*|___|\*\*|__|~~|\*|_)?{marker}(?(1)\1)")
        if not pattern.search(text):
            missing.append(image)
            continue
        text = pattern.sub(lambda _match: image, text, count=1)
        text = pattern.sub("", text)
    if missing:
        text = text.rstrip("\n") + "\n" + "\n".join(missing)
    return text
