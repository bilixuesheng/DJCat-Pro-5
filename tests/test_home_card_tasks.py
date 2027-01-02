import time
from datetime import datetime
from pathlib import Path
from unittest import TestCase
from unittest.mock import patch

from PySide6.QtCore import QEvent, QPoint
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QScroller, QWidget

from app.common.home_card_tasks import (
    APPLICATION_HOME_CARD_TRIGGER,
    APPLICATION_QUIT_EVENT,
    APPLICATION_STARTUP_EVENT,
    CLOSE_HOME_CARD_ACTION,
    CUSTOM_HOME_CARD_TASK,
    EXISTING_HOME_CARD_TASK,
    HOME_CARD_TASK_KEY,
    OPEN_HOME_CARD_ACTION,
    PROCESS_GUARD_TRIGGER,
    SCHEDULED_HOME_CARD_TRIGGER,
    SILENT_STARTUP_EVENT,
    normalizeHomeCardTasks,
)
from app.common.home_cards import ActionSequenceWorker
from app.common.process_guard import MISSING_PROGRAM, REPEATED_EXIT
from app.config.cfg import HOME_CARD_SCHEMA_VERSION, cfg, migrateConfig
from app.view.components.task_picker import TouchTimePicker
from app.view.pages.home_card_task_page import (
    AddHomeCardTaskDialog,
    HomeCardTaskPage,
    createHomeCardTaskForm,
    homeCardTaskData,
)
from app.view.pages.setting_page import SettingPage
from app.view.windows.main_window import MainWindow
from tests.support import isolateCfg


def home_cards():
    return [
        {
            "key": "全屏投送",
            "source": "default",
            "title": "全屏投送",
        },
        {
            "key": "custom:one",
            "source": "custom",
            "title": "课程表",
        },
        {
            "key": "app:7:0",
            "source": "application",
            "title": "课堂应用",
        },
        {
            "key": HOME_CARD_TASK_KEY,
            "source": "default",
            "title": "自动任务",
        },
    ]


def existing_task():
    return {
        "id": "existing-one",
        "name": "打开投送",
        "time": "08:00:00",
        "weeks": [0],
        "mode": EXISTING_HOME_CARD_TASK,
        "targetKey": "全屏投送",
        "targetTitle": "全屏投送",
        "actions": [],
        "enabled": True,
    }


def custom_task():
    return {
        "id": "custom-one",
        "name": "打开网页",
        "time": "08:00:00",
        "weeks": [0],
        "mode": CUSTOM_HOME_CARD_TASK,
        "targetKey": "",
        "targetTitle": "",
        "actions": [
            {
                "id": "action-one",
                "type": "url",
                "target": "https://example.test",
            }
        ],
        "enabled": True,
    }


def checkScheduleAt(window, now, broadcastTasks=(), shutdownTasks=(), homeCardTasks=()):
    with (
        patch.object(cfg.broadcastTasks, "_ConfigItem__value", list(broadcastTasks)),
        patch.object(cfg.shutdownTasks, "_ConfigItem__value", list(shutdownTasks)),
        patch.object(cfg.homeCardTasks, "_ConfigItem__value", list(homeCardTasks)),
    ):
        window._checkScheduleAt(now)


