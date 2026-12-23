using DJCat.Core.Projection;
using DJCat.Core.Settings;
using Xunit;

namespace DJCat.Core.Tests;

public sealed class ProjectionTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static readonly ProjectionSnapshot Homework = new("今日作业", "第 1 页\n<b>“引号”</b>", true);

    [Fact]
    public void ComesBackAfterTheProgramDiedWhileProjecting()
    {
        Run(null, settings => new ProjectionRecord(settings).Begin(Homework));
        Run(true, settings => Assert.Equal(Homework, new ProjectionRecord(settings).Unfinished()));
        Run(true, settings => Assert.Equal(Homework, new ProjectionRecord(settings).Unfinished())); // 恢复以后又没了，再来一次
        Run(false, settings =>
        {
            var record = new ProjectionRecord(settings);
            Assert.Null(record.Unfinished()); // 没设要恢复，这次投送就算结束
            Assert.Equal(Homework, record.Last);
        });
        Run(true, settings => Assert.Null(new ProjectionRecord(settings).Unfinished()));
    }

    [Fact]
    public void StaysClosedOnceTheUserClosedIt()
    {
        Run(true, settings =>
        {
            var record = new ProjectionRecord(settings);
            record.Begin(Homework);
            record.End();
            Assert.Equal(Homework, record.Last); // 「导入」里还能找回来
        });
        Run(true, settings => Assert.Null(new ProjectionRecord(settings).Unfinished()));
    }

    [Theory]
    [InlineData("""{"title": "", "content": "", "isMarkdown": false, "active": true}""", true)]
    [InlineData("""{"title": 1, "content": "", "isMarkdown": false, "active": true}""", false)]
    [InlineData("""{"title": "", "content": "", "active": true}""", false)]
    [InlineData("[]", false)]
    [InlineData("null", false)]
    public void IgnoresABrokenSnapshot(string saved, bool readable)
    {
        File.WriteAllText(Settings, """{"Broadcast": {"RestoreAtStartup": true, "LastBroadcast": """ + saved + "}}");
        Run(null, settings =>
        {
            Assert.Equal(readable, new ProjectionRecord(settings).Unfinished() is not null);
            Assert.Equal(readable, new ProjectionRecord(settings).Last is not null);
        });
        if (!readable) Assert.DoesNotContain("\"active\": true", File.ReadAllText(Settings));
    }

    private string Settings => _folder.File("UserConfig.json");

    /// <summary>程序开一次：设置从盘上读，结束时存回去。</summary>
    private void Run(bool? restore, Action<ProjectionSettings> act)
    {
        using var file = new SettingsFile(Settings);
        var settings = new AppSettings(file, true).Projection;
        if (restore is { } on) settings.RestoreAtStartup.Value = on;
        act(settings);
    }
}
