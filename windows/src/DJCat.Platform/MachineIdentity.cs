using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Windows.Win32;

namespace DJCat.Platform;

/// <summary>
/// 发给服务端的机器标识，必须和 Pro 5 算出来的一样（<c>ai_markdown.py</c> 的 <c>machineId()</c>，Qt 在 Windows 上读的是 MachineGuid），
/// 换到 Pro 6 才还是同一台机器、同一份 Daily Quota。
/// </summary>
public static class MachineIdentity
{
    public static string Id { get; } = Convert.ToHexStringLower(SHA256.HashData(Raw()));

    private static byte[] Raw()
    {
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) is string { Length: > 0 } guid) return Encoding.Latin1.GetBytes(guid);
        PInvoke.UuidCreateSequential(out var id); // 末尾 6 个字节是网卡地址，即 Python 的 uuid.getnode()
        return id.ToByteArray()[10..];
    }
}
