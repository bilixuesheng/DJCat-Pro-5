import threading

from collections import Counter
from pathlib import Path
from typing import NamedTuple

from loguru import logger
from PySide6.QtCore import QSignalBlocker, QUrl, Qt, QTimer, Signal
from PySide6.QtGui import QColor, QDesktopServices, QFont, QPainter, QPen
from PySide6.QtWidgets import (
    QApplication,
    QButtonGroup,
    QFileDialog,
    QHBoxLayout,
    QVBoxLayout,
    QWidget,
)
from qfluentwidgets import (
    BodyLabel,
    BreadcrumbBar,
    ColorSettingCard as FluentColorSettingCard,
    ComboBoxSettingCard,
    FluentIcon,
    HyperlinkCard,
    InfoBar,
    InfoBarPosition,
    LineEdit,
    MessageBox,
    PrimaryPushSettingCard,
    PushButton,
    PushSettingCard,
    RadioButton,
    RangeSettingCard,
    SettingCard,
    SwitchButton,
    SwitchSettingCard,
    TextEdit,
    ToolButton,
    isDarkTheme,
    qconfig,
    setFont,
    setThemeColor,
)

from app.common import install_location
from app.common.ai_markdown import PEAK_HOURS_TEXT, fetchQuota
from app.common.application_store import (
    ApplicationStoreError,
    appStoreImageCache,
    clearAppStoreCache,
    ensureAppStoreCacheClearable,
)
from app.common.logs import clearableLogSize, clearLogs
from app.config.cfg import (
    APP_FONT_MODES,
    BANNER_IMAGE_PRESETS,
    BANNER_PRESET_SCALE_MODES,
    CUSTOM_THEME_COLOR,
    CUSTOM_TIME_SERVER,
    THEME_COLOR_PRESETS,
    TIME_SERVER_OPTIONS,
    WINDOW_BACKGROUND_SCALE_MODES,
    cfg,
    currentThemeColor,
)
from app.config.constants import APP_NAME, AUTHOR, AUTHOR_URL, VERSION, YEAR
from app.config.paths import LOG_DIR
from app.platform.background_effect import BACKGROUND_EFFECTS
from app.common import anti_popup_block, clock
from app.view.components.anti_block_cards import (
    AntiBlockModeCard,
    CustomNameDialog,
    RotateDaysCard,
)
from app.signal_bus import signalBus
from app.view.components.anti_block_tip import AntiBlockTip
from app.view.components.asset_icon import AssetIcon
from app.view.components.color_dialog import ColorDialog
from app.view.components.font_picker import FontSettingCard
from app.view.components.scroll_area import registerTouchDragTarget
from app.view.components.setting_card_group import (
    CollapsibleSettingCard,
    SettingCardList,
)
from app.view.components.setting_preview import (
    CLOCK_CONTENT,
    COUNTDOWN_CONTENT,
    PROJECTION_CONTENT,
    ApplicationIconPreview,
    MainWindowPreview,
    TrayPreview,
    WindowBackgroundPreview,
)
from app.view.components.setting_section import (
    CARD_SPACING,
    ROOT_SECTION_KEY,
    SLIDE_DURATION_MS,
    SettingCardHighlight,
    SettingNavigationCard,
    SettingSectionStack,
    SettingSectionView,
)
from app.view.components.time_setting_cards import (
    CurrentTimeCard,
    DailyDriftSettingCard,
    TimeOffsetExemptionCard,
    TimeOffsetSettingCard,
    TimeSyncStatusCard,
)
from app.view.shell.tray import selectedShortcutKeys

# 配置里存的仍是 WINDOW_BACKGROUND_MODES 的原值，这里只换显示文字：第一项不是强调色，
# 投送跟随深浅主题铺白底或深灰底，倒计时和时钟不论主题都是黑底。
PROJECTION_BACKGROUND_MODE_TEXTS = ("跟随主题", "纯色", "图片")
TIMER_BACKGROUND_MODE_TEXTS = ("默认黑色", "纯色", "图片")
# 开发人员选项只供开发人员调试，不出现在设置搜索里。
DEVELOPER_SECTION_KEY = "software.developer"
ANTI_POPUP_BLOCK_SECTION_KEY = "antiPopupBlock"


def _backgroundItems(prefix: str) -> tuple:
    """Mode, colour, image path and scale mode of one window's WindowBackground."""
    return tuple(
        getattr(cfg, f"{prefix}Background{name}")
        for name in ("Mode", "Color", "ImagePath", "ScaleMode")
    )

CUSTOM_STYLE_PLACEHOLDER = (
    "所有关于值日的消息全部使用---与前面的任务分割开，然后使用"
    "**⚠️请值日人员到卫生区打扫⚠️**来写入之日内容。"
)
CUSTOM_STYLE_MAX_LENGTH = 4000


class LineEditSettingCard(SettingCard):
    def __init__(
        self,
        icon,
        title: str,
        content: str = "",
        configItem=None,
        parent=None,
        placeholder: str = "",
    ):
        super().__init__(icon, title, content, parent)
        self.configItem = configItem
        self.lineEdit = LineEdit(self)

        self._initWidget(placeholder)
        self._initLayout()
        self._bind()

    def _initWidget(self, placeholder: str) -> None:
        self.lineEdit.setMinimumWidth(180)
        self.lineEdit.setClearButtonEnabled(True)
        self.lineEdit.setPlaceholderText(placeholder)
        self.lineEdit.setText(self.configItem.value)

    def _initLayout(self) -> None:
        self.hBoxLayout.addWidget(self.lineEdit)
        self.hBoxLayout.addSpacing(16)

    def _bind(self) -> None:
        # 边打字边写，上方的预览才会跟着变；防抖是因为 cfg.set 每次都会写盘。
        self.saveTimer = QTimer(self)
        self.saveTimer.setSingleShot(True)
        self.saveTimer.setInterval(300)
        self.saveTimer.timeout.connect(self.flushPendingSave)
        self.lineEdit.textChanged.connect(self.saveTimer.start)
        self.lineEdit.editingFinished.connect(self.flushPendingSave)

    def flushPendingSave(self) -> None:
        self.saveTimer.stop()
        if self.configItem.value != self.lineEdit.text():
            cfg.set(self.configItem, self.lineEdit.text())


class TrayCardShortcutList(QWidget):
    """One switch per Home Card, choosing the Tray Card Shortcuts.

    The switches are named after Home Cards and follow the home page, so they
    stay out of the section's card lists and never become Setting Suggestions.
    """

    def __init__(self, parent=None):
        super().__init__(parent)
        self._homeCards = []
        self._cards = ()
        self.switches = {}
        self.vBoxLayout = QVBoxLayout(self)
        self.cardColumn = self._createCardColumn()

        self.vBoxLayout.setContentsMargins(0, 0, 0, 0)
        self.vBoxLayout.addWidget(self.cardColumn)
        cfg.trayHomeCardKeys.valueChanged.connect(self._syncSwitches)

    def cards(self) -> tuple[QWidget, ...]:
        return self._cards

    def setHomeCards(self, entries) -> None:
        self._homeCards = []
        keys = set()
        for entry in entries or []:
            key = entry.get("key") if isinstance(entry, dict) else None
            if not isinstance(key, str) or not key or key in keys:
                continue
            keys.add(key)
            self._homeCards.append(entry)

        oldColumn = self.cardColumn
        self.cardColumn = self._createCardColumn()
        self.vBoxLayout.replaceWidget(oldColumn, self.cardColumn)
        oldColumn.deleteLater()

    def _createCardColumn(self) -> QWidget:
        column = QWidget(self)
        layout = QVBoxLayout(column)
        layout.setContentsMargins(0, 0, 0, 0)
        layout.setSpacing(CARD_SPACING)
        self.switches = {}
        self._cards = tuple(self._createCards())
        for card in self._cards:
            cardList = SettingCardList(column)
            cardList.addSettingCard(card)
            layout.addWidget(cardList)
        return column

    def _createCards(self) -> list[QWidget]:
        if not self._homeCards:
            return [
                SettingCard(
                    FluentIcon.INFO, "暂无主页卡片", "请先在主页添加或恢复卡片"
                )
            ]

        cards = []
        selected = selectedShortcutKeys(cfg.trayHomeCardKeys.value)
        for entry in self._homeCards:
            key = entry["key"]
            card = SwitchSettingCard(
                entry["icon"], entry["title"], entry.get("description", "")
            )
            card.setChecked(key in selected)
            card.checkedChanged.connect(
                lambda checked, cardKey=key: self._setHomeCardEnabled(
                    cardKey, checked
                )
            )
            self.switches[key] = card
            cards.append(card)
        return cards

    def _setHomeCardEnabled(self, key: str, enabled: bool) -> None:
        selected = selectedShortcutKeys(cfg.trayHomeCardKeys.value)
        if enabled:
            selected.add(key)
        else:
            selected.discard(key)
        cfg.set(
            cfg.trayHomeCardKeys,
            [entry["key"] for entry in self._homeCards if entry["key"] in selected],
        )

    def _syncSwitches(self, keys) -> None:
        selected = selectedShortcutKeys(keys)
        for key, card in self.switches.items():
            with QSignalBlocker(card.switchButton):
                card.setChecked(key in selected)


