# 同一台电脑上先后打开发布过的 Pro 5 和这次的 Pro 6，同样的设置、同样的窗口大小，走同样的几页各拍一张，再各打开一次托盘菜单。
# 只拍照，像不像由人看：shots 里名字相同、一个 5 一个 6 开头的是一对。
# 只给 CI 用：会改这台电脑的壁纸和透明效果，删掉电教猫的设置。
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw '只在 CI 上跑：它会删掉这台电脑上电教猫的设置。' }
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`n127.0.0.1 api.djcatpro.top" # 别到线上的服务器去报到，那里会多出一台电脑
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace Native -Name User -UsingNamespace System.Text -MemberDefinition @'
public delegate bool Each(IntPtr window, IntPtr state);
[DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfoW(uint action, uint value, string text, uint flags);
[DllImport("user32.dll")] static extern int ChangeDisplaySettingsW(byte[] mode, uint flags);
[DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr state);
[DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Each each, IntPtr state);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder name, int length);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
[DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RECT rect, int size);
public struct RECT { public int Left, Top, Right, Bottom; }
public static RECT Seen(IntPtr window) { DwmGetWindowAttribute(window, 9, out var rect, 16); return rect; } // 不含看不见的边
public static int Resize(int width, int height)
{
    var mode = new byte[220]; // DEVMODEW，只填大小、用到哪几项和宽高
    foreach (var (at, value) in new[] { (68, 220), (72, 0x180000), (172, width), (176, height) }) BitConverter.GetBytes(value).CopyTo(mode, at);
    return ChangeDisplaySettingsW(mode, 0);
}
public static IntPtr Tray(int process)
{
    var found = IntPtr.Zero;
    Each each = (window, _) =>
    {
        GetWindowThreadProcessId(window, out var owner);
        var name = new StringBuilder(256);
        GetClassNameW(window, name, name.Capacity);
        if (owner == process && (name.ToString().Contains("TrayIconMessageWindow") || name.ToString() == "DJCatPro6Tray")) found = window;
        return found == IntPtr.Zero;
    };
    EnumWindows(each, IntPtr.Zero);
    if (found == IntPtr.Zero) EnumChildWindows(new IntPtr(-3), each, IntPtr.Zero); // 只收消息的窗口
    return found;
}
'@
$automation = [System.Windows.Automation.AutomationElement]
$Package = (Resolve-Path $Package).Path
$Shots = (New-Item -ItemType Directory -Force $Shots).FullName
$data = Join-Path $env:LOCALAPPDATA 'DJCatPro'
$version = '5.3.1'

function Save-Screen([string]$name, [int]$x = 0, [int]$y = 0, [int]$width = 1920, [int]$height = 1080) {
    $shot = New-Object System.Drawing.Bitmap $width, $height
    [System.Drawing.Graphics]::FromImage($shot).CopyFromScreen($x, $y, 0, 0, $shot.Size)
    $shot.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
}

function Click([int]$x, [int]$y) {
    [Native.User]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 100
    foreach ($flag in 2, 4) { [Native.User]::mouse_event($flag, 0, 0, 0, 0) }
    Start-Sleep -Milliseconds 1200
}

function Start-App([string]$folder) {
    $process = Start-Process "$folder\djcat.exe" -PassThru
    for ($i = 0; $i -lt 300; $i++) {
        $process.Refresh()
        if ($process.HasExited) { throw "$folder 打不开" }
        if ($process.MainWindowTitle -eq '三年二班') { break }
        Start-Sleep -Milliseconds 200
    }
    Start-Sleep -Seconds 3
    $process.Refresh()
    $process
}

# 花的壁纸和透明效果：看得出菜单透不透。这种机器没有显卡，DWM 默认不画模糊，要它照画。
$wallpaper = Join-Path $env:RUNNER_TEMP 'wallpaper.bmp'
$picture = New-Object System.Drawing.Bitmap 1920, 1080
$canvas = [System.Drawing.Graphics]::FromImage($picture)
$colors = 'Tomato', 'Gold', 'SeaGreen', 'DodgerBlue', 'MediumOrchid', 'White', 'Black'
for ($x = 0; $x -lt 1920; $x += 60) { $canvas.FillRectangle([System.Drawing.Brushes]::($colors[($x / 60) % 7]), $x, 0, 60, 1080) }
$picture.Save($wallpaper, [System.Drawing.Imaging.ImageFormat]::Bmp)
[Native.User]::SystemParametersInfoW(20, 0, $wallpaper, 3) | Out-Null
$themes = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
if (-not (Test-Path $themes)) { New-Item $themes -Force | Out-Null }
Set-ItemProperty $themes EnableTransparency 1 -Type DWord
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\Dwm' ForceEffectMode 2 -Type DWord
Stop-Process -Name dwm -Force
Start-Sleep -Seconds 8
$result = [Native.User]::Resize(1920, 1080) # 放在重启 DWM 之后，它一重启就还原成原来的大小
Start-Sleep -Seconds 2
$screen = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize
if ($screen.Width -ne 1920 -or $screen.Height -ne 1080) { throw "屏幕没换成 1920 × 1080：$result，现在是 $screen" }
(New-Object -ComObject Shell.Application).MinimizeAll()
Start-Sleep -Seconds 1
Save-Screen 'desktop'

$zip = Join-Path $env:RUNNER_TEMP 'pro5.zip'
Invoke-WebRequest "https://github.com/bilixuesheng/DJCat-Pro-5/releases/download/v$version/DJCat-Pro-v$version-Windows-x86_64.zip" -OutFile $zip
7z x $zip "-o$env:RUNNER_TEMP\pro5" -y | Out-Null # Pro 5 的包用 LZMA 压的，.NET 解不开
if ($LASTEXITCODE) { throw '解不开 Pro 5 的包' }
$old = (Get-ChildItem "$env:RUNNER_TEMP\pro5" -Recurse -Filter djcat.exe | Select-Object -First 1).DirectoryName

# 数字是侧边栏上的按钮：0、1 从上数，-1、-2 从下数，两边排得一样；别的照字点。
$pages = [ordered]@{
    '主页' = @(); '应用市场' = @(1); '特别鸣谢' = @(-2); '设置' = @(-1)
    '个性化' = @(-1, '个性化'); '外观' = @(-1, '个性化', '外观'); '软件图标' = @(-1, '个性化', '软件图标'); '系统托盘' = @(-1, '个性化', '系统托盘')
    '全屏投送设置' = @(-1, '全屏投送'); '时间' = @(-1, '时间'); '应用' = @(-1, '应用'); '关于' = @(-1, '关于')
    '考试倒计时' = @('考试倒计时'); '投送编辑器' = @('全屏投送'); '定时播报' = @('定时播报'); '自动任务' = @('自动任务')
}

foreach ($app in @(@{ Name = '5'; Folder = $old }, @{ Name = '6'; Folder = $Package })) {
    Remove-Item $data -Recurse -Force -ErrorAction Ignore
    New-Item -ItemType Directory $data | Out-Null
    # 任务都停用：到了点真的会做。
    @'
{
    "Personalization": {"WindowTitle": "三年二班"},
    "HomePage": {"CustomCards": [{"id": "list", "title": "放学清单", "description": "", "icon": {"type": "fluent", "name": "SAVE"}, "actions": [{"id": "1", "type": "delay", "seconds": 7}]}]},
    "Schedule": {
        "Tasks": [
            {"id": "a", "name": "课间", "time": "10:05:00", "weeks": [0, 1, 2], "type": "系统TTS", "content": "该休息眼睛了", "file": "", "voice": "zh-CN-XiaoxiaoNeural", "repeat": 2, "volume": 80, "enabled": false},
            {"id": "d", "name": "午休", "time": "12:30:00", "weeks": [0, 1, 2, 3, 4], "type": "系统TTS", "content": "午休开始", "file": "", "voice": "zh-CN-XiaoxiaoNeural", "repeat": 1, "volume": 80, "enabled": false}
        ],
        "HomeCardTasks": [{"id": "b", "name": "月考", "time": "08:00:00", "weeks": [3], "trigger": "time", "mode": "existing", "operation": "open", "targetKey": "考试倒计时", "targetTitle": "考试倒计时", "actions": [], "enabled": false}]
    }
}
'@ | Set-Content "$data\UserConfig.json" -Encoding utf8NoBOM

    foreach ($page in $pages.Keys) {
        $process = Start-App $app.Folder
        $window = $process.MainWindowHandle
        [Native.User]::SetWindowPos($window, 0, 400, 60, 1000, 900, 0x40) | Out-Null
        [Native.User]::SetForegroundWindow($window) | Out-Null
        Start-Sleep -Milliseconds 800
        $at = [Native.User]::Seen($window)
        foreach ($step in $pages[$page]) {
            if ($step -is [int]) {
                $y = if ($step -ge 0) { $at.Top + 82 + 62 * $step } else { $at.Bottom + 28 + 62 * $step }
                Click ($at.Left + 36) $y
                continue
            }
            $match = New-Object System.Windows.Automation.AndCondition @(
                (New-Object System.Windows.Automation.PropertyCondition $automation::NameProperty, $step),
                (New-Object System.Windows.Automation.PropertyCondition $automation::IsOffscreenProperty, $false))
            for ($i = 0; $i -lt 25; $i++) { # 页面第一次打开时建得慢
                $found = $automation::FromHandle($window).FindFirst('Descendants', $match)
                if ($found) { break }
                Start-Sleep -Milliseconds 200
            }
            if (-not $found) { Write-Host "$($app.Name) 的「$page」里没找到「$step」"; continue }
            $box = $found.Current.BoundingRectangle
            Click ($box.X + $box.Width / 2) ($box.Y + $box.Height / 2)
        }
        [Native.User]::SetCursorPos(200, 60) | Out-Null
        Start-Sleep -Milliseconds 500
        Save-Screen "$($app.Name)-$page" $at.Left $at.Top ($at.Right - $at.Left) ($at.Bottom - $at.Top)
        if ($page -ne '自动任务') { Stop-Process $process -Force; $process.WaitForExit() }
    }

    # 最后一次开着，主窗口关进托盘，菜单打在壁纸上。
    [Native.User]::PostMessageW($window, 0x10, 0, 0) | Out-Null
    Start-Sleep -Seconds 2
    [Native.User]::SetCursorPos(1500, 1060) | Out-Null
    $tray = [Native.User]::Tray($process.Id)
    if ($tray -eq 0) { Write-Host "$($app.Name) 的托盘没找到" }
    [Native.User]::PostMessageW($tray, ($app.Name -eq '5' ? 0x8065 : 0x8001), ((1060 -shl 16) -bor 1500), 0x7B) | Out-Null
    Start-Sleep -Seconds 2
    Save-Screen "$($app.Name)-托盘菜单" 1400 700 520 380
    [Native.User]::SetCursorPos(1540, 960) | Out-Null
    Start-Sleep -Milliseconds 600
    Save-Screen "$($app.Name)-托盘菜单指着" 1400 700 520 380
    Stop-Process $process -Force
    $process.WaitForExit()
}
