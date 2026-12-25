import hashlib
import io
import re
import zipfile
from types import SimpleNamespace

import pytest
import requests

from app.common import incremental_update, update_download
from app.common.incremental_update import (
    FILES_NAME,
    LIST_NAME,
    RELEASES,
    SOURCES,
    IncrementalUpdateWorker,
    latestRelease,
    readFileList,
)
from app.common.update_download import validateClientUpdateZip
from app.config.constants import DOWNLOAD_URL, UPDATE_API
from app.view.windows.main_window import UpdateWorker

MIRROR, SAME_OWNER = SOURCES[1:3]
OTHER_MIRROR, THIRD_MIRROR, FOURTH_MIRROR = SOURCES[6:9]
fetchText = incremental_update._fetchText  # conftest 把它换成了连不上


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def sums(files):
    return "".join(f"{sha256(data)}  {name}\n" for name, data in files.items())


def packed(files):
    data = io.BytesIO()
    with zipfile.ZipFile(data, "w", zipfile.ZIP_DEFLATED) as archive:
        for name, content in files.items():
            archive.writestr(zipfile.ZipInfo(name), content, zipfile.ZIP_DEFLATED)  # 不记当时的时间：各个来源上是同一个包
    return data.getvalue()


OLD = {
    "djcat.exe": b"MZ old" * 100,
    "updater.exe": b"MZ old updater",
    "qt6core.dll": b"MZ qt" * 100,
    "PySide6/QtCore.pyd": b"MZ pyside",
    "app/assets/logo.png": b"PNG",
}
NEW = OLD | {"djcat.exe": b"MZ new" * 100, "updater.exe": b"MZ new updater"}


class Answer:
    """requests 的答复，认 Range。"""

    def __init__(self, url, data, wanted):
        self.url, self.history, self.headers = url, [], {}
        self.status_code = 200
        if wanted:
            start, end = re.fullmatch(r"bytes=(\d+)-(\d*)", wanted).groups()
            end = min(int(end or len(data)), len(data) - 1)
            self.status_code = 206
            self.headers["Content-Range"] = f"bytes {start}-{end}/{len(data)}"
            data = data[int(start) : end + 1]
        self.headers["Content-Length"] = str(len(data))
        self.data = data

    def __enter__(self):
        return self

    def __exit__(self, *_):
        pass

    def close(self):
        pass

    def raise_for_status(self):
        pass

    def json(self):
        return requests.models.complexjson.loads(self.data)

    def iter_content(self, chunk_size):
        for at in range(0, len(self.data), chunk_size):
            yield self.data[at : at + chunk_size]


class Web:
    """假的 GitHub、镜像和更新服务器：没放东西的地址一律连不上。"""

    def __init__(self):
        self.pages = {}
        self.asked = []

    def get(self, url, headers=None, **_options):
        self.asked.append(url)
        if url not in self.pages:
            raise requests.ConnectionError(url)
        return Answer(url, self.pages[url], (headers or {}).get("Range"))

    def publish(self, source, version, files, changed=None, latest=True):
        """在一个来源上发布一版；changed 是增量包里带的文件。"""
        name = f"DJCat-Pro-v{version}-Windows-x86_64"
        changed = changed or ("djcat.exe", "updater.exe")
        assets = {
            f"{name}.zip": packed(files),
            f"Update-v{version}-Windows-x86_64.pack": packed(
                {n: files[n] for n in changed} | {FILES_NAME: sums(files).encode()}
            ),
        }
        assets[LIST_NAME] = sums(assets).encode()
        for asset, data in assets.items():
            self.pages[f"{source}{RELEASES}/download/v{version}/{asset}"] = data
            if latest:
                self.pages[f"{source}{RELEASES}/latest/download/{asset}"] = data

    def downloads(self):
        """真的去下载过的包，去掉来源。"""
        return {url.rpartition("/")[2] for url in self.asked if url.endswith((".zip", ".pack"))}


