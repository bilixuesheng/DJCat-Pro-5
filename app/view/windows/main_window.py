import json
import os
import queue
import re
import subprocess
import sys
import threading
import time
from collections import deque
from datetime import datetime, timedelta
from pathlib import Path

from loguru import logger
from PySide6.QtCore import (
    QObject,
    QPoint,
    QPropertyAnimation,
    QProcess,
    QRect,
    Qt,
    QThread,
    QTimer,
    QUrl,
    Signal,
)
from PySide6.QtGui import QColor
from PySide6.QtWidgets import QApplication, QGraphicsOpacityEffect, QVBoxLayout, QWidget
from shiboken6 import delete, isValid
from qfluentwidgets import FluentIcon as FIF
from qfluentwidgets import (
    DrillInTransitionStackedWidget,
    InfoBar,
    InfoBarIcon,
    InfoBarPosition,
    IndeterminateProgressRing,
    MessageBox,
    MessageBoxBase,
    MSFluentWindow,
    NavigationItemPosition,
    PrimaryPushButton,
    PushButton,
    SearchLineEdit,
    SplashScreen,
    SubtitleLabel,
    Theme,
    isDarkTheme,
    qconfig,
    qrouter,
    setTheme,
    setThemeColor,
)

if sys.platform == "win32":
    from ctypes.wintypes import MSG

    import win32con
    import win32gui
    from qframelesswindow import AcrylicWindow

from app.common import clock
from app.common.pasted_images import cleanupPastedImages
from app.common.application_icon import applicationIcon
from app.common.application_version import isUpdateAvailable
from app.common.home_card_tasks import (
    APPLICATION_HOME_CARD_TRIGGER,
    APPLICATION_QUIT_EVENT,
    APPLICATION_STARTUP_EVENT,
    CLOSE_HOME_CARD_ACTION,
    CUSTOM_HOME_CARD_TASK,
    EXISTING_HOME_CARD_TASK,
    HOME_CARD_TASK_KEY,
    SCHEDULED_HOME_CARD_TRIGGER,
    SILENT_STARTUP_EVENT,
    WALLPAPER_HOME_CARD_TASK,
    homeCardTaskState,
    normalizeHomeCardTasks,
    updateHomeCardTaskState,
)
from app.common.home_cards import ActionSequenceWorker, normalizePinnedCards
from app.common.incremental_update import IncrementalUpdateWorker, latestRelease
from app.common.interval_tasks import dueIntervalTasks
from app.common.process_guard import STARTUP_HOLD_SECONDS, ProcessGuard, stopMessage
from app.common.time_sync import TimeSync
from app.common.update_download import (
    MAX_UPDATE_BYTES,
    UpdateDownloadWorker,
    clearUpdateDirectory,
    isHttpsResponseChain,
    takeUpdateFailure,
    validateClientUpdateZip,
)
from app.common.wallpaper import WallpaperWorker
from app.config.cfg import TIME_OFFSET_KINDS, cfg, currentThemeColor
from app.config.constants import (
    APP_NAME,
    DOWNLOAD_URL,
    PREVIEW_UPDATE_API,
    UPDATE_API,
    VERSION,
    normalizeReleaseVersion,
)
from app.config.paths import APP_DIR, ASSET_DIR, UPDATE_STAGING_DIR, UPDATE_ZIP_PATH
from app.platform.application import raiseWindow
from app.platform.background_effect import (
    applyBackgroundEffect,
    isWin10,
    suspendAcrylic,
    suspendsAcrylicDuringMove,
)
from app.platform.processes import processesUnder, terminateProcessesUnder
from app.signal_bus import signalBus
from app.view.components.frame_rate import trackFrameRate
from app.view.components.scroll_area import refreshOpaqueScrolling, releaseTouchGestures
from app.view.components.setting_suggestion_menu import SettingSuggestionMenu
from app.view.components.update_toast import UpdateToast
from app.view.pages.home_page import HomePage
from app.view.shell.tray import SystemTrayIcon
from app.view.windows.application_relocation import ApplicationRelocation
from app.view.windows.memory_release import MemoryRelease


SCHEDULE_CATCH_UP_LIMIT = timedelta(seconds=60)
SHUTDOWN_CATCH_UP_LIMIT = timedelta(seconds=5)
# 已执行的定时触发记多久：时间往回跳（改偏移、校时、跨零点）时靠它不重复执行。
TRIGGERED_SCHEDULE_MEMORY = timedelta(days=1)
# 主窗口没有返回按钮，qrouter 记下的切页历史从来不会被弹出。
NAVIGATION_HISTORY_LIMIT = 16
# Update Toast 下载中的宽度按这个大小的进度文字预留：更新包上限 1 GiB，以 MB 计时数字最长。
WIDEST_DOWNLOAD_SIZE = 1023.9 * 1024**2


class CustomSplashScreen(SplashScreen):
    def finish(self):
        opacityEffect = QGraphicsOpacityEffect(self)
        opacityEffect.setOpacity(1)
        self.setGraphicsEffect(opacityEffect)
        opacityAnimation = QPropertyAnimation(opacityEffect, b"opacity", self)
        opacityAnimation.setStartValue(1)
        opacityAnimation.setEndValue(0)
        opacityAnimation.setDuration(200)
        opacityAnimation.finished.connect(self.deleteLater)
        opacityAnimation.start()


class UpdateWorker(QObject):
    """查正式版；打开了 WinUI Preview 时也查预览版，两边的结果一起报，正式版在前。

    正式版以 GitHub 和镜像上的 Release List 为准，都问不到才用更新接口的；更新日志只有
    更新接口有。预览版那边出什么错都只当没有预览版，不影响正式版的检查。
    """

    finished = Signal(list, str)

    RETRY_COUNT = 3
    # 已经查到新版本以后，最多再为更新日志等这么久。
    NOTE_TIMEOUT = 5

    def __init__(self, includePreview=False):
        super().__init__()
        self.includePreview = includePreview

    def run(self):
        data, error = self._checkRelease()
        releases = [] if error else [data]
        if self.includePreview:
            preview, previewError = self._fetch(PREVIEW_UPDATE_API, 0)
            if previewError:
                logger.warning("检查 WinUI 预览体验版失败：{}", previewError)
            elif self._isNewerPreview(preview, data):
                releases.append(preview)
        self.finished.emit(releases, "" if releases else error)

    def _checkRelease(self):
        answers = queue.Queue()
        threading.Thread(
            target=lambda: answers.put(self._fetch(UPDATE_API, self.RETRY_COUNT)),
            daemon=True,
        ).start()
        release = latestRelease()
        if release is None:
            return answers.get()
        try:
            server, _error = answers.get(timeout=self.NOTE_TIMEOUT)
        except queue.Empty:
            server = {}
        # 更新接口比 GitHub 晚一点才更新，那时它给的还是上一版的日志。
        note = (
            server.get("update_note", "")
            if server.get("latest_version") == release.version
            else ""
        )
        return {
            "latest_version": release.version,
            "update_note": note,
            "release": release,
        }, ""

    @staticmethod
    def _isNewerPreview(preview, release):
        if preview.get("latest_version") is None:
            return False
        try:
            version = normalizeReleaseVersion(preview["latest_version"])
            if not str(preview.get("url", "")).startswith("https://"):
                raise ValueError("更新包地址无效")
            if not re.fullmatch(r"[0-9a-f]{64}", str(preview.get("sha256", ""))):
                raise ValueError("更新包校验值无效")
        except ValueError as error:
            logger.warning("WinUI 预览体验版的信息无效：{}", error)
            return False
        # 转正以后正式版更新，旧的预览版不再提示；正式版没查到或格式无效时照样提示预览版。
        return not isUpdateAvailable(version, str(release.get("latest_version") or "0"))

    @staticmethod
    def _fetch(url, retryCount):
        import requests

        for retry in range(retryCount + 1):
            response = None
            try:
                response = requests.get(url, timeout=5)
                response.raise_for_status()
                if not isHttpsResponseChain(response, url):
                    raise ValueError("更新接口必须保持 HTTPS")
                data = response.json()
                if not isinstance(data, dict):
                    raise ValueError("更新接口返回格式无效")
                return data, ""
            except (requests.RequestException, ValueError) as error:
                if retry == retryCount:
                    return {}, str(error)
                time.sleep(1)
            finally:
                if response is not None:
                    response.close()


# 开机自启时网络常常还没通：报到没成功就隔一阵再试，越来越疏，之后每 10 分钟一次。
MACHINE_REGISTRATION_RETRY_SECONDS = (30, 60, 120, 300, 600)


class MachineRegistrationWorker(QObject):
    finished = Signal(str)

    def run(self):
        from app.common.ai_markdown import registerMachine

        self.finished.emit(registerMachine() or "")


class PinnedIconWorker(QObject):
    """补下 Application Home Card 缺了的图片；失败只记日志，等下次启动或打开应用市场再补。"""

    iconLoaded = Signal(str, str)
    finished = Signal()

    def __init__(self, urls):
        super().__init__()
        self.urls = urls
        self._canceled = threading.Event()

    def cancel(self):
        self._canceled.set()

    def run(self):
        try:
            from app.common.application_store import appStoreImageCache

            for url in self.urls:
                if self._canceled.is_set():
                    return
                try:
                    path = appStoreImageCache.get(url)
                except Exception as error:
                    logger.warning(
                        "主页应用卡片的图标补下失败（{}）：{}",
                        QUrl(url).fileName(),
                        error,
                    )
                    continue
                self.iconLoaded.emit(url, str(path))
        finally:
            self.finished.emit()


class UpdateApplyWorker(QObject):
    finished = Signal(bool)

    def __init__(self, package, disguiseName=""):
        super().__init__()
        # 整包下载的 ZIP，或者增量更新已经拼好、核对过的目录。
        self.package = package
        # 反弹窗拦截开着时的目标产品名；更新换掉整目录会还原成诚实名，交给更新器在
        # 重启前顺带重套，省掉一次额外重启。空串表示不改。
        self.disguiseName = disguiseName

    def run(self):
        import os
        import shutil
        import sys
        import zipfile

        try:
            stagingDir = self.package
            if not stagingDir.is_dir():
                stagingDir = UPDATE_STAGING_DIR
                if stagingDir.exists():
                    shutil.rmtree(stagingDir)
                stagingDir.mkdir(parents=True)

                with zipfile.ZipFile(self.package) as zf:
                    zf.extractall(stagingDir)

                entries = list(stagingDir.iterdir())
                if len(entries) == 1 and entries[0].is_dir():
                    stagingDir = entries[0]

            updaterPath = APP_DIR / "updater.exe"
            if not updaterPath.is_file():
                logger.error("updater.exe not found at {}", updaterPath)
                self.finished.emit(False)
                return

            # 点「立即更新」时已确认过。还关不掉的交给更新器，它换不了程序目录时会说明被占用。
            remaining = terminateProcessesUnder(APP_DIR)
            if remaining:
                logger.warning(
                    "更新前未能关闭 {}",
                    ", ".join(str(survivor.executable) for survivor in remaining),
                )

            args = [
                str(updaterPath),
                str(os.getpid()),
                str(APP_DIR),
                str(Path(sys.executable).resolve()),
                str(stagingDir),
            ]
            if self.disguiseName:
                # 第 6 个参数：换完目录、重启前把产品名重套成反弹窗拦截的目标名。
                args.append(self.disguiseName)
            subprocess.Popen(
                args,
                creationflags=(
                    subprocess.DETACHED_PROCESS
                    | subprocess.CREATE_NEW_PROCESS_GROUP
                ),
            )
            # 更新器确实起来了才丢掉更新包；提前删会让任何一步失败都只能重新下载。
            # 留下来也不会堆积：下次启动的 clearUpdateDirectory() 会清掉整个更新目录。
            if self.package.is_file():
                self.package.unlink()
            self.finished.emit(True)
        except Exception:
            logger.exception("更新准备失败")
            self.finished.emit(False)


