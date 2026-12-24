"""用 Pro 5 自己的代码生成时间偏移和校准状态的标准答案：uv run --frozen python windows/tests/golden/generate_time.py

`offsets` 是各种规则下某一天的偏移（设置页显示的、实际生效的），`waits` 是到下一个整秒的毫秒数，
`states` 是设置页「同步状态」里的那句话。
"""

import itertools
import json
import os
import sys
import tempfile
from datetime import date, datetime, timedelta
from pathlib import Path
from unittest.mock import patch

os.environ["QT_QPA_PLATFORM"] = "offscreen"
ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT))

from PySide6.QtWidgets import QApplication  # noqa: E402

app = QApplication([])

from app.common import clock  # noqa: E402
from app.common.time_sync import TimeSyncState  # noqa: E402
from app.config.cfg import cfg  # noqa: E402
from app.view.components.time_setting_cards import describeTimeSync  # noqa: E402

cfg.file = Path(tempfile.mkdtemp()) / "UserConfig.json"
START = date(2026, 10, 23)


def offsets():
    for enabled, drifting, offset, drift, anchor, days in itertools.product(
        (False, True), (False, True), (-3.2154, 12.3), (-0.54, 0.3), (START.isoformat(), ""), (-5, 0, 40)
    ):
        day = START + timedelta(days=days)
        for item, value in (
            (cfg.timeOffsetEnabled, enabled),
            (cfg.dailyDriftEnabled, drifting),
            (cfg.timeOffset, offset),
            (cfg.dailyDrift, drift),
            (cfg.timeOffsetDate, anchor),
        ):
            cfg.set(item, value, save=False)
        yield {
            "enabled": enabled,
            "drifting": drifting,
            "offset": offset,
            "drift": drift,
            "start": anchor,
            "day": day.isoformat(),
            "shown": clock.configuredTimeOffset(day),
            "used": clock.timeOffset(day),
        }


def waits():
    for micros in ([0], [1], [999_999], [998_000], [998_001], [250_400], [100_000, 700_000]):
        moments = [datetime(2026, 10, 23, 8, 0, 0, m) for m in micros]
        yield {"micros": micros, "wait": clock.millisecondsToNextSecond(*moments)}


def states():
    now = datetime(2026, 10, 23, 8, 0, 9).astimezone()
    with patch.object(clock, "calibratedNow", lambda: now):
        for syncing, error, synced, deviation in itertools.product(
            (False, True), ("", "连不上 ntp.aliyun.com"), (None, now - timedelta(seconds=5), now - timedelta(days=20)), (0.0004, 2.4, -61.05, 0.1239)
        ):
            state = TimeSyncState(syncing, synced, None if synced is None else deviation, error)
            yield {
                "syncing": syncing,
                "error": error,
                "synced": synced and f"{synced:%Y-%m-%dT%H:%M:%S}",
                "deviation": deviation,
                "text": describeTimeSync(state),
            }


golden = {"offsets": list(offsets()), "waits": list(waits()), "states": list(states())}
Path(__file__).with_name("time.json").write_text(json.dumps(golden, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
