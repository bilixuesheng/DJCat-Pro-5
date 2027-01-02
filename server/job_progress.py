"""长操作走到哪了：写在一个小文件里，换个 worker 回应、刷新页面，看到的都是同一份。"""

import json
import os
import time
from contextlib import suppress

_WRITE_INTERVAL = 0.5


class JobProgress:
    """一次操作的进度，每一步占进度条的一样长；步骤里的总量不知道时只报已经做了多少，不猜百分比。"""

    def __init__(self, path, steps):
        self._path = path
        self._steps = steps
        self._state = {}
        self._writtenAt = 0.0

    def step(self, number, title, total=None, **extra):
        self._state = {"step": number, "steps": self._steps, "title": title, "done": 0, "total": total, **extra}
        self._write()

    def at(self, done, total=None):
        """这一步做完了多少字节。调用得很密，半秒写一次文件。"""
        self._state["done"] = done
        self._state["total"] = total or self._state["total"]
        if time.monotonic() - self._writtenAt >= _WRITE_INTERVAL:
            self._write()

    def _write(self):
        self._writtenAt = time.monotonic()
        writeState(self._path, self._state)


def _patiently(action):
    """Windows 上别人正开着这个文件的那一瞬间，换不掉、删不掉也读不了，等一下就好。"""
    for _ in range(20):
        try:
            return action()
        except PermissionError:
            time.sleep(0.01)
    return action()


def writeState(path, state):
    """进度写不下去（磁盘满了之类）不该打断正事。"""
    temporary = path.with_name(f"{path.name}.tmp")
    with suppress(OSError):
        temporary.write_text(json.dumps(state, ensure_ascii=False), encoding="utf-8")
        _patiently(lambda: os.replace(temporary, path))


def readState(path):
    try:
        return json.loads(_patiently(lambda: path.read_text(encoding="utf-8")))
    except (OSError, ValueError):
        return None


def clearState(path):
    with suppress(OSError):
        _patiently(lambda: path.unlink(missing_ok=True))


def describe(state):
    """页面上的进度条要的三样：在做什么、百分之几、细节。"""
    step, steps, done, total = state["step"], state["steps"], state["done"], state["total"]
    portion = min(done / total, 1) if total else 0
    details = [f"第 {step} 步，共 {steps} 步"] if step else []
    if total:
        details.append(f"{done / 1048576:.1f} / {total / 1048576:.1f} MB")
    elif done:
        details.append(f"{done / 1048576:.1f} MB")
    return {
        "title": state["title"],
        "percent": int((max(step, 1) - 1 + portion) / steps * 100),
        "detail": " · ".join(details),
    }
