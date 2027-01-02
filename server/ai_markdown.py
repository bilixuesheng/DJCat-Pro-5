import base64
import hashlib
import json
import mimetypes
import os
import re
import secrets
import sqlite3
import threading
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from datetime import datetime, timedelta, timezone
from functools import wraps
from pathlib import Path
from urllib.parse import urlparse

import requests
from cryptography.fernet import Fernet, InvalidToken
from flask import (
    Flask,
    Response,
    abort,
    flash,
    jsonify,
    redirect,
    render_template,
    request,
    session,
    stream_with_context,
    url_for,
)
from werkzeug.security import check_password_hash

try:
    from . import ai_images
    from .ip_location import ipLocation
except ImportError:
    import ai_images
    from ip_location import ipLocation

DEFAULT_DAILY_QUOTA = 15
MAX_CONTENT_LENGTH = 24_000
MAX_CUSTOM_STYLE_LENGTH = 4_000
MAX_SYSTEM_PROMPT_LENGTH = 20_000
# 一次整理至多附 5 张图（客户端缩到长边 2400 px、每张压到 1.5 MB 以内），base64 后约 10 MB；
# Nginx 的 client_max_body_size 要跟着放到 12m。
MAX_REQUEST_IMAGES = 5
MAX_IMAGE_BYTES = 1_500_000
MAX_REQUEST_BYTES = 12 * 1024 * 1024
# Prompt Example 的图保存时由整理模型写成文字，整理时只发文字（docs/adr/0017）。
# 一条示例的图和老师一次整理的一样至多 5 张；描述是一起问的，再多就撞上网关的 150 秒。
MAX_IMAGE_TEXT_LENGTH = 6_000
PROCESSING_TIMEOUT = timedelta(minutes=15)
REQUEST_LOG_RETENTION_DAYS = 180
CONVERSION_LOG_RETENTION_DAYS = 30
DATABASE_PATH = Path(
    os.environ.get("DJCATAI_DATABASE_PATH", "ai_markdown_usage.sqlite3")
)
TIMEZONE = timezone(timedelta(hours=8))
PEAK_HOURS = ((9, 12), (14, 18))
DEEPSEEK_API = "https://api.deepseek.com/chat/completions"


def _httpsResponseChain(response, requestedUrl):
    urls = [requestedUrl]
    history = getattr(response, "history", ())
    if isinstance(history, (list, tuple)):
        urls.extend(
            item.url
            for item in history
            if isinstance(getattr(item, "url", None), str)
        )
    effectiveUrl = getattr(response, "url", None)
    urls.append(effectiveUrl if isinstance(effectiveUrl, str) else requestedUrl)
    for url in urls:
        try:
            if urlparse(url).scheme.lower() != "https":
                return False
        except ValueError:
            return False
    return True


DEFAULT_PROMPT_TEMPLATE = (
    "你现在需要转换用户的纯文本内容，用户发来的内容可能是一份作业清单，"
    "也可能是一份任务，你需要将其转换为简洁标准的markdown格式。\n"
    "你可以使用的markdown语法有：加粗**ABC**，分割线---（少用），分点- ，"
    "以及这个>。当遇到任务一部分是正常的任务，一部分是其他的警告比如要值日，"
    "必须要像下面的示例一样用---分开\n"
    "由于该内容需要在电脑屏幕上显示，尽量让行数不多。\n"
    "作业的学科不明确时，在学科标题处写【学科】。能从作业内容判断出学科时，"
    "可以写出具体学科，但务必确保准确，拿不准就写【学科】。\n"
    "【图1】【图2】这样的标记代表随后附上的第 1、2 张图片，图片可能就是作业内容。"
    "要在输出里放图片时，写它的标记。"
    "当整理原文中手动写了【图1】这样的标记时，为了避免冲突，标记可能写成〔图1〕、〖图1〗或【图片1】，意思相同。输出里请照这次正文里写的那种括号来写标记。"
)

DEFAULT_EXAMPLES = [
    (
        "语文作业做小册28页吧\n英语大册welcome部分\n物理大册往后做吧，然后复习",
        "**【语文】**\n- 做小册28页\n\n**【英语】**\n- 大册welcome部分\n\n"
        "**【物理】**\n- 大册往后做\n- 复习",
    ),
    (
        "语文作业：\n1、上周写的试卷。2、订正默写",
        "**【语文】**\n- 上周写的试卷\n- 订正默写",
    ),
    (
        "今天数学作业做大册103页\n值日人员到卫生区打扫",
        "**【数学】**\n- 做大册103页\n---\n**⚠️请值日人员到卫生区打扫⚠️**",
    ),
    (
        "英语中午做97页，值日",
        "**【英语】**\n- 做97页\n---\n**⚠️请值日人员到卫生区打扫⚠️**",
    ),
]

_LEGACY_SYSTEM_PROMPT = (
    "你现在需要转换用户的纯文本内容，用户发来的内容可能是一份作业清单，"
    "也可能是一份任务，你需要将其转换为简洁标准的markdown格式。\n"
    "你可以使用的markdown语法有：加粗**ABC**，分割线---（少用），分点- ，"
    "以及这个>。当遇到任务一部分是正常的任务，一部分是其他的警告比如要值日，"
    "必须要像下面的示例一样用---分开\n"
    "此处给一些格式示例：\n"
    "原输入：\n语文作业做小册28页吧\n英语大册welcome部分\n"
    "物理大册往后做吧，然后复习\n"
    "要求输出：\n**【语文】**\n- 做小册28页\n\n**【英语】**\n- 大册welcome部分"
    "\n\n**【物理】**\n- 大册往后做\n- 复习\n"
    "原输入：\n语文作业：\n1、上周写的试卷。2、订正默写\n"
    "要求输出：\n**【语文】**\n- 上周写的试卷\n- 订正默写\n\n"
    "**【英语】**\n- 大册的第五第六单元assessment\n\n"
    "**【物理】**\n- 今天写随堂小练40-42\n- 图片里内容添加到笔记上\n\n"
    "原输入：\n今天数学作业做大册103页\n值日人员到卫生区打扫\n"
    "要求输出：\n**【数学】**\n- 做大册103页\n---\n"
    "**⚠️请值日人员到卫生区打扫⚠️**\n\n"
    "原输入：\n英语中午做97页，值日\n"
    "要求输出：\n**【英语】**\n- 做97页\n---\n"
    "**⚠️请值日人员到卫生区打扫⚠️**\n\n"
    "由于该内容需要在电脑屏幕上显示，尽量让行数不多。"
)
DEEPSEEK_OFFLINE_MESSAGE = (
    "这不是你的问题，也不是我们的问题。\n"
    "DeepSeek 服务器已离线，请等待深度求索修复，这可能是间歇性的问题。"
)


def _upstreamFailureMessage(status):
    """How a failed DeepSeek call is explained to the teacher.

    Only a DeepSeek outage is "not our problem". A 4xx means DeepSeek is up and
    turned the request down -- a revoked key, an empty balance, a prompt grown
    past the context window -- and that is for the operator to fix.
    """
    if status == 429:
        return "AI 服务当前请求过多，请稍后再试。"
    if status is not None and 400 <= status < 500:
        return "AI 服务配置异常（如密钥失效或余额不足），请联系管理员处理。"
    return DEEPSEEK_OFFLINE_MESSAGE


CUSTOM_STYLE_PREFIX = """

以上为系统默认提示词，以下为用户希望自定义的微调提示词，若规则有冲突，请以下面的内容为准：
"""

# Windows 上 mimetypes 读注册表，那里没有 .woff2，字体会被当成 application/octet-stream 返回。
mimetypes.add_type("font/woff2", ".woff2")

app = Flask(__name__)
app.config.update(
    MAX_CONTENT_LENGTH=MAX_REQUEST_BYTES,
    PERMANENT_SESSION_LIFETIME=timedelta(hours=12),
    SESSION_COOKIE_HTTPONLY=True,
    SESSION_COOKIE_SAMESITE="Lax",
    SESSION_COOKIE_SECURE=True,
)
if os.environ.get("DJCATAI_ADMIN_SESSION_SECRET"):
    app.config["SECRET_KEY"] = os.environ["DJCATAI_ADMIN_SESSION_SECRET"]

_databaseInitLock = threading.Lock()
_initializedDatabases = {}


def _databaseIdentity(path, database):
    try:
        info = os.stat(path)
    except OSError:
        return None
    schemaVersion = database.execute("PRAGMA schema_version").fetchone()[0]
    # Inodes can be reused when a database is replaced at the same path. The
    # schema version distinguishes an empty replacement without tracking writes.
    return (info.st_dev, info.st_ino, schemaVersion)


def _migrateMachines(database):
    # last_location 为 NULL 表示这台机器自 Last Seen 加上属地以来还没上线过，
    # 空串才表示上线了但属地查不到。
    columns = {row[1] for row in database.execute("PRAGMA table_info(machines)")}
    if "last_location" not in columns:
        database.execute("ALTER TABLE machines ADD COLUMN last_location TEXT")


def _migrateImageColumns(database):
    logColumns = {row[1] for row in database.execute("PRAGMA table_info(conversion_logs)")}
    if "images" not in logColumns:
        database.execute(
            "ALTER TABLE conversion_logs ADD COLUMN images TEXT NOT NULL DEFAULT '[]'"
        )
    exampleColumns = {
        row[1] for row in database.execute("PRAGMA table_info(prompt_examples)")
    }
    if "images" not in exampleColumns:
        database.execute(
            "ALTER TABLE prompt_examples ADD COLUMN images TEXT NOT NULL DEFAULT '[]'"
        )
    if "builtin" not in exampleColumns:
        database.execute(
            "ALTER TABLE prompt_examples ADD COLUMN builtin INTEGER NOT NULL DEFAULT 0"
        )
        # 加标记之前改过内容的内置示例认不出来，只能当作管理员自己的示例。
        for inputText, outputText in DEFAULT_EXAMPLES:
            database.execute(
                "UPDATE prompt_examples SET builtin = 1 "
                "WHERE input_content = ? AND output_content = ?",
                (inputText, outputText),
            )
    if "source_log_id" not in exampleColumns:
        database.execute("ALTER TABLE prompt_examples ADD COLUMN source_log_id INTEGER")
        # 以前加入的示例不记来源：内容与某条已加入的整理记录一字不差才认它为来源。
        database.execute(
            """
            UPDATE prompt_examples SET source_log_id = (
                SELECT MAX(cl.id) FROM conversion_logs cl
                WHERE cl.status = 'approved'
                  AND cl.input_content = prompt_examples.input_content
                  AND cl.output_content = prompt_examples.output_content
            )
            WHERE builtin = 0
            """
        )
    database.commit()


def _insertBuiltinExamples(database, now):
    database.executemany(
        """
        INSERT INTO prompt_examples(
            input_content, output_content, sort_order, created_at, builtin
        )
        VALUES (?, ?, ?, ?, 1)
        """,
        [
            (inputText, outputText, index, now)
            for index, (inputText, outputText) in enumerate(DEFAULT_EXAMPLES)
        ],
    )


def _migratePromptExamples(database):
    existing = database.execute(
        "SELECT COUNT(*) FROM prompt_examples"
    ).fetchone()[0]
    if existing:
        return
    _insertBuiltinExamples(database, _nowIso())
    stored = database.execute(
        "SELECT value FROM settings WHERE key = 'system_prompt'"
    ).fetchone()
    if stored and stored[0].strip() == _LEGACY_SYSTEM_PROMPT.strip():
        database.execute(
            "UPDATE settings SET value = ? WHERE key = 'system_prompt'",
            (DEFAULT_PROMPT_TEMPLATE,),
        )
    database.commit()


def _promptExamples():
    with closing(_connect()) as database:
        return database.execute(
            "SELECT input_content, output_content, images FROM prompt_examples "
            "ORDER BY sort_order, id"
        ).fetchall()


def _imageDirectory(kind):
    return ai_images.imageDirectory(DATABASE_PATH, kind)


def _imageMarker(image):
    return image.get("marker") or ai_images.CANONICAL_TEMPLATE.format(image["n"])


def _storedImageParts(kind, images):
    """[(marker, data, fileName), …] for images still on disk."""
    directory = _imageDirectory(kind)
    parts = []
    for image in sorted(images, key=lambda item: item["n"]):
        data = ai_images.readImage(directory, image["file"])
        if data is not None:
            parts.append((_imageMarker(image), data, image["file"]))
    return parts


def _exampleUserContent(text, images):
    """A Prompt Example's input: described pictures as words after the text.

    Examples saved before pictures were described still send the picture itself.
    """
    images = sorted(images, key=lambda item: item["n"])
    described = [(_imageMarker(image), image["text"]) for image in images if image.get("text")]
    pictures = _storedImageParts("examples", [image for image in images if not image.get("text")])
    return ai_images.userContent(ai_images.describedText(text, described), pictures)