class HomeCardTaskDataTest(TestCase):
    def testNormalizationRepairsIdsAndKeepsBothModeBranches(self):
        first = custom_task()
        second = custom_task()
        first.update(
            {
                "targetKey": "custom:one",
                "targetTitle": "课程表",
                "weeks": [6, 0, 6, 9, "2"],
                "actions": [first["actions"][0], first["actions"][0]],
            }
        )

        tasks = normalizeHomeCardTasks([first, second, None])

        self.assertEqual(len(tasks), 2)
        self.assertNotEqual(tasks[0]["id"], tasks[1]["id"])
        self.assertEqual(tasks[0]["weeks"], [6, 0, 2])
        self.assertEqual(tasks[0]["targetKey"], "custom:one")
        self.assertEqual(len(tasks[0]["actions"]), 2)
        self.assertNotEqual(
            tasks[0]["actions"][0]["id"],
            tasks[0]["actions"][1]["id"],
        )

    def testMalformedValuesBecomeSafeEditableTasks(self):
        tasks = normalizeHomeCardTasks(
            [
                {
                    "name": "",
                    "time": "99:99:99",
                    "weeks": "all",
                    "mode": "unknown",
                    "actions": None,
                    "enabled": "false",
                }
            ]
        )

        self.assertEqual(tasks[0]["name"], "未命名任务")
        self.assertEqual(tasks[0]["time"], "00:00:00")
        self.assertEqual(tasks[0]["weeks"], [])
        self.assertEqual(tasks[0]["mode"], EXISTING_HOME_CARD_TASK)
        self.assertEqual(tasks[0]["trigger"], SCHEDULED_HOME_CARD_TRIGGER)
        self.assertEqual(tasks[0]["event"], APPLICATION_STARTUP_EVENT)
        self.assertEqual(tasks[0]["operation"], OPEN_HOME_CARD_ACTION)
        self.assertEqual(tasks[0]["actions"], [])
        self.assertFalse(tasks[0]["enabled"])

    def testApplicationTriggersAndCloseActionsArePreserved(self):
        task = existing_task()
        task.update(
            {
                "trigger": APPLICATION_HOME_CARD_TRIGGER,
                "event": SILENT_STARTUP_EVENT,
                "operation": CLOSE_HOME_CARD_ACTION,
            }
        )

        normalized = normalizeHomeCardTasks([task])[0]

        self.assertEqual(normalized["trigger"], APPLICATION_HOME_CARD_TRIGGER)
        self.assertEqual(normalized["event"], SILENT_STARTUP_EVENT)
        self.assertEqual(normalized["operation"], CLOSE_HOME_CARD_ACTION)

    def testProcessGuardKeepsItsProgramAndOtherTasksGetAnEmptyOne(self):
        guard = existing_task()
        guard.update(
            {
                "trigger": PROCESS_GUARD_TRIGGER,
                "program": {
                    "target": " C:\\Tools\\guard.exe ",
                    "arguments": "--tray",
                    "working_dir": "C:\\Tools",
                },
            }
        )

        normalized, other = normalizeHomeCardTasks([guard, custom_task()])

        self.assertEqual(normalized["trigger"], PROCESS_GUARD_TRIGGER)
        self.assertEqual(
            normalized["program"],
            {
                "target": "C:\\Tools\\guard.exe",
                "arguments": "--tray",
                "working_dir": "C:\\Tools",
            },
        )
        self.assertEqual(
            other["program"],
            {"target": "", "arguments": "", "working_dir": ""},
        )


class HomeCardTaskUiTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        isolateCfg(self)
        cfg.set(cfg.homeCardTasks, [])

    def testFormUsesTouchPickerAndExcludesItselfFromExistingCards(self):
        form, widgets = createHomeCardTaskForm(None, home_cards())
        self.addCleanup(form.deleteLater)

        self.assertIsInstance(widgets["timePicker"], TouchTimePicker)
        self.assertEqual(
            set(widgets["homeCards"]),
            {"全屏投送", "custom:one", "app:7:0"},
        )
        self.assertNotIn(HOME_CARD_TASK_KEY, widgets["homeCards"])
        self.assertEqual(widgets["homeCardCombo"].currentText(), "全屏投送")
        self.assertFalse(widgets["operationCard"].isHidden())
        self.assertEqual(homeCardTaskData(widgets)["actions"], [])
        widgets["modeCombo"].setCurrentIndex(
            widgets["modeCombo"].findData(CUSTOM_HOME_CARD_TASK)
        )
        self.assertEqual(homeCardTaskData(widgets)["actions"], [])

    def testApplicationTriggerReplacesTimeAndWeekControls(self):
        form, widgets = createHomeCardTaskForm(None, home_cards())
        self.addCleanup(form.deleteLater)

        widgets["triggerCombo"].setCurrentIndex(
            widgets["triggerCombo"].findData(APPLICATION_HOME_CARD_TRIGGER)
        )
        widgets["eventCombo"].setCurrentIndex(
            widgets["eventCombo"].findData(APPLICATION_QUIT_EVENT)
        )

        self.assertTrue(widgets["timeCard"].isHidden())
        self.assertTrue(widgets["weekCard"].isHidden())
        self.assertFalse(widgets["eventCard"].isHidden())
        self.assertEqual(widgets["eventCombo"].currentText(), "电教猫关闭时")
        data = homeCardTaskData(widgets)
        self.assertEqual(data["trigger"], APPLICATION_HOME_CARD_TRIGGER)
        self.assertEqual(data["event"], APPLICATION_QUIT_EVENT)

    def testProcessGuardAsksForAProgramInsteadOfATimeOrCard(self):
        form, widgets = createHomeCardTaskForm(None, home_cards())
        self.addCleanup(form.deleteLater)

        widgets["triggerCombo"].setCurrentIndex(
            widgets["triggerCombo"].findData(PROCESS_GUARD_TRIGGER)
        )
        widgets["programInput"].setText("C:\\Class\\ClassApp.exe")
        widgets["argumentsInput"].setText("--tray")
        widgets["workingDirInput"].setText("C:\\Class")

        self.assertEqual(widgets["triggerCombo"].currentText(), "进程守护")
        for name in ("programCard", "argumentsCard", "workingDirCard"):
            self.assertFalse(widgets[name].isHidden(), name)
        for name in (
            "timeCard",
            "weekCard",
            "eventCard",
            "modeCard",
            "homeCardCard",
            "operationCard",
            "actionCard",
        ):
            self.assertTrue(widgets[name].isHidden(), name)
        data = homeCardTaskData(widgets)
        self.assertEqual(data["trigger"], PROCESS_GUARD_TRIGGER)
        self.assertEqual(
            data["program"],
            {
                "target": "C:\\Class\\ClassApp.exe",
                "arguments": "--tray",
                "working_dir": "C:\\Class",
            },
        )

    def testNewProcessGuardNeedsAnExistingExeThatIsNotGuardedYet(self):
        directory = isolateCfg(self)
        program = directory / "ClassApp.exe"
        program.write_bytes(b"MZ")
        notes = directory / "notes.txt"
        notes.write_text("", encoding="utf-8")
        guarded = directory / "Guarded.exe"
        guarded.write_bytes(b"MZ")
        cfg.set(
            cfg.homeCardTasks,
            [
                {
                    **existing_task(),
                    "trigger": PROCESS_GUARD_TRIGGER,
                    "program": {"target": str(guarded)},
                    "enabled": False,
                }
            ],
        )
        parent = QWidget()
        parent.resize(900, 700)
        self.addCleanup(parent.deleteLater)
        dialog = AddHomeCardTaskDialog(home_cards(), parent)
        self.addCleanup(dialog.deleteLater)
        widgets = dialog.formWidgets
        widgets["triggerCombo"].setCurrentIndex(
            widgets["triggerCombo"].findData(PROCESS_GUARD_TRIGGER)
        )

        for target in ("", str(notes), str(directory / "gone.exe"), str(guarded)):
            with self.subTest(target=target):
                widgets["programInput"].setText(target)
                self.assertFalse(dialog.validate())

        widgets["programInput"].setText(str(program))
        self.assertTrue(dialog.validate())
        self.assertEqual(dialog.getData()["program"]["target"], str(program))

    def testCloseActionIsOnlyAvailableForDefaultHomeCards(self):
        form, widgets = createHomeCardTaskForm(None, home_cards())
        self.addCleanup(form.deleteLater)
        widgets["operationCombo"].setCurrentIndex(
            widgets["operationCombo"].findData(CLOSE_HOME_CARD_ACTION)
        )

        self.assertEqual(homeCardTaskData(widgets)["operation"], CLOSE_HOME_CARD_ACTION)
        widgets["homeCardCombo"].setCurrentIndex(
            widgets["homeCardCombo"].findData("custom:one")
        )
        self.assertTrue(widgets["operationCard"].isHidden())
        self.assertEqual(homeCardTaskData(widgets)["operation"], OPEN_HOME_CARD_ACTION)

    def testSwitchingModesKeepsExistingTargetAndCustomActions(self):
        data = custom_task()
        data.update({"targetKey": "custom:one", "targetTitle": "课程表"})
        form, widgets = createHomeCardTaskForm(None, home_cards(), data)
        self.addCleanup(form.deleteLater)

        widgets["modeCombo"].setCurrentIndex(
            widgets["modeCombo"].findData(EXISTING_HOME_CARD_TASK)
        )
        existing = homeCardTaskData(widgets)
        widgets["modeCombo"].setCurrentIndex(
            widgets["modeCombo"].findData(CUSTOM_HOME_CARD_TASK)
        )
        custom = homeCardTaskData(widgets)

        self.assertEqual(existing["targetKey"], "custom:one")
        self.assertEqual(custom["actions"], data["actions"])

    def testMissingTargetIsShownWithoutPointingAtAnotherCard(self):
        data = existing_task()
        data.update({"targetKey": "custom:missing", "targetTitle": "旧卡片"})
        form, widgets = createHomeCardTaskForm(None, home_cards(), data)
        self.addCleanup(form.deleteLater)

        self.assertEqual(widgets["homeCardCombo"].currentData(), "custom:missing")
        self.assertIn("已失效", widgets["homeCardCombo"].currentText())

    def testCardRefreshOnlySavesWhenReferencedTitleChanges(self):
        cfg.set(cfg.homeCardTasks, [existing_task()])
        page = HomeCardTaskPage(home_cards())
        self.addCleanup(page.deleteLater)

        page.setHomeCards(home_cards())
        self.assertFalse(page._savePending)

        renamed = home_cards()
        renamed[0]["title"] = "投送新名称"
        page.setHomeCards(renamed)
        self.assertTrue(page._savePending)
        page.flushPendingSave()
        self.assertEqual(
            cfg.homeCardTasks.value[0]["targetTitle"],
            "投送新名称",
        )

    def testMissingTargetIsMarkedInvalidInTaskSummary(self):
        task = existing_task()
        task.update({"targetKey": "custom:missing", "targetTitle": "旧卡片"})
        cfg.set(cfg.homeCardTasks, [task])
        page = HomeCardTaskPage(home_cards())
        self.addCleanup(page.deleteLater)

        self.assertIn("旧卡片（已失效）", page._cards[0]._summary())

    def testProcessGuardSummaryNamesTheProgramAndWhyItStopped(self):
        task = {
            **existing_task(),
            "trigger": PROCESS_GUARD_TRIGGER,
            "program": {"target": "C:\\Class\\ClassApp.exe"},
        }
        cfg.set(cfg.homeCardTasks, [task])
        page = HomeCardTaskPage(home_cards())
        self.addCleanup(page.deleteLater)
        card = page._cards[0]
        self.assertEqual(card._summary(), "进程守护 · ClassApp.exe")

        for reason, shown in (
            (REPEATED_EXIT, REPEATED_EXIT),
            (MISSING_PROGRAM, MISSING_PROGRAM),
            ("拒绝访问。", "无法启动"),
        ):
            with self.subTest(reason=reason):
                page.setGuardStops({task["id"]: reason})
                self.assertEqual(
                    card.expandCard.card.contentLabel.text(),
                    f"进程守护 · ClassApp.exe（已停止：{shown}）",
                )

        page.setGuardStops({})
        self.assertEqual(
            card.expandCard.card.contentLabel.text(), "进程守护 · ClassApp.exe"
        )

    def guardCard(self, target="C:\\Class\\ClassApp.exe"):
        task = {
            **existing_task(),
            "trigger": PROCESS_GUARD_TRIGGER,
            "program": {"target": target},
        }
        cfg.set(cfg.homeCardTasks, [task])
        page = HomeCardTaskPage(home_cards())
        self.addCleanup(page.deleteLater)
        return page, page._cards[0]

    def testProcessGuardProgramIsSavedWhenEditingFinishesNotWhileTyping(self):
        directory = isolateCfg(self)
        program = directory / "New.exe"
        program.write_bytes(b"MZ")
        page, card = self.guardCard()

        for name, value in (
            ("programInput", str(program)),
            ("argumentsInput", "--tray"),
            ("workingDirInput", str(directory)),
        ):
            card.formWidgets[name].setText(value)
        self.assertFalse(page._savePending)

        card.formWidgets["programInput"].editingFinished.emit()
        self.assertTrue(page._savePending)
        self.assertEqual(
            card.data["program"],
            {
                "target": str(program),
                "arguments": "--tray",
                "working_dir": str(directory),
            },
        )

    def testInlineProgramThatCannotBeGuardedIsPutBackWithTheReason(self):
        page, card = self.guardCard()
        programInput = card.formWidgets["programInput"]
        programInput.setText("C:\\Class\\readme.txt")

        with patch("app.view.pages.home_card_task_page.InfoBar.error") as showError:
            programInput.editingFinished.emit()

        self.assertFalse(page._savePending)
        self.assertEqual(programInput.text(), "C:\\Class\\ClassApp.exe")
        self.assertIn(".exe", showError.call_args.args[1])

    def testPageDebouncesEditsAndFlushesLatestTask(self):
        cfg.set(cfg.homeCardTasks, [existing_task()])
        page = HomeCardTaskPage(home_cards())
        self.addCleanup(page.deleteLater)
        card = page._cards[0]

        card.formWidgets["nameInput"].setText("新的任务名")
        self.assertTrue(page._savePending)
        page.flushPendingSave()

        self.assertEqual(cfg.homeCardTasks.value[0]["name"], "新的任务名")
        self.assertFalse(page._savePending)

    def testPageMasterSwitchDisablesCardsWithoutChangingTaskState(self):
        tasks = cfg.homeCardTasks.value
        enabled = cfg.homeCardTasksEnabled.value
        page = None
        try:
            cfg.set(cfg.homeCardTasks, [existing_task()])
            cfg.set(cfg.homeCardTasksEnabled, False)
            page = HomeCardTaskPage(home_cards())

            self.assertFalse(page.masterSwitch.switchButton.isChecked())
            self.assertFalse(page.addButton.isEnabled())
            self.assertFalse(page._cards[0].isEnabled())
            self.assertTrue(cfg.homeCardTasks.value[0]["enabled"])

            page.masterSwitch.switchButton.setChecked(True)
            self.assertTrue(cfg.homeCardTasksEnabled.value)
            self.assertTrue(page.addButton.isEnabled())
            self.assertTrue(page._cards[0].isEnabled())
            self.assertTrue(cfg.homeCardTasks.value[0]["enabled"])
        finally:
            if page is not None:
                page.deleteLater()
                QApplication.sendPostedEvents(
                    None,
                    QEvent.Type.DeferredDelete,
                )
            cfg.set(cfg.homeCardTasks, tasks)
            cfg.set(cfg.homeCardTasksEnabled, enabled)

    def testTaskListScrollKeepsPageHeaderFixed(self):
        with patch.object(
            HomeCardTaskPage,
            "_loadTasks",
            lambda page: setattr(page, "currentTasks", []),
        ):
            page = HomeCardTaskPage(home_cards())
        self.addCleanup(page.deleteLater)
        page.emptyLabel.hide()
        rows = []
        for _ in range(8):
            row = QWidget(page.view)
            row.setFixedHeight(80)
            page.cardLayout.addWidget(row)
            rows.append(row)
        page.resize(720, 300)
        page.show()
        self.app.processEvents()

        scrollBar = page.scrollArea.verticalScrollBar()
        self.assertGreater(scrollBar.maximum(), 0)
        self.assertGreater(
            QScroller.grabbedGesture(page.scrollArea.viewport()).value,
            0,
        )
        titlePosition = page.titleLabel.mapTo(page, QPoint())
        firstRowPosition = rows[0].mapTo(page, QPoint())

        scrollBar.setValue(scrollBar.maximum())
        self.app.processEvents()

        self.assertEqual(page.titleLabel.mapTo(page, QPoint()), titlePosition)
        self.assertLess(
            rows[0].mapTo(page, QPoint()).y(),
            firstRowPosition.y(),
        )


