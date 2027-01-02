"""WinUI Preview：发现 GitHub 上的预览版，把更新包搬到雨云对象存储，搬完并核对过才公布。

更新包放在对象存储是因为教室里的电脑连 GitHub 很慢；服务端自己搬，版本号和更新日志就不用手工维护。
正式版的更新接口由宝塔脚本维护，与这里无关。
"""

import hashlib
import hmac
import html
import io
import json
import os
import re
import sqlite3
import sys
import tempfile
import threading
import time
from contextlib import closing, suppress
from dataclasses import asdict, dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import quote, urlsplit

import requests
from cryptography.fernet import InvalidToken
from flask import Blueprint, abort, jsonify, render_template, request

try:
    from .job_progress import JobProgress, describe, readState
    from .server_update import REPOSITORY
except ImportError:
    from job_progress import JobProgress, describe, readState
    from server_update import REPOSITORY

# 仓库写死、不做成可配置，理由与 Server Update 相同：后台密码泄露时换不了更新来源。
_RELEASES = f"https://api.github.com/repos/{REPOSITORY}/releases?per_page=30"
PACKAGE_NAME = "DJCat-Pro-{tag}-Windows-x86_64.zip"
_TAG = re.compile(r"v?(\d+)\.(\d+)\.(\d+)-(pre|rc)\.(\d+)")
FIRST_MAJOR = 6
SYNC_INTERVAL = 60 * 60
_WAKE_INTERVAL = 5 * 60
_FETCH_TIMEOUT = (10, 60)
# 前一个数也管发送：每一小块多久没发出去算断了。服务器的上行慢，10 秒常常不够。
_UPLOAD_TIMEOUT = (60, 120)
# 与宝塔脚本用的 aws 命令行一样分片：一片断了只重传这一片。
_PART_SIZE = 8 * 1024 * 1024
_UPLOAD_TRIES = 5
_RETRY_DELAY = 1
_MAX_PACKAGE_BYTES = 400 * 1024 * 1024
_MAX_NOTE_LENGTH = 20_000
_TIMEZONE = timezone(timedelta(hours=8))
_STORAGE_KEY = "preview_storage"
_RELEASE_KEY = "preview_release"
_STATUS_KEY = "preview_sync_status"
DEFAULT_STORAGE = {"endpoint": "https://cn-nb1.rains3.com", "bucket": "updata", "region": "us-east-1"}


class PreviewSyncError(Exception):
    """这次同步停在了哪里；已公布的版本不受影响。"""


@dataclass(frozen=True)
class Candidate:
    """GitHub 上的一个预览版。"""

    version: str
    note: str
    url: str
    size: int
    sha256: str


@dataclass(frozen=True)
class Storage:
    endpoint: str
    bucket: str
    region: str
    accessKey: str
    secretKey: str


def _versionKey(version):
    major, minor, patch, stage, number = _TAG.fullmatch(version).groups()
    return int(major), int(minor), int(patch), stage, int(number)  # "pre" 排在 "rc" 前面


def newestPreview(releases):
    """GitHub 的 Release 列表里版本最高、带着更新包的预览版；一个都没有时返回 None。"""
    candidates = []
    for release in releases:
        match = _TAG.fullmatch(str(release.get("tag_name") or ""))
        if (
            match is None
            or int(match.group(1)) < FIRST_MAJOR
            or release.get("prerelease") is not True
            or release.get("draft")
        ):
            continue
        name = PACKAGE_NAME.format(tag=match.group(0))
        asset = next((a for a in release.get("assets") or () if a.get("name") == name), None)
        # 上传到一半的附件 state 不是 uploaded；没有 digest 就没法核对下载的内容。
        if asset is None or asset.get("state") != "uploaded":
            continue
        digest = str(asset.get("digest") or "")
        if not re.fullmatch(r"sha256:[0-9a-f]{64}", digest):
            continue
        candidates.append(
            Candidate(
                version=match.group(0).removeprefix("v"),
                note=str(release.get("body") or "").replace("\r\n", "\n").strip()[:_MAX_NOTE_LENGTH],
                url=str(asset.get("browser_download_url") or ""),
                size=int(asset.get("size") or 0),
                sha256=digest.removeprefix("sha256:"),
            )
        )
    return max(candidates, key=lambda c: _versionKey(c.version), default=None)


