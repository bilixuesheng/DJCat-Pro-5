import os
import re
import sqlite3
import tempfile
from contextlib import closing
from datetime import datetime
from html import escape
from pathlib import Path
from unittest import TestCase
from unittest.mock import patch

from cryptography.fernet import Fernet
from werkzeug.security import generate_password_hash

from server import ai_markdown


class AIAdminTest(TestCase):
    def setUp(self):
        self.tempDir = tempfile.TemporaryDirectory()
        self.databasePatch = patch.object(
            ai_markdown,
            "DATABASE_PATH",
            Path(self.tempDir.name) / "usage.sqlite3",
        )
        self.environmentPatch = patch.dict(
            os.environ,
            {
                "DJCATAI_RATE_LIMIT_SALT": "test-only",
                "DJCATAI_ADMIN_HOST": "dash.djcatpro.top",
                "DJCATAI_ADMIN_USERNAME": "admin",
                "DJCATAI_ADMIN_PASSWORD_HASH": generate_password_hash("secret"),
                "DJCATAI_SETTINGS_KEY": Fernet.generate_key().decode(),
            },
        )
        self.databasePatch.start()
        self.environmentPatch.start()
        self.addCleanup(self.databasePatch.stop)
        self.addCleanup(self.environmentPatch.stop)
        self.addCleanup(self.tempDir.cleanup)
        ai_markdown.app.config.update(
            TESTING=True,
            SECRET_KEY="test-session-secret",
            SESSION_COOKIE_SECURE=True,
        )
        self.client = ai_markdown.app.test_client()

    def _csrf(self, response):
        return re.search(
            rb'name="csrf_token" value="([^"]+)"', response.data
        ).group(1).decode()

    def _login(self):
        login = self.client.get(
            "/admin/login", base_url="https://dash.djcatpro.top"
        )
        response = self.client.post(
            "/admin/login",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(login),
                "username": "admin",
                "password": "secret",
            },
            follow_redirects=True,
        )
        self.assertEqual(response.status_code, 200)
        self.assertIn("服务总览", response.get_data(as_text=True))
        self.assertIn("AI 写 Markdown", response.get_data(as_text=True))
        self.assertIn("待配置 API", response.get_data(as_text=True))
        self.assertIn("frame-ancestors 'none'", response.headers["Content-Security-Policy"])
        return response

    def _markdownPage(self):
        return self.client.get(
            "/admin/ai/markdown/", base_url="https://dash.djcatpro.top"
        )

    def _settingsPage(self):
        return self.client.get(
            "/admin/ai/markdown/settings", base_url="https://dash.djcatpro.top"
        )

    def _promptPage(self):
        return self.client.get(
            "/admin/ai/markdown/prompt", base_url="https://dash.djcatpro.top"
        )

    def _machinesPage(self, query=""):
        return self.client.get(
            f"/admin/ai/markdown/machines/{query}",
            base_url="https://dash.djcatpro.top",
        )

    def testAdminSeparatesOverviewAndMarkdownManagement(self):
        dashboard = self._login().get_data(as_text=True)
        logo = self.client.get(
            "/static/logo.png", base_url="https://dash.djcatpro.top"
        )
        self.assertEqual(logo.status_code, 200)
        self.assertEqual(
            logo.data,
            (Path(__file__).parents[1] / "app" / "assets" / "logo.png").read_bytes(),
        )
        logo.close()
        self.assertIn("主页", dashboard)
        self.assertRegex(
            dashboard,
            r'class="service-icon"[^>]*><img src="/static/logo\.png"',
        )
        self.assertIn("AI 写 Markdown", dashboard)
        self.assertNotIn("AI 管理", dashboard)
        self.assertNotIn("注册机器</h2>", dashboard)

        markdown = self._markdownPage()
        self.assertEqual(markdown.status_code, 200)
        content = markdown.get_data(as_text=True)
        self.assertIn("运行情况", content)
        self.assertNotIn('name="system_prompt"', content)
        self.assertNotIn("<table", content)

        settings = self._settingsPage()
        self.assertEqual(settings.status_code, 200)
        content = settings.get_data(as_text=True)
        self.assertIn("请求与计费", content)
        self.assertIn('name="daily_limit"', content)
        self.assertNotIn('name="system_prompt"', content)

        prompt = self._promptPage()
        self.assertEqual(prompt.status_code, 200)
        content = prompt.get_data(as_text=True)
        self.assertIn("提示词", content)
        self.assertIn('name="system_prompt"', content)
        self.assertIn(escape(ai_markdown.DEFAULT_PROMPT_TEMPLATE), content)

        machines = self._machinesPage()
        self.assertEqual(machines.status_code, 200)
        content = machines.get_data(as_text=True)
        self.assertIn("注册机器", content)
        self.assertIn("<table", content)
        self.assertNotIn('name="system_prompt"', content)

    def testDashboardStatsRefreshWhileThePageIsVisible(self):
        dashboard = self._login().get_data(as_text=True)

        self.assertNotIn("每天 00:00 刷新", dashboard)
        self.assertNotIn("refresh-note", dashboard)
        self.assertIn(
            'data-dashboard-stats-url="/admin/dashboard/stats"',
            dashboard,
        )
        self.assertIn('data-stat="today.ai_requests"', dashboard)
        self.assertIn('data-stat="processing"', dashboard)
        self.assertIn('data-stat="consumed"', dashboard)
        self.assertIn('data-stat="market.downloads"', dashboard)

        response = self.client.get(
            "/admin/dashboard/stats",
            base_url="https://dash.djcatpro.top",
        )

        self.assertEqual(response.status_code, 200)
        self.assertIn("today", response.json)
        self.assertIn("all", response.json)
        self.assertIn("market", response.json)

    def testDashboardStatsScanRequestHistoryOnlyTwice(self):
        statements = []
        originalConnect = ai_markdown._connect
        ai_markdown._rollupOldRequests()

        def connect():
            database = originalConnect()
            database.set_trace_callback(statements.append)
            return database

        with patch.object(ai_markdown, "_connect", connect):
            ai_markdown._dashboardStats()

        requestQueries = [
            statement
            for statement in statements
            if statement.lstrip().upper().startswith("SELECT")
            and "FROM request_log" in statement
        ]
        self.assertEqual(len(requestQueries), 2)

    def testMachineRegistrationReturnsStableShortCode(self):
        first = self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        )
        second = self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        )
        third = self.client.post(
            "/ai/markdown/register", json={"machine_id": "b" * 64}
        )

        self.assertEqual(first.get_json()["machine_code"], "DJ-000001")
        self.assertEqual(second.get_json()["machine_code"], "DJ-000001")
        self.assertEqual(third.get_json()["machine_code"], "DJ-000002")

    def testAdminUpdatesEncryptedAISettings(self):
        self._login()
        settings = self._settingsPage()
        response = self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "20",
                "model": "deepseek-v4-flash-test",
                "api_key": "sk-panel-test",
            },
            follow_redirects=True,
        )

        self.assertEqual(response.status_code, 200)
        self.assertEqual(ai_markdown._defaultDailyQuota(), 20)
        self.assertEqual(ai_markdown._deepseekModel(), "deepseek-v4-flash-test")
        self.assertEqual(ai_markdown._deepseekApiKey(), "sk-panel-test")
        prompt = self._promptPage()
        response = self.client.post(
            "/admin/ai/markdown/prompt",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(prompt),
                "system_prompt": "管理员设置的全局提示词",
            },
            follow_redirects=True,
        )
        self.assertEqual(response.status_code, 200)
        home = self.client.get("/admin/", base_url="https://dash.djcatpro.top")
        self.assertIn("API 已配置", home.get_data(as_text=True))
        messages = ai_markdown._conversionMessages("用户微调", "作业")
        systemPrompt = messages[0]["content"]
        self.assertTrue(systemPrompt.startswith("管理员设置的全局提示词"))
        self.assertTrue(
            systemPrompt.endswith(f"{ai_markdown.CUSTOM_STYLE_PREFIX}用户微调")
        )
        # Prompt Example 跟在系统提示词后面，一问一答，最后才是老师这次的正文。
        self.assertEqual(
            [message["role"] for message in messages[1:]],
            ["user", "assistant"] * len(ai_markdown.DEFAULT_EXAMPLES) + ["user"],
        )
        self.assertEqual(
            ai_markdown._quotaCost(
                datetime(2026, 8, 1, 10, tzinfo=ai_markdown.TIMEZONE)
            ),
            1,
        )
        self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        )
        quota = self.client.get(
            "/ai/markdown/quota", query_string={"machine_id": "a" * 64}
        ).get_json()
        self.assertFalse(quota["peak_enabled"])
        self.assertEqual(quota["cost"], 1)
        overview = self._markdownPage().get_data(as_text=True)
        self.assertNotIn("高峰双倍扣除", overview)
        self.assertNotIn("高峰时段", overview)
        with closing(ai_markdown._connect()) as database:
            encrypted = database.execute(
                "SELECT value FROM settings WHERE key = 'deepseek_api_key'"
            ).fetchone()[0]
        self.assertNotIn("sk-panel-test", encrypted)

    def testSavingAISettingsDoesNotOverwritePromptPageChanges(self):
        self._login()
        prompt = self._promptPage()
        self.client.post(
            "/admin/ai/markdown/prompt",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(prompt),
                "system_prompt": "独立页面保存的新提示词",
            },
        )
        settings = self._settingsPage()

        response = self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "20",
                "model": "deepseek-v4-flash-test",
            },
        )

        self.assertEqual(response.status_code, 302)
        self.assertEqual(
            ai_markdown._setting("system_prompt"),
            "独立页面保存的新提示词",
        )

    def testAdminWriteRoutesSupportAjaxResponses(self):
        self._login()
        headers = {
            "Accept": "application/json",
            "X-Requested-With": "XMLHttpRequest",
        }
        settings = self._settingsPage()
        response = self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            headers=headers,
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "18",
                "model": "deepseek-v4-flash",
            },
        )
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.get_json()["category"], "success")
        self.assertNotIn("Location", response.headers)

        prompt = self._promptPage()
        response = self.client.post(
            "/admin/ai/markdown/prompt",
            base_url="https://dash.djcatpro.top",
            headers=headers,
            data={
                "csrf_token": self._csrf(prompt),
                "system_prompt": "管理员异步保存的提示词",
            },
        )
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.get_json()["category"], "success")

        response = self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            headers=headers,
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "0",
                "model": "submitted-model",
            },
        )
        self.assertEqual(response.status_code, 400)
        self.assertEqual(response.get_json()["category"], "error")
        self.assertNotIn("Location", response.headers)

        registered = self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        ).get_json()
        machines = self._machinesPage()
        response = self.client.post(
            f"/admin/ai/markdown/machines/{registered['machine_code']}/reset",
            base_url="https://dash.djcatpro.top",
            headers=headers,
            data={"csrf_token": self._csrf(machines)},
        )
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.get_json()["category"], "success")

        response = self.client.post(
            "/admin/ai/markdown/reset-all",
            base_url="https://dash.djcatpro.top",
            headers=headers,
            data={"csrf_token": self._csrf(machines)},
        )
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.get_json()["category"], "success")

    def testNonAjaxAdminFormFailuresPreserveSafeInput(self):
        self._login()
        settings = self._settingsPage()
        response = self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "0",
                "model": "submitted-model",
                "api_key": "settings-secret-must-not-echo",
                "clear_api_key": "1",
            },
        )
        content = response.get_data(as_text=True)

        self.assertEqual(response.status_code, 400)
        self.assertRegex(content, r'name="daily_limit"[^>]*value="0"')
        self.assertRegex(content, r'name="model"[^>]*value="submitted-model"')
        self.assertNotRegex(content, r'name="peak_enabled"[^>]*checked')
        self.assertRegex(content, r'name="clear_api_key"[^>]*checked')
        self.assertNotIn("settings-secret-must-not-echo", content)

        prompt = self._promptPage()
        submittedPrompt = "x" * ai_markdown.MAX_SYSTEM_PROMPT_LENGTH + "保留标记"
        response = self.client.post(
            "/admin/ai/markdown/prompt",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(prompt),
                "system_prompt": submittedPrompt,
            },
        )
        content = response.get_data(as_text=True)

        self.assertEqual(response.status_code, 400)
        self.assertIn(submittedPrompt, content)

        self.client.post(
            "/admin/logout",
            base_url="https://dash.djcatpro.top",
            data={"csrf_token": self._csrf(prompt)},
        )
        login = self.client.get(
            "/admin/login", base_url="https://dash.djcatpro.top"
        )
        response = self.client.post(
            "/admin/login",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(login),
                "username": "submitted-admin",
                "password": "login-secret-must-not-echo",
            },
        )
        content = response.get_data(as_text=True)

        self.assertEqual(response.status_code, 200)
        self.assertIn('name="username" value="submitted-admin"', content)
        self.assertNotIn("login-secret-must-not-echo", content)

    def testEncryptionKeySurvivesALostPaddingAndAcceptsOtherRandomValues(self):
        key = Fernet.generate_key().decode()
        saved = Fernet(key.encode()).encrypt("密钥".encode())
        for value in (key, key.rstrip("="), f'"{key}"', f" {key.rstrip('=')} "):
            with self.subTest(value=value.replace(key.rstrip("="), "…")), patch.dict(os.environ, {"DJCATAI_SETTINGS_KEY": value}):
                self.assertEqual(ai_markdown._fernet().decrypt(saved).decode(), "密钥")
        with patch.dict(os.environ, {"DJCATAI_SETTINGS_KEY": "0123456789abcdef" * 4}):
            other = ai_markdown._fernet().encrypt(b"secret")
            self.assertEqual(ai_markdown._fernet().decrypt(other), b"secret")

    def testInvalidEncryptionKeyDoesNotPartiallySaveSettings(self):
        self._login()
        settings = self._settingsPage()
        with patch.dict(os.environ, {"DJCATAI_SETTINGS_KEY": "invalid"}):
            response = self.client.post(
                "/admin/ai/markdown/settings",
                base_url="https://dash.djcatpro.top",
                data={
                    "csrf_token": self._csrf(settings),
                    "daily_limit": "20",
                    "model": "changed-model",
                    "api_key": "sk-will-not-save",
                    "peak_enabled": "1",
                },
            )

        content = response.get_data(as_text=True)
        self.assertEqual(response.status_code, 400)
        self.assertIn("格式无效", content)
        self.assertRegex(content, r'name="daily_limit"[^>]*value="20"')
        self.assertRegex(content, r'name="model"[^>]*value="changed-model"')
        self.assertRegex(content, r'name="peak_enabled"[^>]*checked')
        self.assertNotIn("sk-will-not-save", content)
        self.assertEqual(ai_markdown._defaultDailyQuota(), 15)
        self.assertEqual(ai_markdown._deepseekModel(), "deepseek-v4-flash")

    def testAdminRejectsOversizedSystemPrompt(self):
        self._login()
        prompt = self._promptPage()
        response = self.client.post(
            "/admin/ai/markdown/prompt",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(prompt),
                "system_prompt": "x" * (ai_markdown.MAX_SYSTEM_PROMPT_LENGTH + 1),
            },
            follow_redirects=True,
        )

        self.assertIn("系统提示词不能超过", response.get_data(as_text=True))
        self.assertEqual(ai_markdown._setting("system_prompt"), None)

    def testAdminSearchSortAndQuotaReset(self):
        self.client.post("/ai/markdown/register", json={"machine_id": "b" * 64})
        self.client.post("/ai/markdown/register", json={"machine_id": "a" * 64})
        machineId = ai_markdown._machineId("a" * 64)
        ai_markdown._claimRequest(
            machineId, 2, ai_markdown._today(), ai_markdown._defaultDailyQuota()
        )
        dashboard = self._login()

        search = self._machinesPage("?q=DJ-000002&sort=code").get_data(as_text=True)
        self.assertIn("DJ-000002", search)
        self.assertNotIn("DJ-000001", search)
        machines = self._machinesPage().get_data(as_text=True)
        self.assertGreaterEqual(machines.count("data-confirm="), 2)

        reset = self.client.post(
            "/admin/ai/markdown/machines/DJ-000002/reset",
            base_url="https://dash.djcatpro.top",
            data={"csrf_token": self._csrf(dashboard)},
            follow_redirects=True,
        )
        self.assertEqual(reset.status_code, 200)
        self.assertEqual(ai_markdown._remaining(machineId), 15)

        ai_markdown._claimRequest(
            machineId, 1, ai_markdown._today(), ai_markdown._defaultDailyQuota()
        )
        self.client.post(
            "/admin/ai/markdown/reset-all",
            base_url="https://dash.djcatpro.top",
            data={"csrf_token": self._csrf(reset)},
        )
        self.assertEqual(ai_markdown._remaining(machineId), 15)

    def testMachineResetAcceptsAliasesBeyondSixDigits(self):
        machineId = "f" * 64
        with closing(ai_markdown._connect()) as database:
            database.execute(
                "INSERT INTO machines(id, machine_id, registered_at, last_seen_at) "
                "VALUES (1000000, ?, ?, ?)",
                (machineId, ai_markdown._nowIso(), ai_markdown._nowIso()),
            )
            database.execute(
                "INSERT INTO usage(day, machine_id, count) VALUES (?, ?, 3)",
                (ai_markdown._today(), machineId),
            )
            database.commit()

        self.assertTrue(ai_markdown._resetMachine("DJ-1000000"))
        self.assertEqual(ai_markdown._remaining(machineId), 15)

    def testQuotaResetSeparatesOldProcessingRequestsFromNewUsage(self):
        registered = self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        ).get_json()
        machineId = ai_markdown._machineId("a" * 64)
        day = ai_markdown._today()
        _, oldRequest = ai_markdown._claimRequest(machineId, 1, day, 15)
        machines = self._login()

        response = self.client.post(
            f"/admin/ai/markdown/machines/{registered['machine_code']}/reset",
            base_url="https://dash.djcatpro.top",
            data={"csrf_token": self._csrf(machines)},
        )
        _, newRequest = ai_markdown._claimRequest(machineId, 1, day, 15)
        ai_markdown._requestFinished(newRequest, True)
        settled = ai_markdown._requestFinished(
            oldRequest, False, machineId, 1, day
        )

        self.assertEqual(response.status_code, 302)
        self.assertFalse(settled)
        self.assertEqual(ai_markdown._remaining(machineId, day, 15), 14)
        with closing(ai_markdown._connect()) as database:
            status = database.execute(
                "SELECT status FROM request_log WHERE id = ?", (oldRequest,)
            ).fetchone()[0]
        self.assertEqual(status, "reset")

    def _setQuota(self, code, dailyLimit=None, restore=False):
        machines = self._machinesPage()
        data = {"csrf_token": self._csrf(machines)}
        if restore:
            data["restore"] = "1"
        if dailyLimit is not None:
            data["daily_limit"] = dailyLimit
        return self.client.post(
            f"/admin/ai/markdown/machines/{code}/quota",
            base_url="https://dash.djcatpro.top",
            headers={
                "Accept": "application/json",
                "X-Requested-With": "XMLHttpRequest",
            },
            data=data,
        )

    def testQuotaOverrideReplacesTheDefaultForOneMachine(self):
        self.client.post("/ai/markdown/register", json={"machine_id": "a" * 64})
        self.client.post("/ai/markdown/register", json={"machine_id": "b" * 64})
        overridden = ai_markdown._machineId("a" * 64)
        default = ai_markdown._machineId("b" * 64)
        self._login()

        response = self._setQuota("DJ-000001", "40")
        payload = response.get_json()
        self.assertEqual(response.status_code, 200)
        self.assertEqual(payload["category"], "success")
        self.assertIn("每天 40 点", payload["message"])
        row = payload["replace"]["machine-DJ-000001"]
        self.assertIn("40 / 40", row)
        self.assertIn('data-limit="40"', row)
        self.assertIn("专属", row)
        self.assertIn('data-quota-override="40"', row)
        self.assertEqual(ai_markdown._dailyQuota(overridden), 40)
        self.assertEqual(ai_markdown._dailyQuota(default), 15)

        quota = self.client.get(
            "/ai/markdown/quota", query_string={"machine_id": "a" * 64}
        ).get_json()
        self.assertEqual((quota["remaining"], quota["limit"]), (40, 40))

        page = self._machinesPage().get_data(as_text=True)
        self.assertIn('data-replace="machine-DJ-000001"', page)
        self.assertIn('data-limit="15"', page)
        self.assertIn("默认额度为 15 点", page)

        # 改默认额度不影响专属额度，哪怕专属额度原本和默认值相同。
        self._setQuota("DJ-000002", "15")
        settings = self._settingsPage()
        self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "20",
                "model": "deepseek-v4-flash",
            },
        )
        self.assertEqual(ai_markdown._dailyQuota(overridden), 40)
        self.assertEqual(ai_markdown._dailyQuota(default), 15)

        restored = self._setQuota("DJ-000001", restore=True).get_json()
        self.assertIn("已恢复默认额度", restored["message"])
        self.assertNotIn("专属", restored["replace"]["machine-DJ-000001"])
        self.assertIn('data-quota-override=""', restored["replace"]["machine-DJ-000001"])
        self.assertEqual(ai_markdown._dailyQuota(overridden), 20)

    def testQuotaOverrideTakesEffectImmediatelyWithoutTouchingUsage(self):
        registered = self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        ).get_json()
        code = registered["machine_code"]
        machineId = ai_markdown._machineId("a" * 64)
        ai_markdown._claimRequest(machineId, 10, ai_markdown._today(), 15)
        self._login()

        self._setQuota(code, "5")
        self.assertEqual(ai_markdown._remaining(machineId), 0)
        self._setQuota(code, "50")
        self.assertEqual(ai_markdown._remaining(machineId), 40)

        machines = self._machinesPage()
        self.client.post(
            f"/admin/ai/markdown/machines/{code}/reset",
            base_url="https://dash.djcatpro.top",
            data={"csrf_token": self._csrf(machines)},
        )
        self.assertEqual(ai_markdown._remaining(machineId), 50)
        self.assertEqual(ai_markdown._dailyQuota(machineId), 50)

    def testZeroQuotaOverrideDisablesConversion(self):
        registered = self.client.post(
            "/ai/markdown/register", json={"machine_id": "a" * 64}
        ).get_json()
        self._login()

        payload = self._setQuota(registered["machine_code"], "0").get_json()
        self.assertIn("已停用", payload["message"])
        self.assertIn("已停用", payload["replace"]["machine-DJ-000001"])
        self.assertIn("0 / 0", payload["replace"]["machine-DJ-000001"])

        quota = self.client.get(
            "/ai/markdown/quota", query_string={"machine_id": "a" * 64}
        ).get_json()
        self.assertEqual((quota["remaining"], quota["limit"]), (0, 0))
        with patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}):
            response = self.client.post(
                "/ai/markdown", json={"content": "作业", "machine_id": "a" * 64}
            )
        self.assertEqual(response.status_code, 429)
        self.assertEqual(
            response.get_json()["message"], "这台电脑的 AI 整理已被管理员停用。"
        )
        self.assertEqual(response.headers["X-RateLimit-Limit"], "0")

    def testQuotaOverrideRejectsInvalidValuesAndUnknownMachines(self):
        self.client.post("/ai/markdown/register", json={"machine_id": "a" * 64})
        machineId = ai_markdown._machineId("a" * 64)
        self._login()

        for value in ("", "abc", "-1", "10001", "2.5"):
            with self.subTest(value=value):
                response = self._setQuota("DJ-000001", value)
                self.assertEqual(response.status_code, 400)
                self.assertIn("0 到 10000", response.get_json()["message"])
        self.assertEqual(ai_markdown._dailyQuota(machineId), 15)

        self.assertEqual(self._setQuota("DJ-000009", "20").status_code, 404)
        self.assertEqual(self._setQuota("not-a-code", "20").status_code, 404)
        self.assertEqual(
            self._setQuota("DJ-0000001", "30").get_json()["replace"].keys(),
            {"machine-DJ-000001"},
        )

        response = self.client.post(
            "/admin/ai/markdown/machines/DJ-000001/quota",
            base_url="https://dash.djcatpro.top",
            data={"daily_limit": "50"},
        )
        self.assertEqual(response.status_code, 400)
        self.assertEqual(ai_markdown._dailyQuota(machineId), 30)

    def _lastSeen(self, machineId):
        with closing(ai_markdown._connect()) as database:
            row = database.execute(
                "SELECT last_seen_at, last_location FROM machines WHERE machine_id = ?",
                (machineId,),
            ).fetchone()
        return row["last_seen_at"], row["last_location"]

    def testEveryMachineRequestRecordsLastSeenAndIPLocation(self):
        machineId = ai_markdown._machineId("a" * 64)
        self.client.post(
            "/ai/markdown/register",
            json={"machine_id": "a" * 64},
            headers={"X-Real-IP": "114.114.114.114"},
        )
        self.assertEqual(self._lastSeen(machineId)[1], "江苏 南京")

        with patch.object(ai_markdown, "_nowIso", return_value="2026-10-08T07:30:00+08:00"):
            self.client.get(
                "/ai/markdown/quota",
                query_string={"machine_id": "a" * 64},
                headers={"X-Real-IP": "223.5.5.5"},
            )
        self.assertEqual(
            self._lastSeen(machineId), ("2026-10-08T07:30:00+08:00", "浙江 杭州")
        )

        with patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}), patch.object(
            ai_markdown, "_claimRequest", return_value=(-1, None)
        ):
            self.client.post(
                "/ai/markdown",
                json={"content": "作业", "machine_id": "a" * 64},
                headers={"X-Real-IP": "192.168.1.20"},
            )
        # 内网地址查不到属地：记成空串（未知），与从没上线过的 NULL 区分开。
        self.assertEqual(self._lastSeen(machineId)[1], "")

        # 未注册的机器查额度仍是 404，不会顺手注册。
        response = self.client.get(
            "/ai/markdown/quota", query_string={"machine_id": "b" * 64}
        )
        self.assertEqual(response.status_code, 404)
        with closing(ai_markdown._connect()) as database:
            count = database.execute("SELECT COUNT(*) FROM machines").fetchone()[0]
        self.assertEqual(count, 1)

    def testMachinesPageShowsLastSeenWithItsIPLocation(self):
        for machine, ip in (("a", "114.114.114.114"), ("b", "10.0.0.8")):
            self.client.post(
                "/ai/markdown/register",
                json={"machine_id": machine * 64},
                headers={"X-Real-IP": ip},
            )
        with closing(ai_markdown._connect()) as database:
            database.execute(
                "INSERT INTO machines(machine_id, registered_at, last_seen_at) "
                "VALUES (?, ?, ?)",
                ("c" * 64, ai_markdown._nowIso(), ai_markdown._nowIso()),
            )
            database.commit()
        self._login()

        page = self._machinesPage().get_data(as_text=True)
        self.assertIn("最近上线", page)
        self.assertNotIn("最后访问", page)
        locations = re.findall(r'<small class="cell-location">([^<]*)</small>', page)
        self.assertCountEqual(locations, ["江苏 南京", "未知", "—"])

    def testOldMachinesTableGainsTheLocationColumn(self):
        with closing(sqlite3.connect(ai_markdown.DATABASE_PATH)) as database:
            database.execute(
                """
                CREATE TABLE machines (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    machine_id TEXT NOT NULL UNIQUE,
                    registered_at TEXT NOT NULL,
                    last_seen_at TEXT NOT NULL
                )
                """
            )
            database.execute(
                "INSERT INTO machines(machine_id, registered_at, last_seen_at) "
                "VALUES ('old', '2026-09-01T08:00:00+08:00', '2026-09-01T08:00:00+08:00')"
            )
            database.commit()

        self.assertEqual(self._lastSeen("old"), ("2026-09-01T08:00:00+08:00", None))
        self._login()
        self.assertIn(
            '<small class="cell-location">—</small>',
            self._machinesPage().get_data(as_text=True),
        )

    def testAdminRequiresLoginAndCsrf(self):
        response = self.client.get(
            "/admin/login", base_url="https://api.djcatpro.top"
        )
        self.assertEqual(response.status_code, 404)

        response = self.client.get(
            "/admin/", base_url="https://dash.djcatpro.top"
        )
        self.assertEqual(response.status_code, 302)

        self._login()
        response = self.client.post(
            "/admin/ai/markdown/reset-all", base_url="https://dash.djcatpro.top"
        )
        self.assertEqual(response.status_code, 400)

    def testAdminFontsAreCachedWhilePagesStayUncached(self):
        adminHost = "https://dash.djcatpro.top"
        cssResponse = self.client.get("/static/admin.css", base_url=adminHost)
        css = cssResponse.get_data(as_text=True)
        cssResponse.close()
        self.assertEqual(cssResponse.headers["Cache-Control"], "no-store")
        self.assertIn(
            "--font-serif:   'Noto Serif SC Quotes', 'Anthropic Serif Text', Georgia, 'Noto Serif SC',",
            css,
        )
        self.assertIn(
            "--font-display: 'Noto Serif SC Quotes', 'Anthropic Serif Display', Georgia, 'Noto Serif SC',",
            css,
        )
        self.assertIn("unicode-range: U+2018-2019, U+201C-201D;", css)
        self.assertNotIn("--font-sans", css)

        fontPaths = set(re.findall(r"url\('(fonts/[^']+\.woff2)'\)", css))
        self.assertEqual(len(fontPaths), 7)
        self.assertIn("fonts/NotoSerifSC-GB2312.woff2", fontPaths)
        for fontPath in fontPaths:
            fontResponse = self.client.get(f"/static/{fontPath}", base_url=adminHost)
            self.assertEqual(fontResponse.status_code, 200, fontPath)
            self.assertEqual(fontResponse.mimetype, "font/woff2")
            self.assertTrue(fontResponse.get_data().startswith(b"wOF2"), fontPath)
            fontResponse.close()
            self.assertEqual(
                fontResponse.headers["Cache-Control"],
                "public, max-age=31536000, immutable",
            )

        missingFont = self.client.get("/static/fonts/missing.woff2", base_url=adminHost)
        self.assertEqual(missingFont.status_code, 404)
        self.assertEqual(missingFont.headers["Cache-Control"], "no-store")
        login = self.client.get("/admin/login", base_url=adminHost)
        self.assertEqual(login.headers["Cache-Control"], "no-store")

    def testAdminFeedbackUsesToastAndPageMotion(self):
        self._login()
        settings = self._settingsPage()
        response = self.client.post(
            "/admin/ai/markdown/settings",
            base_url="https://dash.djcatpro.top",
            data={
                "csrf_token": self._csrf(settings),
                "daily_limit": "0",
                "model": "deepseek-v4-flash",
            },
            follow_redirects=True,
        )
        content = response.get_data(as_text=True)
        self.assertIn('class="toast-region"', content)
        self.assertIn("默认额度必须在 1 到 10000 之间", content)
        self.assertNotIn('<main class="page-main">\n                <div class="notice', content)

        cssResponse = self.client.get(
            "/static/admin.css", base_url="https://dash.djcatpro.top"
        )
        css = cssResponse.get_data(as_text=True)
        cssResponse.close()
        self.assertIn("@view-transition", css)
        self.assertIn("::view-transition-new(admin-workspace)", css)
        self.assertIn("::view-transition-group(sidebar-active)", css)
        self.assertIn("view-transition-name: sidebar-active", css)
        self.assertIn("admin-topbar", css)
        self.assertRegex(css, r"\.service-card \+ \.service-card \{ margin-top: \d+px; \}")
        self.assertNotIn(".market-page { animation:", css)
        self.assertIn("toast-progress", css)
        self.assertIn("toast-progress 10s", css)
        self.assertIn("prefers-reduced-motion", css)
        self.assertIn("button:active:not(:disabled)", css)
        self.assertIn("[hidden] { display: none !important; }", css)
        self.assertIn(".button-danger:hover", css)
        self.assertRegex(
            css,
            re.compile(
                r"\.button-danger:hover \{[^}]*background: var\(--danger\);"
                r"[^}]*color: #fff;",
                re.IGNORECASE,
            ),
        )

        javascriptResponse = self.client.get(
            "/static/admin.js", base_url="https://dash.djcatpro.top"
        )
        javascript = javascriptResponse.get_data(as_text=True)
        javascriptResponse.close()
        self.assertIn("[data-toast]", javascript)
        self.assertIn("data-sidebar-toggle", content)
        self.assertIn("data-sidebar-close", content)
        self.assertIn("sidebar-open", css)
        self.assertIn("translateX(-105%)", css)
        self.assertIn("Escape", javascript)
        self.assertIn("form.dataset.confirm", javascript)
        self.assertIn("form.requestSubmit", javascript)
        self.assertIn("[data-async-form]", javascript)
        self.assertIn("[data-dashboard-stats-url]", javascript)
        self.assertIn("visibilitychange", javascript)
        self.assertIn("10_000", javascript)
        self.assertIn("if (refreshStarted) refreshStats();", javascript)
        # 触控目标不得小于 40 px。细指针下可以更紧凑，但粗指针必须补回来，
        # 否则管理后台在教室平板上按不准，目录排序的抓手尤其抓不住。
        self.assertIn("@media (hover: none), (pointer: coarse)", css)
        coarse = re.search(
            r"@media \(hover: none\), \(pointer: coarse\) \{(.*?)\n\}", css, re.S
        )
        self.assertIsNotNone(coarse)
        self.assertRegex(coarse.group(1), r"\.table-action \{[^}]*min-height: 40px;")
        self.assertRegex(
            coarse.group(1), r"\.drag-handle \{\s*width: 40px;\s*height: 40px;"
        )
        self.assertRegex(css, r"\.sidebar-toggle \{\s*width: 40px;\s*height: 40px;")
        self.assertIn(
            'if (form.dataset.confirm && form.dataset.confirmed !== "true") {',
            javascript,
        )
        self.assertNotIn("submitter.dataset.confirmed", javascript)
        self.assertNotIn("button.dataset.confirmed", javascript)
        self.assertIn("X-Requested-With", javascript)
        self.assertIn(
            'document.addEventListener("pointermove", handlePointerMove',
            javascript,
        )
        self.assertIn(
            'document.addEventListener("pointerup", handlePointerUp',
            javascript,
        )
        self.assertNotIn(
            'handle.addEventListener("lostpointercapture"',
            javascript,
        )