def _insideNestedEventLoop() -> bool:
    # 弹窗 exec() 之类的嵌套事件循环可能正停在页面的某个控件里，这时删掉页面，回退时就落进已删的控件。
    return QThread.currentThread().loopLevel() > 1


class LazyPage(QWidget):
    loaded = Signal()

    def __init__(self, objectName, parent=None):
        super().__init__(parent)
        self.setObjectName(objectName)
        self.page = None
        self.layout = QVBoxLayout(self)
        self.layout.setContentsMargins(0, 0, 0, 0)

    def _createPage(self):
        raise NotImplementedError

    def ensureLoaded(self):
        if self.page is None:
            self.page = self._createPage()
            self.layout.addWidget(self.page)
            self.loaded.emit()
        return self.page

    def isLoaded(self) -> bool:
        return self.page is not None

    def canUnload(self) -> bool:
        return not _insideNestedEventLoop()

    def unload(self) -> None:
        """Destroy the real page; it is built again the next time it is needed.

        Call after ``canUnload()``, and not from the page's own event handlers.
        """
        page = self.page
        if page is None:
            return
        self.page = None
        self._releasePage(page)
        releaseTouchGestures(page)
        self.layout.removeWidget(page)
        # 当场删，不等 deleteLater：紧接着回收的 Python 垃圾里才有它留下的对象。
        delete(page)

    def _releasePage(self, page):
        pass

    def showEvent(self, event):
        self.ensureLoaded()
        super().showEvent(event)


class LazyCreditsPage(LazyPage):
    def __init__(self, parent=None):
        super().__init__("CreditsPage", parent)

    def _createPage(self):
        from app.view.pages.credits_page import CreditsPage

        return CreditsPage(self)


class LazySettingPage(LazyPage):
    appStoreCacheCleared = Signal()
    installLocationChangeRequested = Signal(str)
    antiPopupBlockApplyRequested = Signal()

    def __init__(self, parent=None):
        super().__init__("SettingPage", parent)
        self._homeCards = []

    def _createPage(self):
        from app.view.pages.setting_page import SettingPage

        page = SettingPage(self)
        page.appStoreCacheCleared.connect(self.appStoreCacheCleared.emit)
        page.installLocationChangeRequested.connect(
            self.installLocationChangeRequested.emit
        )
        page.antiPopupBlockApplyRequested.connect(
            self.antiPopupBlockApplyRequested.emit
        )
        page.setHomeCards(self._homeCards)
        return page

    def setHomeCards(self, entries):
        self._homeCards = list(entries or [])
        if self.page is not None:
            self.page.setHomeCards(self._homeCards)

    @property
    def trayCardShortcutSwitches(self):
        return self.ensureLoaded().trayCardShortcutSwitches

    def searchSuggestions(self, text):
        return self.ensureLoaded().searchSuggestions(text)

    def navigateToSuggestion(self, suggestion):
        self.ensureLoaded().navigateToSuggestion(suggestion)

    def navigateToRoute(self, key, animated=True):
        self.ensureLoaded().navigateToRoute(key, animated=animated)

    def flushPendingSave(self):
        if self.page is not None:
            self.page.flushPendingSave()

    def _releasePage(self, page):
        page.flushPendingSave()

    @property
    def windowTitleCard(self):
        return self.ensureLoaded().windowTitleCard


class LazyAppStorePage(LazyPage):
    pinnedCardsChanged = Signal(object)
    pinnedCardFailed = Signal()

    def __init__(self, parent=None):
        super().__init__("AppStorePage", parent)
        self._searchText = ""
        # 页面卸下后 store 留着：它记着打开过的应用，再点仍在运行的应用才会唤起而不是再开一份。
        self._store = None

    def _createPage(self):
        from app.view.pages.app_store_page import ApplicationStore, AppStorePage

        if self._store is None:
            self._store = ApplicationStore()
        page = AppStorePage(self, store=self._store)
        page.pinnedCardsChanged.connect(self.pinnedCardsChanged)
        page.pinnedCardFailed.connect(self.pinnedCardFailed)
        if self._searchText:
            page.setSearchText(self._searchText)
        return page

    def clearCachedImages(self):
        if self.page is not None:
            self.page.clearCachedImages()

    def setSearchText(self, text):
        self._searchText = text
        if self.page is not None:
            self.page.setSearchText(text)

    def executePinnedCard(self, item):
        self.ensureLoaded().executePinnedCard(item)

    def hasActiveOperations(self):
        return self.page is not None and self.page.hasActiveOperations()

    def canUnload(self) -> bool:
        return (
            super().canUnload()
            and not self.hasActiveOperations()
            and not (self.page is not None and self.page.hasCatalogWork())
        )

    def _releasePage(self, page):
        page.shutdown()

    def shutdown(self):
        if self.page is not None:
            self.page.shutdown()
        if self._store is not None:
            self._store.shutdown()


class UpdateDialog(MessageBoxBase):
    def __init__(self, version, note, parent=None):
        from app.view.components.markdown_view import MarkdownView

        super().__init__(parent)
        self.titleLabel = SubtitleLabel(f"发现新版本: v{version}", self)
        self.markdownView = MarkdownView(self, transparentBackground=True)
        self.markdownView.setMarkdown(note)
        host = parent.window() if parent is not None else None
        hostWidth = host.width() if host is not None else 800
        hostHeight = host.height() if host is not None else 600
        contentWidth = max(460, min(900, int(hostWidth * 0.54)))
        contentHeight = max(260, min(620, int(hostHeight * 0.58)))
        self.markdownView.setFixedSize(contentWidth, contentHeight)
        self.viewLayout.addWidget(self.titleLabel)
        self.viewLayout.addSpacing(12)
        self.viewLayout.addWidget(self.markdownView)
        self.yesButton.setText("下载更新")
        self.cancelButton.setText("暂不更新")
        self.widget.setMinimumWidth(contentWidth + 40)


class InstallerLaunchDialog(MessageBoxBase):
    def __init__(self, parent=None):
        super().__init__(parent)
        self.progressRing = IndeterminateProgressRing(self.widget)
        self.progressRing.setFixedSize(64, 64)
        self.buttonGroup.hide()
        self.viewLayout.addWidget(self.progressRing, 0, Qt.AlignmentFlag.AlignCenter)
        self.widget.setFixedSize(120, 120)
        self.setModal(True)

    def reject(self):
        pass

    def finish(self):
        super().accept()


