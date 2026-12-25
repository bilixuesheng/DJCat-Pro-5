import hashlib
import json
import re
import tempfile
import threading
from contextlib import closing
from datetime import datetime, timezone
from pathlib import Path
from unittest import TestCase
from unittest.mock import patch

import requests
from cryptography.fernet import Fernet

from server import ai_markdown, preview_channel
from server.preview_channel import PreviewChannel, PreviewSyncError, Storage
from tests import test_ai_admin

BUCKET = "https://updata.cn-nb1.rains3.com"
STORAGE = ("https://cn-nb1.rains3.com", "updata", "us-east-1", "AK-plain", "SK-plain")


def release(tag, package=b"package", *, prerelease=True, draft=False, note="更新日志", state="uploaded"):
    return {
        "tag_name": tag,
        "prerelease": prerelease,
        "draft": draft,
        "body": note,
        "assets": [
            {"name": "Setup.exe", "state": "uploaded", "size": 3},
            {
                "name": f"DJCat-Pro-{tag}-Windows-x86_64.zip",
                "state": state,
                "size": len(package),
                "digest": f"sha256:{hashlib.sha256(package).hexdigest()}",
                "browser_download_url": f"https://github.com/download/{tag}",
            },
        ],
    }


class FakeResponse:
    def __init__(self, status=200, body=b""):
        self.status_code = status
        self.body = body

    @property
    def text(self):
        return self.body.decode("utf-8", "replace")

    def json(self):
        return json.loads(self.body)

    def raise_for_status(self):
        if self.status_code >= 400:
            raise requests.HTTPError(f"HTTP {self.status_code}")

    def iter_content(self, size):
        for start in range(0, len(self.body), size):
            yield self.body[start : start + size]

    def __enter__(self):
        return self

    def __exit__(self, *_):
        pass


class FakeWeb:
    """GitHub 和对象存储，都在内存里。"""

    def __init__(self):
        self.releases = []
        self.packages = {}
        self.objects = {}
        self.puts = []
        self.rejectUpload = None
        self.damageUpload = False
        self.privateBucket = False

    def publish(self, tag, package=b"package", **options):
        self.releases.append(release(tag, package, **options))
        self.packages[f"https://github.com/download/{tag}"] = package

    def get(self, url, **_):
        if url.startswith("https://api.github.com/"):
            return FakeResponse(body=json.dumps(self.releases).encode())
        if url in self.packages:
            return FakeResponse(body=self.packages[url])
        if url in self.objects and not self.privateBucket:
            return FakeResponse(body=self.objects[url])
        return FakeResponse(403)

    def put(self, url, data, headers, **_):
        self.puts.append((url, headers))
        if self.rejectUpload:
            return FakeResponse(403, f"<Error><Code>{self.rejectUpload}</Code></Error>".encode())
        body = data.read()
        self.objects[url] = body[:-1] if self.damageUpload else body
        return FakeResponse()


