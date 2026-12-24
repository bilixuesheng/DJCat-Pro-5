"""Windows「设置 › 应用」里电教猫那一条卸载入口。

入口由安装包写下，卸载程序 ``unins000.exe`` 也只有安装包会放进程序目录。Client Update 是整目录
换名，更新一次它就没了，入口却还指着它，点卸载只会提示找不到文件，显示的版本也停在当初安装的
那一版。所以每次启动核对一次：卸载程序不在了就改指 ``updater.exe --uninstall``，它每个版本都带着。
"""

import sys
from pathlib import Path

ENTRY_KEY = (
    r"Software\Microsoft\Windows\CurrentVersion\Uninstall"
    r"\{F8AFEC7D-367E-4C7E-8079-C7D721ACF4B3}_is1"
)
INSTALLER_UNINSTALLER = "unins000.exe"


def repairUninstallEntry(
    appDir: Path, name: str, version: str, entryKey: str = ENTRY_KEY
) -> bool:
    """让卸载入口与 ``appDir`` 里的这一版一致；返回有没有改动。

    没有入口（免安装压缩包）或入口说的是别的目录时什么都不做。
    """
    if sys.platform != "win32":
        return False
    import winreg

    def read(value):
        try:
            return str(winreg.QueryValueEx(key, value)[0])
        except FileNotFoundError:
            return ""

    try:
        key = winreg.OpenKey(
            winreg.HKEY_CURRENT_USER, entryKey, 0, winreg.KEY_READ | winreg.KEY_WRITE
        )
    except FileNotFoundError:
        return False
    with key:
        location = read("InstallLocation")
        if not location or Path(location) != appDir:
            return False
        wanted = {"DisplayName": f"{name} {version}", "DisplayVersion": version}
        if not (appDir / INSTALLER_UNINSTALLER).is_file():
            command = f'"{appDir / "updater.exe"}" --uninstall'
            wanted["UninstallString"] = command
            wanted["QuietUninstallString"] = f"{command} --quiet"
        changed = {
            value: text for value, text in wanted.items() if read(value) != text
        }
        for value, text in changed.items():
            winreg.SetValueEx(key, value, 0, winreg.REG_SZ, text)
    return bool(changed)
