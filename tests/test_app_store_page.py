import tempfile
import threading
import time
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import Mock, patch

from PySide6.QtCore import (
    QAbstractAnimation,
    QEvent,
    QObject,
    QPoint,
    QRect,
    QRectF,
    QSize,
    Qt,
    QTimer,
    Signal,
)
from PySide6.QtGui import QColor, QImage, QInputDevice
from PySide6.QtTest import QSignalSpy, QTest
from PySide6.QtWidgets import (
    QApplication,
    QLabel,
    QScroller,
    QVBoxLayout,
    QWidget,
)
from qfluentwidgets import (
    CardWidget,
    DrillInTransitionStackedWidget,
    InfoBar,
    MessageBox,
    PrimaryPushButton,
    PushButton,
    Theme,
    ToggleToolButton,
    qconfig,
    setTheme,
)

from app.common import install_location
from app.common.application_store import ApplicationLaunchCanceled
from app.common.home_card_tasks import PROCESS_GUARD_TRIGGER
from app.config.cfg import cfg
from app.view.components.scroll_area import ScrollArea
from app.view.pages.app_store_page import (
    ActionProgressButton,
    ApplicationCard,
    AppStorePage,
    CatalogImageWorker,
    CatalogWorker,
    DetailTransitionStackedWidget,
    HorizontalTransitionStackedWidget,
    SLIDE_DURATION_MS,
)
from tests.support import isolateCfg


class _Store:
    architecture = "x86_64"

    def mergeInstalled(self, apps):
        return list(apps)

    def cachedImagePath(self, _url):
        return ""

    def shutdown(self):
        pass

    def locationAvailable(self):
        return True


class _CancelableWorker(QObject):
    finished = Signal()

    def __init__(self):
        super().__init__()
        self.cancelEvent = threading.Event()

    def run(self):
        self.cancelEvent.wait()
        self.finished.emit()

    def cancel(self):
        self.cancelEvent.set()


class _DownloadWorker(QObject):
    progressChanged = Signal(int, int, int, int)
    retrying = Signal(int, int, str)
    finished = Signal(str, str, bool)

    def __init__(self):
        super().__init__()
        self.run = Mock()
        self.cancel = Mock()


class _IgnoringCancelWorker:
    def __init__(self):
        self.canceled = threading.Event()
        self.release = threading.Event()

    def run(self):
        self.release.wait()

    def cancel(self):
        self.canceled.set()


class _BlockingCatalogStore:
    def __init__(self):
        self.started = threading.Event()
        self.release = threading.Event()

    def fetchCatalog(self):
        self.started.set()
        self.release.wait()
        return {"apps": [], "ads": []}

    def syncInstalledMetadata(self, _apps):
        return 0

    def locationAvailable(self):
        return True


class _SlowImageStore:
    def __init__(self):
        self.imageStarted = threading.Event()
        self.releaseImage = threading.Event()
        self.imageFinished = threading.Event()

    def fetchCatalog(self):
        return {
            "apps": [{"id": 1, "icon_url": "https://example.test/icon.png"}],
            "ads": [],
        }

    def syncInstalledMetadata(self, _apps):
        return 0

    def locationAvailable(self):
        return True

    def imagePath(self, _url):
        self.imageStarted.set()
        self.releaseImage.wait()
        self.imageFinished.set()
        return "cached.png"


def _apps(count):
    return [
        {
            "id": index,
            "name": f"App {index}",
            "description": "A long application description that should be elided.",
            "architecture_supported": True,
            "packages": {"x86_64": {"enabled": True}},
            "installed": False,
            "update_available": False,
        }
        for index in range(count)
    ]


class AppStorePageTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.qtApp = QApplication.instance()

    def setUp(self):
        with patch("app.view.pages.app_store_page.ApplicationStore", return_value=_Store()):
            self.page = AppStorePage()
        self.page._catalogLoaded = True

    def tearDown(self):
        self.page.shutdown()
        self.page.close()
        self.page.deleteLater()
        QApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
        self.qtApp.processEvents()

    def _allContentCenterX(self):
        margins = self.page.allPage.layout().contentsMargins()
        return (margins.left() + self.page.allPage.width() - margins.right()) // 2

    def _settleTransitions(self, timeout=2):
        animations = (
            self.page.stack._aniGroup,
            self.page.catalogStack._aniGroup,
            self.page.allScroll.delegate.vScrollBar.ani,
        )
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline and (
            self.page.allGridSlide.isRunning()
            or any(
                animation.state() == QAbstractAnimation.State.Running
                for animation in animations
            )
        ):
            QTest.qWait(10)
        self.qtApp.processEvents()

    def _waitForAdLayout(self, visible=False):
        # 广告横幅在 0 ms 定时器里同步尺寸，视口定型后 resized 还会再触发一轮；
        # 机器一忙，固定等 20 ms 赶不上第二轮。等几何连续两次都稳定。visible 另外
        # 等页签切换动画走完、横幅真正露出来。
        def settled():
            return (
                (not visible or self.page.adOverlay.isVisible())
                and not self.page._adSyncTimer.isActive()
                and self.page.adOverlay.geometry()
                == self.page.adFlipView.viewport().geometry()
            )

        deadline = time.monotonic() + 5
        stableChecks = 0
        while stableChecks < 2:
            self.assertLess(time.monotonic(), deadline, "ad layout never settled")
            QTest.qWait(10)
            stableChecks = stableChecks + 1 if settled() else 0

    def _waitForLaunch(self):
        deadline = time.monotonic() + 1
        while self.page._launching and time.monotonic() < deadline:
            QTest.qWait(10)
        self.assertFalse(self.page._launching)

    def testPagerClickDoesNotRebuildItems(self):
        apps = _apps(7)
        self.page.categoryPivot.setCurrentItem("all")
        self.page._allAppsForPage = lambda: apps
        self.page._renderAll()
        item = self.page.pager.item(1)

        self.page.pager._setPressedItem(item)

        self.assertEqual(self.page._currentPage, 1)
        self.assertEqual(self.page.pager.count(), 2)
        self.assertIsNotNone(self.page.allGrid.itemAtPosition(0, 0))

    def testAllCategoryAlwaysShowsPager(self):
        self.page.categoryPivot.setCurrentItem("all")
        self.page._allAppsForPage = lambda: _apps(1)
        self.page._renderAll()

        self.assertFalse(self.page.pager.isHidden())
        self.assertFalse(self.page.pagerBar.isHidden())

    def testPaginationButtonsAreTouchFriendlyAndNavigate(self):
        self.page.categoryPivot.setCurrentItem("all")
        self.page._allAppsForPage = lambda: _apps(7)
        self.page._renderAll()

        for button in (self.page.pagerPrevious, self.page.pagerNext):
            self.assertLess(button.width(), 40)
            self.assertLess(button.height(), 40)
            self.assertLess(button.minimumHeight(), button.maximumHeight())
        self.assertFalse(self.page.pagerPrevious.isEnabled())
        self.assertTrue(self.page.pagerNext.isEnabled())

        self.page.pagerNext.click()

        self.assertEqual(self.page._currentPage, 1)
        self.assertFalse(self.page.pagerNext.isEnabled())

    def testAllCategoryShowsAtMostSixApplicationsPerPage(self):
        apps = _apps(7)
        self.page.categoryPivot.setCurrentItem("all")
        self.page._allAppsForPage = lambda: apps

        self.page._renderAll()
        self.assertEqual(self.page.allGrid.count(), 6)

        self.page.pagerNext.click()
        self.assertEqual(self.page.allGrid.count(), 1)

    def testRecommendedCategoryShowsEveryRecommendedAppWithoutPager(self):
        apps = _apps(16)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.categoryPivot.setCurrentItem("recommended")

        self.page._renderAll()

        self.assertTrue(self.page.pager.isHidden())
        self.assertEqual(self.page.allGrid.count(), 16)

    def testRecommendedCategoryUsesItsIndependentServerOrder(self):
        apps = _apps(3)
        for app, order in zip(apps, (2, 0, 1)):
            app["recommended"] = True
            app["recommended_order"] = order
        self.page.catalog = apps
        self.page.categoryPivot.setCurrentItem("recommended")

        self.assertEqual(
            [app["id"] for app in self.page._allAppsForPage()],
            [1, 2, 0],
        )

    def testProgressUpdatesExistingCardWithCancellableRing(self):
        apps = _apps(1)
        self.page._allAppsForPage = lambda: apps
        self.page._renderAll()
        card = self.page.allGrid.itemAtPosition(0, 0).widget()
        self.page._downloadJobs[0] = object()
        self.page._downloadStates[0] = "下载中"

        self.page._onDownloadProgress(0, 50, 100)
        self.page._downloadJobs.pop(0)
        self.page._downloadStates.pop(0)

        button = card.actionButton
        self.assertIs(self.page.allGrid.itemAtPosition(0, 0).widget(), card)
        self.assertEqual(button.text(), "")
        self.assertTrue(button.isEnabled())
        self.assertEqual(button.toolTip(), "取消下载")
        self.assertFalse(button.ring.isHidden())
        self.assertEqual(button.ring.value(), 50)
        self.assertFalse(card.removeButton.isEnabled())

    def testDownloadRingKeepsPageTextAndEnabledStateUntilItCloses(self):
        button = ActionProgressButton("不支持")
        self.addCleanup(button.deleteLater)
        button.setEnabled(False)

        button.setDownloadProgress(37, "取消下载")
        button.setText("下载中")
        button.setEnabled(False)

        self.assertEqual(button.text(), "")
        self.assertTrue(button.isEnabled())

        button.clearProgress()

        self.assertEqual(button.text(), "下载中")
        self.assertFalse(button.isEnabled())
        self.assertEqual(button.toolTip(), "")
        self.assertTrue(button.ring.isHidden())
        self.assertTrue(button.spinner.isHidden())

    def testPressOnDownloadRingSurvivesProgressRefresh(self):
        button = ActionProgressButton("下载")
        self.addCleanup(button.deleteLater)
        button.resize(120, 32)
        button.show()
        clicked = QSignalSpy(button.clicked)
        button.setDownloadProgress(10, "取消下载")

        QTest.mousePress(button, Qt.MouseButton.LeftButton)
        # 页面每次进度刷新的顺序：先按状态设文字和可用性，再设进度。
        button.setText("下载中")
        button.setEnabled(False)
        button.setDownloadProgress(20, "取消下载")
        QTest.mouseRelease(button, Qt.MouseButton.LeftButton)

        self.assertEqual(clicked.count(), 1)

    def testDownloadShowsRingOrSpinnerWithStopSquare(self):
        button = ActionProgressButton("下载")
        self.addCleanup(button.deleteLater)
        button.resize(120, 32)
        image = QImage(button.size(), QImage.Format.Format_ARGB32)
        center = (button.width() // 2, button.height() // 2)
        white = QColor(255, 255, 255)

        for progress, ringShown in ((0, False), (37, True), (100, False)):
            with self.subTest(progress=progress):
                button.setDownloadProgress(progress, "取消下载")
                self.assertEqual(button.ring.isHidden(), not ringShown)
                self.assertEqual(button.spinner.isHidden(), ringShown)
                self.assertEqual(
                    button.spinner.aniGroup.state()
                    == QAbstractAnimation.State.Running,
                    not ringShown,
                )
                image.fill(Qt.GlobalColor.transparent)
                button.render(image)
                self.assertEqual(image.pixelColor(*center), white)

        button.setInstalling("安装中")
        image.fill(Qt.GlobalColor.transparent)
        button.render(image)

        self.assertFalse(button.spinner.isHidden())
        self.assertTrue(button.ring.isHidden())
        self.assertTrue(button.isEnabled())
        self.assertEqual(button.toolTip(), "安装中")
        self.assertNotEqual(image.pixelColor(*center), white)

    def testStopSquareSharesTheRingCenterOnOddSizes(self):
        # 停止方块曾按按钮正中画，环却被布局取整到整数像素，奇数宽或高时差半个像素。
        for width, height in ((120, 32), (121, 31), (121, 33), (201, 48)):
            for progress in (0, 37):
                with self.subTest(size=(width, height), progress=progress):
                    button = ActionProgressButton("下载")
                    self.addCleanup(button.deleteLater)
                    button.resize(width, height)
                    button.show()
                    button.setDownloadProgress(progress, "取消下载")
                    button.spinner.stop()
                    self.qtApp.processEvents()
                    ring = button.ring if progress else button.spinner
                    center = QRectF(ring.geometry()).center()
                    image = QImage(button.size(), QImage.Format.Format_ARGB32)
                    image.fill(Qt.GlobalColor.transparent)
                    button.render(image)

                    # 环的内圈里只有方块：按白色程度求重心，应与环心重合。
                    total = sumX = sumY = 0.0
                    for y in range(int(center.y()) - 5, int(center.y()) + 5):
                        for x in range(int(center.x()) - 5, int(center.x()) + 5):
                            weight = image.pixelColor(x, y).red() / 255
                            total += weight
                            sumX += weight * (x + 0.5)
                            sumY += weight * (y + 0.5)
                    self.assertAlmostEqual(sumX / total, center.x(), delta=0.05)
                    self.assertAlmostEqual(sumY / total, center.y(), delta=0.05)

    def testDownloadRingAnimatesFromTheCurrentDisplayedValue(self):
        button = ActionProgressButton("下载")
        self.addCleanup(button.deleteLater)
        ring = button.ring

        button.setDownloadProgress(40, "取消下载")
        self.assertEqual(ring.ani.duration(), 150)
        self.assertEqual(ring.val, 0)
        ring.ani.setCurrentTime(75)
        halfway = ring.val
        self.assertGreater(halfway, 0)
        self.assertLess(halfway, 40)

        button.setDownloadProgress(80, "取消下载")
        self.assertEqual(ring.val, halfway)
        ring.ani.setCurrentTime(75)
        self.assertGreater(ring.val, halfway)
        self.assertLess(ring.val, 80)
        ring.ani.setCurrentTime(150)
        self.assertEqual(ring.val, 80)

    def testDownloadRingRestartsFromZeroWithoutRewinding(self):
        button = ActionProgressButton("下载")
        self.addCleanup(button.deleteLater)
        ring = button.ring
        button.setDownloadProgress(60, "取消下载")
        ring.ani.setCurrentTime(75)

        button.clearProgress()

        self.assertEqual(ring.val, 0)
        self.assertEqual(ring.ani.state(), QAbstractAnimation.State.Stopped)

        button.setDownloadProgress(5, "取消下载")
        ring.ani.setCurrentTime(1)
        self.assertLess(ring.val, 5)

    def testUninstallIconIsRedAndTurnsWhiteOnTheHoverFill(self):
        card = ApplicationCard()
        self.addCleanup(card.deleteLater)
        card.resize(331, card.height())
        card.setState("打开", removable=True, pinnable=True)
        card.show()
        self.qtApp.processEvents()
        button = card.removeButton

        def iconColors():
            image = QImage(button.size(), QImage.Format.Format_ARGB32)
            image.fill(Qt.GlobalColor.transparent)
            button.render(image)
            iconRect = QRect(QPoint(0, 0), button.iconSize())
            iconRect.moveCenter(button.rect().center())
            return {
                image.pixelColor(x, y).name()
                for x in range(iconRect.left(), iconRect.right() + 1)
                for y in range(iconRect.top(), iconRect.bottom() + 1)
            }

        self.assertIn("#d13438", iconColors())
        button.isHover = True
        self.assertIn("#ffffff", iconColors())

    def testUninstallStyleSurvivesThemeChange(self):
        # 直接 setStyleSheet 的红边框曾在切换深浅主题时被组件库的样式表整份换掉。
        card = ApplicationCard()
        self.addCleanup(card.deleteLater)
        self.addCleanup(setTheme, Theme.LIGHT, save=False)

        setTheme(Theme.DARK, save=False)
        self.qtApp.processEvents()

        self.assertIn("border: 1px solid #d13438", card.removeButton.styleSheet())
        self.assertIn("border-radius: 5px", card.removeButton.styleSheet())

    def testLineProgressFollowsButtonCornersWithFlatSegmentEnds(self):
        button = ActionProgressButton("打开中")
        self.addCleanup(button.deleteLater)
        button.resize(120, 32)
        button.setEnabled(False)
        image = QImage(button.size(), QImage.Format.Format_ARGB32)
        image.fill(Qt.GlobalColor.transparent)
        button.render(image)
        background = QImage(image)
        button.setLineProgress()
        width, height = button.width(), button.height()
        segment = max(24.0, width * 0.28)
        color = qconfig.themeColor.value

        def renderSegmentAt(x):
            button._lineOffset = (x + segment) / (width + segment)
            image.fill(Qt.GlobalColor.transparent)
            button.render(image)

        # 亮段盖住一端时，最底下一行被按钮圆角裁掉，往里抗锯齿过渡到满色；线高 3 px。
        bottom = height - 1
        for x, outer, corner, inner in (
            (0.0, (0, 1), 2, 6),
            (width - segment, (width - 1, width - 2), width - 3, width - 7),
        ):
            with self.subTest(x=x):
                renderSegmentAt(x)
                for px in outer:
                    self.assertEqual(
                        image.pixelColor(px, bottom), background.pixelColor(px, bottom)
                    )
                self.assertNotEqual(image.pixelColor(corner, bottom), color)
                self.assertNotEqual(
                    image.pixelColor(corner, bottom),
                    background.pixelColor(corner, bottom),
                )
                for y in range(height - 3, height):
                    self.assertEqual(image.pixelColor(inner, y), color)
                self.assertEqual(
                    image.pixelColor(inner, height - 4),
                    background.pixelColor(inner, height - 4),
                )

        # 亮段在中间时是平头：边缘一列三行都是满色，紧挨着的外侧只有轨道色。
        renderSegmentAt(40.0)
        for y in range(height - 3, height):
            self.assertEqual(image.pixelColor(40, y), color)
            self.assertNotEqual(image.pixelColor(39, y), color)
            self.assertNotEqual(image.pixelColor(39, y), background.pixelColor(39, y))

    def testLineProgressUsesUpdatedThemeColor(self):
        button = ActionProgressButton("卸载中")
        self.addCleanup(button.deleteLater)
        button.resize(120, 32)
        button.setEnabled(False)
        button.setLineProgress()
        button._lineOffset = 0.5
        image = QImage(button.size(), QImage.Format.Format_ARGB32)
        originalColor = QColor(qconfig.themeColor.value)
        updatedColor = QColor("#b74291")

        try:
            qconfig.set(qconfig.themeColor, updatedColor, save=False)
            button.render(image)
            self.assertEqual(
                image.pixelColor(button.width() // 2, button.height() - 1),
                updatedColor,
            )
        finally:
            qconfig.set(qconfig.themeColor, originalColor, save=False)

    def testZeroDownloadProgressSpinsOnCardsAndDetails(self):
        app = _apps(1)[0]
        appId = app["id"]
        card = ApplicationCard()
        self.addCleanup(card.deleteLater)
        self.page._downloadJobs[appId] = object()
        self.page._downloadStates[appId] = "下载中"
        self.page._downloadProgress[appId] = 0
        self.page.currentApp = app

        self.page._setCardState(card, app)
        self.page._updateDetailAction()

        buttons = (card.actionButton, self.page.detailAction)
        for button in buttons:
            self.assertFalse(button.spinner.isHidden())
            self.assertTrue(button.ring.isHidden())
            self.assertTrue(button.isEnabled())

        self.page._onDownloadProgress(appId, 1, 100)
        self.page._setCardState(card, app)
        self.page._downloadJobs.pop(appId)
        self.page._downloadStates.pop(appId)

        for button in buttons:
            self.assertTrue(button.spinner.isHidden())
            self.assertFalse(button.ring.isHidden())
            self.assertEqual(button.ring.value(), 1)

    def testUpdateDownloadOffersToCancelTheUpdate(self):
        app = _apps(1)[0] | {"installed": True, "update_available": True}
        appId = app["id"]
        self.page._downloadJobs[appId] = object()
        self.page._downloadStates[appId] = "下载中"
        self.page.currentApp = app

        self.page._updateDetailAction()
        self.page._downloadJobs.pop(appId)
        self.page._downloadStates.pop(appId)

        self.assertEqual(self.page.detailAction.toolTip(), "取消更新")

    def testRerenderReusesVisibleCardsWithoutABlankFrame(self):
        first = _apps(1)
        second = _apps(1)
        second[0]["id"] = 9
        second[0]["name"] = "Updated"
        self.page._renderGrid(self.page.allGrid, first)
        card = self.page.allGrid.itemAtPosition(0, 0).widget()

        self.page._renderGrid(self.page.allGrid, second)

        self.assertIs(self.page.allGrid.itemAtPosition(0, 0).widget(), card)
        self.assertFalse(card.isHidden())
        self.assertEqual(card.appId, 9)
        self.assertEqual(card.titleLabel.text(), "Updated")

    def testRemovedApplicationCardsLeaveTheWidgetTreeImmediately(self):
        self.page._renderGrid(self.page.allGrid, _apps(2))
        removed = self.page.allGrid.itemAt(1).widget()

        self.page._renderGrid(self.page.allGrid, _apps(1))

        self.assertIsNone(removed.parent())
        self.assertNotIn(removed, self.page.findChildren(ApplicationCard))

    def testUnchangedGridWidthDoesNotMoveExistingCardsAgain(self):
        self.page._renderGrid(self.page.allGrid, _apps(3))

        with patch.object(self.page.allGrid, "takeAt") as takeAt:
            self.page._reflowGrid(self.page.allGrid)

        takeAt.assert_not_called()

    def testAdvertisementGlobalFilterOnlyRunsWhilePageIsVisible(self):
        self.assertFalse(self.page._globalAdFilterInstalled)

        self.page.show()
        self.assertTrue(self.page._globalAdFilterInstalled)

        self.page.hide()
        self.assertFalse(self.page._globalAdFilterInstalled)

    def testShutdownStopsAllPendingLayoutTimersAndGlobalFilter(self):
        self.page.show()
        self.page._layoutTimer.start()
        self.page._adSyncTimer.start()

        self.page.shutdown()

        self.assertFalse(self.page._globalAdFilterInstalled)
        self.assertFalse(self.page._layoutTimer.isActive())
        self.assertFalse(self.page._adSyncTimer.isActive())

    def testResponsiveGridUsesThreeColumnsAtDesktopWidth(self):
        apps = _apps(3)
        self.page.resize(1000, 600)
        self.page.show()
        self.qtApp.processEvents()
        self.page._renderGrid(self.page.allGrid, apps)

        self.assertIsInstance(self.page.allGrid.itemAtPosition(0, 2).widget(), ApplicationCard)

    def testCatalogGridsUseFinalColumnCountBeforeFirstPaint(self):
        apps = _apps(3)
        self.page.resize(600, 600)
        self.page._renderGrid(self.page.installedGrid, apps, True)
        self.page._renderGrid(self.page.allGrid, apps)

        self.page.resize(1000, 600)
        self.page.show()

        for layout in (self.page.installedGrid, self.page.allGrid):
            with self.subTest(layout=layout):
                item = layout.itemAtPosition(0, 2)
                self.assertIsNotNone(item)
                self.assertIsInstance(item.widget(), ApplicationCard)

    def testLongDescriptionDoesNotExpandItsGridColumn(self):
        apps = _apps(2)
        apps[1]["description"] = "Ghost Downloader " * 80
        self.page.resize(1400, 700)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.qtApp.processEvents()

        self.page._renderGrid(self.page.allGrid, apps)
        self.qtApp.processEvents()

        widths = [
            self.page.allGrid.itemAtPosition(0, column).widget().width()
            for column in range(2)
        ]
        self.assertLessEqual(max(widths) - min(widths), 2)
        expectedWidth = (self.page.allGridWidget.width() - 24) // 3
        self.assertLessEqual(max(widths), expectedWidth + 6)

    def testDescriptionUsesTwoLinesWithoutRedundantToolTip(self):
        card = ApplicationCard()
        lineHeight = card.descriptionLabel.fontMetrics().lineSpacing()
        card.resize(320, card.height())
        card.setApplication(
            {
                "id": 1,
                "name": "Ghost Downloader",
                "description": "Ghost Downloader " * 30,
            }
        )
        self.qtApp.processEvents()

        self.assertTrue(card.descriptionLabel.wordWrap())
        self.assertGreaterEqual(card.descriptionLabel.minimumHeight(), lineHeight * 2)
        self.assertEqual(card.descriptionLabel.toolTip(), "")
        self.assertEqual(card.titleLabel.toolTip(), "")
        lines = card._descriptionElideFilter.displayLines(card.descriptionLabel)
        self.assertEqual(len(lines), 2)
        self.assertTrue(lines[-1].endswith("…"))
        card.deleteLater()

    def testResponsiveGridUsesTwoAndOneColumnsOnNarrowTouchLayouts(self):
        self.page.resize(700, 600)
        self.page.show()
        self.qtApp.processEvents()
        self.assertEqual(self.page._columnCount(), 2)
        self.page.resize(600, 600)
        self.qtApp.processEvents()
        self.assertEqual(self.page._columnCount(), 1)

    def testHiddenAllPageUsesVisibleContentWidth(self):
        self.page.resize(1000, 800)
        self.page.show()
        self.qtApp.processEvents()

        self.page._renderGrid(self.page.allGrid, _apps(3))

        self.assertIsInstance(
            self.page.allGrid.itemAtPosition(0, 2).widget(),
            ApplicationCard,
        )

    def testCatalogTabsDoNotShareTheDetailAnimationStack(self):
        self.assertEqual(self.page.stack.count(), 2)

    def testNoAdCategoryPivotKeepsItsCompactHeight(self):
        self.page.resize(1000, 800)
        self.page.show()
        self.page._prepareAds()
        self.page._switchCatalogTab(1)
        self.qtApp.processEvents()

        self.assertLessEqual(
            self.page.categoryPivot.height(),
            self.page.categoryPivot.sizeHint().height() + 2,
        )

    def testInstalledContentStartsDirectlyBelowCompactTabs(self):
        apps = _apps(1)
        apps[0]["installed"] = True
        self.page.catalog = apps
        self.page.resize(1000, 800)
        self.page.show()
        self.page._renderInstalled()
        self.qtApp.processEvents()
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()
        titleBottom = self.page.installedTitle.mapTo(
            self.page,
            QPoint(0, self.page.installedTitle.height()),
        ).y()
        cardTop = card.mapTo(self.page, QPoint()).y()
        pivotBottom = self.page.pivot.mapTo(
            self.page, QPoint(0, self.page.pivot.height())
        ).y()
        titleTop = self.page.installedTitle.mapTo(self.page, QPoint()).y()

        self.assertLessEqual(self.page.installedTitle.mapTo(self.page, QPoint()).x(), 16)
        self.assertLessEqual(self.page.pivot.mapTo(self.page, QPoint()).y(), 12)
        self.assertLessEqual(titleTop - pivotBottom, 12)
        self.assertLessEqual(cardTop - titleBottom, 24)

    def testCatalogTabsSlideAndDetailDrillsIn(self):
        self.assertIsInstance(
            self.page.catalogStack,
            HorizontalTransitionStackedWidget,
        )
        self.assertIsInstance(
            self.page.stack,
            DetailTransitionStackedWidget,
        )
        self.assertIsInstance(self.page.stack, DrillInTransitionStackedWidget)

        self.page.resize(900, 600)
        self.page.show()
        animationFinished = QSignalSpy(self.page.stack.aniFinished)
        self.page._showDetail(_apps(1)[0])
        self.assertTrue(animationFinished.wait(1000))

        self.assertTrue(self.page.stack._currentSnapshot.pixmap().isNull())
        self.assertTrue(self.page.stack._nextSnapshot.pixmap().isNull())

    def testRapidCatalogTabReversalEndsOnLatestTab(self):
        self.page.resize(900, 600)
        self.page.show()

        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self.page.pivot.setCurrentItem("installed")
        self.page._switchCatalogTab(0)

        deadline = time.monotonic() + 1
        while (
            self.page.catalogStack.currentWidget() is not self.page.installedScroll
            and time.monotonic() < deadline
        ):
            QTest.qWait(10)
        self.assertIs(
            self.page.catalogStack.currentWidget(), self.page.installedScroll
        )

    def testFirstPageSnapshotAlreadyUsesFinalColumnCount(self):
        # 主窗口切页先把尚未显示的页面缩放到位再截快照；页面若到 showEvent 才按新宽度
        # 重排，过渡里就会先看到一张卡片占满一整行，动画结束才跳成三列。
        apps = _apps(3)
        for app in apps:
            app["installed"] = True
        self.page.catalog = apps
        self.page._renderInstalled()
        self.assertEqual(self.page.installedGrid.property("djcatColumns"), 1)
        host = QWidget()
        self.addCleanup(host.deleteLater)
        hostLayout = QVBoxLayout(host)
        hostLayout.setContentsMargins(0, 0, 0, 0)
        stack = DrillInTransitionStackedWidget(host)
        hostLayout.addWidget(stack)
        stack.addWidget(QWidget())
        lazyPage = QWidget()
        lazyLayout = QVBoxLayout(lazyPage)
        lazyLayout.setContentsMargins(0, 0, 0, 0)
        lazyLayout.addWidget(self.page)
        stack.addWidget(lazyPage)
        host.resize(1200, 800)
        host.show()
        self.qtApp.processEvents()
        finished = QSignalSpy(stack.aniFinished)

        stack.setCurrentWidget(lazyPage)

        self.assertIsInstance(
            self.page.installedGrid.itemAtPosition(0, 2).widget(),
            ApplicationCard,
        )
        snapshot = stack._nextSnapshot.pixmap().toImage().copy()
        self.assertTrue(finished.wait(2000))
        self.qtApp.processEvents()
        settled = lazyPage.grab().toImage()
        self.assertEqual(snapshot.convertToFormat(settled.format()), settled)

    def testDetailDrillInSnapshotMatchesSettledPage(self):
        # 截图时详情页若还没按真实尺寸排好，DrillIn 会把压扁的快照拉满，
        # 结束时真实页面再"啪"地拉长。
        app = _apps(1)[0] | {
            "installed": True,
            "description": "很长的软件简介。" * 40,
            "presets": [
                {
                    "id": index,
                    "title": f"预设 {index}",
                    "description": "固定到主页后执行这个动作",
                    "action": {"type": "program", "target": "app.exe"},
                }
                for index in range(3)
            ],
        }
        self.page.resize(900, 600)
        self.page.show()
        self._settleTransitions()

        self.page._showDetail(app)
        snapshot = self.page.stack._nextSnapshot.pixmap().toImage().copy()
        self._settleTransitions()

        settled = self.page.detail.grab().toImage()
        self.assertEqual(snapshot.convertToFormat(settled.format()), settled)

    def testBackDuringDetailEntryReturnsToCatalog(self):
        self.page.resize(900, 600)
        self.page.show()

        self.page._showDetail(_apps(1)[0])
        self.page._backToOverview()
        self._settleTransitions()

        self.assertIsNone(self.page.currentApp)
        self.assertIs(self.page.stack.currentWidget(), self.page.catalogPage)

    def testDetailNavigationNeverReleasesTouchGesture(self):
        self.page.stack.setAnimationEnabled(False)
        self.page.show()

        # 抓了又放的循环会在 Qt 的手势管理器里留下残留，之后建任意窗口都可能崩。
        # 页面本身不滚动，进出详情既不放掉也不重抓任何手势。
        with patch.object(QScroller, "ungrabGesture") as ungrab, patch.object(
            QScroller, "grabGesture"
        ) as grab:
            for _ in range(3):
                self.page._showDetail(_apps(1)[0])
                self.page._backToOverview()

        ungrab.assert_not_called()
        grab.assert_not_called()
        self.assertTrue(self.page.installedScroll.isTouchGestureGrabbed)

    def testFirstSwitchToAllApplicationsStillSlides(self):
        # 全部应用第一次渲染会让内容变高；整页一个滚动区时，这次变高会把横移当场掐断。
        apps = _apps(12)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.resize(900, 600)
        self.page.show()
        self._settleTransitions()

        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        QTest.qWait(30)

        self.assertEqual(
            self.page.catalogStack._aniGroup.state(),
            QAbstractAnimation.State.Running,
        )

    def testInstalledTabDoesNotScrollThroughAllApplicationsHeight(self):
        apps = _apps(20)
        for app in apps:
            app["recommended"] = True
        apps[0]["installed"] = True
        self.page.catalog = apps
        self.page.resize(900, 600)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self._settleTransitions()
        self.assertGreater(self.page.allScroll.verticalScrollBar().maximum(), 0)

        self.page.pivot.setCurrentItem("installed")
        self.page._switchCatalogTab(0)
        self._settleTransitions()

        self.assertEqual(self.page.installedScroll.verticalScrollBar().maximum(), 0)

    def testEachCatalogTabRemembersItsScrollPosition(self):
        apps = _apps(20)
        for index, app in enumerate(apps):
            app["recommended"] = True
            app["installed"] = index < 12
        self.page.catalog = apps
        self.page.resize(700, 420)
        self.page.show()
        self.page._renderInstalled()
        self._settleTransitions()
        installedBar = self.page.installedScroll.verticalScrollBar()
        allBar = self.page.allScroll.verticalScrollBar()
        installedBar.setValue(100)

        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self._settleTransitions()
        allBar.setValue(200)
        self.page.pivot.setCurrentItem("installed")
        self.page._switchCatalogTab(0)
        self._settleTransitions()

        self.assertEqual(installedBar.value(), 100)
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self._settleTransitions()
        self.assertEqual(allBar.value(), 200)

    def testPageChangeSlidesGrid(self):
        self.page.catalog = _apps(14)
        self.page.resize(900, 600)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self.page.categoryPivot.setCurrentItem("all")
        self.page._switchCategory(1)
        self._settleTransitions()

        scrollBar = self.page.allScroll.verticalScrollBar()
        scrollBar.setValue(scrollBar.maximum())
        self.assertGreater(scrollBar.value(), self.page.categoryPivot.y())

        self.page._changePage(1)

        self.assertTrue(self.page.allGridSlide.isRunning())
        self.assertTrue(self.page.allGridWidget.isHidden())
        self._settleTransitions()
        self.assertEqual(self.page._currentPage, 1)
        self.assertEqual(self.page.allGrid.count(), 6)
        self.assertTrue(self.page.allGridWidget.isVisible())
        self.assertEqual(scrollBar.value(), self.page.categoryPivot.y())

    def testAllApplicationsEmptyStateOffersRetryAfterLoadFailure(self):
        self.page._catalogLoaded = False
        self.page.resize(900, 600)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)

        with patch.object(self.page, "_loadCatalog") as loadCatalog:
            self.page._onCatalogLoaded({}, {}, "无法连接服务器")
            self.assertFalse(self.page.allEmpty.isHidden())
            self.assertEqual(self.page.allEmpty.titleLabel.text(), "应用目录加载失败")
            self.assertEqual(self.page.allEmpty.actionButton.text(), "重试")
            self.assertTrue(self.page.pagerBar.isHidden())
            self.page.allEmpty.actionButton.click()

        loadCatalog.assert_called_once_with()

    def testAllApplicationsEmptyStateWhileLoadingHasNoAction(self):
        self.page._catalogLoaded = False
        self.page._catalogLoading = True
        self.page._renderAll()

        self.assertFalse(self.page.allEmpty.isHidden())
        self.assertEqual(self.page.allEmpty.titleLabel.text(), "正在加载应用目录")
        self.assertTrue(self.page.allEmpty.actionButton.isHidden())

    def testAllApplicationsSearchEmptyStateClearsSearch(self):
        apps = _apps(3)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self.page.setSearchText("not-found")

        self.assertFalse(self.page.allEmpty.isHidden())
        self.assertEqual(self.page.allEmpty.titleLabel.text(), "未找到匹配的应用")
        self.page.allEmpty.actionButton.click()

        self.assertEqual(self.page.searchText, "")
        self.assertTrue(self.page.allEmpty.isHidden())

    def testEmptyRecommendationsPointToAllApplications(self):
        self.page.catalog = _apps(2)
        self.page._renderAll()

        self.assertEqual(self.page.allEmpty.titleLabel.text(), "暂无推荐应用")
        self.page.allEmpty.actionButton.click()
        self._settleTransitions()

        self.assertEqual(self.page.categoryPivot.currentRouteKey(), "all")
        self.assertTrue(self.page.allEmpty.isHidden())
        self.assertEqual(self.page.allGrid.count(), 2)

    def testRepeatedDetailNavigationReleasesTransientPresetWidgets(self):
        app = _apps(1)[0] | {
            "installed": True,
            "presets": [
                {
                    "id": index,
                    "title": f"Preset {index}",
                    "description": "Description",
                    "action": {"type": "program", "target": "app.exe"},
                }
                for index in range(8)
            ],
        }
        self.page.stack.setAnimationEnabled(False)
        self.page.show()

        def cycle():
            self.page._showDetail(app)
            self.page._backToOverview()
            QApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
            self.qtApp.processEvents()

        cycle()
        baseline = len(self.page.findChildren(QWidget))
        for _ in range(20):
            cycle()

        self.assertLessEqual(len(self.page.findChildren(QWidget)), baseline + 2)

    def testDetailContentIsReadyBeforeThePageSwitch(self):
        app = _apps(1)[0]
        app["name"] = "Fresh application"
        observed = []

        with patch.object(
            self.page.stack,
            "setCurrentWidget",
            side_effect=lambda _widget, **_kwargs: observed.append(
                self.page.detailName.text()
            ),
        ):
            self.page._showDetail(app)

        self.assertEqual(observed, ["Fresh application"])

    def testDetailColumnsScrollIndependentlyAndUseOnePresetGroup(self):
        app = _apps(1)[0] | {
            "installed": True,
            "description": "很长的软件简介。" * 120,
            "presets": [
                {
                    "id": index,
                    "title": f"预设 {index}",
                    "description": "固定到主页后执行这个动作",
                    "action": {"type": "program", "target": "app.exe"},
                }
                for index in range(12)
            ],
        }
        self.page.resize(900, 420)
        self.page.show()
        self.page._showDetail(app)
        # 详情页是滑入的；过渡没走完时触点下面是过渡快照，不是预设卡片。
        firstCard = self.page.presetCards.itemAt(0).widget()
        deadline = time.monotonic() + 5
        while time.monotonic() < deadline:
            QTest.qWait(10)
            under = QApplication.widgetAt(firstCard.mapToGlobal(firstCard.rect().center()))
            if under is not None and (under is firstCard or firstCard.isAncestorOf(under)):
                break

        self.assertIsInstance(self.page.detailLeftScroll, ScrollArea)
        self.assertIsInstance(self.page.presetScroll, ScrollArea)
        self.assertIsNot(
            self.page.detailLeftScroll.verticalScrollBar(),
            self.page.presetScroll.verticalScrollBar(),
        )
        for scrollArea in (self.page.detailLeftScroll, self.page.presetScroll):
            self.assertGreater(
                QScroller.grabbedGesture(scrollArea.viewport()).value,
                0,
            )
            self.assertGreater(scrollArea.verticalScrollBar().maximum(), 0)
        catalogScroll = self.page.installedScroll.verticalScrollBar()
        leftScroll = self.page.detailLeftScroll.verticalScrollBar()
        rightScroll = self.page.presetScroll.verticalScrollBar()
        device = QTest.createTouchDevice(QInputDevice.DeviceType.TouchScreen)
        touchTarget = self.page.presetCards.itemAt(0).widget()
        start = touchTarget.rect().center()
        end = start + QPoint(0, -80)

        QTest.touchEvent(touchTarget, device).press(
            0, start, touchTarget
        ).commit()
        self.qtApp.processEvents()
        # 像真手指一样分几步移动，再等 QScroller 在自己的节拍里把拖动应用到滚动条；
        # 只合成一次大跨度移动、固定等 100 ms，机器一忙就会在拖动生效前松手。
        for step in range(1, 5):
            QTest.touchEvent(touchTarget, device).move(
                0, start + (end - start) * step / 4, touchTarget
            ).commit()
            QTest.qWait(20)
        deadline = time.monotonic() + 2
        while rightScroll.value() == 0 and time.monotonic() < deadline:
            QTest.qWait(10)
        QTest.touchEvent(touchTarget, device).release(
            0, end, touchTarget
        ).commit()
        QTest.qWait(200)

        self.assertGreater(rightScroll.value(), 0)
        self.assertEqual(leftScroll.value(), 0)
        self.assertEqual(catalogScroll.value(), 0)
        self.assertIsInstance(self.page.presetGroup, CardWidget)
        self.assertFalse(
            any(
                label.text() == "可用卡片"
                for label in self.page.presetGroup.findChildren(QLabel)
            )
        )
        self.assertEqual(
            len(self.page.presetGroup.findChildren(ToggleToolButton)),
            len(app["presets"]),
        )
        self.assertIs(self.page.presetTitle.parentWidget(), self.page.presetGroup)
        self.assertIs(
            self.page.presetHeaderDivider.parentWidget(), self.page.presetGroup
        )
        for index in range(self.page.presetCards.count()):
            self.assertIsInstance(
                self.page.presetCards.itemAt(index).widget(), CardWidget
            )

        self.page._backToOverview()

    def testAdvertisementCopyAndDetailBackButtonUseCompactGeometry(self):
        margins = self.page.adOverlay.layout().contentsMargins()

        self.assertEqual(margins.left(), 20)
        self.assertEqual(margins.right(), 20)
        self.assertLess(self.page.detailBackButton.height(), 36)
        self.assertLess(
            self.page.detailBackButton.minimumHeight(),
            self.page.detailBackButton.maximumHeight(),
        )

    def testDetailPresetCanBeOpenedWithInstalledAction(self):
        catalogAction = {"type": "program", "target": "new.exe"}
        installedAction = {"type": "program", "target": "current.exe"}
        app = _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "presets": [
                {
                    "id": 11,
                    "title": "静默启动",
                    "description": "使用本机版本的预设",
                    "action": catalogAction,
                }
            ],
            "installed_presets": [
                {
                    "id": 11,
                    "title": "静默启动",
                    "action": installedAction,
                }
            ],
        }
        installed = SimpleNamespace(
            metadata={"presets": app["installed_presets"]}
        )
        self.page.store.installed = Mock(return_value={7: installed})
        self.page.store.executeAction = Mock()

        self.page._renderPresets(app)
        openButton = next(
            button
            for button in self.page.presetGroup.findChildren(PushButton)
            if button.text() == "打开"
        )

        self.assertLess(openButton.height(), 40)
        self.assertLess(openButton.minimumHeight(), openButton.maximumHeight())
        self.assertTrue(openButton.isEnabled())
        openButton.click()
        self._waitForLaunch()
        self.page.store.executeAction.assert_called_once_with(
            installed, installedAction
        )

    def testDetailPresetOpensTheCatalogLinkOverTheInstalledOne(self):
        catalogAction = {"type": "url", "target": "https://example.test/new"}
        installedAction = {"type": "url", "target": "https://example.test/old"}
        app = _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "presets": [{"id": 11, "title": "打开主页", "action": catalogAction}],
            "installed_presets": [
                {"id": 11, "title": "打开主页", "action": installedAction}
            ],
        }
        installed = SimpleNamespace(metadata={"presets": app["installed_presets"]})
        self.page.store.installed = Mock(return_value={7: installed})
        self.page.store.executeAction = Mock()

        self.page._renderPresets(app)
        next(
            button
            for button in self.page.presetGroup.findChildren(PushButton)
            if button.text() == "打开"
        ).click()
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(
            installed, catalogAction
        )

    def testDetailPresetOpenIsDisabledUntilInstalledPresetExists(self):
        app = _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "presets": [
                {
                    "id": 11,
                    "title": "新版预设",
                    "description": "需要更新后使用",
                    "action": {"type": "program", "target": "new.exe"},
                }
            ],
            "installed_presets": [],
        }

        self.page._renderPresets(app)
        openButton = next(
            button
            for button in self.page.presetGroup.findChildren(PushButton)
            if button.text() == "打开"
        )

        self.assertFalse(openButton.isEnabled())

    def testCatalogUriPresetCanOpenBeforeInstalledManifestRefresh(self):
        action = {"type": "uri", "target": "classisland://app/class-swap"}
        app = _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "presets": [
                {
                    "id": 11,
                    "title": "换课",
                    "description": "打开换课界面",
                    "action": action,
                }
            ],
            "installed_presets": [],
        }
        installed = SimpleNamespace(metadata={"presets": []})
        self.page.store.installed = Mock(return_value={7: installed})
        self.page.store.executeAction = Mock()

        self.page._renderPresets(app)
        openButton = next(
            button
            for button in self.page.presetGroup.findChildren(PushButton)
            if button.text() == "打开"
        )

        self.assertTrue(openButton.isEnabled())
        openButton.click()
        self._waitForLaunch()
        self.page.store.executeAction.assert_called_once_with(installed, action)

    def testCatalogPresetRejectsUnapprovedUriScheme(self):
        app = _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "presets": [
                {
                    "id": 11,
                    "title": "未知协议",
                    "description": "不应从实时目录直接执行",
                    "action": {
                        "type": "uri",
                        "target": "arbitrary-handler://payload",
                    },
                }
            ],
            "installed_presets": [],
        }

        self.page._renderPresets(app)
        openButton = next(
            button
            for button in self.page.presetGroup.findChildren(PushButton)
            if button.text() == "打开"
        )

        self.assertFalse(openButton.isEnabled())

    def _presetApp(self):
        action = {"type": "program", "target": "preset.exe"}
        return _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "open_action": {"type": "program", "target": "app.exe"},
            "presets": [
                {"id": 11, "title": "预设", "description": "", "action": action}
            ],
            "installed_presets": [{"id": 11, "title": "预设", "action": action}],
        }, action

    def testPresetOpenRunsOutsideTheGuiThreadAndSharesLaunchState(self):
        # 预设和"打开"一样是一次启动：不在界面线程上建进程，并与卡片、详情按钮
        # 共用"打开中"，连点不会再起第二次。
        app, action = self._presetApp()
        installed = SimpleNamespace(metadata={"presets": app["installed_presets"]})
        started = threading.Event()
        release = threading.Event()

        def execute(*_args):
            started.set()
            release.wait(1)

        self.page.store.installed = Mock(return_value={7: installed})
        self.page.store.executeAction = Mock(side_effect=execute)
        self.page._renderGrid(self.page.installedGrid, [app], True)
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()
        self.page.currentApp = app
        self.page._renderPresets(app)
        openButton = next(
            button
            for button in self.page.presetGroup.findChildren(PushButton)
            if button.text() == "打开"
        )
        try:
            before = time.monotonic()
            openButton.click()
            self.assertLess(time.monotonic() - before, 0.2)
            self.assertTrue(started.wait(1))

            self.assertEqual(card.actionButton.text(), "打开中")
            self.assertEqual(self.page.detailAction.text(), "打开中")
            self.assertFalse(openButton.isEnabled())
            self.page._openPreset(app, app["presets"][0])
            self.page._onAppAction(app)
        finally:
            release.set()
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(installed, action)
        self.assertEqual(card.actionButton.text(), "打开")
        self.assertTrue(openButton.isEnabled())

    def testPresetOpenFailureIsReportedAsPresetError(self):
        app, _action = self._presetApp()
        self.page.store.installed = Mock(return_value={})
        self.page.store.executeAction = Mock()

        with patch.object(InfoBar, "error") as error:
            self.page._openPreset(app, app["presets"][0])
            self._waitForLaunch()

        self.page.store.executeAction.assert_not_called()
        self.assertEqual(error.call_args.args[:2], ("无法打开预设", "请先安装应用后再打开预设。"))

    def testPresetPinAsksToInstallBeforeUpdate(self):
        app, _action = self._presetApp()
        app = app | {"installed": False, "installed_presets": []}

        self.page._renderPresets(app)

        pin = self.page.presetGroup.findChildren(ToggleToolButton)[0]
        self.assertFalse(pin.isEnabled())
        self.assertEqual(pin.accessibleName(), "请先安装应用")

    def testCatalogRefreshKeepsDetailScrollPosition(self):
        app = _apps(1)[0] | {
            "id": 7,
            "installed": True,
            "description": "很长的软件简介。" * 120,
            "presets": [
                {
                    "id": index,
                    "title": f"预设 {index}",
                    "description": "固定到主页后执行这个动作",
                    "action": {"type": "program", "target": "app.exe"},
                }
                for index in range(12)
            ],
        }
        self.page.catalog = [app]
        self.page.resize(900, 420)
        self.page.show()
        self.page._showDetail(app)
        self._settleTransitions()
        leftBar = self.page.detailLeftScroll.verticalScrollBar()
        presetBar = self.page.presetScroll.verticalScrollBar()
        leftBar.setValue(60)
        presetBar.setValue(80)

        self.page._onCatalogLoaded({"apps": [app], "ads": []}, {}, "")
        self.qtApp.processEvents()

        self.assertIs(self.page.stack.currentWidget(), self.page.detail)
        self.assertEqual(leftBar.value(), 60)
        self.assertEqual(presetBar.value(), 80)

    def testShortLastPagePagerGlidesUpUnderItsCards(self):
        """Reserving a full page kept the pager far below a short last page.

        Single column, two cards on the last page left four empty rows. The space
        the grid keeps now eases to the new height during the slide instead.
        """
        self.page.catalog = _apps(8)
        self.page.resize(1000, 700)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self.page.categoryPivot.setCurrentItem("all")
        self.page._switchCategory(1)
        self._settleTransitions()
        allLayout = self.page.allPage.layout()
        grid = self.page.allGridWidget
        fullHeight = grid.height()
        fullPagerTop = self.page.pagerBar.y()

        self.page._changePage(1)
        slide = self.page.allGridSlide
        slide._group.pause()
        allLayout.activate()
        # 横移开始时分页条不先跳。
        self.assertEqual(self.page.pagerBar.y(), fullPagerTop)

        slide._group.setCurrentTime(SLIDE_DURATION_MS // 2)
        allLayout.activate()
        midHeight = grid.height()
        midPagerTop = self.page.pagerBar.y()
        self.assertLess(midPagerTop, fullPagerTop)
        for label in slide._labels:
            self.assertEqual(label.height(), midHeight)

        # 途中反向：从当前高度接着走。
        self.page._changePage(-1)
        slide._group.pause()
        allLayout.activate()
        self.assertEqual(grid.height(), midHeight)
        self.assertEqual(self.page.pagerBar.y(), midPagerTop)
        slide._group.resume()
        self._settleTransitions()
        self.assertEqual(grid.height(), fullHeight)

        self.page._changePage(1)
        self._settleTransitions()
        allLayout.activate()
        self.assertEqual(self.page.allGrid.count(), 2)
        self.assertLess(grid.height(), fullHeight)
        self.assertEqual(grid.minimumHeight(), 0)
        self.assertEqual(
            self.page.pagerBar.y(),
            grid.geometry().bottom() + 1 + allLayout.spacing(),
        )

    def testDownloadRetryNamesTheApplication(self):
        with patch.object(InfoBar, "warning") as warning:
            self.page._downloadRetrySignal.emit("Ghost Downloader", "连接超时")
            self.qtApp.processEvents()

        self.assertEqual(
            warning.call_args.args[:2],
            ("Ghost Downloader 下载重试", "连接超时"),
        )

    def testDetailHidesCatalogRefreshButton(self):
        self.page.stack.setAnimationEnabled(False)
        self.page.show()
        self.page._showDetail(_apps(1)[0])
        self.qtApp.processEvents()

        self.assertFalse(self.page.refreshButton.isVisible())
        self.assertFalse(self.page.checkUpdatesButton.isVisible())

        self.page._backToOverview()
        self.qtApp.processEvents()
        self.assertTrue(self.page.refreshButton.isVisible())

    def testDownloadCountIsShownOnlyOnAllApplicationCards(self):
        app = _apps(1)[0] | {"download_count": 1234}

        self.page._renderGrid(self.page.allGrid, [app])
        allCard = self.page.allGrid.itemAtPosition(0, 0).widget()
        self.assertEqual(allCard.downloadCountLabel.text(), "已下载 1,234 次")
        self.assertFalse(allCard.downloadCountLabel.isHidden())

        self.page._renderGrid(self.page.installedGrid, [app], True)
        installedCard = self.page.installedGrid.itemAtPosition(0, 0).widget()
        self.assertTrue(installedCard.downloadCountLabel.isHidden())

    def testInvalidDownloadCountFallsBackToZero(self):
        card = ApplicationCard()
        self.addCleanup(card.deleteLater)

        card.setApplication(_apps(1)[0] | {"download_count": "unknown"})

        self.assertEqual(card.downloadCountLabel.text(), "已下载 0 次")

    def testCardDragDoesNotOpenDetail(self):
        card = ApplicationCard()
        card.resize(320, 156)
        card.show()
        clicks = []
        card.clicked.connect(lambda: clicks.append(True))
        start = card.rect().center()
        end = start + QPoint(QApplication.startDragDistance() + 1, 0)

        QTest.mousePress(card, Qt.MouseButton.LeftButton, pos=start)
        QTest.mouseMove(card, end)
        QTest.mouseRelease(card, Qt.MouseButton.LeftButton, pos=end)

        self.assertEqual(clicks, [])
        card.deleteLater()

    def testTouchScrollStartingOnCardDoesNotOpenDetail(self):
        apps = _apps(12)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.resize(500, 300)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._renderAll()
        QTest.qWait(20)
        self.page._showDetail(apps[0])
        self.page._backToOverview()
        self._settleTransitions()
        scrollBar = self.page.allScroll.verticalScrollBar()
        self.assertGreater(scrollBar.maximum(), 0)
        card = self.page.allGrid.itemAtPosition(0, 0).widget()
        clicks = []
        card.clicked.connect(lambda: clicks.append(True))
        device = QTest.createTouchDevice(QInputDevice.DeviceType.TouchScreen)
        start = card.rect().center()
        end = start + QPoint(0, -80)

        QTest.touchEvent(card, device).press(0, start, card).commit()
        self.qtApp.processEvents()
        QTest.touchEvent(card, device).move(0, end, card).commit()
        QTest.qWait(100)
        QTest.touchEvent(card, device).release(0, end, card).commit()
        QTest.qWait(200)

        self.assertGreater(scrollBar.value(), 0)
        self.assertEqual(clicks, [])

    def testCardButtonsKeepTouchFriendlyTargets(self):
        card = ApplicationCard()
        card.resize(331, card.height())
        card.setState("打开", removable=True, pinnable=True)
        card.show()
        self.qtApp.processEvents()

        self.assertLess(card.actionButton.height(), 40)
        # 卸载按钮与「打开」同高，「已安装」与「全部应用」的主按钮因此也在同一高度；宽度留够触控。
        self.assertEqual(card.removeButton.geometry().top(), card.actionButton.geometry().top())
        self.assertEqual(card.removeButton.height(), card.actionButton.height())
        self.assertGreaterEqual(card.removeButton.width(), 40)
        self.assertLess(card.pinButton.sizeHint().width(), 40)
        self.assertLess(card.pinButton.sizeHint().height(), 40)
        self.assertLess(card.pinButton.minimumHeight(), card.pinButton.maximumHeight())
        for button in (self.page.adPrevious, self.page.adNext):
            self.assertLess(button.sizeHint().height(), 40)
        card.deleteLater()

    def testInstalledApplicationCanBePinnedDirectlyFromItsCard(self):
        app = _apps(1)[0] | {
            "id": 1,
            "name": "Ghost Downloader",
            "description": "下载工具",
            "installed": True,
            "install_dir": "ghost-downloader",
            "icon_url": "https://example.test/icon.png",
            "open_action": {"type": "program", "target": "ghost.exe"},
        }
        item = cfg.pinnedHomeCards
        oldValue = item.value

        def setConfig(configItem, value):
            setattr(configItem, "_ConfigItem__value", value)

        setattr(item, "_ConfigItem__value", [])
        try:
            with patch.object(cfg, "set", side_effect=setConfig):
                self.page._renderGrid(self.page.installedGrid, [app], True)
                card = self.page.installedGrid.itemAtPosition(0, 0).widget()

                self.assertFalse(card.pinButton.isHidden())
                self.assertTrue(card.pinButton.isEnabled())
                card.pinButton.click()

                pinned = cfg.pinnedHomeCards.value
                self.assertEqual(len(pinned), 1)
                self.assertEqual(pinned[0]["preset_id"], 0)
                self.assertEqual(pinned[0]["title"], app["name"])
                self.assertEqual(pinned[0]["description"], app["description"])
                self.assertEqual(pinned[0]["action"], app["open_action"])
                self.assertTrue(card.pinButton.isChecked())

                setattr(item, "_ConfigItem__value", [])
                item.valueChanged.emit([])
                self.assertFalse(card.pinButton.isChecked())

                card.pinButton.click()
                self.assertEqual(len(cfg.pinnedHomeCards.value), 1)
                card.pinButton.click()
                self.assertEqual(cfg.pinnedHomeCards.value, [])
        finally:
            setattr(item, "_ConfigItem__value", oldValue)

    def testInstalledApplicationWithoutOpenActionCannotBePinned(self):
        app = _apps(1)[0] | {
            "id": 1,
            "installed": True,
            "open_action": {"type": "program", "target": "catalog.exe"},
            "installed_open_action": None,
        }

        self.page._renderGrid(self.page.installedGrid, [app], True)
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()

        self.assertFalse(card.pinButton.isHidden())
        self.assertFalse(card.pinButton.isEnabled())
        self.assertEqual(card.actionButton.text(), "未配置打开动作")
        self.assertFalse(card.actionButton.isEnabled())
        self.assertTrue(card.removeButton.isEnabled())

        self.page.currentApp = app
        self.page._updateDetailAction()
        self.assertEqual(self.page.detailAction.text(), "未配置打开动作")
        self.assertFalse(self.page.detailAction.isEnabled())

    def testDetailDownloadUsesValidatedArchitectureFlag(self):
        app = _apps(1)[0] | {
            "id": 1,
            "installed": False,
            "architecture_supported": False,
            "packages": {self.page.store.architecture: {"enabled": True}},
        }

        self.page.currentApp = app
        self.page._updateDetailAction()

        self.assertEqual(self.page.detailAction.text(), "不支持")
        self.assertFalse(self.page.detailAction.isEnabled())

    def testInstalledActionUsesLocalManifestInsteadOfNewCatalogAction(self):
        installed = object()
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        app = _apps(1)[0] | {
            "id": 1,
            "installed": True,
            "open_action": {"type": "program", "target": "new.exe"},
        }

        self.page._onAppAction(app)
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(installed)

    def testApplicationLaunchRunsOutsideGuiThreadAndRestoresButtons(self):
        app = _apps(1)[0] | {
            "installed": True,
            "open_action": {"type": "program", "target": "demo.exe"},
        }
        installed = object()
        started = threading.Event()
        release = threading.Event()
        self.page.store.installed = Mock(return_value={0: installed})

        def execute(value):
            self.assertIs(value, installed)
            started.set()
            release.wait(1)

        self.page.store.executeAction = Mock(side_effect=execute)
        self.page._renderGrid(self.page.installedGrid, [app], True)
        self.page._renderGrid(self.page.allGrid, [app])
        self.page.currentApp = app
        self.page._updateDetailAction()
        installedCard = self.page.installedGrid.itemAtPosition(0, 0).widget()
        allCard = self.page.allGrid.itemAtPosition(0, 0).widget()
        guiCallback = []

        try:
            QTimer.singleShot(0, lambda: guiCallback.append(True))
            before = time.monotonic()
            self.page._onAppAction(app)

            self.assertLess(time.monotonic() - before, 0.2)
            self.assertTrue(started.wait(1))
            QTest.qWait(20)
            self.assertEqual(guiCallback, [True])
            for button in (
                installedCard.actionButton,
                allCard.actionButton,
                self.page.detailAction,
            ):
                self.assertEqual(button.text(), "打开中")
                self.assertFalse(button.isEnabled())
                self.assertTrue(button._lineShown)
                self.assertTrue(button._lineTimer.isActive())
            self.assertFalse(installedCard.removeButton.isEnabled())

            self.page._onAppAction(app)
            self.page.store.executeAction.assert_called_once_with(installed)

            release.set()
            self._waitForLaunch()

            for button in (
                installedCard.actionButton,
                allCard.actionButton,
                self.page.detailAction,
            ):
                self.assertEqual(button.text(), "打开")
                self.assertTrue(button.isEnabled())
                self.assertFalse(button._lineShown)
                self.assertFalse(button._lineTimer.isActive())
            self.assertTrue(installedCard.removeButton.isEnabled())
            self.assertNotIn(app["id"], self.page._downloadStates)
        finally:
            release.set()

    def testApplicationLaunchFailureRestoresButtons(self):
        app = _apps(1)[0] | {
            "installed": True,
            "open_action": {"type": "program", "target": "demo.exe"},
        }
        self.page.store.installed = Mock(return_value={0: object()})
        self.page.store.executeAction = Mock(side_effect=OSError("启动失败"))
        self.page._renderGrid(self.page.installedGrid, [app], True)
        self.page.currentApp = app
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()

        with patch.object(InfoBar, "error") as showError:
            self.page._onAppAction(app)
            self._waitForLaunch()

        showError.assert_called_once()
        self.assertEqual(card.actionButton.text(), "打开")
        self.assertTrue(card.actionButton.isEnabled())
        self.assertFalse(card.actionButton._lineShown)
        self.assertEqual(self.page.detailAction.text(), "打开")
        self.assertTrue(self.page.detailAction.isEnabled())
        self.assertFalse(self.page.detailAction._lineShown)
        self.assertNotIn(app["id"], self.page._downloadStates)

    def testDecliningUacRestoresButtonsWithoutError(self):
        app = _apps(1)[0] | {
            "installed": True,
            "open_action": {"type": "program", "target": "demo.exe"},
        }
        self.page.store.installed = Mock(return_value={0: object()})
        self.page.store.executeAction = Mock(
            side_effect=ApplicationLaunchCanceled("已取消打开")
        )
        self.page._renderGrid(self.page.installedGrid, [app], True)
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()

        with patch.object(InfoBar, "error") as showError:
            self.page._onAppAction(app)
            self._waitForLaunch()

        showError.assert_not_called()
        self.assertEqual(card.actionButton.text(), "打开")
        self.assertTrue(card.actionButton.isEnabled())
        self.assertNotIn(app["id"], self.page._launching)

    def testApplicationLaunchThreadFailureRestoresButtons(self):
        app = _apps(1)[0] | {
            "installed": True,
            "open_action": {"type": "program", "target": "demo.exe"},
        }
        self.page.store.installed = Mock()
        self.page._renderGrid(self.page.installedGrid, [app], True)
        self.page.currentApp = app
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()

        with patch(
            "app.view.pages.app_store_page.threading.Thread",
            side_effect=RuntimeError("thread construction failed"),
        ), patch.object(InfoBar, "error") as showError:
            self.page._onAppAction(app)

        showError.assert_called_once()
        self.page.store.installed.assert_not_called()
        self.assertFalse(self.page._launching)
        self.assertFalse(self.page._fileOperationThreads)
        self.assertNotIn(app["id"], self.page._downloadStates)
        self.assertEqual(card.actionButton.text(), "打开")
        self.assertTrue(card.actionButton.isEnabled())
        self.assertFalse(card.actionButton._lineShown)
        self.assertTrue(self.page.detailAction.isEnabled())
        self.assertFalse(self.page.detailAction._lineShown)

    def testApplicationLaunchThreadStartFailureRestoresButtons(self):
        app = _apps(1)[0] | {
            "installed": True,
            "open_action": {"type": "program", "target": "demo.exe"},
        }
        thread = Mock()
        thread.start.side_effect = RuntimeError("thread start failed")

        with patch(
            "app.view.pages.app_store_page.threading.Thread",
            return_value=thread,
        ), patch.object(InfoBar, "error") as showError:
            self.page._onAppAction(app)

        showError.assert_called_once()
        self.assertFalse(self.page._launching)
        self.assertFalse(self.page._fileOperationThreads)
        self.assertNotIn(app["id"], self.page._downloadStates)

    def testUpdateButtonRulesFollowInstalledAllAndDetailContexts(self):
        installed = object()
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        app = _apps(1)[0] | {
            "id": 1,
            "installed": True,
            "update_available": True,
            "open_action": {"type": "program", "target": "demo.exe"},
            "installed_open_action": {"type": "program", "target": "demo.exe"},
        }

        self.page._renderGrid(self.page.installedGrid, [app], True)
        installedCard = self.page.installedGrid.itemAtPosition(0, 0).widget()
        self.assertEqual(installedCard.actionButton.text(), "更新")

        self.page._renderGrid(self.page.allGrid, [app])
        allCard = self.page.allGrid.itemAtPosition(0, 0).widget()
        self.assertEqual(allCard.actionButton.text(), "打开")
        self.page._onAppAction(app, allowUpdate=False)
        self._waitForLaunch()
        self.page.store.executeAction.assert_called_once_with(installed)

        self.page.currentApp = app
        self.page._updateDetailAction()
        self.assertEqual(self.page.detailAction.text(), "更新")

    def testInstallSpinsWithoutStopSquareAndUninstallUsesLine(self):
        app = _apps(1)[0]
        appId = app["id"]
        card = ApplicationCard()
        self.addCleanup(card.deleteLater)

        self.page._installing.add(appId)
        self.page._downloadStates[appId] = "安装中"
        self.page._setCardState(card, app)
        button = card.actionButton
        self.assertFalse(button.spinner.isHidden())
        self.assertFalse(button._cancellable)
        self.assertTrue(button.isEnabled())
        self.assertEqual(button.text(), "")
        self.assertEqual(button.toolTip(), "安装中")
        self.assertFalse(button._lineTimer.isActive())

        self.page._installing.clear()
        self.page._uninstalling.add(appId)
        self.page._downloadStates[appId] = "卸载中"
        self.page._setCardState(card, app)
        self.page.currentApp = app
        self.page._updateDetailAction()
        self.page._uninstalling.clear()
        self.page._downloadStates.clear()

        for button in (card.actionButton, self.page.detailAction):
            self.assertTrue(button.spinner.isHidden())
            self.assertTrue(button._lineTimer.isActive())
            self.assertEqual(button.text(), "卸载中")
            self.assertFalse(button.isEnabled())

    def testClickDuringInstallDoesNothing(self):
        app = _apps(1)[0]
        self.page._installing.add(app["id"])
        self.page._downloadStates[app["id"]] = "安装中"
        self.page.store.downloadSlots = Mock()

        with patch(
            "app.view.pages.app_store_page.downloadWorker"
        ) as worker, patch.object(self.page, "_startLaunch") as launch:
            self.page._onAppAction(app)
        self.page._installing.clear()
        self.page._downloadStates.clear()

        worker.assert_not_called()
        launch.assert_not_called()
        self.page.store.downloadSlots.acquire.assert_not_called()

    def testClickingDownloadingActionCancelsSilently(self):
        app = _apps(1)[0]
        appId = app["id"]
        self.page._allAppsForPage = lambda: [app]
        self.page._renderAll()
        card = self.page.allGrid.itemAtPosition(0, 0).widget()
        button = card.actionButton
        worker = _DownloadWorker()
        self.page.store.downloadSlots = Mock()

        with patch(
            "app.view.pages.app_store_page.downloadWorker",
            return_value=worker,
        ), patch.object(InfoBar, "error") as showError, patch.object(
            InfoBar, "warning"
        ) as showWarning:
            button.click()
            self.assertIn(appId, self.page._downloadJobs)
            self.assertEqual(button.toolTip(), "取消下载")

            button.click()
            worker.cancel.assert_called_once_with()
            self.assertIn(appId, self.page._downloadJobs)

            worker.finished.emit("", "", True)

        showError.assert_not_called()
        showWarning.assert_not_called()
        self.page.store.downloadSlots.acquire.assert_called_once_with()
        self.page.store.downloadSlots.release.assert_called_once_with()
        self.assertNotIn(appId, self.page._downloadJobs)
        self.assertNotIn(appId, self.page._downloadStates)
        self.assertEqual(button.text(), "下载")
        self.assertTrue(button.isEnabled())
        self.assertTrue(button.ring.isHidden())
        self.assertTrue(button.spinner.isHidden())
        self.assertEqual(button.toolTip(), "")

    def testDirectPinnedCardUsesLocalManifestAction(self):
        installed = object()
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}

        self.page.executePinnedCard(
            {
                "app_id": 1,
                "preset_id": 0,
                "title": "Ghost Downloader",
                "description": "下载工具",
                "action": {"type": "program", "target": "new.exe"},
            }
        )
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(installed)

    def testPinnedCardPropagatesActionFailure(self):
        installed = object()
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page.store.executeAction.return_value = False

        failed = QSignalSpy(self.page.pinnedCardFailed)

        self.page.executePinnedCard(
            {
                "app_id": 1,
                "preset_id": 0,
                "title": "Ghost Downloader",
                "description": "下载工具",
                "action": {"type": "url", "target": "https://example.test"},
            }
        )
        self._waitForLaunch()

        self.assertEqual(failed.count(), 1)

    def testDecliningUacFromPinnedCardNeitherWarnsNorShowsMainWindow(self):
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: object()}
        self.page.store.executeAction.side_effect = ApplicationLaunchCanceled(
            "已取消打开"
        )
        failed = QSignalSpy(self.page.pinnedCardFailed)

        with patch.object(self.page, "_showPinnedCardNotice") as notice:
            self.page.executePinnedCard(
                {
                    "app_id": 1,
                    "preset_id": 0,
                    "title": "Ghost Downloader",
                    "description": "下载工具",
                    "action": {"type": "program", "target": "app.exe"},
                }
            )
            self._waitForLaunch()

        notice.assert_not_called()
        self.assertEqual(failed.count(), 0)
        self.assertNotIn(1, self.page._launching)

    def testPresetPinnedCardUsesMatchingInstalledPresetAction(self):
        installed = SimpleNamespace(
            metadata={
                "presets": [
                    {
                        "id": 7,
                        "action": {
                            "type": "program",
                            "target": "new.exe",
                        },
                    }
                ]
            }
        )
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page.catalog = [
            {
                "id": 1,
                "presets": [
                    {
                        "id": 7,
                        "action": {
                            "type": "program",
                            "target": "catalog.exe",
                        },
                    }
                ],
            }
        ]

        self.page.executePinnedCard(
            {
                "app_id": 1,
                "preset_id": 7,
                "title": "打开设置",
                "description": "",
                "action": {"type": "program", "target": "old.exe"},
            }
        )
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(
            installed,
            {"type": "program", "target": "new.exe"},
        )

    def testPinnedCardRunsAnInstalledProtocolTheCatalogCannotRunDirectly(self):
        installedAction = {"type": "uri", "target": "steam://run/1"}
        installed = SimpleNamespace(
            metadata={"presets": [{"id": 7, "action": installedAction}]}
        )
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page.catalog = [
            {"id": 1, "presets": [{"id": 7, "action": dict(installedAction)}]}
        ]

        self.page.executePinnedCard(
            {
                "app_id": 1,
                "preset_id": 7,
                "title": "启动游戏",
                "description": "",
                "action": installedAction,
            }
        )
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(
            installed, installedAction
        )

    def testColdStartPinnedCatalogUriUsesStoredSafeAction(self):
        action = {"type": "uri", "target": "classisland://app/class-swap"}
        installed = SimpleNamespace(metadata={"presets": []})
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page._catalogLoaded = False

        self.page.executePinnedCard(
            {
                "app_id": 1,
                "preset_id": 7,
                "title": "换课",
                "description": "",
                "action": action,
            }
        )
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(installed, action)

    def testPinnedCatalogUriPresetSurvivesInstalledManifestLag(self):
        currentAction = {
            "type": "uri",
            "target": "classisland://app/class-swap",
        }
        installed = SimpleNamespace(metadata={"presets": []})
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page.catalog = [
            {
                "id": 1,
                "presets": [{"id": 7, "action": currentAction}],
            }
        ]

        self.page.executePinnedCard(
            {
                "app_id": 1,
                "preset_id": 7,
                "title": "换课",
                "description": "",
                "action": {
                    "type": "uri",
                    "target": "classisland://app/old-target",
                },
            }
        )
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(
            installed, currentAction
        )

    def testWithdrawnCatalogPresetDoesNotUseStoredExternalAction(self):
        installed = SimpleNamespace(
            metadata={
                "presets": [
                    {
                        "id": 7,
                        "action": {
                            "type": "uri",
                            "target": "classisland://app/withdrawn",
                        },
                    }
                ]
            }
        )
        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page.catalog = [{"id": 1, "presets": "malformed"}]

        with patch.object(InfoBar, "warning"):
            self.page.executePinnedCard(
                {
                    "app_id": 1,
                    "preset_id": 7,
                    "title": "已撤回预设",
                    "description": "",
                    "action": {
                        "type": "uri",
                        "target": "classisland://app/withdrawn",
                    },
                }
            )
            self._waitForLaunch()

        self.page.store.executeAction.assert_not_called()

    def testPinnedCardRunsOutsideTheGuiThread(self):
        # 主页和托盘上的应用卡片同样不在界面线程上读安装清单、建进程：
        # 安装或卸载持锁枚举进程时，点一下就会让整个窗口卡住。
        installed = object()
        started = threading.Event()
        release = threading.Event()

        def execute(*_args):
            started.set()
            release.wait(1)
            return True

        self.page.store = Mock()
        self.page.store.installed.return_value = {1: installed}
        self.page.store.executeAction.side_effect = execute
        failed = QSignalSpy(self.page.pinnedCardFailed)
        item = {
            "app_id": 1,
            "preset_id": 0,
            "title": "Demo",
            "description": "",
            "action": {"type": "program", "target": "demo.exe"},
        }
        try:
            before = time.monotonic()
            self.page.executePinnedCard(item)
            self.assertLess(time.monotonic() - before, 0.2)
            self.assertTrue(started.wait(1))
            self.page.executePinnedCard(item)
        finally:
            release.set()
        self._waitForLaunch()

        self.page.store.executeAction.assert_called_once_with(installed)
        self.assertEqual(failed.count(), 0)

    def testPinnedCardWaitsForPackageOperationInsteadOfRunning(self):
        self.page.store = Mock()
        self.page._installing.add(1)
        failed = QSignalSpy(self.page.pinnedCardFailed)

        with patch.object(InfoBar, "warning") as warning:
            self.page.executePinnedCard(
                {
                    "app_id": 1,
                    "preset_id": 0,
                    "action": {"type": "program", "target": "demo.exe"},
                }
            )

        self.page.store.installed.assert_not_called()
        self.page.store.executeAction.assert_not_called()
        self.assertEqual(failed.count(), 1)
        self.assertEqual(warning.call_args.args[0], "应用暂时无法打开")

    def testCatalogRefreshKeepsPinnedActionAndCachedIconUntilReplacementLoads(self):
        item = cfg.pinnedHomeCards
        oldValue = item.value
        originalAction = {"type": "program", "target": "old.exe"}
        pinned = {
            "app_id": 1,
            "preset_id": 0,
            "title": "Old name",
            "description": "Old description",
            "action": originalAction,
            "icon_url": "https://example.test/old.png",
            "icon_path": "old-cache.png",
        }

        def setConfig(configItem, value):
            setattr(configItem, "_ConfigItem__value", value)

        setattr(item, "_ConfigItem__value", [pinned])
        self.page.catalog = [
            _apps(1)[0]
            | {
                "id": 1,
                "name": "New name",
                "description": "New description",
                "install_dir": "ghost-downloader",
                "icon_url": "https://example.test/new.png",
                "open_action": {"type": "program", "target": "new.exe"},
            }
        ]
        self.page._mergedCatalog = None
        try:
            with patch.object(cfg, "set", side_effect=setConfig):
                self.page._syncPinnedMetadata()

            updated = cfg.pinnedHomeCards.value[0]
            self.assertEqual(updated["title"], "New name")
            self.assertEqual(updated["description"], "New description")
            self.assertEqual(updated["action"], originalAction)
            self.assertEqual(updated["icon_path"], "old-cache.png")
            self.assertEqual(updated["icon_url"], "https://example.test/new.png")
        finally:
            setattr(item, "_ConfigItem__value", oldValue)

    def testLoadedImageOfAPinnedCardIsPublishedEvenOnTheSamePath(self):
        isolateCfg(self)
        pinned = {
            "app_id": 1,
            "preset_id": 0,
            "title": "Ghost Downloader",
            "description": "",
            "action": {"type": "program", "target": "ghost.exe"},
            "install_dir": "ghost-downloader",
            "icon_url": "https://example.test/icon.png",
            "icon_path": "cache/icon.png",
        }
        cfg.set(cfg.pinnedHomeCards, [pinned], save=False)
        published = []
        self.page.pinnedCardsChanged.connect(published.append)

        self.page._onCatalogImageLoaded("https://example.test/ad.png", "cache/ad.png")
        self.page._onCatalogImageLoaded("https://example.test/icon.png", "cache/icon.png")

        self.assertEqual(published, [[pinned]])

    def testAdsOnlyAdvanceOnVisibleAllAppsPage(self):
        self.page.ads = [{"id": 1, "title": "Ad", "image_url": ""}]
        self.page.show()
        self.page._prepareAds()
        self.assertFalse(self.page.adTimer.isActive())

        self.page._switchCatalogTab(1)
        # 页签切换走完才算在「全部应用」上；CI 忙的时候 180 ms 的动画要更久。
        deadline = time.monotonic() + 5
        while not self.page.adTimer.isActive() and time.monotonic() < deadline:
            QTest.qWait(10)
        self.assertTrue(self.page.adTimer.isActive())

        self.page._showDetail(_apps(1)[0])
        self.assertFalse(self.page.adTimer.isActive())

    def testAdvertisementOverlayIsVisibleAndSupportsTouchSwipe(self):
        self.page.ads = [
            {"id": 1, "title": "First", "image_url": ""},
            {"id": 2, "title": "Second", "image_url": ""},
        ]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout(visible=True)

        self.assertTrue(self.page.adOverlay.isVisible())
        start = QPoint(self.page.adOverlay.width() - 100, 90)
        end = QPoint(100, 90)
        pageStart = self.page.adOverlay.mapTo(self.page, start)
        pageEnd = self.page.adOverlay.mapTo(self.page, end)
        device = QTest.createTouchDevice(QInputDevice.DeviceType.TouchScreen)
        QTest.touchEvent(self.page, device).press(
            0, pageStart, self.page
        ).commit()
        self.qtApp.processEvents()
        QTest.touchEvent(self.page, device).move(
            0, pageEnd, self.page
        ).commit()
        self.qtApp.processEvents()
        QTest.touchEvent(self.page, device).release(
            0, pageEnd, self.page
        ).commit()
        self.qtApp.processEvents()

        self.assertEqual(self.page.adFlipView.currentIndex(), 1)

    def testAdvertisementScrolledUnderTabsDoesNotTakeTheirTouches(self):
        """Scrolled behind the tab bar, the banner's hidden button took the tab's tap.

        A finger on "已安装" opened the application behind "查看软件" instead of
        switching tabs.
        """
        apps = _apps(12)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.ads = [
            {"id": 1, "title": "First", "app_id": 1, "image_url": ""},
            {"id": 2, "title": "Second", "app_id": 2, "image_url": ""},
        ]
        self.page.resize(1000, 600)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout(visible=True)
        tab = self.page.pivot.items["installed"]
        tabCenter = tab.mapTo(self.page, tab.rect().center())
        adButton = self.page.adButton
        scrollBar = self.page.allScroll.verticalScrollBar()
        scrollBar.setValue(
            adButton.mapTo(self.page, adButton.rect().center()).y() - tabCenter.y()
        )
        self.qtApp.processEvents()
        self.assertTrue(
            adButton.rect().contains(adButton.mapFrom(self.page, tabCenter))
        )
        device = QTest.createTouchDevice(QInputDevice.DeviceType.TouchScreen)

        with patch.object(self.page, "_showDetail") as showDetail:
            QTest.touchEvent(self.page, device).press(0, tabCenter, self.page).commit()
            self.qtApp.processEvents()
            QTest.touchEvent(self.page, device).release(
                0, tabCenter, self.page
            ).commit()
            self.qtApp.processEvents()

        showDetail.assert_not_called()
        self.assertEqual(self.page.pivot.currentRouteKey(), "installed")

    def testAdvertisementTouchJitterDoesNotLockTheSwipeAxis(self):
        self.page.ads = [
            {"id": 1, "title": "First", "image_url": ""},
            {"id": 2, "title": "Second", "image_url": ""},
        ]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        start = QPoint(self.page.adOverlay.width() // 2, 30)
        jitter = start + QPoint(2, 1)

        def sendTouch(eventType, position):
            point = Mock()
            point.globalPosition.return_value.toPoint.return_value = (
                self.page.adOverlay.mapToGlobal(position)
            )
            event = Mock()
            event.type.return_value = eventType
            event.points.return_value = [point]
            self.page.adOverlay.event(event)

        sendTouch(QEvent.Type.TouchBegin, start)
        sendTouch(QEvent.Type.TouchUpdate, jitter)

        self.assertIsNone(self.page.adOverlay._touchAxis)

        sendTouch(QEvent.Type.TouchCancel, jitter)

    def testAdvertisementArrowCanBeActivatedByTouch(self):
        self.page.ads = [
            {"id": 1, "title": "First", "image_url": ""},
            {"id": 2, "title": "Second", "image_url": ""},
        ]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        globalPosition = self.page.adNext.mapToGlobal(
            self.page.adNext.rect().center()
        )
        self.assertIs(
            self.page.adOverlay._buttonAt(
                self.page.adOverlay.mapFromGlobal(globalPosition)
            ),
            self.page.adNext,
        )

        def sendTouch(eventType):
            point = Mock()
            point.globalPosition.return_value.toPoint.return_value = globalPosition
            event = Mock()
            event.type.return_value = eventType
            event.points.return_value = [point]
            self.page.adOverlay.event(event)

        sendTouch(QEvent.Type.TouchBegin)
        sendTouch(QEvent.Type.TouchEnd)

        self.assertEqual(self.page.adFlipView.currentIndex(), 1)

    def testAdvertisementUsesCenteredCropAndBoundedWidth(self):
        self.page.ads = [{"id": 1, "title": "Ad", "image_url": ""}]
        self.page.resize(1400, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        self.assertGreaterEqual(self.page.adFrame.width(), 998)
        self.assertLessEqual(self.page.adFrame.width(), 1000)
        self.assertLessEqual(
            abs(
                self.page.adFrame.geometry().center().x()
                - self._allContentCenterX()
            ),
            2,
        )
        self.assertEqual(
            self.page.adFlipView.aspectRatioMode,
            Qt.AspectRatioMode.KeepAspectRatioByExpanding,
        )
        self.assertEqual(
            self.page.adFlipView.itemSize,
            self.page.adFlipView.viewport().size(),
        )

    def testAdvertisementControlsUseThemeAndBannerEdges(self):
        self.page.ads = [{"id": 1, "title": "Ad", "image_url": "", "app_id": 1}]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        self.assertIsInstance(self.page.adButton, PrimaryPushButton)
        self.assertLess(self.page.adButton.height(), 32)
        self.assertLess(
            self.page.adButton.minimumHeight(), self.page.adButton.maximumHeight()
        )
        self.assertEqual(self.page.adTimer.interval(), 5000)
        self.assertEqual(self.page.adTitle.toolTip(), "")
        self.assertEqual(self.page.adDescription.toolTip(), "")
        self.assertIn("QWidget#AdvertisementOverlay", self.page.adOverlay.styleSheet())
        self.assertLess(
            self.page.adPrevious.geometry().center().x(),
            self.page.adOverlay.width() // 3,
        )
        self.assertGreater(
            self.page.adNext.geometry().center().x(),
            self.page.adOverlay.width() * 2 // 3,
        )

    def testAdvertisementKeepsNativeFlipViewShapeAndControls(self):
        self.page.ads = [
            {
                "id": 1,
                "title": "First",
                "description": "Description",
                "image_url": "",
                "app_id": 1,
            },
            {
                "id": 2,
                "title": "Second",
                "description": "Description",
                "image_url": "",
                "app_id": 1,
            },
        ]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        self.assertLessEqual(self.page.adFrame.height(), 200)
        self.assertEqual(self.page.adFlipView.borderRadius, 12)
        self.assertIn("border-radius: 12px", self.page.adOverlay.styleSheet())
        self.assertIs(self.page.adPrevious, self.page.adFlipView.preButton)
        self.assertIs(self.page.adNext, self.page.adFlipView.nextButton)
        for button in (self.page.adPrevious, self.page.adNext):
            self.assertLess(button.sizeHint().height(), 40)
        self.assertLessEqual(
            abs(
                self.page.adPrevious.geometry().center().y()
                - self.page.adOverlay.geometry().center().y()
            ),
            1,
        )
        self.assertGreaterEqual(
            self.page.adTitle.geometry().top(),
            self.page.adOverlay.height() // 2 - 8,
        )
        self.assertGreaterEqual(
            self.page.adDescription.geometry().top(),
            self.page.adOverlay.height() // 2,
        )
        self.assertGreaterEqual(
            self.page.adButton.geometry().top(),
            self.page.adOverlay.height() // 2,
        )
        self.assertEqual(self.page.adTitle.geometry().left(), 20)
        self.assertGreaterEqual(
            self.page.adTitle.width(),
            self.page.adOverlay.width() - 120,
        )

        self.page.adNext.click()
        self.assertEqual(self.page.adFlipView.currentIndex(), 1)
        self.page.adPrevious.click()
        self.assertEqual(self.page.adFlipView.currentIndex(), 0)

    def testInstalledEmptyStateHasIconAndBrowseAction(self):
        self.page.catalog = []
        self.page.resize(900, 600)
        self.page.show()
        self.page._renderInstalled()
        self.qtApp.processEvents()

        self.assertFalse(self.page.installedEmpty.isHidden())
        self.assertFalse(self.page.installedEmptyIcon.pixmap().isNull())
        self.assertEqual(
            self.page.installedEmptyButton.height(),
            self.page.installedEmptyButton.sizeHint().height(),
        )

        self.page.installedEmptyButton.click()
        deadline = time.monotonic() + 1
        while (
            self.page.catalogStack.currentWidget() is not self.page.allScroll
            and time.monotonic() < deadline
        ):
            QTest.qWait(10)

        self.assertEqual(self.page.pivot.currentRouteKey(), "all")
        self.assertIs(self.page.catalogStack.currentWidget(), self.page.allScroll)

    def testInstalledSearchEmptyStateClearsSearchInsteadOfLeavingPage(self):
        app = _apps(1)[0]
        app["installed"] = True
        self.page._mergedCatalog = [app]
        self.page.setSearchText("not-found")

        self.assertFalse(self.page.installedEmpty.isHidden())
        self.assertEqual(
            self.page.installedEmptyTitle.text(),
            "未找到匹配的已安装应用",
        )
        self.assertEqual(self.page.installedEmptyButton.text(), "清除搜索")

        self.page.installedEmptyButton.click()

        self.assertEqual(self.page.searchText, "")
        self.assertEqual(self.page.pivot.currentRouteKey(), "installed")

    def testCategorySwitchSlidesGridAndScrollsBackToListStart(self):
        apps = _apps(18)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.resize(700, 420)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self._settleTransitions()
        scrollBar = self.page.allScroll.verticalScrollBar()
        scrollBar.setValue(self.page.categoryPivot.y() + 80)

        self.page.categoryPivot.setCurrentItem("all")
        self.page._switchCategory(1)

        self.assertTrue(self.page.allGridSlide.isRunning())
        self._settleTransitions()
        self.assertTrue(self.page.allGridWidget.isVisible())
        self.assertEqual(scrollBar.value(), self.page.categoryPivot.y())
        self.assertEqual(self.page.allGrid.count(), 6)

    def testPageChangeLeavesScrollAloneWhileListStartIsVisible(self):
        self.page.catalog = _apps(14)
        self.page.ads = [{"id": 1, "title": "Ad", "image_url": ""}]
        self.page.resize(700, 420)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self.page.categoryPivot.setCurrentItem("all")
        self.page._switchCategory(1)
        self._settleTransitions()
        scrollBar = self.page.allScroll.verticalScrollBar()
        self.assertGreater(self.page.categoryPivot.y(), 40)
        scrollBar.setValue(self.page.categoryPivot.y() - 40)
        before = scrollBar.value()

        self.page._changePage(1)
        self._settleTransitions()

        self.assertEqual(self.page._currentPage, 1)
        self.assertEqual(scrollBar.value(), before)

    def testCategorySwitchStopsTabTouchScroller(self):
        self.page.allScroll.grabTouchGesture()
        scroller = QScroller.scroller(self.page.allScroll.viewport())

        with patch.object(scroller, "stop") as stop:
            self.page._switchCategory(1)

        stop.assert_called_once_with()

    def testShortAdvertisementDescriptionDoesNotReserveASecondLine(self):
        """A reserved empty second line opened a gap above the button and pushed the
        whole copy up into the unshaded part of the image."""
        self.page.resize(1000, 800)
        self.page.show()
        self.page.ads = [
            {"id": 1, "title": "Ad", "description": "short", "image_url": "", "app_id": 1},
            {"id": 2, "title": "Ad", "description": "long " * 200, "image_url": "", "app_id": 1},
        ]
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()
        lineSpacing = self.page.adDescription.fontMetrics().lineSpacing()
        self.assertEqual(self.page.adDescription.height(), lineSpacing)
        gap = self.page.adButton.y() - self.page.adDescription.geometry().bottom()

        self.page._onAdChanged(1)
        self._waitForAdLayout()
        self.assertEqual(self.page.adDescription.height(), lineSpacing * 2)
        self.assertEqual(
            self.page.adButton.y() - self.page.adDescription.geometry().bottom(), gap
        )

    def testAdvertisementGradientDarkensTheWholeLowerArea(self):
        self.page.resize(1000, 800)
        self.page.show()
        self.page.ads = [{"id": 1, "title": "Ad", "image_url": ""}]
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        image = self.page.adOverlay.grab().toImage()
        upper = image.pixelColor(image.width() - 10, int(image.height() * 0.48))
        middle = image.pixelColor(image.width() - 10, int(image.height() * 0.72))
        bottom = image.pixelColor(image.width() - 10, image.height() - 10)

        self.assertTrue(
            self.page.adOverlay.testAttribute(Qt.WidgetAttribute.WA_StyledBackground)
        )
        self.assertGreater(upper.alpha(), 0)
        self.assertLess(upper.alpha(), middle.alpha())
        self.assertLess(middle.alpha(), bottom.alpha())

    def testAdvertisementCopyStaysFixedAboveEverySlide(self):
        self.page.ads = [
            {"id": 1, "title": "First", "description": "one", "image_url": ""},
            {"id": 2, "title": "Second", "description": "two", "image_url": ""},
        ]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()

        self.page._nextAd()
        QTest.qWait(520)

        self.assertIs(self.page.adOverlay.parentWidget(), self.page.adFlipView)
        self.assertEqual(
            self.page.adOverlay.geometry(),
            self.page.adFlipView.viewport().geometry(),
        )
        self.assertEqual(self.page.adTitle.text(), "Second")
        self.assertEqual(self.page.adDescription.text(), "two")
        self.assertTrue(self.page.adTitle.isVisible())

    def testRestoringFromWideWindowShrinksCatalogContent(self):
        apps = _apps(3)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.ads = [{"id": 1, "title": "Ad", "image_url": ""}]
        self.page.resize(1400, 850)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self.page._renderAll()
        QTest.qWait(30)

        self.page.resize(760, 700)
        QTest.qWait(80)

        self.assertLessEqual(
            self.page.allPage.width(),
            self.page.allScroll.viewport().width() + 2,
        )
        self.assertTrue(self.page.allPage.rect().contains(self.page.adFrame.geometry()))
        self.assertLessEqual(
            abs(
                self.page.adFrame.geometry().center().x()
                - self._allContentCenterX()
            ),
            2,
        )

    def testAdvertisementResizeKeepsCurrentSlideAligned(self):
        self.page.ads = [
            {"id": 1, "title": "First", "image_url": ""},
            {"id": 2, "title": "Second", "image_url": ""},
        ]
        self.page.resize(1000, 800)
        self.page.show()
        self.page._switchCatalogTab(1)
        self.page._prepareAds()
        self._waitForAdLayout()
        self.page.adFlipView.setCurrentIndex(1)
        QTest.qWait(520)

        self.page.resize(700, 800)
        QTest.qWait(20)

        expected = (
            self.page.adFlipView.item(0).sizeHint().width()
            + 3 * self.page.adFlipView.spacing()
        )
        self.assertEqual(self.page.adFlipView.scrollBar.value(), expected)

    def testAdvertisementRefreshResetsRemovedSlideIndex(self):
        self.page.ads = [
            {"id": 1, "title": "First", "image_url": ""},
            {"id": 2, "title": "Second", "image_url": ""},
            {"id": 3, "title": "Third", "image_url": ""},
        ]
        self.page._prepareAds()
        self.page.adFlipView.setCurrentIndex(2)
        self.page.ads = [{"id": 4, "title": "Only", "image_url": ""}]

        self.page._prepareAds()

        self.assertEqual(self.page.adFlipView.currentIndex(), 0)
        self.page._openAdApp()

    @patch("app.view.pages.app_store_page.QDesktopServices.openUrl")
    def testAdvertisementButtonCanOpenHttpsUrlInSystemBrowser(self, openUrl):
        self.page.ads = [
            {
                "id": 1,
                "title": "Website",
                "image_url": "",
                "button_type": "url",
                "button_url": "https://example.test/product",
            }
        ]
        self.page._prepareAds()

        self.assertFalse(self.page.adButton.isHidden())
        self.assertEqual(self.page.adButton.text(), "打开网页")
        self.page._openAdApp()

        openUrl.assert_called_once()
        self.assertEqual(
            openUrl.call_args.args[0].toString(),
            "https://example.test/product",
        )

    def testDetailLeavesCatalogScrollWhereItWas(self):
        apps = _apps(20)
        for app in apps:
            app["recommended"] = True
        self.page.catalog = apps
        self.page.resize(700, 420)
        self.page.show()
        self.page._switchCatalogTab(1)
        self._settleTransitions()
        scrollBar = self.page.allScroll.verticalScrollBar()
        original = min(180, scrollBar.maximum())
        self.assertGreater(original, 0)
        scrollBar.setValue(original)
        self.qtApp.processEvents()
        visible = self.page.catalogPage.grab().toImage()

        self.page._showDetail(apps[0])

        # 离场快照就是屏幕上正在看的那一段，不是列表顶部。
        outgoing = self.page.stack._currentSnapshot.pixmap().toImage()
        self.assertEqual(outgoing.convertToFormat(visible.format()), visible)
        self._settleTransitions()
        self.assertEqual(scrollBar.value(), original)

        self.page._backToOverview()
        self._settleTransitions()

        self.assertEqual(scrollBar.value(), original)

    def testReloadLeavesRemovedLocalOnlyApplicationDetail(self):
        app = _apps(1)[0] | {"id": 7, "installed": True}
        self.page.stack.setAnimationEnabled(False)
        self.page._showDetail(app)

        with patch.object(self.page, "_mergedApps", return_value=[]):
            self.page._reloadState()

        self.assertIsNone(self.page.currentApp)
        self.assertIs(self.page.stack.currentWidget(), self.page.catalogPage)

    def testCatalogRefreshLeavesDetailWhenApplicationWasRemoved(self):
        app = _apps(1)[0] | {"id": 7}
        self.page.stack.setAnimationEnabled(False)
        self.page._showDetail(app)

        self.page._onCatalogLoaded({"apps": [], "ads": []}, {}, "")

        self.assertIsNone(self.page.currentApp)
        self.assertIs(self.page.stack.currentWidget(), self.page.catalogPage)

    def testSearchEnteredInDetailAppliesWhenReturningToList(self):
        apps = _apps(2)
        self.page.catalog = apps
        self.page.resize(900, 600)
        self.page.show()
        self.qtApp.processEvents()
        self.page.pivot.setCurrentItem("all")
        self.page.categoryPivot.setCurrentItem("all")
        self.page._renderAll()
        self.assertIsNotNone(self.page.allGrid.itemAtPosition(0, 0))
        self.page._showDetail(apps[0])
        deadline = time.monotonic() + 1
        while (
            self.page.stack.currentWidget() is not self.page.detail
            and time.monotonic() < deadline
        ):
            QTest.qWait(20)
        self.assertIs(self.page.stack.currentWidget(), self.page.detail)

        self.page.setSearchText("no matching application")
        self.page._backToOverview()

        self.assertIsNone(self.page.allGrid.itemAtPosition(0, 0))

    def testCatalogWorkerSyncsInstalledMetadataBeforeReporting(self):
        payload = {"apps": [{"id": 1, "version": "1.0"}], "ads": []}
        store = Mock()
        store.fetchCatalog.return_value = payload
        order = []
        store.syncInstalledMetadata.side_effect = lambda apps: order.append(("sync", apps))
        worker = CatalogWorker(store)
        worker.finished.connect(lambda *_result: order.append(("finished",)))

        worker.run()

        self.assertEqual(order, [("sync", payload["apps"]), ("finished",)])

    def testCatalogStillLoadsWhenMetadataSyncFails(self):
        store = Mock()
        store.fetchCatalog.return_value = {"apps": [], "ads": []}
        store.syncInstalledMetadata.side_effect = OSError("disk full")
        worker = CatalogWorker(store)
        results = []
        worker.finished.connect(lambda *result: results.append(result))

        worker.run()

        self.assertEqual(results, [({"apps": [], "ads": []}, {}, "")])

    def testCanceledCatalogWorkerDoesNotEmitLateResult(self):
        store = _BlockingCatalogStore()
        worker = CatalogWorker(store)
        results = []
        worker.finished.connect(lambda *result: results.append(result))
        thread = threading.Thread(target=worker.run)
        thread.start()
        self.assertTrue(store.started.wait(1))

        worker.cancel()
        store.release.set()
        thread.join(1)

        self.assertFalse(thread.is_alive())
        self.assertEqual(results, [])

    def testCatalogIsPublishedBeforeSlowImagesFinish(self):
        store = _SlowImageStore()
        worker = CatalogImageWorker(store, ["https://example.test/icon.png"])
        images = []
        completed = threading.Event()
        worker.imageLoaded.connect(lambda *result: images.append(result))
        worker.completed.connect(completed.set)
        thread = threading.Thread(target=worker.run)
        thread.start()
        self.assertTrue(store.imageStarted.wait(1))
        QTest.qWait(20)

        self.assertEqual(images, [])

        store.releaseImage.set()
        thread.join(1)
        QTest.qWait(20)
        self.assertTrue(completed.is_set())
        self.assertEqual(images, [("https://example.test/icon.png", "cached.png")])

    def _cacheImages(self, *urls):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        paths = {}
        for index, url in enumerate(urls):
            path = Path(directory.name) / f"{index}.png"
            image = QImage(64, 64, QImage.Format.Format_ARGB32)
            image.fill(QColor("#0f7b6c"))
            self.assertTrue(image.save(str(path)))
            paths[url] = str(path)
        self.page.store.cachedImagePath = lambda url: paths.get(url, "")
        return paths

    def testInstalledCardsShowCachedIconsBeforeTheCatalogArrives(self):
        icon = "https://example.test/installed.png"
        self._cacheImages(icon)
        app = dict(_apps(1)[0], installed=True, icon_url=icon)
        self.page.catalog = [app]

        self.page._renderInstalled()

        card = self.page.installedGrid.itemAt(0).widget()
        self.assertEqual(card.iconLabel.pixmap().size(), QSize(54, 54))

    def testCatalogArrivalShowsCachedIconsAndBannersAtOnce(self):
        icon = "https://example.test/icon.png"
        banner = "https://example.test/banner.png"
        self._cacheImages(icon, banner)
        app = dict(_apps(1)[0], icon_url=icon, recommended=True)
        self.page.resize(1000, 700)
        self.page.show()
        self.page.pivot.setCurrentItem("all")
        self.page._switchCatalogTab(1)

        with patch.object(self.page, "_startCatalogImages"):
            self.page._onCatalogLoaded(
                {
                    "apps": [app],
                    "ads": [{"id": 1, "title": "Ad", "image_url": banner}],
                },
                {},
                "",
            )
        self.page._showDetail(self.page._mergedApps()[0])

        card = self.page.allGrid.itemAt(0).widget()
        self.assertEqual(card.iconLabel.pixmap().size(), QSize(54, 54))
        self.assertFalse(self.page.adFlipView.image(0).isNull())
        self.assertEqual(self.page.detailIcon.pixmap().size(), QSize(112, 112))

    def testChangedIconKeepsTheCurrentOneUntilTheNewImageIsCached(self):
        old = "https://example.test/old.png"
        new = "https://example.test/new.png"
        self._cacheImages(old)
        app = dict(_apps(1)[0], installed=True, icon_url=old)
        self.page.catalog = [app]
        self.page._renderInstalled()
        self.page._showDetail(app)
        card = self.page.installedGrid.itemAt(0).widget()

        changed = dict(app, icon_url=new)
        self.page.catalog = [changed]
        self.page._renderInstalled()
        self.page._populateDetail(changed)

        self.assertIs(self.page.installedGrid.itemAt(0).widget(), card)
        self.assertEqual(card.iconLabel.pixmap().size(), QSize(54, 54))
        self.assertEqual(self.page.detailIcon.pixmap().size(), QSize(112, 112))

        other = dict(_apps(2)[1], installed=True, icon_url=new)
        self.page.catalog = [other]
        self.page._renderInstalled()

        self.assertIs(self.page.installedGrid.itemAt(0).widget(), card)
        self.assertEqual(card.iconLabel.pixmap().size(), QSize(32, 32))

    def testCanceledImageWorkerDoesNotWaitForBlockedRequest(self):
        store = _SlowImageStore()
        worker = CatalogImageWorker(store, ["https://example.test/icon.png"])
        thread = threading.Thread(target=worker.run)
        thread.start()
        self.assertTrue(store.imageStarted.wait(1))

        worker.cancel()
        thread.join(1)

        try:
            self.assertFalse(thread.is_alive())
        finally:
            store.releaseImage.set()
            self.assertTrue(store.imageFinished.wait(1))

    def testRepeatedImageCancellationKeepsTheSharedPoolBounded(self):
        store = _SlowImageStore()
        outerThreads = []
        try:
            for generation in range(5):
                worker = CatalogImageWorker(
                    store,
                    [
                        f"https://example.test/{generation}-{index}.png"
                        for index in range(4)
                    ],
                )
                thread = threading.Thread(target=worker.run)
                thread.start()
                outerThreads.append(thread)
                self.assertTrue(store.imageStarted.wait(1))
                worker.cancel()
                thread.join(1)
                self.assertFalse(thread.is_alive())

            poolThreads = [
                thread
                for thread in threading.enumerate()
                if thread.name.startswith("app-store-image-")
            ]
            self.assertLessEqual(len(poolThreads), CatalogImageWorker._poolSize)
        finally:
            store.releaseImage.set()
            for thread in outerThreads:
                thread.join(1)

    def testCatalogFailureStillRendersInstalledApplications(self):
        app = _apps(1)[0] | {
            "id": 1,
            "installed": True,
            "open_action": {"type": "program", "target": "app.exe"},
        }
        self.page.store = Mock()
        self.page.store.mergeInstalled.return_value = [app]

        with patch.object(InfoBar, "error"):
            self.page._onCatalogLoaded({}, {}, "offline")

        self.assertIsNotNone(self.page.installedGrid.itemAtPosition(0, 0))

    def testCatalogNormalizesMalformedAdvertisements(self):
        for ads in (None, [None, {"id": 1, "title": "Valid"}]):
            with self.subTest(ads=ads):
                self.page._onCatalogLoaded(
                    {"apps": [], "ads": ads},
                    {},
                    "",
                )
                self.assertTrue(all(isinstance(ad, dict) for ad in self.page.ads))

    def testCatalogImageWorkerIgnoresMalformedAndDuplicateUrls(self):
        worker = CatalogImageWorker(
            self.page.store,
            [
                "https://example.test/icon.png",
                ["not", "a", "url"],
                None,
                "https://example.test/icon.png",
                "",
            ],
        )

        self.assertEqual(worker.urls, ("https://example.test/icon.png",))

    def testCatalogNormalizesMalformedImageUrlsBeforeRendering(self):
        self.page._onCatalogLoaded(
            {
                "apps": [_apps(1)[0] | {"icon_url": ["invalid"]}],
                "ads": [
                    {
                        "id": 1,
                        "title": "Ad",
                        "image_url": {"invalid": True},
                    }
                ],
            },
            {},
            "",
        )

        self.assertEqual(self.page.catalog[0]["icon_url"], "")
        self.assertEqual(self.page.ads[0]["image_url"], "")

    def testUpdatingARunningApplicationAsksBeforeDownloading(self):
        app = _apps(1)[0] | {
            "name": "Demo",
            "installed": True,
            "update_available": True,
        }
        worker = _DownloadWorker()
        self.page.store.downloadSlots = Mock()
        self.page.store.applicationRunning = Mock(return_value=True)

        with patch(
            "app.view.pages.app_store_page.downloadWorker",
            return_value=worker,
        ), patch.object(MessageBox, "exec", return_value=0):
            self.page._onAppAction(app)

        self.page.store.downloadSlots.acquire.assert_not_called()
        self.assertNotIn(app["id"], self.page._downloadJobs)

        with patch(
            "app.view.pages.app_store_page.downloadWorker",
            return_value=worker,
        ), patch.object(MessageBox, "exec", return_value=1):
            self.page._onAppAction(app)
            deadline = time.monotonic() + 1
            while not worker.run.called and time.monotonic() < deadline:
                QTest.qWait(10)

        # 下载期间应用照常可用，替换目录前才由 ApplicationStore 强制关闭。
        worker.run.assert_called_once_with()
        self.assertIn(app["id"], self.page._downloadJobs)
        worker.finished.emit("", "", True)
        QTest.qWait(20)

    def testUninstallConfirmationWarnsAboutARunningApplication(self):
        app = _apps(1)[0] | {"name": "Demo", "installed": True}
        self.page.store.applicationRunning = Mock(return_value=True)
        boxes = []

        class _Box:
            def __init__(self, title, content, parent):
                boxes.append(content)

            def exec(self):
                return 0

            def deleteLater(self):
                pass

        with patch("app.view.pages.app_store_page.MessageBox", _Box):
            self.page._confirmUninstall(app)

        self.assertIn("Demo 正在运行，卸载时会被强制关闭", boxes[0])
        self.assertNotIn(app["id"], self.page._uninstalling)

    def testUninstallConfirmationSaysProcessGuardWillStop(self):
        isolateCfg(self)
        app = _apps(1)[0] | {"name": "Demo", "installed": True}
        self.page.store.applicationRunning = Mock(return_value=False)
        self.page.store.installed = Mock(
            return_value={app["id"]: SimpleNamespace(path=Path("/apps/Demo"))}
        )
        guard = {
            "id": "guard",
            "trigger": PROCESS_GUARD_TRIGGER,
            "program": {"target": "/apps/Demo/bin/demo.exe"},
            "enabled": True,
        }
        cfg.set(cfg.homeCardTasksEnabled, True, save=False)
        boxes = []

        class _Box:
            def __init__(self, title, content, parent):
                boxes.append(content)

            def exec(self):
                return 0

            def deleteLater(self):
                pass

        with patch("app.view.pages.app_store_page.MessageBox", _Box):
            for enabled in (True, False):
                cfg.set(cfg.homeCardTasks, [guard | {"enabled": enabled}], save=False)
                self.page._confirmUninstall(app)

        self.assertIn("Demo 正被进程守护，卸载后守护会停止", boxes[0])
        self.assertNotIn("进程守护", boxes[1])

    def testApplicationRelocationBlocksEveryApplication(self):
        app = _apps(1)[0] | {"name": "Demo", "installed": True}
        self.page._renderGrid(self.page.installedGrid, [app], True)
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()
        self.addCleanup(install_location.setRelocationState, install_location.IDLE)
        failed = []
        self.page.pinnedCardFailed.connect(lambda: failed.append(True))

        install_location.setRelocationState(install_location.RELOCATING)

        self.assertEqual(card.actionButton.text(), "迁移中")
        self.assertFalse(card.actionButton.isEnabled())
        self.assertFalse(card.removeButton.isEnabled())
        self.assertFalse(self.page.hasActiveOperations())
        with patch.object(InfoBar, "warning") as warning:
            self.page.executePinnedCard(
                {
                    "app_id": 1,
                    "preset_id": 0,
                    "action": {"type": "program", "target": "app.exe"},
                }
            )
        self.assertIn("正在迁移", warning.call_args.args[1])
        self.assertEqual(failed, [True])
        self.assertNotIn(1, self.page._launching)

        install_location.setRelocationState(install_location.IDLE)

        self.assertNotEqual(card.actionButton.text(), "迁移中")

    def testUnavailableInstallLocationIsShownAndDownloadsAreDisabled(self):
        app = _apps(1)[0]
        self.page.store.locationAvailable = Mock(return_value=False)
        self.page.store.mergeInstalled = Mock(return_value=[app])

        with patch.object(self.page, "_reloadState") as reloadState:
            self.page.show()
            QTest.qWait(20)

        reloadState.assert_called_once_with()
        self.assertFalse(self.page.locationBar.isHidden())
        self.assertEqual(self.page._actionState(app, showUpdate=False), ("下载", False))

    def testDownloadThreadConstructionFailureRollsBackStartup(self):
        app = _apps(1)[0]
        worker = Mock()
        self.page.store.downloadSlots = Mock()

        with patch(
            "app.view.pages.app_store_page.downloadWorker",
            return_value=worker,
        ), patch(
            "app.view.pages.app_store_page.threading.Thread",
            side_effect=RuntimeError("thread construction failed"),
        ), patch.object(InfoBar, "error") as showError:
            self.page._onAppAction(app)

        self.page.store.downloadSlots.acquire.assert_called_once_with()
        self.page.store.downloadSlots.release.assert_called_once_with()
        worker.deleteLater.assert_called_once_with()
        showError.assert_called_once()
        self.assertNotIn(app["id"], self.page._downloadJobs)
        self.assertNotIn(app["id"], self.page._downloadStates)

    def testInstallThreadConstructionFailureRollsBackStartup(self):
        app = _apps(1)[0]
        appId = app["id"]
        self.page.store.downloadSlots = Mock()
        self.page._downloadJobs[appId] = (Mock(), Mock())

        with TemporaryDirectory() as directory:
            package = Path(directory) / "demo.zip"
            package.write_bytes(b"package")
            with patch(
                "app.view.pages.app_store_page.threading.Thread",
                side_effect=RuntimeError("thread construction failed"),
            ), patch.object(InfoBar, "error") as showError:
                self.page._onDownloadFinished(app, str(package), "", False)

            self.assertFalse(package.exists())

        self.page.store.downloadSlots.release.assert_called_once_with()
        showError.assert_called_once()
        self.assertNotIn(appId, self.page._downloadJobs)
        self.assertNotIn(appId, self.page._installing)
        self.assertNotIn(appId, self.page._downloadStates)

    def testShutdownWaitsForCooperativeDownloadThread(self):
        worker = _CancelableWorker()
        thread = threading.Thread(target=worker.run)
        thread.start()
        QTest.qWait(20)

        self.page.store.downloadSlots = Mock()
        self.page._downloadJobs[1] = (thread, worker)

        self.page.shutdown()

        self.assertFalse(thread.is_alive())
        self.assertNotIn(1, self.page._downloadJobs)
        self.page.store.downloadSlots.release.assert_called_once_with()

    def testShutdownDefersDownloadReleaseUntilThreadStops(self):
        app = _apps(2)[1]
        worker = _IgnoringCancelWorker()

        def run():
            worker.run()
            self.page._downloadFinishedSignal.emit(app, "", "", True)

        thread = threading.Thread(target=run, daemon=True)
        thread.start()
        self.page.store.downloadSlots = Mock()
        self.page._downloadJobs[app["id"]] = (thread, worker)
        slotReleased = threading.Event()
        self.page.store.downloadSlots.release.side_effect = slotReleased.set

        try:
            with patch(
                "app.view.pages.app_store_page.SHUTDOWN_WAIT_SECONDS",
                0.01,
            ):
                self.page.shutdown()
                self.page.shutdown()

                self.assertTrue(worker.canceled.is_set())
                self.assertTrue(thread.is_alive())
                self.assertFalse(slotReleased.is_set())

                worker.release.set()
                self.assertTrue(slotReleased.wait(1))
                QTest.qWait(20)

            self.page.store.downloadSlots.release.assert_called_once_with()
        finally:
            worker.release.set()
            thread.join(1)

    def testShutdownDefersInstallReleaseUntilThreadStops(self):
        app = _apps(1)[0]
        appId = app["id"]
        installStarted = threading.Event()
        allowInstallToFinish = threading.Event()
        slotReleased = threading.Event()
        installThread = None
        self.page.store.downloadSlots = Mock()
        self.page.store.downloadSlots.release.side_effect = slotReleased.set
        self.page._downloadJobs[appId] = (Mock(), Mock())

        def installZip(_app, _path, _cancelEvent):
            installStarted.set()
            allowInstallToFinish.wait()
            return None

        self.page.store.installZip = installZip
        with TemporaryDirectory() as directory:
            package = Path(directory) / "demo.zip"
            package.write_bytes(b"package")
            try:
                with patch(
                    "app.view.pages.app_store_page.SHUTDOWN_WAIT_SECONDS",
                    0.01,
                ):
                    self.page._onDownloadFinished(
                        app,
                        str(package),
                        "",
                        False,
                    )
                    self.assertTrue(installStarted.wait(1))
                    with self.page._fileOperationLock:
                        installThread = next(
                            iter(self.page._fileOperationThreads)
                        )

                    self.page.shutdown()
                    self.page.shutdown()

                    self.assertTrue(installThread.is_alive())
                    self.assertFalse(slotReleased.is_set())

                    allowInstallToFinish.set()
                    self.assertTrue(slotReleased.wait(1))
                    self.page._onInstallFinished(appId, None, "")

                self.page.store.downloadSlots.release.assert_called_once_with()
            finally:
                allowInstallToFinish.set()
                if installThread is not None:
                    installThread.join(1)

    def testShutdownHasBoundedWaitForUncooperativeDownload(self):
        worker = _IgnoringCancelWorker()
        thread = threading.Thread(target=worker.run, daemon=True)
        thread.start()
        self.page.store.downloadSlots = Mock()
        self.page._downloadJobs[1] = (thread, worker)

        started = time.monotonic()
        try:
            with patch(
                "app.view.pages.app_store_page.SHUTDOWN_WAIT_SECONDS",
                0.01,
            ):
                self.page.shutdown()
        finally:
            worker.release.set()
            thread.join(1)

        self.assertLess(time.monotonic() - started, 0.5)
        self.assertTrue(worker.canceled.is_set())
        self.assertNotIn(1, self.page._downloadJobs)

    def testUninstallRunsOutsideTheGuiThreadAndReportsCompletion(self):
        app = _apps(1)[0] | {"name": "Demo", "installed": True}
        started = threading.Event()
        release = threading.Event()
        local = object()
        self.page.store.installed = Mock(return_value={0: local})

        def uninstall(value):
            self.assertIs(value, local)
            started.set()
            release.wait(1)

        self.page.store.uninstall = uninstall
        self.page.store.executeAction = Mock()
        self.page._renderGrid(self.page.installedGrid, [app], True)
        self.page.currentApp = app
        card = self.page.installedGrid.itemAtPosition(0, 0).widget()
        guiCallback = []
        try:
            with patch.object(MessageBox, "exec", return_value=1), patch.object(
                self.page, "_reloadState"
            ) as reloadState, patch.object(InfoBar, "success"):
                QTimer.singleShot(0, lambda: guiCallback.append(True))
                before = time.monotonic()
                self.page._confirmUninstall(app)

                self.assertLess(time.monotonic() - before, 0.2)
                self.assertTrue(started.wait(1))
                QTest.qWait(20)
                self.assertEqual(guiCallback, [True])
                self.assertEqual(card.actionButton.text(), "卸载中")
                self.assertFalse(card.removeButton.isEnabled())
                self.assertEqual(self.page.detailAction.text(), "卸载中")
                self.assertFalse(self.page.detailAction.isEnabled())
                self.page._onAppAction(app)
                self.page.store.executeAction.assert_not_called()

                release.set()
                deadline = time.monotonic() + 1
                while self.page._uninstalling and time.monotonic() < deadline:
                    QTest.qWait(10)

                self.assertEqual(self.page._uninstalling, set())
                reloadState.assert_called_once_with()
        finally:
            release.set()


class _SharedStore(_Store):
    def __init__(self, programDir):
        self.programDir = Path(programDir).resolve()
        self.stopped = False
        self.movedTo = []

    def setProgramDir(self, programDir, create=True):
        self.movedTo.append((Path(programDir).resolve(), create))
        self.programDir = Path(programDir).resolve()

    def shutdown(self):
        self.stopped = True


class SharedApplicationStoreTest(TestCase):
    """The store outlives an unloaded page, so a rebuilt page gets the same one back."""

    @classmethod
    def setUpClass(cls):
        cls.qtApp = QApplication.instance()

    def _page(self, store, location):
        with (
            patch("app.view.pages.app_store_page.installLocation", return_value=location),
            patch("app.view.pages.app_store_page.isDefaultInstallLocation", return_value=False),
        ):
            page = AppStorePage(store=store)
        self.addCleanup(self._close, page)
        return page

    def _close(self, page):
        page.shutdown()
        page.deleteLater()
        QApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
        self.qtApp.processEvents()

    def testPageUsesTheStoreItIsGivenAndLeavesItRunning(self):
        with tempfile.TemporaryDirectory() as folder:
            store = _SharedStore(folder)
            page = self._page(store, folder)

            page.shutdown()

            self.assertIs(page.store, store)
            self.assertEqual(store.movedTo, [])
            self.assertFalse(store.stopped)

    def testStoreFollowsALocationChangedWhileNoPageWasLoaded(self):
        with tempfile.TemporaryDirectory() as old, tempfile.TemporaryDirectory() as new:
            store = _SharedStore(old)

            self._page(store, new)

            self.assertEqual(store.movedTo, [(Path(new).resolve(), False)])
