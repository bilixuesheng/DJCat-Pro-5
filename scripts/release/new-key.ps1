# 生成发布密钥：只在作者自己的电脑上跑一次，用 Windows 自带的 PowerShell：
#   irm https://raw.githubusercontent.com/bilixuesheng/DJCat-Pro-5/main/scripts/release/new-key.ps1 | iex
# 私钥放进剪贴板，并在桌面留一份备份文件；不显示、不上传。
& {
    $ErrorActionPreference = 'Stop'
    $backup = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) '电教猫发布密钥.pem'
    if (Test-Path $backup) { throw '桌面上已经有「电教猫发布密钥.pem」了。要换一把新的，先把它移走。' }

    $parameters = New-Object System.Security.Cryptography.CngKeyCreationParameters
    $parameters.ExportPolicy = 'AllowPlaintextExport'
    $parameters.Parameters.Add((New-Object System.Security.Cryptography.CngProperty 'Length', ([BitConverter]::GetBytes(4096)), 'None'))
    $key = [System.Security.Cryptography.CngKey]::Create((New-Object System.Security.Cryptography.CngAlgorithm 'RSA'), $null, $parameters)
    $body = [Convert]::ToBase64String($key.Export([System.Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)) -replace '(.{64})(?!$)', "`$1`n"
    $pem = "-----BEGIN PRIVATE KEY-----`n$body`n-----END PRIVATE KEY-----`n"
    [IO.File]::WriteAllText($backup, $pem)

    # 带上这一条，Windows 就不把它记进剪贴板历史，也不同步到别的设备。
    Add-Type -AssemblyName System.Windows.Forms
    $data = New-Object System.Windows.Forms.DataObject
    $data.SetText($pem)
    $data.SetData('ExcludeClipboardContentFromMonitorProcessing', (New-Object IO.MemoryStream (, [byte[]](1, 0, 0, 0))))
    [System.Windows.Forms.Clipboard]::SetDataObject($data, $true)

    Write-Host ''
    Write-Host '密钥生成好了，已经复制到剪贴板。' -ForegroundColor Green
    Write-Host '1. 打开 https://github.com/bilixuesheng/DJCat-Pro-5/settings/secrets/actions/new'
    Write-Host '   Name 填 RELEASE_SIGNING_KEY，Secret 里粘贴，点 Add secret。'
    Write-Host '2. 桌面上的「电教猫发布密钥.pem」是备份：存到安全的地方（比如 U 盘），再从桌面删掉。'
    Write-Host '   别发给任何人，也别贴进聊天。拿到它的人可以冒充你发布更新。'
}
