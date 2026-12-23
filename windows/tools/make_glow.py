"""画 Busy Glow 的三张遮罩（九宫格，只有透明度），颜色由 Shell/BusyGlow.cs 在合成器里填。

在仓库根目录运行：python windows/tools/make_glow.py
光晕的形状照 Pro 5 的 app/view/components/busy_glow.py：到输入框边线的距离决定透明度，框内衰减得快些，正文不会被染色。
"""

from pathlib import Path

import numpy as np
from PIL import Image

ASSETS = Path(__file__).resolve().parents[1] / "src/DJCat.App/Assets"
MARGIN, INSET, CORNER = 34, 56, 4  # 逻辑像素：向框外让出的、九宫格的边长、输入框的圆角；改了要连 BusyGlow.cs 一起改
REACH, INNER_FALLOFF, GAIN = MARGIN - 1, 1.6, 1.6
LOBES = ((0.30, 5.0), (0.11, 15.0))  # 两个高斯：峰值、标准差
BREATH = 0.12
EDGE = ((5.5, 70 / 255), (2.4, 120 / 255))  # 边线描两遍：粗细、透明度


def distance(scale: int) -> np.ndarray:
    """每个像素到边线的距离，框外为正。"""
    half = INSET + 1 / scale  # 中间留两个像素给九宫格拉伸
    axis = (np.arange(round(2 * half * scale)) + 0.5) / scale - half
    q = np.abs(axis) - (half - MARGIN) + CORNER
    x, y = np.meshgrid(q, q)
    return np.hypot(np.maximum(x, 0), np.maximum(y, 0)) + np.minimum(np.maximum(x, y), 0) - CORNER


def halo(d: np.ndarray, breath: float) -> np.ndarray:
    d = np.where(d < 0, d * INNER_FALLOFF, d)
    x = d / breath
    value = sum(peak * np.exp(-x * x / (2 * sigma * sigma)) for peak, sigma in LOBES)
    window = np.clip(1 - (d / REACH) ** 2, 0, None) * (np.abs(d) < REACH)
    return np.minimum(1, value * window**2 * GAIN * breath)


def edge(d: np.ndarray, breath: float, scale: int) -> np.ndarray:
    clear = np.ones_like(d)
    for width, alpha in EDGE:
        cover = np.clip((width * breath / 2 - np.abs(d)) * scale + 0.5, 0, 1)
        clear *= 1 - cover * min(1, alpha * breath)
    return 1 - clear


def save(name: str, alpha: np.ndarray) -> None:
    pixels = np.full((*alpha.shape, 4), 255, np.uint8)
    pixels[..., 3] = np.round(alpha * 255)
    Image.fromarray(pixels, "RGBA").save(ASSETS / name, optimize=True)


low, high = (halo(distance(2), 1 + sign * BREATH) for sign in (-1, 1))
save("glow.png", low)
save("glow-breath.png", (high - low) / (1 - low))  # 叠在上面，透明度从 0 到 1 就是从呼到吸
save("glow-edge.png", edge(distance(3), 1 + BREATH, 3))