@pytest.fixture
def web(monkeypatch):
    web = Web()
    monkeypatch.setattr(requests, "get", web.get)
    monkeypatch.setattr(incremental_update, "_fetchText", fetchText)
    monkeypatch.setattr(incremental_update, "PATIENCE", 0.3)
    return web


@pytest.fixture
def install(monkeypatch, tmp_path):
    """装着旧版本的程序目录，里面还有便携数据和用户自己放的文件。"""
    root = tmp_path / "DJCat"
    for name, data in (OLD | {"DJCatPro/UserConfig.json": b"{}", "我的.txt": b"1"}).items():
        path = root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    monkeypatch.setattr(incremental_update, "APP_DIR", root)
    monkeypatch.setattr(incremental_update, "UPDATE_DIR", root / "Updata")
    return root


def download(web, install, during=None):
    release = latestRelease()
    web.asked.clear()
    worker = IncrementalUpdateWorker(
        release,
        DOWNLOAD_URL,
        install / "Updata" / "DJCat-Pro.zip",
        validator=validateClientUpdateZip,
    )
    outcome = SimpleNamespace(prepared=0)

    def finish(path, error, canceled):
        outcome.path, outcome.error, outcome.canceled = path, error, canceled

    def prepare():
        outcome.prepared += 1
        if during is not None:
            during(worker)

    worker.finished.connect(finish)
    worker.preparing.connect(prepare)
    worker.run()
    return outcome


def tree(root):
    return {
        path.relative_to(root).as_posix(): path.read_bytes()
        for path in root.rglob("*")
        if path.is_file()
    }


def testTheListTellsTheVersion(web):
    web.publish("", "5.3.0-kb270101", NEW)

    assert latestRelease().version == "5.3.0-kb270101"


def testOneMirrorAloneIsNotTrusted(web):
    # 同一家的两个域名也只算一家。
    web.publish(MIRROR, "9.9.9", NEW)
    web.publish(SAME_OWNER, "9.9.9", NEW)
    assert latestRelease() is None

    web.publish(OTHER_MIRROR, "9.9.9", OLD)  # 版本号一样，内容不一样
    assert latestRelease() is None

    web.publish(OTHER_MIRROR, "9.9.9", NEW)
    assert latestRelease().version == "9.9.9"


def testGitHubItselfDecides(web):
    web.publish(MIRROR, "9.9.9", NEW)
    web.publish(OTHER_MIRROR, "9.9.9", NEW)
    web.publish("", "5.3.0", OLD)

    assert latestRelease().version == "5.3.0"


def testStaleMirrorsDoNotHideTheNewVersion(web):
    web.publish(MIRROR, "5.2.9", OLD)
    web.publish(OTHER_MIRROR, "5.2.9", OLD)
    web.publish(THIRD_MIRROR, "5.3.0", NEW)
    web.publish(FOURTH_MIRROR, "5.3.0", NEW)

    assert latestRelease().version == "5.3.0"


def testAVersionThatIsAPathIsRefused(web):
    text = sums({"DJCat-Pro-v5.3.0/../../x-Windows-x86_64.zip": b""}).encode()
    web.pages[f"{RELEASES}/latest/download/{LIST_NAME}"] = text

    assert latestRelease() is None


def testOnlyMirrorsAreEnough(web, install):
    web.publish(MIRROR, "5.3.0", NEW)
    web.publish(OTHER_MIRROR, "5.3.0", NEW)

    outcome = download(web, install)

    assert (outcome.error, outcome.canceled) == ("", False)
    assert tree(install / "Updata" / outcome.path) == NEW


