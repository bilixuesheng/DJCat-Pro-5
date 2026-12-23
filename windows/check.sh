#!/bin/sh
# 在 Linux 上检查界面代码：WinUI 的 XAML 编译器只能在 Windows 上跑，这里用 tools/xamlstub.py 从 XAML 生成等价的 C# 声明，
# 核对控件、属性、事件和处理函数的名字。真正的 XAML 编译在 CI 的 Windows 上。
set -e
cd "$(dirname "$0")"
dotnet build src/DJCat.App -v q -nologo -p:Platform=x64 -p:WindowsAppSDKSelfContained=false -p:MicrosoftWindowsAppSDKPackageDir=none -p:EnableMsixTooling=false -p:EnablePriGenTooling=false -p:EnableCoreMrtTooling=false -p:WindowsAppSdkBootstrapInitialize=false -p:XamlCompilerExePath="$PWD/tools/xamlstub.py" "$@"
