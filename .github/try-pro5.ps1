# 临时：装上已发布的 Pro 5，用它自己的更新器换成要发的 5.2.10，再试更新做不下去和卸载。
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
$version = '5.2.9-kb261224'
$new = '5.2.10'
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

# 按编号点：“取消”是系统给的，写什么字跟着 Windows 的语言。
function Press($dialog, [int]$id) { [Native.Window]::PostMessageW($dialog.Current.NativeWindowHandle, 0x466, $id, 0) | Out-Null } # TDM_CLICK_BUTTON

function Get-App([string]$folder) { Get-Process djcat -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $folder 'djcat.exe') }
function Get-Shortcuts { ($programs, $desktop | ForEach-Object { Get-ChildItem $_ -Filter '电教猫*.lnk' } | ForEach-Object Name) -join '、' }

$links = '电教猫 Pro 5.lnk、电教猫 Pro 5.lnk'
function Update-App($app, [string]$staged) {
    Start-Process "$folder\updater.exe" -ArgumentList $app.Id, "`"$folder`"", "`"$folder\djcat.exe`"", "`"$staged`""
    Stop-Process -Id $app.Id -Force
    Wait-Until '重新打开' { Get-App $folder | Where-Object { $_.Id -ne $app.Id -and $_.MainWindowTitle -eq '三年二班' } } 120
}

# 1. 装上 kb261224，写好设置，开着它。
Invoke-WebRequest "https://github.com/bilixuesheng/DJCat-Pro-5/releases/download/v$version/DJCat-Pro-v$version-Windows-x86_64-Setup.exe" -OutFile $setup
$folder = Install '装上 kb261224'
Check '安装包放了自己的卸载程序' (Test-Path "$folder\unins000.exe")
Check '快捷方式' ((Get-Shortcuts) -eq $links) (Get-Shortcuts)
New-Item -ItemType Directory -Force $data | Out-Null
'{"Personalization": {"WindowTitle": "三年二班"}}' | Set-Content "$data\UserConfig.json" -Encoding utf8NoBOM
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
Set-ItemProperty $run DJCatPro5 "`"$folder\djcat.exe`" --silence"
Start-Process "$folder\djcat.exe"
$app = Wait-Until 'kb261224 打开' { Get-App $folder | Where-Object MainWindowTitle -eq '三年二班' } 90
Start-Sleep -Seconds 3

# 2. 用旧更新器换成 5.2.10，卸载入口应当改好。
$staged = "$folder\Updata\staging"
New-Item -ItemType Directory -Force $staged | Out-Null
Copy-Item "$Package\*" $staged -Recurse
$app = Update-App $app $staged
Check '安装包的卸载程序跟着没了' (-not (Test-Path "$folder\unins000.exe"))
Wait-Until '卸载入口改好了' { (Get-ItemProperty $entry).UninstallString -eq "`"$folder\updater.exe`" --uninstall" } | Out-Null
$is = Get-ItemProperty $entry
Check 'Windows 里显示的是这一版' ($is.DisplayName -eq "电教猫 Pro 5 $new" -and $is.DisplayVersion -eq $new) "$($is.DisplayName)，$($is.DisplayVersion)"
Start-Sleep -Seconds 5
Save-Screen 'updated'

# 3. 更新包是坏的，新更新器做不下去：原来的版本要重新打开，并说明原因。
$broken = "$folder\Updata\broken"
New-Item -ItemType Directory -Force $broken | Out-Null
Set-Content "$broken\only.txt" 'x'
$app = Update-App $app $broken
Start-Sleep -Seconds 5
Save-Screen 'gave-up'
Check '更新器说它放弃了' ((Get-Content "$env:TEMP\djcat_updater\updater.log", "$folder\updater.log" -Encoding utf8 -ErrorAction SilentlyContinue) -match 'gave up')
Check '电教猫读走了原因' (-not (Test-Path "$folder\update-failed.txt"))
Check '还是 5.2.10' ((Get-ItemProperty $entry).DisplayVersion -eq $new)

# 4. 从 Windows 里卸载：先取消，再真的卸掉。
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
Save-Screen 'uninstall-done'
Check '程序关了，文件夹没了' (-not (Get-App $folder) -and -not (Test-Path $folder)) ((Get-ChildItem $folder -Recurse -Name -ErrorAction SilentlyContinue) -join '、')
Check 'Windows 里没有这一条了' (-not (Test-Path $entry))
Check '快捷方式和开机启动没了' (-not (Get-Shortcuts) -and -not (Get-ItemProperty $run).DJCatPro5) (Get-Shortcuts)
Check '设置留着' (Test-Path "$data\UserConfig.json")
Save-Logs
Write-Host '全部通过'
