using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DJCat.Core.Theming;

namespace DJCat.Core.Settings;

/// <summary>
/// Pro 5 的 <c>UserConfig.json</c>：<c>{组: {名字: 值}}</c>。只改写动过的项，不认识的原样留着。
/// 改动交给后台线程落盘，连着改（拖滑块）时只写最后一次；先写临时文件再换名，断电最多丢掉最后这一次。
/// </summary>
public sealed class SettingsFile : IDisposable
{
    internal static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true, IndentSize = 4, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Lock _lock = new(); // _root 和 _dirty
    private readonly Lock _writing = new(); // 同一时间只有一处在写文件
    private readonly JsonObject _root;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _writer;
    private readonly List<Setting> _settings = [];
    private bool _dirty;
    private volatile bool _closed;

    public SettingsFile(string path)
    {
        Path = path;
        _root = Load(path);
        _writer = new Thread(WriteInBackground) { IsBackground = true, Name = "Settings" };
        _writer.Start();
    }

    public string Path { get; }

    /// <summary>文件坏了的话，它被挪到这里。</summary>
    public string? CorruptCopy { get; private set; }

    /// <summary>已经定义的全部设置项。</summary>
    public IReadOnlyList<Setting> Settings => _settings;

    internal void Register(Setting setting) => _settings.Add(setting);

    /// <summary>后台存盘失败；在后台线程上通知，之后会再试。</summary>
    public event Action<Exception>? SaveFailed;

    private JsonObject Load(string path)
    {
        string text;
        try { text = ReadPatiently(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        try
        {
            if (JsonNode.Parse(text) is JsonObject root)
            {
                _ = root.Count; // 重复的键到这里才报错
                return root;
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { }
        CorruptCopy = path + ".bad";
        File.Copy(path, CorruptCopy, true);
        return [];
    }

    private static string ReadPatiently(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            // 杀毒软件或上一个实例可能正占着它。读不出来就报错，不能当成没有设置再盖掉。
            try { return File.ReadAllText(path); }
            catch (IOException e) when (attempt < 10 && e is not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(100); }
        }
    }

    internal JsonNode? Read(string group, string name)
    {
        lock (_lock) return (_root[group] as JsonObject)?[name]?.DeepClone();
    }

    internal void Write(string group, string name, JsonNode? value)
    {
        lock (_lock)
        {
            if (_root[group] is not JsonObject section) _root[group] = section = [];
            section[name] = value;
            _dirty = true;
        }
        _wake.Set();
    }

    /// <summary>每一项的内容都经 <paramref name="change"/> 改一遍，连这个版本还不认识的也改；<paramref name="except"/> 里的不动。</summary>
    public void Rewrite(Func<JsonNode?, JsonNode?> change, params Setting[] except)
    {
        foreach (var setting in _settings.Except(except)) setting.Rewrite(change);
        lock (_lock)
        {
            foreach (var (group, section) in _root)
            {
                if (section is not JsonObject items) continue;
                foreach (var name in items.Select(i => i.Key).Where(n => !_settings.Exists(s => s.Group == group && s.Name == n)).ToList()) items[name] = change(items[name]);
            }
            _dirty = true;
        }
        _wake.Set();
    }

    /// <summary>等改动落到盘上才返回；不能丢的内容（正在投送的正文）和退出时用。</summary>
    public void Flush()
    {
        lock (_writing)
        {
            string text;
            lock (_lock)
            {
                if (!_dirty) return;
                text = _root.ToJsonString(Format);
                _dirty = false;
            }
            try { Replace(text); }
            catch
            {
                lock (_lock) _dirty = true;
                throw;
            }
        }
    }

    private void Replace(string text)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temporary = Path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, Path, overwrite: true);
    }

    private void WriteInBackground()
    {
        while (!_closed)
        {
            _wake.WaitOne();
            while (!_closed)
            {
                Thread.Sleep(150);
                if (_closed) return; // 关掉以后谁也不能再写：数据可能正搬到别处去
                try
                {
                    Flush();
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    SaveFailed?.Invoke(e);
                    _wake.WaitOne(TimeSpan.FromSeconds(5));
                }
            }
        }
    }

    public void Dispose()
    {
        _closed = true;
        _wake.Set();
        Flush();
    }

    // 各种类型的设置项。

    public Setting<bool> Flag(string group, string name, bool fallback) => new(this, group, name, fallback,
        node => node.GetValueKind() switch
        {
            JsonValueKind.True => (true, true),
            JsonValueKind.False => (true, false),
            JsonValueKind.Number => (true, node.GetValue<double>() != 0),
            _ => (false, false),
        },
        value => value);

    public Setting<string> Text(string group, string name, string fallback = "") => new(this, group, name, fallback,
        node => node.GetValueKind() == JsonValueKind.String ? (true, node.GetValue<string>()) : (false, ""),
        value => value);

    public Setting<int> Whole(string group, string name, int fallback, int min, int max) => new(this, group, name, fallback,
        node => node.GetValueKind() == JsonValueKind.Number ? (true, (int)Math.Clamp(node.GetValue<double>(), min, max)) : (false, 0),
        value => value,
        value => Math.Clamp(value, min, max));

    /// <summary>秒数，保留 <paramref name="decimals"/> 位小数。按二进制的实际值舍入，和 Python 的 round 一样：-12.35 其实略小于它，得 -12.3。</summary>
    public Setting<double> Seconds(string group, string name, int decimals, double limit) => new(this, group, name, 0,
        node => node.GetValueKind() switch
        {
            JsonValueKind.Number => (true, node.GetValue<double>()),
            JsonValueKind.String => (double.TryParse(node.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value), value),
            _ => (false, 0),
        },
        value => value,
        value => double.IsNaN(value) ? 0 : double.Parse(Math.Clamp(value, -limit, limit).ToString($"F{decimals}", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));

    public Setting<Argb> Color(string group, string name, Argb fallback) => new(this, group, name, fallback,
        node => node.GetValueKind() == JsonValueKind.String && Argb.TryParse(node.GetValue<string>(), out var color) ? (true, color) : (false, default),
        value => value.ToString());

    /// <summary>几个选项里的一个，文件里存 Pro 5 写的那个名字。</summary>
    public Setting<T> Choice<T>(string group, string name, T fallback, params (T Value, string Text)[] options) where T : struct => new(this, group, name, fallback,
        node =>
        {
            if (node.GetValueKind() == JsonValueKind.String)
                foreach (var (value, text) in options)
                    if (text == node.GetValue<string>()) return (true, value);
            return (false, default);
        },
        value => options.First(o => EqualityComparer<T>.Default.Equals(o.Value, value)).Text);

    public Setting<EquatableList<string>> Texts(string group, string name, params string[] fallback) => new(this, group, name, new(fallback),
        node => node is JsonArray items
            ? (true, new(items.Where(i => i?.GetValueKind() == JsonValueKind.String).Select(i => i!.GetValue<string>())))
            : (false, default!),
        value => new JsonArray([.. value.Select(x => (JsonNode)x)]));

    /// <summary>有自己结构的内容（任务列表、投送快照），怎么读由用它的模块决定。</summary>
    public Setting<Json> Structure(string group, string name, string fallback) => new(this, group, name, new(fallback),
        node => (true, new(node.ToJsonString())),
        value => value.Node());
}