class PreviewChannelTest(TestCase):
    def setUp(self):
        self.tempDir = tempfile.TemporaryDirectory()
        self.addCleanup(self.tempDir.cleanup)
        databasePath = Path(self.tempDir.name) / "usage.sqlite3"
        database = patch.object(ai_markdown, "DATABASE_PATH", databasePath)
        database.start()
        self.addCleanup(database.stop)
        self.fernet = Fernet(Fernet.generate_key())
        self.web = FakeWeb()
        self.channel = PreviewChannel(ai_markdown._connect, lambda: self.fernet, lambda: databasePath, self.web)
        self.channel.saveStorage(*STORAGE)

    def testPublishesTheNewestPreview(self):
        self.web.publish("v6.0.0-pre.2", b"two")
        self.web.publish("v6.0.0-pre.10", b"ten", note="修好了投送")
        self.web.publish("v6.0.0-pre.9", b"nine")
        self.assertEqual(self.channel.sync(), "已公布 6.0.0-pre.10")
        published = self.channel.published()
        self.assertEqual((published["version"], published["note"]), ("6.0.0-pre.10", "修好了投送"))
        self.assertEqual(published["sha256"], hashlib.sha256(b"ten").hexdigest())
        self.assertRegex(published["url"], rf"^{re.escape(BUCKET)}/preview/DJCat-Pro-6\.0\.0-pre\.10-[0-9a-f]{{8}}\.zip$")
        self.assertEqual(self.web.objects[published["url"]], b"ten")

    def testAReleaseCandidateIsNewerThanEveryPre(self):
        self.web.publish("v6.0.0-rc.1", b"rc")
        self.web.publish("v6.0.0-pre.11", b"eleven")
        self.assertEqual(self.channel.sync(), "已公布 6.0.0-rc.1")
        self.web.publish("v6.0.0-rc.2", b"rc two")
        self.assertEqual(self.channel.sync(), "已公布 6.0.0-rc.2")

    def testIgnoresEverythingThatIsNotAFinishedPreviewOfPro6(self):
        self.web.publish("v5.3.0-pre.1")
        self.web.publish("v6.0.0", prerelease=False)
        self.web.publish("v6.0.0-pre.1", prerelease=False)
        self.web.publish("v6.0.0-pre.2", draft=True)
        self.web.publish("v6.0.0-pre.3", state="starter")
        self.web.publish("v6.0.0-kb261223")
        self.web.releases[-1]["assets"] = []
        self.assertEqual(self.channel.sync(), "GitHub 上还没有预览版")
        self.assertIsNone(self.channel.published())
        self.assertEqual(self.web.puts, [])

    def testDoesNothingWhenUpToDateAndFollowsAnEditedNote(self):
        self.web.publish("v6.0.0-pre.1")
        self.channel.sync()
        self.assertEqual(self.channel.sync(), "6.0.0-pre.1 已是最新")
        self.web.releases[0]["body"] = "改过的日志"
        self.channel.sync()
        self.assertEqual(self.channel.published()["note"], "改过的日志")
        self.assertEqual(len(self.web.puts), 1)

    def testAReuploadedPackageGetsItsOwnAddress(self):
        self.web.publish("v6.0.0-pre.1", b"first")
        self.channel.sync()
        before = self.channel.published()["url"]
        self.web.releases.clear()
        self.web.publish("v6.0.0-pre.1", b"second")
        self.channel.sync()
        self.assertNotEqual(self.channel.published()["url"], before)
        self.assertEqual(self.web.objects[before], b"first")

    def testStopsOfferingAWithdrawnPreview(self):
        self.web.publish("v6.0.0-pre.1")
        self.channel.sync()
        self.web.releases.clear()
        self.channel.sync()
        self.assertIsNone(self.channel.published())

    def testAnyFailureKeepsThePublishedPreview(self):
        self.web.publish("v6.0.0-pre.1")
        self.channel.sync()
        before = self.channel.published()
        self.web.publish("v6.0.0-pre.2", b"newer")

        def cutDownload():
            self.web.packages["https://github.com/download/v6.0.0-pre.2"] = b"new"

        def repairDownload():
            self.web.packages["https://github.com/download/v6.0.0-pre.2"] = b"newer"

        failures = {
            "不完整": (cutDownload, repairDownload),
            "SignatureDoesNotMatch": (
                lambda: setattr(self.web, "rejectUpload", "SignatureDoesNotMatch"),
                lambda: setattr(self.web, "rejectUpload", None),
            ),
            "不一致": (
                lambda: setattr(self.web, "damageUpload", True),
                lambda: setattr(self.web, "damageUpload", False),
            ),
            "公开读取": (
                lambda: setattr(self.web, "privateBucket", True),
                lambda: setattr(self.web, "privateBucket", False),
            ),
        }
        for reason, (breakIt, repairIt) in failures.items():
            with self.subTest(reason):
                breakIt()
                with self.assertRaisesRegex(PreviewSyncError, reason):
                    self.channel.sync()
                repairIt()
                self.assertEqual(self.channel.published(), before)
                self.assertFalse(self.channel.status()["ok"])
                self.assertIn(reason, self.channel.status()["message"])
        self.channel.sync()
        self.assertEqual(self.channel.published()["version"], "6.0.0-pre.2")

    def testKeysAreEncryptedAndNeverSentInTheClear(self):
        self.web.publish("v6.0.0-pre.1")
        self.channel.sync()
        with closing(ai_markdown._connect()) as database:
            values = " ".join(str(row[0]) for row in database.execute("SELECT value FROM settings"))
        self.assertNotIn("SK-plain", values)
        self.assertNotIn("AK-plain", values)
        self.assertNotIn("SK-plain", str(self.web.puts))

    def testBlankKeysKeepTheSavedOnesButNotForAnotherEndpoint(self):
        self.channel.saveStorage(STORAGE[0], "other", STORAGE[2], "", "")
        self.assertEqual(self.channel.storage(), Storage(STORAGE[0], "other", STORAGE[2], "AK-plain", "SK-plain"))
        with self.assertRaisesRegex(ValueError, "重新填写密钥"):
            self.channel.saveStorage("https://evil.example", "other", STORAGE[2], "", "")
        for endpoint in ("http://cn-nb1.rains3.com", "https://a@b.example", "https://cn-nb1.rains3.com/x", "cn-nb1"):
            with self.subTest(endpoint), self.assertRaises(ValueError):
                self.channel.saveStorage(endpoint, *STORAGE[1:])

    def testOnlyOneSyncRunsAtATime(self):
        self.web.publish("v6.0.0-pre.1")
        entered, leave = threading.Event(), threading.Event()
        put = self.web.put

        def slowPut(*args, **kwargs):
            entered.set()
            leave.wait(10)
            return put(*args, **kwargs)

        self.web.put = slowPut
        worker = threading.Thread(target=self.channel.sync)
        worker.start()
        self.addCleanup(worker.join)
        self.addCleanup(leave.set)
        self.assertTrue(entered.wait(10))
        self.assertTrue(self.channel.busy())
        self.assertIn("对象存储", self.channel.status()["stage"])
        with self.assertRaisesRegex(PreviewSyncError, "正在进行"):
            self.channel.sync()
        leave.set()
        worker.join()
        self.assertFalse(self.channel.busy())
        self.assertEqual(len(self.web.puts), 1)

    def testSyncsHourly(self):
        self.assertTrue(self.channel.due())
        self.channel.sync()
        checkedAt = self.channel.status()["checked_at"]
        self.assertFalse(self.channel.due(checkedAt + 3599))
        self.assertTrue(self.channel.due(checkedAt + 3600))
        self.assertEqual(self.channel.sync(onlyIfDue=True), "")

    def testSignatureMatchesTheExampleInTheAwsDocs(self):
        # docs.aws.amazon.com/AmazonS3/latest/API/sig-v4-header-based-auth.html，“Example: PUT Object”
        payload = "44ce7dd67c959e0d3524ffac1771dfbba87d2b6b4b4e99e42034a8b803f8b072"
        storage = Storage(
            "https://s3.amazonaws.com", "examplebucket", "us-east-1",
            "AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY",
        )
        headers = preview_channel.signedHeaders(
            "PUT",
            "https://examplebucket.s3.amazonaws.com/test%24file.text",
            {"date": "Fri, 24 May 2013 00:00:00 GMT", "x-amz-storage-class": "REDUCED_REDUNDANCY"},
            payload,
            storage,
            datetime(2013, 5, 24, tzinfo=timezone.utc),
        )
        self.assertTrue(
            headers["authorization"].endswith(
                "Signature=98ad721746da40c64f1a55b78f14c238d841ea1380cd77a1b5971af0ece108bd"
            )
        )


