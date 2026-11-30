import os
import sqlite3
import tempfile
import unittest
from contextlib import closing
from datetime import datetime, timedelta
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import MagicMock, patch

from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QScroller, QWidget

from app.common import ai_markdown as client_ai_markdown
from app.config.cfg import cfg
from app.view.components.busy_glow import GLOW_MARGIN
from app.view.pages.broadcast_page import (
    AIMarkdownDialog,
    BroadcastEditPage,
    BroadcastWindow,
    _AIMarkdownRequest,
    _iterSseContent,
)
from app.view.pages.setting_page import CUSTOM_STYLE_PLACEHOLDER, SettingPage
from app.view.windows.main_window import MachineRegistrationWorker, MainWindow
from server import ai_markdown
from tests.support import isolateCfg


class AIMarkdownTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def setUp(self):
        isolateCfg(self)
        cfg.set(cfg.broadcastMarkdownEnabled, False)

    def testEditorControlsAndStreamParsing(self):
        page = BroadcastEditPage()
        self.addCleanup(page.close)

        self.assertEqual(page.titleInput.height(), 48)
        self.assertFalse(page.aiBtn.isEnabled())
        page.markdownCheckBox.setChecked(True)
        self.assertTrue(page.aiBtn.isEnabled())
        self.assertEqual(
            list(
                _iterSseContent(
                    [
                        'data: {"choices":[{"delta":{"content":"**【语文】**"}}]}',
                        'data: {"choices":[{"delta":{"content":"\\n- 作业"}}]}',
                        'data: {"choices":[{"delta":{"content":""},'
                        '"finish_reason":"stop"}]}',
                        "data: [DONE]",
                    ]
                )
            ),
            ["**【语文】**", "\n- 作业"],
        )

    def testIncompleteStreamIsRejected(self):
        with self.assertRaisesRegex(RuntimeError, "未正常结束"):
            list(
                _iterSseContent(
                    ['data: {"choices":[{"delta":{"content":"半截内容"}}]}']
                )
            )

        with self.assertRaisesRegex(RuntimeError, "输出过长"):
            list(
                _iterSseContent(
                    [
                        'data: {"choices":[{"delta":{"content":""},'
                        '"finish_reason":"length"}]}'
                    ]
                )
            )

        with self.assertRaisesRegex(RuntimeError, "未正常完成"):
            list(
                _iterSseContent(
                    [
                        'data: {"choices":[{"delta":{"content":""},'
                        '"finish_reason":"content_filter"}]}',
                        "data: [DONE]",
                    ]
                )
            )

    def testAIDialogFitsSmallWindowAndRingsInputWithBusyGlow(self):
        parent = QWidget()
        parent.resize(500, 400)
        parent.show()
        self.addCleanup(parent.close)

        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            dialog = AIMarkdownDialog("", parent)
        self.addCleanup(dialog.close)
        dialog.show()
        self.app.processEvents()

        self.assertTrue(dialog._quotaTimer.isActive())
        self.assertEqual(dialog._quotaTimer.interval(), 30_000)
        self.assertNotIn("高峰", dialog.quotaLabel.text())
        self.assertTrue(dialog.rect().contains(dialog.widget.geometry()))
        inputBottom = dialog.inputEdit.mapTo(
            dialog.widget, dialog.inputEdit.rect().bottomLeft()
        ).y()
        quotaTop = dialog.quotaLabel.mapTo(
            dialog.widget, dialog.quotaLabel.rect().topLeft()
        ).y()
        self.assertLess(inputBottom, quotaTop)

        # Busy Glow 画在覆盖层上，输入框的 Fluent 样式表全程不变——旧实现每帧重写它，
        # 连带把滚动条换成了 Qt 原生外观。
        styleBefore = dialog.inputEdit.styleSheet()
        dialog._glow.start()
        self.assertTrue(dialog._glow.isRunning())
        self.assertTrue(dialog._glow.isVisible())
        self.assertEqual(dialog.inputEdit.styleSheet(), styleBefore)
        # 覆盖层向外让出的空间要罩得住输入框加两侧光晕。
        self.assertEqual(
            dialog._glow.geometry(),
            dialog.inputEdit.geometry().adjusted(
                -GLOW_MARGIN, -GLOW_MARGIN, GLOW_MARGIN, GLOW_MARGIN
            ),
        )
        dialog._glow.stop(immediate=True)
        self.assertFalse(dialog._glow.isRunning())
        self.assertEqual(dialog.inputEdit.styleSheet(), styleBefore)

        dialog._onQuotaReceived(8, 15, 2, True, "DJ-000123")
        self.assertIn("每天 0 点刷新", dialog.quotaLabel.text())
        self.assertIn("9:00–12:00、14:00–18:00", dialog.quotaLabel.text())
        self.assertIn("当前每次扣 2 点", dialog.quotaLabel.text())
        self.assertIn("设置", dialog.quotaLabel.text())
        dialog._onQuotaReceived(-1, 15, 1, None, "")
        self.assertIn("暂时无法获取", dialog.quotaLabel.text())
        self.assertNotIn("高峰", dialog.quotaLabel.text())
        dialog.inputEdit.setPlainText("作业")
        dialog._remaining = None
        dialog._refreshStartButton()
        self.assertFalse(dialog.yesButton.isEnabled())

        parent.resize(760, 500)
        self.app.processEvents()
        self.assertEqual(dialog.widget.width(), 680)

    def testAIDialogCanCancelAnActiveStreamAndBatchesChunks(self):
        parent = QWidget()
        self.addCleanup(parent.close)
        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            dialog = AIMarkdownDialog("原内容", parent)
        self.addCleanup(dialog.close)
        request = MagicMock()
        dialog._running = True
        dialog._request = request

        dialog.reject()

        request.cancel.assert_called_once_with()
        self.assertIsNone(dialog._request)
        self.assertFalse(dialog._running)

        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            batchingDialog = AIMarkdownDialog("", parent)
        self.addCleanup(batchingDialog.close)
        batchingDialog.inputEdit.clear()
        for chunk in ("第一段", "第二段", "第三段"):
            batchingDialog._appendChunk(chunk)
        self.assertTrue(batchingDialog._flushTimer.isActive())
        self.assertEqual(batchingDialog.inputEdit.toPlainText(), "")

        batchingDialog._flushTimer.stop()
        batchingDialog._flushChunks()

        self.assertEqual(batchingDialog.resultText(), "第一段第二段第三段")
        self.assertEqual(
            batchingDialog.inputEdit.toPlainText(), "第一段第二段第三段"
        )

    def testFailedStreamDiscardsChunksThatHaveNotBeenPainted(self):
        parent = QWidget()
        self.addCleanup(parent.close)
        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            dialog = AIMarkdownDialog("原内容", parent)
        self.addCleanup(dialog.close)
        dialog.inputEdit.clear()
        dialog._appendChunk("不完整结果")

        with (
            patch.object(dialog, "_refreshQuota"),
            patch("app.view.pages.broadcast_page.MessageBox") as messageBox,
        ):
            dialog._onConversionFailed("流式响应中断", 10, 15, 1)

        dialog._flushChunks()
        self.assertFalse(dialog._flushTimer.isActive())
        self.assertEqual(dialog.inputEdit.toPlainText(), "原内容")
        self.assertEqual(dialog.resultText(), "")
        messageBox.return_value.exec.assert_called_once_with()

    def testLongTextAreasSupportNativeTouchScrolling(self):
        page = BroadcastEditPage()
        window = BroadcastWindow()
        parent = QWidget()
        self.addCleanup(page.close)
        self.addCleanup(window.close)
        self.addCleanup(parent.close)
        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            dialog = AIMarkdownDialog("", parent)
        self.addCleanup(dialog.close)

        for viewport in (
            page.contentInput.viewport(),
            window.contentEdit.viewport(),
            dialog.inputEdit.viewport(),
        ):
            self.assertTrue(QScroller.hasScroller(viewport))

    def testAIStyleSettings(self):
        cfg.set(cfg.aiMarkdownCustomStyleEnabled, False)
        cfg.set(cfg.aiMarkdownCustomStyle, "")
        cfg.set(cfg.aiMarkdownMachineCode, "DJ-000123")
        with patch.object(SettingPage, "_refreshAIQuota"):
            page = SettingPage()
            page.show()
        self.addCleanup(page.close)
        self.assertNotIn("高峰", page.aiQuotaCard.contentLabel.text())

        self.assertEqual(
            page.aiStyleCard.textEdit.placeholderText(),
            CUSTOM_STYLE_PLACEHOLDER,
        )
        self.assertEqual(page.aiStyleCard.view.maximumHeight(), 0)
        page.aiStyleCard.switchButton.setChecked(True)
        QTest.qWait(250)
        self.assertTrue(cfg.aiMarkdownCustomStyleEnabled.value)
        self.assertGreater(page.aiStyleCard.view.maximumHeight(), 0)

        page.aiStyleCard.textEdit.setPlainText("只使用列表")
        page.hide()
        self.app.processEvents()
        self.assertEqual(cfg.aiMarkdownCustomStyle.value, "只使用列表")

        page.aiStyleCard.textEdit.setPlainText("a" * 4001)
        self.assertEqual(
            len(page.aiStyleCard.textEdit.toPlainText()),
            4000,
        )
        self.assertIn("已截去", page.aiStyleCard.limitLabel.text())
        page.aiStyleCard.flushPendingSave()
        self.assertEqual(len(cfg.aiMarkdownCustomStyle.value), 4000)

        page._onAIQuotaReceived(8, 15, 2, True, "DJ-000124")
        self.assertEqual(page.aiQuotaLabel.text(), "8 / 15")
        self.assertEqual(page.aiMachineCodeLabel.text(), "DJ-000124")
        self.assertEqual(cfg.aiMarkdownMachineCode.value, "DJ-000124")
        self.assertIn(
            "9:00–12:00、14:00–18:00",
            page.aiQuotaCard.contentLabel.text(),
        )
        page._onAIQuotaReceived(8, 15, 1, False, "")
        self.assertNotIn("高峰", page.aiQuotaCard.contentLabel.text())
        page._onAIQuotaReceived(-1, -1, 1, None, "")
        self.assertNotIn("高峰", page.aiQuotaCard.contentLabel.text())

    def testMainWindowReportsToTheServerOnEveryStartup(self):
        cfg.set(cfg.aiMarkdownMachineCode, "DJ-000123")
        window = SimpleNamespace(_onMachineRegistered=lambda code: None)
        with patch("app.view.windows.main_window.threading.Thread") as thread:
            MainWindow._startMachineRegistration(window)
        thread.return_value.start.assert_called_once_with()
        self.assertIsInstance(window.machineRegistrationWorker, MachineRegistrationWorker)

    def testFailedStartupReportIsRetriedUntilItGetsThrough(self):
        # 开机自启时网络常常还没通，报到失败就隔一阵再试，越来越疏，直到成功。
        with (
            patch.object(MainWindow, "_startMachineRegistration") as start,
            patch.object(MainWindow, "checkForUpdates"),
            patch("app.view.windows.main_window.SystemTrayIcon"),
        ):
            window = MainWindow(isSilent=True)
            self.addCleanup(window.deleteLater)
            self.addCleanup(window._shutdownResources)
            retry = window._registrationRetryTimer
            delays = []
            for _ in range(7):
                window._onMachineRegistered("")
                self.assertTrue(retry.isActive())
                delays.append(retry.interval() // 1000)
                retry.stop()
                retry.timeout.emit()
            self.assertEqual(delays, [30, 60, 120, 300, 600, 600, 600])
            self.assertEqual(start.call_count, 1 + 7)

            window._onMachineRegistered("DJ-000777")
            self.assertFalse(retry.isActive())
            self.assertEqual(cfg.aiMarkdownMachineCode.value, "DJ-000777")

            window._onMachineRegistered("")
            window._shutdownResources()
            self.assertFalse(retry.isActive())
            window._onMachineRegistered("")
            self.assertFalse(retry.isActive())

    def testClientRegistersMachineOnFirstStartup(self):
        response = MagicMock()
        response.json.return_value = {"machine_code": "DJ-000321"}
        with patch.object(
            client_ai_markdown.requests,
            "post",
            return_value=response,
        ) as post:
            self.assertEqual(client_ai_markdown.registerMachine(), "DJ-000321")
        self.assertTrue(post.call_args.args[0].endswith("/register"))
        self.assertEqual(len(post.call_args.kwargs["json"]["machine_id"]), 64)

        response.json.return_value = {
            "remaining": 9,
            "limit": 15,
            "cost": 1,
            "peak_enabled": False,
            "machine_code": "DJ-000321",
        }
        with patch.object(client_ai_markdown.requests, "get", return_value=response):
            self.assertEqual(
                client_ai_markdown.fetchQuota(),
                (9, 15, 1, False, "DJ-000321"),
            )

        codes = []
        worker = MachineRegistrationWorker()
        worker.finished.connect(codes.append)
        with patch(
            "app.common.ai_markdown.registerMachine",
            return_value="DJ-000321",
        ):
            worker.run()
        self.assertEqual(codes, ["DJ-000321"])

    def testCustomStylePrompt(self):
        # 示例已从单一的 SYSTEM_PROMPT 里拆出来，模板只留格式要求，
        # 示例改由 Prompt Example 提供，两者在 _systemPrompt() 里拼装。
        self.assertIn(
            "当遇到任务一部分是正常的任务，一部分是其他的警告比如要值日，"
            "必须要像下面的示例一样用---分开",
            ai_markdown.DEFAULT_PROMPT_TEMPLATE,
        )
        self.assertIn(
            "英语中午做97页，值日",
            [example[0] for example in ai_markdown.DEFAULT_EXAMPLES],
        )

        with (
            patch.object(
                ai_markdown,
                "_setting",
                return_value=ai_markdown.DEFAULT_PROMPT_TEMPLATE,
            ),
            patch.object(ai_markdown, "_promptExamples", return_value=[]),
        ):
            systemPrompt = ai_markdown._systemPrompt("")
            customStyle = "所有提醒都放在最后"
            prompt = ai_markdown._systemPrompt(customStyle)

        self.assertEqual(systemPrompt, ai_markdown.DEFAULT_PROMPT_TEMPLATE)
        self.assertTrue(prompt.startswith(systemPrompt))
        self.assertIn("以上为系统默认提示词", prompt)
        self.assertTrue(prompt.endswith(customStyle))

    def testPromptExamplesAreSentAsEarlierTurns(self):
        rows = [
            {
                "input_content": "数学做大册103页",
                "output_content": "- 做大册103页",
                "images": "[]",
            }
        ]
        with (
            patch.object(
                ai_markdown,
                "_setting",
                return_value=ai_markdown.DEFAULT_PROMPT_TEMPLATE,
            ),
            patch.object(ai_markdown, "_promptExamples", return_value=rows),
        ):
            messages = ai_markdown._conversionMessages("", "英语做97页")

        self.assertEqual(
            messages,
            [
                {"role": "system", "content": ai_markdown.DEFAULT_PROMPT_TEMPLATE},
                {"role": "user", "content": "数学做大册103页"},
                {"role": "assistant", "content": "- 做大册103页"},
                {"role": "user", "content": "英语做97页"},
            ],
        )

    def testClientSendsEnabledCustomStyle(self):
        response = MagicMock()
        response.__enter__.return_value = response
        response.headers = {}
        response.ok = True
        response.iter_lines.return_value = [
            'data: {"choices":[{"delta":{"content":"结果"}}]}',
            'data: {"choices":[{"delta":{"content":""},"finish_reason":"stop"}]}',
            "data: [DONE]",
        ]

        cfg.set(cfg.aiMarkdownCustomStyleEnabled, True)
        cfg.set(cfg.aiMarkdownCustomStyle, "只使用列表")
        with patch(
            "app.view.pages.broadcast_page.requests.post",
            return_value=response,
        ) as post:
            _AIMarkdownRequest("原内容")._stream()
        self.assertEqual(
            post.call_args.kwargs["json"]["custom_style"],
            "只使用列表",
        )

        cfg.set(cfg.aiMarkdownCustomStyleEnabled, False)
        with patch(
            "app.view.pages.broadcast_page.requests.post",
            return_value=response,
        ) as post:
            _AIMarkdownRequest("原内容")._stream()
        self.assertNotIn("custom_style", post.call_args.kwargs["json"])

    def testServerRejectsOversizedCustomStyle(self):
        with patch.dict(
            os.environ,
            {
                "DEEPSEEK_API_KEY": "test-only",
                "DJCATAI_RATE_LIMIT_SALT": "test-only",
            },
        ):
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={
                    "content": "作业",
                    "machine_id": "a" * 64,
                    "custom_style": "x"
                    * (ai_markdown.MAX_CUSTOM_STYLE_LENGTH + 1),
                },
            )
        self.assertEqual(response.status_code, 400)

    def testServerRejectsOversizedRequestBodyBeforeParsing(self):
        response = ai_markdown.app.test_client().post(
            "/ai/markdown",
            data=(b"{" + b"x" * (ai_markdown.MAX_REQUEST_BYTES + 1) + b"}"),
            content_type="application/json",
        )

        self.assertEqual(response.status_code, 413)
        self.assertEqual(response.get_json()["message"], "请求内容过大")

    def testQuotaLookupDoesNotRegisterUnknownMachine(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {"DJCATAI_RATE_LIMIT_SALT": "test-only"},
            ),
        ):
            response = ai_markdown.app.test_client().get(
                "/ai/markdown/quota",
                query_string={"machine_id": "a" * 64},
            )
            with closing(ai_markdown._connect()) as database:
                machines = database.execute(
                    "SELECT COUNT(*) FROM machines"
                ).fetchone()[0]

        self.assertEqual(response.status_code, 404)
        self.assertEqual(machines, 0)

    def testServerForwardsCustomStyle(self):
        upstream = MagicMock()
        upstream.iter_lines.return_value = [b"data:[DONE]"]
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {
                    "DEEPSEEK_API_KEY": "test-only",
                    "DJCATAI_RATE_LIMIT_SALT": "test-only",
                },
            ),
            patch.object(
                ai_markdown.requests,
                "post",
                return_value=upstream,
            ) as post,
            patch.object(ai_markdown, "_quotaCost", return_value=2),
        ):
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={
                    "content": "作业",
                    "machine_id": "a" * 64,
                    "custom_style": "只使用列表",
                },
                buffered=True,
            )
            stats = ai_markdown._dashboardStats()

        self.assertEqual(response.status_code, 200)
        payload = post.call_args.kwargs["json"]
        self.assertTrue(payload["messages"][0]["content"].endswith("只使用列表"))
        self.assertEqual(payload["thinking"], {"type": "disabled"})
        self.assertEqual(response.headers["X-RateLimit-Cost"], "2")
        self.assertEqual(response.headers["X-RateLimit-Remaining"], "13")
        self.assertEqual(stats["requests"], 1)
        self.assertEqual(stats["success"], 1)
        self.assertEqual(stats["consumed"], 2)

    def testIncompleteUpstreamStreamRefundsPeakCost(self):
        upstream = MagicMock()
        upstream.iter_lines.return_value = [b'data: {"choices":[]}']
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {
                    "DEEPSEEK_API_KEY": "test-only",
                    "DJCATAI_RATE_LIMIT_SALT": "test-only",
                },
            ),
            patch.object(ai_markdown, "_quotaCost", return_value=2),
            patch.object(ai_markdown.requests, "post", return_value=upstream),
        ):
            machineId = ai_markdown._machineId("a" * 64)
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={"content": "作业", "machine_id": "a" * 64},
                buffered=True,
            )
            self.assertEqual(response.status_code, 200)
            self.assertEqual(ai_markdown._remaining(machineId), 15)
            stats = ai_markdown._dashboardStats()
            self.assertEqual(stats["failed"], 1)
            self.assertEqual(stats["consumed"], 0)

    def testRejectedUpstreamResponseIsClosedEvenWhenFalsy(self):
        upstream = MagicMock()
        upstream.__bool__.return_value = False
        upstream.raise_for_status.side_effect = ai_markdown.requests.HTTPError()
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {
                    "DEEPSEEK_API_KEY": "test-only",
                    "DJCATAI_RATE_LIMIT_SALT": "test-only",
                },
            ),
            patch.object(ai_markdown.requests, "post", return_value=upstream),
        ):
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={"content": "作业", "machine_id": "a" * 64},
            )

        self.assertEqual(response.status_code, 502)
        upstream.close.assert_called_once_with()

    def testUpstreamSerializationFailureRefundsClaimedQuota(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {
                    "DEEPSEEK_API_KEY": "test-only",
                    "DJCATAI_RATE_LIMIT_SALT": "test-only",
                },
            ),
            patch.object(
                ai_markdown.requests,
                "post",
                side_effect=ValueError("cannot serialize"),
            ),
        ):
            machineId = ai_markdown._machineId("a" * 64)
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={"content": "作业", "machine_id": "a" * 64},
            )
            remaining = ai_markdown._remaining(machineId)

        self.assertEqual(response.status_code, 502)
        self.assertEqual(remaining, 15)

    def testStaleProcessingRequestIsFailedAndRefunded(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {"DJCATAI_RATE_LIMIT_SALT": "test-only"},
            ),
        ):
            machineId = ai_markdown._machineId("a" * 64)
            day = ai_markdown._today()
            oldTime = (
                datetime.now(ai_markdown.TIMEZONE) - timedelta(hours=1)
            ).isoformat(timespec="seconds")
            with closing(ai_markdown._connect()) as database:
                database.execute(
                    "INSERT INTO usage(day, machine_id, count) VALUES (?, ?, 2)",
                    (day, machineId),
                )
                database.execute(
                    """
                    INSERT INTO request_log(
                        day, machine_id, requested_at, cost, status
                    ) VALUES (?, ?, ?, 2, 'processing')
                    """,
                    (day, machineId, oldTime),
                )
                database.commit()

            stats = ai_markdown._dashboardStats()

            self.assertEqual(ai_markdown._remaining(machineId), 15)
            self.assertEqual(stats["processing"], 0)
            self.assertEqual(stats["failed"], 1)

    def testRecoveredRequestCannotBeSettledOrRefundedTwice(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {"DJCATAI_RATE_LIMIT_SALT": "test-only"},
            ),
        ):
            machineId = ai_markdown._machineId("b" * 64)
            day = ai_markdown._today()
            oldTime = (
                datetime.now(ai_markdown.TIMEZONE) - timedelta(hours=1)
            ).isoformat(timespec="seconds")
            with closing(ai_markdown._connect()) as database:
                database.execute(
                    "INSERT INTO usage(day, machine_id, count) VALUES (?, ?, 2)",
                    (day, machineId),
                )
                requestId = database.execute(
                    """
                    INSERT INTO request_log(
                        day, machine_id, requested_at, cost, status
                    ) VALUES (?, ?, ?, 2, 'processing')
                    """,
                    (day, machineId, oldTime),
                ).lastrowid
                database.commit()

            ai_markdown._recoverStaleRequests()
            with closing(ai_markdown._connect()) as database:
                database.execute(
                    "UPDATE usage SET count = 2 WHERE day = ? AND machine_id = ?",
                    (day, machineId),
                )
                database.commit()

            ai_markdown._requestFinished(
                requestId,
                False,
                machineId,
                2,
                day,
            )

            self.assertEqual(ai_markdown._remaining(machineId, day, 15), 13)

    def testOldRequestLogsAreRolledUpOnceWithoutLosingStatistics(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
        ):
            machineId = "machine-one"
            oldDay = (
                datetime.now(ai_markdown.TIMEZONE).date()
                - timedelta(days=ai_markdown.REQUEST_LOG_RETENTION_DAYS + 1)
            ).isoformat()
            with closing(ai_markdown._connect()) as database:
                database.execute(
                    """
                    INSERT INTO machines(machine_id, registered_at, last_seen_at)
                    VALUES (?, ?, ?)
                    """,
                    (machineId, oldDay, oldDay),
                )
                database.execute(
                    "INSERT INTO usage(day, machine_id, count) VALUES (?, ?, 2)",
                    (oldDay, machineId),
                )
                database.executemany(
                    """
                    INSERT INTO request_log(
                        day, machine_id, requested_at, cost, status
                    ) VALUES (?, ?, ?, ?, ?)
                    """,
                    [
                        (oldDay, machineId, oldDay, 2, "success"),
                        (oldDay, machineId, oldDay, 1, "failed"),
                    ],
                )
                database.commit()

            self.assertEqual(ai_markdown._rollupOldRequests(), 1)
            self.assertEqual(ai_markdown._rollupOldRequests(), 0)

            stats = ai_markdown._dashboardStats()
            machines = ai_markdown._machineRows()
            with closing(ai_markdown._connect()) as database:
                remainingLogs = database.execute(
                    "SELECT COUNT(*) FROM request_log WHERE day = ?", (oldDay,)
                ).fetchone()[0]
                remainingUsage = database.execute(
                    "SELECT COUNT(*) FROM usage WHERE day = ?", (oldDay,)
                ).fetchone()[0]
                rolledUpConsumed = database.execute(
                    "SELECT SUM(consumed) FROM request_daily_stats"
                ).fetchone()[0]

            self.assertEqual(remainingLogs, 0)
            self.assertEqual(remainingUsage, 0)
            self.assertEqual(stats["all"]["ai_requests"], 2)
            self.assertEqual(stats["all"]["ai_success"], 1)
            self.assertEqual(stats["all"]["ai_failed"], 1)
            self.assertEqual(rolledUpConsumed, 2)
            self.assertEqual(machines[0]["requests"], 2)

    def testReplacingDatabaseAtSamePathReinitializesSchema(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "usage.sqlite3"
            with patch.object(ai_markdown, "DATABASE_PATH", path):
                with closing(ai_markdown._connect()) as database:
                    database.execute("SELECT 1 FROM usage LIMIT 1")

                path.unlink()
                sqlite3.connect(path).close()

                with closing(ai_markdown._connect()) as database:
                    tables = {
                        row[0]
                        for row in database.execute(
                            "SELECT name FROM sqlite_master WHERE type = 'table'"
                        )
                    }

        self.assertIn("usage", tables)
        self.assertIn("request_log", tables)

    def testRequestLogFailureDoesNotConsumeQuota(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {
                    "DEEPSEEK_API_KEY": "test-only",
                    "DJCATAI_RATE_LIMIT_SALT": "test-only",
                },
            ),
        ):
            machineId = ai_markdown._machineId("a" * 64)
            with closing(ai_markdown._connect()) as database:
                database.executescript(
                    """
                    CREATE TRIGGER fail_request_log
                    BEFORE INSERT ON request_log
                    BEGIN
                        SELECT RAISE(ABORT, 'test failure');
                    END;
                    """
                )
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={"content": "作业", "machine_id": "a" * 64},
            )

            self.assertEqual(response.status_code, 503)
            self.assertEqual(ai_markdown._remaining(machineId), 15)

    def testPeakRequestWithOneRemainingWaitsForOffPeak(self):
        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {
                    "DEEPSEEK_API_KEY": "test-only",
                    "DJCATAI_RATE_LIMIT_SALT": "test-only",
                },
            ),
            patch.object(ai_markdown, "_quotaCost", return_value=2),
        ):
            machineId = ai_markdown._machineId("a" * 64)
            with closing(ai_markdown._connect()) as database:
                database.execute(
                    "INSERT INTO usage (day, machine_id, count) VALUES (?, ?, 14)",
                    (ai_markdown._today(), machineId),
                )
                database.commit()
            response = ai_markdown.app.test_client().post(
                "/ai/markdown",
                json={"content": "作业", "machine_id": "a" * 64},
            )
            stats = ai_markdown._dashboardStats()

        self.assertEqual(response.status_code, 429)
        self.assertIn("非双倍时段", response.get_json()["message"])
        self.assertEqual(response.headers["X-RateLimit-Remaining"], "1")
        self.assertEqual(response.headers["X-RateLimit-Cost"], "2")
        self.assertEqual(stats["requests"], 1)
        self.assertEqual(stats["failed"], 1)

    def testPeakQuotaCostAndDailyLimit(self):
        self.assertEqual(
            ai_markdown._quotaCost(
                datetime(2026, 8, 1, 8, 59, tzinfo=ai_markdown.TIMEZONE),
                peakEnabled=True,
            ),
            1,
        )
        for hour in (9, 11, 14, 17):
            self.assertEqual(
                ai_markdown._quotaCost(
                    datetime(2026, 8, 1, hour, tzinfo=ai_markdown.TIMEZONE),
                    peakEnabled=True,
                ),
                2,
            )
        for hour in (12, 13, 18, 23):
            self.assertEqual(
                ai_markdown._quotaCost(
                    datetime(2026, 8, 1, hour, tzinfo=ai_markdown.TIMEZONE),
                    peakEnabled=True,
                ),
                1,
            )

        with (
            tempfile.TemporaryDirectory() as directory,
            patch.object(
                ai_markdown,
                "DATABASE_PATH",
                Path(directory) / "usage.sqlite3",
            ),
            patch.dict(
                os.environ,
                {"DJCATAI_RATE_LIMIT_SALT": "test-only"},
            ),
        ):
            machineId = ai_markdown._machineId("a" * 64)
            day = ai_markdown._today()
            limit = ai_markdown._defaultDailyQuota()
            claims = [
                ai_markdown._claimRequest(machineId, 2, day, limit) for _ in range(7)
            ]
            self.assertEqual(
                [remaining for remaining, _ in claims],
                [13, 11, 9, 7, 5, 3, 1],
            )
            self.assertEqual(
                ai_markdown._claimRequest(machineId, 2, day, limit), (-1, None)
            )
            self.assertEqual(ai_markdown._remaining(machineId), 1)
            ai_markdown._requestFinished(claims[-1][1], False, machineId, 2, day)
            self.assertEqual(ai_markdown._remaining(machineId), 3)