def _exampleMessages(rows):
    """Each Prompt Example as a user/assistant turn."""
    messages = []
    for row in rows:
        images = ai_images.parseImages(row["images"])
        messages.append(
            {"role": "user", "content": _exampleUserContent(row["input_content"], images)}
        )
        messages.append({"role": "assistant", "content": row["output_content"]})
    return messages


def _systemPrompt(customStyle):
    template = (
        _setting("system_prompt", DEFAULT_PROMPT_TEMPLATE).strip()
        or DEFAULT_PROMPT_TEMPLATE
    )
    customStyle = customStyle.strip()
    if not customStyle:
        return template
    return f"{template}{CUSTOM_STYLE_PREFIX}{customStyle}"


def _conversionMessages(customStyle, content, images=()):
    """What the model is sent: rules, the Prompt Examples as earlier turns, then the teacher.

    Prompt Examples used to be written into the system prompt as text; they are
    turns now because their images can only travel inside a message.
    """
    return [
        {"role": "system", "content": _systemPrompt(customStyle)},
        *_exampleMessages(_promptExamples()),
        {"role": "user", "content": ai_images.userContent(content, list(images))},
    ]


def _machineId(value):
    if (
        not isinstance(value, str)
        or len(value) != 64
        or any(char not in "0123456789abcdef" for char in value)
    ):
        raise ValueError("无效的设备标识")

    salt = os.environ.get("DJCATAI_RATE_LIMIT_SALT")
    if not salt:
        raise RuntimeError("服务器未配置 DJCATAI_RATE_LIMIT_SALT")
    return hashlib.sha256(f"{salt}:{value}".encode()).hexdigest()


def _today():
    return datetime.now(TIMEZONE).date().isoformat()


def _nowIso():
    return datetime.now(TIMEZONE).isoformat(timespec="seconds")


def _quotaCost(now=None, peakEnabled=None):
    if peakEnabled is None:
        peakEnabled = _setting("peak_enabled", "1") == "1"
    if not peakEnabled:
        return 1
    now = (now or datetime.now(TIMEZONE)).astimezone(TIMEZONE)
    hour = now.hour
    if not any(start <= hour < end for start, end in PEAK_HOURS):
        return 1
    if _setting("holiday_exempt", "0") == "1" and _isOffPeakDay(now):
        return 1
    return 2


# holiday-cn 按国务院每年的放假通知整理，逐日列出放假日和调休补班日，
# 正好是"相对正常周一至周五"的全部例外。nager.at 每个节日只给一天
# （2026 年春节只有 02-17、国庆只有 10-01、清明没有），也不含补班日。
HOLIDAY_CALENDAR_URL = (
    "https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{year}.json"
)


def _isOffPeakDay(now=None):
    """Whether DeepSeek treats the whole of `now`'s day as off-peak.

    The rule is the official Chinese working calendar, not the day of the week:
    a statutory holiday is off-peak for the whole break, weekdays it borrows
    included, and a make-up working day (调休补班) is peak even on a weekend.
    The calendar therefore has to be consulted before the weekday; only days
    the schedule does not mention fall back to Saturday-Sunday off-peak.
    """
    now = (now or datetime.now(TIMEZONE)).astimezone(TIMEZONE)
    try:
        _refreshHolidayCache()
    except Exception:
        pass
    offDay = _offPeakCalendar().get(now.strftime("%Y-%m-%d"))
    if offDay is not None:
        return offDay
    return now.weekday() >= 5


def _storedCalendar():
    with closing(_connect()) as database:
        row = database.execute(
            "SELECT value FROM settings WHERE key = 'holiday_calendar'"
        ).fetchone()
    if not row:
        return None, {}
    try:
        data = json.loads(row[0])
        days = data.get("days", {})
        if not isinstance(days, dict):
            return data.get("refreshed"), {}
        return data.get("refreshed"), {day: bool(off) for day, off in days.items()}
    except (json.JSONDecodeError, AttributeError):
        return None, {}


def _offPeakCalendar():
    """Dates the official schedule mentions, mapped to whether they are days off."""
    return _storedCalendar()[1]


def _refreshHolidayCache():
    today = _today()
    refreshed, known = _storedCalendar()
    if refreshed == today:
        return bool(known)

    year = datetime.now(TIMEZONE).year
    fetched, loadedYears = {}, set()
    for y in (year, year + 1):
        try:
            response = requests.get(HOLIDAY_CALENDAR_URL.format(year=y), timeout=10)
            if not response.ok:
                continue  # 次年的安排通常到年底才公布
            for item in response.json()["days"]:
                fetched[str(item["date"])] = bool(item["isOffDay"])
            loadedYears.add(str(y))
        except (requests.RequestException, KeyError, TypeError, ValueError):
            pass

    # 拉到的年份以新数据为准（国务院偶尔发补充通知）；没拉到的年份保留已知日期。
    # 失败也记下"今天已试过"：这里在峰时的每个整理请求和每 10 秒的仪表盘轮询里
    # 都会被调用，不落缓存就会一遍遍等满超时。
    days = {day: off for day, off in known.items() if day[:4] not in loadedYears}
    days.update(fetched)
    cache = json.dumps({"refreshed": today, "days": days}, sort_keys=True)
    with closing(_connect()) as database:
        _putSetting(database, "holiday_calendar", cache)
        # 旧的 holiday_cache 只存放假日期、没有补班日，不能当作这份日历用。
        database.execute("DELETE FROM settings WHERE key = 'holiday_cache'")
        database.commit()
    return bool(loadedYears)


def _connect():
    DATABASE_PATH.parent.mkdir(parents=True, exist_ok=True)
    database = sqlite3.connect(DATABASE_PATH, timeout=10)
    database.row_factory = sqlite3.Row
    database.execute("PRAGMA foreign_keys = ON")
    databaseKey = str(DATABASE_PATH.resolve())
    identity = _databaseIdentity(databaseKey, database)
    if _initializedDatabases.get(databaseKey) != identity:
        with _databaseInitLock:
            identity = _databaseIdentity(databaseKey, database)
            if _initializedDatabases.get(databaseKey) != identity:
                database.executescript(
                    """
        PRAGMA journal_mode = WAL;
        CREATE TABLE IF NOT EXISTS usage (
            day TEXT NOT NULL,
            machine_id TEXT NOT NULL,
            count INTEGER NOT NULL,
            PRIMARY KEY (day, machine_id)
        );
        CREATE TABLE IF NOT EXISTS machines (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            machine_id TEXT NOT NULL UNIQUE,
            registered_at TEXT NOT NULL,
            last_seen_at TEXT NOT NULL,
            last_location TEXT
        );
        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS quota_overrides (
            machine_id TEXT PRIMARY KEY,
            daily_limit INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS request_log (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            day TEXT NOT NULL,
            machine_id TEXT NOT NULL,
            requested_at TEXT NOT NULL,
            cost INTEGER NOT NULL,
            status TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS request_log_day_idx ON request_log(day);
        CREATE INDEX IF NOT EXISTS request_log_machine_idx
            ON request_log(machine_id);
        CREATE INDEX IF NOT EXISTS request_log_status_requested_idx
            ON request_log(status, requested_at);
        CREATE TABLE IF NOT EXISTS request_daily_stats (
            day TEXT PRIMARY KEY,
            requests INTEGER NOT NULL DEFAULT 0,
            success INTEGER NOT NULL DEFAULT 0,
            failed INTEGER NOT NULL DEFAULT 0,
            consumed INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS machine_request_totals (
            machine_id TEXT PRIMARY KEY,
            requests INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS conversion_logs (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            machine_id TEXT NOT NULL,
            input_content TEXT NOT NULL,
            output_content TEXT NOT NULL,
            custom_style TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            status TEXT NOT NULL DEFAULT 'pending',
            images TEXT NOT NULL DEFAULT '[]'
        );
        CREATE INDEX IF NOT EXISTS conversion_logs_status_idx
            ON conversion_logs(status);
        CREATE INDEX IF NOT EXISTS conversion_logs_created_idx
            ON conversion_logs(created_at);
        CREATE TABLE IF NOT EXISTS prompt_examples (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            input_content TEXT NOT NULL,
            output_content TEXT NOT NULL,
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            images TEXT NOT NULL DEFAULT '[]',
            builtin INTEGER NOT NULL DEFAULT 0,
            source_log_id INTEGER
        );
        INSERT OR IGNORE INTO machines(machine_id, registered_at, last_seen_at)
        SELECT
            machine_id,
            MIN(day) || 'T00:00:00+08:00',
            MAX(day) || 'T00:00:00+08:00'
        FROM usage
        GROUP BY machine_id;
                    """
                )
                _migrateMachines(database)
                _migrateImageColumns(database)
                _migratePromptExamples(database)
                _initializedDatabases[databaseKey] = _databaseIdentity(
                    databaseKey, database
                )
    return database


def _putSetting(database, key, value):
    database.execute(
        "INSERT INTO settings(key, value) VALUES (?, ?) "
        "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
        (key, value),
    )


def _setting(key, default=None):
    with closing(_connect()) as database:
        row = database.execute(
            "SELECT value FROM settings WHERE key = ?", (key,)
        ).fetchone()
    return row["value"] if row else default


def _defaultDailyQuota():
    try:
        return max(1, min(10_000, int(_setting("daily_limit", DEFAULT_DAILY_QUOTA))))
    except (TypeError, ValueError):
        return DEFAULT_DAILY_QUOTA


def _dailyQuota(machineId):
    """这台机器的 Daily Quota：有 Quota Override 用它，否则用 Default Daily Quota。

    Quota Override 可以是 0（停用），判断时不能拿真值测试。
    """
    with closing(_connect()) as database:
        row = database.execute(
            "SELECT daily_limit FROM quota_overrides WHERE machine_id = ?",
            (machineId,),
        ).fetchone()
    return _defaultDailyQuota() if row is None else row[0]


def _deepseekModel():
    return _setting("deepseek_model", "deepseek-v4-flash")


def _fernet():
    """加密后台保存的密钥用的那一把。标准格式的照用，末尾的「=」丢了就补上；别的够长的随机值也行。"""
    key = os.environ.get("DJCATAI_SETTINGS_KEY", "").strip(" \"'").rstrip("=")
    if not key:
        raise RuntimeError("服务器未配置 DJCATAI_SETTINGS_KEY")
    try:
        return Fernet((key + "=" * (-len(key) % 4)).encode())
    except (TypeError, ValueError) as error:
        if len(key) < 32:
            raise RuntimeError(f"DJCATAI_SETTINGS_KEY 格式无效：只有 {len(key)} 个字符，至少要 32 个") from error
        return Fernet(base64.urlsafe_b64encode(hashlib.sha256(key.encode()).digest()))


def _deepseekApiKey():
    encrypted = _setting("deepseek_api_key")
    if not encrypted:
        return os.environ.get("DEEPSEEK_API_KEY", "")
    try:
        return _fernet().decrypt(encrypted.encode()).decode()
    except (InvalidToken, UnicodeDecodeError) as error:
        raise RuntimeError("面板中保存的 DeepSeek API Key 无法解密") from error


def _saveAISettings(
    dailyLimit,
    peakEnabled,
    model,
    apiKey="",
    clearApiKey=False,
    holidayExempt=False,
):
    settings = [
        ("daily_limit", str(dailyLimit)),
        ("peak_enabled", "1" if peakEnabled else "0"),
        ("deepseek_model", model),
        ("holiday_exempt", "1" if holidayExempt else "0"),
    ]
    if apiKey and not clearApiKey:
        settings.append(
            (
                "deepseek_api_key",
                _fernet().encrypt(apiKey.encode()).decode(),
            )
        )
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        for key, value in settings:
            _putSetting(database, key, value)
        if clearApiKey:
            database.execute("DELETE FROM settings WHERE key = 'deepseek_api_key'")
        database.commit()


def _saveSystemPrompt(systemPrompt):
    with closing(_connect()) as database:
        _putSetting(database, "system_prompt", systemPrompt)
        database.commit()


def _resetSystemPrompt():
    # 删掉而不是写入默认原文：没有保存值时一直跟随代码里的默认模板，
    # 以后默认模板更新也能生效。
    with closing(_connect()) as database:
        database.execute("DELETE FROM settings WHERE key = 'system_prompt'")
        database.commit()


def _requestLocation():
    # Nginx 用自己看到的来源地址覆盖 X-Real-IP，后端只监听 127.0.0.1，客户端伪造不了它。
    return ipLocation(request.headers.get("X-Real-IP") or request.remote_addr)