def testOnlyTheUpdatePackageIsDownloadedAndTheTreeIsComplete(web, install):
    web.publish("", "5.3.0", NEW)

    outcome = download(web, install)

    assert tree(install / "Updata" / outcome.path) == NEW
    assert web.downloads() == {"Update-v5.3.0-Windows-x86_64.pack"}
    assert outcome.prepared == 1
    # 正在用着的程序目录一点没动，下载的包也没留下。
    assert OLD.items() <= tree(install).items()
    assert not list((install / "Updata").glob("*.zip"))


def testTheProgramItselfIsNeverHardLinked(web, install):
    web.publish("", "5.3.0", OLD)

    staged = install / "Updata" / download(web, install).path

    assert staged.joinpath("qt6core.dll").samefile(install / "qt6core.dll")
    assert not staged.joinpath("djcat.exe").samefile(install / "djcat.exe")


def testFilesAreCopiedWhereHardLinksDoNotWork(web, install, monkeypatch):
    def refuse(*_):
        raise OSError("这个盘不支持硬链接")

    monkeypatch.setattr(incremental_update.os, "link", refuse)
    web.publish("", "5.3.0", NEW)

    assert tree(install / "Updata" / download(web, install).path) == NEW


def testAnAlteredFileFromAMirrorIsReplacedByTheNextSource(web, install, monkeypatch):
    web.publish(MIRROR, "5.3.0", NEW)
    web.publish("", "5.3.0", NEW)
    update = f"{RELEASES}/download/v5.3.0/Update-v5.3.0-Windows-x86_64.pack"
    web.pages[MIRROR + update] = packed(NEW | {"djcat.exe": b"MZ evil"})
    release = latestRelease()
    # 让被改过的那个镜像最先答复。
    askAll = incremental_update._askAll
    monkeypatch.setattr(
        incremental_update, "SOURCES", (MIRROR, ""),
    )

    def inOrder(ask):
        answers = askAll(ask)
        ordered = sorted((answers.get() for _ in range(2)), key=lambda a: a[0] == "")
        for answer in ordered:
            answers.put(answer)
        return answers

    monkeypatch.setattr(incremental_update, "_askAll", inOrder)
    monkeypatch.setattr(incremental_update, "latestRelease", lambda: release)

    outcome = download(web, install)

    assert MIRROR + update in web.asked
    assert update in web.asked
    assert tree(install / "Updata" / outcome.path) == NEW


def testTheFullPackageIsUsedWhenTheUpdatePackageLacksAChangedFile(web, install):
    files = NEW | {"qt6core.dll": b"MZ newer qt"}
    web.publish("", "5.3.0", files)

    outcome = download(web, install)

    assert tree(install / "Updata" / outcome.path) == files
    assert web.downloads() == {
        "Update-v5.3.0-Windows-x86_64.pack",
        "DJCat-Pro-v5.3.0-Windows-x86_64.zip",
    }


def testADamagedInstallIsRepairedFromTheFullPackage(web, install):
    (install / "qt6core.dll").write_bytes(b"broken")
    (install / "PySide6" / "QtCore.pyd").unlink()
    web.publish("", "5.3.0", NEW)

    assert tree(install / "Updata" / download(web, install).path) == NEW


def failReleaseDownloads(web):
    """清单还问得到，包都下不了。"""
    for url in [url for url in web.pages if url.endswith((".zip", ".pack"))]:
        del web.pages[url]


def testTheOldRouteTakesOverWhenTheReleaseCannotBeDownloaded(web, install):
    web.publish("", "5.3.0", NEW)
    failReleaseDownloads(web)
    web.pages[UPDATE_API] = b'{"latest_version": "5.3.0"}'
    web.pages[DOWNLOAD_URL] = packed(NEW)

    outcome = download(web, install)

    assert outcome.error == ""
    assert outcome.path == str(install / "Updata" / "DJCat-Pro.zip")
    assert (install / "Updata" / "DJCat-Pro.zip").read_bytes() == packed(NEW)
    assert [p.name for p in (install / "Updata").iterdir()] == ["DJCat-Pro.zip"]


