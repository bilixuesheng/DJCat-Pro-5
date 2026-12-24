# 打开旧版本的电教猫，像人那样点「下载更新」和「立即更新」，看它是不是换成了刚发布的版本，并且只下载了增量包。
# 只给 CI 用：会改 hosts，结束时关掉电教猫。
#   -Mirrors：这台电脑连不上 GitHub，只剩镜像。
param(
    [Parameter(Mandatory)][string]$Packages,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Shots,
    [string]$Old = '0.0.1',
    [switch]$Mirrors
)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw '只在 CI 上跑：它会改这台电脑的 hosts。' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
$automation = [System.Windows.Automation.AutomationElement]
$Shots = (New-Item -ItemType Directory -Force $Shots).FullName
$folder = Join-Path $env:RUNNER_TEMP '电教猫'
$program = Join-Path $folder 'djcat.exe'
trap { Save-Screen 'failed'; Save-Logs; break }

function Save-Screen([string]$name) {
    $shot = New-Object System.Drawing.Bitmap 1920, 1080
    [System.Drawing.Graphics]::FromImage($shot).CopyFromScreen(0, 0, 0, 0, $shot.Size)
    $shot.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
}

function Save-Logs {
    Get-Item "$folder\DJCatPro\Log\*", "$folder\updater.log", "$env:TEMP\djcat_updater\updater.log" -ErrorAction SilentlyContinue |
        ForEach-Object { Copy-Item $_ (Join-Path $Shots "$($_.Directory.Name)-$($_.Name)") }
}

function Wait-Until([string]$what, [scriptblock]$done, [int]$seconds) {
    for ($until = (Get-Date).AddSeconds($seconds); (Get-Date) -lt $until; Start-Sleep -Milliseconds 300) {
        $found = & $done
        if ($found) { return $found }
    }
    throw "等了 $seconds 秒没等到：$what"
}

function Get-App { Get-Process djcat -ErrorAction SilentlyContinue | Where-Object Path -eq $program | Select-Object -First 1 }

# 电教猫的窗口里叫这个名字的东西。
function Find-InApp([string]$name) {
    $app = Get-App
    if (-not $app) { return }
    $windows = $automation::RootElement.FindAll('Children', (New-Object System.Windows.Automation.PropertyCondition $automation::ProcessIdProperty, $app.Id))
    foreach ($window in $windows) {
        $found = $window.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $automation::NameProperty, $name))
        if ($found) { return $found }
    }
}

function Press($button) { $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }

function Get-Files([string]$root) {
    Get-ChildItem $root -Recurse -File |
        ForEach-Object { "$((Get-FileHash $_.FullName).Hash)  $([IO.Path]::GetRelativePath($root, $_.FullName))" } |
        Where-Object { $_ -notmatch '  (DJCatPro\\|updater\.log$)' }
}

# 不到线上的服务器去报到，那里会多出一台电脑；也说明更新不靠它。
$blocked = @('api.djcatpro.top')
if ($Mirrors) { $blocked += 'github.com' }
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" ($blocked | ForEach-Object { "`r`n127.0.0.1 $_" })
Clear-DnsClientCache
if ($Mirrors) {
    $reached = try { [bool](Invoke-WebRequest 'https://github.com' -TimeoutSec 10) } catch { $false }
    if ($reached) { throw '还连得上 GitHub。' }
}

$fresh = Join-Path $env:RUNNER_TEMP 'fresh'
7z x (Join-Path $Packages "DJCat-Pro-v$Old-Windows-x86_64.zip") "-o$folder" -y | Out-Null
7z x (Join-Path $Packages "DJCat-Pro-v$Version-Windows-x86_64.zip") "-o$fresh" -y | Out-Null
New-Item -ItemType Directory "$folder\DJCatPro" | Out-Null
'{"Personalization": {"WindowTitle": "三年二班"}}' | Set-Content "$folder\DJCatPro\UserConfig.json" -Encoding utf8NoBOM

# 镜像可能还留着上一版的清单：没看到这一版就关掉重开，再查一次。
Wait-Until "提示有 v$Version" {
    Start-Process $program
    try {
        Wait-Until '提示' { Find-InApp "检测到新版本: v$Version" } 45
    } catch {
        Write-Host '还没有看到这一版，重新打开再查'
        Save-Screen 'waiting'
        Get-App | Stop-Process -Force
        Start-Sleep -Seconds 15
    }
} 480 | Out-Null
$before = (Get-App).Id
Save-Screen '1-offered'
$took = [Diagnostics.Stopwatch]::StartNew()
Press (Find-InApp '下载更新')
$install = Wait-Until '下载好，可以更新' {
    if (Find-InApp '重试') { throw '下载失败了。' }
    Find-InApp '立即更新'
} 300
Write-Host "下载和准备用了 $([math]::Round($took.Elapsed.TotalSeconds, 1)) 秒"
Save-Screen '2-ready'
$took.Restart()
Press $install
Wait-Until '新版本打开，设置还在' { Get-App | Where-Object { $_.Id -ne $before -and $_.MainWindowTitle -eq '三年二班' } } 180 | Out-Null
Write-Host "换成新版本用了 $([math]::Round($took.Elapsed.TotalSeconds, 1)) 秒"
Start-Sleep -Seconds 5
Save-Screen '3-updated'
Get-App | Stop-Process -Force
Save-Logs

$name = "v$([regex]::Escape($Version))-Windows-x86_64"
$log = (Get-Content "$folder\DJCatPro\Log\*" -Encoding utf8) -join "`n"
$log -split "`n" | Select-String '下载了|增量更新没成|没成：|没有采用' | ForEach-Object { Write-Host $_.Line }
if ($log -notmatch "下载了 Update-$name\.pack") { throw '没有走增量更新。' }
if ($log -match "下载了 DJCat-Pro-$name\.zip") { throw '下载了完整的包。' }

$different = Compare-Object (Get-Files $fresh) (Get-Files $folder)
if ($different) { throw "和完整的包解压出来的不一样：$(($different | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '；')" }
if (Test-Path "$folder.backup") { throw '旧版本没有删掉。' }
Write-Host '和完整的包解压出来的一模一样。'
