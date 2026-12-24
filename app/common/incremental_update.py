"""Client Update 的增量路：从 GitHub 和镜像取签名的 Release List，只下载变了的文件。

镜像不需要可信：清单带签名，文件都和清单核对；哪个来源给的不对就换下一个。
任何一步做不下去都改走整包下载。理由见 docs/adr/0020-incremental-client-update.md。
"""

import base64
import hashlib
import hmac
import os
import queue
import re
import shutil
import threading
import time
import uuid
import zipfile
from dataclasses import dataclass
from functools import cache
from pathlib import Path, PurePosixPath

import requests
from loguru import logger
from PySide6.QtCore import Signal

from app.common.application_version import isPreviewVersion, isUpdateAvailable
from app.common.update_download import (
    CLIENT_EXECUTABLE_NAME,
    UPDATER_NAME,
    DownloadCanceled,
    UpdateDownloadWorker,
    clearUpdateDirectory,
    isHttpsResponseChain,
)
from app.config.constants import UPDATE_API
from app.config.paths import APP_DIR, ASSET_DIR, UPDATE_DIR

RELEASES = "https://github.com/bilixuesheng/djcat-pro-5/releases"
LIST_NAME = "SHA256SUMS.txt"
SIGNATURE_SUFFIX = ".sig"
FILES_NAME = "files.txt"
PUBLIC_KEY_PATH = ASSET_DIR / "release-key.pem"

# 空串是 GitHub 直连，其余直接拼在完整的 GitHub 地址前面。取自 Ghost Downloader 的列表。
SOURCES = (
    "",
    "https://gh-proxy.com/",
    "https://gh-proxy.org/",
    "https://cdn.gh-proxy.org/",
    "https://edgeone.gh-proxy.org/",
    "https://hk.gh-proxy.org/",
    "https://gh.monlor.com/",
    "https://gitproxy.mrhjx.cn/",
    "https://fastgit.cc/",
    "https://github.ednovas.xyz/",
    "https://ghproxy.monkeyray.net/",
    "https://gh.nxnow.top/",
    "https://ghfile.geekertao.top/",
    "https://ghproxy.net/",
)

ANSWER_TIMEOUT = 15
# 镜像可能还留着旧清单：第一个有效答复到了之后，再给别的来源这么久。
PATIENCE = 2
REQUEST_TIMEOUT = (5, 10)
MAX_TEXT_BYTES = 64 * 1024

_LIST_LINE = re.compile(r"([0-9a-f]{64}) [ *](\S.*)")
_PACKAGE_NAME = re.compile(r"DJCat-Pro-v(\d\S*?)-Windows-x86_64\.zip")
_SHA256_DIGEST_INFO = bytes.fromhex("3031300d060960864801650304020105000420")
_OWN_FOLDERS = frozenset({"djcatpro", "updata"})


def _publicNumbers(pem: str) -> tuple[int, int]:
    """从 PEM 公钥（SubjectPublicKeyInfo）里读出 RSA 的 n 和 e。"""

    def read(data: bytes) -> tuple[bytes, bytes]:
        """DER 里的第一项的内容，和它后面剩下的。"""
        size, start = data[1], 2
        if size & 0x80:
            start += size & 0x7F
            size = int.from_bytes(data[2:start], "big")
        return data[start : start + size], data[start + size :]

    der = base64.b64decode("".join(pem.split("-----")[2].split()))
    _algorithm, rest = read(read(der)[0])
    bits, _ = read(rest)
    modulus, rest = read(read(bits[1:])[0])
    exponent, _ = read(rest)
    return int.from_bytes(modulus, "big"), int.from_bytes(exponent, "big")


@cache
def _publicKey() -> tuple[int, int]:
    return _publicNumbers(PUBLIC_KEY_PATH.read_text(encoding="ascii"))


def isSigned(data: bytes, signature: bytes) -> bool:
    """RSA + SHA-256（PKCS#1 v1.5）：拼出应有的整个填充块再比，不去解析解出来的内容。"""
    modulus, exponent = _publicKey()
    size = (modulus.bit_length() + 7) // 8
    number = int.from_bytes(signature, "big")
    if len(signature) != size or number >= modulus:
        return False
    digest = _SHA256_DIGEST_INFO + hashlib.sha256(data).digest()
    padding = b"\xff" * (size - 3 - len(digest))
    return hmac.compare_digest(
        pow(number, exponent, modulus).to_bytes(size, "big"),
        b"\x00\x01" + padding + b"\x00" + digest,
    )


def _readSums(text: str) -> dict[str, str]:
    sums = {}
    for line in text.splitlines():
        match = _LIST_LINE.fullmatch(line)
        if match is None:
            raise ValueError("清单的格式不对")
        sums[match[2]] = match[1]
    return sums