def _registerMachine(machineId, location):
    """Register the machine if needed and record its Last Seen and IP Location."""
    now = _nowIso()
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        row = database.execute(
            "SELECT id FROM machines WHERE machine_id = ?", (machineId,)
        ).fetchone()
        if row:
            machineNumber = row["id"]
            database.execute(
                "UPDATE machines SET last_seen_at = ?, last_location = ? WHERE id = ?",
                (now, location, machineNumber),
            )
        else:
            cursor = database.execute(
                """
                INSERT INTO machines(machine_id, registered_at, last_seen_at, last_location)
                VALUES (?, ?, ?, ?)
                """,
                (machineId, now, now, location),
            )
            machineNumber = cursor.lastrowid
        database.commit()
    return f"DJ-{machineNumber:06d}"


def _registeredMachineCode(machineId):
    with closing(_connect()) as database:
        row = database.execute(
            "SELECT id FROM machines WHERE machine_id = ?", (machineId,)
        ).fetchone()
    return f"DJ-{row['id']:06d}" if row else ""


def _recordFailedRequest(machineId, cost, day=None):
    day = day or _today()
    with closing(_connect()) as database:
        database.execute(
            """
            INSERT INTO request_log(day, machine_id, requested_at, cost, status)
            VALUES (?, ?, ?, ?, 'failed')
            """,
            (day, machineId, _nowIso(), cost),
        )
        database.commit()


def _requestFinished(requestId, success, machineId=None, cost=0, day=None):
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        cursor = database.execute(
            """
            UPDATE request_log SET status = ?
            WHERE id = ? AND status = 'processing'
            """,
            ("success" if success else "failed", requestId),
        )
        if cursor.rowcount != 1:
            database.commit()
            return False
        if not success and machineId:
            database.execute(
                """
                UPDATE usage SET count = count - ?
                WHERE day = ? AND machine_id = ? AND count >= ?
                """,
                (cost, day or _today(), machineId, cost),
            )
        database.commit()
    return True


def _recoverStaleRequests():
    cutoff = (datetime.now(TIMEZONE) - PROCESSING_TIMEOUT).isoformat(
        timespec="seconds"
    )
    with closing(_connect()) as database:
        rows = database.execute(
            """
            SELECT id, day, machine_id, cost
            FROM request_log
            WHERE status = 'processing' AND requested_at < ?
            """,
            (cutoff,),
        ).fetchall()
        if not rows:
            return 0
        database.execute("BEGIN IMMEDIATE")
        for row in rows:
            cursor = database.execute(
                """
                UPDATE request_log SET status = 'failed'
                WHERE id = ? AND status = 'processing'
                """,
                (row["id"],),
            )
            if cursor.rowcount != 1:
                continue
            database.execute(
                """
                UPDATE usage SET count = MAX(0, count - ?)
                WHERE day = ? AND machine_id = ?
                """,
                (row["cost"], row["day"], row["machine_id"]),
            )
        database.commit()
    return len(rows)


def _rollupOldRequests():
    cutoff = (
        datetime.now(TIMEZONE).date() - timedelta(days=REQUEST_LOG_RETENTION_DAYS)
    ).isoformat()
    today = _today()
    with closing(_connect()) as database:
        marker = database.execute(
            "SELECT value FROM settings WHERE key = 'request_log_rollup_day'"
        ).fetchone()
        if marker and marker[0] == today:
            return 0
        database.execute("BEGIN IMMEDIATE")
        marker = database.execute(
            "SELECT value FROM settings WHERE key = 'request_log_rollup_day'"
        ).fetchone()
        if marker and marker[0] == today:
            database.commit()
            return 0
        candidate = database.execute(
            """
            SELECT 1 FROM request_log
            WHERE day < ? AND status <> 'processing'
            LIMIT 1
            """,
            (cutoff,),
        ).fetchone()
        if not candidate:
            _putSetting(database, "request_log_rollup_day", today)
            database.commit()
            return 0
        dailyRows = database.execute(
            """
            SELECT day, COUNT(*) AS requests,
                   SUM(CASE WHEN status = 'success' THEN 1 ELSE 0 END) AS success,
                   SUM(CASE WHEN status = 'failed' THEN 1 ELSE 0 END) AS failed,
                   SUM(CASE WHEN status = 'success' THEN cost ELSE 0 END) AS consumed
            FROM request_log
            WHERE day < ? AND status <> 'processing'
            GROUP BY day
            """,
            (cutoff,),
        ).fetchall()
        machineRows = database.execute(
            """
            SELECT machine_id, COUNT(*) AS requests
            FROM request_log
            WHERE day < ? AND status <> 'processing'
            GROUP BY machine_id
            """,
            (cutoff,),
        ).fetchall()
        database.executemany(
            """
            INSERT INTO request_daily_stats(day, requests, success, failed, consumed)
            VALUES (?, ?, ?, ?, ?)
            ON CONFLICT(day) DO UPDATE SET
                requests = requests + excluded.requests,
                success = success + excluded.success,
                failed = failed + excluded.failed,
                consumed = consumed + excluded.consumed
            """,
            [
                (
                    row["day"],
                    row["requests"],
                    row["success"],
                    row["failed"],
                    row["consumed"],
                )
                for row in dailyRows
            ],
        )
        database.executemany(
            """
            INSERT INTO machine_request_totals(machine_id, requests)
            VALUES (?, ?)
            ON CONFLICT(machine_id) DO UPDATE SET
                requests = requests + excluded.requests
            """,
            [(row["machine_id"], row["requests"]) for row in machineRows],
        )
        database.execute(
            "DELETE FROM request_log WHERE day < ? AND status <> 'processing'",
            (cutoff,),
        )
        database.execute("DELETE FROM usage WHERE day < ?", (cutoff,))
        _putSetting(database, "request_log_rollup_day", today)
        database.commit()
    return len(dailyRows)


def _remaining(machineId, day=None, limit=None):
    day = day or _today()
    if limit is None:
        limit = _dailyQuota(machineId)
    with closing(_connect()) as database:
        row = database.execute(
            "SELECT count FROM usage WHERE day = ? AND machine_id = ?",
            (day, machineId),
        ).fetchone()
    return max(0, limit - (row[0] if row else 0))


def _claimInTransaction(database, machineId, cost, day, limit):
    row = database.execute(
        "SELECT count FROM usage WHERE day = ? AND machine_id = ?",
        (day, machineId),
    ).fetchone()
    count = row[0] if row else 0
    if count + cost > limit:
        return -1

    database.execute(
        """
        INSERT INTO usage (day, machine_id, count) VALUES (?, ?, ?)
        ON CONFLICT(day, machine_id) DO UPDATE SET count = count + excluded.count
        """,
        (day, machineId, cost),
    )
    return limit - count - cost


def _claimRequest(machineId, cost, day, limit):
    _recoverStaleRequests()
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        remaining = _claimInTransaction(database, machineId, cost, day, limit)
        if remaining < 0:
            database.rollback()
            return -1, None
        cursor = database.execute(
            """
            INSERT INTO request_log(day, machine_id, requested_at, cost, status)
            VALUES (?, ?, ?, ?, 'processing')
            """,
            (day, machineId, _nowIso(), cost),
        )
        database.commit()
    return remaining, cursor.lastrowid


def _error(message, status):
    response = jsonify({"message": message})
    response.status_code = status
    return response


@app.errorhandler(413)
def _requestTooLarge(error):
    return _error("请求内容过大", 413)


@app.post("/ai/markdown/register")
def registerMachine():
    try:
        machineId = _machineId((request.get_json(silent=True) or {}).get("machine_id"))
        return jsonify(
            {"machine_code": _registerMachine(machineId, _requestLocation())}
        )
    except ValueError as error:
        return _error(str(error), 400)
    except (RuntimeError, sqlite3.Error) as error:
        return _error(str(error), 503)


@app.get("/ai/markdown/quota")
def quota():
    try:
        machineId = _machineId(request.args.get("machine_id"))
        machineCode = _registeredMachineCode(machineId)
        if not machineCode:
            return _error("设备尚未注册", 404)
        _registerMachine(machineId, _requestLocation())
        _recoverStaleRequests()
        peakEnabled = _setting("peak_enabled", "1") == "1"
        limit = _dailyQuota(machineId)
        return jsonify(
            {
                "remaining": _remaining(machineId, limit=limit),
                "limit": limit,
                "cost": _quotaCost(peakEnabled=peakEnabled),
                "peak_enabled": peakEnabled,
                "machine_code": machineCode,
            }
        )
    except ValueError as error:
        return _error(str(error), 400)
    except (RuntimeError, sqlite3.Error) as error:
        return _error(str(error), 503)


@app.post("/ai/markdown")
def convert():
    if request.content_length and request.content_length > MAX_REQUEST_BYTES:
        return _error("请求内容过大", 413)
    try:
        apiKey = _deepseekApiKey()
    except RuntimeError as error:
        return _error(str(error), 503)
    if not apiKey:
        return _error("服务器未配置 DEEPSEEK_API_KEY", 503)

    body = request.get_json(silent=True) or {}
    content = body.get("content")
    if not isinstance(content, str) or not content.strip():
        return _error("请输入要转换的内容", 400)
    if len(content) > MAX_CONTENT_LENGTH:
        return _error(f"输入内容不能超过 {MAX_CONTENT_LENGTH} 个字符", 400)

    customStyle = body.get("custom_style", "")
    if not isinstance(customStyle, str):
        return _error("自定义 Markdown 风格必须是文本", 400)
    if len(customStyle) > MAX_CUSTOM_STYLE_LENGTH:
        return _error(
            f"自定义 Markdown 风格不能超过 {MAX_CUSTOM_STYLE_LENGTH} 个字符",
            400,
        )
    try:
        images = _requestImages(body.get("images", []), content)
    except ai_images.ImageError as error:
        return _error(str(error), 400)

    try:
        machineId = _machineId(body.get("machine_id"))
    except ValueError as error:
        return _error(str(error), 400)
    except RuntimeError as error:
        return _error(str(error), 503)

    day = _today()
    try:
        _registerMachine(machineId, _requestLocation())
        limit = _dailyQuota(machineId)
        cost = _quotaCost()
        model = _deepseekModel()
        messages = _conversionMessages(customStyle, content.strip(), images)
    except (RuntimeError, sqlite3.Error):
        return _error("AI 配置暂时不可用，请稍后再试。", 503)
    try:
        remaining, requestId = _claimRequest(machineId, cost, day, limit)
    except sqlite3.Error:
        return _error("额度服务暂时不可用，请稍后再试。", 503)
    if remaining < 0:
        remaining = _remaining(machineId, day, limit)
        _recordFailedRequest(machineId, 0, day)
        if not limit:
            message = "这台电脑的 AI 整理已被管理员停用。"
        elif remaining:
            message = "当前为双倍时段，剩余额度不足，请在非双倍时段再试。"
        else:
            message = "今天的转换额度已用完，请明天再试。"
        response = _error(message, 429)
        response.headers["X-RateLimit-Limit"] = str(limit)
        response.headers["X-RateLimit-Remaining"] = str(remaining)
        response.headers["X-RateLimit-Cost"] = str(cost)
        return response

    upstream = None
    try:
        upstream = requests.post(
            DEEPSEEK_API,
            headers={
                "Authorization": f"Bearer {apiKey}",
                "Content-Type": "application/json",
            },
            json={
                "model": model,
                "messages": messages,
                "thinking": {"type": "disabled"},
                "stream": True,
                "max_tokens": 8192,
            },
            stream=True,
            timeout=(10, 120),
        )
        if not _httpsResponseChain(upstream, DEEPSEEK_API):
            raise requests.RequestException("AI 服务连接未保持 HTTPS")
        upstream.raise_for_status()
    except requests.RequestException as error:
        if upstream is not None:
            upstream.close()
        _requestFinished(requestId, False, machineId, cost, day)
        status = getattr(getattr(error, "response", None), "status_code", None)
        return _error(_upstreamFailureMessage(status), 502)
    except (TypeError, ValueError):
        if upstream is not None:
            upstream.close()
        _requestFinished(requestId, False, machineId, cost, day)
        return _error("AI 服务暂时不可用，请稍后再试。", 502)

    @stream_with_context
    def stream():
        completed = False
        outputChunks = []
        try:
            for line in upstream.iter_lines(chunk_size=1):
                if line:
                    if line.startswith(b"data:") and line[5:].strip() == b"[DONE]":
                        completed = True
                    else:
                        _collectOutputChunk(line, outputChunks)
                    yield line + b"\n\n"
        finally:
            try:
                upstream.close()
            finally:
                _requestFinished(
                    requestId,
                    completed,
                    machineId if not completed else None,
                    cost,
                    day,
                )
                if completed:
                    outputText = "".join(outputChunks)
                    if outputText.strip():
                        _saveConversionLog(
                            machineId, content.strip(), outputText, customStyle, images
                        )

    return Response(
        stream(),
        content_type="text/event-stream; charset=utf-8",
        headers={
            "Cache-Control": "no-cache",
            "X-Accel-Buffering": "no",
            "X-RateLimit-Limit": str(limit),
            "X-RateLimit-Remaining": str(remaining),
            "X-RateLimit-Cost": str(cost),
        },
    )


