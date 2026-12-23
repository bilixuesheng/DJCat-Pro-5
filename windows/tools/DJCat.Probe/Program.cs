using System.IO;
using DJCat.Probe;

// 用法：DJCat.Probe <shell> <djcat.exe> <截图文件夹>
Console.OutputEncoding = System.Text.Encoding.UTF8;
var (what, exe, shots) = (args[0], args[1], args[2]);
Directory.CreateDirectory(shots);
using var target = new Target(exe);
try
{
    switch (what)
    {
        case "shell": ShellProbe.Run(target, shots); break;
        default: throw new ProbeFailed($"不认识的探测：{what}");
    }
    return 0;
}
catch (Exception e)
{
    Console.WriteLine(e is ProbeFailed ? $"失败：{e.Message}" : e.ToString());
    try { Screen.Capture().Save(Path.Combine(shots, $"{what}-failed.png")); }
    catch (Exception x) { Console.WriteLine($"截图也没截成：{x.Message}"); }
    Console.WriteLine(target.Log());
    return 1;
}
