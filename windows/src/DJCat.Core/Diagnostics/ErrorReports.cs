using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DJCat.Core.Diagnostics;

/// <summary>
/// Error Report 的客户端一侧，字段和规则照 Pro 5 的 <c>error_report.py</c>：把用户看到的异常连同调用栈发给服务端，由它归并。
/// 路径换成相对程序目录的，用户目录换成 <c>~</c>，不带日志；同一次运行里同一处的同一种异常只发一次，最多发 20 份。
/// </summary>
/// <param name="app">程序所在的文件夹。</param>
/// <param name="home">用户目录，里面有用户名。</param>
/// <param name="version">Client Version。</param>
/// <param name="machine">Machine Identity 的来源，见 <c>MachineIdentity</c>。</param>
/// <param name="server">发到哪个地址；null 是不发，开发时用。</param>
public sealed partial class ErrorReports(string app, string home, string version, Func<string> machine, Uri? server)
{
    public const int MaxPerRun = 20;
    // 与服务端的上限一致；递归错误的调用栈动辄上千帧，不截就超过服务端的请求大小。
    public const int MaxFrames = 64, MaxTraceback = 32_000, MaxMessage = 2_000;

    private readonly HashSet<string> _sent = [];

    /// <summary>在后台发出去，返回发送这件事；不该发的返回 null。发不出去只记日志。</summary>
    public Task? Report(Exception e)
    {
        if (server is null) return null;
        var report = Build(e);
        lock (_sent)
            if (_sent.Count >= MaxPerRun || !_sent.Add(report["exception_type"] + report["frames"]!.ToJsonString())) return null;
        return Task.Run(() => Send(report));
    }

    public JsonObject Build(Exception e)
    {
        // 后台任务的异常外面套着的 AggregateException 说明不了什么，也没有自己的调用栈。
        while (e is AggregateException { InnerExceptions: [var only] }) e = only;
        return new()
        {
            ["machine_id"] = machine(),
            ["client_version"] = version,
            ["os"] = RuntimeInformation.OSDescription,
            ["exception_type"] = NameOf(e.GetType()),
            ["message"] = Cut(Scrub(e.Message), MaxMessage),
            ["frames"] = new JsonArray([.. Frames(e).TakeLast(MaxFrames)]),
            ["traceback"] = Cut(Scrub(e.ToString()), MaxTraceback), // 异常本身在最前面，太长时留开头
        };
    }

    /// <summary>
    /// 从外到里，和 Python 的顺序一样。没有源文件时也要归到同一组，所以“文件”一律是类型名；
    /// 自己的类型前面加上 <c>app/</c>，服务端靠它认出哪一帧是电教猫的代码。
    /// </summary>
    private static IEnumerable<JsonNode> Frames(Exception e) =>
        from frame in new StackTrace(e, true).GetFrames().Reverse()
        let method = frame.GetMethod()
        where method is not null && !IsHidden(method) && !IsHidden(method.DeclaringType)
        let place = Place(method.DeclaringType, method.Name)
        select new JsonObject { ["file"] = place.File, ["function"] = place.Function, ["line"] = frame.GetFileLineNumber() };

    /// <summary>.NET 自己的调用栈文字里也不出现的帧，多半是 await 转手抛出时经过的。</summary>
    private static bool IsHidden(MemberInfo? member) => member?.IsDefined(typeof(StackTraceHiddenAttribute), false) == true;

    /// <summary>编译器给 async 方法、lambda 和局部函数起的名字带着序号，改一行别处的代码就变；换回写它的那个方法。</summary>
    private static (string File, string Function) Place(Type? type, string method)
    {
        while (type is { DeclaringType: { } outer } && type.Name[0] == '<')
        {
            if (!method.Contains('<') && type.Name[1] != '>') method = type.Name; // 状态机：方法叫 MoveNext，真正的名字在类名里
            type = outer;
        }
        if (Generated().Match(method) is { Success: true } name) method = name.Groups[1] + (name.Groups[2].Success ? "." + name.Groups[2] : "");
        var file = type is null ? "" : NameOf(type);
        return (file.StartsWith("DJCat.", StringComparison.Ordinal) ? "app/" + file : file, method);
    }

    private static string NameOf(Type type) => (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName ?? type.Name;

    // <Open>b__3_0、<Open>d__12、<<Open>b__0>d、<Open>g__Refresh|5_0
    [GeneratedRegex(@"^<+([^<>]+)>(?:g__([^|]+)\|)?")]
    private static partial Regex Generated();

    /// <summary>去掉安装位置和 Windows 用户名。</summary>
    private string Scrub(string text)
    {
        foreach (var (folder, replacement) in ((string, string?)[])[(app, null), (home, "~")])
        {
            var root = folder.TrimEnd('\\', '/');
            if (root.Length < 3) continue;
            // 异常消息里的路径有时是转义过的双反斜杠，有时是正斜杠。
            foreach (var separator in (string[])[@"\\", @"\", "/"])
            {
                var prefix = Regex.Escape(root.Replace('\\', '/').Replace("/", separator));
                text = replacement is null
                    ? Regex.Replace(text, prefix + Regex.Escape(separator), "", RegexOptions.IgnoreCase)
                    // 只换整段目录名：C:\Users\stu 不能吃掉 C:\Users\student 的前半截。
                    : Regex.Replace(text, prefix + @"(?![^\\/'""\s])", replacement, RegexOptions.IgnoreCase);
            }
        }
        return text;
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    private async Task Send(JsonObject report)
    {
        try
        {
            // 不跟随跳转：跟过去的请求会变成 GET，报错就丢了。
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
            using var response = await http.PostAsync(server, new StringContent(report.ToJsonString(), Encoding.UTF8, "application/json")).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) Log.Warn($"报错上报被服务端拒绝：HTTP {(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Log.Warn("报错上报失败", e); }
    }
}