def objectUrl(storage, name):
    """对象的公开地址，桶名放在域名里，与现有正式版的更新包一样。"""
    parts = urlsplit(storage.endpoint)
    return f"{parts.scheme}://{storage.bucket}.{parts.netloc}/{quote(name)}"


def signedHeaders(method, url, headers, payloadHash, storage, now):
    """AWS Signature V4。只有上传要签名，不为它引入整个 boto3。"""
    parts = urlsplit(url)
    query = "&".join(item if "=" in item else f"{item}=" for item in sorted(parts.query.split("&")) if item)
    stamp = now.strftime("%Y%m%dT%H%M%SZ")
    scope = f"{stamp[:8]}/{storage.region}/s3/aws4_request"
    headers = {**headers, "host": parts.netloc, "x-amz-content-sha256": payloadHash, "x-amz-date": stamp}
    names = ";".join(sorted(headers))
    canonical = "\n".join(
        [method, parts.path or "/", query]
        + [f"{name}:{headers[name].strip()}" for name in sorted(headers)]
        + ["", names, payloadHash]
    )
    text = "\n".join(["AWS4-HMAC-SHA256", stamp, scope, hashlib.sha256(canonical.encode()).hexdigest()])
    key = f"AWS4{storage.secretKey}".encode()
    for part in scope.split("/"):
        key = hmac.new(key, part.encode(), hashlib.sha256).digest()
    signature = hmac.new(key, text.encode(), hashlib.sha256).hexdigest()
    headers["authorization"] = (
        f"AWS4-HMAC-SHA256 Credential={storage.accessKey}/{scope}, SignedHeaders={names}, Signature={signature}"
    )
    return headers


class _CountedBody(io.BytesIO):
    """边发边报已经交出去多少字节。"""

    def __init__(self, data, onRead):
        super().__init__(data)
        self._onRead = onRead

    def read(self, size=-1):
        data = super().read(size)
        self._onRead(self.tell())
        return data