def _collectOutputChunk(line, chunks):
    if not line.startswith(b"data:"):
        return
    payload = line[5:].strip()
    if not payload or payload == b"[DONE]":
        return
    try:
        data = json.loads(payload)
        delta = data.get("choices", [{}])[0].get("delta", {})
        content = delta.get("content")
        if content:
            chunks.append(content)
    except (json.JSONDecodeError, IndexError, AttributeError):
        pass


def _requestImages(value, content):
    """The images a conversion request carries: [(marker, data, fileName), …].

    The teacher's client sends each image with the Image Marker that stands for
    it in the text; an image whose marker is not in the text could never be put
    back, so it is turned away rather than forwarded.
    """
    if value in (None, []):
        return []
    if not isinstance(value, list):
        raise ai_images.ImageError("图片数据无效")
    if len(value) > MAX_REQUEST_IMAGES:
        raise ai_images.ImageError(
            f"一次最多附 {MAX_REQUEST_IMAGES} 张图片，请删掉多余的图片后再整理"
        )
    images = []
    seen = set()
    for item in value:
        marker = item.get("marker") if isinstance(item, dict) else None
        _, number = ai_images.markerStyle(marker)
        if number is None or marker not in content or marker in seen:
            raise ai_images.ImageError("图片标记无效")
        seen.add(marker)
        data, extension = ai_images.decodeImage(item.get("data"), MAX_IMAGE_BYTES)
        fileName = f"{hashlib.sha256(data).hexdigest()}.{extension}"
        images.append((marker, data, fileName))
    return images


def _saveConversionLog(machineId, inputContent, outputContent, customStyle, images=()):
    try:
        stored = []
        for marker, data, fileName in images:
            ai_images.storeImage(
                _imageDirectory("logs"), data, fileName.rsplit(".", 1)[1]
            )
            stored.append(
                {"n": ai_images.markerStyle(marker)[1], "file": fileName, "marker": marker}
            )
        with closing(_connect()) as database:
            database.execute(
                """
                INSERT INTO conversion_logs
                    (machine_id, input_content, output_content, custom_style,
                     created_at, images)
                VALUES (?, ?, ?, ?, ?, ?)
                """,
                (
                    machineId,
                    inputContent,
                    outputContent,
                    customStyle,
                    _nowIso(),
                    ai_images.dumpImages(stored),
                ),
            )
            database.commit()
        # 挂在写入路径上（每天至多执行一次）：管理员不打开记录页也要清。
        _cleanupConversionLogs()
    except (sqlite3.Error, OSError):
        pass


def _cleanupConversionLogs():
    cutoff = (
        datetime.now(TIMEZONE).date() - timedelta(days=CONVERSION_LOG_RETENTION_DAYS)
    ).isoformat()
    today = _today()
    with closing(_connect()) as database:
        marker = database.execute(
            "SELECT value FROM settings WHERE key = 'conversion_log_cleanup_day'"
        ).fetchone()
        if marker and marker[0] == today:
            return 0
        database.execute("BEGIN IMMEDIATE")
        marker = database.execute(
            "SELECT value FROM settings WHERE key = 'conversion_log_cleanup_day'"
        ).fetchone()
        if marker and marker[0] == today:
            database.commit()
            return 0
        deleted = database.execute(
            "DELETE FROM conversion_logs WHERE created_at < ? AND status = 'pending'",
            (cutoff,),
        ).rowcount
        # 已审批的记录文字留着，图片和待审的一样只留 30 天；加进示例的图另有一份。
        database.execute(
            "UPDATE conversion_logs SET images = '[]' "
            "WHERE created_at < ? AND images != '[]'",
            (cutoff,),
        )
        _putSetting(database, "conversion_log_cleanup_day", today)
        database.commit()
    _removeUnusedLogImages()
    return deleted


def _referencedImages(table):
    with closing(_connect()) as database:
        rows = database.execute(
            f"SELECT images FROM {table} WHERE images != '[]'"
        ).fetchall()
    return {
        image["file"] for row in rows for image in ai_images.parseImages(row["images"])
    }


def _removeUnusedLogImages():
    try:
        ai_images.removeUnreferenced(
            _imageDirectory("logs"), _referencedImages("conversion_logs")
        )
    except (sqlite3.Error, OSError):
        pass


def _removeUnusedExampleImages():
    try:
        ai_images.removeUnreferenced(
            _imageDirectory("examples"), _referencedImages("prompt_examples")
        )
    except (sqlite3.Error, OSError):
        pass


def _adminHost():
    return os.environ.get("DJCATAI_ADMIN_HOST", "dash.djcatpro.top").lower()


def _onAdminHost():
    return request.host.partition(":")[0].lower() == _adminHost()


def _adminConfigured():
    return all(
        (
            app.secret_key,
            os.environ.get("DJCATAI_ADMIN_USERNAME"),
            os.environ.get("DJCATAI_ADMIN_PASSWORD_HASH"),
        )
    )


def _csrfToken():
    token = session.get("csrf_token")
    if not token:
        token = secrets.token_urlsafe(32)
        session["csrf_token"] = token
    return token


def _checkCsrf():
    expected = session.get("csrf_token", "")
    received = request.form.get("csrf_token", "")
    if not expected or not secrets.compare_digest(expected, received):
        abort(400, "无效的请求令牌")


def _isAjaxRequest():
    return request.headers.get("X-Requested-With") == "XMLHttpRequest" or (
        request.accept_mimetypes.best == "application/json"
    )


def _adminResponse(
    message,
    category,
    endpoint,
    status=200,
    urlValues=None,
    renderer=None,
    navigate=False,
    data=None,
):
    """Answer an admin form the way it was submitted.

    An async form gets JSON: ``navigate`` tells admin.js to go to ``endpoint``
    (the message is flashed so it shows up there), ``data`` carries what else
    admin.js acts on: values the page updates in place, or the version to wait
    for before navigating. A plain form gets the flash and a redirect.
    """
    if _isAjaxRequest():
        if navigate:
            flash(message, category)
            return jsonify(
                message=message,
                category=category,
                redirect=url_for(endpoint, **(urlValues or {})),
                **(data or {}),
            ), status
        return jsonify(message=message, category=category, **(data or {})), status
    flash(message, category)
    if renderer is not None:
        return renderer(), status
    return redirect(url_for(endpoint, **(urlValues or {})))


def _adminRoute(view):
    @wraps(view)
    def wrapped(*args, **kwargs):
        if not _onAdminHost():
            abort(404)
        if not _adminConfigured():
            return "管理面板环境变量未配置完整", 503
        return view(*args, **kwargs)

    return wrapped


def _loginRequired(view):
    @wraps(view)
    @_adminRoute
    def wrapped(*args, **kwargs):
        if not session.get("admin"):
            return redirect(url_for("adminLogin"))
        return view(*args, **kwargs)

    return wrapped


def _dashboardStats():
    day = _today()
    retentionStart = (
        datetime.now(TIMEZONE).date() - timedelta(days=REQUEST_LOG_RETENTION_DAYS)
    ).isoformat()
    _recoverStaleRequests()
    _rollupOldRequests()
    if _setting("holiday_exempt", "0") == "1":
        try:
            _refreshHolidayCache()
        except Exception:
            pass
    with closing(_connect()) as database:
        machines = database.execute("SELECT COUNT(*) FROM machines").fetchone()[0]
        consumed = database.execute(
            "SELECT COALESCE(SUM(count), 0) FROM usage WHERE day = ?", (day,)
        ).fetchone()[0]
        recentStats = database.execute(
            """
            SELECT
                COUNT(*) AS requests,
                COALESCE(SUM(CASE WHEN status = 'success' THEN 1 ELSE 0 END), 0) AS success,
                COALESCE(SUM(CASE WHEN status = 'failed' THEN 1 ELSE 0 END), 0) AS failed,
                COALESCE(SUM(CASE WHEN day = ? THEN 1 ELSE 0 END), 0) AS today_requests,
                COALESCE(SUM(CASE WHEN day = ? AND status = 'success' THEN 1 ELSE 0 END), 0) AS today_success,
                COALESCE(SUM(CASE WHEN day = ? AND status = 'failed' THEN 1 ELSE 0 END), 0) AS today_failed,
                COALESCE(SUM(CASE WHEN day = ? AND status = 'processing' THEN 1 ELSE 0 END), 0) AS today_processing
            FROM request_log WHERE day >= ?
            """,
            (day, day, day, day, retentionStart),
        ).fetchone()
        summaryStats = database.execute(
            """
            SELECT COALESCE(SUM(requests), 0) AS requests,
                   COALESCE(SUM(success), 0) AS success,
                   COALESCE(SUM(failed), 0) AS failed
            FROM request_daily_stats
            """
        ).fetchone()
    market = marketplaceStats(_connect, day)
    today = {
        "ai_requests": recentStats["today_requests"],
        "ai_success": recentStats["today_success"],
        "ai_failed": recentStats["today_failed"],
        "market_downloads": market["today_downloads"],
    }
    allData = {
        "ai_requests": recentStats["requests"] + summaryStats["requests"],
        "ai_success": recentStats["success"] + summaryStats["success"],
        "ai_failed": recentStats["failed"] + summaryStats["failed"],
        "market_downloads": market["downloads"],
    }
    return {
        "machines": machines,
        "requests": recentStats["today_requests"],
        "success": recentStats["today_success"],
        "failed": recentStats["today_failed"],
        "processing": recentStats["today_processing"],
        "consumed": consumed,
        "today": today,
        "all": allData,
        "market": market,
    }


def _machineRows(search="", sort="registered", machineId=None):
    day = _today()
    defaultQuota = _defaultDailyQuota()
    _rollupOldRequests()
    with closing(_connect()) as database:
        rows = database.execute(
            f"""
            SELECT
                m.id,
                m.machine_id,
                m.registered_at,
                m.last_seen_at,
                m.last_location,
                COALESCE(u.count, 0) AS used,
                o.daily_limit AS override,
                COALESCE(t.requests, 0) + COALESCE(r.requests, 0) AS requests
            FROM machines m
            LEFT JOIN usage u ON u.machine_id = m.machine_id AND u.day = ?
            LEFT JOIN quota_overrides o ON o.machine_id = m.machine_id
            LEFT JOIN machine_request_totals t ON t.machine_id = m.machine_id
            LEFT JOIN (
                SELECT machine_id, COUNT(*) AS requests
                FROM request_log GROUP BY machine_id
            ) r ON r.machine_id = m.machine_id
            {"WHERE m.machine_id = ?" if machineId else ""}
            """,
            (day, machineId) if machineId else (day,),
        ).fetchall()

    machines = []
    for row in rows:
        limit = defaultQuota if row["override"] is None else row["override"]
        machines.append(
            {
                "code": f"DJ-{row['id']:06d}",
                "fingerprint": row["machine_id"],
                "registered_at": row["registered_at"],
                "last_seen_at": row["last_seen_at"],
                "location": row["last_location"],
                "used": row["used"],
                "limit": limit,
                "override": row["override"],
                "remaining": max(0, limit - row["used"]),
                "requests": row["requests"],
            }
        )
    search = search.strip().lower()
    if search:
        machines = [
            machine
            for machine in machines
            if search in machine["code"].lower()
            or search in machine["fingerprint"].lower()
        ]
    machines.sort(
        key=(
            (lambda machine: machine["code"])
            if sort == "code"
            else (lambda machine: machine["registered_at"])
        ),
        reverse=sort != "code",
    )
    return machines


def _machineIdForCode(database, alias):
    match = re.fullmatch(r"DJ-(\d{6,})", alias)
    if not match:
        return None
    row = database.execute(
        "SELECT machine_id FROM machines WHERE id = ?", (int(match.group(1)),)
    ).fetchone()
    return row["machine_id"] if row else None


def _resetMachine(alias):
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        machineId = _machineIdForCode(database, alias)
        if machineId is None:
            database.rollback()
            return False
        day = _today()
        database.execute(
            "UPDATE request_log SET status = 'reset' "
            "WHERE day = ? AND machine_id = ? AND status = 'processing'",
            (day, machineId),
        )
        database.execute(
            "DELETE FROM usage WHERE day = ? AND machine_id = ?",
            (day, machineId),
        )
        database.commit()
    return True