class MainWindow(MSFluentWindow):
    RESIZE_BORDER_PIXELS_AT_300_PERCENT = 35
    RESIZE_BORDER_REFERENCE_DPR = 3

    def __init__(self, isSilent: bool = False):
        self.searchEdit = None
        self._geometryApplied = False
        self._screenChangeConnected = False
        super().__init__(parent=None)
        # Background Effect 接管组件库自带的 Win11 云母，否则显示和换主题时它会把云母盖回来。
        self.setMicaEffectEnabled(False)
        self._updateResizeBorderWidth()
        self._connectScreenChanged()
        self.splashScreen = None
        # 正式版和 WinUI Preview 都有新版本时各一张，用户自己选更新哪个。
        self._updateInfoBars = []
        self._updateCheckInfoBar = None
        self._pendingUpdates = []
        self._updateToast = None
        self._downloadedUpdate = None
        self._downloadWorker = None
        self._pendingDownloadProgress = None
        self._downloadVersion = ""
        # 查到的 WinUI Preview：(版本, 更新包地址, SHA-256)；正式版的地址固定，不用记。
        self._previewPackage = None
        self._releaseList = None
        self._quitAfterDownload = False
        self._updateApplyWorker = None
        self._updateApplyDialog = None
        self._navigationTarget = None
        self._pendingNavigation = None
        self._updateJob = None
        self._resourcesShutdown = False
        self._quitRequested = False
        self._quitTaskIds = set()
        self.machineRegistrationWorker = None
        self._registrationAttempts = 0
        self._registrationRetryTimer = QTimer(self)
        self._registrationRetryTimer.setSingleShot(True)
        self._registrationRetryTimer.timeout.connect(self._startMachineRegistration)
        self._pinnedIconJobs = {}
        # 记下本次是不是开机静默启动：自动轮换要重启时据此让重启回来仍静默。
        self._isSilent = isSilent

        # MSFluentWindow 固定使用弹出式页面栈，快照过渡可避免目标页在动画前闪现。
        oldView = self.stackedWidget.view
        self.stackedWidget.view = DrillInTransitionStackedWidget(self.stackedWidget)
        self.stackedWidget.hBoxLayout.replaceWidget(oldView, self.stackedWidget.view)
        self.stackedWidget.view.currentChanged.connect(self.stackedWidget.currentChanged)
        oldView.hide()
        oldView.deleteLater()

        setThemeColor(currentThemeColor())
        self._toggleTheme(cfg.customThemeMode.value)
        cfg.customThemeMode.valueChanged.connect(self._toggleTheme)
        self._applyBackgroundEffect()
        cfg.backgroundEffect.valueChanged.connect(self._applyBackgroundEffect)
        qconfig.themeChangedFinished.connect(self._applyBackgroundEffect)
        cfg.windowTitle.valueChanged.connect(self._updateWindowTitle)
        cfg.applicationIconSource.valueChanged.connect(self._updateApplicationIcon)
        cfg.applicationIconPath.valueChanged.connect(self._updateApplicationIcon)
        homeCardTasks = normalizeHomeCardTasks(cfg.homeCardTasks.value)
        if homeCardTasks != cfg.homeCardTasks.value:
            cfg.set(cfg.homeCardTasks, homeCardTasks)

        self.initWindow()
        trackFrameRate(self)
        if not isSilent:
            self.initSplashScreen()
            QApplication.processEvents()

        self.initNavigation()
        self._startMachineRegistration()
        self.tray = SystemTrayIcon(self, self.homePage.homeCardEntries())
        self.tray.showRequested.connect(self._showMainWindow)
        self.tray.homeCardTriggered.connect(self._executeHomeCard)
        self.tray.quitRequested.connect(self.requestQuit)
        self.tray.show()
        self.memoryRelease = MemoryRelease(self, self._unloadIdlePages, isSilent)
        self.settingPage.loaded.connect(self.memoryRelease.onPageLoaded)
        self.appStorePage.loaded.connect(self.memoryRelease.onPageLoaded)

        signalBus.catchException.connect(self._onExceptionCaught)
        if cfg.eagerPageLoading.value:
            self._loadAllPages()
        cfg.eagerPageLoading.valueChanged.connect(self._onEagerPageLoadingChanged)
        if self.splashScreen:
            splashScreen = self.splashScreen
            self.splashScreen = None
            splashScreen.finish()

        updateFailure = takeUpdateFailure(APP_DIR)
        if updateFailure:
            InfoBar.warning(
                "更新未完成",
                f"{updateFailure}。当前仍是原版本，可稍后重试更新。",
                duration=8000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )

        from app.config.paths import _PORTABLE_FALLBACK_FAILED

        if _PORTABLE_FALLBACK_FAILED:
            InfoBar.warning(
                "配置存储模式",
                "由于当前目录权限限制，无法使用便携版模式，已自动切换为安装版。"
                "可在设置中手动切换。",
                duration=8000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )

        self._checkAntiPopupBlockAtStartup()
        # 放进事件循环里做，这样换名要退出重启时走得干净。
        QTimer.singleShot(0, self, self._finishStartup)

        if cfg.checkUpdateAtStartUp.value:
            self.checkForUpdates(manual=False)

        broadcast = cfg.lastBroadcast.value
        if isinstance(broadcast, dict) and broadcast.get("active") is True:
            if (
                cfg.restoreBroadcastAtStartup.value
                and isinstance(broadcast.get("title"), str)
                and isinstance(broadcast.get("content"), str)
                and isinstance(broadcast.get("isMarkdown"), bool)
            ):
                self._getBroadcastEditPage().restoreLastBroadcast()
            else:
                cfg.set(cfg.lastBroadcast, {**broadcast, "active": False})
        self._cleanupPastedImages()

        if isSilent:
            self.processGuard.holdLaunches(STARTUP_HOLD_SECONDS)
        self.processGuard.start()

    def _finishStartup(self):
        # 先看要不要换名重启：重启回来会再派发一次启动事件，这里先派发就做了两遍。
        self._maybeAutoRotateDisguise()
        if self._resourcesShutdown:
            return
        self._runApplicationHomeCardTasks(APPLICATION_STARTUP_EVENT)
        if self._isSilent:
            self._runApplicationHomeCardTasks(SILENT_STARTUP_EVENT)

    def _cleanupPastedImages(self):
        # 正文不作为草稿保存，下次启动时还用得着的 Pasted Image 只有 Projection Snapshot 里的。
        broadcast = cfg.lastBroadcast.value
        content = broadcast.get("content") if isinstance(broadcast, dict) else None
        threading.Thread(
            target=cleanupPastedImages,
            args=(content if isinstance(content, str) else "", time.time()),
            daemon=True,
            name="pasted-image-cleanup",
        ).start()

    def _updateResizeBorderWidth(self, screen=None):
        # 不用 self.screen()：它返回的 QScreen 会被 PySide 挂成本窗口的子对象，见 app/platform/screens.py。
        ratio = screen.devicePixelRatio() if screen is not None else self.devicePixelRatioF()
        self.BORDER_WIDTH = round(
            self.RESIZE_BORDER_PIXELS_AT_300_PERCENT
            * ratio
            / self.RESIZE_BORDER_REFERENCE_DPR
        )

    def updateFrameless(self):
        if isWin10():
            # 照 Ghost：Win10 上按 AcrylicWindow 的方式去框，亚克力和 Aero 才铺得满窗口。
            AcrylicWindow.updateFrameless(self)
        else:
            super().updateFrameless()

    def _normalBackgroundColor(self):
        if sys.platform == "win32" and cfg.backgroundEffect.value != "None":
            return QColor(0, 0, 0, 0)
        return super()._normalBackgroundColor()

    def _applyBackgroundEffect(self, *_args, removeFirst=True):
        if sys.platform == "win32":
            applyBackgroundEffect(
                self, cfg.backgroundEffect.value, isDarkTheme(), removeFirst
            )
            self.setBackgroundColor(self._normalBackgroundColor())
        # 页面底色跟着主题和窗口材质变，不透明滚动的内容要照着重新铺底。
        refreshOpaqueScrolling()

    def _onWindowMoveStarted(self):
        if suspendsAcrylicDuringMove(cfg.backgroundEffect.value):
            suspendAcrylic(self)

    def _onWindowMoveFinished(self):
        if suspendsAcrylicDuringMove(cfg.backgroundEffect.value):
            applyBackgroundEffect(self, "Acrylic", isDarkTheme(), removeFirst=False)

    def nativeEvent(self, eventType, message):
        handled, result = super().nativeEvent(eventType, message)
        if sys.platform != "win32":
            return handled, result
        msg = MSG.from_address(int(message))
        if msg.message == win32con.WM_ENTERSIZEMOVE:
            self._onWindowMoveStarted()
        elif msg.message == win32con.WM_EXITSIZEMOVE:
            self._onWindowMoveFinished()
        if not handled:
            return handled, result
        # HTLEFT…HTBOTTOMRIGHT 是连续的八个缩放命中码；Win11 最大化按钮的 HTMAXBUTTON 不在其中，贴靠布局照旧。
        if (
            msg.message == win32con.WM_NCHITTEST
            and win32con.HTLEFT <= result <= win32con.HTBOTTOMRIGHT
            and self._isOnTitleBarButton(msg)
        ):
            return True, win32con.HTCLIENT
        return handled, result

    def _isOnTitleBarButton(self, msg) -> bool:
        # 组件库按光标位置判断命中带，但触控按下时光标可能还停在别处；这里用消息里的坐标。
        x = (msg.lParam & 0xFFFF) - (0x10000 if msg.lParam & 0x8000 else 0)
        y = ((msg.lParam >> 16) & 0xFFFF) - (0x10000 if msg.lParam & 0x80000000 else 0)
        x, y = win32gui.ScreenToClient(msg.hWnd, (x, y))
        scale = self.devicePixelRatioF()
        position = QPoint(int(x // scale), int(y // scale))
        return any(
            button.isVisibleTo(self)
            and QRect(button.mapTo(self, QPoint(0, 0)), button.size()).contains(position)
            for button in (self.titleBar.minBtn, self.titleBar.maxBtn, self.titleBar.closeBtn)
        )

    def _connectScreenChanged(self):
        windowHandle = self.windowHandle()
        if self._screenChangeConnected or windowHandle is None:
            return
        windowHandle.screenChanged.connect(self._updateResizeBorderWidth)
        self._screenChangeConnected = True

    def _startMachineRegistration(self):
        # 已有 Machine Code 也每次启动报到一次，服务端据此记下 Last Seen 和 IP Location。
        self.machineRegistrationWorker = MachineRegistrationWorker()
        self.machineRegistrationWorker.finished.connect(self._onMachineRegistered)
        threading.Thread(
            target=self.machineRegistrationWorker.run,
            daemon=True,
        ).start()

    def _onMachineRegistered(self, machineCode):
        worker = self.machineRegistrationWorker
        self.machineRegistrationWorker = None
        if worker is not None:
            worker.deleteLater()
        if self._resourcesShutdown:
            return
        if machineCode:
            cfg.set(cfg.aiMarkdownMachineCode, machineCode)
            return
        delays = MACHINE_REGISTRATION_RETRY_SECONDS
        delay = delays[min(self._registrationAttempts, len(delays) - 1)]
        self._registrationAttempts += 1
        logger.info("向服务器报到失败，{} 秒后重试", delay)
        self._registrationRetryTimer.start(delay * 1000)

    def initWindow(self):
        QTimer.singleShot(0, self, self._deferredCleanupEdgeSpeech)
        self._updateWindowTitle(cfg.windowTitle.value)
        self._updateApplicationIcon()
        self.setMinimumSize(700, 400)

        self.player = None
        self.audioOutput = None
        self.tts = None
        self.currentPlayRepeats = 0
        self._edgeTtsRequestId = 0
        self._edgeTtsJobs = {}
        self._edgeTtsTempPath = ""
        self._audioTaskQueue = deque()
        self._audioTaskActive = False
        self._activeAudioKind = ""
        self._homeCardTaskWorkers = {}

        signalBus.testAudio.connect(self._playAudioTask)

        self._triggeredScheduleKeys = {}
        self._lastScheduleChecks = {}
        # 每次检查后改约到下一个整秒：偏移带小数时，Bell Time 的整秒和 Calibrated Time 的不在同一刻。
        self.scheduleTimer = QTimer(self)
        self.scheduleTimer.setSingleShot(True)
        self.scheduleTimer.setTimerType(Qt.TimerType.PreciseTimer)
        self.scheduleTimer.timeout.connect(self._checkSchedule)
        self.scheduleTimer.start(self._nextScheduleDelay(clock.calibratedNow()))
        self.timeSync = TimeSync(self)
        self.timeSync.start()
        self.processGuard = ProcessGuard(self)
        self.processGuard.stopped.connect(self._onProcessGuardStopped)
        self._syncProcessGuard()
        cfg.homeCardTasks.valueChanged.connect(self._syncProcessGuard)
        cfg.homeCardTasksEnabled.valueChanged.connect(self._syncProcessGuard)
        # Qt 收到 WM_QUERYENDSESSION 时发出它：关机或注销时先退出的程序不能再被拉回来拖住关机。
        QApplication.instance().commitDataRequest.connect(self._onSessionEnding)
        self._downloadProgressTimer = QTimer(self)
        self._downloadProgressTimer.setInterval(100)
        self._downloadProgressTimer.timeout.connect(self._flushDownloadProgress)

    def _deferredCleanupEdgeSpeech(self):
        from app.common.edge_tts import cleanupEdgeSpeechFiles

        cleanupEdgeSpeechFiles()

    def _ensureAudioBackend(self):
        if self.player is not None:
            return
        from PySide6.QtMultimedia import QAudioOutput, QMediaPlayer
        from PySide6.QtTextToSpeech import QTextToSpeech

        self.player = QMediaPlayer(self)
        self.audioOutput = QAudioOutput(self)
        self.player.setAudioOutput(self.audioOutput)
        self.player.mediaStatusChanged.connect(self._onMediaStatusChanged)
        self.player.errorOccurred.connect(self._onMediaError)
        self.tts = QTextToSpeech(self)
        self.tts.stateChanged.connect(self._onTtsStateChanged)

    def _updateWindowTitle(self, title):
        self.setWindowTitle(title.strip() or APP_NAME)

    def _updateApplicationIcon(self, _value=None):
        icon = applicationIcon()
        QApplication.instance().setWindowIcon(icon)
        self.setWindowIcon(icon)

    def initSplashScreen(self):
        self.splashScreen = CustomSplashScreen(
            self.windowIcon(),
            self,
            enableShadow=False,
        )
        self.splashScreen.raise_()
        self.show()

    def _setBroadcastVolume(self, volume):
        volume /= 100
        if self.audioOutput is not None:
            self.audioOutput.setVolume(volume)
        if self.tts is not None:
            self.tts.setVolume(volume)

    def _playAudioTask(self, taskData):
        if (
            self._resourcesShutdown
            or not isinstance(taskData, dict)
            or not isinstance(taskData.get("type"), str)
        ):
            return
        self._audioTaskQueue.append(dict(taskData))
        self._playNextAudioTask()

    def _playNextAudioTask(self):
        if self._resourcesShutdown or self._audioTaskActive:
            return
        if not self._audioTaskQueue:
            return
        task = self._audioTaskQueue.popleft()
        self._audioTaskActive = True
        if not self._startAudioTask(task):
            self._finishAudioTask()

    def _finishAudioTask(self):
        if not self._audioTaskActive:
            return
        self._audioTaskActive = False
        self._activeAudioKind = ""
        if not self._resourcesShutdown:
            QTimer.singleShot(0, self, self._playNextAudioTask)

    def _startAudioTask(self, taskData):
        if self._resourcesShutdown:
            return False

        self._ensureAudioBackend()
        volume = taskData.get("volume", 100)
        self._setBroadcastVolume(volume)
        t = taskData["type"]
        repeatCount = taskData.get("repeat", 1)

        if t == "Edge TTS（需要联网）":
            from app.common.edge_tts import DEFAULT_EDGE_VOICE

            content = taskData.get("content", "").strip()
            if content:
                self._startEdgeTts(
                    content,
                    taskData.get("voice", DEFAULT_EDGE_VOICE),
                    repeatCount,
                    volume,
                )
                self._activeAudioKind = "edge"
                return True
            return False

        self._invalidatePendingEdgeTts()
        self._cleanupEdgeTtsFile()

        if t == "系统TTS":
            content = taskData.get("content", "")
            if content:
                fullText = "。".join([content] * repeatCount)
                self._activeAudioKind = "tts"
                self.tts.say(fullText)
                return True
            return False

        presetFiles = {
            "预设: 12:30报时": "1230.mp3",
            "预设: 18:25报时": "1825.mp3",
            "预设: 上课铃": "class.mp3",
        }
        path = (
            str(ASSET_DIR / presetFiles[t])
            if t in presetFiles
            else taskData.get("file", "")
        )

        if path and Path(path).exists():
            self._activeAudioKind = "media"
            self.currentPlayRepeats = repeatCount - 1
            self.player.setSource(QUrl.fromLocalFile(path))
            self.player.play()
            return True
        return False

    def _startEdgeTts(self, content, voice, repeatCount, volume):
        from app.common.edge_tts import EdgeSpeechWorker

        self._edgeTtsRequestId += 1
        requestId = self._edgeTtsRequestId
        worker = EdgeSpeechWorker(requestId, content, voice)
        thread = threading.Thread(target=worker.run, daemon=True)
        self._edgeTtsJobs[requestId] = (
            worker,
            thread,
            repeatCount,
            volume,
        )
        worker.finished.connect(self._onEdgeTtsReady)
        thread.start()

    def _onEdgeTtsReady(self, requestId, path, error):
        job = self._edgeTtsJobs.pop(requestId, None)
        if job:
            job[0].deleteLater()
        if requestId != self._edgeTtsRequestId:
            if path:
                self._removeTempFile(path)
            return

        if error or not path or not job:
            if path:
                self._removeTempFile(path)
            InfoBar.error(
                title="Edge TTS 播报失败",
                content="请检查网络连接后重试。",
                duration=5000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            self._finishAudioTask()
            return

        _, _, repeatCount, volume = job
        self._setBroadcastVolume(volume)
        self._cleanupEdgeTtsFile()
        self._edgeTtsTempPath = path
        self._activeAudioKind = "media"
        self.currentPlayRepeats = repeatCount - 1
        self.player.setSource(QUrl.fromLocalFile(path))
        self.player.play()

    def _invalidatePendingEdgeTts(self):
        self._edgeTtsRequestId += 1

    def _cancelPendingEdgeTts(self):
        self._invalidatePendingEdgeTts()
        for worker, *_ in self._edgeTtsJobs.values():
            worker.cancel()

    def _cleanupEdgeTtsFile(self):
        if not self._edgeTtsTempPath:
            return

        path = self._edgeTtsTempPath
        self._edgeTtsTempPath = ""
        if self.player is not None and self.player.source().toLocalFile() == path:
            self.player.setSource(QUrl())
        try:
            Path(path).unlink(missing_ok=True)
        except OSError:
            QTimer.singleShot(1000, self, lambda: self._removeTempFile(path))

    @staticmethod
    def _removeTempFile(path):
        try:
            Path(path).unlink(missing_ok=True)
        except OSError:
            pass

    def _onMediaStatusChanged(self, status):
        from PySide6.QtMultimedia import QMediaPlayer

        if (
            status == QMediaPlayer.MediaStatus.EndOfMedia
            and self.currentPlayRepeats > 0
        ):
            self.currentPlayRepeats -= 1
            self.player.setPosition(0)
            self.player.play()
        elif status == QMediaPlayer.MediaStatus.EndOfMedia:
            QTimer.singleShot(0, self, self._cleanupEdgeTtsFile)
            self._finishAudioTask()
        elif (
            status == QMediaPlayer.MediaStatus.InvalidMedia
            and self._activeAudioKind == "media"
        ):
            self._finishAudioTask()

    def _onMediaError(self, _error, _message=""):
        if self._activeAudioKind != "media":
            return
        self._cleanupEdgeTtsFile()
        self._finishAudioTask()

    def _onTtsStateChanged(self, state):
        from PySide6.QtTextToSpeech import QTextToSpeech

        if (
            self._activeAudioKind == "tts"
            and state
            in (QTextToSpeech.State.Ready, QTextToSpeech.State.Error)
        ):
            self._finishAudioTask()

    def _checkSchedule(self):
        if self._resourcesShutdown:
            return
        self._checkScheduleAt(clock.calibratedNow())
        self.scheduleTimer.start(self._nextScheduleDelay(clock.calibratedNow()))

    def _nextScheduleDelay(self, calibrated):
        return clock.millisecondsToNextSecond(
            *(clock.scheduledTaskTime(kind, calibrated) for kind in TIME_OFFSET_KINDS)
        )

    def _checkScheduleAt(self, calibrated):
        for kind, enabledItem, tasksItem, catchUpLimit, callback in (
            (
                "broadcast",
                cfg.broadcastTasksEnabled,
                cfg.broadcastTasks,
                SCHEDULE_CATCH_UP_LIMIT,
                self._playAudioTask,
            ),
            (
                "home-card",
                cfg.homeCardTasksEnabled,
                cfg.homeCardTasks,
                SCHEDULE_CATCH_UP_LIMIT,
                self._handleHomeCardTask,
            ),
            (
                "shutdown",
                cfg.shutdownTasksEnabled,
                cfg.shutdownTasks,
                SHUTDOWN_CATCH_UP_LIMIT,
                self._handleShutdownTask,
            ),
        ):
            now = clock.scheduledTaskTime(kind, calibrated)
            previous = self._lastScheduleChecks.get(kind)
            self._lastScheduleChecks[kind] = now
            if previous is None or now <= previous:
                previous = now - timedelta(seconds=1)
            elif now - previous > SCHEDULE_CATCH_UP_LIMIT:
                # A modal dialog or a slow disk operation can block the GUI for
                # longer than one timer tick. Catch up that bounded interval, but
                # do not replay an entire multi-day sleep after resume.
                previous = now - timedelta(seconds=1)
            if enabledItem.value:
                self._runDueScheduledTasks(
                    kind,
                    tasksItem.value,
                    max(previous, now - catchUpLimit),
                    now,
                    callback,
                )
            self._forgetTriggeredSchedules(kind, now)
        self._runDueIntervalTasks(calibrated)

    def _runDueIntervalTasks(self, calibrated):
        for task in dueIntervalTasks(
            cfg.homeCardTasks.value,
            cfg.homeCardTasksEnabled.value,
            clock.scheduledTaskTime("home-card", calibrated),
        ):
            self._handleHomeCardTask(task)

    def _runDueScheduledTasks(
        self,
        kind,
        tasks,
        previous,
        now,
        callback,
    ):
        if not isinstance(tasks, (list, tuple)):
            return
        taskIdentities = {}
        day = previous.date()
        while day <= now.date():
            for task in tasks:
                if not isinstance(task, dict):
                    continue
                if kind == "home-card" and task.get(
                    "trigger", SCHEDULED_HOME_CARD_TRIGGER
                ) != SCHEDULED_HOME_CARD_TRIGGER:
                    continue
                weeks = task.get("weeks", [])
                if not isinstance(weeks, (list, tuple, set)):
                    continue
                if not task.get("enabled", False) or day.weekday() not in weeks:
                    continue
                try:
                    scheduledTime = datetime.strptime(
                        str(task.get("time", "")), "%H:%M:%S"
                    ).time()
                except ValueError:
                    continue
                scheduled = datetime.combine(day, scheduledTime, now.tzinfo)
                if not previous < scheduled <= now:
                    continue
                identity = self._scheduleTaskIdentity(task, taskIdentities)
                key = (kind, scheduled.isoformat(), identity)
                if key in self._triggeredScheduleKeys:
                    continue
                self._triggeredScheduleKeys[key] = scheduled
                callback(task)
            day += timedelta(days=1)

    def _forgetTriggeredSchedules(self, kind, now):
        expired = now - TRIGGERED_SCHEDULE_MEMORY
        for key, scheduled in list(self._triggeredScheduleKeys.items()):
            if key[0] == kind and scheduled < expired:
                del self._triggeredScheduleKeys[key]

    @staticmethod
    def _scheduleTaskIdentity(task, identities):
        configuredId = task.get("id")
        if isinstance(configuredId, str) and configuredId:
            return configuredId
        try:
            identity = json.dumps(
                task,
                ensure_ascii=False,
                sort_keys=True,
                separators=(",", ":"),
            )
        except (TypeError, ValueError):
            identity = repr(task)
        occurrence = identities.get(identity, 0)
        identities[identity] = occurrence + 1
        return (identity, occurrence)

    def _handleShutdownTask(self, task):
        if self._resourcesShutdown or not cfg.shutdownTasksEnabled.value:
            return

        if not task.get("notify", True):
            self._shutdownNow()
            return

        from app.view.pages.shutdown_page import (
            SHUTDOWN_RESULT,
            WAIT_RESULT,
            showShutdownPrompt,
        )

        result = showShutdownPrompt(task)
        if result == SHUTDOWN_RESULT:
            self._shutdownNow()
        elif result == WAIT_RESULT:
            QTimer.singleShot(
                60_000,
                self,
                lambda: self._handleShutdownTask(task),
            )

    def _shutdownNow(self):
        self.processGuard.shutdown()
        QProcess.startDetached("shutdown.exe", ["/s", "/t", "0"])

    def _onSessionEnding(self, _sessionManager):
        self.processGuard.shutdown()

    def _handleHomeCardTask(self, rawTask):
        tasks = normalizeHomeCardTasks([rawTask])
        if self._resourcesShutdown or not tasks:
            return
        task = tasks[0]
        if task["mode"] == EXISTING_HOME_CARD_TASK:
            if task["targetKey"] == HOME_CARD_TASK_KEY:
                self._showHomeCardTaskError(
                    task,
                    "不能把自动任务自身设为目标卡片。",
                )
                return
            if task["operation"] == CLOSE_HOME_CARD_ACTION:
                self._closeHomeCard(task["targetKey"])
                return
            if not self._executeHomeCard(task["targetKey"], interactive=False):
                self._showHomeCardTaskError(
                    task,
                    "目标主页卡片不存在，或同一自定义卡片仍在运行。",
                )
            return

        taskId = task["id"]
        if task["mode"] == WALLPAPER_HOME_CARD_TASK:
            if taskId in self._homeCardTaskWorkers:
                logger.warning("自动任务仍在运行，跳过本次触发: {}", task["name"])
                return
            worker = WallpaperWorker(task, homeCardTaskState(taskId))
            worker.applied.connect(self._onWallpaperApplied)
            self._startHomeCardTaskWorker(taskId, worker)
            return

        if not task["actions"]:
            self._showHomeCardTaskError(task, "自定义任务没有可执行动作。")
            return
        if taskId in self._homeCardTaskWorkers:
            logger.warning("自动任务仍在运行，跳过本次触发: {}", task["name"])
            return
        self._startHomeCardTaskWorker(
            taskId,
            ActionSequenceWorker(taskId, self._getHomeCardTaskActions),
        )

    def _startHomeCardTaskWorker(self, taskId, worker):
        worker.finished.connect(self._onHomeCardTaskFinished)
        if self._quitRequested:
            self._quitTaskIds.add(taskId)
            worker.finished.connect(self._onQuitHomeCardTaskFinished)
        self._homeCardTaskWorkers[taskId] = worker
        worker.start()

    def _onWallpaperApplied(self, taskId, path):
        # 换上的这张成为 Current Wallpaper；删掉旧的当前那张时记下的接替者用完了。
        updateHomeCardTaskState(taskId, wallpaper=path, wallpaperNext=None)

    def _runApplicationHomeCardTasks(self, event):
        if not cfg.homeCardTasksEnabled.value:
            return
        for task in normalizeHomeCardTasks(cfg.homeCardTasks.value):
            if (
                task["enabled"]
                and task["trigger"] == APPLICATION_HOME_CARD_TRIGGER
                and task["event"] == event
            ):
                self._handleHomeCardTask(task)

    def _syncProcessGuard(self, *args):
        self.processGuard.setRules(
            cfg.homeCardTasks.value, cfg.homeCardTasksEnabled.value
        )
        self._showProcessGuardStops()

    def _onProcessGuardStopped(self, taskId, reason):
        self._showProcessGuardStops()
        if self._resourcesShutdown:
            return
        task = next(
            (
                item
                for item in normalizeHomeCardTasks(cfg.homeCardTasks.value)
                if item["id"] == taskId
            ),
            {"name": "进程守护"},
        )
        self._showHomeCardTaskError(task, stopMessage(reason))

    def _showProcessGuardStops(self):
        page = getattr(self, "homeCardTaskPage", None)
        if page is not None:
            page.setGuardStops(self.processGuard.stoppedReasons())

    def _closeHomeCard(self, key):
        if key == "全屏投送":
            page = self.broadcastEditPage
            if page is None:
                return
            window = page.broadcastWin
            if window.isVisible() or window.miniWindow.isVisible():
                window.close()
            return
        if key == "考试倒计时":
            page = self.countdownPage
            if page is not None and page.countdownWin.isVisible():
                page.countdownWin.close()
            return
        if key == "全屏时钟":
            window = self.fullscreenClockWindow
            if window is not None and window.isVisible():
                window.close()
            return
        pages = {
            "定时播报": self.schedulePage,
            "定时关机": self.shutdownPage,
        }
        page = pages.get(key)
        if page is not None and self.stackedWidget.currentWidget() is page:
            self._navToHome()

    def _getHomeCardTaskActions(self, taskId):
        for task in normalizeHomeCardTasks(cfg.homeCardTasks.value):
            if task["id"] == taskId and task["mode"] == CUSTOM_HOME_CARD_TASK:
                return task["actions"]
        return None

    def _onHomeCardTaskFinished(self, taskId, errors):
        worker = self._homeCardTaskWorkers.pop(taskId, None)
        if errors and not self._resourcesShutdown:
            task = next(
                (
                    item
                    for item in normalizeHomeCardTasks(cfg.homeCardTasks.value)
                    if item["id"] == taskId
                ),
                {"name": "自动任务"},
            )
            self._showHomeCardTaskError(task, "；".join(errors))
        if worker is not None:
            # 工作线程可能还在通知下一个槽（_onQuitHomeCardTaskFinished）；这时删掉它，那一个就收不到，退不出去。
            worker.wait()
            worker.deleteLater()

    def _executeHomeCard(self, key, interactive=True):
        entry = self.homePage.homeCardEntry(key)
        if entry is None:
            return False
        if entry["source"] == "default":
            self._showMainWindow()
        if entry["source"] == "custom" and not interactive:
            return self.homePage.runCustomCard(key, confirmDuplicate=False)
        return self.homePage.activateHomeCard(key)

    def _showHomeCardTaskError(self, task, message):
        self._showMainWindow()
        InfoBar.error(
            "自动任务执行失败",
            f"{task.get('name') or '未命名任务'}：{message}",
            duration=5000,
            position=InfoBarPosition.BOTTOM_RIGHT,
            parent=self,
        )

    def initNavigation(self):
        self.homePage = HomePage(self)
        self.appStorePage = LazyAppStorePage(self)
        self.creditsPage = LazyCreditsPage(self)
        self.settingPage = LazySettingPage(self)
        self.broadcastEditPage = None
        self.countdownPage = None
        self.fullscreenClockWindow = None
        self.schedulePage = None
        self.homeCardTaskPage = None
        self.shutdownPage = None
        self.searchEdit = SearchLineEdit(self.titleBar)
        self.searchEdit.setClearButtonEnabled(True)
        self.searchEdit.setPlaceholderText("搜索设置")
        self.searchEdit.hide()
        self.searchEdit.raise_()
        self.settingSuggestionMenu = SettingSuggestionMenu(self.searchEdit)
        self.settingSuggestionMenu.suggestionActivated.connect(
            self._onSettingSuggestionActivated
        )
        self.searchEdit.textChanged.connect(self._onSearchTextChanged)
        self.stackedWidget.currentChanged.connect(self._updateSearchEdit)
        self.stackedWidget.currentChanged.connect(self._onNavigationCompleted)
        self.addSubInterface(self.homePage, FIF.HOME, "主页")
        self.addSubInterface(self.appStorePage, FIF.APPLICATION, "应用下载")
        self._creditsNavigationItem = self.addSubInterface(
            self.creditsPage,
            FIF.HEART,
            "特别鸣谢",
            position=NavigationItemPosition.BOTTOM,
        )
        self._setCreditsPageVisible(cfg.showCreditsPage.value)
        self.addSubInterface(
            self.settingPage,
            FIF.SETTING,
            "设置",
            position=NavigationItemPosition.BOTTOM,
        )

        if "全屏投送" in self.homePage.allCards:
            self.homePage.allCards["全屏投送"].clicked.connect(self._navToBroadcast)
        if "考试倒计时" in self.homePage.allCards:
            self.homePage.allCards["考试倒计时"].clicked.connect(self._navToCountdown)
        if "全屏时钟" in self.homePage.allCards:
            self.homePage.allCards["全屏时钟"].clicked.connect(
                self._showFullscreenClock
            )
        if "定时播报" in self.homePage.allCards:
            self.homePage.allCards["定时播报"].clicked.connect(self._navToSchedule)
        if HOME_CARD_TASK_KEY in self.homePage.allCards:
            self.homePage.allCards[HOME_CARD_TASK_KEY].clicked.connect(
                self._navToHomeCardTasks
            )
        if "定时关机" in self.homePage.allCards:
            self.homePage.allCards["定时关机"].clicked.connect(self._navToShutdown)

        self.appStorePage.pinnedCardsChanged.connect(self._setPinnedHomeCards)
        # 应用卡片在后台启动，失败时才弹出主窗口，让用户看到提示。
        self.appStorePage.pinnedCardFailed.connect(self._showMainWindow)
        self.settingPage.appStoreCacheCleared.connect(
            self._onAppStoreCacheCleared
        )
        self.applicationRelocation = ApplicationRelocation(
            self, self.appStorePage.hasActiveOperations
        )
        self.settingPage.installLocationChangeRequested.connect(
            self.applicationRelocation.request
        )
        self.settingPage.antiPopupBlockApplyRequested.connect(
            self._applyAntiPopupBlock
        )
        self.applicationRelocation.recoverAtStartup()
        cfg.showCreditsPage.valueChanged.connect(self._setCreditsPageVisible)
        self.homePage.applicationCardClicked.connect(self._onPinnedHomeCardClicked)
        self.homePage.applicationCardRemoved.connect(self._onPinnedHomeCardRemoved)
        self._setPinnedHomeCards(cfg.pinnedHomeCards.value)
        self._refillPinnedIcons()
        self.homePage.homeCardsChanged.connect(self._onHomeCardsChanged)
        self._onHomeCardsChanged(self.homePage.homeCardEntries())
        self._updateSearchEdit()

    def _loadAllPages(self):
        """「停用页面懒加载」（开发人员选项）：把懒加载的页面和任务编辑页一次建好。"""
        for page in (self.appStorePage, self.creditsPage, self.settingPage):
            page.ensureLoaded()
        self._getBroadcastEditPage()
        self._getCountdownPage()
        self._getSchedulePage()
        self._getShutdownPage()
        self._getHomeCardTaskPage()

    def _unloadIdlePages(self):
        """主窗口藏久了，卸下设置页和应用市场；还有一页这次卸不掉时返回假。"""
        for page in (self.settingPage, self.appStorePage):
            if not page.isLoaded() or not page.canUnload():
                continue
            if self.stackedWidget.currentWidget() is page:
                self._showHomeAtOnce()
            page.unload()
        return not (self.settingPage.isLoaded() or self.appStorePage.isLoaded())

    def _showHomeAtOnce(self):
        view = self.stackedWidget.view
        view.setAnimationEnabled(False)
        try:
            self._navToHome()
        finally:
            view.setAnimationEnabled(True)

    def _onEagerPageLoadingChanged(self, enabled):
        # 打开时当场全部建好；建好的页面没法再变回懒加载，关掉要下次启动才生效。
        if enabled and not self._resourcesShutdown:
            self._loadAllPages()

    def _setCreditsPageVisible(self, visible):
        self._creditsNavigationItem.setVisible(bool(visible))
        if not visible and self.stackedWidget.currentWidget() is self.creditsPage:
            self._navToHome()

    def _onHomeCardsChanged(self, entries):
        selected = cfg.trayHomeCardKeys.value
        selectedKeys = {
            key for key in selected if isinstance(key, str)
        } if isinstance(selected, list) else set()
        normalized = [
            entry["key"]
            for entry in entries
            if entry["key"] in selectedKeys
        ]
        if normalized != cfg.trayHomeCardKeys.value:
            cfg.set(cfg.trayHomeCardKeys, normalized)
        self.settingPage.setHomeCards(entries)
        if self.homeCardTaskPage is not None:
            self.homeCardTaskPage.setHomeCards(entries)
        tray = getattr(self, "tray", None)
        if tray is not None:
            tray.setHomeCards(entries)

    def _showMainWindow(self):
        raiseWindow(self)

    def _setPinnedHomeCards(self, cards):
        normalized = self.homePage.setApplicationCards(cards)
        if normalized != cards:
            cfg.set(cfg.pinnedHomeCards, normalized)

    def _onAppStoreCacheCleared(self):
        self.appStorePage.clearCachedImages()
        # 补下的图片落回原路径（路径由网址算出），卡片记下的路径不用清空。
        self._refillPinnedIcons()

    def _refillPinnedIcons(self):
        # 还在的图片刷新修改时间，7 天自动清理就轮不到它；缺了的才在后台补下，
        # 到那时才导入 application_store，启动不为此提前加载它。
        missing = []
        for card in normalizePinnedCards(cfg.pinnedHomeCards.value):
            if not card["icon_url"]:
                continue
            try:
                os.utime(card["icon_path"])
            except OSError:
                missing.append(card["icon_url"])
        if not missing:
            return
        worker = PinnedIconWorker(list(dict.fromkeys(missing)))
        worker.iconLoaded.connect(self._onPinnedIconLoaded)
        worker.finished.connect(self._onPinnedIconsFinished)
        thread = threading.Thread(target=worker.run, daemon=True)
        self._pinnedIconJobs[worker] = thread
        thread.start()

    def _onPinnedIconLoaded(self, url, path):
        if self._resourcesShutdown:
            return
        cards = normalizePinnedCards(cfg.pinnedHomeCards.value)
        changed = False
        for card in cards:
            if card["icon_url"] == url and card["icon_path"] != path:
                card["icon_path"] = path
                changed = True
        if changed:
            cfg.set(cfg.pinnedHomeCards, cards)
        # 路径没变时卡片数据也没变，主页只给还显示默认图标的卡片重读图片。
        self._setPinnedHomeCards(cards)

    def _onPinnedIconsFinished(self):
        worker = self.sender()
        self._pinnedIconJobs.pop(worker, None)
        worker.deleteLater()

    def _onPinnedHomeCardClicked(self, item):
        self.appStorePage.executePinnedCard(item)

    def _onPinnedHomeCardRemoved(self, item):
        normalized = normalizePinnedCards([item])
        if not normalized:
            return
        key = (normalized[0]["app_id"], normalized[0]["preset_id"])
        cards = [
            card
            for card in normalizePinnedCards(cfg.pinnedHomeCards.value)
            if (card["app_id"], card["preset_id"]) != key
        ]
        cfg.set(cfg.pinnedHomeCards, cards)

    def _getTaskPage(self, attribute, pageClass, objectName):
        page = getattr(self, attribute)
        if page is not None:
            return page, False

        page = pageClass(self)
        page.setObjectName(objectName)
        # addSubInterface() 会设这个属性。少了它，页面栈的背景每进一次任务页都要换一次，
        # 换的时候对整个页面栈 setStyle()，所有已加载页面的控件全部重新排样式。
        page.setProperty("isStackedTransparent", False)
        page.backSignal.connect(self._navToHome)
        self.stackedWidget.addWidget(page)
        setattr(self, attribute, page)
        return page, True

    def _getBroadcastEditPage(self):
        from app.view.pages.broadcast_page import BroadcastEditPage

        page, created = self._getTaskPage(
            "broadcastEditPage",
            BroadcastEditPage,
            "BroadcastEditPage",
        )
        if created:
            page.editSignal.connect(self._navToBroadcast)
        return page

    def _getCountdownPage(self):
        from app.view.pages.countdown_page import CountdownEditPage

        page, _ = self._getTaskPage(
            "countdownPage",
            CountdownEditPage,
            "CountdownPage",
        )
        return page

    def _getFullscreenClockWindow(self):
        if self.fullscreenClockWindow is None:
            from app.view.pages.fullscreen_clock import FullscreenClockWindow

            self.fullscreenClockWindow = FullscreenClockWindow()
            self.fullscreenClockWindow.closeClicked.connect(
                self._onFullscreenClockClosed
            )
        return self.fullscreenClockWindow

    def _getSchedulePage(self):
        from app.view.pages.schedule_page import SchedulePage

        page, _ = self._getTaskPage(
            "schedulePage",
            SchedulePage,
            "SchedulePage",
        )
        return page

    def _getShutdownPage(self):
        from app.view.pages.shutdown_page import ShutdownPage

        page, _ = self._getTaskPage(
            "shutdownPage",
            ShutdownPage,
            "ShutdownPage",
        )
        return page

    def _getHomeCardTaskPage(self):
        from app.view.pages.home_card_task_page import HomeCardTaskPage

        page, created = self._getTaskPage(
            "homeCardTaskPage",
            lambda parent: HomeCardTaskPage(self.homePage.homeCardEntries(), parent),
            "HomeCardTaskPage",
        )
        if created:
            self._showProcessGuardStops()
        return page

    def _updateSearchEdit(self, *args):
        pendingTarget = (
            self._pendingNavigation[0]
            if self._pendingNavigation is not None
            else self._navigationTarget
        )
        interface = pendingTarget or self.stackedWidget.currentWidget()
        isSettingPage = interface is self.settingPage
        self._setSearchEditVisible(
            isSettingPage,
            interface is self.appStorePage,
        )

    def _onNavigationCompleted(self, *args):
        self._trimNavigationHistory()
        if self.stackedWidget.currentWidget() is not self._navigationTarget:
            return

        self._navigationTarget = None
        pending = self._pendingNavigation
        self._pendingNavigation = None
        if pending is not None:
            QTimer.singleShot(0, self, lambda: self._navigateTo(*pending))

    def _trimNavigationHistory(self):
        del qrouter.history[:-NAVIGATION_HISTORY_LIMIT]
        stacked = qrouter.stackHistories.get(self.stackedWidget)
        if stacked is not None:
            # 第一项是默认页面，不能删。
            del stacked.history[1:-NAVIGATION_HISTORY_LIMIT]

    def _onSearchTextChanged(self, text: str) -> None:
        pendingTarget = (
            self._pendingNavigation[0]
            if self._pendingNavigation is not None
            else self._navigationTarget
        )
        interface = pendingTarget or self.stackedWidget.currentWidget()
        if interface is self.settingPage:
            self._updateSettingSuggestions(text)
        elif interface is self.appStorePage:
            self.appStorePage.setSearchText(text)

    def _updateSettingSuggestions(self, text: str) -> None:
        if not text.strip():
            self.settingSuggestionMenu.close()
            return
        suggestions = self.settingPage.searchSuggestions(text)
        if self.settingSuggestionMenu.setSuggestions(suggestions):
            self.settingSuggestionMenu.popup()

    def _onSettingSuggestionActivated(self, suggestion) -> None:
        self.searchEdit.clear()
        self.settingPage.navigateToSuggestion(suggestion)

    def _setSearchEditVisible(
        self,
        isSettingPage: bool,
        isAppStorePage: bool = False,
    ) -> None:
        isSearchPage = isSettingPage or isAppStorePage
        placeholder = "搜索设置" if isSettingPage else "搜索应用"
        if self.searchEdit.placeholderText() != placeholder:
            self.searchEdit.clear()
            self.searchEdit.setPlaceholderText(placeholder)
        if not isSearchPage:
            self.searchEdit.clear()
        if not isSettingPage:
            self.settingSuggestionMenu.close()
        self.searchEdit.setVisible(isSearchPage)
        if isSearchPage:
            self._refreshSearchEditGeometry()

    def switchTo(self, interface: QWidget) -> None:
        self._navigateTo(interface)

    def _navigateTo(self, interface: QWidget, isBack: bool = False) -> None:
        # currentWidget changes only when the snapshot animation finishes.
        # Queue one latest destination so a second click cannot stop and rebuild
        # the in-flight snapshots in an inconsistent state.
        if self._resourcesShutdown:
            return
        self._setSearchEditVisible(
            interface is self.settingPage,
            interface is self.appStorePage,
        )
        if interface is self._navigationTarget:
            self._pendingNavigation = None
            return
        if self._navigationTarget is not None:
            ensureLoaded = getattr(interface, "ensureLoaded", None)
            if ensureLoaded is not None:
                ensureLoaded()
            self._pendingNavigation = (interface, isBack)
            return
        if interface is self.stackedWidget.currentWidget():
            return
        ensureLoaded = getattr(interface, "ensureLoaded", None)
        if ensureLoaded is not None:
            ensureLoaded()

        self._navigationTarget = interface
        if isBack:
            self.stackedWidget.view.setCurrentWidget(interface, isBack=True)
        else:
            super().switchTo(interface)

    def _refreshSearchEditGeometry(self):
        width = max(200, min(360, self.titleBar.width() - 300))
        self.searchEdit.setFixedWidth(width)
        self.searchEdit.move(
            (self.titleBar.width() - width) // 2,
            (self.titleBar.height() - self.searchEdit.height()) // 2,
        )

    def _navToBroadcast(self):
        self.switchTo(self._getBroadcastEditPage())
        self.navigationInterface.setCurrentItem(None)

    def _navToCountdown(self):
        self.switchTo(self._getCountdownPage())
        self.navigationInterface.setCurrentItem(None)

    def _showFullscreenClock(self):
        QApplication.instance().setQuitOnLastWindowClosed(False)
        self._getFullscreenClockWindow().startClock()
        self.hide()

    def _onFullscreenClockClosed(self):
        if self._resourcesShutdown:
            return
        showMainWindow = cfg.showMainWindowAfterFullscreenClock.value
        QApplication.instance().setQuitOnLastWindowClosed(showMainWindow)
        self._navToHome()
        if showMainWindow:
            self._showMainWindow()

    def _navToSchedule(self):
        self.switchTo(self._getSchedulePage())
        self.navigationInterface.setCurrentItem(None)

    def _navToHomeCardTasks(self):
        self.switchTo(self._getHomeCardTaskPage())
        self.navigationInterface.setCurrentItem(None)

    def _navToShutdown(self):
        self.switchTo(self._getShutdownPage())
        self.navigationInterface.setCurrentItem(None)

    def _navToHome(self):
        self._navigateTo(self.homePage, isBack=True)
        self.navigationInterface.setCurrentItem(self.homePage.objectName())

    def _toggleTheme(self, value):
        if value == "Dark":
            setTheme(Theme.DARK)
        elif value == "Light":
            setTheme(Theme.LIGHT)
        else:
            setTheme(Theme.AUTO)

    def _onExceptionCaught(self, message: str):
        from app.config.paths import LOG_DIR

        # 不用 InfoBar.error()：它当场 show()，滑入终点按加按钮之前的宽度算定，
        # 加上按钮后右边多出的一截就落在窗口外。
        infoBar = InfoBar(
            icon=InfoBarIcon.ERROR,
            title="软件可能遇到异常",
            content="报错会在联网时自动发给开发者。",
            orient=Qt.Orientation.Horizontal,
            isClosable=True,
            duration=8000,
            position=InfoBarPosition.BOTTOM_RIGHT,
            parent=self,
        )
        openLogBtn = PushButton("打开日志目录", infoBar)
        openLogBtn.clicked.connect(
            lambda: QProcess.startDetached("explorer", [str(LOG_DIR)])
        )
        infoBar.addWidget(openLogBtn)
        infoBar.show()

    def checkForUpdates(self, manual: bool = False):
        if self._resourcesShutdown:
            return
        if manual:
            self._closeUpdateCheckInfoBar()
            infoBar = InfoBar.info(
                "检查更新",
                "正在检查更新...",
                isClosable=False,
                duration=-1,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            self._updateCheckInfoBar = infoBar
            infoBar.destroyed.connect(
                lambda _=None, current=infoBar: self._clearUpdateCheckInfoBar(
                    current
                )
            )
        if self._updateJob is not None:
            worker, wasManual = self._updateJob
            self._updateJob = (worker, wasManual or manual)
            return
        worker = UpdateWorker(bool(cfg.receiveWinUIPreview.value))
        self._updateJob = (worker, manual)
        worker.finished.connect(self._onUpdateCheckFinished)
        threading.Thread(target=worker.run, daemon=True).start()

    def _onUpdateCheckFinished(self, releases, error):
        job, self._updateJob = self._updateJob, None
        if job is None:
            return
        worker, manual = job
        worker.deleteLater()
        if self._resourcesShutdown:
            return
        if manual:
            self._closeUpdateCheckInfoBar()
        self._onUpdateChecked(releases, error, manual)

    def _closeUpdateCheckInfoBar(self):
        infoBar = self._updateCheckInfoBar
        if infoBar is None:
            return
        self._updateCheckInfoBar = None
        infoBar.close()

    def _clearUpdateCheckInfoBar(self, infoBar=None):
        if infoBar is None or self._updateCheckInfoBar is infoBar:
            self._updateCheckInfoBar = None

    def _closeUpdateInfoBars(self):
        infoBars, self._updateInfoBars = self._updateInfoBars, []
        for infoBar in infoBars:
            infoBar.close()

    def _onUpdateChecked(self, releases, error, manual):
        updates = []
        if not error:
            for data in releases:
                try:
                    updates.append((normalizeReleaseVersion(data.get("latest_version")), data))
                except ValueError as versionError:
                    logger.warning("更新接口返回的版本号无效：{}", versionError)
        if not updates:
            if manual:
                InfoBar.error(
                    "检查更新失败",
                    "无法获取最新版本信息" if error else "更新接口返回格式无效",
                    duration=3000,
                    position=InfoBarPosition.BOTTOM_RIGHT,
                    parent=self,
                )
            return

        updates = [
            (version, data) for version, data in updates if isUpdateAvailable(VERSION, version)
        ]
        if not updates:
            if manual:
                InfoBar.success(
                    "已是最新版本",
                    f"当前运行的 v{VERSION} 已经是最新版本啦",
                    duration=3000,
                    position=InfoBarPosition.BOTTOM_RIGHT,
                    parent=self,
                )
            return
        self._releaseList = None
        for version, data in updates:
            if "sha256" in data:
                self._previewPackage = (str(version), data["url"], data["sha256"])
            else:
                self._releaseList = data.get("release")

        # 下载着一个版本时，Update Toast 已经在讲它，另一个版本这时点「下载更新」也没反应；
        # 下载完了只剩另一个版本可以选。
        if self._downloadWorker is not None:
            return
        notices = [
            (version, self._updateNote(data))
            for version, data in updates
            if self._updateToast is None or str(version) != self._downloadVersion
        ]
        if not manual and (not self.isVisible() or not self._geometryApplied):
            self._closeUpdateInfoBars()
            self._pendingUpdates = notices
            return

        self._showUpdateInfoBars(notices)

    @staticmethod
    def _updateNote(data):
        note = str(data.get("update_note", ""))
        note = re.sub(
            r"(?:\\u[0-9a-fA-F]{4})+",
            lambda match: json.loads(f'"{match.group(0)}"'),
            note,
        )
        note = note.replace("\\n", "\n")
        return re.sub(r"\n+", "\n\n", note)

    def _showUpdateInfoBars(self, notices):
        self._closeUpdateInfoBars()
        # InfoBarManager 从右下角往上摞，倒着弹，正式版才在上面。
        for version, note in reversed(notices):
            self._showUpdateInfoBar(version, note)

    def _showUpdateInfoBar(self, latestVersion, note):
        infoBar = InfoBar(
            icon=FIF.UPDATE,
            title=f"检测到新版本: v{latestVersion}",
            content=(
                "C# 通道预览版，重新安装才能退回"
                if self._isPreviewVersion(latestVersion)
                else "请及时下载更新以体验最新功能"
            ),
            orient=Qt.Orientation.Horizontal,
            isClosable=True,
            duration=-1,
            position=InfoBarPosition.BOTTOM_RIGHT,
            parent=self,
        )
        infoBar.widgetLayout.addSpacing(10)
        downloadButton = PrimaryPushButton(FIF.DOWNLOAD, "下载更新")
        downloadButton.clicked.connect(
            lambda: self._startUpdateDownload(latestVersion)
        )
        infoBar.addWidget(downloadButton)
        if note:
            detailButton = PushButton(FIF.DOCUMENT, "更新日志")
            detailButton.clicked.connect(lambda: self._showUpdateLog(latestVersion, note))
            infoBar.addWidget(detailButton)
        self._updateInfoBars.append(infoBar)
        infoBar.destroyed.connect(
            lambda _=None, current=infoBar: self._forgetUpdateInfoBar(current)
        )
        infoBar.show()

    def _isPreviewVersion(self, version):
        return self._previewPackage is not None and self._previewPackage[0] == str(version)

    def _forgetUpdateInfoBar(self, infoBar):
        self._updateInfoBars = [bar for bar in self._updateInfoBars if bar is not infoBar]

    def _showUpdateLog(self, version, note):
        w = UpdateDialog(version, note, self)
        try:
            if w.exec():
                self._startUpdateDownload(version)
        finally:
            w.deleteLater()

    def _startUpdateDownload(self, version):
        if self._downloadWorker is not None:
            return

        try:
            version = normalizeReleaseVersion(version)
        except ValueError as error:
            InfoBar.error(
                "无法下载更新",
                str(error),
                duration=3000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            return

        self._closeUpdateInfoBars()

        self._downloadVersion = str(version)
        self._quitAfterDownload = False
        self._ensureUpdateToast().startDownload(
            f"正在下载更新 v{self._downloadVersion}",
            "正在连接下载服务器...",
            self._formatDownloadProgress(
                WIDEST_DOWNLOAD_SIZE, WIDEST_DOWNLOAD_SIZE, WIDEST_DOWNLOAD_SIZE
            ),
        )

        options = {"validator": validateClientUpdateZip, "maxBytes": MAX_UPDATE_BYTES}
        release = self._releaseList
        if self._isPreviewVersion(version):
            _, url, sha256 = self._previewPackage
            self._downloadWorker = UpdateDownloadWorker(
                url, UPDATE_ZIP_PATH, expectedSha256=sha256, **options
            )
        elif release is not None and release.version == self._downloadVersion:
            self._downloadWorker = IncrementalUpdateWorker(
                release, DOWNLOAD_URL, UPDATE_ZIP_PATH, **options
            )
            self._downloadWorker.preparing.connect(self._onUpdatePreparing)
        else:
            self._downloadWorker = UpdateDownloadWorker(
                DOWNLOAD_URL, UPDATE_ZIP_PATH, **options
            )
        self._downloadWorker.progressChanged.connect(
            self._queueUpdateDownloadProgress
        )
        self._downloadWorker.retrying.connect(self._onUpdateDownloadRetrying)
        self._downloadWorker.finished.connect(self._onUpdateDownloadFinished)
        threading.Thread(target=self._downloadWorker.run, daemon=True).start()

    def _queueUpdateDownloadProgress(self, downloaded, total, speed, threads):
        self._pendingDownloadProgress = (downloaded, total, speed, threads)
        if not self._downloadProgressTimer.isActive():
            self._downloadProgressTimer.start()

    def _flushDownloadProgress(self):
        progress = self._pendingDownloadProgress
        self._pendingDownloadProgress = None
        if progress is None:
            self._downloadProgressTimer.stop()
            return
        self._onUpdateDownloadProgress(*progress)

    def _onUpdateDownloadProgress(self, downloaded, total, speed, _threads):
        if self._updateToast is None:
            return
        progress = None
        if total > 0 and downloaded > 0:
            progress = min(100, int(downloaded * 100 / total))
        self._updateToast.setDownloadProgress(
            self._formatDownloadProgress(downloaded, total, speed),
            progress,
        )

    def _onUpdateDownloadRetrying(self, retry, retryCount, _error):
        if self._updateToast is not None:
            self._updateToast.setDownloadProgress(
                f"下载失败，正在重试 {retry}/{retryCount}..."
            )

    def _onUpdatePreparing(self):
        self._pendingDownloadProgress = None  # 晚到的进度不能再盖上来
        if self._updateToast is not None:
            self._updateToast.setDownloadProgress("正在准备新版本...")

    def _ensureUpdateToast(self):
        toast = self._updateToast
        if toast is not None and isValid(toast):
            return toast
        toast = UpdateToast(self)
        toast.installClicked.connect(self._installDownloadedUpdate)
        toast.retryClicked.connect(
            lambda: self._startUpdateDownload(self._downloadVersion)
        )
        toast.destroyed.connect(
            lambda _=None, current=toast: self._clearUpdateToast(current)
        )
        self._updateToast = toast
        return toast

    def _clearUpdateToast(self, toast=None):
        if toast is None or self._updateToast is toast:
            self._updateToast = None

    def _disposeUpdateToast(self):
        toast = self._updateToast
        if toast is None:
            return
        self._updateToast = None
        if isValid(toast):
            toast.close()

    @classmethod
    def _formatDownloadProgress(cls, downloaded, total, speed):
        downloadedText = cls._formatDownloadSize(downloaded)
        if total > 0:
            percent = min(100, int(downloaded * 100 / total))
            totalText = cls._formatDownloadSize(total)
            progressText = f"{percent}% · {downloadedText} / {totalText}"
        else:
            progressText = f"已下载 {downloadedText}"
        return f"{progressText} · {cls._formatDownloadSize(speed)}/s"

    @staticmethod
    def _formatDownloadSize(size):
        value = float(size)
        for unit in ("B", "KB", "MB", "GB"):
            if value < 1024 or unit == "GB":
                if unit == "B":
                    return f"{value:.0f} {unit}"
                return f"{value:.1f} {unit}"
            value /= 1024
        return f"{value:.1f} GB"

    def _onUpdateDownloadFinished(self, package, error, canceled):
        self._pendingDownloadProgress = None
        self._downloadProgressTimer.stop()
        worker = self._downloadWorker
        self._downloadWorker = None
        if worker is not None:
            worker.deleteLater()

        if self._quitAfterDownload:
            self._quitAfterDownload = False
            clearUpdateDirectory()
            QApplication.quit()
            return

        if canceled:
            self._disposeUpdateToast()
            return

        self._showMainWindow()

        if error:
            self._ensureUpdateToast().failDownload("更新下载失败", error)
            return

        self._downloadedUpdate = Path(package)
        self._ensureUpdateToast().finishDownload(
            f"v{self._downloadVersion} 下载完成",
            "是否立即安装更新？",
        )

    def _installDownloadedUpdate(self):
        if self._downloadedUpdate is None:
            return
        # Portable Mode 的 Installed Application 装在程序目录里，开着时更新器换不了程序目录。
        names = list(dict.fromkeys(path.name for _pid, path in processesUnder(APP_DIR)))
        if names:
            box = MessageBox(
                "安装更新",
                "以下程序从电教猫的安装目录运行，安装更新前会被强制关闭，未保存的内容会丢失：\n"
                + "\n".join(f"· {name}" for name in names),
                self,
            )
            box.yesButton.setText("安装更新")
            box.cancelButton.setText("取消")
            try:
                accepted = box.exec()
            finally:
                box.deleteLater()
            if not accepted:
                return
        self._applyUpdate(self._downloadedUpdate)

    def _applyUpdate(self, package):
        if self._updateApplyWorker is not None:
            return
        if not package.exists():
            self._ensureUpdateToast().failDownload(
                "无法安装更新",
                "更新包已不存在，请重新下载。",
            )
            return

        self._disposeUpdateToast()
        # 刚关掉的被守护程序不能在更新器动手前又被拉回来；更新器没起来时一分钟后照常守护。
        self.processGuard.holdLaunches(60)
        dialog = InstallerLaunchDialog(self)
        from app.common import anti_popup_block as apb

        disguise = (
            apb.desiredProductName(True, cfg.disguisedProductName.value)
            if cfg.antiPopupBlockEnabled.value
            else ""
        )
        worker = UpdateApplyWorker(package, disguise)
        thread = threading.Thread(target=worker.run, daemon=True)
        self._updateApplyDialog = dialog
        self._updateApplyWorker = worker
        worker.finished.connect(self._onUpdateApplyFinished)
        dialog.show()
        try:
            thread.start()
        except RuntimeError:
            self._onUpdateApplyFinished(False)

    def _onUpdateApplyFinished(self, started):
        worker = self._updateApplyWorker
        dialog = self._updateApplyDialog
        self._updateApplyWorker = None
        self._updateApplyDialog = None
        if worker is not None:
            worker.deleteLater()
        if dialog is not None and isValid(dialog):
            dialog.finish()

        if self._resourcesShutdown:
            return
        if not started:
            InfoBar.error(
                "更新失败",
                "请重新下载后再试。",
                duration=4000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            return

        self._shutdownResources()
        QApplication.quit()

    def _maybeAutoRotateDisguise(self):
        """自动管理：启动时到点就静默换一个随机伪装名并重启。

        先把「上次换名日期」落定再重启——即使改名失败，下次启动也不会因为同一个到点
        反复重启成环。开机静默启动时，重启也保持静默（经 ``_applyAntiPopupBlock`` 的
        ``silent`` 透传给 updater）。
        """
        if self._resourcesShutdown:
            return
        from app.common import anti_popup_block as apb
        from app.common.error_report import isPackaged

        if sys.platform != "win32" or not isPackaged():
            # 源码运行 / 非 Windows 改不了真 exe，不轮换、也不打扰。
            return
        today = clock.calibratedNow().date()
        rotate, baseline = apb.startupRotationPlan(
            bool(cfg.antiPopupBlockEnabled.value),
            cfg.antiPopupBlockMode.value,
            int(cfg.antiPopupBlockRotateDays.value),
            cfg.antiPopupBlockRotatedOn.value,
            today,
        )
        if not rotate:
            if baseline is not None:
                cfg.set(cfg.antiPopupBlockRotatedOn, baseline.isoformat())
            return
        newName = apb.randomDisguisedName(
            exclude=(cfg.disguisedProductName.value or "").strip()
        )
        cfg.set(cfg.disguisedProductName, newName)
        cfg.set(cfg.antiPopupBlockRotatedOn, baseline.isoformat())
        logger.info("反弹窗拦截：自动轮换伪装名为 {}（静默={}）", newName, self._isSilent)
        self._applyAntiPopupBlock(silent=self._isSilent)

    def _applyAntiPopupBlock(self, silent: bool = False):
        """反弹窗拦截开/关/换名：让 updater 在退出后改产品名再重启。

        ``silent`` 为真时让 updater 带 ``--silence`` 重启——仅自动轮换在开机静默启动时
        用；用户在设置里开/关/换名都是可见会话，照常显示窗口。
        """
        import os

        from app.common import anti_popup_block as apb
        from app.common.error_report import isPackaged

        target = apb.desiredProductName(
            cfg.antiPopupBlockEnabled.value, cfg.disguisedProductName.value
        )
        if sys.platform != "win32" or not isPackaged():
            # 源码运行 / 非 Windows：改不了真 exe（sys.executable 是 python），只存了设置。
            InfoBar.info(
                "反弹窗拦截",
                "设置已保存，将在打包版的电教猫重启后生效。",
                duration=5000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            return
        updaterPath = APP_DIR / "updater.exe"
        if not updaterPath.is_file():
            logger.error("updater.exe not found at {}", updaterPath)
            InfoBar.error(
                "反弹窗拦截",
                "找不到 updater.exe，无法改名生效。",
                duration=5000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            return
        args = [
            str(updaterPath),
            "--stamp-product-name",
            str(os.getpid()),
            str(Path(sys.executable).resolve()),
            target,
            "1" if silent else "0",
        ]
        try:
            subprocess.Popen(
                args,
                creationflags=(
                    subprocess.DETACHED_PROCESS
                    | subprocess.CREATE_NEW_PROCESS_GROUP
                ),
            )
        except OSError:
            logger.exception("启动 updater 改产品名失败")
            InfoBar.error(
                "反弹窗拦截",
                "无法启动助手改名，请稍后再试。",
                duration=5000,
                position=InfoBarPosition.BOTTOM_RIGHT,
                parent=self,
            )
            return
        self._shutdownResources()
        QApplication.quit()

    def _checkAntiPopupBlockAtStartup(self):
        """被更新/重装还原了产品名时明确提示用户重启恢复（不静默自动重启，免得成环）。"""
        from app.common import anti_popup_block as apb
        from app.common.error_report import isPackaged

        if sys.platform != "win32" or not isPackaged():
            return
        if not apb.needsReapply(
            cfg.antiPopupBlockEnabled.value,
            cfg.disguisedProductName.value,
            apb.exeProductName(),
        ):
            return
        from qfluentwidgets import InfoBarIcon, PushButton

        bar = InfoBar(
            InfoBarIcon.WARNING,
            "反弹窗拦截",
            "更新或重装后，反弹窗拦截需要重启一次才能恢复。",
            orient=Qt.Orientation.Horizontal,
            isClosable=True,
            duration=-1,
            position=InfoBarPosition.BOTTOM_RIGHT,
            parent=self,
        )
        button = PushButton("立即恢复", bar)
        button.clicked.connect(bar.close)
        button.clicked.connect(self._applyAntiPopupBlock)
        bar.addWidget(button)
        bar.show()

    def requestQuit(self):
        if self._quitRequested:
            return
        self._quitRequested = True
        # "电教猫关闭时"的自动任务可能正要关掉被守护的程序，不能再把它拉回来。
        self.processGuard.shutdown()
        self._saveGeometry()
        self._runApplicationHomeCardTasks(APPLICATION_QUIT_EVENT)
        if self._quitTaskIds:
            return
        self._finishRequestedQuit()

    def _onQuitHomeCardTaskFinished(self, taskId, _errors):
        self._quitTaskIds.discard(taskId)
        if not self._quitTaskIds:
            self._finishRequestedQuit()

    def _finishRequestedQuit(self):
        self._shutdownResources()
        if self._downloadWorker is not None:
            self._quitAfterDownload = True
            self._downloadWorker.cancel()
            return
        QApplication.quit()

    def _shutdownResources(self):
        if self._resourcesShutdown:
            return
        self._resourcesShutdown = True
        self._audioTaskQueue.clear()
        self._audioTaskActive = False
        self._activeAudioKind = ""
        self._pendingNavigation = None
        self.stackedWidget.view._stopAnimation()
        self._navigationTarget = None
        self.scheduleTimer.stop()
        self._registrationRetryTimer.stop()
        if getattr(self, "memoryRelease", None) is not None:
            self.memoryRelease.stop()
        self.timeSync.shutdown()
        self.processGuard.shutdown()
        self._cancelPendingEdgeTts()
        if self.tts is not None:
            self.tts.stop()
        if self.player is not None:
            self.player.stop()
        self._cleanupEdgeTtsFile()
        self._pendingDownloadProgress = None
        self._downloadProgressTimer.stop()
        # 建议弹窗是独立顶层窗口，留着不关会拖住退出。
        if getattr(self, "settingSuggestionMenu", None) is not None:
            self.settingSuggestionMenu.close()
        if getattr(self, "settingPage", None) is not None:
            self.settingPage.flushPendingSave()
        for page in (
            getattr(self, "schedulePage", None),
            getattr(self, "homeCardTaskPage", None),
            getattr(self, "shutdownPage", None),
        ):
            if page is not None:
                page.flushPendingSave()
        for page in (
            getattr(self, "homePage", None),
            getattr(self, "appStorePage", None),
            getattr(self, "broadcastEditPage", None),
        ):
            if page is not None:
                page.shutdown()
        workers = list(self._homeCardTaskWorkers.values())
        for worker in workers:
            worker.cancel()
        deadline = time.monotonic() + 1
        for worker in workers:
            worker.wait(max(0, deadline - time.monotonic()))
            worker.deleteLater()
        self._homeCardTaskWorkers.clear()
        if self._downloadWorker is not None:
            self._downloadWorker.cancel()
        # 补图线程开着缓存里的 .part 文件，Storage Migration 在退出时搬整个 App Data Directory，
        # 和应用市场的图片线程一样稍等一下。
        for worker in self._pinnedIconJobs:
            worker.cancel()
        deadline = time.monotonic() + 0.5
        for thread in self._pinnedIconJobs.values():
            thread.join(max(0, deadline - time.monotonic()))
        if getattr(self, "applicationRelocation", None) is not None:
            self.applicationRelocation.shutdown()

        self._closeUpdateInfoBars()
        self._closeUpdateCheckInfoBar()
        self._pendingUpdates = []
        self._disposeUpdateToast()

    def resizeEvent(self, event):
        super().resizeEvent(event)
        if self.searchEdit is not None and self.searchEdit.isVisible():
            self._refreshSearchEditGeometry()

    def showEvent(self, event):
        super().showEvent(event)
        if sys.platform == "win32":
            self.windowEffect.addWindowAnimation(self.winId())
            self._applyBackgroundEffect(removeFirst=False)
        self._connectScreenChanged()
        if not self._geometryApplied:
            self._geometryApplied = True
            geometry = cfg.geometry.value
            if (
                geometry.isValid()
                and QApplication.screenAt(geometry.center()) is not None
            ):
                self.setGeometry(geometry)
            else:
                self.resize(800, 450)
                desktop = QApplication.primaryScreen().availableGeometry()
                self.move(desktop.center() - self.rect().center())

        pending, self._pendingUpdates = self._pendingUpdates, []
        if pending and not self._resourcesShutdown:
            self._showUpdateInfoBars(pending)

    def _saveGeometry(self):
        if not self.isMaximized():
            cfg.set(cfg.geometry, self.geometry())

    def closeEvent(self, event):
        self._saveGeometry()
        event.ignore()
        self.hide()