class _AdminFixture(test_ai_admin.AIAdminTest):
    """Borrow the admin fixture without collecting AIAdminTest's own tests."""

    __test__ = False


class PreviewAdminTest(TestCase):
    ADMIN = "https://dash.djcatpro.top"
    API = "https://api.djcatpro.top"

    def setUp(self):
        self.admin = _AdminFixture("setUp")
        self.admin.setUp()
        self.addCleanup(self.admin.doCleanups)
        self.client = self.admin.client
        self.web = FakeWeb()
        channel = ai_markdown.app.extensions["preview_channel"]
        http = patch.object(channel, "_http", self.web)
        http.start()
        self.addCleanup(http.stop)

    def post(self, path, **data):
        page = self.client.get("/admin/preview/", base_url=self.ADMIN)
        return self.client.post(
            f"/admin/preview/{path}",
            base_url=self.ADMIN,
            data={"csrf_token": self.admin._csrf(page), **data},
            headers={"X-Requested-With": "XMLHttpRequest"},
        )

    def saveStorage(self):
        return self.post(
            "storage", **dict(zip(("endpoint", "bucket", "region", "access_key", "secret_key"), STORAGE))
        )

    def testAdministratorFillsInTheKeysOnceAndSyncs(self):
        self.admin._login()
        self.web.publish("v6.0.0-pre.1", note="第一个 <b>预览版</b>")
        self.assertIn("还没有填写对象存储的密钥", self.post("sync").get_json()["message"])
        self.assertEqual(self.saveStorage().status_code, 200)
        page = self.client.get("/admin/preview/", base_url=self.ADMIN).get_data(as_text=True)
        self.assertNotIn("SK-plain", page)
        self.assertNotIn("AK-plain", page)
        result = self.post("sync").get_json()
        self.assertEqual(result["message"], "已公布 6.0.0-pre.1")
        self.assertIn("第一个 &lt;b&gt;预览版", result["replace"]["preview-status"])

        answer = self.client.get("/app-store/client-preview", base_url=self.API).get_json()
        self.assertEqual(answer["latest_version"], "6.0.0-pre.1")
        self.assertEqual(answer["update_note"], "第一个 <b>预览版</b>")
        self.assertTrue(answer["url"].startswith(BUCKET))
        self.assertEqual((answer["size"], len(answer["sha256"])), (7, 64))

    def testAnswersWithoutAPreviewAndOnlyOnTheApiHost(self):
        answer = self.client.get("/app-store/client-preview", base_url=self.API)
        self.assertEqual(answer.get_json(), {"latest_version": None})
        self.assertEqual(self.client.get("/app-store/client-preview", base_url=self.ADMIN).status_code, 404)

    def testAdminPagesNeedALogin(self):
        self.assertEqual(self.client.get("/admin/preview/", base_url=self.ADMIN).status_code, 302)
        self.assertEqual(self.client.get("/admin/preview/", base_url=self.API).status_code, 404)
