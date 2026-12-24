# 真的装上发布过的 Pro 5，用它自己的更新器换成这次编译的 Pro 6，再从 Windows 的卸载入口卸掉。截图和日志放进产物。
# 只给 CI 用：会装上、关掉、删掉这台电脑上的电教猫。
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw '只在 CI 上跑：它会卸掉这台电脑上的电教猫。' }
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`n127.0.0.1 api.djcatpro.top" # 别到线上的服务器去报到，那里会多出一台电脑
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace Native -Name Window -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);'
$automation = [System.Windows.Automation.AutomationElement]

$Package = (Resolve-Path $Package).Path
$Shots = (New-Item -ItemType Directory -Force $Shots).FullName
$version = '5.2.9-kb261202' # 已经发出去的一版：它的更新器还不会卸载，和用户手里的一样
$setup = Join-Path $env:RUNNER_TEMP 'Setup.exe'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{F8AFEC7D-367E-4C7E-8079-C7D721ACF4B3}_is1'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$data = Join-Path $env:LOCALAPPDATA 'DJCatPro'
$programs, $desktop = [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('DesktopDirectory')
trap { Save-Screen 'failed'; Save-Logs; break }

function Save-Screen([string]$name) {
    $shot = New-Object System.Drawing.Bitmap 1920, 1080
    [System.Drawing.Graphics]::FromImage($shot).CopyFromScreen(0, 0, 0, 0, $shot.Size)
    $shot.Save((Join-Path $Shots "install-$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
}

function Save-Logs {
    foreach ($log in (Join-Path $env:TEMP 'djcat_updater\updater.log'), (Join-Path $env:RUNNER_TEMP 'setup.log')) { if (Test-Path $log) { Copy-Item $log $Shots -Force } }
    if (Test-Path "$data\Log") { Copy-Item "$data\Log" $Shots -Recurse -Force }
}

function Wait-Until([string]$what, [scriptblock]$done, [int]$seconds = 60) {
    for ($until = (Get-Date).AddSeconds($seconds); (Get-Date) -lt $until; Start-Sleep -Milliseconds 200) {
        $found = & $done
        if ($found) { return $found }
    }
    throw "等了 $seconds 秒没等到：$what"
}

function Check([string]$what, $ok, [string]$detail = '') {
    if (-not $ok) { throw "$what：不对。$detail" }
    Write-Host "$what：对"
}

function Install([string]$what) {
    $process = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=desktopicon', "/LOG=`"$env:RUNNER_TEMP\setup.log`"" -PassThru -Wait
    Check $what ($process.ExitCode -eq 0) "退出码 $($process.ExitCode)"
    (Get-ItemProperty $entry).InstallLocation.TrimEnd('\')
}

# 像 Windows 那样运行入口里的那一行。
function Start-Entry([string]$value) {
    $command = (Get-ItemProperty $entry).$value
    if ($command -notmatch '^"([^"]+)"\s*(.*)$') { throw "$value 读不懂：$command" }
    $process = @{ FilePath = $Matches[1]; WorkingDirectory = $env:SystemRoot }
    if ($Matches[2]) { $process.ArgumentList = $Matches[2] }
    Start-Process @process
}

function Get-Dialog([string]$text) {
    foreach ($window in $automation::RootElement.FindAll('Children', (New-Object System.Windows.Automation.PropertyCondition $automation::NameProperty, '电教猫'))) {
        if ($window.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $automation::NameProperty, $text))) { return $window }
    }
}

# 按编号找：“取消”是系统给的，写什么字跟着 Windows 的语言。
function Press($dialog, [int]$id) {
    $button = $dialog.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $automation::AutomationIdProperty, "CommandButton_$id"))
    if (-not $button) { throw "没有 $id 号按钮" }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Get-App([string]$folder) { Get-Process djcat -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $folder 'djcat.exe') }
function Get-Shortcuts { ($programs, $desktop | ForEach-Object { Get-ChildItem $_ -Filter '电教猫*.lnk' } | ForEach-Object Name) -join '、' }