class PreviewChannel:
    """预览版的同步和当前公布的版本。状态存在数据库的 settings 表里。"""

    def __init__(self, connect, fernet, databasePath, http=requests):
        self._connect = connect
        self._fernet = fernet
        self._databasePath = databasePath
        self._http = http

    # ---- 状态 ----

    def _read(self, key):
        with closing(self._connect()) as database:
            row = database.execute("SELECT value FROM settings WHERE key = ?", (key,)).fetchone()
        return row[0] if row else None

    def _write(self, key, value):
        with closing(self._connect()) as database:
            if value is None:
                database.execute("DELETE FROM settings WHERE key = ?", (key,))
            else:
                database.execute(
                    "INSERT INTO settings(key, value) VALUES (?, ?) "
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    (key, value),
                )
            database.commit()

    def _readJson(self, key):
        try:
            return json.loads(self._read(key) or "null")
        except ValueError:
            return None

    def published(self):
        """现在公布的预览版：version、note、url、size、sha256、published_at；没有时为 None。"""
        return self._readJson(_RELEASE_KEY)

    def status(self):
        """上一次同步：checked_at（时间戳）、ok、message。"""
        return self._readJson(_STATUS_KEY)

    # ---- 对象存储的密钥 ----

    def storage(self):
        """没填过时返回 None；解不开（换了 DJCATAI_SETTINGS_KEY）时报错。"""
        saved = self._read(_STORAGE_KEY)
        if saved is None:
            return None
        try:
            return Storage(**json.loads(self._fernet().decrypt(saved.encode())))
        except (InvalidToken, ValueError, TypeError) as error:
            raise PreviewSyncError("保存的对象存储密钥无法解密，请重新填写") from error

    def saveStorage(self, endpoint, bucket, region, accessKey, secretKey):
        """两个密钥留空表示沿用已保存的。整份加密保存，之后不再显示。"""
        endpoint = endpoint.strip().rstrip("/")
        bucket, region = bucket.strip(), region.strip()
        parts = urlsplit(endpoint)
        if parts.scheme != "https" or not re.fullmatch(r"[A-Za-z0-9.-]+(:\d+)?", parts.netloc) or parts.path or parts.query:
            raise ValueError("地域节点要写成 https://cn-nb1.rains3.com 这样")
        if not re.fullmatch(r"[a-z0-9][a-z0-9.-]{1,62}", bucket):
            raise ValueError("存储桶名称格式无效")
        if not re.fullmatch(r"[A-Za-z0-9-]{1,40}", region):
            raise ValueError("签名区域格式无效")
        accessKey, secretKey = accessKey.strip(), secretKey.strip()
        if not (accessKey and secretKey):
            try:
                saved = self.storage()
            except PreviewSyncError:
                saved = None
            if saved is None:
                raise ValueError("请填写 Access Key 和 Secret Key")
            # 换了存储却沿用旧密钥，等于把密钥签名的请求发给新填的地址。
            if endpoint != saved.endpoint and not secretKey:
                raise ValueError("换了地域节点，请重新填写密钥")
            accessKey, secretKey = accessKey or saved.accessKey, secretKey or saved.secretKey
        storage = Storage(endpoint, bucket, region, accessKey, secretKey)
        self._write(_STORAGE_KEY, self._fernet().encrypt(json.dumps(asdict(storage)).encode()).decode())

    # ---- 同步 ----

    def due(self, now=None):
        status = self.status()
        return status is None or (now or time.time()) - status.get("checked_at", 0) >= SYNC_INTERVAL

    def sync(self, onlyIfDue=False, started=lambda: None):
        """查一次 GitHub，有变化就搬包并公布。返回给管理员看的一句话；同一时间只有一个进程在做。"""
        with self._lock() as mine:
            if not mine:
                raise PreviewSyncError("另一个同步正在进行")
            if onlyIfDue and not self.due():
                return ""
            progress = JobProgress(self._progressPath(), steps=3)
            progress.step(0, "正在查 GitHub 上的预览版")
            started()
            try:
                message = self._sync(progress)
                self._record(True, message)
                return message
            except (PreviewSyncError, RuntimeError) as error:
                self._record(False, str(error))
                raise PreviewSyncError(str(error)) from error
            except (requests.RequestException, OSError, sqlite3.Error) as error:
                self._record(False, f"{type(error).__name__}：{error}")
                raise PreviewSyncError(str(error)) from error
            finally:
                # 结果先记下、锁后放开：页面看到进度没了的时候，结果一定已经在了。
                self._progressPath().unlink(missing_ok=True)

    def progress(self):
        """进行中的同步走到哪了；没有在同步时为 None。"""
        state = readState(self._progressPath())
        if state is None:
            return None
        with self._lock() as mine:
            if not mine:
                return state
            if self._progressPath().exists():
                # 进程中途没了，没来得及记结果。checked_at 不动，到点照常再来。
                self._progressPath().unlink(missing_ok=True)
                status = {**(self.status() or {}), "ok": False, "message": "上次同步没有做完，服务中途重启过"}
                self._write(_STATUS_KEY, json.dumps(status, ensure_ascii=False))
        return None

    def _record(self, ok, message):
        self._write(_STATUS_KEY, json.dumps({"checked_at": time.time(), "ok": ok, "message": message}, ensure_ascii=False))

    def _sync(self, progress):
        response = self._http.get(_RELEASES, headers={"Accept": "application/vnd.github+json"}, timeout=_FETCH_TIMEOUT)
        response.raise_for_status()
        try:
            newest = newestPreview(response.json())
        except (ValueError, AttributeError, TypeError) as error:
            raise PreviewSyncError("GitHub 返回的内容无效") from error
        current = self.published()
        if newest is None:
            if current is None:
                return "GitHub 上还没有预览版"
            self._write(_RELEASE_KEY, None)
            return f"GitHub 上的 {current['version']} 已撤下，不再提供"
        if current is not None and (current["version"], current["sha256"]) == (newest.version, newest.sha256):
            if current["note"] == newest.note:
                return f"{newest.version} 已是最新"
            self._write(_RELEASE_KEY, json.dumps({**current, "note": newest.note}, ensure_ascii=False))
            return f"更新了 {newest.version} 的更新日志"

        storage = self.storage()
        if storage is None:
            raise PreviewSyncError(f"发现 {newest.version}，但还没有填写对象存储的密钥")
        # 名字里带上内容的哈希：同一版本重新上传过附件时不会覆盖别人正在下载的旧包。
        url = objectUrl(storage, f"preview/DJCat-Pro-{newest.version}-{newest.sha256[:8]}.zip")
        with tempfile.TemporaryFile() as package:
            progress.step(1, f"正在从 GitHub 下载 {newest.version}", newest.size)
            self._download(newest, package, progress)
            progress.step(2, f"正在把 {newest.version} 传到对象存储", newest.size)
            self._upload(storage, url, package, newest, progress)
        progress.step(3, f"正在核对传上去的 {newest.version}", newest.size)
        self._verify(url, newest, progress)
        self._write(
            _RELEASE_KEY,
            json.dumps(
                {
                    "version": newest.version,
                    "note": newest.note,
                    "url": url,
                    "size": newest.size,
                    "sha256": newest.sha256,
                    "published_at": datetime.now(_TIMEZONE).strftime("%Y-%m-%d %H:%M"),
                },
                ensure_ascii=False,
            ),
        )
        return f"已公布 {newest.version}"

    def _download(self, candidate, package, progress):
        if not 0 < candidate.size <= _MAX_PACKAGE_BYTES:
            raise PreviewSyncError(f"{candidate.version} 的更新包大小不对：{candidate.size} 字节")
        digest, size = hashlib.sha256(), 0
        with self._http.get(candidate.url, stream=True, timeout=_FETCH_TIMEOUT) as response:
            response.raise_for_status()
            for chunk in response.iter_content(1024 * 1024):
                size += len(chunk)
                if size > candidate.size:
                    break
                digest.update(chunk)
                package.write(chunk)
                progress.at(size)
        if (size, digest.hexdigest()) != (candidate.size, candidate.sha256):
            raise PreviewSyncError(f"从 GitHub 下载的 {candidate.version} 不完整，下次再试")

    def _upload(self, storage, url, package, candidate, progress):
        """S3 的分片上传：先要一个 UploadId（密钥不对在这里就报错，还没开始搬），逐片传，最后合成一个对象。"""
        package.seek(0)
        opened = self._send(
            storage, "POST", f"{url}?uploads", headers={"content-type": "application/zip", "x-amz-acl": "public-read"}
        )
        uploadId = re.search(r"<UploadId>([^<]+)</UploadId>", opened.text or "")
        if uploadId is None:
            raise PreviewSyncError("上传到对象存储失败：没有给出 UploadId")
        query = f"uploadId={quote(html.unescape(uploadId.group(1)), safe='')}"
        try:
            parts, sent = [], 0
            while data := package.read(_PART_SIZE):
                number = len(parts) + 1
                part = self._send(
                    storage, "PUT", f"{url}?partNumber={number}&{query}", data,
                    onSent=lambda count, offset=sent: progress.at(offset + count),
                )
                etag = html.escape(html.unescape(part.headers.get("ETag", "")), quote=False)
                parts.append(f"<Part><PartNumber>{number}</PartNumber><ETag>{etag}</ETag></Part>")
                sent += len(data)
            body = f"<CompleteMultipartUpload>{''.join(parts)}</CompleteMultipartUpload>"
            # 合成只发一次：回应丢了再发会被当成不存在的上传，成没成由后面的核对说了算。
            joined = self._send(storage, "POST", f"{url}?{query}", body.encode(), tries=1)
            if "<Error>" in (joined.text or ""):
                raise self._refusal(joined)
        except PreviewSyncError:
            # 没合成的分片留在桶里照样占空间。
            with suppress(PreviewSyncError):
                self._send(storage, "DELETE", f"{url}?{query}", tries=1)
            raise

    def _send(self, storage, method, url, body=b"", *, headers=None, onSent=None, tries=_UPLOAD_TRIES):
        """发一个签过名的请求；网络断了或对象存储忙（5xx）就等一会儿重发。"""
        payloadHash = hashlib.sha256(body).hexdigest()
        for attempt in range(tries):
            if attempt:
                time.sleep(_RETRY_DELAY * 2 ** (attempt - 1))
            signed = signedHeaders(method, url, headers or {}, payloadHash, storage, datetime.now(timezone.utc))
            data = _CountedBody(body, onSent) if onSent else body
            try:
                response = self._http.request(
                    method, url, data=data, headers=signed, timeout=_UPLOAD_TIMEOUT, allow_redirects=False
                )
            except requests.RequestException as error:
                failure = PreviewSyncError(f"连到对象存储的网络断了（试了 {tries} 次）：{type(error).__name__}：{error}")
                continue
            if response.status_code in (200, 204):
                return response
            failure = self._refusal(response)
            if response.status_code < 500:
                break
        raise failure

    def _refusal(self, response):
        # 只取错误码和它要的签名区域；整段回应里带着签名用的字符串，不写进日志。
        details = re.findall(r"<(?:Code|Region)>([A-Za-z0-9-]+)</", response.text or "")
        return PreviewSyncError(" ".join([f"上传到对象存储失败：HTTP {response.status_code}", *details]))

    def _verify(self, url, candidate, progress):
        """像客户端那样不带密钥取一次，确认传上去的东西完整、公开可读。"""
        digest, size = hashlib.sha256(), 0
        with self._http.get(url, stream=True, timeout=_FETCH_TIMEOUT, allow_redirects=False) as response:
            if response.status_code != 200:
                raise PreviewSyncError(f"传上去的更新包读不到：HTTP {response.status_code}，请确认存储桶允许公开读取")
            for chunk in response.iter_content(1024 * 1024):
                size += len(chunk)
                digest.update(chunk)
                progress.at(size)
        if (size, digest.hexdigest()) != (candidate.size, candidate.sha256):
            raise PreviewSyncError("传上去的更新包和 GitHub 上的不一致，下次再试")

    def _lock(self):
        return _FileLock(Path(self._databasePath()).with_name("preview-sync.lock"))

    def _progressPath(self):
        return Path(self._databasePath()).with_name("preview-sync.json")