def _setQuotaOverride(alias, override):
    """Set a machine's Quota Override, or remove it when ``override`` is None.

    Returns the machine's fingerprint, or None when the Machine Code is unknown.
    """
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        machineId = _machineIdForCode(database, alias)
        if machineId is None:
            database.rollback()
            return None
        if override is None:
            database.execute(
                "DELETE FROM quota_overrides WHERE machine_id = ?", (machineId,)
            )
        else:
            database.execute(
                "INSERT INTO quota_overrides(machine_id, daily_limit) VALUES (?, ?) "
                "ON CONFLICT(machine_id) DO UPDATE SET daily_limit = excluded.daily_limit",
                (machineId, override),
            )
        database.commit()
    return machineId


@app.after_request
def secureResponses(response):
    if request.path.startswith("/admin") or _onAdminHost():
        # 字体不含敏感信息，不缓存的话每翻一页都要重新下载；换字体时连文件名一起改。
        response.headers["Cache-Control"] = (
            "public, max-age=31536000, immutable"
            if request.path.startswith("/static/fonts/") and response.status_code == 200
            else "no-store"
        )
        response.headers["Content-Security-Policy"] = (
            "default-src 'self'; style-src 'self'; img-src 'self' data:; "
            "frame-ancestors 'none'; form-action 'self'; base-uri 'none'"
        )
        response.headers["Referrer-Policy"] = "no-referrer"
        response.headers["X-Content-Type-Options"] = "nosniff"
        response.headers["X-Frame-Options"] = "DENY"
    return response


@app.get("/")
def adminRoot():
    if not _onAdminHost():
        abort(404)
    return redirect(url_for("adminDashboard"))


@app.route("/admin/login", methods=["GET", "POST"])
@_adminRoute
def adminLogin():
    username = ""
    if request.method == "POST":
        _checkCsrf()
        username = request.form.get("username", "")
        password = request.form.get("password", "")
        valid = secrets.compare_digest(
            username, os.environ["DJCATAI_ADMIN_USERNAME"]
        ) and check_password_hash(
            os.environ["DJCATAI_ADMIN_PASSWORD_HASH"], password
        )
        if valid:
            session.clear()
            session["admin"] = True
            session.permanent = True
            _csrfToken()
            return redirect(url_for("adminDashboard"))
        flash("用户名或密码错误", "error")
    return render_template(
        "admin_login.html", csrf_token=_csrfToken(), username=username
    )


@app.get("/admin/")
@_loginRequired
def adminDashboard():
    return render_template(
        "admin_dashboard.html",
        csrf_token=_csrfToken(),
        current_page="home",
        stats=_dashboardStats(),
        daily_limit=_defaultDailyQuota(),
        peak_enabled=_setting("peak_enabled", "1") == "1",
        model=_deepseekModel(),
        ai_configured=bool(
            _setting("deepseek_api_key") or os.environ.get("DEEPSEEK_API_KEY")
        ),
    )


@app.get("/admin/dashboard/stats")
@_loginRequired
def adminDashboardStats():
    return jsonify(_dashboardStats())


@app.get("/admin/ai/markdown/")
@_loginRequired
def adminAIMarkdown():
    peakEnabled = _setting("peak_enabled", "1") == "1"
    return render_template(
        "admin_ai_overview.html",
        csrf_token=_csrfToken(),
        current_page="ai_overview",
        stats=_dashboardStats(),
        daily_limit=_defaultDailyQuota(),
        peak_enabled=peakEnabled,
        quota_cost=_quotaCost(peakEnabled=peakEnabled),
        model=_deepseekModel(),
        ai_configured=bool(
            _setting("deepseek_api_key") or os.environ.get("DEEPSEEK_API_KEY")
        ),
    )


def _renderAdminSettings(submitted=None):
    values = submitted or {
        "daily_limit": _defaultDailyQuota(),
        "peak_enabled": _setting("peak_enabled", "1") == "1",
        "holiday_exempt": _setting("holiday_exempt", "0") == "1",
        "model": _deepseekModel(),
        "clear_api_key": False,
    }
    return render_template(
        "admin_ai_settings.html",
        csrf_token=_csrfToken(),
        current_page="ai_settings",
        api_key_configured=bool(
            _setting("deepseek_api_key") or os.environ.get("DEEPSEEK_API_KEY")
        ),
        **values,
    )


@app.route("/admin/ai/markdown/settings", methods=["GET", "POST"])
@_loginRequired
def adminSettings():
    if request.method == "GET":
        return _renderAdminSettings()

    _checkCsrf()
    submitted = {
        "daily_limit": request.form.get("daily_limit", ""),
        "peak_enabled": bool(request.form.get("peak_enabled")),
        "holiday_exempt": bool(request.form.get("holiday_exempt")),
        "model": request.form.get("model", ""),
        "clear_api_key": bool(request.form.get("clear_api_key")),
    }
    try:
        dailyLimit = int(submitted["daily_limit"])
    except ValueError:
        dailyLimit = 0
    model = submitted["model"].strip()
    if not 1 <= dailyLimit <= 10_000:
        return _adminResponse(
            "默认额度必须在 1 到 10000 之间",
            "error",
            "adminSettings",
            400,
            renderer=lambda: _renderAdminSettings(submitted),
        )
    elif not re.fullmatch(r"[A-Za-z0-9._:-]{1,100}", model):
        return _adminResponse(
            "模型名称格式无效",
            "error",
            "adminSettings",
            400,
            renderer=lambda: _renderAdminSettings(submitted),
        )
    else:
        apiKey = request.form.get("api_key", "").strip()
        try:
            _saveAISettings(
                dailyLimit,
                submitted["peak_enabled"],
                model,
                apiKey,
                submitted["clear_api_key"],
                submitted["holiday_exempt"],
            )
            if submitted["holiday_exempt"]:
                _refreshHolidayCache()
        except (RuntimeError, sqlite3.Error) as error:
            return _adminResponse(
                str(error),
                "error",
                "adminSettings",
                400,
                renderer=lambda: _renderAdminSettings(submitted),
            )
        return _adminResponse("AI 配置已保存", "success", "adminSettings")


_CONVERSION_LOG_SELECT = """
    SELECT cl.id, cl.input_content, cl.output_content, cl.custom_style,
           cl.created_at, cl.status, cl.images, m.id AS machine_number
    FROM conversion_logs cl
    LEFT JOIN machines m ON m.machine_id = cl.machine_id
"""

# 带图的记录：附了图，或者正文里有 Image Marker（发图之前的客户端只发标记）。
_HAS_IMAGES_SQL = "(cl.images != '[]' OR " + " OR ".join(
    f"cl.input_content LIKE '%{template.format(1)}%'"
    for template in ai_images.MARKER_TEMPLATES
) + ")"


def _conversionLog(row):
    images = ai_images.parseImages(row["images"])
    return {
        "id": row["id"],
        "machine_code": (
            f"DJ-{row['machine_number']:06d}" if row["machine_number"] else ""
        ),
        "input_content": row["input_content"],
        "output_content": row["output_content"],
        "custom_style": row["custom_style"],
        "created_at": row["created_at"],
        "status": row["status"],
        "images": images,
        "image_count": max(
            len(images), len(ai_images.markerNumbers(row["input_content"]))
        ),
    }


def _conversionLogWhere(status="all", imagesOnly=False):
    conditions, parameters = [], []
    if status != "all":
        conditions.append("cl.status = ?")
        parameters.append(status)
    if imagesOnly:
        conditions.append(_HAS_IMAGES_SQL)
    where = f"WHERE {' AND '.join(conditions)}" if conditions else ""
    return where, tuple(parameters)