if __name__ == "__main__":
    unittest.main()


class AIImageMarkerTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = QApplication.instance()

    def testImagesAreSentAsMarkersAndPutBackWhereTheAiLeftThem(self):
        text, images = client_ai_markdown.protectImages(
            "作业\n![](粘贴图片/1.png)\n看 ![图](<C:\\a b\\作业(1).png>) 吧"
        )

        self.assertEqual(text, "作业\n【图1】\n看 【图2】 吧")
        self.assertEqual(
            client_ai_markdown.restoreImages("**作业**\n**【图1】**\n- 看【图2】", images),
            "**作业**\n![](粘贴图片/1.png)\n- 看![图](<C:\\a b\\作业(1).png>)",
        )

    def testMarkersWrappedInAnyEmphasisBecomePlainImages(self):
        _text, images = client_ai_markdown.protectImages("![](a.png)")

        for wrapped in ("***【图1】***", "___【图1】___", "~~【图1】~~", "__【图1】__"):
            with self.subTest(wrapped=wrapped):
                self.assertEqual(
                    client_ai_markdown.restoreImages(wrapped, images), "![](a.png)"
                )

    def testImagesTheAiLeftOutStayOut(self):
        # AI 看得到图，没写标记就是它决定不放这张图（常常是把图里的作业写成了文字）。
        _text, images = client_ai_markdown.protectImages("![](a.png)作业![](b.png)![](c.png)")

        self.assertEqual(
            client_ai_markdown.restoreImages("**作业**\n【图2】", images),
            "**作业**\n![](b.png)",
        )

    def testImagesAreReadShrunkAndSentAsJpeg(self):
        import base64
        import threading

        from PySide6.QtCore import Qt
        from PySide6.QtGui import QImage

        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "粘贴图片").mkdir()
            picture = QImage(3000, 1000, QImage.Format.Format_ARGB32)
            picture.fill(Qt.GlobalColor.transparent)
            picture.save(str(root / "粘贴图片" / "a.png"))
            _text, images = client_ai_markdown.protectImages(
                "![](C:/不存在/作业.png)\n![](粘贴图片/a.png)"
            )

            sent = client_ai_markdown.loadImagesForAI(images, root, threading.Event())

        # 读不到的第 1 张只发标记；第 2 张缩到长边 2400、透明处垫白，压成 JPEG。
        self.assertEqual([image["marker"] for image in sent], ["【图2】"])
        data = base64.b64decode(sent[0]["data"])
        self.assertTrue(data.startswith(b"\xff\xd8\xff"))
        decoded = QImage.fromData(data)
        self.assertEqual((decoded.width(), decoded.height()), (2400, 800))
        self.assertGreater(decoded.pixelColor(10, 10).lightness(), 250)

    def testOrganizeSendsTheImagesWithTheText(self):
        response = MagicMock()
        response.__enter__.return_value = response
        response.headers = {}
        response.ok = True
        response.iter_lines.return_value = ["data: [DONE]"]
        sent = [{"marker": "【图1】", "data": "AAAA"}]
        with (
            patch("app.view.pages.broadcast_page.loadImagesForAI", return_value=sent) as load,
            patch("app.view.pages.broadcast_page.requests.post", return_value=response) as post,
        ):
            _AIMarkdownRequest("作业\n![](粘贴图片/1.png)")._stream()

        self.assertEqual(post.call_args.kwargs["json"]["images"], sent)
        self.assertEqual(load.call_args.args[0].images, ["![](粘贴图片/1.png)"])

    def testMoreThanFiveImagesAreNotOrganized(self):
        isolateCfg(self)
        cfg.set(cfg.broadcastMarkdownEnabled, True)
        cfg.set(cfg.organizeMarkdownBeforeBroadcast, True)
        page = BroadcastEditPage()
        self.addCleanup(page.close)
        page.contentInput.setPlainText("\n".join(f"![](粘贴图片/{n}.png)" for n in range(6)))

        with (
            patch.object(page, "_startInlineAI") as organize,
            patch.object(page, "_startBroadcast") as broadcast,
        ):
            page._onBroadcast()
        organize.assert_not_called()
        broadcast.assert_not_called()

        parent = QWidget()
        self.addCleanup(parent.close)
        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            dialog = AIMarkdownDialog(page.contentInput.toPlainText(), parent)
        self.addCleanup(dialog.close)
        with (
            patch("app.view.pages.broadcast_page.MessageBox") as message,
            patch("app.view.pages.broadcast_page._AIMarkdownRequest.start") as start,
        ):
            self.assertFalse(dialog.validate())
        start.assert_not_called()
        self.assertIn("最多看 5 张", message.call_args.args[1])

    def testTextWithoutImagesIsUntouched(self):
        text, images = client_ai_markdown.protectImages("作业")

        self.assertEqual(text, "作业")
        self.assertEqual(client_ai_markdown.restoreImages("结果", images), "结果")

    def testMarkersNeverCollideWithTextTheTeacherTyped(self):
        text, images = client_ai_markdown.protectImages("见【图1】和【图2】\n![](a.png)")

        self.assertNotIn("![](a.png)", text)
        self.assertEqual(text.count("【图1】"), 1)
        self.assertEqual(
            client_ai_markdown.restoreImages(text, images), "见【图1】和【图2】\n![](a.png)"
        )

    def testInlineOrganizeSendsMarkersAndRestoresTheResult(self):
        request = _AIMarkdownRequest("作业\n![](粘贴图片/1.png)")
        request._resultChunks = ["**作业**\n", "【图1】"]

        self.assertEqual(request._source, "作业\n【图1】")
        self.assertEqual(request.resultText(), "**作业**\n![](粘贴图片/1.png)")

    def testAiDialogShowsAndUsesTheRestoredResult(self):
        parent = QWidget()
        self.addCleanup(parent.close)
        with patch.object(AIMarkdownDialog, "_fetchQuota"):
            dialog = AIMarkdownDialog("作业\n![](粘贴图片/1.png)", parent)
        self.addCleanup(dialog.close)
        with patch("app.view.pages.broadcast_page._AIMarkdownRequest.start"):
            dialog.validate()
        dialog._appendChunk("**作业**\n【图1】")

        dialog._onConversionFinished(9, 15, 1)

        self.assertEqual(dialog.resultText(), "**作业**\n![](粘贴图片/1.png)")
        self.assertEqual(dialog.inputEdit.toPlainText(), "**作业**\n![](粘贴图片/1.png)")