class _FileLock:
    """跨进程的锁，拿不到立即放弃；进程死了系统自动放开。"""

    def __init__(self, path):
        self._path = path
        self._file = None

    def __enter__(self):
        self._path.parent.mkdir(parents=True, exist_ok=True)
        self._file = open(self._path, "a+b")
        try:
            if sys.platform == "win32":  # 只在本地开发和测试时出现
                import msvcrt

                self._file.seek(0)
                msvcrt.locking(self._file.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl

                fcntl.flock(self._file, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            self._file.close()
            self._file = None
            return False
        return True

    def __exit__(self, *_):
        if self._file is not None:
            self._file.close()


class HourlySync:
    """每个 worker 一个后台线程，到点了谁先拿到锁谁做。

    收到第一个请求才起：Server Update 的试导入也会导入这些模块，那时不该联网。
    """

    def __init__(self, channel, logger):
        self._channel = channel
        self._logger = logger
        self._started = threading.Lock()

    def ensureStarted(self):
        if self._started.acquire(blocking=False):
            threading.Thread(target=self._run, name="preview-sync", daemon=True).start()

    def _run(self):
        while True:
            try:
                if self._channel.due():
                    self._channel.sync(onlyIfDue=True)
            except PreviewSyncError as error:
                self._logger.warning("预览版同步：%s", error)
            except Exception:
                self._logger.exception("预览版同步出错")
            time.sleep(_WAKE_INTERVAL)


def registerPreviewChannel(
    app, *, connect, fernet, databasePath, loginRequired, csrfToken, checkCsrf, adminResponse
):
    """Register the public WinUI Preview endpoint and its Admin Console page."""

    app.extensions["preview_channel"] = PreviewChannel(connect, fernet, databasePath)
    # 测试和本地直接运行时不在后台联网。
    app.config.setdefault("PREVIEW_SYNC_ENABLED", "gunicorn" in sys.modules)
    hourly = HourlySync(app.extensions["preview_channel"], app.logger)
    blueprint = Blueprint("preview_channel", __name__, url_prefix="/admin/preview")

    def channel():
        return app.extensions["preview_channel"]

    @app.before_request
    def startHourlySync():
        if app.config["PREVIEW_SYNC_ENABLED"]:
            hourly.ensureStarted()

    # api.djcatpro.top 的 Nginx 只转发固定的几个路径；放在已经转发的 /app-store/ 下就不用改站点配置。
    @app.get("/app-store/client-preview")
    def latestPreview():
        # 与 Application Catalog 一样只在 API 域名上提供。
        apiHost = os.environ.get("DJCATAI_API_HOST", "api.djcatpro.top").lower()
        if request.host.partition(":")[0].lower() != apiHost:
            abort(404)
        release = channel().published()
        if release is None:
            return jsonify(latest_version=None)
        # latest_version 和 update_note 与正式版的更新接口同名，客户端用同一套代码读。
        return jsonify(
            latest_version=release["version"],
            update_note=release["note"],
            url=release["url"],
            size=release["size"],
            sha256=release["sha256"],
        )

    def statusHtml():
        status = channel().status() or {}
        checkedAt = datetime.fromtimestamp(status["checked_at"], _TIMEZONE) if "checked_at" in status else None
        return render_template(
            "_preview_status.html",
            release=channel().published(),
            status=status,
            checked_at=checkedAt.strftime("%Y-%m-%d %H:%M") if checkedAt else None,
        )

    def currentProgress():
        state = channel().progress()
        return describe(state) if state else None

    @blueprint.get("/")
    @loginRequired
    def page():
        try:
            storage, problem = channel().storage(), None
        except (PreviewSyncError, RuntimeError) as error:
            storage, problem = None, str(error)
        return render_template(
            "admin_preview.html",
            csrf_token=csrfToken(),
            current_page="preview",
            status_html=statusHtml(),
            progress=currentProgress(),
            storage=storage or DEFAULT_STORAGE,
            configured=storage is not None,
            problem=problem,
            repository=REPOSITORY,
            package_name=PACKAGE_NAME.format(tag="v<版本>"),
        )

    @blueprint.post("/storage")
    @loginRequired
    def saveStorage():
        checkCsrf()
        form = {name: request.form.get(name, "") for name in ("endpoint", "bucket", "region", "access_key", "secret_key")}
        try:
            channel().saveStorage(*form.values())
        except (ValueError, RuntimeError) as error:
            return adminResponse(str(error), "error", "preview_channel.page", 400)
        return adminResponse("对象存储配置已保存", "success", "preview_channel.page", navigate=True)

    @blueprint.post("/sync")
    @loginRequired
    def sync():
        checkCsrf()
        # 有新版本时要搬几十 MB，所以在后台做，页面照 /progress 显示进度条。已经有一个在做时就看它的。
        started = threading.Event()

        def run():
            try:
                channel().sync(started=started.set)
            except PreviewSyncError as error:
                app.logger.warning("预览版同步：%s", error)
            finally:
                started.set()

        threading.Thread(target=run, name="preview-sync-now", daemon=True).start()
        started.wait()
        return adminResponse("已开始同步", "info", "preview_channel.page", data={"watch": "preview-sync"})

    @blueprint.get("/progress")
    @loginRequired
    def progress():
        running = currentProgress()
        if running:
            return jsonify(progress=running)
        status = channel().status() or {}
        succeeded = status.get("ok", True)
        return jsonify(
            message=status.get("message", "") if succeeded else f"同步失败：{status['message']}",
            category="success" if succeeded else "error",
            replace={"preview-status": statusHtml()},
        )

    app.register_blueprint(blueprint)
