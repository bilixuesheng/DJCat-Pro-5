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
    public void Dispose() => Directory.Delete(Path, true);
}