@dataclass(frozen=True)
class SignedRelease:
    """签名对得上的一份 Release List。"""

    version: str
    text: bytes
    sha256: dict[str, str]

    @classmethod
    def read(cls, text: bytes) -> "SignedRelease":
        """版本号从文件名里读，签名因此也管住了版本号。"""
        sha256 = _readSums(text.decode("ascii"))
        versions = [match[1] for name in sha256 if (match := _PACKAGE_NAME.fullmatch(name))]
        if len(versions) != 1:
            raise ValueError("清单里看不出是哪个版本")
        return cls(versions[0], text, sha256)

    @property
    def package(self) -> str:
        return f"DJCat-Pro-v{self.version}-Windows-x86_64.zip"

    @property
    def updatePackage(self) -> str:
        return f"DJCat-Pro-v{self.version}-Windows-x86_64-update.zip"

    @property
    def root(self) -> str:
        return f"{RELEASES}/download/v{self.version}/"


def _fetchText(url: str) -> bytes:
    with requests.get(url, stream=True, timeout=REQUEST_TIMEOUT) as response:
        response.raise_for_status()
        if not isHttpsResponseChain(response, url):
            raise ValueError("地址必须保持 HTTPS")
        text = b""
        for chunk in response.iter_content(8 * 1024):
            text += chunk
            if len(text) > MAX_TEXT_BYTES:  # 镜像的出错页
                raise ValueError("答复太长")
        return text


def _askAll(ask) -> queue.Queue:
    """同时问所有来源；答复是 (来源, 结果)，没答上来的结果是 None。"""
    answers = queue.Queue()

    def run(source):
        try:
            answers.put((source, ask(source)))
        except (requests.RequestException, OSError, ValueError) as error:
            logger.debug("更新来源 {} 没答上来：{}", source or "GitHub", error)
            answers.put((source, None))

    for source in SOURCES:
        threading.Thread(target=run, args=(source,), daemon=True).start()
    return answers


def _askForList(source: str) -> SignedRelease | None:
    url = f"{source}{RELEASES}/latest/download/{LIST_NAME}"
    text = _fetchText(url)
    if not isSigned(text, base64.b64decode(_fetchText(url + SIGNATURE_SUFFIX))):
        logger.warning("{} 给的发布清单签名不对，没有采用", source or "GitHub")
        return None
    release = SignedRelease.read(text)
    # 预览版的清单用同一把密钥签名，不能让镜像拿它冒充最新的正式版。
    if isPreviewVersion(release.version):
        logger.warning("{} 给的是预览版的清单，没有采用", source or "GitHub")
        return None
    return release


def latestRelease() -> SignedRelease | None:
    """GitHub 和镜像上最新的正式版；一个有效答复都没有时是 None。"""
    answers = _askAll(_askForList)
    deadline = time.monotonic() + ANSWER_TIMEOUT
    newest = None
    for _ in SOURCES:
        try:
            _source, release = answers.get(timeout=max(0, deadline - time.monotonic()))
        except queue.Empty:
            break
        if release is None:
            continue
        if newest is None:
            deadline = min(deadline, time.monotonic() + PATIENCE)
        if newest is None or isUpdateAvailable(newest.version, release.version):
            newest = release
    return newest


def readFileList(text: str) -> dict[str, str]:
    """files.txt：这个版本的全部文件和各自的 SHA-256。路径只能指到程序目录里面。"""
    files = _readSums(text)
    for name in files:
        parts = PurePosixPath(name).parts
        if (
            name.startswith("/")
            or "\\" in name
            or ":" in name
            or ".." in parts
            or parts[0].lower() in _OWN_FOLDERS
        ):
            raise ValueError(f"文件清单里的路径不对：{name}")
    if not {CLIENT_EXECUTABLE_NAME, UPDATER_NAME} <= files.keys():
        raise ValueError("文件清单里没有电教猫主程序或更新器")
    return files


def _matches(path: Path, sha256: str) -> bool:
    try:
        with path.open("rb") as file:
            return hashlib.file_digest(file, "sha256").hexdigest() == sha256
    except FileNotFoundError:
        return False


