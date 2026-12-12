"""AI 整理带图：Image Marker、图片转发与存储、审批页和 Example Denoise。"""

import base64
import json
import os
import time
from contextlib import closing
from datetime import datetime, timedelta
from unittest import TestCase
from unittest.mock import MagicMock, patch

from werkzeug.datastructures import MultiDict

from server import ai_images, ai_markdown
# 只借夹具：把测试类本身导进来会让 pytest 在这里再收集一遍它的测试。
from tests import test_ai_admin, test_ai_prompt_examples

BASE_URL = test_ai_prompt_examples.BASE_URL
_borrowedLogin = test_ai_prompt_examples.ConversionLogReviewTest._login
_borrowedLog = test_ai_prompt_examples.ConversionLogReviewTest._log

JPEG = b"\xff\xd8\xff\xe0" + b"jpeg-body" * 20
PNG = b"\x89PNG\r\n\x1a\n" + b"png-body" * 20


def encoded(data):
    return base64.b64encode(data).decode("ascii")


class ImageMarkerTest(TestCase):
    def testMarkerStylesAndNumbers(self):
        self.assertEqual(ai_images.markerStyle("〔图12〕"), ("〔图{}〕", 12))
        self.assertEqual(ai_images.markerStyle("【图片3】"), ("【图片{}】", 3))
        self.assertEqual(ai_images.markerStyle("图1"), (None, None))
        self.assertEqual(ai_images.markerNumbers("【图2】见〔图1〕和【图2】"), [1, 2])

    def testMarkersAreNormalizedOnlyWhenNothingClashes(self):
        self.assertEqual(
            ai_images.normalizedMarkers(["做〔图1〕", "- 〔图1〕"], "〔图{}〕"),
            ["做【图1】", "- 【图1】"],
        )
        # 老师自己写着【图1】，客户端才改用〔图N〕：换过去就和老师的字混在一起了。
        texts = ["【图1】是课本的图，作业见〔图1〕", "〔图1〕"]
        self.assertEqual(ai_images.normalizedMarkers(texts, "〔图{}〕"), texts)
        # 没有图片时只认一种写法；两种写法混着用就不知道哪个是标记。
        self.assertEqual(ai_images.normalizedMarkers(["〖图1〗"], None), ["【图1】"])
        mixed = ["〖图1〗和〔图2〕"]
        self.assertEqual(ai_images.normalizedMarkers(mixed, None), mixed)

    def testOnlySupportedImagesAreAccepted(self):
        self.assertEqual(ai_images.decodeImage(encoded(JPEG), 10_000), (JPEG, "jpg"))
        self.assertEqual(
            ai_images.decodeImage(f"data:image/png;base64,{encoded(PNG)}", 10_000),
            (PNG, "png"),
        )
        for value in ("", "不是base64", encoded(b"plain text")):
            with self.assertRaises(ai_images.ImageError):
                ai_images.decodeImage(value, 10_000)
        with self.assertRaises(ai_images.ImageError):
            ai_images.decodeImage(encoded(JPEG), 10)


