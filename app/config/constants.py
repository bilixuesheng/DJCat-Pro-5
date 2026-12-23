import re

from app.common.config import VERSION

APP_NAME = "电教猫 Pro 5"
YEAR = 2026
AUTHOR = "XUESHENG"

AUTHOR_URL = "https://space.bilibili.com/1956850051"
DOWNLOAD_URL = "https://updata.cn-nb1.rains3.com/DJCat-Pro.zip"
UPDATE_API = "https://api.djcatpro.top"
PREVIEW_UPDATE_API = "https://api.djcatpro.top/app-store/client-preview"
AI_MARKDOWN_API = "https://api.djcatpro.top/ai/markdown"
ERROR_REPORT_API = "https://api.djcatpro.top/error-reports"
_RELEASE_VERSION = re.compile(r"\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?")


def normalizeReleaseVersion(version):
    version = str(version).strip().removeprefix("v")
    if not _RELEASE_VERSION.fullmatch(version):
        raise ValueError("更新版本号无效")
    return version


__all__ = [
    "AI_MARKDOWN_API",
    "APP_NAME",
    "AUTHOR",
    "AUTHOR_URL",
    "DOWNLOAD_URL",
    "ERROR_REPORT_API",
    "PREVIEW_UPDATE_API",
    "UPDATE_API",
    "VERSION",
    "YEAR",
    "normalizeReleaseVersion",
]