class IncrementalUpdateWorker(UpdateDownloadWorker):
    """只下载变了的文件，在暂存目录里拼出完整的新版本；拼不成就照父类下载整个更新包。

    finished 给出的路径：增量成了是拼好、核对过的目录，走整包时仍是 ZIP。
    """

    preparing = Signal()

    def __init__(self, release: SignedRelease, url: str, targetPath: Path, **options):
        super().__init__(url, targetPath, **options)
        self.release = release

    def run(self) -> None:
        whole = (self.url, self.targetPath, self._expectedSha256, self.validator)
        try:
            staged = self._stage()
        except Exception as error:
            clearUpdateDirectory(UPDATE_DIR)
            if self._cancelEvent.is_set():
                self.finished.emit("", "", True)
                return
            logger.warning("增量更新没成，改为下载整个更新包：{}", error)
        else:
            self.finished.emit(str(staged), "", False)
            return

        # 更新服务器比 GitHub 晚一点才有新版本，这时那里还是旧的更新包。
        if not self._serverHasRelease():
            self.finished.emit(
                "",
                "GitHub 和镜像都没能下载，更新服务器上还没有这个版本，请过一阵再试",
                self._cancelEvent.is_set(),
            )
            return
        self._aim(*whole)
        super().run()

    def _serverHasRelease(self) -> bool:
        try:
            with requests.get(UPDATE_API, timeout=REQUEST_TIMEOUT) as response:
                response.raise_for_status()
                version = str(response.json().get("latest_version") or "")
        except (requests.RequestException, ValueError, AttributeError) as error:
            logger.warning("问不到更新服务器上的版本：{}", error)
            return True  # 照旧去下，下不了由下载报错
        return not isUpdateAvailable(version, self.release.version)

    def _stage(self) -> Path:
        clearUpdateDirectory(UPDATE_DIR)
        # 上次拼好没装的目录里有正在用着的 DLL 的硬链接，可能删不掉，所以每次换一个名字。
        staged = UPDATE_DIR / f"staging-{uuid.uuid4().hex[:8]}"
        package = UPDATE_DIR / self.release.updatePackage
        self._fetch(self.release.updatePackage, package)
        self.preparing.emit()
        with zipfile.ZipFile(package) as archive:
            files = readFileList(archive.read(FILES_NAME).decode("utf-8"))
            changed = self._linkUnchanged(files, staged)
            complete = self._extract(archive, changed, staged)
        package.unlink()
        if not complete:
            package = UPDATE_DIR / self.release.package
            self._fetch(self.release.package, package)
            self.preparing.emit()
            with zipfile.ZipFile(package) as archive:
                if not self._extract(archive, changed, staged):
                    raise ValueError("完整更新包里缺文件")
            package.unlink()
        for name, sha256 in files.items():
            self._stopIfCanceled()
            if not _matches(staged / name, sha256):
                raise ValueError(f"拼出来的 {name} 不对")
        return staged

    def _fetch(self, name: str, target: Path) -> None:
        """哪个来源先答复先用哪个；给的文件不对或者断了，换下一个。"""
        answers = _askAll(
            lambda source: _fetchText(f"{source}{self.release.root}{LIST_NAME}")
            == self.release.text
        )
        deadline = time.monotonic() + ANSWER_TIMEOUT
        remaining = len(SOURCES)
        while remaining and (time.monotonic() < deadline or not answers.empty()):
            self._stopIfCanceled()
            try:
                source, answered = answers.get(timeout=0.1)
            except queue.Empty:
                continue
            remaining -= 1
            if not answered:
                continue
            self._aim(
                f"{source}{self.release.root}{name}",
                target,
                self.release.sha256[name],
                lambda _path: None,
            )
            try:
                self._prepareAttempt()
                self._downloadAttempt()
                logger.info("从 {} 下载了 {}", source or "GitHub", name)
                return
            except Exception as error:
                self._stopIfCanceled()
                logger.warning("从 {} 下载 {} 没成：{}", source or "GitHub", name, error)
            finally:
                self._rangeStopEvent.set()
                self._closeResponses()
        raise OSError(f"GitHub 和镜像都没能下载 {name}")

    def _linkUnchanged(self, files: dict[str, str], staged: Path) -> list[str]:
        """没变的从程序目录放进暂存目录，返回变了的。"""
        changed = []
        for name, sha256 in files.items():
            self._stopIfCanceled()
            source, target = APP_DIR / name, staged / name
            target.parent.mkdir(parents=True, exist_ok=True)
            # 主程序不能用硬链接：反弹窗拦截会原地改写它的版本资源，连着的那份会一起变。
            if name == CLIENT_EXECUTABLE_NAME or not _matches(source, sha256):
                changed.append(name)
                continue
            try:
                os.link(source, target)
            except OSError:
                shutil.copyfile(source, target)
        return changed

    def _extract(self, archive: zipfile.ZipFile, names: list[str], staged: Path) -> bool:
        """缺一个就一个都不解，返回 False。"""
        if not set(names) <= set(archive.namelist()):
            return False
        for name in names:
            self._stopIfCanceled()
            with archive.open(name) as source, (staged / name).open("wb") as target:
                shutil.copyfileobj(source, target, 1024 * 1024)
        return True

    def _stopIfCanceled(self) -> None:
        if self._cancelEvent.is_set():
            raise DownloadCanceled()