class ImageConversionTest(TestCase):
    setUp = test_ai_admin.AIAdminTest.setUp

    def _convert(self, content, images):
        upstream = MagicMock()
        upstream.iter_lines.return_value = [
            'data: {"choices":[{"delta":{"content":"- 做【图1】"}}]}'.encode(),
            b"data: [DONE]",
        ]
        with (
            patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
            patch.object(ai_markdown.requests, "post", return_value=upstream) as post,
        ):
            response = self.client.post(
                "/ai/markdown",
                json={"content": content, "machine_id": "a" * 64, "images": images},
                buffered=True,
            )
        return response, post

    def testImagesAreForwardedBehindTheirMarkersAndKeptWithTheLog(self):
        response, post = self._convert(
            "数学作业见〔图1〕",
            [{"marker": "〔图1〕", "data": encoded(JPEG)}],
        )

        self.assertEqual(response.status_code, 200)
        teacher = post.call_args.kwargs["json"]["messages"][-1]["content"]
        self.assertEqual(teacher[0], {"type": "text", "text": "数学作业见〔图1〕"})
        self.assertEqual(teacher[1], {"type": "text", "text": "〔图1〕："})
        self.assertEqual(
            teacher[2]["image_url"]["url"], f"data:image/jpeg;base64,{encoded(JPEG)}"
        )
        log = ai_markdown._conversionLogRows()[0][0]
        self.assertEqual(log["image_count"], 1)
        self.assertEqual(log["images"][0]["marker"], "〔图1〕")
        stored = ai_markdown._imageDirectory("logs") / log["images"][0]["file"]
        self.assertEqual(stored.read_bytes(), JPEG)

    def testTextOnlyRequestsLookExactlyAsBefore(self):
        response, post = self._convert("英语做97页", [])

        self.assertEqual(response.status_code, 200)
        self.assertEqual(
            post.call_args.kwargs["json"]["messages"][-1],
            {"role": "user", "content": "英语做97页"},
        )

    def testBadImagesAreTurnedAwayBeforeAnyQuotaIsSpent(self):
        cases = {
            "too many": [
                {"marker": f"【图{n}】", "data": encoded(JPEG)} for n in range(1, 7)
            ],
            "marker not in text": [{"marker": "【图9】", "data": encoded(JPEG)}],
            "not a marker": [{"marker": "图1", "data": encoded(JPEG)}],
            "not an image": [{"marker": "【图1】", "data": encoded(b"hello")}],
            "same marker twice": [
                {"marker": "【图1】", "data": encoded(JPEG)},
                {"marker": "【图1】", "data": encoded(PNG)},
            ],
        }
        content = "".join(f"【图{n}】" for n in range(1, 7))
        for name, images in cases.items():
            with self.subTest(name):
                response, post = self._convert(content, images)
                self.assertEqual(response.status_code, 400)
                post.assert_not_called()
        self.assertIn("最多附 5 张", self._convert(content, cases["too many"])[0].json["message"])

    def testPromptExampleImagesTravelWithTheirTurn(self):
        directory = ai_markdown._imageDirectory("examples")
        fileName = ai_images.storeImage(directory, PNG, "png")
        with closing(ai_markdown._connect()) as database:
            database.execute("DELETE FROM prompt_examples")
            ai_markdown._appendPromptExample(
                database,
                "作业见【图1】【图2】",
                "【图1】",
                ai_markdown._nowIso(),
                ai_images.dumpImages(
                    [{"n": 1, "file": fileName}, {"n": 2, "file": "0" * 64 + ".jpg"}]
                ),
            )
            database.commit()

        messages = ai_markdown._conversionMessages("", "英语做97页")

        # 第 2 张图的文件已经不在了：只发还在的那张，标记照样留在文字里。
        self.assertEqual(
            messages[1]["content"],
            [
                {"type": "text", "text": "作业见【图1】【图2】"},
                {"type": "text", "text": "【图1】："},
                {"type": "image_url", "image_url": {"url": f"data:image/png;base64,{encoded(PNG)}"}},
            ],
        )
        self.assertEqual(messages[2], {"role": "assistant", "content": "【图1】"})

    def testDescribedExampleImagesTravelAsText(self):
        directory = ai_markdown._imageDirectory("examples")
        described = ai_images.storeImage(directory, PNG, "png")
        legacy = ai_images.storeImage(directory, JPEG, "jpg")
        with closing(ai_markdown._connect()) as database:
            database.execute("DELETE FROM prompt_examples")
            ai_markdown._appendPromptExample(
                database,
                "作业见【图1】【图2】",
                "【图1】",
                ai_markdown._nowIso(),
                ai_images.dumpImages(
                    [
                        {"n": 1, "file": described, "text": "练习册第 12 页"},
                        {"n": 2, "file": legacy},
                    ]
                ),
            )
            database.commit()

        messages = ai_markdown._conversionMessages("", "英语做97页")

        # 写成文字的图只发文字；还没写成文字的旧示例照旧发图。
        self.assertEqual(
            messages[1]["content"],
            [
                {
                    "type": "text",
                    "text": "作业见【图1】【图2】\n\n【图1】（这张图片已转成文字）：\n练习册第 12 页",
                },
                {"type": "text", "text": "【图2】："},
                {"type": "image_url", "image_url": {"url": f"data:image/jpeg;base64,{encoded(JPEG)}"}},
            ],
        )


