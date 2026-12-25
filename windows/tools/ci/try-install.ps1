# 真的装上发布过的 Pro 5，用它自己的更新器、再用这次的安装包换成 Pro 6，从 Windows 的卸载入口卸掉，最后换回 Pro 5。
# 顺便比两边打开要多久、占多少内存。截图和日志放进产物。
# 只给 CI 用：会装上、关掉、删掉这台电脑上的电教猫。
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Installer, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw '只在 CI 上跑：它会卸掉这台电脑上的电教猫。' }
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`n127.0.0.1 api.djcatpro.top" # 别到线上的服务器去报到，那里会多出一台电脑
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace Native -Name Window -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);'
$automation = [System.Windows.Automation.AutomationElement]

$Package = (Resolve-Path $Package).Path
$Installer = (Resolve-Path $Installer).Path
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

function Install([string]$what, [string]$file = $script:setup, [string[]]$options = '/TASKS=desktopicon') {
    $process = Start-Process $file -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$env:RUNNER_TEMP\setup.log`"") + $options) -PassThru -Wait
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

# 按编号点：“取消”是系统给的，写什么字跟着 Windows 的语言。
function Press($dialog, [int]$id) { [Native.Window]::PostMessageW($dialog.Current.NativeWindowHandle, 0x466, $id, 0) | Out-Null } # TDM_CLICK_BUTTON

function Get-App([string]$folder) { Get-Process djcat -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $folder 'djcat.exe') }
function Get-Shortcuts { ($programs, $desktop | ForEach-Object { Get-ChildItem $_ -Filter '电教猫*.lnk' } | ForEach-Object Name) -join '、' }

# 主窗口里看得到这几个字。
function Test-Shown($process, [string]$text) {
    $window = $automation::FromHandle($process.MainWindowHandle)
    [bool]$window.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $automation::NameProperty, $text))
}

# 设置里的卡片和任务一样不少。
function Check-Settings([string]$what) {
    $is = Get-Content "$data\UserConfig.json" -Raw | ConvertFrom-Json
    $found = $is.Personalization.WindowTitle, $is.HomePage.CustomCards.title, $is.HomePage.CustomCards.actions.seconds, $is.Schedule.Tasks.content, $is.Schedule.HomeCardTasks.targetTitle, $is.Schedule.ShutdownTasks.time, $is.Time.Offset, $is.HomePage.PinnedApplicationCards.title -join '，'
    Check $what ($found -eq '三年二班，放学清单，7，该休息眼睛了，考试倒计时，21:30:00，-12.5，画板') $found
}

function Stop-App([string]$folder) {
    Get-App $folder | Stop-Process -Force
    Wait-Until '关掉了' { -not (Get-App $folder) } | Out-Null
}

# 打开主窗口要多久：从启动到窗口里那一块不再变。先开过一次再量，两边都不算第一次读盘。
function Measure-Start([string]$folder) {
    $part = New-Object System.Drawing.Rectangle 200, 200, 600, 340 # 不能碰到任务栏，那里的时钟会走
    $frame = New-Object System.Drawing.Bitmap $part.Width, $part.Height
    $painter = [System.Drawing.Graphics]::FromImage($frame)
    $last, $changed, $before, $moments = '', 0, $null, @()
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Process "$folder\djcat.exe"
    while ($clock.ElapsedMilliseconds -lt [math]::Max(8000, $changed + 3000) -and $clock.ElapsedMilliseconds -lt 30000) {
        $at = $clock.ElapsedMilliseconds
        $painter.CopyFromScreen($part.Location, [System.Drawing.Point]::Empty, $part.Size)
        $stream = New-Object IO.MemoryStream
        $frame.Save($stream, [System.Drawing.Imaging.ImageFormat]::Bmp)
        $now = [Convert]::ToHexString([Security.Cryptography.MD5]::HashData($stream.ToArray()))
        if ($last -and $now -ne $last) {
            $changed = $at
            $moments += $at
            if ($at -gt 2000 -and $moments.Count -le 40) { # 早该停了还在变：前后各存一张，看看变的是什么
                [IO.File]::WriteAllBytes((Join-Path $Shots "late-$(Split-Path $folder -Leaf)-$at-1.bmp"), $before)
                [IO.File]::WriteAllBytes((Join-Path $Shots "late-$(Split-Path $folder -Leaf)-$at-2.bmp"), $stream.ToArray())
            }
        }
        $last, $before = $now, $stream.ToArray()
        Start-Sleep -Milliseconds 20
    }
    if ($changed -gt 2000) { Write-Host "画面变化的时刻：$($moments -join '、')" }
    $changed
}

