using System.Text.Json.Nodes;

namespace DJCat.Core.Tests;

/// <summary>Pro 5 生成的标准答案，见 tests/golden/README.md。</summary>
internal static class Golden
{
    public static JsonObject Load(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", name + ".json")))!.AsObject();
}

internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("djcat-test-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>后台可能还在往里写（粘贴的图片），删到一半又冒出文件来，就再删一遍。</summary>
    public void Dispose()
    {
        for (var tries = 20; ; tries--)
        {
            try
            {
                Directory.Delete(Path, true);
                return;
            }
            catch (Exception e) when (tries > 0 && e is IOException and not DirectoryNotFoundException) { Thread.Sleep(20); }
        }
    }
}