class ImageStorageTest(TestCase):
    setUp = test_ai_admin.AIAdminTest.setUp

    def _age(self, path, days):
        moment = time.time() - days * 86400
        os.utime(path, (moment, moment))

    def testLogImagesGoAfterThirtyDaysButApprovedTextStays(self):
        ai_markdown._saveConversionLog(
            "a" * 64, "见【图1】", "【图1】", "", [("【图1】", JPEG, ai_images.storeImage(
                ai_markdown._imageDirectory("logs"), JPEG, "jpg"))]
        )
        log = ai_markdown._conversionLogRows()[0][0]
        path = ai_markdown._imageDirectory("logs") / log["images"][0]["file"]
        old = (
            datetime.now(ai_markdown.TIMEZONE)
            - timedelta(days=ai_markdown.CONVERSION_LOG_RETENTION_DAYS + 1)
        ).isoformat(timespec="seconds")
        with closing(ai_markdown._connect()) as database:
            database.execute(
                "UPDATE conversion_logs SET created_at = ?, status = 'approved'", (old,)
            )
            database.execute("DELETE FROM settings WHERE key = 'conversion_log_cleanup_day'")
            database.commit()
        self._age(path, 2)

        ai_markdown._cleanupConversionLogs()

        kept = ai_markdown._getConversionLog(log["id"])
        self.assertEqual(kept["input_content"], "见【图1】")
        self.assertEqual(kept["images"], [])
        self.assertFalse(path.exists())

    def testAFreshlyWrittenImageIsNotCollectedBeforeItsRowCommits(self):
        directory = ai_markdown._imageDirectory("logs")
        fileName = ai_images.storeImage(directory, JPEG, "jpg")

        ai_markdown._removeUnusedLogImages()

        self.assertTrue((directory / fileName).exists())

    def testOldDatabasesGainImageColumnsAndRecogniseTheBuiltinExamples(self):
        with closing(ai_markdown.sqlite3.connect(ai_markdown.DATABASE_PATH)) as database:
            database.executescript(
                """
                CREATE TABLE conversion_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, machine_id TEXT NOT NULL,
                    input_content TEXT NOT NULL, output_content TEXT NOT NULL,
                    custom_style TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL,
                    status TEXT NOT NULL DEFAULT 'pending');
                CREATE TABLE prompt_examples (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, input_content TEXT NOT NULL,
                    output_content TEXT NOT NULL, sort_order INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL);
                """
            )
            builtinInput, builtinOutput = ai_markdown.DEFAULT_EXAMPLES[0]
            database.execute(
                "INSERT INTO prompt_examples(input_content, output_content, created_at) "
                "VALUES (?, ?, 'x'), ('化学做98页', '- 做98页', 'x'), ('手写', '- 手写', 'x')",
                (builtinInput, builtinOutput),
            )
            database.execute(
                "INSERT INTO conversion_logs(machine_id, input_content, output_content, "
                "created_at, status) VALUES ('m', '化学做98页', '- 做98页', 'x', 'approved')"
            )
            database.commit()

        examples = ai_markdown._allPromptExamples()

        self.assertEqual([example["builtin"] for example in examples], [True, False, False])
        self.assertEqual(
            [example["source_log_id"] for example in examples], [None, 1, None]
        )
        self.assertEqual(ai_markdown._getConversionLog(1)["images"], [])


def _fakeDescription(apiKey, model, inputContent, marker, data, fileName):
    return f"{marker}的描述"


