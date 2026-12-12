"""Image Marker 与 AI 整理图片的存取。

客户端把正文里的每张图换成 Image Marker（通常是「【图1】」），图片本身按编号附在请求里。
这里只认图片字节和标记文字，不知道 Flask 和数据库：存哪张、删哪张由 ai_markdown 决定。
"""

import base64
import binascii
import hashlib
import json
import re
import shutil
import time
from pathlib import Path

# 与客户端 app/common/ai_markdown.py 的 _MARKER_TEMPLATES 同序：正文里已有前一种写法时，
# 客户端才换用后一种。
MARKER_TEMPLATES = ("【图{}】", "〔图{}〕", "〖图{}〗", "【图片{}】")
CANONICAL_TEMPLATE = MARKER_TEMPLATES[0]
_MARKER_RE = re.compile(r"【图(\d{1,3})】|〔图(\d{1,3})〕|〖图(\d{1,3})〗|【图片(\d{1,3})】")
_FILE_RE = re.compile(r"[0-9a-f]{64}\.(?:jpg|png|webp|gif)")
_MIME = {"jpg": "image/jpeg", "png": "image/png", "webp": "image/webp", "gif": "image/gif"}


class ImageError(ValueError):
    pass


def imageExtension(data):
    """The file extension for supported image bytes, or None."""
    if data.startswith(b"\xff\xd8\xff"):
        return "jpg"
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        return "png"
    if data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return "webp"
    if data[:6] in (b"GIF87a", b"GIF89a"):
        return "gif"
    return None


def decodeImage(text, maxBytes):
    """Bytes and extension of a base64 image (a bare string or a data: URL)."""
    if not isinstance(text, str) or not text:
        raise ImageError("图片数据无效")
    if text.startswith("data:"):
        _, _, text = text.partition(",")
    # base64 比原图大三分之一：先按长度挡掉，免得解码一份超大的数据。
    if len(text) > maxBytes * 4 // 3 + 4:
        raise ImageError(f"单张图片不能超过 {maxBytes // 1_000_000 or 1} MB")
    try:
        data = base64.b64decode(text, validate=True)
    except (binascii.Error, ValueError):
        raise ImageError("图片数据无效") from None
    if len(data) > maxBytes:
        raise ImageError(f"单张图片不能超过 {maxBytes / 1_000_000:g} MB")
    extension = imageExtension(data)
    if not extension:
        raise ImageError("只支持 JPEG、PNG、WebP 和 GIF 图片")
    return data, extension


def markerStyle(marker):
    """The template a single marker is written in, and its number."""
    match = _MARKER_RE.fullmatch(marker or "")
    if not match:
        return None, None
    for index, group in enumerate(match.groups()):
        if group is not None:
            return MARKER_TEMPLATES[index], int(group)
    return None, None


def markerNumbers(text):
    """Distinct marker numbers in the text, whatever brackets they use."""
    return sorted(
        {int(next(group for group in match.groups() if group)) for match in _MARKER_RE.finditer(text)}
    )


def markerStyles(text):
    return [
        template
        for index, template in enumerate(MARKER_TEMPLATES)
        if any(match.group(index + 1) for match in _MARKER_RE.finditer(text))
    ]


def normalizedMarkers(texts, imageTemplate=None):
    """The texts with their Image Markers rewritten as 【图N】, when that is safe.

    A log whose images were sent under 〔图N〕 is rewritten only if 【图N】 does
    not already appear as the teacher's own words; a log with no images is
    rewritten only when it uses a single bracket style.
    """
    combined = "\n".join(texts)
    styles = markerStyles(combined)
    template = imageTemplate
    if template is None:
        if len(styles) != 1:
            return list(texts)
        template = styles[0]
    if template == CANONICAL_TEMPLATE or CANONICAL_TEMPLATE in styles:
        return list(texts)
    pattern = re.compile(re.escape(template).replace(r"\{\}", r"(\d{1,3})"))
    return [pattern.sub(lambda match: CANONICAL_TEMPLATE.format(match.group(1)), text) for text in texts]


def mimeType(fileName):
    return _MIME[fileName.rsplit(".", 1)[-1]]


def validFileName(fileName):
    return isinstance(fileName, str) and _FILE_RE.fullmatch(fileName) is not None


def storeImage(directory, data, extension):
    """Write the image under its content hash; the same image is stored once."""
    directory.mkdir(parents=True, exist_ok=True)
    fileName = f"{hashlib.sha256(data).hexdigest()}.{extension}"
    path = directory / fileName
    if not path.exists():
        temporary = directory / f".{fileName}.tmp"
        temporary.write_bytes(data)
        temporary.replace(path)
    return fileName


def copyImage(source, target, fileName):
    """Copy one stored image into another kind's folder; False when it is gone."""
    if (target / fileName).exists():
        return True
    if not (source / fileName).is_file():
        return False
    target.mkdir(parents=True, exist_ok=True)
    temporary = target / f".{fileName}.tmp"
    shutil.copyfile(source / fileName, temporary)
    temporary.replace(target / fileName)
    return True


def readImage(directory, fileName):
    if not validFileName(fileName):
        return None
    try:
        return (directory / fileName).read_bytes()
    except OSError:
        return None


def parseImages(value):
    """The stored image list: [{"n": 1, "file": "…", "marker": "【图1】", "text": "…"}, …].

    ``text`` is a Prompt Example picture's description; conversion logs never have one.
    """
    try:
        images = json.loads(value or "[]")
    except (TypeError, ValueError):
        return []
    if not isinstance(images, list):
        return []
    return [
        image
        for image in images
        if isinstance(image, dict)
        and isinstance(image.get("n"), int)
        and validFileName(image.get("file"))
        and isinstance(image.get("text", ""), str)
    ]


def dumpImages(images):
    return json.dumps(
        [
            {key: image[key] for key in ("n", "file", "marker", "text") if key in image}
            for image in images
        ],
        ensure_ascii=False,
    )


def removeUnreferenced(directory, referenced, graceSeconds=3600):
    """Delete stored images no row refers to any more.

    A file written in the last hour is kept: a request may have stored it and
    not yet committed the row that refers to it.
    """
    if not directory.is_dir():
        return 0
    removed = 0
    now = time.time()
    for path in directory.iterdir():
        if validFileName(path.name) and path.name not in referenced:
            try:
                if now - path.stat().st_mtime < graceSeconds:
                    continue
                path.unlink()
                removed += 1
            except OSError:
                pass
    return removed


def dataUrl(data, fileName):
    return f"data:{mimeType(fileName)};base64,{base64.b64encode(data).decode('ascii')}"


def userContent(text, images):
    """A chat message's content: the text, then each image behind its marker.

    ``images`` is ``[(marker, data, fileName), …]``. A message without images
    stays a plain string, so text-only requests look exactly as before.
    """
    if not images:
        return text
    parts = [{"type": "text", "text": text}]
    for marker, data, fileName in images:
        parts.append({"type": "text", "text": f"{marker}："})
        parts.append({"type": "image_url", "image_url": {"url": dataUrl(data, fileName)}})
    return parts


def describedText(text, descriptions):
    """The text, then each picture that was turned into words behind its marker.

    ``descriptions`` is ``[(marker, description), …]``.
    """
    return text + "".join(
        f"\n\n{marker}（这张图片已转成文字）：\n{description}"
        for marker, description in descriptions
    )


def imageDirectory(databasePath, kind):
    # 放在数据库旁：Server Update 不碰数据目录，数据库备份也不会因为图片变大。
    return Path(databasePath).parent / "ai-images" / kind
