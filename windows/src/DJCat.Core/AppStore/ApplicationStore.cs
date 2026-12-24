using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;

namespace DJCat.Core.AppStore;

/// <summary>
/// 本机的 Installed Application：读安装清单、安装和更新、卸载、执行动作。清单和文件夹的样子与 Pro 5 相同，两边装的互相认得。
/// 都要读写磁盘，更新和卸载还要等程序关掉，在后台线程里调。
/// </summary>
/// <param name="architecture"><c>x86_64</c> 或 <c>arm64</c>。</param>
public sealed partial class ApplicationStore(InstallLocation location, IAppHost host, string architecture)
{
    public const string Manifest = ".djcat-app.json";
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Lock _lock = new(); // 清单和安装文件夹的改动，以及下面两个
    private readonly Dictionary<(string Folder, string Program, string Arguments), IRunningApp> _launched = [];
    private (string Folder, DateTime Changed, InstalledApp[] Copies)? _read;

    public string Architecture => architecture;

    // ---- 本机装了什么 ----

    /// <summary>同一个应用装了几份时是版本最高的那一份。</summary>
    public Dictionary<int, InstalledApp> Installed() =>
        Copies().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Aggregate((best, a) => AppVersion.Compare(a.Version, best.Version) > 0 ? a : best));

    /// <summary>目录里的每一个和本机的对上，目录里没有、只装在本机的排在最后。</summary>
    public StoreApp[] Merge(JsonArray catalog)
    {
        var installed = Installed();
        StoreApp[] listed = [.. catalog.Select(n => StoreApp.Listed(n, id => installed.GetValueOrDefault(id), architecture)).OfType<StoreApp>()];
        return [.. listed, .. installed.Values.ExceptBy(listed.Select(a => a.Id), a => a.Id).Select(StoreApp.Local)];
    }

    /// <summary>
    /// 同一版本下目录改过的内容（改名、加预设、改动作）写进本机清单，不用重新下载；返回改了几份。
    /// 不写的话，后来加的预设要等一个也许永远不会有的新版本。
    /// </summary>
    public int SyncManifests(JsonArray catalog)
    {
        lock (_lock)
        {
            var (installed, synced) = (Installed(), 0);
            foreach (var app in catalog.OfType<JsonObject>())
            {
                if (StoreApp.IdOf(app) is not { } id || installed.GetValueOrDefault(id) is not { } local || app.Text("version") != local.Version || StoreApp.RevisionOf(app) <= local.Revision) continue;
                var manifest = local.Manifest.DeepClone().AsObject();
                Describe(manifest, app);
                var (path, temporary) = (Path.Combine(local.Folder, Manifest), Path.Combine(local.Folder, $"{Manifest}.{Guid.NewGuid():N}.tmp"));
                try
                {
                    File.WriteAllText(temporary, manifest.ToJsonString(Format));
                    File.Move(temporary, path, true);
                    synced++;
                }
                catch (Exception e) when (IsFileError(e))
                {
                    Log.Warn($"同步应用清单失败：{local.Name}", e);
                    TryDelete(temporary);
                }
            }
            // 清单在应用文件夹里面改，安装位置的修改时间不变。
            if (synced > 0) _read = null;
            return synced;
        }
    }

    /// <summary>应用是不是正在运行，不管是谁打开的。</summary>
    public bool IsRunning(InstalledApp app) => host.IsRunningUnder(app.Folder);

    private InstalledApp[] Copies()
    {
        lock (_lock)
        {
            // 先看修改时间再读：读的途中变了，下次对不上就会重读。
            var (folder, changed) = (location.Folder, Directory.GetLastWriteTimeUtc(location.Folder));
            if (_read is { } read && read.Folder == folder && read.Changed == changed) return read.Copies;
            InstalledApp[] copies = [.. Folders(folder).Where(d => SafeNames.IsInstallFolder(Path.GetFileName(d)) && !IsLink(d)).Order(StringComparer.OrdinalIgnoreCase).Select(Read).OfType<InstalledApp>()];
            _read = (folder, changed, copies);
            return copies;
        }
    }

    /// <summary>一个应用文件夹里的清单；没有或读不懂是 null。</summary>
    public static InstalledApp? Read(string folder)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(Path.Combine(folder, Manifest))) is JsonObject o && StoreApp.IdOf(o) is { } id ? new(id, folder, o) : null;
        }
        catch (Exception e) when (IsFileError(e) || e is JsonException or ArgumentException) { return null; }
    }

    // ---- 安装和卸载 ----

    /// <summary>
    /// 安装或更新：解到旁边的临时文件夹，旧的改名让开，新的改名进来；中途失败把旧的改回去，断电由下次 <see cref="Recover"/> 收拾。
    /// </summary>
    /// <param name="progress">安装包解到百分之几。</param>
    /// <exception cref="StoreException">说明直接给人看。</exception>
    public InstalledApp Install(StoreApp app, string package, CancellationToken cancel, Action<int>? progress = null)
    {
        EnsureNotRelocating();
        if (!location.IsAvailable) throw new StoreException("应用安装位置不可用，请在设置里更改");
        var name = app.Source.Text("install_dir");
        if (!SafeNames.IsInstallFolder(name)) throw new StoreException("应用安装目录无效");
        if (Installed().GetValueOrDefault(app.Id) is { } old && old.InstallFolder != name) throw new StoreException("应用安装目录已变更，请先在旧目录完成迁移");
        string target = Path.Combine(location.Folder, name), staging = Beside(target, "staging");
        string? backup = null;
        Directory.CreateDirectory(staging);
        try
        {
            PackageZip.Extract(package, staging, progress, cancel);
            cancel.ThrowIfCancellationRequested();
            var manifest = new JsonObject { ["id"] = app.Id, ["version"] = app.Version, ["install_dir"] = name, ["installed_architecture"] = architecture };
            Describe(manifest, app.Source);
            File.WriteAllText(Path.Combine(staging, Manifest), manifest.ToJsonString(Format));
            // 走遍旧文件夹可能要好几秒，不占着锁。
            EnsureNoLinks(target);
            lock (_lock)
            {
                _read = null;
                if (File.Exists(target)) throw new StoreException("应用安装目录不是文件夹");
                if (Directory.Exists(target))
                {
                    if (Read(target) is not { } owner) throw new StoreException("应用安装目录已被其他文件占用");
                    if (owner.Id != app.Id) throw new StoreException("应用安装目录已被其他软件占用");
                    Close(target);
                    Rename(target, backup = Beside(target, "backup"));
                }
                Rename(staging, target);
            }
            if (backup is not null) TryDelete(backup);
            return new(app.Id, target, manifest);
        }
        catch when (backup is not null)
        {
            lock (_lock)
            {
                if (!Directory.Exists(target) && Directory.Exists(backup)) Directory.Move(backup, target);
            }
            throw;
        }
        finally
        {
            TryDelete(staging);
        }
    }

    /// <summary>卸载一个应用在本机的每一份：全部改名让开以后才删，有一份动不了就都改回去。</summary>
    /// <exception cref="StoreException">说明直接给人看。</exception>
    public void Uninstall(int id)
    {
        EnsureNotRelocating();
        List<(string Folder, string Removed)> renamed = [];
        lock (_lock)
        {
            string[] folders = [.. Copies().Where(a => a.Id == id).Select(a => a.Folder)];
            foreach (var folder in folders) Close(folder);
            _read = null;
            try
            {
                foreach (var folder in folders)
                {
                    var removed = Beside(folder, "uninstall");
                    Rename(folder, removed);
                    renamed.Add((folder, removed));
                }
            }
            catch (StoreException)
            {
                foreach (var (folder, removed) in renamed) Directory.Move(removed, folder);
                throw;
            }
        }
        // 删不干净的留给下次启动。
        foreach (var (_, removed) in renamed) TryDelete(removed);
    }

    /// <summary>上次装到一半、卸到一半留下的文件夹：旧版本让开了、新的没进来就改回去，其余的删掉。</summary>
    public void Recover()
    {
        List<string> rubbish = [];
        lock (_lock)
        {
            foreach (var path in Folders(location.Folder).OrderByDescending(Directory.GetLastWriteTimeUtc))
            {
                if (Artifact().Match(Path.GetFileName(path)) is not { Success: true } m || !SafeNames.IsInstallFolder(m.Groups[1].Value)) continue;
                var target = Path.Combine(location.Folder, m.Groups[1].Value);
                if (m.Groups[2].Value == "backup" && !Directory.Exists(target))
                {
                    try
                    {
                        Rename(path, target);
                        Log.Info($"恢复了更新到一半的应用：{target}");
                        continue;
                    }
                    catch (StoreException e) { Log.Warn($"恢复应用失败：{target}", e); }
                }
                rubbish.Add(path);
            }
            _read = null;
        }
        foreach (var path in rubbish) TryDelete(path);
    }

    /// <summary>从 <paramref name="folder"/> 运行的程序全部强制关闭，关不掉就说明原因。</summary>
    private void Close(string folder)
    {
        foreach (var key in _launched.Keys.Where(k => k.Folder == folder).ToArray())
        {
            if (_launched.Remove(key, out var app) && !app.HasExited) app.Kill();
        }
        if (host.CloseUnder(folder) is { Count: > 0 } left)
            throw new StoreException(left.Any(s => s.IsElevated) ? "软件以管理员身份运行，无法关闭，请手动退出后重试" : "软件无法关闭，请手动退出后重试");
    }

    /// <summary>清单里会随目录变的内容。</summary>
    private static void Describe(JsonObject manifest, JsonObject app)
    {
        foreach (var field in new[] { "name", "developer", "description", "icon_url", "announcement" }) manifest[field] = app.Text(field);
        manifest["manifest_revision"] = StoreApp.RevisionOf(app);
        manifest["open_action"] = app["open_action"]?.DeepClone();
        manifest["presets"] = new JsonArray([.. (app["presets"] as JsonArray ?? []).OfType<JsonObject>().Select(p => p.DeepClone())]);
    }

    // ---- 打开 ----

    /// <summary>
    /// 执行 Open Action，或者 <paramref name="action"/>。同一个程序、同样的参数还在运行时只把它的窗口叫到前面；要管理员权限时弹 UAC，点「否」就当没点过。
    /// </summary>
    /// <exception cref="StoreException">说明直接给人看。系统打不开时是系统的异常。</exception>
    public void Run(InstalledApp app, JsonObject? action = null)
    {
        EnsureNotRelocating();
        action ??= app.OpenAction ?? throw new StoreException("该应用没有可执行的打开动作");
        var target = action.Text("target");
        var given = (action["arguments"] is JsonObject { Count: > 0 } a ? a : action["action_arguments"] as JsonObject)?["args"];
        if (HasControl(target) || given is JsonArray list && list.Any(v => v?.GetValueKind() == JsonValueKind.String && HasControl(v.GetValue<string>()))) throw new StoreException("动作参数无效");
        switch (action.Text("type").ToLowerInvariant())
        {
            case "program":
                var parts = SafeNames.Program(target);
                if (given is not null && (given is not JsonArray all || all.Any(v => v?.GetValueKind() != JsonValueKind.String))) throw new StoreException("程序参数无效");
                Start(app.Folder, parts, [.. (given as JsonArray ?? []).Select(v => v!.GetValue<string>())]);
                break;
            case "url": host.Open(SafeNames.Web(target)); break;
            case "uri": host.Open(SafeNames.Protocol(target)); break;
            default: throw new StoreException("未知的打开动作");
        }
    }

    private void Start(string folder, string[] parts, string[] arguments)
    {
        var program = Path.Combine([folder, .. parts]);
        var key = (folder, program, string.Join('\0', arguments));
        lock (_lock)
        {
            if (!File.Exists(program) || parts.Select((_, i) => Path.Combine([folder, .. parts[..(i + 1)]])).Any(IsLink)) throw new StoreException("程序文件不存在");
            foreach (var ended in _launched.Where(l => l.Value.HasExited).Select(l => l.Key).ToArray()) _launched.Remove(ended);
            if (_launched.TryGetValue(key, out var running))
            {
                host.Focus(running);
                return;
            }
            if (host.Start(program, arguments, folder) is { } started)
            {
                _launched[key] = started;
                return;
            }
        }
        // UAC 可能一直没人答，等的时候不能占着锁。
        if (host.StartElevated(program, arguments, folder) is not { } elevated) return;
        lock (_lock) _launched[key] = elevated;
    }

    // ---- 文件 ----

    private void EnsureNotRelocating()
    {
        if (location.State == LocationState.Relocating) throw new StoreException("应用正在迁移，请完成后再试");
    }

    private static void EnsureNoLinks(string folder)
    {
        if (IsLink(folder) || Directory.Exists(folder) && new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Any(IsLink))
            throw new StoreException("现有安装目录包含链接，已停止覆盖安装");
    }

    /// <summary>符号链接或目录联接。</summary>
    private static bool IsLink(string path) => IsLink(new FileInfo(path));
    private static bool IsLink(FileSystemInfo item) => item.Attributes.HasFlag(FileAttributes.ReparsePoint) && item.LinkTarget is not null;

    private static string Beside(string folder, string kind) => Path.Combine(Path.GetDirectoryName(folder)!, $".{Path.GetFileName(folder)}.{kind}-{Guid.NewGuid():N}");

    private static void Rename(string from, string to)
    {
        try { Directory.Move(from, to); }
        catch (Exception e) when (IsFileError(e)) { throw new StoreException("软件仍在运行或文件被占用，请完全退出后重试", e); }
    }

    private static string[] Folders(string folder)
    {
        try { return Directory.GetDirectories(folder); }
        catch (Exception e) when (IsFileError(e)) { return []; }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else File.Delete(path);
        }
        catch (Exception e) when (IsFileError(e)) { Log.Warn($"没能删掉 {path}", e); }
    }

    private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException;

    private static bool HasControl(string text) => text.Any(c => c < 32 || c == 127);

    [GeneratedRegex("^\\.(.+)\\.(staging|backup|uninstall)-[a-f0-9]{32}$")] private static partial Regex Artifact();
}