class ImageApprovalTest(TestCase):
    _csrf = test_ai_admin.AIAdminTest._csrf
    _login = _borrowedLogin

    def setUp(self):
        test_ai_admin.AIAdminTest.setUp(self)
        patcher = patch.object(ai_markdown, "_describeImage", side_effect=_fakeDescription)
        self.describe = patcher.start()
        self.addCleanup(patcher.stop)
        keyPatcher = patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"})
        keyPatcher.start()
        self.addCleanup(keyPatcher.stop)

    def _imageLog(self, content="作业见〔图1〕", output="- 〔图1〕", marker="〔图1〕", data=JPEG):
        fileName = ai_images.storeImage(ai_markdown._imageDirectory("logs"), data, "jpg")
        ai_markdown._saveConversionLog(
            "a" * 64, content, output, "", [(marker, data, fileName)]
        )
        return ai_markdown._conversionLogRows()[0][0], fileName

    def _post(self, url, csrf, **fields):
        data = MultiDict([("csrf_token", csrf)])
        for key, values in fields.items():
            for value in values if isinstance(values, list) else [values]:
                data.add(key, value)
        return self.client.post(
            url, base_url=BASE_URL, data=data, headers={"X-Requested-With": "XMLHttpRequest"}
        )

    def testApprovalPagesShowTheRLHFTipAndNormalizedMarkers(self):
        csrf = self._login()
        log, fileName = self._imageLog()

        for url in (
            "/admin/ai/markdown/logs/review",
            f"/admin/ai/markdown/logs/{log['id']}/add",
            "/admin/ai/markdown/examples/new",
        ):
            with self.subTest(url):
                page = self.client.get(url, base_url=BASE_URL).get_data(as_text=True)
                self.assertIn("你正在 RLHF （基于人类反馈的强化学习）模式", page)
        page = self.client.get(
            f"/admin/ai/markdown/logs/{log['id']}/add", base_url=BASE_URL
        ).get_data(as_text=True)
        self.assertIn("作业见【图1】", page)
        self.assertIn(f"1|log:{fileName}", page)
        self.assertIn(f"/admin/ai/markdown/images/logs/{fileName}", page)
        self.assertTrue(csrf)

    def testApprovingCopiesTheImagesIntoTheExample(self):
        csrf = self._login()
        log, fileName = self._imageLog()

        response = self._post(
            f"/admin/ai/markdown/logs/{log['id']}/approve",
            csrf,
            input_content="作业见【图1】",
            output_content="【图1】",
            image=f"1|log:{fileName}",
        )

        self.assertEqual(response.status_code, 200, response.json)
        example = ai_markdown._allPromptExamples()[-1]
        self.assertEqual(
            example["images"], [{"n": 1, "file": fileName, "text": "【图1】的描述"}]
        )
        self.assertEqual(self.describe.call_args.args[2:4], ("作业见【图1】", "【图1】"))
        self.assertEqual(self.describe.call_args.args[4], JPEG)
        self.assertEqual(example["source_log_id"], log["id"])
        self.assertTrue((ai_markdown._imageDirectory("examples") / fileName).exists())
        self.assertTrue(response.json["redirect"].endswith("/admin/ai/markdown/logs/review"))

    def testFormsCanOnlyNameTheRecordsOwnImages(self):
        csrf = self._login()
        log, _ = self._imageLog()
        other = ai_images.storeImage(ai_markdown._imageDirectory("logs"), PNG, "png")

        response = self._post(
            f"/admin/ai/markdown/logs/{log['id']}/add",
            csrf,
            input_content="作业见【图1】",
            output_content="【图1】",
            image=f"1|log:{other}",
        )

        self.assertEqual(response.status_code, 400)
        self.assertEqual(ai_markdown._getConversionLog(log["id"])["status"], "pending")

    def testAnImageNeedsItsMarkerInTheInput(self):
        csrf = self._login()
        log, fileName = self._imageLog()

        response = self._post(
            f"/admin/ai/markdown/logs/{log['id']}/add",
            csrf,
            input_content="作业",
            output_content="- 作业",
            image=f"1|log:{fileName}",
        )

        self.assertEqual(response.status_code, 400)
        self.assertIn("【图1】", response.json["message"])

    def _addFiveImageExamples(self, csrf, count):
        images = [f"{n}|data:image/png;base64,{encoded(PNG + bytes([n]))}" for n in range(1, 6)]
        for _ in range(count):
            response = self._post(
                "/admin/ai/markdown/examples/new",
                csrf,
                input_content="".join(f"【图{n}】" for n in range(1, 6)),
                output_content="都是作业",
                image=images,
            )
            self.assertEqual(response.status_code, 200, response.json)

    def testDescribedImagesNoLongerCountAgainstAnyTotal(self):
        csrf = self._login()
        self._addFiveImageExamples(csrf, 3)

        self.assertEqual(
            sum(len(example["images"]) for example in ai_markdown._allPromptExamples()), 15
        )
        page = self.client.get("/admin/ai/markdown/examples/", base_url=BASE_URL)
        self.assertNotIn("仍按图片发送", page.get_data(as_text=True))

    def testOneExampleHoldsAtMostFiveImages(self):
        csrf = self._login()
        response = self._post(
            "/admin/ai/markdown/examples/new",
            csrf,
            input_content="".join(f"【图{n}】" for n in range(1, 7)),
            output_content="都是作业",
            image=[f"{n}|data:image/png;base64,{encoded(PNG + bytes([n]))}" for n in range(1, 7)],
        )

        self.assertEqual(response.status_code, 400)
        self.assertIn("最多 5 张", response.json["message"])
        self.describe.assert_not_called()

    def testATypedDescriptionIsKeptAndOnlyBlankOnesAreWritten(self):
        csrf = self._login()
        response = self._post(
            "/admin/ai/markdown/examples/new",
            csrf,
            input_content="见【图1】【图2】",
            output_content="【图1】",
            image=[
                f"1|data:image/jpeg;base64,{encoded(JPEG)}",
                f"2|data:image/png;base64,{encoded(PNG)}",
            ],
            image_text_1="  老师写的描述  ",
            image_text_2="   ",
        )

        self.assertEqual(response.status_code, 200, response.json)
        images = ai_markdown._allPromptExamples()[-1]["images"]
        self.assertEqual([image["text"] for image in images], ["老师写的描述", "【图2】的描述"])
        self.assertEqual(self.describe.call_count, 1)

        # 编辑页把已有的描述带出来，原样保存不再问模型。
        example = ai_markdown._allPromptExamples()[-1]
        page = self.client.get(
            f"/admin/ai/markdown/examples/{example['id']}/edit", base_url=BASE_URL
        ).get_data(as_text=True)
        self.assertIn(json.dumps("老师写的描述")[1:-1], page)
        response = self._post(
            f"/admin/ai/markdown/examples/{example['id']}/edit",
            csrf,
            input_content="见【图1】【图2】",
            output_content="【图1】",
            image=[f"{image['n']}|example:{image['file']}" for image in example["images"]],
            image_text_1="老师写的描述",
            image_text_2="【图2】的描述",
        )
        self.assertEqual(response.status_code, 200, response.json)
        self.assertEqual(self.describe.call_count, 1)

    def testAFailedDescriptionSavesNothing(self):
        csrf = self._login()
        log, fileName = self._imageLog()
        self.describe.side_effect = ai_markdown.ExampleImageError("整理模型把【图1】写成文字超时")

        response = self._post(
            f"/admin/ai/markdown/logs/{log['id']}/approve",
            csrf,
            input_content="作业见【图1】",
            output_content="【图1】",
            image=f"1|log:{fileName}",
        )

        self.assertEqual(response.status_code, 400)
        self.assertIn("超时", response.json["message"])
        self.assertEqual(ai_markdown._getConversionLog(log["id"])["status"], "pending")
        self.assertFalse(any(example["images"] for example in ai_markdown._allPromptExamples()))

    def _oldExample(self, text, *images):
        directory = ai_markdown._imageDirectory("examples")
        stored = [
            {"n": n, "file": ai_images.storeImage(directory, data, "png")}
            for n, data in enumerate(images, 1)
        ]
        with closing(ai_markdown._connect()) as database:
            ai_markdown._appendPromptExample(
                database, text, "【图1】", ai_markdown._nowIso(), ai_images.dumpImages(stored)
            )
            database.commit()
        return ai_markdown._allPromptExamples()[-1]

    def testOldExampleImagesAreTurnedIntoTextInOneGo(self):
        csrf = self._login()
        first = self._oldExample("见【图1】【图2】", PNG, PNG + b"2")
        second = self._oldExample("另见【图1】", PNG + b"3")
        page = self.client.get("/admin/ai/markdown/examples/", base_url=BASE_URL)
        self.assertIn("还有 3 张图片", page.get_data(as_text=True))
        self.assertIn("图片转成文字", page.get_data(as_text=True))

        response = self._post("/admin/ai/markdown/examples/describe-images", csrf)

        self.assertEqual(response.status_code, 200, response.json)
        self.assertIn("已把 3 张", response.json["message"])
        self.assertEqual(
            [image["text"] for image in ai_markdown._getPromptExample(first["id"])["images"]],
            ["【图1】的描述", "【图2】的描述"],
        )
        self.assertEqual(
            self.describe.call_args_list[-1].args[2:4], ("另见【图1】", "【图1】")
        )
        self.assertEqual(
            ai_markdown._getPromptExample(second["id"])["images"][0]["text"], "【图1】的描述"
        )
        page = self.client.get("/admin/ai/markdown/examples/", base_url=BASE_URL)
        self.assertNotIn("图片转成文字", page.get_data(as_text=True))

    def testAnExampleEditedWhileItsImagesAreDescribedIsLeftAlone(self):
        csrf = self._login()
        example = self._oldExample("见【图1】", PNG)

        def editMeanwhile(apiKey, model, inputContent, marker, data, fileName):
            with closing(ai_markdown._connect()) as database:
                database.execute(
                    "UPDATE prompt_examples SET output_content = '改过了' WHERE id = ?",
                    (example["id"],),
                )
                database.commit()
            return "描述"

        self.describe.side_effect = editMeanwhile
        response = self._post("/admin/ai/markdown/examples/describe-images", csrf)

        self.assertIn("已跳过", response.json["message"])
        self.assertNotIn("text", ai_markdown._getPromptExample(example["id"])["images"][0])

    def testDescribingOldImagesFailsWithoutChangingAnything(self):
        csrf = self._login()
        example = self._oldExample("见【图1】", PNG)
        self.describe.side_effect = ai_markdown.ExampleImageError("整理模型把【图1】写成文字超时")

        response = self._post("/admin/ai/markdown/examples/describe-images", csrf)

        self.assertEqual(response.status_code, 502)
        self.assertIn("超时", response.json["message"])
        self.assertNotIn("text", ai_markdown._getPromptExample(example["id"])["images"][0])

    def testTheModelIsAskedToTranscribeThePicture(self):
        answer = MagicMock()
        answer.status_code = 200
        answer.url = ai_markdown.DEEPSEEK_API
        answer.history = []
        answer.json.return_value = {"choices": [{"message": {"content": " 作业照片：做 12 页 "}}]}
        self.describe.side_effect = None
        patch.stopall()

        with (
            patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
            patch.object(ai_markdown.requests, "post", return_value=answer) as post,
        ):
            descriptions = ai_markdown._describeImages(
                [("作业见【图1】", "【图1】", JPEG, "a" * 64 + ".jpg")]
            )

        self.assertEqual(descriptions, ["作业照片：做 12 页"])
        sent = post.call_args.kwargs["json"]
        self.assertEqual(sent["messages"][0]["content"], ai_markdown.IMAGE_DESCRIPTION_PROMPT)
        self.assertEqual(
            sent["messages"][1]["content"][2]["image_url"]["url"],
            f"data:image/jpeg;base64,{encoded(JPEG)}",
        )
        self.assertIn("作业见【图1】", sent["messages"][1]["content"][0]["text"])

        answer.status_code = 401
        with (
            patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
            patch.object(ai_markdown.requests, "post", return_value=answer),
            self.assertRaisesRegex(ai_markdown.ExampleImageError, "HTTP 401"),
        ):
            ai_markdown._describeImages([("作业见【图1】", "【图1】", JPEG, "a" * 64 + ".jpg")])

    def testEditingCanDropAnImageAndAddAnother(self):
        csrf = self._login()
        self._post(
            "/admin/ai/markdown/examples/new",
            csrf,
            input_content="见【图1】【图2】",
            output_content="【图1】",
            image=[
                f"1|data:image/jpeg;base64,{encoded(JPEG)}",
                f"2|data:image/png;base64,{encoded(PNG)}",
            ],
        )
        example = ai_markdown._allPromptExamples()[-1]
        kept = next(image["file"] for image in example["images"] if image["n"] == 2)

        response = self._post(
            f"/admin/ai/markdown/examples/{example['id']}/edit",
            csrf,
            input_content="见【图1】【图2】",
            output_content="【图2】",
            image=[f"1|example:{kept}", f"2|data:image/jpeg;base64,{encoded(JPEG + b'2')}"],
        )

        self.assertEqual(response.status_code, 200, response.json)
        images = ai_markdown._getPromptExample(example["id"])["images"]
        self.assertEqual([image["n"] for image in images], [1, 2])
        self.assertEqual(images[0]["file"], kept)

    def testImageFilterAndRLHFModeFollowEachOther(self):
        csrf = self._login()
        ai_markdown._saveConversionLog("a" * 64, "英语做97页", "- 做97页", "")
        log, _ = self._imageLog()

        listing = self.client.get(
            "/admin/ai/markdown/logs/?images=1", base_url=BASE_URL
        ).get_data(as_text=True)
        self.assertIn("1 张图", listing)
        self.assertNotIn("英语做97页", listing)
        self.assertIn("/admin/ai/markdown/logs/review?images=1", listing)

        review = self.client.get(
            "/admin/ai/markdown/logs/review?images=1", base_url=BASE_URL
        ).get_data(as_text=True)
        self.assertIn("还有 1 条带图的待审批", review)
        self.assertIn(f"/admin/ai/markdown/logs/{log['id']}/approve?images=1", review)

        response = self._post(
            f"/admin/ai/markdown/logs/{log['id']}/reject?images=1", csrf
        )
        self.assertTrue(response.json["redirect"].endswith("/logs/review?images=1"))

    def testImagesAreOnlyServedToTheAdmin(self):
        log, fileName = self._imageLog()
        url = f"/admin/ai/markdown/images/logs/{fileName}"

        self.assertNotEqual(self.client.get(url, base_url=BASE_URL).status_code, 200)
        self._login()
        response = self.client.get(url, base_url=BASE_URL)
        self.assertEqual(response.data, JPEG)
        self.assertEqual(response.mimetype, "image/jpeg")
        self.assertEqual(
            self.client.get("/admin/ai/markdown/images/logs/..%2Fusage.sqlite3", base_url=BASE_URL).status_code,
            404,
        )
        self.assertTrue(log)


