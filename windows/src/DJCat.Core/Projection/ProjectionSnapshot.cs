using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Settings;

namespace DJCat.Core.Projection;

/// <summary>Projection Snapshot：一次投送的标题、正文和写法。</summary>
public sealed record ProjectionSnapshot(string Title, string Content, bool IsMarkdown);

/// <summary>最近一次投送和它是不是还开着，存在设置里，意外退出也在。</summary>
public sealed class ProjectionRecord(ProjectionSettings settings)
{
    private static readonly JsonSerializerOptions Format = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>可以再次导入的内容；没投送过或存坏了是 null。</summary>
    public ProjectionSnapshot? Last => Read().Snapshot;

    public void Begin(ProjectionSnapshot snapshot) => Write(new()
    {
        ["title"] = snapshot.Title, ["content"] = snapshot.Content, ["isMarkdown"] = snapshot.IsMarkdown, ["active"] = true,
    });

    /// <summary>用户关掉了投送或回去编辑。退出程序时开着的不算，下次启动还能恢复。</summary>
    public void End()
    {
        if (Read() is not { Active: true, Node: { } node }) return;
        node["active"] = false;
        Write(node);
    }

    /// <summary>启动时：上次退出时还开着、又设了要恢复的投送。不恢复的从此算作关了。</summary>
    public ProjectionSnapshot? Unfinished()
    {
        var (_, snapshot, active) = Read();
        if (active && snapshot is not null && settings.RestoreAtStartup.Value) return snapshot;
        End();
        return null;
    }

    private (JsonObject? Node, ProjectionSnapshot? Snapshot, bool Active) Read()
    {
        if (settings.LastBroadcast.Value.Node() is not JsonObject node) return default;
        ProjectionSnapshot? snapshot = Value<string>("title") is { } title && Value<string>("content") is { } content && Value<bool?>("isMarkdown") is { } isMarkdown ? new(title, content, isMarkdown) : null;
        return (node, snapshot, Value<bool?>("active") is true);

        T? Value<T>(string name) => node[name] is JsonValue value && value.TryGetValue(out T? found) ? found : default;
    }

    private void Write(JsonObject node) => settings.LastBroadcast.Value = new(node.ToJsonString(Format));
}