def _conversionLogRows(status="all", page=1, perPage=20, imagesOnly=False):
    _cleanupConversionLogs()
    offset = (page - 1) * perPage
    where, parameters = _conversionLogWhere(status, imagesOnly)
    with closing(_connect()) as database:
        total = database.execute(
            f"SELECT COUNT(*) FROM conversion_logs cl {where}", parameters
        ).fetchone()[0]
        rows = database.execute(
            f"{_CONVERSION_LOG_SELECT} {where} ORDER BY cl.created_at DESC LIMIT ? OFFSET ?",
            (*parameters, perPage, offset),
        ).fetchall()
    totalPages = max(1, (total + perPage - 1) // perPage)
    return [_conversionLog(row) for row in rows], total, totalPages


def _getConversionLog(logId):
    with closing(_connect()) as database:
        row = database.execute(
            f"{_CONVERSION_LOG_SELECT} WHERE cl.id = ?", (logId,)
        ).fetchone()
    return _conversionLog(row) if row else None


def _updateConversionLogStatus(logId, status):
    with closing(_connect()) as database:
        cursor = database.execute(
            "UPDATE conversion_logs SET status = ? WHERE id = ?",
            (status, logId),
        )
        database.commit()
    return cursor.rowcount == 1


class ExampleImageError(ValueError):
    pass


def _submittedImages(inputContent, logImages=(), exampleImages=()):
    """The images posted with an example, each as ``{"n", "source", …}``.

    The editor posts one ``image`` field per picture, ``"<n>|<source>"``. The
    source is a picture the log or the example already has (``log:<file>``,
    ``example:<file>``) or a new upload (``data:…``); only pictures that belong
    to the record being edited can be named, so a form cannot copy in any file.
    """
    allowed = {
        "log": {image["file"] for image in logImages},
        "example": {image["file"] for image in exampleImages},
    }
    values = request.form.getlist("image")
    if len(values) > MAX_REQUEST_IMAGES:
        raise ExampleImageError(f"一条示例最多 {MAX_REQUEST_IMAGES} 张图片")
    images, numbers = [], set()
    for value in values:
        numberText, _, source = value.partition("|")
        try:
            number = int(numberText)
        except ValueError:
            raise ExampleImageError("图片数据无效") from None
        if not 1 <= number <= 999 or number in numbers:
            raise ExampleImageError("图片编号无效")
        numbers.add(number)
        marker = next(
            (
                template.format(number)
                for template in ai_images.MARKER_TEMPLATES
                if template.format(number) in inputContent
            ),
            None,
        )
        if marker is None:
            raise ExampleImageError(
                f"第 {number} 张图片在输入内容里没有对应的"
                f"{ai_images.CANONICAL_TEMPLATE.format(number)}"
            )
        text = request.form.get(f"image_text_{number}", "").strip()
        if len(text) > MAX_IMAGE_TEXT_LENGTH:
            raise ExampleImageError(
                f"第 {number} 张图片的文字描述不能超过 {MAX_IMAGE_TEXT_LENGTH} 个字符"
            )
        kind, _, payload = source.partition(":")
        if kind in allowed:
            if payload not in allowed[kind]:
                raise ExampleImageError("图片已不存在，请刷新页面后重试")
            image = {"source": kind, "file": payload}
        elif kind == "data":
            try:
                data, extension = ai_images.decodeImage(source, MAX_IMAGE_BYTES)
            except ai_images.ImageError as error:
                raise ExampleImageError(str(error)) from None
            image = {"source": "data", "data": data, "extension": extension}
        else:
            raise ExampleImageError("图片数据无效")
        images.append({"n": number, "marker": marker, "text": text, **image})
    return sorted(images, key=lambda image: image["n"])


IMAGE_DESCRIPTION_PROMPT = (
    "你在帮电教猫把提示词示例里的一张图片写成文字。这条示例以后发给 AI 整理模型时不带图片，"
    "只带你写的描述，模型只能靠它知道图里有什么。\n"
    "先用一句话说明这是什么图（作业照片、课本或练习册的页面、屏幕截图、黑板照片……），"
    "再把图里的文字按原来的顺序和分行原样抄下来，题号、页码、公式和表格都写出来；"
    "看不清的字写〔看不清〕，不要猜。没有文字的部分简要描述画面。\n"
    "只输出描述本身，不要开场白，不要用 Markdown 标题。"
)


def _describeImage(apiKey, model, inputContent, marker, data, fileName):
    """The conversion model's description of one Prompt Example picture."""
    response = None
    try:
        response = requests.post(
            DEEPSEEK_API,
            headers={"Authorization": f"Bearer {apiKey}", "Content-Type": "application/json"},
            json={
                "model": model,
                "messages": [
                    {"role": "system", "content": IMAGE_DESCRIPTION_PROMPT},
                    {
                        "role": "user",
                        "content": ai_images.userContent(
                            f"示例的输入内容（这张图在里面写作{marker}）：\n{inputContent}",
                            [(marker, data, fileName)],
                        ),
                    },
                ],
                "thinking": {"type": "disabled"},
                "stream": False,
                "max_tokens": 2048,
            },
            # 几张图一起问；Nginx 和 gunicorn 都等 150 秒，这里要先放弃。
            timeout=(10, 120),
        )
        if not _httpsResponseChain(response, DEEPSEEK_API):
            raise requests.RequestException
        status = response.status_code
        if status >= 500:
            raise ExampleImageError(DEEPSEEK_OFFLINE_MESSAGE)
        if status >= 400:
            raise ExampleImageError(
                f"DeepSeek 拒绝了把{marker}写成文字的请求（HTTP {status}），"
                "请检查「AI 配置」里的密钥、余额，以及模型是否支持图片。"
            )
        text = response.json()["choices"][0]["message"]["content"].strip()
    except ExampleImageError:
        raise
    except requests.Timeout:
        raise ExampleImageError(
            f"整理模型把{marker}写成文字超时，请稍后再试，或在图片下面自己写好描述"
        ) from None
    except requests.RequestException:
        raise ExampleImageError(DEEPSEEK_OFFLINE_MESSAGE) from None
    except (KeyError, IndexError, TypeError, ValueError, AttributeError):
        raise ExampleImageError(f"整理模型对{marker}的描述无法解析，请再试一次") from None
    finally:
        if response is not None:
            response.close()
    if not text:
        raise ExampleImageError(f"整理模型没能把{marker}写成文字，请再试一次，或自己写好描述")
    return text[:MAX_IMAGE_TEXT_LENGTH]


def _describeImages(pictures):
    """Descriptions for ``[(inputContent, marker, data, fileName), …]``, asked all at once."""
    if not pictures:
        return []
    try:
        apiKey, model = _deepseekApiKey(), _deepseekModel()
    except RuntimeError as error:
        raise ExampleImageError(str(error)) from None
    if not apiKey:
        raise ExampleImageError("还没有配置 DeepSeek API 密钥，图片没法写成文字，请先到「AI 配置」填写")
    with ThreadPoolExecutor(max_workers=len(pictures)) as pool:
        futures = [
            pool.submit(_describeImage, apiKey, model, *picture)
            for picture in pictures
        ]
        return [future.result() for future in futures]


def _storeExampleImages(inputContent, images):
    """Put the submitted pictures in the examples folder; returns what the row stores.

    A picture without a description gets one from the conversion model here, so
    the example travels as text from now on.
    """
    target = _imageDirectory("examples")
    stored = []
    for image in images:
        if image["source"] == "data":
            fileName = ai_images.storeImage(target, image["data"], image["extension"])
        else:
            fileName = image["file"]
            if image["source"] == "log" and not ai_images.copyImage(
                _imageDirectory("logs"), target, fileName
            ):
                raise ExampleImageError("这条记录的图片已过期清理，请删掉图片后再加入")
        entry = {"n": image["n"], "file": fileName}
        if image["marker"] != ai_images.CANONICAL_TEMPLATE.format(image["n"]):
            entry["marker"] = image["marker"]
        if image["text"]:
            entry["text"] = image["text"]
        stored.append(entry)
    missing = [entry for entry in stored if "text" not in entry]
    pictures = []
    for entry in missing:
        data = ai_images.readImage(target, entry["file"])
        if data is None:
            raise ExampleImageError("图片已不存在，请刷新页面后重试")
        pictures.append((inputContent, _imageMarker(entry), data, entry["file"]))
    for entry, text in zip(missing, _describeImages(pictures)):
        entry["text"] = text
    return ai_images.dumpImages(stored)


def _approveConversionLog(logId, inputContent, outputContent, images=()):
    """Promote a Conversion Log to a Prompt Example exactly once.

    The status change and the insert share one transaction and the insert only
    happens when the status actually changed, so a double-clicked plain form or
    a second tab cannot add the same example twice.
    """
    now = _nowIso()
    storedImages = _storeExampleImages(inputContent, images)
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        cursor = database.execute(
            "UPDATE conversion_logs SET status = 'approved' "
            "WHERE id = ? AND status != 'approved'",
            (logId,),
        )
        if cursor.rowcount != 1:
            database.rollback()
            return False
        _appendPromptExample(
            database, inputContent, outputContent, now, storedImages, logId
        )
        database.commit()
    return True


def _appendPromptExample(
    database, inputContent, outputContent, now, images="[]", sourceLogId=None
):
    maxOrder = database.execute(
        "SELECT COALESCE(MAX(sort_order), -1) FROM prompt_examples"
    ).fetchone()[0]
    database.execute(
        """
        INSERT INTO prompt_examples(
            input_content, output_content, sort_order, created_at, images, source_log_id
        )
        VALUES (?, ?, ?, ?, ?, ?)
        """,
        (inputContent, outputContent, maxOrder + 1, now, images, sourceLogId),
    )


def _addPromptExample(inputContent, outputContent, images=()):
    storedImages = _storeExampleImages(inputContent, images)
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        _appendPromptExample(database, inputContent, outputContent, _nowIso(), storedImages)
        database.commit()


def _promptExample(row):
    example = dict(row)
    example["images"] = ai_images.parseImages(example.get("images"))
    example["builtin"] = bool(example.get("builtin"))
    return example


def _getPromptExample(exampleId):
    with closing(_connect()) as database:
        row = database.execute(
            "SELECT id, input_content, output_content, images, builtin, source_log_id "
            "FROM prompt_examples WHERE id = ?",
            (exampleId,),
        ).fetchone()
    return _promptExample(row) if row else None


def _updatePromptExample(exampleId, inputContent, outputContent, images=()):
    storedImages = _storeExampleImages(inputContent, images)
    with closing(_connect()) as database:
        cursor = database.execute(
            "UPDATE prompt_examples SET input_content = ?, output_content = ?, images = ? "
            "WHERE id = ?",
            (inputContent, outputContent, storedImages, exampleId),
        )
        database.commit()
    _removeUnusedExampleImages()
    return cursor.rowcount == 1


def _deletePromptExample(exampleId):
    with closing(_connect()) as database:
        cursor = database.execute(
            "DELETE FROM prompt_examples WHERE id = ?", (exampleId,)
        )
        database.commit()
    _removeUnusedExampleImages()
    return cursor.rowcount == 1


def _reorderPromptExamples(orderedIds, originalIds):
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        currentRows = database.execute(
            "SELECT id FROM prompt_examples ORDER BY sort_order, id"
        ).fetchall()
        currentIds = [row["id"] for row in currentRows]
        # 新顺序必须恰好是当前这组示例的一个排列：缺项或重复都会留下并列的
        # sort_order，拼进提示词的示例顺序就不再确定。
        if (
            currentIds != originalIds
            or len(orderedIds) != len(currentIds)
            or set(orderedIds) != set(currentIds)
        ):
            database.rollback()
            return False
        for index, exampleId in enumerate(orderedIds):
            database.execute(
                "UPDATE prompt_examples SET sort_order = ? WHERE id = ?",
                (index, exampleId),
            )
        database.commit()
    return True


def _allPromptExamples():
    with closing(_connect()) as database:
        rows = database.execute(
            "SELECT id, input_content, output_content, sort_order, created_at, "
            "images, builtin, source_log_id "
            "FROM prompt_examples ORDER BY sort_order, id"
        ).fetchall()
    return [_promptExample(row) for row in rows]


def _resetPromptExamples():
    now = _nowIso()
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        database.execute("DELETE FROM prompt_examples")
        _insertBuiltinExamples(database, now)
        database.commit()
    _removeUnusedExampleImages()


def _renderAdminPrompt(systemPrompt=None):
    return render_template(
        "admin_ai_prompt.html",
        csrf_token=_csrfToken(),
        current_page="ai_prompt",
        system_prompt=(
            _setting("system_prompt", DEFAULT_PROMPT_TEMPLATE)
            if systemPrompt is None
            else systemPrompt
        ),
        max_system_prompt_length=MAX_SYSTEM_PROMPT_LENGTH,
    )


@app.route("/admin/ai/markdown/prompt", methods=["GET", "POST"])
@_loginRequired
def adminPrompt():
    if request.method == "GET":
        return _renderAdminPrompt()

    _checkCsrf()
    submittedPrompt = request.form.get("system_prompt", "")
    systemPrompt = submittedPrompt.strip()
    if not systemPrompt:
        return _adminResponse(
            "系统提示词不能为空",
            "error",
            "adminPrompt",
            400,
            renderer=lambda: _renderAdminPrompt(submittedPrompt),
        )
    elif len(systemPrompt) > MAX_SYSTEM_PROMPT_LENGTH:
        return _adminResponse(
            f"系统提示词不能超过 {MAX_SYSTEM_PROMPT_LENGTH} 个字符",
            "error",
            "adminPrompt",
            400,
            renderer=lambda: _renderAdminPrompt(submittedPrompt),
        )
    else:
        try:
            _saveSystemPrompt(systemPrompt)
        except sqlite3.Error as error:
            return _adminResponse(
                str(error),
                "error",
                "adminPrompt",
                400,
                renderer=lambda: _renderAdminPrompt(submittedPrompt),
            )
        else:
            return _adminResponse("系统提示词已保存", "success", "adminPrompt")


@app.post("/admin/ai/markdown/prompt/reset")
@_loginRequired
def adminPromptReset():
    _checkCsrf()
    _resetSystemPrompt()
    return _adminResponse(
        "已恢复默认提示词",
        "success",
        "adminPrompt",
        data={"fill": {"system_prompt": DEFAULT_PROMPT_TEMPLATE}},
    )


def _imagesOnlyArgument():
    return request.args.get("images") == "1"


def _reviewUrlValues():
    return {"images": "1"} if _imagesOnlyArgument() else {}


@app.get("/admin/ai/markdown/logs/")
@_loginRequired
def adminConversionLogs():
    status = request.args.get("status", "all")
    if status not in {"all", "pending", "approved", "rejected"}:
        status = "all"
    try:
        page = max(1, int(request.args.get("page", "1")))
    except ValueError:
        page = 1
    imagesOnly = _imagesOnlyArgument()
    logs, total, totalPages = _conversionLogRows(status, page, imagesOnly=imagesOnly)
    return render_template(
        "admin_ai_logs.html",
        csrf_token=_csrfToken(),
        current_page="ai_logs",
        logs=logs,
        status=status,
        images_only=imagesOnly,
        page=page,
        total=total,
        total_pages=totalPages,
    )


@app.get("/admin/ai/markdown/images/<kind>/<fileName>")
@_loginRequired
def adminAIImage(kind, fileName):
    if kind not in {"logs", "examples"} or not ai_images.validFileName(fileName):
        abort(404)
    data = ai_images.readImage(_imageDirectory(kind), fileName)
    if data is None:
        abort(404)
    return Response(data, mimetype=ai_images.mimeType(fileName))


def _editorImages(kind, images):
    """The pictures an example editor starts with, for admin.js."""
    directory = _imageDirectory(kind)
    source = "log" if kind == "logs" else "example"
    return [
        {
            "n": image["n"],
            "value": f"{image['n']}|{source}:{image['file']}",
            "url": url_for("adminAIImage", kind=kind, fileName=image["file"]),
            "text": image.get("text", ""),
        }
        for image in sorted(images, key=lambda item: item["n"])
        if (directory / image["file"]).is_file()
    ]


def _imageTemplate(images):
    """The bracket style an example's pictures are written in."""
    for image in images:
        template, _ = ai_images.markerStyle(image.get("marker"))
        if template:
            return template
    return None


def _logEditor(log, inputContent=None, outputContent=None):
    """Texts and pictures of a log as the approval pages show them."""
    template = _imageTemplate(log["images"])
    normalized = ai_images.normalizedMarkers(
        [log["input_content"], log["output_content"]], template
    )
    changed = normalized != [log["input_content"], log["output_content"]]
    return {
        "input_content": normalized[0] if inputContent is None else inputContent,
        "output_content": normalized[1] if outputContent is None else outputContent,
        "images": _editorImages("logs", log["images"]),
        "marker_template": (
            ai_images.CANONICAL_TEMPLATE if changed or template is None else template
        ),
    }


def _renderConversionLogAdd(log, inputContent=None, outputContent=None):
    return render_template(
        "admin_ai_log_add.html",
        csrf_token=_csrfToken(),
        current_page="ai_logs",
        log=log,
        editor=_logEditor(log, inputContent, outputContent),
        max_example_images=MAX_REQUEST_IMAGES,
    )


@app.get("/admin/ai/markdown/logs/<int:logId>/add")
@_loginRequired
def adminConversionLogAdd(logId):
    log = _getConversionLog(logId)
    if not log:
        return _adminResponse("未找到该记录", "error", "adminConversionLogs", 404)
    return _renderConversionLogAdd(log)


def _submittedLogExample(log, endpoint, renderer, urlValues=None):
    """The posted example built from a log, or the response that turns it away."""
    rawInput = request.form.get("input_content", "")
    rawOutput = request.form.get("output_content", "")
    inputContent, outputContent = rawInput.strip(), rawOutput.strip()
    if not inputContent or not outputContent:
        return None, _adminResponse(
            "输入和输出内容不能为空",
            "error",
            endpoint,
            400,
            urlValues=urlValues,
            renderer=lambda: renderer(rawInput, rawOutput),
        )
    try:
        images = _submittedImages(inputContent, logImages=log["images"])
    except ExampleImageError as error:
        return None, _adminResponse(
            str(error),
            "error",
            endpoint,
            400,
            urlValues=urlValues,
            renderer=lambda: renderer(rawInput, rawOutput),
        )
    return (inputContent, outputContent, images), None


def _approveSubmittedLog(logId, example, endpoint, renderer, urlValues=None):
    try:
        return _approveConversionLog(logId, *example), None
    except ExampleImageError as error:
        return None, _adminResponse(
            str(error),
            "error",
            endpoint,
            400,
            urlValues=urlValues,
            renderer=lambda: renderer(example[0], example[1]),
        )


@app.post("/admin/ai/markdown/logs/<int:logId>/add")
@_loginRequired
def adminConversionLogAddSubmit(logId):
    _checkCsrf()
    log = _getConversionLog(logId)
    if not log:
        return _adminResponse("未找到该记录", "error", "adminConversionLogs", 404)

    def renderer(inputContent, outputContent):
        return _renderConversionLogAdd(log, inputContent, outputContent)

    example, rejected = _submittedLogExample(log, "adminConversionLogs", renderer)
    if rejected:
        return rejected
    approved, rejected = _approveSubmittedLog(
        logId, example, "adminConversionLogs", renderer
    )
    if rejected:
        return rejected
    if not approved:
        return _adminResponse(
            "这条记录已加入过示例", "info", "adminConversionLogs", navigate=True
        )
    return _adminResponse(
        "示例已加入提示词", "success", "adminConversionLogs", navigate=True
    )


def _renderConversionLogReview(log, pendingCount, inputContent=None, outputContent=None):
    return render_template(
        "admin_ai_log_review.html",
        csrf_token=_csrfToken(),
        current_page="ai_logs",
        log=log,
        pending_count=pendingCount,
        images_only=_imagesOnlyArgument(),
        editor=_logEditor(log, inputContent, outputContent),
        max_example_images=MAX_REQUEST_IMAGES,
    )


def _pendingCount(imagesOnly):
    where, parameters = _conversionLogWhere("pending", imagesOnly)
    with closing(_connect()) as database:
        return database.execute(
            f"SELECT COUNT(*) FROM conversion_logs cl {where}", parameters
        ).fetchone()[0]


@app.get("/admin/ai/markdown/logs/review")
@_loginRequired
def adminConversionLogReview():
    imagesOnly = _imagesOnlyArgument()
    where, parameters = _conversionLogWhere("pending", imagesOnly)
    with closing(_connect()) as database:
        row = database.execute(
            f"{_CONVERSION_LOG_SELECT} {where} ORDER BY cl.created_at ASC LIMIT 1",
            parameters,
        ).fetchone()
    if not row:
        return _adminResponse(
            "没有待审批的带图记录" if imagesOnly else "没有待审批的记录",
            "info",
            "adminConversionLogs",
            urlValues=_reviewUrlValues(),
        )
    return _renderConversionLogReview(_conversionLog(row), _pendingCount(imagesOnly))


@app.post("/admin/ai/markdown/logs/<int:logId>/approve")
@_loginRequired
def adminConversionLogApprove(logId):
    _checkCsrf()
    log = _getConversionLog(logId)
    if not log:
        return _adminResponse("未找到该记录", "error", "adminConversionLogs", 404)
    urlValues = _reviewUrlValues()

    def renderer(inputContent, outputContent):
        return _renderConversionLogReview(
            log, _pendingCount(_imagesOnlyArgument()), inputContent, outputContent
        )

    example, rejected = _submittedLogExample(
        log, "adminConversionLogReview", renderer, urlValues
    )
    if rejected:
        return rejected
    approved, rejected = _approveSubmittedLog(
        logId, example, "adminConversionLogReview", renderer, urlValues
    )
    if rejected:
        return rejected
    if not approved:
        return _adminResponse(
            "这条记录已加入过示例",
            "info",
            "adminConversionLogReview",
            urlValues=urlValues,
            navigate=True,
        )
    return _adminResponse(
        "示例已加入提示词",
        "success",
        "adminConversionLogReview",
        urlValues=urlValues,
        navigate=True,
    )


@app.post("/admin/ai/markdown/logs/<int:logId>/reject")
@_loginRequired
def adminConversionLogReject(logId):
    _checkCsrf()
    _updateConversionLogStatus(logId, "rejected")
    return _adminResponse(
        "已标记为未通过",
        "success",
        "adminConversionLogReview",
        urlValues=_reviewUrlValues(),
        navigate=True,
    )


@app.post("/admin/ai/markdown/logs/<int:logId>/status")
@_loginRequired
def adminConversionLogSetStatus(logId):
    _checkCsrf()
    status = request.form.get("status", "")
    if status not in {"pending", "approved", "rejected"}:
        return _adminResponse("无效的状态", "error", "adminConversionLogs", 400)
    _updateConversionLogStatus(logId, status)
    return _adminResponse("状态已更新", "success", "adminConversionLogs")


def _undescribedPictures(examples):
    """[(example, image, data), …]: pictures added before they were described.

    A picture whose file is gone is not sent at all, so it is not listed.
    """
    directory = _imageDirectory("examples")
    pictures = []
    for example in examples:
        for image in sorted(example["images"], key=lambda item: item["n"]):
            if not image.get("text"):
                data = ai_images.readImage(directory, image["file"])
                if data is not None:
                    pictures.append((example, image, data))
    return pictures


def _describeOldExampleImages():
    """Turn every picture added before 0017 into words; returns (described, skipped).

    The model is asked outside the transaction; an example edited meanwhile is
    left as it is (its save already described its pictures).
    """
    pictures = _undescribedPictures(_allPromptExamples())
    texts = _describeImages(
        [
            (example["input_content"], _imageMarker(image), data, image["file"])
            for example, image, data in pictures
        ]
    )
    byExample = {}
    for (example, image, _), text in zip(pictures, texts):
        byExample.setdefault(example["id"], (example, {}))[1][image["n"]] = text
    described = skipped = 0
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        for exampleId, (example, numbered) in byExample.items():
            row = database.execute(
                "SELECT id, input_content, output_content, images, builtin, source_log_id "
                "FROM prompt_examples WHERE id = ?",
                (exampleId,),
            ).fetchone()
            current = _promptExample(row) if row else None
            if current is None or _exampleFingerprint(current) != _exampleFingerprint(example):
                skipped += len(numbered)
                continue
            images = [
                {**image, "text": numbered[image["n"]]} if image["n"] in numbered else image
                for image in current["images"]
            ]
            database.execute(
                "UPDATE prompt_examples SET images = ? WHERE id = ?",
                (ai_images.dumpImages(images), exampleId),
            )
            described += len(numbered)
        database.commit()
    return described, skipped


@app.get("/admin/ai/markdown/examples/")
@_loginRequired
def adminPromptExamples():
    examples = _allPromptExamples()
    return render_template(
        "admin_ai_examples.html",
        csrf_token=_csrfToken(),
        current_page="ai_examples",
        examples=examples,
        picture_total=len(_undescribedPictures(examples)),
    )


def _renderPromptExampleForm(
    exampleId=None, inputContent="", outputContent="", images=()
):
    return render_template(
        "admin_ai_example.html",
        csrf_token=_csrfToken(),
        current_page="ai_examples",
        example_id=exampleId,
        editor={
            "input_content": inputContent,
            "output_content": outputContent,
            "images": _editorImages("examples", images),
            "marker_template": _imageTemplate(images) or ai_images.CANONICAL_TEMPLATE,
        },
        max_example_images=MAX_REQUEST_IMAGES,
    )


def _submittedPromptExample(exampleId=None, exampleImages=()):
    """The posted example, or the response that turns it away."""
    rawInput = request.form.get("input_content", "")
    rawOutput = request.form.get("output_content", "")
    inputContent, outputContent = rawInput.strip(), rawOutput.strip()

    def rejected(message):
        return None, _adminResponse(
            message,
            "error",
            "adminPromptExamples",
            400,
            renderer=lambda: _renderPromptExampleForm(
                exampleId, rawInput, rawOutput, exampleImages
            ),
        )

    if not inputContent or not outputContent:
        return rejected("输入和输出内容不能为空")
    try:
        images = _submittedImages(inputContent, exampleImages=exampleImages)
    except ExampleImageError as error:
        return rejected(str(error))
    return (inputContent, outputContent, images), None


@app.route("/admin/ai/markdown/examples/new", methods=["GET", "POST"])
@_loginRequired
def adminPromptExampleNew():
    if request.method == "GET":
        return _renderPromptExampleForm()
    _checkCsrf()
    example, rejected = _submittedPromptExample()
    if rejected:
        return rejected
    try:
        _addPromptExample(*example)
    except ExampleImageError as error:
        return _adminResponse(
            str(error),
            "error",
            "adminPromptExamples",
            400,
            renderer=lambda: _renderPromptExampleForm(None, example[0], example[1]),
        )
    return _adminResponse(
        "示例已加入", "success", "adminPromptExamples", navigate=True
    )


@app.route(
    "/admin/ai/markdown/examples/<int:exampleId>/edit", methods=["GET", "POST"]
)
@_loginRequired
def adminPromptExampleEdit(exampleId):
    stored = _getPromptExample(exampleId)
    if not stored:
        return _adminResponse("未找到该示例", "error", "adminPromptExamples", 404)
    if request.method == "GET":
        return _renderPromptExampleForm(
            exampleId,
            stored["input_content"],
            stored["output_content"],
            stored["images"],
        )
    _checkCsrf()
    example, rejected = _submittedPromptExample(exampleId, stored["images"])
    if rejected:
        return rejected
    try:
        updated = _updatePromptExample(exampleId, *example)
    except ExampleImageError as error:
        return _adminResponse(
            str(error),
            "error",
            "adminPromptExamples",
            400,
            renderer=lambda: _renderPromptExampleForm(
                exampleId, example[0], example[1], stored["images"]
            ),
        )
    if not updated:
        return _adminResponse("未找到该示例", "error", "adminPromptExamples", 404)
    return _adminResponse(
        "示例已更新", "success", "adminPromptExamples", navigate=True
    )


@app.post("/admin/ai/markdown/examples/<int:exampleId>/delete")
@_loginRequired
def adminPromptExampleDelete(exampleId):
    _checkCsrf()
    if not _deletePromptExample(exampleId):
        return _adminResponse("未找到该示例", "error", "adminPromptExamples", 404)
    return _adminResponse("示例已删除", "success", "adminPromptExamples")


@app.post("/admin/ai/markdown/examples/reorder")
@_loginRequired
def adminPromptExamplesReorder():
    _checkCsrf()
    try:
        orderedIds = [int(value) for value in request.form.getlist("item_id")]
        originalIds = [
            int(value) for value in request.form.getlist("expected_item_id")
        ]
    except ValueError:
        return _adminResponse("排序数据无效", "error", "adminPromptExamples", 400)
    if not orderedIds or len(orderedIds) != len(set(orderedIds)):
        return _adminResponse("排序数据无效", "error", "adminPromptExamples", 400)
    if not _reorderPromptExamples(orderedIds, originalIds):
        return _adminResponse(
            "排序已过期，请刷新页面后重试", "error", "adminPromptExamples", 409
        )
    return _adminResponse("排序已保存", "success", "adminPromptExamples")


@app.post("/admin/ai/markdown/examples/reset")
@_loginRequired
def adminPromptExamplesReset():
    _checkCsrf()
    _resetPromptExamples()
    rows = render_template(
        "_ai_example_rows.html",
        csrf_token=_csrfToken(),
        examples=_allPromptExamples(),
    )
    return _adminResponse(
        "已恢复默认示例",
        "success",
        "adminPromptExamples",
        data={"replace": {"prompt-examples": rows}},
    )


@app.post("/admin/ai/markdown/examples/describe-images")
@_loginRequired
def adminPromptExamplesDescribeImages():
    _checkCsrf()
    try:
        described, skipped = _describeOldExampleImages()
    except ExampleImageError as error:
        return _adminResponse(str(error), "error", "adminPromptExamples", 502)
    if not described and not skipped:
        return _adminResponse("没有还按图片发送的示例图片", "info", "adminPromptExamples", navigate=True)
    message = f"已把 {described} 张示例图片写成文字"
    if skipped:
        message += f"，{skipped} 张所在的示例期间被改过，已跳过"
    return _adminResponse(message, "success", "adminPromptExamples", navigate=True)


DENOISE_PROMPT = (
    "你在帮管理员整理「AI 写 Markdown」的 few-shot 示例。每个示例是老师的原始输入和期望的 "
    "Markdown 输出，输入里的【图1】【图2】代表第 1、2 张图片："
    "图片已转成文字的，描述写在输入末尾，其余的随后附上。\n"
    "请只从标着「可清理」的示例里挑出两种：\n"
    "1. 意义不大的。比如只有一行作业，输出只是给这一行套上学科标题和一个列表项"
    "（输入「化学做98页」，输出「**【化学】**\\n- 做98页」）。\n"
    "2. 教的规律已经被别的示例（包括内置示例）教过的。\n"
    "某个示例要是唯一在教「图片放在哪、图片就是作业时怎么写」的，就不要挑它。拿不准的不要挑。\n"
    '只回答 JSON：{"remove": [{"id": 示例编号, "reason": "一句话理由，可以提到别的示例编号"}]}；'
    '没有可清理的就回答 {"remove": []}。'
)


def _exampleFingerprint(example):
    """Changes whenever the example's text or pictures change."""
    payload = json.dumps(
        [example["input_content"], example["output_content"], example["images"]],
        ensure_ascii=False,
        sort_keys=True,
    )
    return hashlib.sha256(payload.encode()).hexdigest()[:16]


def _exampleInputText(example):
    described = [
        (_imageMarker(image), image["text"])
        for image in sorted(example["images"], key=lambda item: item["n"])
        if image.get("text")
    ]
    return ai_images.describedText(example["input_content"], described)


def _denoiseMessages(examples):
    parts = []
    for example in examples:
        label = "内置，只作参照，不能挑" if example["builtin"] else "可清理"
        parts.append(
            {
                "type": "text",
                "text": (
                    f"示例 #{example['id']}（{label}）\n"
                    f"输入：\n{_exampleInputText(example)}\n"
                    f"输出：\n{example['output_content']}"
                ),
            }
        )
        pictures = [image for image in example["images"] if not image.get("text")]
        for marker, data, fileName in _storedImageParts("examples", pictures):
            parts.append({"type": "text", "text": f"示例 #{example['id']} 的{marker}："})
            parts.append(
                {"type": "image_url", "image_url": {"url": ai_images.dataUrl(data, fileName)}}
            )
    return [
        {"role": "system", "content": DENOISE_PROMPT},
        {"role": "user", "content": parts},
    ]


class DenoiseError(RuntimeError):
    pass


def _denoiseSuggestions(examples, thinking=True):
    """Ask the conversion model which examples add little: [(example, reason), …]."""
    apiKey = _deepseekApiKey()
    if not apiKey:
        raise DenoiseError("还没有配置 DeepSeek API 密钥，请先到「AI 配置」填写")
    response = None
    try:
        response = requests.post(
            DEEPSEEK_API,
            headers={"Authorization": f"Bearer {apiKey}", "Content-Type": "application/json"},
            json={
                "model": _deepseekModel(),
                "messages": _denoiseMessages(examples),
                "response_format": {"type": "json_object"},
                "stream": False,
                # 思考的 token 也算进 max_tokens。
                "max_tokens": 16384,
                # 挑示例要比较示例之间教的规律，管理员可以在确认框里开低档思考。
                **(
                    {"thinking": {"type": "enabled"}, "reasoning_effort": "low"}
                    if thinking
                    else {"thinking": {"type": "disabled"}}
                ),
            },
            # Nginx 和 gunicorn 都等 150 秒，这里要先放弃。
            timeout=(10, 120),
        )
        if not _httpsResponseChain(response, DEEPSEEK_API):
            raise DenoiseError("AI 服务连接未保持 HTTPS")
        status = response.status_code
        if status >= 500:
            raise DenoiseError(DEEPSEEK_OFFLINE_MESSAGE)
        if status >= 400:
            raise DenoiseError(
                f"DeepSeek 拒绝了这次请求（HTTP {status}），"
                "请检查「AI 配置」里的密钥、余额，以及模型是否支持图片。"
            )
        content = response.json()["choices"][0]["message"]["content"]
        suggestions = json.loads(content)["remove"]
        if not isinstance(suggestions, list):
            raise TypeError
    except requests.Timeout:
        raise DenoiseError(
            "整理模型思考超时，请稍后再试，或关掉思考、先删掉几条示例"
            if thinking
            else "整理模型响应超时，请稍后再试，或先删掉几条示例"
        ) from None
    except requests.RequestException:
        raise DenoiseError(DEEPSEEK_OFFLINE_MESSAGE) from None
    except (KeyError, IndexError, TypeError, ValueError):
        raise DenoiseError("整理模型的回答无法解析，请再试一次") from None
    finally:
        if response is not None:
            response.close()

    candidates = {example["id"]: example for example in examples if not example["builtin"]}
    picked, seen = [], set()
    for suggestion in suggestions:
        if not isinstance(suggestion, dict):
            continue
        try:
            exampleId = int(suggestion.get("id"))
        except (TypeError, ValueError):
            continue
        if exampleId in candidates and exampleId not in seen:
            seen.add(exampleId)
            reason = suggestion.get("reason")
            picked.append(
                (candidates[exampleId], reason.strip()[:200] if isinstance(reason, str) else "")
            )
    return picked


def _clearDenoisedExamples(choices):
    """Delete the confirmed examples and mark their logs 未通过; skip ones changed since."""
    cleared = skipped = 0
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        for exampleId, fingerprint in choices:
            row = database.execute(
                "SELECT id, input_content, output_content, images, builtin, source_log_id "
                "FROM prompt_examples WHERE id = ?",
                (exampleId,),
            ).fetchone()
            example = _promptExample(row) if row else None
            if (
                example is None
                or example["builtin"]
                or _exampleFingerprint(example) != fingerprint
            ):
                skipped += 1
                continue
            database.execute("DELETE FROM prompt_examples WHERE id = ?", (exampleId,))
            if example["source_log_id"]:
                database.execute(
                    "UPDATE conversion_logs SET status = 'rejected' WHERE id = ?",
                    (example["source_log_id"],),
                )
            cleared += 1
        database.commit()
    _removeUnusedExampleImages()
    return cleared, skipped


@app.post("/admin/ai/markdown/examples/denoise")
@_loginRequired
def adminPromptExamplesDenoise():
    _checkCsrf()
    examples = _allPromptExamples()
    if not any(not example["builtin"] for example in examples):
        return _adminResponse(
            "除了内置示例没有别的示例，不用去噪", "info", "adminPromptExamples"
        )
    try:
        suggestions = _denoiseSuggestions(examples, request.form.get("thinking") == "1")
    except (DenoiseError, RuntimeError) as error:
        return _adminResponse(str(error), "error", "adminPromptExamples", 502)
    order = {example["id"]: index for index, example in enumerate(examples, 1)}
    results = render_template(
        "_ai_denoise_results.html",
        csrf_token=_csrfToken(),
        suggestions=[
            {
                "example": example,
                "position": order[example["id"]],
                "reason": reason,
                "fingerprint": _exampleFingerprint(example),
            }
            for example, reason in sorted(suggestions, key=lambda item: order[item[0]["id"]])
        ],
    )
    message = (
        f"找到 {len(suggestions)} 条可以清出的示例，确认后再清出"
        if suggestions
        else "没有找到可以清出的示例"
    )
    return _adminResponse(
        message,
        "success" if suggestions else "info",
        "adminPromptExamples",
        data={"replace": {"denoise-results": results}},
    )


@app.post("/admin/ai/markdown/examples/denoise/apply")
@_loginRequired
def adminPromptExamplesDenoiseApply():
    _checkCsrf()
    choices = []
    for value in request.form.getlist("example"):
        exampleId, _, fingerprint = value.partition(":")
        try:
            choices.append((int(exampleId), fingerprint))
        except ValueError:
            return _adminResponse("去噪数据无效", "error", "adminPromptExamples", 400)
    if not choices:
        return _adminResponse("没有勾选要清出的示例", "info", "adminPromptExamples")
    cleared, skipped = _clearDenoisedExamples(choices)
    message = f"已清出 {cleared} 条示例，来源整理记录已标为未通过"
    if skipped:
        message += f"；{skipped} 条在这期间被改过或删了，已跳过"
    return _adminResponse(
        message, "success" if cleared else "info", "adminPromptExamples", navigate=True
    )


@app.get("/admin/ai/markdown/machines/")
@_loginRequired
def adminMachines():
    search = request.args.get("q", "")
    sort = request.args.get("sort", "registered")
    if sort not in {"registered", "code"}:
        sort = "registered"
    return render_template(
        "admin_ai_machines.html",
        csrf_token=_csrfToken(),
        current_page="ai_machines",
        machines=_machineRows(search, sort),
        search=search,
        sort=sort,
        default_quota=_defaultDailyQuota(),
    )


@app.post("/admin/ai/markdown/machines/<alias>/reset")
@_loginRequired
def adminResetMachine(alias):
    _checkCsrf()
    reset = _resetMachine(alias)
    return _adminResponse(
        "机器额度已重置" if reset else "未找到该机器",
        "success" if reset else "error",
        "adminMachines",
        200 if reset else 404,
    )


@app.post("/admin/ai/markdown/machines/<alias>/quota")
@_loginRequired
def adminMachineQuota(alias):
    _checkCsrf()
    override = None
    if request.form.get("restore") != "1":
        try:
            override = int(request.form.get("daily_limit", ""))
        except ValueError:
            override = -1
        if not 0 <= override <= 10_000:
            return _adminResponse(
                "专属额度必须在 0 到 10000 之间", "error", "adminMachines", 400
            )
    machineId = _setQuotaOverride(alias, override)
    if machineId is None:
        return _adminResponse("未找到该机器", "error", "adminMachines", 404)

    machine = _machineRows(machineId=machineId)[0]
    code = machine["code"]
    if override is None:
        message = f"{code} 已恢复默认额度"
    elif override == 0:
        message = f"已停用 {code} 的 AI 整理"
    else:
        message = f"{code} 的专属额度已设为每天 {override} 点"
    row = render_template(
        "_ai_machine_row.html", csrf_token=_csrfToken(), machine=machine
    )
    return _adminResponse(
        message,
        "success",
        "adminMachines",
        data={"replace": {f"machine-{code}": row}},
    )


@app.post("/admin/ai/markdown/reset-all")
@_loginRequired
def adminResetAll():
    _checkCsrf()
    with closing(_connect()) as database:
        database.execute("BEGIN IMMEDIATE")
        day = _today()
        database.execute(
            "UPDATE request_log SET status = 'reset' "
            "WHERE day = ? AND status = 'processing'",
            (day,),
        )
        database.execute("DELETE FROM usage WHERE day = ?", (day,))
        database.commit()
    return _adminResponse("所有机器今日额度已重置", "success", "adminMachines")


@app.post("/admin/logout")
@_loginRequired
def adminLogout():
    _checkCsrf()
    session.clear()
    return redirect(url_for("adminLogin"))


try:
    from .app_store import marketplaceStats, registerAppStore
    from .error_reports import registerErrorReports
    from .preview_channel import registerPreviewChannel
    from .server_update import registerServerUpdate
except ImportError:
    from app_store import marketplaceStats, registerAppStore
    from error_reports import registerErrorReports
    from preview_channel import registerPreviewChannel
    from server_update import registerServerUpdate

registerAppStore(
    app,
    connect=_connect,
    loginRequired=_loginRequired,
    csrfToken=_csrfToken,
    checkCsrf=_checkCsrf,
    adminResponse=_adminResponse,
)
registerErrorReports(
    app,
    connect=_connect,
    machineId=_machineId,
    # 上报报错也是这台机器的一次请求，照样记下 Last Seen 和 IP Location。
    registerMachine=lambda machineId: _registerMachine(machineId, _requestLocation()),
    loginRequired=_loginRequired,
    csrfToken=_csrfToken,
    checkCsrf=_checkCsrf,
    adminResponse=_adminResponse,
)
registerPreviewChannel(
    app,
    connect=_connect,
    fernet=_fernet,
    databasePath=lambda: DATABASE_PATH,
    loginRequired=_loginRequired,
    csrfToken=_csrfToken,
    checkCsrf=_checkCsrf,
    adminResponse=_adminResponse,
)
registerServerUpdate(
    app,
    databasePath=lambda: DATABASE_PATH,
    loginRequired=_loginRequired,
    csrfToken=_csrfToken,
    checkCsrf=_checkCsrf,
    adminResponse=_adminResponse,
)


if __name__ == "__main__":
    app.run(host="127.0.0.1", port=int(os.environ.get("PORT", "18080")))