def testTheOldRouteDoesNotReinstallAnOlderVersion(web, install):
    web.publish("", "5.3.0", NEW)
    failReleaseDownloads(web)
    web.pages[UPDATE_API] = b'{"latest_version": "5.2.9"}'
    web.pages[DOWNLOAD_URL] = packed(OLD)

    outcome = download(web, install)

    assert outcome.path == ""
    assert "还没有这个版本" in outcome.error
    assert DOWNLOAD_URL not in web.asked


def testCancelingWhilePreparingLeavesNothingBehind(web, install):
    web.publish("", "5.3.0", NEW)

    outcome = download(web, install, during=lambda worker: worker.cancel())

    assert (outcome.path, outcome.error, outcome.canceled) == ("", "", True)
    assert list((install / "Updata").iterdir()) == []
    assert DOWNLOAD_URL not in web.asked


@pytest.mark.parametrize(
    "name",
    [
        "/etc/passwd",
        "../djcat.exe",
        "app/../../x",
        "C:/Windows/x",
        "app\\x",
        "DJCatPro/UserConfig.json",
        "updata/x",
    ],
)
def testPathsOutsideTheProgramDirectoryAreRefused(name):
    with pytest.raises(ValueError, match="路径不对"):
        readFileList(sums(NEW | {name: b""}))


def testAFileListWithoutTheProgramIsRefused():
    with pytest.raises(ValueError, match="主程序"):
        readFileList(sums({"updater.exe": b""}))


def check(web):
    results = []
    worker = UpdateWorker()
    worker.finished.connect(lambda *args: results.append(args))
    worker.run()
    ((release,), error) = results[0]
    return release, error


def testCheckingUsesTheReleaseListAndTheNotesOfTheServer(web):
    web.publish("", "5.3.0", NEW)
    web.pages[UPDATE_API] = b'{"latest_version": "5.3.0", "update_note": "notes"}'

    data, error = check(web)

    assert (data["latest_version"], data["update_note"], error) == ("5.3.0", "notes", "")
    assert data["release"].version == "5.3.0"


def testNotesOfAnOlderVersionAreNotShown(web):
    web.publish("", "5.3.0", NEW)
    web.pages[UPDATE_API] = b'{"latest_version": "5.2.9", "update_note": "old"}'

    assert check(web)[0]["update_note"] == ""


def testCheckingWorksWithoutTheServer(web, monkeypatch):
    monkeypatch.setattr(UpdateWorker, "NOTE_TIMEOUT", 0.1)
    web.publish(MIRROR, "5.3.0", NEW)
    web.publish(OTHER_MIRROR, "5.3.0", NEW)

    data, error = check(web)

    assert (data["latest_version"], data["update_note"], error) == ("5.3.0", "", "")


def testCheckingFallsBackToTheServer(web):
    web.pages[UPDATE_API] = b'{"latest_version": "5.3.0", "update_note": "notes"}'

    data, error = check(web)

    assert (data, error) == ({"latest_version": "5.3.0", "update_note": "notes"}, "")


def testStartupCleanupSkipsWhatItCannotDelete(tmp_path, monkeypatch):
    """没装的那一版里有正在用着的 DLL 的硬链接，删不掉；别的照删，尤其是几十 MB 的主程序。"""
    staged = tmp_path / "staging-1"
    staged.mkdir()
    for name in ("a.dll", "djcat.exe", "z.dll"):
        (staged / name).write_bytes(b"MZ")
    unlink = update_download.shutil.os.unlink

    def refuse(path, *args, **options):
        if str(path).endswith(".dll"):
            raise PermissionError(13, "正在使用", str(path))
        unlink(path, *args, **options)

    monkeypatch.setattr(update_download.shutil.os, "unlink", refuse)

    failed = update_download.clearUpdateDirectory(tmp_path)

    assert sorted(path.name for path in staged.iterdir()) == ["a.dll", "z.dll"]
    assert staged / "a.dll" in failed