class CacheSettingCard(SettingCard):
    clicked = Signal()

    def __init__(self, parent=None):
        super().__init__(
            FluentIcon.FOLDER,
            "缓存",
            "应用图片、临时安装包和运行日志；清理不影响设置和已安装的应用",
            parent,
        )
        self.sizeLabel = BodyLabel("0 B", self)
        self.clearButton = ToolButton(FluentIcon.DELETE, self)
        self.clearButton.setAccessibleName("清除缓存")
        self.clearButton.clicked.connect(self.clicked)
        self.hBoxLayout.addWidget(self.sizeLabel)
        self.hBoxLayout.addWidget(self.clearButton)
        self.hBoxLayout.addSpacing(16)
        self.setCacheSize(0)

    def setCacheSize(self, size: int) -> None:
        size = max(0, int(size))
        units = ("B", "KB", "MB", "GB")
        value = float(size)
        unit = units[0]
        for unit in units:
            if value < 1024 or unit == units[-1]:
                break
            value /= 1024
        text = f"{value:.1f} {unit}" if unit != "B" else f"{size} B"
        self.sizeLabel.setText(text)
        self.clearButton.setEnabled(size > 0)


class InstallLocationSettingCard(SettingCard):
    """Application Install Location：显示当前位置，「更改」选新文件夹，「重置」回默认位置。"""

    changeRequested = Signal()
    resetRequested = Signal()

    STATE_TEXTS = {
        install_location.CHECKING: "正在检查…",
        install_location.RELOCATING: "正在迁移…",
        install_location.CLEANING: "正在清理旧位置…",
    }

    def __init__(self, parent=None):
        super().__init__(FluentIcon.FOLDER, "应用安装位置", "", parent)
        self.changeButton = PushButton("更改", self)
        self.resetButton = PushButton("重置", self)
        self.hBoxLayout.addWidget(self.changeButton)
        self.hBoxLayout.addSpacing(8)
        self.hBoxLayout.addWidget(self.resetButton)
        self.hBoxLayout.addSpacing(16)
        self.changeButton.clicked.connect(self.changeRequested)
        self.resetButton.clicked.connect(self.resetRequested)
        cfg.appInstallLocation.valueChanged.connect(self.refresh)
        signalBus.installLocationStateChanged.connect(self.refresh)
        self.refresh()

    def refresh(self, *_args) -> None:
        state = install_location.relocationState()
        default = install_location.isDefaultInstallLocation()
        if state in self.STATE_TEXTS:
            suffix = f" · {self.STATE_TEXTS[state]}"
        elif default:
            suffix = "（默认）"
        elif not install_location.installLocationAvailable():
            suffix = "（不可用）"
        else:
            suffix = ""
        self.setContent(
            f"应用市场安装的应用都放在这里：{install_location.installLocation()}{suffix}"
        )
        busy = state != install_location.IDLE
        self.changeButton.setEnabled(not busy)
        self.resetButton.setEnabled(not busy and not default)


class LocalizedColorSettingCard(FluentColorSettingCard):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, **kwargs)
        self.colorPicker.clicked.disconnect()
        self.colorPicker.clicked.connect(self._showColorDialog)

    def _showColorDialog(self) -> None:
        dialog = ColorDialog(
            self.colorPicker.color,
            f"选择{self.titleLabel.text()}",
            self.window(),
            self.colorPicker.enableAlpha,
        )
        dialog.colorChanged.connect(self.colorPicker.setColor)
        dialog.colorChanged.connect(self.colorPicker.colorChanged)
        try:
            dialog.exec()
        finally:
            dialog.deleteLater()


class _ColorSwatch(QWidget):
    """一小块颜色，代替把 RGB 数字直接写给用户看。"""

    def __init__(self, color, parent=None):
        super().__init__(parent)
        self._color = QColor(color)
        self.setFixedSize(16, 16)

    def setColor(self, color) -> None:
        self._color = QColor(color)
        self.update()

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        border = QColor(255, 255, 255, 60) if isDarkTheme() else QColor(0, 0, 0, 40)
        painter.setPen(QPen(border, 1))
        painter.setBrush(self._color)
        painter.drawRoundedRect(self.rect().adjusted(0, 0, -1, -1), 4, 4)
        painter.end()


class ThemeColorSettingCard(CollapsibleSettingCard):
    def __init__(self, parent=None):
        super().__init__(
            FluentIcon.PALETTE,
            "应用主题色",
            "设置软件的全局主题色",
            parent,
        )
        self._initWidget()
        self._initLayout()
        self._loadSelection()
        self._bind()

    def _initWidget(self) -> None:
        self.choiceSwatch = _ColorSwatch(qconfig.themeColor.value, self)
        self.choiceLabel = BodyLabel(self)
        self.radioWidget = QWidget(self.view)
        self.radioLayout = QVBoxLayout(self.radioWidget)
        self.buttonGroup = QButtonGroup(self)
        self.presetButtons = {
            name: RadioButton(f"预设: {name}", self.radioWidget)
            for name, rgb in THEME_COLOR_PRESETS
        }
        self.presetSwatches = {
            name: _ColorSwatch(QColor(*rgb), self.radioWidget)
            for name, rgb in THEME_COLOR_PRESETS
        }
        self.customButton = RadioButton(CUSTOM_THEME_COLOR, self.radioWidget)
        self.customSwatch = _ColorSwatch(cfg.customThemeColor.value, self.radioWidget)
        self.chooseColorButton = PushButton("选择颜色", self.radioWidget)

    def _initLayout(self) -> None:
        self.addWidget(self.choiceSwatch)
        self.addWidget(self.choiceLabel)
        self.radioLayout.setSpacing(19)
        self.radioLayout.setAlignment(Qt.AlignmentFlag.AlignTop)
        self.radioLayout.setContentsMargins(48, 18, 48, 18)
        rows = [
            (button, self.presetSwatches[name], None)
            for name, button in self.presetButtons.items()
        ]
        rows.append((self.customButton, self.customSwatch, self.chooseColorButton))
        for button, swatch, action in rows:
            self.buttonGroup.addButton(button)
            row = QHBoxLayout()
            row.setSpacing(8)
            row.addWidget(button)
            row.addWidget(swatch)
            row.addStretch(1)
            if action is not None:
                row.addWidget(action)
            self.radioLayout.addLayout(row)
        self.addGroupWidget(self.radioWidget)

    def _bind(self) -> None:
        self.buttonGroup.buttonClicked.connect(self._onButtonClicked)
        self.chooseColorButton.clicked.connect(self._chooseCustomColor)
        qconfig.themeColor.valueChanged.connect(self.choiceSwatch.setColor)

    def _loadSelection(self) -> None:
        preset = cfg.themeColorPreset.value
        button = self.presetButtons.get(preset, self.customButton)
        with QSignalBlocker(self.buttonGroup):
            button.setChecked(True)
        self.choiceLabel.setText(button.text())
        self.customSwatch.setColor(cfg.customThemeColor.value)
        self.customSwatch.setVisible(cfg.hasCustomThemeColor.value is True)

    def _onButtonClicked(self, button) -> None:
        if button is self.customButton:
            if cfg.hasCustomThemeColor.value is True:
                self._apply(CUSTOM_THEME_COLOR)
            else:
                self._chooseCustomColor()
            return
        preset = next(
            name
            for name, presetButton in self.presetButtons.items()
            if button is presetButton
        )
        self._apply(preset)

    def _chooseCustomColor(self) -> None:
        initial = (
            cfg.customThemeColor.value
            if cfg.hasCustomThemeColor.value is True
            else currentThemeColor()
        )
        dialog = ColorDialog(initial, "选择主题色", self.window())
        dialog.colorChanged.connect(self._setCustomColor)
        try:
            dialog.exec()
        finally:
            dialog.deleteLater()
            # 取消时单选项可能已被点到「自定义」上，按配置复位。
            self._loadSelection()

    def _setCustomColor(self, color: QColor) -> None:
        cfg.set(cfg.customThemeColor, QColor(color))
        cfg.set(cfg.hasCustomThemeColor, True)
        self._apply(CUSTOM_THEME_COLOR)

    def _apply(self, preset: str) -> None:
        cfg.set(cfg.themeColorPreset, preset)
        setThemeColor(currentThemeColor())
        self._loadSelection()