# 1. 装上 Pro 5，写好设置，开着它。
Invoke-WebRequest "https://github.com/bilixuesheng/DJCat-Pro-5/releases/download/v$version/DJCat-Pro-v$version-Windows-x86_64-Setup.exe" -OutFile $setup
$folder = Install '装上 Pro 5'
Write-Host "装在 $folder"
Check '安装包放了自己的卸载程序' (Test-Path "$folder\unins000.exe")
New-Item -ItemType Directory -Force $data | Out-Null
'{"Personalization": {"WindowTitle": "三年二班"}}' | Set-Content "$data\UserConfig.json" -Encoding utf8NoBOM
Set-ItemProperty $run DJCatPro5 "`"$folder\djcat.exe`" --silence"
Start-Process "$folder\djcat.exe"
$old = Wait-Until 'Pro 5 打开' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90
Start-Sleep -Seconds 3
Save-Screen 'pro5'

# 2. 像 Pro 5 点「立即更新」那样换成 Pro 6。
$staged = "$folder\Updata\staging"
New-Item -ItemType Directory -Force $staged | Out-Null
Copy-Item "$Package\*" $staged -Recurse
$took = [Diagnostics.Stopwatch]::StartNew()
Start-Process "$folder\updater.exe" -ArgumentList $old.Id, "`"$folder`"", "`"$folder\djcat.exe`"", "`"$staged`""
Stop-Process -Id $old.Id -Force
$new = Wait-Until 'Pro 6 打开，设置还在' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90
Write-Host "换成 Pro 6 用了 $([math]::Round($took.Elapsed.TotalSeconds, 1)) 秒"
Check '打开的是 Pro 6' ((Test-Path "$folder\DJCat.Core.dll") -and -not (Test-Path "$folder\python3*.dll"))
Check '安装包的卸载程序跟着没了' (-not (Test-Path "$folder\unins000.exe"))
Wait-Until '卸载入口改好了' { (Get-ItemProperty $entry).UninstallString -eq "`"$folder\updater.exe`" --uninstall" } | Out-Null
$is = Get-ItemProperty $entry
$expected = (Get-Content "$PSScriptRoot\..\..\VERSION" -Raw).Trim()
Check 'Windows 里显示的是这一版' ($is.DisplayName -eq "电教猫 Pro $expected" -and $is.DisplayVersion -eq $expected) "$($is.DisplayName)，$($is.DisplayVersion)"
Wait-Until '快捷方式换了名字' { (Get-Shortcuts) -eq '电教猫 Pro.lnk、电教猫 Pro.lnk' } | Out-Null
Start-Sleep -Seconds 3
Save-Screen 'updated'

# 3. 免安装的那份自己卸载：只留下它的数据，不碰装着的这份。
$carried = "$env:RUNNER_TEMP\便携 电教猫"
Copy-Item $Package $carried -Recurse
New-Item -ItemType Directory "$carried\DJCatPro" | Out-Null
Set-Content "$carried\DJCatPro\UserConfig.json" '{}'
Start-Process "$carried\updater.exe" -ArgumentList '--uninstall', '--quiet'
Wait-Until '免安装的那份只剩数据' { ((Get-ChildItem $carried -Name) -join '、') -eq 'DJCatPro' } | Out-Null
Check '数据还在' (Test-Path "$carried\DJCatPro\UserConfig.json")
Check '装着的那份没动' ((Test-Path $entry) -and (Get-App $folder) -and (Get-Shortcuts) -eq '电教猫 Pro.lnk、电教猫 Pro.lnk' -and (Get-ItemProperty $run).DJCatPro5)

# 4. 从 Windows 里卸载：先取消，再真的卸掉。电教猫一直开着。
Start-Entry UninstallString
$dialog = Wait-Until '问一句' { Get-Dialog '卸载电教猫？' }
Start-Sleep -Milliseconds 700
Save-Screen 'uninstall-ask'
Press $dialog 2 # 取消
Start-Sleep -Seconds 2
Check '取消了什么都没动' ((Get-App $folder) -and (Test-Path $entry) -and -not (Get-Dialog '卸载电教猫？'))
Start-Entry UninstallString
Press (Wait-Until '再问一句' { Get-Dialog '卸载电教猫？' }) 6 # 卸载
Wait-Until '说卸载好了' { Get-Dialog '电教猫已卸载' } | Out-Null
Start-Sleep -Milliseconds 700
Save-Screen 'uninstall-done'
Check '程序关了，文件夹没了' (-not (Get-App $folder) -and -not (Test-Path $folder)) ((Get-ChildItem $folder -Recurse -Name -ErrorAction SilentlyContinue) -join '、')
Check 'Windows 里没有这一条了' (-not (Test-Path $entry))
Check '快捷方式和开机启动没了' (-not (Get-Shortcuts) -and -not (Get-ItemProperty $run).DJCatPro5) (Get-Shortcuts)
Check '设置留着' (Test-Path "$data\UserConfig.json")
Get-Dialog '电教猫已卸载' | ForEach-Object { [Native.Window]::PostMessageW($_.Current.NativeWindowHandle, 0x10, 0, 0) | Out-Null }

# 5. 已经更新过几次、卸载程序没了的 Pro 5：再装一次到原来的位置，就能从 Windows 里卸载。
$folder = Install '再装 Pro 5'
Remove-Item "$folder\unins000.*"
Check '装回原来的位置' ((Install '盖着再装一次') -eq $folder)
Check '卸载程序回来了' (Test-Path "$folder\unins000.exe")
Start-Entry QuietUninstallString
Wait-Until '卸掉了' { -not (Test-Path $entry) -and -not (Test-Path "$folder\djcat.exe") } 120 | Out-Null
Save-Logs
Write-Host '全部通过'
