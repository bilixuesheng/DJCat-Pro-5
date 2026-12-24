import sys
import tempfile
import uuid
from pathlib import Path
from unittest import TestCase, skipUnless

from app.platform.uninstall_entry import repairUninstallEntry


@skipUnless(sys.platform == "win32", "卸载入口在 Windows 注册表里")
class UninstallEntryTest(TestCase):
    def setUp(self):
        import winreg

        self.winreg = winreg
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.appDir = Path(directory.name) / "DJCat Pro"
        self.appDir.mkdir()
        # 用自己的键，不碰这台电脑上真正的入口。
        self.key = rf"Software\DJCatTest-{uuid.uuid4().hex}"
        self.addCleanup(self.deleteEntry)

    def deleteEntry(self):
        try:
            self.winreg.DeleteKey(self.winreg.HKEY_CURRENT_USER, self.key)
        except FileNotFoundError:
            pass

    def writeEntry(self, location):
        values = {
            "DisplayName": "电教猫 Pro 5 5.1.0",
            "DisplayVersion": "5.1.0",
            "InstallLocation": location,
            "UninstallString": rf'"{self.appDir}\unins000.exe"',
            "QuietUninstallString": rf'"{self.appDir}\unins000.exe" /SILENT',
            "Publisher": "XUESHENG",
        }
        with self.winreg.CreateKey(self.winreg.HKEY_CURRENT_USER, self.key) as key:
            for name, value in values.items():
                self.winreg.SetValueEx(key, name, 0, self.winreg.REG_SZ, value)
        return values

    def readEntry(self):
        with self.winreg.OpenKey(self.winreg.HKEY_CURRENT_USER, self.key) as key:
            count = self.winreg.QueryInfoKey(key)[1]
            return {
                name: value
                for name, value, _ in (
                    self.winreg.EnumValue(key, index) for index in range(count)
                )
            }

    def repair(self):
        return repairUninstallEntry(self.appDir, "电教猫 Pro 5", "5.3.0", self.key)

    def testUpdatedInstallUninstallsThroughTheUpdater(self):
        # 安装包写的位置末尾带反斜杠。
        values = self.writeEntry(f"{self.appDir}\\")

        self.assertTrue(self.repair())

        command = rf'"{self.appDir}\updater.exe" --uninstall'
        self.assertEqual(
            self.readEntry(),
            {
                **values,
                "DisplayName": "电教猫 Pro 5 5.3.0",
                "DisplayVersion": "5.3.0",
                "UninstallString": command,
                "QuietUninstallString": f"{command} --quiet",
            },
        )
        self.assertFalse(self.repair())

    def testInstallerUninstallerIsKeptWhileItExists(self):
        values = self.writeEntry(str(self.appDir))
        (self.appDir / "unins000.exe").touch()

        self.repair()

        self.assertEqual(self.readEntry()["UninstallString"], values["UninstallString"])

    def testEntryOfAnotherInstallIsLeftAlone(self):
        values = self.writeEntry(r"D:\另一处\DJCat Pro")

        self.assertFalse(self.repair())

        self.assertEqual(self.readEntry(), values)

    def testNothingIsCreatedForThePortableZip(self):
        self.assertFalse(self.repair())

        with self.assertRaises(FileNotFoundError):
            self.readEntry()