class AIMarkdownStyleSettingCard(CollapsibleSettingCard):
    def __init__(self, parent=None):
        super().__init__(
            FluentIcon.EDIT,
            "自定义微调 Markdown 风格",
            "根据偏好调整 AI 输出的 Markdown 格式，最多 4000 个字符",
            parent,
        )
        self.switchButton = SwitchButton(self)
        self.editorWidget = QWidget(self.view)
        self.editorLayout = QVBoxLayout(self.editorWidget)
        self.textEdit = TextEdit(self.editorWidget)
        self.limitLabel = BodyLabel(self.editorWidget)
        self.saveTimer = QTimer(self)

        self.card.expandButton.hide()
        self.addWidget(self.switchButton)
        self.textEdit.setMinimumHeight(150)
        self.textEdit.setPlaceholderText(CUSTOM_STYLE_PLACEHOLDER)
        initialText = cfg.aiMarkdownCustomStyle.value
        initialTrimmed = len(initialText) > CUSTOM_STYLE_MAX_LENGTH
        if initialTrimmed:
            initialText = initialText[:CUSTOM_STYLE_MAX_LENGTH]
            cfg.set(cfg.aiMarkdownCustomStyle, initialText)
        self.textEdit.setPlainText(initialText)
        self.editorLayout.setContentsMargins(48, 16, 24, 20)
        self.editorLayout.addWidget(self.textEdit)
        self.editorLayout.addWidget(
            self.limitLabel,
            alignment=Qt.AlignmentFlag.AlignRight,
        )
        self.addGroupWidget(self.editorWidget)
        self._updateLimitLabel(initialTrimmed)

        enabled = cfg.aiMarkdownCustomStyleEnabled.value
        self.switchButton.setChecked(enabled)
        self.switchButton.setText("开" if enabled else "关")
        self.setExpandedImmediately(enabled)

        self.saveTimer.setSingleShot(True)
        self.saveTimer.setInterval(400)
        self.saveTimer.timeout.connect(self.flushPendingSave)
        self.switchButton.checkedChanged.connect(self._onCheckedChanged)
        self.textEdit.textChanged.connect(self._onTextChanged)

    def _onCheckedChanged(self, enabled: bool) -> None:
        cfg.set(cfg.aiMarkdownCustomStyleEnabled, enabled)
        self.switchButton.setText("开" if enabled else "关")
        self.setExpand(enabled)

    def flushPendingSave(self) -> None:
        self.saveTimer.stop()
        cfg.set(
            cfg.aiMarkdownCustomStyle,
            self.textEdit.toPlainText()[:CUSTOM_STYLE_MAX_LENGTH],
        )

    def _onTextChanged(self) -> None:
        text = self.textEdit.toPlainText()
        trimmed = len(text) > CUSTOM_STYLE_MAX_LENGTH
        if trimmed:
            cursor = self.textEdit.textCursor()
            position = min(cursor.position(), CUSTOM_STYLE_MAX_LENGTH)
            self.textEdit.blockSignals(True)
            self.textEdit.setPlainText(text[:CUSTOM_STYLE_MAX_LENGTH])
            cursor = self.textEdit.textCursor()
            cursor.setPosition(position)
            self.textEdit.setTextCursor(cursor)
            self.textEdit.blockSignals(False)
        self._updateLimitLabel(trimmed)
        self.saveTimer.start()

    def _updateLimitLabel(self, trimmed=False) -> None:
        length = len(self.textEdit.toPlainText())
        suffix = " · 已截去超出内容" if trimmed else ""
        self.limitLabel.setText(
            f"{length} / {CUSTOM_STYLE_MAX_LENGTH}{suffix}"
        )
        self.limitLabel.setStyleSheet(
            "color: #d13438;" if trimmed else "color: rgba(128, 128, 128, 0.9);"
        )


class SettingSuggestion(NamedTuple):
    """One search suggestion pointing at a Setting Card and its Setting Route."""

    text: str
    routeKey: str
    card: QWidget
    icon: object