class ExampleDenoiseTest(TestCase):
    setUp = test_ai_admin.AIAdminTest.setUp
    _csrf = test_ai_admin.AIAdminTest._csrf
    _login = _borrowedLogin
    _post = ImageApprovalTest._post

    def _addFromLog(self, csrf, text):
        logId = _borrowedLog(self, text)
        self._post(
            f"/admin/ai/markdown/logs/{logId}/add",
            csrf,
            input_content=text,
            output_content=f"- {text}",
        )
        return logId, ai_markdown._allPromptExamples()[-1]

    def _modelAnswer(self, remove):
        response = MagicMock()
        response.status_code = 200
        response.url = ai_markdown.DEEPSEEK_API
        response.history = []
        response.json.return_value = {
            "choices": [{"message": {"content": json.dumps({"remove": remove})}}]
        }
        return response

    def testDenoiseSuggestsThenClearsOnlyWhatWasConfirmed(self):
        csrf = self._login()
        logId, noisy = self._addFromLog(csrf, "化学做98页")
        _, kept = self._addFromLog(csrf, "物理做随堂小练")
        builtin = ai_markdown._allPromptExamples()[0]
        answer = self._modelAnswer(
            [
                {"id": noisy["id"], "reason": "只有一行"},
                {"id": builtin["id"], "reason": "内置的不能挑"},
                {"id": 99999, "reason": "不存在"},
            ]
        )

        with (
            patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
            patch.object(ai_markdown.requests, "post", return_value=answer) as post,
        ):
            response = self._post("/admin/ai/markdown/examples/denoise", csrf, thinking="1")

        self.assertEqual(response.status_code, 200, response.json)
        sent = post.call_args.kwargs["json"]
        self.assertEqual(sent["response_format"], {"type": "json_object"})
        self.assertEqual(sent["thinking"], {"type": "enabled"})
        self.assertEqual(sent["reasoning_effort"], "low")
        listing = sent["messages"][1]["content"][0]["text"]
        self.assertIn("内置，只作参照", listing)
        results = response.json["replace"]["denoise-results"]
        self.assertIn("只有一行", results)
        self.assertNotIn("内置的不能挑", results)
        fingerprint = ai_markdown._exampleFingerprint(noisy)
        self.assertIn(f'value="{noisy["id"]}:{fingerprint}"', results)

        response = self._post(
            "/admin/ai/markdown/examples/denoise/apply",
            csrf,
            example=f"{noisy['id']}:{fingerprint}",
        )

        self.assertIn("已清出 1 条", response.json["message"])
        ids = [example["id"] for example in ai_markdown._allPromptExamples()]
        self.assertNotIn(noisy["id"], ids)
        self.assertIn(kept["id"], ids)
        self.assertEqual(ai_markdown._getConversionLog(logId)["status"], "rejected")

    def testExamplesChangedSinceTheSuggestionAreSkipped(self):
        csrf = self._login()
        _, example = self._addFromLog(csrf, "化学做98页")
        fingerprint = ai_markdown._exampleFingerprint(example)
        ai_markdown._updatePromptExample(example["id"], "化学做98页和99页", "- 做98、99页")

        response = self._post(
            "/admin/ai/markdown/examples/denoise/apply",
            csrf,
            example=f"{example['id']}:{fingerprint}",
        )

        self.assertIn("1 条在这期间被改过或删了", response.json["message"])
        self.assertIsNotNone(ai_markdown._getPromptExample(example["id"]))

    def testModelFailuresAreExplained(self):
        csrf = self._login()
        self._addFromLog(csrf, "化学做98页")
        rejected = self._modelAnswer([])
        rejected.status_code = 402
        garbled = self._modelAnswer([])
        garbled.json.return_value = {"choices": [{"message": {"content": "不是 JSON"}}]}

        for answer, message in ((rejected, "HTTP 402"), (garbled, "无法解析")):
            with (
                self.subTest(message),
                patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
                patch.object(ai_markdown.requests, "post", return_value=answer),
            ):
                response = self._post("/admin/ai/markdown/examples/denoise", csrf)
                self.assertEqual(response.status_code, 502)
                self.assertIn(message, response.json["message"])

    def testThinkingCanBeTurnedOff(self):
        csrf = self._login()
        self._addFromLog(csrf, "化学做98页")
        with (
            patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
            patch.object(ai_markdown.requests, "post", return_value=self._modelAnswer([])) as post,
        ):
            self._post("/admin/ai/markdown/examples/denoise", csrf)
        sent = post.call_args.kwargs["json"]
        self.assertEqual(sent["thinking"], {"type": "disabled"})
        self.assertNotIn("reasoning_effort", sent)

    def testATimeoutIsNotReportedAsDeepSeekOffline(self):
        csrf = self._login()
        self._addFromLog(csrf, "化学做98页")
        with (
            patch.dict(os.environ, {"DEEPSEEK_API_KEY": "test-only"}),
            patch.object(
                ai_markdown.requests, "post", side_effect=ai_markdown.requests.ReadTimeout()
            ),
        ):
            response = self._post("/admin/ai/markdown/examples/denoise", csrf, thinking="1")
        self.assertEqual(response.status_code, 502)
        self.assertIn("思考超时", response.json["message"])

    def testOnlyBuiltinExamplesNeedNoDenoise(self):
        csrf = self._login()
        with patch.object(ai_markdown.requests, "post") as post:
            response = self._post("/admin/ai/markdown/examples/denoise", csrf)
        post.assert_not_called()
        self.assertIn("不用去噪", response.json["message"])


class DefaultPromptTest(TestCase):
    def testDefaultPromptExplainsMarkersAndTheirBrackets(self):
        prompt = ai_markdown.DEFAULT_PROMPT_TEMPLATE
        self.assertIn("【图1】【图2】这样的标记代表随后附上的第 1、2 张图片", prompt)
        for template in ai_images.MARKER_TEMPLATES[1:]:
            self.assertIn(template.format(1), prompt)
        self.assertIn("当整理原文中手动写了【图1】这样的标记时，为了避免冲突", prompt)
        self.assertIn("照这次正文里写的那种括号", prompt)
