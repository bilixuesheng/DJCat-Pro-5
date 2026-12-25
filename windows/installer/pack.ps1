# 把编译好的电教猫打成发布用的几个文件：完整的压缩包、安装包和增量包。要有 7z、python 和 Inno Setup 6。
param([Parameter(Mandatory)][string]$Program, [Parameter(Mandatory)][string]$Output, [string]$Previous)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$version = (Get-Content "$PSScriptRoot/../VERSION" -Raw).Trim()
if ($version -notmatch '^(\d+\.\d+\.\d+)(?:-(pre|rc)\.(\d+))?$') { throw "版本号读不懂：$version" }
$number = "$($Matches[1]).$([int]$Matches[3] + ($Matches[2] -eq 'rc' ? 1000 : 0))"
$Program = (Resolve-Path $Program).Path
$Output = (New-Item -ItemType Directory -Force $Output).FullName
$name = "DJCat-Pro-v$version-Windows-x86_64"

# 只用 Deflate：.NET 解不开 LZMA。
7z a -tzip -mx=9 -bso0 "$Output\$name.zip" "$Program\*"

$language = New-TemporaryFile
Invoke-WebRequest 'https://raw.githubusercontent.com/jrsoftware/issrc/6ef32198ef1f7b7b375cd4b6b90896c2a58eb4c2/Files/Languages/ChineseSimplified.isl' -OutFile $language
if ((Get-FileHash $language).Hash -ne 'e0b0b350e2245f3c5e65586dfe43d574f6e7f06f2261149aba284954b3fc9a8d') { throw '下载的中文翻译和核对过的不一样' }
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /Qp "/DVersion=$version" "/DNumericVersion=$number" "/DSource=$Program" "/DOutput=$Output" "/DLanguage=$language" "$PSScriptRoot\DJCat-Pro.iss"
"$((Get-FileHash "$Output\$name-Setup.exe").Hash.ToLowerInvariant())  $name-Setup.exe" | Set-Content "$Output\$name-Setup.exe.sha256"

# 放在最后：它往程序目录里写一个 files.txt，那是增量包才有的。
$list = New-TemporaryFile
python "$PSScriptRoot/../../scripts/release/update_files.py" $Program @($Previous | Where-Object { $_ }) | Set-Content $list
Push-Location $Program
7z a -tzip -mx=9 -bso0 -scsUTF-8 "$Output\Update-v$version-Windows-x86_64.pack" "@$list"
Pop-Location
Get-ChildItem $Output | ForEach-Object { '{0,8:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name }