class SettingPage(QWidget):
    aiQuotaReceived = Signal(int, int, int, object, str)
    appStoreCacheCleared = Signal()
    # 空字符串表示「重置」回默认位置；之后的检查、确认和迁移都由 MainWindow 负责。
    installLocationChangeRequested = Signal(str)
    # 反弹窗拦截开/关/换名后要重启生效：存好 cfg 后发出，由 MainWindow 交给助手改 exe 再重启。
    antiPopupBlockApplyRequested = Signal()

    MAX_SUGGESTIONS = 8

    def __init__(self, parent=None):
        super().__init__(parent)
        self._aiQuotaLoading = False
        self._sectionTitles = {}
        self._sectionParents = {}
        self._navigationCards = {}
        self._cardLists = {}
        self._suggestions = []
        self._homeCardPreviews = []
        self.breadcrumbWidget = QWidget(self)
        self.breadcrumbBar = BreadcrumbBar(self.breadcrumbWidget)
        self.sectionStack = SettingSectionStack(self)
        self.highlight = SettingCardHighlight(self)
        self.antiBlockTip = AntiBlockTip(self)
        # × 只隐藏本次启动；「不再显示」才持久化到 cfg.antiPopupBlockTipDismissed。
        self._antiBlockTipSessionDismissed = False
        # 防止取消重启时 setValue 的回拨又触发一次确认。
        self._antiBlockApplying = False
        self.vBoxLayout = QVBoxLayout(self)

        self._initWidget()
        self._initCards()
        self._initSections()
        self._initLayout()
        self._bind()
        self._buildSuggestions()
        self.navigateToRoute(ROOT_SECTION_KEY, animated=False)

    def _initWidget(self) -> None:
        self.setObjectName("SettingPage")
        setFont(self.breadcrumbBar, 28, QFont.Weight.DemiBold)

    def _initCards(self) -> None:
        self._backgroundCardSets = {}
        self.themeModeCard = ComboBoxSettingCard(
            cfg.customThemeMode,
            FluentIcon.BRUSH,
            "应用主题",
            "更改应用程序的外观",
            texts=["浅色", "深色", "跟随系统设置"],
        )
        self.themeColorCard = ThemeColorSettingCard()
        self.fontModeCard = ComboBoxSettingCard(
            cfg.appFontMode,
            FluentIcon.FONT,
            "字体模式",
            "统一用一款字体，或中西文各用一款",
            texts=list(APP_FONT_MODES),
        )
        self.appFontCard = FontSettingCard(
            cfg.appFont, "字体", "软件显示文字所用的字体；选的字体没有汉字时，中文用默认字体"
        )
        self.latinFontCard = FontSettingCard(
            cfg.latinFont, "西文字体", "字母、数字和英文符号，只能选不含汉字的字体"
        )
        self.cjkFontCard = FontSettingCard(
            cfg.cjkFont, "中文字体", "汉字和中文标点，只能选含简体中文的字体"
        )
        self.backgroundEffectCard = ComboBoxSettingCard(
            cfg.backgroundEffect,
            FluentIcon.TRANSPARENT,
            "窗口背景透明材质",
            "设置窗口背景透明效果和透明材质",
            texts=list(BACKGROUND_EFFECTS),
        )
        self.windowTransitionCard = SwitchSettingCard(
            FluentIcon.BACK_TO_WINDOW,
            "窗口过渡动画",
            "全屏投送、考试倒计时和全屏时钟在全屏、窗口化和收起之间切换时播放动画",
            cfg.windowTransitionEnabled,
        )
        self.applicationIconSourceCard = ComboBoxSettingCard(
            cfg.applicationIconSource,
            FluentIcon.APPLICATION,
            "软件图标",
            "选择默认图标或自定义软件图标",
            texts=["默认", "自定义"],
        )
        self.applicationIconCard = PushSettingCard(
            "选择图片",
            FluentIcon.FOLDER,
            "自定义软件图标",
            "选择主窗口和启动页使用的本地图标",
        )
        self.windowTitleCard = LineEditSettingCard(
            FluentIcon.APPLICATION,
            "自定义窗口标题",
            "设置主窗口标题，留空时使用默认标题",
            configItem=cfg.windowTitle,
            placeholder=APP_NAME,
        )
        self.trayIconSourceCard = ComboBoxSettingCard(
            cfg.trayIconSource,
            FluentIcon.APPLICATION,
            "托盘图标",
            "跟随软件图标，或单独为系统托盘选一张图片",
            texts=["跟随软件图标", "自定义"],
        )
        self.trayIconCard = PushSettingCard(
            "选择图片",
            FluentIcon.FOLDER,
            "自定义托盘图标",
            "选择系统托盘和托盘菜单“主页”使用的本地图标",
        )
        self.trayTooltipCard = LineEditSettingCard(
            FluentIcon.INFO,
            "托盘提示文字",
            "设置鼠标悬停在系统托盘图标上时显示的文字，留空时使用默认文本",
            configItem=cfg.trayTooltip,
            placeholder=APP_NAME,
        )
        self.trayLeftClickCard = ComboBoxSettingCard(
            cfg.trayLeftClickAction,
            FluentIcon.MENU,
            "左键单击",
            "选择打开主窗口或显示托盘菜单",
            texts=["打开主窗口", "显示托盘菜单"],
        )
        self.trayMenuCards = [
            SwitchSettingCard(
                FluentIcon.PLAY,
                "显示定时播报总开关",
                "在托盘菜单中开启或关闭定时播报总开关",
                cfg.showBroadcastTrayAction,
            ),
            SwitchSettingCard(
                FluentIcon.HISTORY,
                "显示自动任务总开关",
                "在托盘菜单中开启或关闭自动任务总开关",
                cfg.showHomeCardTaskTrayAction,
            ),
            SwitchSettingCard(
                FluentIcon.POWER_BUTTON,
                "显示定时关机总开关",
                "在托盘菜单中开启或关闭定时关机总开关",
                cfg.showShutdownTrayAction,
            ),
            SwitchSettingCard(
                FluentIcon.FOLDER,
                "放入二级菜单",
                "将已选主页卡片统一收进“主页卡片”菜单",
                cfg.trayHomeCardsInSubmenu,
            ),
        ]
        self.trayCardShortcutList = TrayCardShortcutList()
        self.showCreditsCard = SwitchSettingCard(
            FluentIcon.HEART,
            "显示特别鸣谢入口",
            "在侧边栏底部显示特别鸣谢页面入口",
            cfg.showCreditsPage,
        )

        self.showBannerCard = SwitchSettingCard(
            FluentIcon.PHOTO,
            "显示主页横幅",
            "在主页顶部显示海报横幅",
            cfg.showBanner,
        )
        self.bannerSourceCard = ComboBoxSettingCard(
            cfg.bannerImageSource,
            FluentIcon.IMAGE_EXPORT,
            "主页图片来源",
            "选择使用预设图片还是自定义图片",
            texts=[*BANNER_IMAGE_PRESETS, "自定义"],
        )
        self.chooseImageCard = PushSettingCard(
            "选择图片",
            FluentIcon.FOLDER,
            "自定义主页图片",
            "选择本地图片（需将主页图片来源设为“自定义”）",
        )
        self.bannerBrightnessCard = RangeSettingCard(
            cfg.bannerBrightness,
            FluentIcon.BRIGHTNESS,
            "主页横幅亮度",
            "调节横幅背景图片的亮度",
        )
        registerTouchDragTarget(self.bannerBrightnessCard.slider)
        self.bannerScaleCard = ComboBoxSettingCard(
            cfg.bannerScaleMode,
            FluentIcon.ZOOM_IN,
            "横幅缩放模式",
            "调节背景图片的对齐和铺满方式",
            texts=["拉伸", "缩放(上)", "缩放(中)", "缩放(下)"],
        )

        (
            self.broadcastBackgroundModeCard,
            self.broadcastBackgroundColorCard,
            self.broadcastBackgroundImageCard,
            self.broadcastBackgroundScaleCard,
        ) = self._createBackgroundCards(
            "broadcast",
            PROJECTION_BACKGROUND_MODE_TEXTS,
            "选择跟随主题、纯色或图片背景",
            "自定义投送背景",
            "选择全屏投送使用的本地背景图片",
        )
        self.broadcastTaskbarCard = SwitchSettingCard(
            FluentIcon.APPLICATION,
            "显示任务栏",
            "全屏投送时显示任务栏，方便切换应用并避免 Windows 进入免打扰模式",
            cfg.showTaskbarInBroadcast,
        )
        self.broadcastTopmostFullscreenCard = SwitchSettingCard(
            FluentIcon.PIN,
            "全屏时置顶",
            "全屏投送窗口始终显示在最顶层",
            cfg.topmostInFullscreen,
        )
        self.broadcastTopmostWindowedCard = SwitchSettingCard(
            FluentIcon.PIN,
            "窗口化时置顶",
            "投送界面窗口化时始终显示在最顶层",
            cfg.topmostInWindowed,
        )
        self.broadcastActionPositionCard = ComboBoxSettingCard(
            cfg.broadcastActionButtonPosition,
            FluentIcon.LAYOUT,
            "操作按钮位置",
            "设置全屏投送下方操作按钮的放置位置",
            texts=["左下角", "右下角"],
        )
        self.broadcastShowMainWindowCard = SwitchSettingCard(
            FluentIcon.HOME,
            "关闭后显示主页面",
            "关闭全屏投送后显示软件主页面",
            cfg.showMainWindowAfterBroadcast,
        )
        self.broadcastConfirmCloseCard = SwitchSettingCard(
            FluentIcon.QUESTION,
            "退出前询问",
            "关闭全屏投送前询问是否退出",
            cfg.confirmBeforeCloseBroadcast,
        )
        self.broadcastRestoreCard = SwitchSettingCard(
            FluentIcon.HISTORY,
            "启动时恢复上次投送",
            "程序退出时投送未关闭，下次启动时自动恢复标题、内容和模式",
            cfg.restoreBroadcastAtStartup,
        )

        self.aiStyleCard = AIMarkdownStyleSettingCard()
        self.aiQuotaCard = SettingCard(
            FluentIcon.HISTORY,
            "额度",
            "每天 0 点刷新",
        )
        self.aiQuotaLabel = BodyLabel("正在查询", self.aiQuotaCard)
        self.aiQuotaCard.hBoxLayout.addWidget(
            self.aiQuotaLabel,
            0,
            Qt.AlignmentFlag.AlignRight,
        )
        self.aiQuotaCard.hBoxLayout.addSpacing(16)
        self.aiMachineCodeCard = SettingCard(
            FluentIcon.FINGERPRINT,
            "当前注册机器码",
            "首次启动联网后由服务器分配，不包含原始硬件信息",
        )
        self.aiMachineCodeLabel = BodyLabel(
            cfg.aiMarkdownMachineCode.value or "正在注册",
            self.aiMachineCodeCard,
        )
        self.aiMachineCodeCard.hBoxLayout.addWidget(
            self.aiMachineCodeLabel,
            0,
            Qt.AlignmentFlag.AlignRight,
        )
        self.aiMachineCodeCard.hBoxLayout.addSpacing(16)

        (
            self.countdownBackgroundModeCard,
            self.countdownBackgroundColorCard,
            self.countdownBackgroundImageCard,
            self.countdownBackgroundScaleCard,
        ) = self._createBackgroundCards(
            "countdown",
            TIMER_BACKGROUND_MODE_TEXTS,
            "选择默认黑色、纯色或图片背景",
            "自定义倒计时背景",
            "选择考试倒计时使用的本地背景图片",
        )
        self.countdownTaskbarCard = SwitchSettingCard(
            FluentIcon.APPLICATION,
            "显示任务栏",
            "全屏倒计时时显示任务栏，方便切换应用并避免 Windows 进入免打扰模式",
            cfg.showTaskbarInCountdown,
        )
        self.countdownTopmostFullscreenCard = SwitchSettingCard(
            FluentIcon.PIN,
            "全屏时置顶",
            "全屏倒计时窗口始终显示在最顶层",
            cfg.countdownTopmostInFullscreen,
        )
        self.countdownTopmostWindowedCard = SwitchSettingCard(
            FluentIcon.PIN,
            "窗口化时置顶",
            "倒计时界面窗口化时始终显示在最顶层",
            cfg.countdownTopmostInWindowed,
        )
        self.countdownActionPositionCard = ComboBoxSettingCard(
            cfg.countdownActionButtonPosition,
            FluentIcon.LAYOUT,
            "操作按钮位置",
            "设置考试倒计时下方操作按钮的放置位置",
            texts=["左下角", "右下角"],
        )
        self.countdownShowMainWindowCard = SwitchSettingCard(
            FluentIcon.HOME,
            "关闭后显示主页面",
            "关闭考试倒计时后显示软件主页面",
            cfg.showMainWindowAfterCountdown,
        )
        self.countdownConfirmCloseCard = SwitchSettingCard(
            FluentIcon.QUESTION,
            "退出前询问",
            "关闭考试倒计时前询问是否退出",
            cfg.confirmBeforeCloseCountdown,
        )
        self.countdownConfirmResetCard = SwitchSettingCard(
            FluentIcon.SYNC,
            "重置时间前询问",
            "重置考试倒计时时询问是否重新开始",
            cfg.confirmBeforeResetCountdown,
        )

        (
            self.fullscreenClockBackgroundModeCard,
            self.fullscreenClockBackgroundColorCard,
            self.fullscreenClockBackgroundImageCard,
            self.fullscreenClockBackgroundScaleCard,
        ) = self._createBackgroundCards(
            "fullscreenClock",
            TIMER_BACKGROUND_MODE_TEXTS,
            "选择默认黑色、纯色或图片背景",
            "自定义时钟背景",
            "选择全屏时钟使用的本地背景图片",
        )
        self.fullscreenClockTaskbarCard = SwitchSettingCard(
            FluentIcon.APPLICATION,
            "显示任务栏",
            "全屏时钟显示时保留任务栏，方便切换应用并避免 Windows 进入免打扰模式",
            cfg.showTaskbarInFullscreenClock,
        )
        self.fullscreenClockWindowedCard = SwitchSettingCard(
            FluentIcon.COPY,
            "开启时默认窗口化",
            "打开全屏时钟时直接使用窗口化模式",
            cfg.fullscreenClockStartWindowed,
        )
        self.fullscreenClockTopmostFullscreenCard = SwitchSettingCard(
            FluentIcon.PIN,
            "全屏时置顶",
            "全屏时钟窗口始终显示在最顶层",
            cfg.fullscreenClockTopmostInFullscreen,
        )
        self.fullscreenClockTopmostWindowedCard = SwitchSettingCard(
            FluentIcon.PIN,
            "窗口化时置顶",
            "时钟界面窗口化时始终显示在最顶层",
            cfg.fullscreenClockTopmostInWindowed,
        )
        self.fullscreenClockActionPositionCard = ComboBoxSettingCard(
            cfg.fullscreenClockActionButtonPosition,
            FluentIcon.LAYOUT,
            "操作按钮位置",
            "设置全屏时钟下方操作按钮的放置位置",
            texts=["左下角", "右下角"],
        )
        self.fullscreenClockShowMainWindowCard = SwitchSettingCard(
            FluentIcon.HOME,
            "关闭后显示主页面",
            "关闭全屏时钟后显示软件主页面",
            cfg.showMainWindowAfterFullscreenClock,
        )
        self.fullscreenClockConfirmCloseCard = SwitchSettingCard(
            FluentIcon.QUESTION,
            "退出前询问",
            "关闭全屏时钟前询问是否退出",
            cfg.confirmBeforeCloseFullscreenClock,
        )

        self.currentTimeCard = CurrentTimeCard()
        self.timeSyncCard = SwitchSettingCard(
            FluentIcon.GLOBE,
            "网络校时",
            "从时间服务器取标准时间，只校准电教猫自己用的时间，不改 Windows 时间",
            configItem=cfg.timeSyncEnabled,
        )
        self.timeServerCard = ComboBoxSettingCard(
            cfg.timeServer,
            FluentIcon.WIFI,
            "时间服务器",
            "默认阿里云，同步不上时可以换一个试试",
            texts=TIME_SERVER_OPTIONS,
        )
        self.customTimeServerCard = LineEditSettingCard(
            FluentIcon.EDIT,
            "自定义时间服务器",
            "填写时间服务器的域名或 IP 地址",
            configItem=cfg.customTimeServer,
            placeholder="ntp.example.com",
        )
        self.timeSyncStatusCard = TimeSyncStatusCard()
        self.timeOffsetCard = SwitchSettingCard(
            FluentIcon.RINGER,
            "时间偏移",
            "对齐学校铃声：定时任务按校准时间加上偏移执行，全屏时钟不受影响",
            configItem=cfg.timeOffsetEnabled,
        )
        self.timeOffsetValueCard = TimeOffsetSettingCard()
        self.dailyDriftCard = SwitchSettingCard(
            FluentIcon.UPDATE,
            "每天自动偏移",
            "铃声的钟每天走快或走慢时，让偏移每天自动变化",
            configItem=cfg.dailyDriftEnabled,
        )
        self.dailyDriftValueCard = DailyDriftSettingCard()
        self.timeOffsetExemptionCard = TimeOffsetExemptionCard()

        self.checkUpdateCard = SwitchSettingCard(
            FluentIcon.UPDATE,
            "在应用程序启动时检查更新",
            "新版本将更稳定，并具有更多功能",
            cfg.checkUpdateAtStartUp,
        )
        self.autoRunCard = SwitchSettingCard(
            FluentIcon.VPN,
            "开机启动",
            "在系统启动时静默运行电教猫 Pro",
            cfg.autoRun,
        )
        self.cacheCard = CacheSettingCard()
        self.installLocationCard = InstallLocationSettingCard()
        from app.config.paths import APP_DATA_DIR, isPortable

        portable = isPortable()
        currentMode = "便携版" if portable else "安装版"
        self.storageModeCard = PushSettingCard(
            "切换到安装版" if portable else "切换到便携版",
            FluentIcon.SYNC,
            "配置存储模式",
            "安装版将配置和应用数据保存在用户目录；便携版保存在程序旁，"
            f"适用于系统盘有还原的情况。当前：{currentMode}（{APP_DATA_DIR}）",
        )
        self._refreshCacheSize()

        self.authorCard = HyperlinkCard(
            AUTHOR_URL,
            "打开作者的个人空间",
            FluentIcon.PROJECTOR,
            "了解作者",
            f"发现更多 {AUTHOR} 的作品",
        )
        self.logCard = PushSettingCard(
            "打开文件夹",
            FluentIcon.FOLDER,
            "日志",
            "打开保存运行日志的文件夹",
        )
        self.winUIPreviewCard = SwitchSettingCard(
            FluentIcon.DEVELOPER_TOOLS,
            "接收 C# 通道的更新",
            "C# 通道是用 C# 重写的电教猫 Pro 6，还不稳定。"
            "Pro 5 有新版本时照常提示，更新哪个由你选；更新到 C# 通道之后，除非重新安装，否则不能退回",
            cfg.receiveWinUIPreview,
        )
        self.aboutCard = PrimaryPushSettingCard(
            "检查更新",
            FluentIcon.INFO,
            "关于",
            f"© Copyright {YEAR}, {AUTHOR}. Version {VERSION}",
        )

        self.disableTouchPressCard = SwitchSettingCard(
            FluentIcon.FINGERPRINT,
            "停用新触控",
            "手指按上去不再立即显示按下效果，与 Qt 原版相同",
            cfg.disableTouchPressFeedback,
        )
        self.disableTunedTouchScrollCard = SwitchSettingCard(
            FluentIcon.SCROLL,
            "停用新滑动触控",
            "起滑改按手指移动距离取消点击，惯性和回弹恢复 Qt 原版",
            cfg.disableTunedTouchScroll,
        )
        self.disableSuperFrameRateCard = SwitchSettingCard(
            FluentIcon.SPEED_OFF,
            "停用超级帧率优化",
            "动画计时退回 Qt 默认的 16 ms，动画最多约 60 帧；屏幕刷新率不受影响",
            cfg.disableSuperFrameRate,
        )
        self.eagerPageLoadingCard = SwitchSettingCard(
            FluentIcon.SPEED_HIGH,
            "停用页面懒加载",
            "谨慎关闭页面懒加载，关闭后会造成性能不稳定或低配电脑死机。"
            "打开后立即加载全部页面，关闭后下次启动生效",
            cfg.eagerPageLoading,
        )
        self.showFrameRateCard = SwitchSettingCard(
            FluentIcon.STOP_WATCH,
            "显示帧率",
            "在主窗口、投送、考试倒计时和全屏时钟的左上角显示每秒重画的次数",
            cfg.showFrameRate,
        )

        self.antiPopupBlockCard = SwitchSettingCard(
            FluentIcon.HIDE,
            "反弹窗拦截",
            "有些弹窗拦截软件（如希沃管家）会把电教猫的窗口误当成广告弹窗关掉。开启后，"
            "电教猫在 Windows 里显示的产品名称会换成一个普通英文名，这类软件就不再误认、"
            "也不再关它的窗口——只改电教猫自己在文件属性里的名字，不动任何其它软件，"
            "界面里显示的仍是「电教猫 Pro 5」。开启或关闭都需要重启电教猫才生效。",
            cfg.antiPopupBlockEnabled,
        )
        self.antiBlockModeCard = AntiBlockModeCard(self)
        self.rotateDaysCard = RotateDaysCard(self)
        self.disguisedNameCard = PushSettingCard(
            "换一个",
            FluentIcon.SYNC,
            "换一个伪装名称",
            # 说明文字（含当前名）由 _updateDisguisedNameCard 填，构造时留空免得两处重复。
            "",
        )
        self.customNameCard = PushSettingCard(
            "自定义",
            FluentIcon.EDIT,
            "自定义伪装名称",
            "手动填一个英文软件名，下次重启生效",
        )

    def _createBackgroundCards(
        self,
        prefix: str,
        modeTexts,
        modeContent: str,
        imageTitle: str,
        imageContent: str,
    ) -> tuple:
        modeItem, colorItem, _imagePathItem, scaleItem = _backgroundItems(prefix)
        cards = (
            ComboBoxSettingCard(
                modeItem,
                FluentIcon.PHOTO,
                "背景类型",
                modeContent,
                texts=modeTexts,
            ),
            LocalizedColorSettingCard(
                colorItem,
                FluentIcon.PALETTE,
                "背景颜色",
                "纯色背景使用的颜色",
            ),
            PushSettingCard("选择图片", FluentIcon.FOLDER, imageTitle, imageContent),
            ComboBoxSettingCard(
                scaleItem,
                FluentIcon.ZOOM_IN,
                "图片缩放模式",
                "设置背景图片的缩放和对齐方式",
                texts=WINDOW_BACKGROUND_SCALE_MODES,
            ),
        )
        self._backgroundCardSets[prefix] = cards
        return cards

    def _addBackgroundSection(self, prefix: str, content: str, contentKind) -> None:
        section = self._addSection(
            f"{prefix}.background",
            "背景",
            FluentIcon.PALETTE,
            content,
            prefix,
        )
        section.addPreview(
            WindowBackgroundPreview(
                *_backgroundItems(prefix),
                contentKind,
                getattr(cfg, f"{prefix}ActionButtonPosition"),
            ),
            centered=True,
        )
        section.addLinkedSettingCards(list(self._backgroundCardSets[prefix]))

    def _addSection(
        self,
        key: str,
        title: str,
        icon=None,
        content: str = "",
        parentKey: str | None = None,
    ) -> SettingSectionView:
        view = SettingSectionView(key, self.sectionStack)
        self.sectionStack.addView(view)
        self._sectionTitles[key] = title
        self._sectionParents[key] = parentKey
        if parentKey is not None:
            parentView = self.sectionStack.view(parentKey)
            card = SettingNavigationCard(icon, title, content, parentView.container)
            card.activated.connect(lambda k=key: self.navigateToRoute(k))
            parentView.addNavigationCard(card)
            self._navigationCards[key] = card
        return view

    def _registerHomeCardPreview(self, preview):
        """Previews of the main window draw the Home Cards the home page has."""
        self._homeCardPreviews.append(preview)
        return preview

    def _initSections(self) -> None:
        root = self._addSection(ROOT_SECTION_KEY, "设置")
        # 反拦截提示是根 Section 的第一块内容，随根页一起滚动、一起被推走。
        self.antiBlockTipContainer = root.addTip(self.antiBlockTip)

        broadcast = self._addSection(
            "broadcast",
            "全屏投送",
            FluentIcon.FULL_SCREEN,
            "投送窗口、AI 整理、操作按钮和关闭行为",
            ROOT_SECTION_KEY,
        )
        self._addBackgroundSection("broadcast", "投送窗口的背景、颜色和缩放", PROJECTION_CONTENT)
        aiMarkdown = self._addSection(
            "broadcast.aiMarkdown",
            "AI 整理",
            FluentIcon.EDIT,
            "整理风格、每日额度和机器码",
            "broadcast",
        )
        aiMarkdown.addSettingCards(
            [self.aiStyleCard, self.aiQuotaCard, self.aiMachineCodeCard]
        )
        broadcast.addSubsectionTitle("窗口与显示")
        broadcast.addSettingCards(
            [
                self.broadcastTaskbarCard,
                self.broadcastTopmostFullscreenCard,
                self.broadcastTopmostWindowedCard,
                self.broadcastActionPositionCard,
            ]
        )
        broadcast.addSubsectionTitle("关闭行为")
        broadcast.addSettingCards(
            [
                self.broadcastShowMainWindowCard,
                self.broadcastConfirmCloseCard,
                self.broadcastRestoreCard,
            ]
        )

        countdown = self._addSection(
            "countdown",
            "考试倒计时",
            FluentIcon.STOP_WATCH,
            "倒计时窗口、提醒和重置行为",
            ROOT_SECTION_KEY,
        )
        self._addBackgroundSection("countdown", "倒计时窗口的背景、颜色和缩放", COUNTDOWN_CONTENT)
        countdown.addSubsectionTitle("窗口与显示")
        countdown.addSettingCards(
            [
                self.countdownTaskbarCard,
                self.countdownTopmostFullscreenCard,
                self.countdownTopmostWindowedCard,
                self.countdownActionPositionCard,
            ]
        )
        countdown.addSubsectionTitle("关闭行为")
        countdown.addSettingCards(
            [
                self.countdownShowMainWindowCard,
                self.countdownConfirmCloseCard,
                self.countdownConfirmResetCard,
            ]
        )

        fullscreenClock = self._addSection(
            "fullscreenClock",
            "全屏时钟",
            AssetIcon.SHIFTS,
            "时钟窗口、操作按钮和关闭行为",
            ROOT_SECTION_KEY,
        )
        self._addBackgroundSection("fullscreenClock", "时钟窗口的背景、颜色和缩放", CLOCK_CONTENT)
        fullscreenClock.addSubsectionTitle("窗口与显示")
        fullscreenClock.addSettingCards(
            [
                self.fullscreenClockTaskbarCard,
                self.fullscreenClockWindowedCard,
                self.fullscreenClockTopmostFullscreenCard,
                self.fullscreenClockTopmostWindowedCard,
                self.fullscreenClockActionPositionCard,
            ]
        )
        fullscreenClock.addSubsectionTitle("关闭行为")
        fullscreenClock.addSettingCards(
            [
                self.fullscreenClockShowMainWindowCard,
                self.fullscreenClockConfirmCloseCard,
            ]
        )

        time = self._addSection(
            "time",
            "时间",
            FluentIcon.DATE_TIME,
            "网络校时和对铃用的时间偏移",
            ROOT_SECTION_KEY,
        )
        time.addSettingCards([self.currentTimeCard])
        time.addLinkedSettingCards(
            [
                self.timeSyncCard,
                self.timeServerCard,
                self.customTimeServerCard,
                self.timeSyncStatusCard,
            ]
        )
        time.addLinkedSettingCards(
            [
                self.timeOffsetCard,
                self.timeOffsetValueCard,
                self.dailyDriftCard,
                self.dailyDriftValueCard,
                self.timeOffsetExemptionCard,
            ]
        )

        self._addSection(
            "personalization",
            "个性化",
            FluentIcon.BRUSH,
            "外观、字体、主页横幅、软件图标和系统托盘",
            ROOT_SECTION_KEY,
        )
        appearance = self._addSection(
            "personalization.appearance",
            "外观",
            FluentIcon.PALETTE,
            "应用主题、主题色、窗口背景透明材质、窗口过渡动画、窗口标题和侧边栏入口",
            "personalization",
        )
        appearance.addPreview(self._registerHomeCardPreview(MainWindowPreview()))
        appearance.addSettingCards(
            [
                self.themeModeCard,
                self.themeColorCard,
                self.backgroundEffectCard,
                self.windowTransitionCard,
                self.windowTitleCard,
                self.showCreditsCard,
            ]
        )
        font = self._addSection(
            "personalization.font",
            "字体",
            FluentIcon.FONT,
            "软件字体，可统一设置或中西文分开设置",
            "personalization",
        )
        font.addPreview(self._registerHomeCardPreview(MainWindowPreview()))
        font.addLinkedSettingCards(
            [self.fontModeCard, self.appFontCard, self.latinFontCard, self.cjkFontCard]
        )
        banner = self._addSection(
            "personalization.banner",
            "主页横幅",
            FluentIcon.PHOTO,
            "主页横幅的显示、图片、亮度和缩放",
            "personalization",
        )
        banner.addPreview(self._registerHomeCardPreview(MainWindowPreview()))
        # 缩放方式紧跟来源：选预设会当场改掉它。
        banner.addLinkedSettingCards(
            [
                self.showBannerCard,
                self.bannerSourceCard,
                self.chooseImageCard,
                self.bannerScaleCard,
                self.bannerBrightnessCard,
            ]
        )
        applicationIcon = self._addSection(
            "personalization.icon",
            "软件图标",
            FluentIcon.APPLICATION,
            "主窗口和启动页的图标，系统托盘默认跟随",
            "personalization",
        )
        applicationIcon.addPreview(self._registerHomeCardPreview(ApplicationIconPreview()))
        applicationIcon.addLinkedSettingCards(
            [self.applicationIconSourceCard, self.applicationIconCard]
        )
        tray = self._addSection(
            "personalization.tray",
            "系统托盘",
            FluentIcon.MENU,
            "托盘图标、提示文字、点击行为和托盘菜单",
            "personalization",
        )
        tray.addPreview(self._registerHomeCardPreview(TrayPreview()))
        tray.addSubsectionTitle("图标与提示")
        tray.addLinkedSettingCards([self.trayIconSourceCard, self.trayIconCard])
        tray.addSettingCards([self.trayTooltipCard])
        tray.addSubsectionTitle("点击行为")
        tray.addSettingCards([self.trayLeftClickCard])
        tray.addSubsectionTitle("托盘菜单")
        tray.addSettingCards(self.trayMenuCards)
        tray.addSubsectionTitle("主页卡片")
        tray.addWidget(self.trayCardShortcutList)

        software = self._addSection(
            "software",
            "应用",
            FluentIcon.SETTING,
            "启动、更新、存储、缓存、日志和应用市场",
            ROOT_SECTION_KEY,
        )
        software.addSettingCards(
            [
                self.checkUpdateCard,
                self.autoRunCard,
                self.storageModeCard,
                self.cacheCard,
                self.logCard,
            ]
        )
        appStore = self._addSection(
            "software.appStore",
            "应用市场",
            FluentIcon.APPLICATION,
            "应用安装位置",
            "software",
        )
        appStore.addSettingCards([self.installLocationCard])
        developer = self._addSection(
            DEVELOPER_SECTION_KEY,
            "开发人员选项",
            FluentIcon.DEVELOPER_TOOLS,
            "触控、帧率和页面懒加载。本选项仅供开发人员调试使用",
            "software",
        )
        developer.addSettingCards(
            [
                self.disableTouchPressCard,
                self.disableTunedTouchScrollCard,
                self.disableSuperFrameRateCard,
                self.eagerPageLoadingCard,
                self.showFrameRateCard,
            ]
        )

        antiPopupBlock = self._addSection(
            ANTI_POPUP_BLOCK_SECTION_KEY,
            "反弹窗拦截",
            FluentIcon.HIDE,
            "被弹窗拦截软件误关窗口时的兼容开关",
            ROOT_SECTION_KEY,
        )
        # 模式、间隔、换名/自定义都随开关（及模式）显隐，连在同一块底板上。
        antiPopupBlock.addLinkedSettingCards(
            [
                self.antiPopupBlockCard,
                self.antiBlockModeCard,
                self.rotateDaysCard,
                self.disguisedNameCard,
                self.customNameCard,
            ]
        )

        about = self._addSection(
            "about",
            "关于",
            FluentIcon.INFO,
            "版本、支持和项目相关信息",
            ROOT_SECTION_KEY,
        )
        about.addSettingCards(
            [self.authorCard, self.winUIPreviewCard, self.aboutCard]
        )

    def _initLayout(self) -> None:
        self.vBoxLayout.setContentsMargins(0, 0, 0, 0)
        self.vBoxLayout.setSpacing(0)
        breadcrumbLayout = QVBoxLayout(self.breadcrumbWidget)
        breadcrumbLayout.setContentsMargins(30, 20, 30, 10)
        breadcrumbLayout.addWidget(self.breadcrumbBar)
        self.vBoxLayout.addWidget(self.breadcrumbWidget)
        self.vBoxLayout.addWidget(self.sectionStack, 1)

    def _bind(self) -> None:
        self.breadcrumbBar.currentItemChanged.connect(self.navigateToRoute)
        self.applicationIconCard.clicked.connect(self._onChooseApplicationIconClicked)
        self.trayIconCard.clicked.connect(self._onChooseTrayIconClicked)
        self.chooseImageCard.clicked.connect(self._onChooseImageClicked)
        for prefix, cards in self._backgroundCardSets.items():
            modeItem, _colorItem, imagePathItem, _scaleItem = _backgroundItems(prefix)
            cards[2].clicked.connect(
                lambda _=None, path=imagePathItem, mode=modeItem: (
                    self._onChooseBackgroundImageClicked(path, mode)
                )
            )
            modeItem.valueChanged.connect(self._refreshConditionalCards)
        self.autoRunCard.checkedChanged.connect(self._onAutoRunChanged)
        self.winUIPreviewCard.checkedChanged.connect(self._onWinUIPreviewToggled)
        self.aboutCard.clicked.connect(self._onAboutCardClicked)
        self.cacheCard.clicked.connect(self._onClearCache)
        self.storageModeCard.clicked.connect(self._onStorageModeClicked)
        self.installLocationCard.changeRequested.connect(
            self._onChangeInstallLocationClicked
        )
        self.installLocationCard.resetRequested.connect(
            lambda: self.installLocationChangeRequested.emit("")
        )
        self.logCard.clicked.connect(self._onOpenLogClicked)
        self.aiQuotaReceived.connect(self._onAIQuotaReceived)
        cfg.appFontMode.valueChanged.connect(self._refreshConditionalCards)
        cfg.applicationIconSource.valueChanged.connect(self._refreshConditionalCards)
        cfg.trayIconSource.valueChanged.connect(self._refreshConditionalCards)
        cfg.bannerImageSource.valueChanged.connect(self._onBannerImageSourceChanged)
        cfg.bannerImageSource.valueChanged.connect(self._refreshConditionalCards)
        cfg.showBanner.valueChanged.connect(self._refreshConditionalCards)
        for item in (
            cfg.timeSyncEnabled,
            cfg.timeServer,
            cfg.timeOffsetEnabled,
            cfg.dailyDriftEnabled,
        ):
            item.valueChanged.connect(self._refreshConditionalCards)
        cfg.aiMarkdownMachineCode.valueChanged.connect(self._onMachineCodeChanged)
        self.antiPopupBlockCard.checkedChanged.connect(self._onAntiPopupBlockToggled)
        self.disguisedNameCard.clicked.connect(self._onRerollDisguisedName)
        self.customNameCard.clicked.connect(self._onSetCustomName)
        self.antiBlockTip.goRequested.connect(self._onAntiBlockTipGo)
        self.antiBlockTip.dismissedForNow.connect(self._onAntiBlockTipDismissForNow)
        self.antiBlockTip.dismissedForever.connect(self._onAntiBlockTipDismissForever)
        cfg.antiPopupBlockEnabled.valueChanged.connect(self._refreshConditionalCards)
        cfg.antiPopupBlockMode.valueChanged.connect(self._refreshConditionalCards)
        # valueChanged 会把新值传进来，这两个槽不收参数，用 lambda 吞掉。
        cfg.antiPopupBlockEnabled.valueChanged.connect(
            lambda _=None: self._updateAntiBlockTip()
        )
        cfg.disguisedProductName.valueChanged.connect(
            lambda _=None: self._updateDisguisedNameCard()
        )
        for view in self.sectionStack.views():
            for cardList in view.cardLists():
                for card in cardList.settingCards():
                    self._cardLists[card] = cardList
        self._refreshConditionalCards()
        self._updateDisguisedNameCard()
        self._updateAntiBlockTip()

    def _onBannerImageSourceChanged(self, source: str) -> None:
        scaleMode = BANNER_PRESET_SCALE_MODES.get(source)
        if scaleMode is not None:
            cfg.set(cfg.bannerScaleMode, scaleMode)

    def _conditionalCardVisibility(self) -> dict[QWidget, bool]:
        separateFonts = cfg.appFontMode.value == APP_FONT_MODES[1]
        bannerShown = bool(cfg.showBanner.value)
        timeSync = bool(cfg.timeSyncEnabled.value)
        timeOffset = bool(cfg.timeOffsetEnabled.value)
        visibility = {
            self.appFontCard: not separateFonts,
            self.latinFontCard: separateFonts,
            self.cjkFontCard: separateFonts,
            self.applicationIconCard: cfg.applicationIconSource.value == "自定义",
            self.trayIconCard: cfg.trayIconSource.value == "自定义",
            self.bannerSourceCard: bannerShown,
            self.chooseImageCard: (
                bannerShown and cfg.bannerImageSource.value == "自定义"
            ),
            self.bannerScaleCard: bannerShown,
            self.bannerBrightnessCard: bannerShown,
            self.timeServerCard: timeSync,
            self.customTimeServerCard: (
                timeSync and cfg.timeServer.value == CUSTOM_TIME_SERVER
            ),
            self.timeSyncStatusCard: timeSync,
            self.timeOffsetValueCard: timeOffset,
            self.dailyDriftCard: timeOffset,
            self.dailyDriftValueCard: timeOffset and bool(cfg.dailyDriftEnabled.value),
            self.timeOffsetExemptionCard: timeOffset,
            self.antiBlockModeCard: bool(cfg.antiPopupBlockEnabled.value),
            self.rotateDaysCard: (
                bool(cfg.antiPopupBlockEnabled.value)
                and cfg.antiPopupBlockMode.value == anti_popup_block.MODE_AUTO
            ),
            self.disguisedNameCard: (
                bool(cfg.antiPopupBlockEnabled.value)
                and cfg.antiPopupBlockMode.value == anti_popup_block.MODE_MANUAL
            ),
            self.customNameCard: (
                bool(cfg.antiPopupBlockEnabled.value)
                and cfg.antiPopupBlockMode.value == anti_popup_block.MODE_MANUAL
            ),
        }
        for prefix, (_modeCard, colorCard, imageCard, scaleCard) in (
            self._backgroundCardSets.items()
        ):
            mode = _backgroundItems(prefix)[0].value
            visibility[colorCard] = mode == "纯色"
            visibility[imageCard] = mode == "图片"
            visibility[scaleCard] = mode == "图片"
        return visibility

    def _refreshConditionalCards(self, _value=None) -> None:
        for card, visible in self._conditionalCardVisibility().items():
            cardList = self._cardLists.get(card)
            if cardList is not None:
                cardList.setSettingCardVisible(card, visible)

    def _onChooseApplicationIconClicked(self) -> None:
        self._chooseIcon("选择软件图标", cfg.applicationIconPath, cfg.applicationIconSource)

    def _onChooseTrayIconClicked(self) -> None:
        self._chooseIcon("选择托盘图标", cfg.trayIconPath, cfg.trayIconSource)

    def _chooseIcon(self, title: str, pathItem, sourceItem) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self,
            title,
            "",
            "图片文件 (*.png *.jpg *.jpeg *.bmp *.webp *.svg *.ico)",
        )
        if not path:
            return
        cfg.set(pathItem, path)
        cfg.set(sourceItem, "自定义")

    def setHomeCards(self, entries) -> None:
        self.trayCardShortcutList.setHomeCards(entries)
        for preview in self._homeCardPreviews:
            preview.setHomeCards(entries)

    @property
    def trayCardShortcutSwitches(self) -> dict:
        return self.trayCardShortcutList.switches

    def _onChooseBackgroundImageClicked(self, pathItem, modeItem) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self,
            "选择背景图片",
            "",
            "图片文件 (*.png *.jpg *.jpeg *.bmp *.webp)",
        )
        if not path:
            return
        cfg.set(pathItem, path)
        cfg.set(modeItem, "图片")

    def _onChooseImageClicked(self) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self,
            "选择自定义图片",
            "",
            "图片文件 (*.png *.jpg *.jpeg *.bmp)",
        )
        if not path:
            return
        cfg.set(cfg.bannerImagePath, path)
        cfg.set(cfg.bannerImageSource, "自定义")

    def _onWinUIPreviewToggled(self, checked: bool) -> None:
        if not checked:
            return
        box = MessageBox(
            "接收 C# 通道的更新",
            "打开后，C# 通道有新版本时会提示更新到电教猫 Pro 6。\n\n"
            "更新过去之后，除非重新安装，否则不能退回现在的版本。设置会保留。",
            self.window(),
        )
        box.yesButton.setText("打开")
        box.cancelButton.setText("取消")
        try:
            accepted = box.exec()
        finally:
            box.deleteLater()
        if not accepted:
            # 关掉时上面直接返回，不会再问一次。
            self.winUIPreviewCard.setValue(False)

    def _onAboutCardClicked(self) -> None:
        self.window().checkForUpdates(manual=True)

    def _onOpenLogClicked(self) -> None:
        LOG_DIR.mkdir(parents=True, exist_ok=True)
        QDesktopServices.openUrl(QUrl.fromLocalFile(str(LOG_DIR)))

    def _onClearCache(self) -> None:
        # 正在下载时直接报错：先问再拒绝，用户白点一次。确认之后 clearAppStoreCache() 还会在锁里再查一次。
        try:
            ensureAppStoreCacheClearable()
        except ApplicationStoreError as error:
            self._showClearCacheError(error)
            return
        dialog = MessageBox(
            "清除缓存",
            "将删除应用图片、临时安装包和运行日志，日志删除后无法找回。\n\n"
            "设置和已安装的应用不受影响。",
            self.window(),
        )
        dialog.yesButton.setText("清除")
        dialog.cancelButton.setText("取消")
        try:
            accepted = dialog.exec()
        finally:
            dialog.deleteLater()
        if not accepted:
            return
        try:
            # 有应用正在下载或安装时这一步就拒绝，日志也留着不动：要么全清，要么不清。
            clearAppStoreCache()
        except (ApplicationStoreError, OSError) as error:
            self._showClearCacheError(error)
            return
        clearLogs()
        self._refreshCacheSize()
        self.appStoreCacheCleared.emit()
        InfoBar.success(
            "缓存已清理",
            "应用图片、临时安装包和日志已删除。",
            duration=3000,
            position=InfoBarPosition.BOTTOM_RIGHT,
            parent=self.window(),
        )

    def _showClearCacheError(self, error: Exception) -> None:
        InfoBar.error(
            "清理失败",
            str(error),
            duration=4000,
            position=InfoBarPosition.BOTTOM_RIGHT,
            parent=self.window(),
        )

    def _onAutoRunChanged(self, enabled: bool) -> None:
        from app.platform.run_at_login import setRunAtLogin

        try:
            setRunAtLogin(enabled)
        except OSError as error:
            from app.common.error_report import reportError

            logger.exception("修改开机启动设置失败")
            reportError(type(error), error, error.__traceback__)
            signalBus.catchException.emit(str(error))

    def _onChangeInstallLocationClicked(self) -> None:
        current = install_location.installLocation()
        path = QFileDialog.getExistingDirectory(
            self,
            "选择应用安装位置",
            str(current if current.is_dir() else Path.home()),
        )
        if path:
            self.installLocationChangeRequested.emit(str(Path(path)))

    def _onStorageModeClicked(self) -> None:
        from app.config.paths import (
            PORTABLE_DATA_DIR,
            USER_DATA_DIR,
            isPortable,
            migrateAppData,
        )

        portable = isPortable()
        target = USER_DATA_DIR if portable else PORTABLE_DATA_DIR
        mode = "安装版" if portable else "便携版"
        dialog = MessageBox(
            "切换配置存储模式",
            f"确定切换到{mode}吗？\n\n数据会复制到新位置，程序随后退出；重新打开后生效。",
            self.window(),
        )
        try:
            accepted = dialog.exec()
        finally:
            dialog.deleteLater()
        if not accepted:
            return
        application = QApplication.instance()
        application.aboutToQuit.connect(lambda: migrateAppData(target))
        application.quit()

    def routeFor(self, key: str) -> list[str]:
        route = []
        while key is not None:
            route.append(key)
            key = self._sectionParents.get(key)
        route.reverse()
        return route

    def routeLabel(self, key: str) -> str:
        return " › ".join(
            self._sectionTitles[node]
            for node in self.routeFor(key)
            if node != ROOT_SECTION_KEY
        )

    def currentRouteKey(self) -> str | None:
        return self.sectionStack.currentKey()

    def navigateToRoute(
        self,
        key: str,
        animated: bool = True,
        highlightCard=None,
    ) -> None:
        if key not in self._sectionTitles:
            return
        current = self.sectionStack.currentKey()
        isBack = current is not None and key in self.routeFor(current)
        self.highlight.clear()
        self._updateBreadcrumb(key)
        self.sectionStack.setCurrentView(key, isBack=isBack, animated=animated)
        if highlightCard is None:
            return
        delay = SLIDE_DURATION_MS if animated and current != key else 0
        QTimer.singleShot(delay, lambda: self._revealCard(key, highlightCard))

    def _updateBreadcrumb(self, key: str) -> None:
        # 重建期间必须屏蔽信号：clear() 和 addItem() 都会发 currentItemChanged。
        self.breadcrumbBar.blockSignals(True)
        self.breadcrumbBar.clear()
        for node in self.routeFor(key):
            self.breadcrumbBar.addItem(node, self._sectionTitles[node])
        self.breadcrumbBar.blockSignals(False)

    def _revealCard(self, key: str, card) -> None:
        view = self.sectionStack.view(key)
        if view is None or view is not self.sectionStack.currentView():
            return
        view.scrollToCard(card)
        self.highlight.showOn(card)

    @staticmethod
    def _cardTarget(card):
        return card.card if isinstance(card, CollapsibleSettingCard) else card

    def _buildSuggestions(self) -> None:
        entries = []
        for key in self._sectionTitles:
            if key == DEVELOPER_SECTION_KEY:
                # 开发人员选项只供开发人员调试，不让老师搜到。
                continue
            view = self.sectionStack.view(key)
            for card in view.settingCards():
                entries.append((self._cardTarget(card).titleLabel.text(), key, card))
        # 三套窗口设置里有九个标题一字不差，只有重名的才补上完整路径。
        duplicated = Counter(title for title, _, _ in entries)
        self._suggestions = [
            SettingSuggestion(
                title if duplicated[title] == 1 else f"{self.routeLabel(key)} › {title}",
                key,
                card,
                self._cardTarget(card).iconLabel.icon,
            )
            for title, key, card in entries
        ]

    def searchSuggestions(self, text: str) -> list[SettingSuggestion]:
        keyword = text.strip().lower()
        if not keyword:
            return []
        visibility = self._conditionalCardVisibility()
        matches = []
        for suggestion in self._suggestions:
            if not visibility.get(suggestion.card, True):
                continue
            title = self._cardTarget(suggestion.card).titleLabel.text()
            if keyword in title.lower():
                matches.append(suggestion)
            if len(matches) >= self.MAX_SUGGESTIONS:
                break
        return matches

    def navigateToSuggestion(self, suggestion: SettingSuggestion) -> None:
        self.navigateToRoute(suggestion.routeKey, highlightCard=suggestion.card)

    def showEvent(self, event) -> None:
        self._refreshCacheSize()
        self._refreshAIQuota()
        self._updateAntiBlockTip()
        super().showEvent(event)

    def _updateAntiBlockTip(self) -> None:
        self.antiBlockTipContainer.setVisible(
            anti_popup_block.tipShouldShow(
                bool(cfg.antiPopupBlockEnabled.value),
                bool(cfg.antiPopupBlockTipDismissed.value),
                self._antiBlockTipSessionDismissed,
            )
        )

    def _updateDisguisedNameCard(self) -> None:
        current = (cfg.disguisedProductName.value or "").strip()
        current = current or anti_popup_block.DEFAULT_DISGUISED_NAME
        self.disguisedNameCard.setContent(
            f"随机换成另一个英文名，下次重启生效（当前：{current}）"
        )

    def _confirmAntiBlockRestart(self, content: str) -> bool:
        box = MessageBox("反弹窗拦截", content, self.window())
        box.yesButton.setText("立即重启")
        box.cancelButton.setText("取消")
        try:
            return bool(box.exec())
        finally:
            box.deleteLater()

    def _stampBaselineToday(self) -> None:
        # 换名即把「上次换名日期」设成今天，自动轮换的到点从这里起算。
        cfg.set(cfg.antiPopupBlockRotatedOn, clock.calibratedNow().date().isoformat())

    def _onAntiPopupBlockToggled(self, checked: bool) -> None:
        # 取消重启时会回拨开关，下面的还原已挡掉回拨信号；这个标志是多一层重入保护。
        if self._antiBlockApplying:
            return
        action = "开启" if checked else "关闭"
        if self._confirmAntiBlockRestart(
            f"{action}反弹窗拦截需要重启电教猫才能生效，现在重启？"
        ):
            if checked:
                # 自动管理首次开启立即随机，不停留在所有机器共享的 DJCat Pro。
                if cfg.antiPopupBlockMode.value == anti_popup_block.MODE_AUTO:
                    cfg.set(
                        cfg.disguisedProductName,
                        anti_popup_block.randomDisguisedName(
                            exclude=(cfg.disguisedProductName.value or "").strip()
                        ),
                    )
                self._stampBaselineToday()
            self.antiPopupBlockApplyRequested.emit()
            return
        # 回拨开关会再发 checkedChanged；挡掉信号免得又进一次确认（连带 cfg 回拨的递归）。
        self._antiBlockApplying = True
        try:
            with QSignalBlocker(self.antiPopupBlockCard.switchButton):
                self.antiPopupBlockCard.setValue(not checked)
        finally:
            self._antiBlockApplying = False

    def _onRerollDisguisedName(self) -> None:
        newName = anti_popup_block.randomDisguisedName(
            exclude=(cfg.disguisedProductName.value or "").strip()
        )
        if not self._confirmAntiBlockRestart(
            f"把伪装名称换成「{newName}」并重启电教猫生效？"
        ):
            return
        cfg.set(cfg.disguisedProductName, newName)
        self._stampBaselineToday()
        self.antiPopupBlockApplyRequested.emit()

    def _onSetCustomName(self) -> None:
        current = (cfg.disguisedProductName.value or "").strip()
        dialog = CustomNameDialog(
            current or anti_popup_block.DEFAULT_DISGUISED_NAME, self.window()
        )
        # 对话框的「确定并重启」本身就是确认，不再二次确认；校验在 dialog.validate 里。
        if not dialog.exec():
            return
        name = dialog.name()
        if not name or name == current:
            return
        cfg.set(cfg.disguisedProductName, name)
        self._stampBaselineToday()
        self.antiPopupBlockApplyRequested.emit()

    def _onAntiBlockTipGo(self) -> None:
        # 不替用户进去：提示只在根页上，把根页上的那一行指给他，由他自己点。
        card = self._navigationCards[ANTI_POPUP_BLOCK_SECTION_KEY]
        self.sectionStack.view(ROOT_SECTION_KEY).scrollCardIntoView(card)
        self.highlight.showOn(card)

    def _onAntiBlockTipDismissForNow(self) -> None:
        self._antiBlockTipSessionDismissed = True
        self._updateAntiBlockTip()

    def _onAntiBlockTipDismissForever(self) -> None:
        cfg.set(cfg.antiPopupBlockTipDismissed, True)
        self._updateAntiBlockTip()

    def _refreshCacheSize(self) -> None:
        try:
            size = appStoreImageCache.size()
        except OSError:
            size = 0
        self.cacheCard.setCacheSize(size + clearableLogSize())

    def flushPendingSave(self) -> None:
        for card in (
            self.aiStyleCard,
            self.windowTitleCard,
            self.trayTooltipCard,
            self.customTimeServerCard,
        ):
            card.flushPendingSave()

    def hideEvent(self, event) -> None:
        self.flushPendingSave()
        super().hideEvent(event)

    def _refreshAIQuota(self) -> None:
        if self._aiQuotaLoading:
            return
        self._aiQuotaLoading = True
        self.aiQuotaLabel.setText("正在查询")
        self.aiQuotaCard.contentLabel.setText("每天 0 点刷新")
        threading.Thread(target=self._fetchAIQuota, daemon=True).start()

    def _fetchAIQuota(self) -> None:
        quota = fetchQuota()
        try:
            self.aiQuotaReceived.emit(
                *quota if quota else (-1, -1, 1, None, "")
            )
        except RuntimeError:
            # The settings page can be destroyed while the network request is
            # still running during application shutdown.
            pass

    def _onAIQuotaReceived(
        self,
        remaining: int,
        limit: int,
        _cost: int,
        peakEnabled,
        machineCode: str,
    ) -> None:
        self._aiQuotaLoading = False
        self.aiQuotaLabel.setText(
            "暂时无法获取" if remaining < 0 else f"{remaining} / {limit}"
        )
        self.aiQuotaCard.contentLabel.setText(
            f"每天 0 点刷新；{PEAK_HOURS_TEXT} 每次扣 2 次，其余时段扣 1 次"
            if peakEnabled
            else "每天 0 点刷新"
        )
        if machineCode:
            cfg.set(cfg.aiMarkdownMachineCode, machineCode)

    def _onMachineCodeChanged(self, machineCode: str) -> None:
        self.aiMachineCodeLabel.setText(machineCode or "正在注册")

