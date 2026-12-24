using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace DJCat.Core.Markdown;

public enum ImagePlace { Unsupported, Remote, Local }

/// <summary>正文里一张图片的地址指向哪里。只认公网的 http(s) 网址、本机盘符路径，和相对数据文件夹的短名字。</summary>
/// <param name="Value">网址或文件路径；不支持的是用来提示的原文。</param>
public readonly partial record struct ImageAddress(ImagePlace Place, string Value)
{
    /// <param name="root">短名字（<c>粘贴图片/…</c>）相对的文件夹。</param>
    public static ImageAddress Parse(string source, string root)
    {
        if (WebScheme().IsMatch(source)) return new(IsPublic(source) ? ImagePlace.Remote : ImagePlace.Unsupported, source);
        var path = Uri.UnescapeDataString(source).Trim().Trim('"').Trim();
        if (FileScheme().Match(path) is { Success: true } file)
        {
            // file://server/… 和 file:////server/… 都是网络共享。
            if (file.Groups["host"].Value is not ("" or "localhost") || file.Groups["path"].Value.StartsWith("//", StringComparison.Ordinal)) return new(ImagePlace.Unsupported, path);
            path = file.Groups["path"].Value.TrimStart('/');
        }
        if (Drive().IsMatch(path)) return new(ImagePlace.Local, path);
        // 读网络共享时 Windows 会连那台服务器并递上本机登录凭据的哈希，见 docs/adr/0015，所以斜杠开头的一律不读。
        return path.Length > 0 && path[0] is not ('/' or '\\') && !path.Contains(':') ? new(ImagePlace.Local, Path.Join(root, path)) : new(ImagePlace.Unsupported, path);
    }

    /// <summary>本机盘符上的图片文件，只看扩展名；网络共享、短名字和别的文件是 null。</summary>
    public static string? LocalPicture(string source) =>
        Parse(source, "") is { Place: ImagePlace.Local, Value: var path } && Drive().IsMatch(path) && Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()) ? path : null;

    /// <summary>粘贴和插入时认作图片的扩展名。</summary>
    public static readonly IReadOnlyList<string> Extensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg", ".tif", ".tiff"];

    /// <summary>给人看的名字：路径的最后一段。</summary>
    public string Name => Value.Split('?', '#')[0].TrimEnd('/', '\\').Split('/', '\\')[^1] is { Length: > 0 } name ? Uri.UnescapeDataString(name) : Value;

    private static bool IsPublic(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0) return false;
        var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0 || host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal)) return false;
        return !IPAddress.TryParse(host.Trim('[', ']'), out var address) || IsPublic(address);
    }

    /// <summary>公网地址：不是本机、局域网、运营商内网、链路本地、组播、文档或保留地址。</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(b[0] is 0 or 10 or 127 or >= 224 || (b[0], b[1]) is (100, >= 64 and < 128) or (169, 254) or (172, >= 16 and < 32) or (192, 168) or (198, 18 or 19)
                || (b[0], b[1], b[2]) is (192, 0, 0 or 2) or (198, 51, 100) or (203, 0, 113));
        }
        // IPv6 只有 2000::/3 是公网，再去掉 2001::/23（Teredo 等）、2001:db8::/32 和能指回内网的 6to4（2002::/16）。
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && (b[2] < 2 || (b[2], b[3]) is (0x0d, 0xb8)));
    }

    [GeneratedRegex("^https?:", RegexOptions.IgnoreCase)]
    private static partial Regex WebScheme();

    [GeneratedRegex(@"^file:(?://(?<host>[^/\\]*))?(?<path>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex FileScheme();

    [GeneratedRegex(@"^[A-Za-z]:[\\/]")]
    private static partial Regex Drive();
}