class HomeCardTaskRuntimeTest(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        isolateCfg(self)
        cfg.set(cfg.homeCardTasks, [])
        cfg.set(cfg.homeCardTasksEnabled, True)
        self.quotaPatcher = patch.object(SettingPage, "_refreshAIQuota")
        self.quotaPatcher.start()
        with (
            patch.object(MainWindow, "_startMachineRegistration"),
            patch.object(MainWindow, "checkForUpdates"),
            patch("app.view.windows.main_window.SystemTrayIcon"),
        ):
            self.window = MainWindow(isSilent=True)
            QApplication.processEvents()

    def tearDown(self):
        self.window.tray = None
        self.window._shutdownResources()
        self.window.deleteLater()
        QApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
        self.app.processEvents()
        self.quotaPatcher.stop()

    def testExistingCardTaskUsesStableHomeCardKey(self):
        with patch.object(self.window, "_executeHomeCard", return_value=True) as execute:
            self.window._handleHomeCardTask(existing_task())

        execute.assert_called_once_with("全屏投送", interactive=False)

    def testExistingCardTaskCannotTargetItsOwnManagementCard(self):
        task = existing_task()
        task["targetKey"] = HOME_CARD_TASK_KEY
        with (
            patch.object(self.window, "_executeHomeCard") as execute,
            patch.object(self.window, "_showHomeCardTaskError") as showError,
        ):
            self.window._handleHomeCardTask(task)

        execute.assert_not_called()
        showError.assert_called_once()

    def testScheduleRunsHomeCardTaskOnceAcrossSkippedSecond(self):
        task = existing_task()
        timezone = datetime.now().astimezone().tzinfo
        with patch.object(self.window, "_handleHomeCardTask") as execute:
            checkScheduleAt(
                self.window,
                datetime(2026, 8, 17, 7, 59, 59, tzinfo=timezone),
                [],
                [],
                [task],
            )
            checkScheduleAt(
                self.window,
                datetime(2026, 8, 17, 8, 0, 1, tzinfo=timezone),
                [],
                [],
                [task],
            )
            checkScheduleAt(
                self.window,
                datetime(2026, 8, 17, 8, 0, 2, tzinfo=timezone),
                [],
                [],
                [task],
            )

        execute.assert_called_once_with(task)

    def testApplicationTriggeredTaskIsIgnoredByTimeScheduler(self):
        task = existing_task()
        task.update(
            {
                "trigger": APPLICATION_HOME_CARD_TRIGGER,
                "event": APPLICATION_STARTUP_EVENT,
            }
        )
        timezone = datetime.now().astimezone().tzinfo
        with patch.object(self.window, "_handleHomeCardTask") as execute:
            checkScheduleAt(
                self.window,
                datetime(2026, 8, 17, 8, 0, 0, tzinfo=timezone),
                [],
                [],
                [task],
            )

        execute.assert_not_called()

    def testApplicationEventOnlyRunsMatchingEnabledTasks(self):
        startup = existing_task()
        startup.update(
            {
                "trigger": APPLICATION_HOME_CARD_TRIGGER,
                "event": APPLICATION_STARTUP_EVENT,
            }
        )
        silent = {**startup, "id": "silent", "event": SILENT_STARTUP_EVENT}
        disabled = {
            **startup,
            "id": "disabled",
            "enabled": False,
        }
        cfg.set(cfg.homeCardTasks, [startup, silent, disabled])

        with patch.object(self.window, "_handleHomeCardTask") as execute:
            self.window._runApplicationHomeCardTasks(APPLICATION_STARTUP_EVENT)

        self.assertEqual(execute.call_count, 1)
        self.assertEqual(execute.call_args.args[0]["id"], startup["id"])

    def testMasterSwitchBlocksApplicationTriggeredTasks(self):
        task = existing_task()
        task.update(
            {
                "trigger": APPLICATION_HOME_CARD_TRIGGER,
                "event": APPLICATION_STARTUP_EVENT,
            }
        )
        cfg.set(cfg.homeCardTasks, [task])
        cfg.set(cfg.homeCardTasksEnabled, False)

        with patch.object(self.window, "_handleHomeCardTask") as execute:
            self.window._runApplicationHomeCardTasks(APPLICATION_STARTUP_EVENT)

        execute.assert_not_called()
        self.assertTrue(cfg.homeCardTasks.value[0]["enabled"])

    def testNormalAndSilentStartupDispatchExpectedApplicationEvents(self):
        for isSilent, expected in (
            (False, [APPLICATION_STARTUP_EVENT]),
            (True, [APPLICATION_STARTUP_EVENT, SILENT_STARTUP_EVENT]),
        ):
            with (
                self.subTest(isSilent=isSilent),
                patch.object(MainWindow, "_startMachineRegistration"),
                patch.object(MainWindow, "checkForUpdates"),
                patch.object(MainWindow, "_runApplicationHomeCardTasks") as runTasks,
                patch("app.view.windows.main_window.SystemTrayIcon"),
            ):
                window = MainWindow(isSilent=isSilent)
                try:
                    QApplication.processEvents()
                    self.assertEqual(
                        [call.args[0] for call in runTasks.call_args_list],
                        expected,
                    )
                finally:
                    window.tray = None
                    window._shutdownResources()
                    window.deleteLater()

    def testRestartToRenameLeavesApplicationEventsToTheNextProcess(self):
        # 自动换伪装产品名到了日子：这个进程马上退出重启，启动时的任务由重启回来的那个做，不做两遍。
        with (
            patch.object(MainWindow, "_startMachineRegistration"),
            patch.object(MainWindow, "checkForUpdates"),
            patch.object(
                MainWindow,
                "_maybeAutoRotateDisguise",
                lambda window: window._shutdownResources(),
            ),
            patch.object(MainWindow, "_runApplicationHomeCardTasks") as runTasks,
            patch("app.view.windows.main_window.SystemTrayIcon"),
        ):
            window = MainWindow(isSilent=True)
            try:
                QApplication.processEvents()
                runTasks.assert_not_called()
            finally:
                window.tray = None
                window._shutdownResources()
                window.deleteLater()

    def testCloseTaskSkipsUnopenedFeatureWithoutLoadingItsPage(self):
        task = existing_task()
        task["operation"] = CLOSE_HOME_CARD_ACTION
        with (
            patch.object(self.window, "_executeHomeCard") as execute,
            patch.object(self.window, "_showHomeCardTaskError") as showError,
        ):
            self.window._handleHomeCardTask(task)

        self.assertIsNone(self.window.broadcastEditPage)
        execute.assert_not_called()
        showError.assert_not_called()

    def testCloseTaskClosesActiveCountdownWithoutConfirmation(self):
        page = self.window._getCountdownPage()
        page.countdownWin.show()
        task = existing_task()
        task.update(
            {
                "targetKey": "考试倒计时",
                "targetTitle": "考试倒计时",
                "operation": CLOSE_HOME_CARD_ACTION,
            }
        )

        self.window._handleHomeCardTask(task)

        self.assertFalse(page.countdownWin.isVisible())

    def testCloseTaskAlsoClosesMinimizedProjection(self):
        page = self.window._getBroadcastEditPage()
        page.titleInput.setText("正在投送")
        page.contentInput.setPlainText("正文")
        page._onBroadcast()
        page.broadcastWin.minimizeToMini()
        task = existing_task()
        task["operation"] = CLOSE_HOME_CARD_ACTION

        self.window._handleHomeCardTask(task)

        self.assertFalse(page.broadcastWin.isVisible())
        self.assertFalse(page.broadcastWin.miniWindow.isVisible())
        self.assertFalse(cfg.lastBroadcast.value["active"])

    def testTrayQuitRunsCloseTaskBeforeShuttingDownResources(self):
        task = existing_task()
        task.update(
            {
                "trigger": APPLICATION_HOME_CARD_TRIGGER,
                "event": APPLICATION_QUIT_EVENT,
                "operation": CLOSE_HOME_CARD_ACTION,
            }
        )
        cfg.set(cfg.homeCardTasks, [task])
        with (
            patch.object(self.window, "_closeHomeCard") as closeCard,
            patch("app.view.windows.main_window.QApplication.quit"),
        ):
            self.window.requestQuit()

        closeCard.assert_called_once_with("全屏投送")
        self.assertTrue(self.window._resourcesShutdown)

    def testTrayQuitWaitsForCustomTaskWithoutBlockingTheUi(self):
        task = custom_task()
        task.update(
            {
                "trigger": APPLICATION_HOME_CARD_TRIGGER,
                "event": APPLICATION_QUIT_EVENT,
            }
        )
        cfg.set(cfg.homeCardTasks, [task])
        with (
            patch("app.common.home_cards.executeAction", return_value=None) as execute,
            patch("app.view.windows.main_window.QApplication.quit") as quitApp,
        ):
            self.window.requestQuit()
            self.assertFalse(self.window._resourcesShutdown)
            # 动作在工作线程里跑完才发信号回来；机器一忙，固定等 50 ms 不够。
            deadline = time.monotonic() + 5
            while not quitApp.called and time.monotonic() < deadline:
                QTest.qWait(10)

        execute.assert_called_once()
        quitApp.assert_called_once_with()
        self.assertTrue(self.window._resourcesShutdown)

    def testFinishedWorkerIsNotDeletedWhileItIsStillNotifying(self):
        # 关闭时的任务做完要通知两处；工作线程才通知了一处，对象就被删掉的话，电教猫收不到第二处，退不出去。
        aliveWhenDeleted = []

        class Worker(ActionSequenceWorker):
            def _run(self):
                self.finished.emit(self.cardId, [])
                time.sleep(0.2)

            def deleteLater(self):
                aliveWhenDeleted.append(self._thread.is_alive())
                super().deleteLater()

        with patch("app.view.windows.main_window.ActionSequenceWorker", Worker):
            self.window._handleHomeCardTask(custom_task())
            deadline = time.monotonic() + 5
            while not aliveWhenDeleted and time.monotonic() < deadline:
                QTest.qWait(10)

        self.assertEqual(aliveWhenDeleted, [False])

    def testCustomTaskReadsLatestActionsByStableId(self):
        task = custom_task()
        cfg.set(cfg.homeCardTasks, [task])

        self.assertEqual(
            self.window._getHomeCardTaskActions(task["id"]),
            task["actions"],
        )
        cfg.set(cfg.homeCardTasks, [])
        self.assertIsNone(self.window._getHomeCardTaskActions(task["id"]))

    def testRunningCustomTaskIsNotStartedTwice(self):
        task = custom_task()
        self.window._homeCardTaskWorkers[task["id"]] = object()
        with patch("app.view.windows.main_window.ActionSequenceWorker") as worker:
            self.window._handleHomeCardTask(task)

        worker.assert_not_called()
        self.window._homeCardTaskWorkers.clear()


class HomeCardTaskMigrationTest(TestCase):
    def testRenameKeepsOrderVisibilityAndTraySelection(self):
        isolateCfg(self)
        cfg.set(
            cfg.homeCardOrder,
            ["全屏投送", "定时任务", "定时播报"],
            save=False,
        )
        cfg.set(
            cfg.visibleDefaultHomeCards,
            ["全屏投送", "定时播报"],
            save=False,
        )
        cfg.set(cfg.trayHomeCardKeys, ["定时任务"], save=False)
        cfg.set(cfg.homeCardSchemaVersion, 2, save=False)

        migrateConfig()

        self.assertEqual(
            cfg.homeCardOrder.value,
            ["全屏投送", "自动任务", "定时播报"],
        )
        self.assertEqual(
            cfg.visibleDefaultHomeCards.value,
            ["全屏投送", "定时播报"],
        )
        self.assertEqual(cfg.trayHomeCardKeys.value, ["自动任务"])
        self.assertEqual(
            cfg.homeCardSchemaVersion.value,
            HOME_CARD_SCHEMA_VERSION,
        )