function Get-Memory([string]$folder) {
    $process = Get-App $folder
    '工作集 {0:N0} MB，专用 {1:N0} MB' -f ($process.WorkingSet64 / 1MB), ($process.PrivateMemorySize64 / 1MB)
}

function Measure-App([string]$name, [string]$folder) {
    Stop-App $folder
    $times = foreach ($i in 1..3) { Measure-Start $folder; if ($i -lt 3) { Stop-App $folder } }
    Write-Host "$name 打开主窗口：$($times -join '、') 毫秒；开着 $(Get-Memory $folder)"
    Stop-App $folder
    Start-Process "$folder\djcat.exe" -ArgumentList '--silence'
    Start-Sleep -Seconds 75 # 两边都在静默启动一分钟后收一次内存
    Write-Host "$name 只在托盘：$(Get-Memory $folder)"
    Stop-App $folder
}

# 1. 装上 Pro 5，写好设置，开着它。
Invoke-WebRequest "https://github.com/bilixuesheng/DJCat-Pro-5/releases/download/v$version/DJCat-Pro-v$version-Windows-x86_64-Setup.exe" -OutFile $setup
$folder = Install '装上 Pro 5'
Write-Host "装在 $folder"
Check '安装包放了自己的卸载程序' (Test-Path "$folder\unins000.exe")
New-Item -ItemType Directory -Force $data | Out-Null
# 任务都停用：到了点真的会关机。
@'
{
    "Personalization": {"WindowTitle": "三年二班"},
    "HomePage": {"CustomCards": [{"id": "list", "title": "放学清单", "description": "", "icon": {"type": "fluent", "name": "SAVE"}, "actions": [{"id": "1", "type": "delay", "seconds": 7}]}],
        "PinnedApplicationCards": [{"app_id": 1, "preset_id": 0, "title": "画板", "description": "", "action": {"type": "program", "target": "画板.exe", "arguments": {"args": ["-n", "60", "127.0.0.1"]}}, "install_dir": "board", "icon_url": "", "icon_path": ""}]},
    "Time": {"OffsetEnabled": true, "Offset": -12.5},
    "Schedule": {
        "Tasks": [{"id": "a", "name": "课间", "time": "10:05:00", "weeks": [0, 1, 2], "type": "系统TTS", "content": "该休息眼睛了", "repeat": 2, "volume": 80, "enabled": false}],
        "HomeCardTasks": [{"id": "b", "name": "月考", "time": "08:00:00", "weeks": [3], "trigger": "time", "mode": "existing", "operation": "open", "targetKey": "考试倒计时", "targetTitle": "考试倒计时", "actions": [], "enabled": false}],
        "ShutdownTasks": [{"id": "c", "name": "晚自习", "time": "21:30:00", "weeks": [0, 1, 2, 3, 4], "enabled": false}]
    }
}
'@ | Set-Content "$data\UserConfig.json" -Encoding utf8NoBOM
# 应用市场里装过的一个应用，也固定在主页上。
New-Item -ItemType Directory "$data\Program\board" | Out-Null
Copy-Item "$env:windir\System32\PING.EXE" "$data\Program\board\画板.exe"
@'
{"id": 1, "name": "画板", "developer": "", "description": "", "version": "1.0", "install_dir": "board", "icon_url": "", "announcement": "", "manifest_revision": 1, "open_action": {"type": "program", "target": "画板.exe", "arguments": {"args": ["-n", "60", "127.0.0.1"]}}, "presets": [], "installed_architecture": "x86_64"}
'@ | Set-Content "$data\Program\board\.djcat-app.json" -Encoding utf8NoBOM
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
Set-ItemProperty $run DJCatPro5 "`"$folder\djcat.exe`" --silence"
Start-Process "$folder\djcat.exe"
$old = Wait-Until 'Pro 5 打开' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90
Start-Sleep -Seconds 3
Save-Screen 'pro5'
Check-Settings 'Pro 5 认得这些设置'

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
Check '主页上有老师自己的卡片' (Test-Shown $new '放学清单')
$card = $automation::FromHandle($new.MainWindowHandle).FindFirst('Descendants', (New-Object System.Windows.Automation.AndCondition (New-Object System.Windows.Automation.PropertyCondition $automation::NameProperty, '画板'), (New-Object System.Windows.Automation.PropertyCondition $automation::IsInvokePatternAvailableProperty, $true)))
Check '主页上有固定的应用' ([bool]$card)
$card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Wait-Until '装过的应用打得开' { Get-Process '画板' -ErrorAction SilentlyContinue | Where-Object Path -eq "$data\Program\board\画板.exe" } | Stop-Process -Force
Check-Settings '卡片、任务和偏移都在'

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

# 6. 用 Pro 6 的安装包装在开着的 Pro 5 上面：原来的位置，Pro 5 的文件一个不剩，设置还在。
$folder = Install '又装上 Pro 5'
Start-Process "$folder\djcat.exe"
Wait-Until 'Pro 5 又打开' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90 | Out-Null
Measure-App 'Pro 5' $folder
Start-Process "$folder\djcat.exe"
Wait-Until 'Pro 5 再打开' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90 | Out-Null
Check '装在原来的位置' ((Install '装上 Pro 6' $Installer @()) -eq $folder)
$different = Compare-Object (Get-ChildItem $Package -Recurse -File -Name) (Get-ChildItem $folder -Recurse -File -Name)
Check '只有 Pro 6 的文件' (-not $different) (($different | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '、')
Check 'Windows 里显示的是这一版' ((Get-ItemProperty $entry).DisplayName -eq "电教猫 Pro $expected")
Start-Process "$folder\djcat.exe"
Wait-Until 'Pro 6 打开，设置还在' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } | Out-Null
Wait-Until '快捷方式换了名字' { (Get-Shortcuts) -eq '电教猫 Pro.lnk、电教猫 Pro.lnk' } | Out-Null
Measure-App 'Pro 6' $folder
Start-Process "$folder\djcat.exe"
Wait-Until 'Pro 6 再打开' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } | Out-Null
Check '盖着开着的自己再装一次' ((Install '再装 Pro 6' $Installer @()) -eq $folder -and -not (Get-App $folder))
Start-Entry QuietUninstallString
Wait-Until 'Pro 6 卸掉了' { -not (Test-Path $entry) -and -not (Test-Path $folder) -and -not (Get-Shortcuts) } | Out-Null

# 7. 选了一个已经有东西的文件夹：装在里面单独的一个里，卸载不碰别的东西。
$shared = "$env:RUNNER_TEMP\老师的 文件夹"
New-Item -ItemType Directory $shared | Out-Null
Set-Content "$shared\教案.txt" '教案'
Check '单独建了一个文件夹' ((Install '装进有东西的文件夹' $Installer "/DIR=`"$shared`"") -eq "$shared\DJCat Pro")
Check '没勾就没有桌面快捷方式' ((Get-Shortcuts) -eq '电教猫 Pro.lnk')
Start-Entry QuietUninstallString
Wait-Until '别的东西还在' { ((Get-ChildItem $shared -Name) -join '、') -eq '教案.txt' } | Out-Null

# 8. 换回 Pro 5：Pro 6 存过的设置它照样能用。
$folder = Install '换回 Pro 5'
Start-Process "$folder\djcat.exe"
Wait-Until 'Pro 5 打开，设置还在' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90 | Out-Null
Start-Sleep -Seconds 3
Save-Screen 'back'
Check-Settings '换回 Pro 5，卡片、任务和偏移都在'
Save-Logs
Write-Host '全部通过'
