namespace DJCat.Core;

/// <summary>电教猫服务端的接口。和 Pro 5 一样可以用环境变量换到别处，探测靠它不碰线上的服务端。</summary>
public static class ServerApi
{
    private static readonly string Root = Environment.GetEnvironmentVariable("DJCATAI_API_BASE_URL") is { Length: > 0 } other ? other.TrimEnd('/') : "https://api.djcatpro.top";

    public static Uri At(string path) => new($"{Root}/{path}");
}
