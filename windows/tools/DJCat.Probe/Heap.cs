using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace DJCat.Probe;

/// <summary>该放掉的东西还在时，用 dotnet-dump 看是谁拿着它。</summary>
internal static partial class Heap
{
    [GeneratedRegex(@"^[0-9a-f]{12,16}$", RegexOptions.Multiline)]
    private static partial Regex Address();

    /// <param name="types">类型的全名。</param>
    public static void Explain(Process process, params string[] types)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        string tool = Path.Combine(folder, "dotnet-dump.exe"), dump = Path.Combine(folder, "app.dmp");
        Run("dotnet", "tool", "install", "dotnet-dump", "--tool-path", folder);
        Run(tool, "collect", "-p", $"{process.Id}", "--type", "Full", "-o", dump);
        foreach (var type in types)
        {
            var found = Address().Matches(Run(tool, "analyze", dump, "-c", $"dumpheap -type {type} -short", "-c", "exit").ReplaceLineEndings("\n")).Select(m => m.Value).Distinct().Take(6).ToArray();
            Console.WriteLine($"==== {type}：{found.Length} 个");
            if (found.Length == 0) continue;
            Console.WriteLine(Run(tool, ["analyze", dump, .. found.SelectMany(address => new[] { "-c", $"gcroot {address}" }), "-c", "exit"]));
        }
    }

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardInput = true })!;
        process.StandardInput.Close();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) Console.WriteLine($"{Path.GetFileName(program)} 返回 {process.ExitCode}：{text}");
        return text;
    }
}
