using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DJCat.Core.Update;

/// <summary>Release List：一次发布里每个包的 SHA-256，用发布密钥签过名。签名对得上才读得出来，所以由谁转交都不要紧。</summary>
/// <param name="Version">从文件名里读，签名因此也管住了版本号。</param>
public sealed partial record ReleaseList(string Version, IReadOnlyDictionary<string, string> Sha256)
{
    internal const string Name = "SHA256SUMS.txt", Signature = Name + ".sig";

    /// <summary>完整的包。</summary>
    internal string Package => $"DJCat-Pro-v{Version}-Windows-x86_64.zip";

    /// <summary>只装着变了的文件的包。</summary>
    internal string Changes => $"DJCat-Pro-v{Version}-Windows-x86_64-update.zip";

    /// <summary>仓库里的公钥（PEM）；还没有时是 null。</summary>
    internal static string? Key()
    {
        if (Assembly.GetExecutingAssembly().GetManifestResourceStream("release-key.pem") is not { } stream) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <exception cref="InvalidDataException">签名不对，或者读不懂。</exception>
    internal static ReleaseList Read(byte[] text, string signature, string key)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(key);
        var signed = new byte[rsa.KeySize / 8];
        if (!Convert.TryFromBase64String(signature, signed, out var length) || length != signed.Length || !rsa.VerifyData(text, signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new InvalidDataException("清单的签名不对");
        var sums = Sums(Encoding.ASCII.GetString(text));
        return sums.Keys.Select(name => PackageName().Match(name)).Where(m => m.Success).ToArray() is [var package] ? new(package.Groups[1].Value, sums) : throw new InvalidDataException("清单里看不出是哪个版本");
    }

    /// <summary>每行一个小写的 SHA-256、两个空格和文件名。</summary>
    internal static Dictionary<string, string> Sums(string text)
    {
        var sums = new Dictionary<string, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Line().Match(line) is not { Success: true } match) throw new InvalidDataException("清单的格式不对");
            sums[match.Groups[2].Value] = match.Groups[1].Value;
        }
        return sums;
    }

    [GeneratedRegex(@"^([0-9a-f]{64}) [ *](\S.*)$")] private static partial Regex Line();
    [GeneratedRegex(@"^DJCat-Pro-v([0-9]\S*?)-Windows-x86_64\.zip$")] private static partial Regex PackageName();
}
