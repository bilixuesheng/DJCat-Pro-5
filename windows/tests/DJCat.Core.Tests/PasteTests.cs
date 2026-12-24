using System.Text.RegularExpressions;
using DJCat.Core.Projection;
using DJCat.Core.Settings;
using DJCat.Core.Storage;
using DJCat.Core.Time;

namespace DJCat.Core.Tests;

public sealed partial class PasteTests : IDisposable
{
    private readonly TemporaryFolder _temporary = new();
    private readonly SettingsFile _file;
    private readonly DataFolder _data;
    private readonly PastedImages _images;
    private Func<string, byte[]> _web = _ => [1, 2, 3];
    private string? _format = ".png";

    public PasteTests()
    {
        _file = new(_temporary.File("UserConfig.json"));
        _data = new(_temporary.File("app"), _temporary.File("data"), false);
        _images = new(_data, new Clock(new AppSettings(_file, true).Time, TimeProvider.System), (url, _) => Task.FromResult(_web(url)), async _ => await Task.FromResult(_format));
    }

    public void Dispose()
    {
        _file.Dispose();
        _temporary.Dispose();
    }

    private Pasted From(Clip clip, bool isMarkdown = true) => Paste.From(clip, isMarkdown, _images);

    private Func<string> Bitmap => () => _images.Save(".png", temporary => File.WriteAllBytesAsync(temporary, [9]));

    private async Task<byte[]> Stored(string? name)
    {
        Assert.Matches(ShortName(), name);
        var path = Path.Combine(_data.Root, name!);
        for (var i = 0; i < 300 && !File.Exists(path); i++) await Task.Delay(10);
        return await File.ReadAllBytesAsync(path);
    }

    private static string InBrackets(string? markdown) => markdown![4..^1];

    // ---- 判定的顺序 ----

    [Fact]
    public void PlainTextStaysAsItIs()
    {
        Assert.Equal(new("**【数学】**\n- 做大册"), From(new("**【数学】**\r\n- 做大册", "<p>**【数学】**</p><p>- 做大册</p>")));
        Assert.Equal(new("粗"), From(new("粗", "<b>粗</b>"), isMarkdown: false));
    }

    [Fact]
    public void AnEmptyClipboardIsExplained()
    {
        Assert.Equal(Paste.Nothing, From(new()).Hint);
        Assert.Equal(Paste.Nothing, From(new(Html: "<p> </p>")).Hint);
    }

    [Fact]
    public async Task AScreenshotBecomesAPastedImage()
    {
        var pasted = From(new(SaveBitmap: Bitmap));
        Assert.True(pasted.OnOwnLines);
        Assert.Equal([9], await Stored(InBrackets(pasted.Text)));
    }

    [Fact]
    public async Task APictureCopiedInTheBrowserIsNotDownloadedAgain()
    {
        var pasted = From(new(" ", "<img src='https://a.test/a.png'>", SaveBitmap: Bitmap));
        Assert.Null(pasted.Downloads);
        Assert.Equal([9], await Stored(InBrackets(pasted.Text)));
    }

    [Fact]
    public void WordTextWithAPreviewPictureIsStillText()
    {
        Assert.Equal("**粗**", From(new("粗", "<b>粗</b>", SaveBitmap: () => throw new InvalidOperationException())).Text);
        Assert.Equal("粗", From(new("粗", SaveBitmap: () => throw new InvalidOperationException())).Text);
    }

    [Fact]
    public void CopiedPicturesEachTakeALineAndOtherFilesAreLeftOut()
    {
        var pasted = From(new(Files: [@"C:\图\照片.JPG", @"C:\图\说明.docx", @"D:\b.jpeg"]));
        Assert.True(pasted.OnOwnLines);
        Assert.Collection(pasted.Text!.Split('\n'), first => Assert.EndsWith("-1.jpg)", first), second => Assert.EndsWith("-2.jpg)", second));
    }

    [Theory]
    [InlineData(@"C:\说明.docx")]
    [InlineData(@"\\server\share\a.png")]
    [InlineData("//server/share/a.png")]
    public void FilesThatAreNotLocalPicturesAreNotPasted(string path) => Assert.Equal(new(Hint: Paste.Nothing), From(new("file:///x", Files: [path])));

    [Fact]
    public void PicturesNeedMarkdownFirst()
    {
        Assert.Equal(new(Hint: Paste.NeedsMarkdown), From(new(Files: [@"C:\a.png"]), false));
        Assert.Equal(new(Hint: Paste.NeedsMarkdown), From(new(SaveBitmap: () => throw new InvalidOperationException()), false));
        Assert.Equal(new("看图", Hint: Paste.NeedsMarkdown), From(new("看图", "<b>看</b><img src='https://a.test/a.png'>图"), false));
        Assert.Equal(new(null, Hint: Paste.NeedsMarkdown), From(new("", "<img src='https://a.test/a.png'>"), false));
        Assert.False(Directory.Exists(_data.PastedImages));
    }

    [Fact]
    public async Task PicturesInsideTheHtmlAreStoredAndWebOnesAreListedForDownload()
    {
        var pasted = From(new("字", "<b>字</b><img src='https://a.test/a.png'><img src='http://a.test/b.png'><img src='https://a.test/a.png'><img src='data:image/jpeg;base64,BAUG'><img src='data:text/plain;base64,BAUG'><img src='data:image/png,abc'><img src='file://server/a.png'><img src='a.png'>"));
        Assert.Equal(["https://a.test/a.png", "http://a.test/b.png"], pasted.Downloads);
        var lines = pasted.Text!.Split('\n');
        Assert.Equal(["**字**", "![](https://a.test/a.png)", "![](http://a.test/b.png)", "![](https://a.test/a.png)"], lines[..4]);
        Assert.Equal(5, lines.Length);
        Assert.EndsWith(".jpg)", lines[4]);
        Assert.Equal([4, 5, 6], await Stored(InBrackets(lines[4])));
    }

    // ---- 写进正文 ----

    [Theory]
    [InlineData("上一行下一行", 3, 0, "\n图\n", 2)]
    [InlineData("", 0, 0, "图", 1)]
    [InlineData("上\r下", 2, 0, "图\n", 1)]
    [InlineData("上\r下", 1, 0, "\n图", 2)]
    [InlineData("前删掉后", 1, 2, "\n图\n", 2)]
    [InlineData("全部换掉", 0, 4, "图", 1)]
    public void PicturesGetLinesOfTheirOwn(string content, int start, int length, string expected, int caret) => Assert.Equal((expected, caret), Paste.OnOwnLines(content, start, length, "图"));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(25, 16)]
    [InlineData(26, 17)]
    public void SwappingAnAddressKeepsTheCaretWhereItWas(int caret, int expected) =>
        Assert.Equal(("前![](粘贴图片/1.png)后![](https://a.test/X)", expected), Paste.Swap("前![](https://a.test/xxxx)后![](https://a.test/X)", caret, "https://a.test/xxxx", "粘贴图片/1.png"));

    /// <summary>两行，每个字宽 10、高 20：“一二”换行“三四”。</summary>
    [Theory]
    [InlineData(-5, -5, 0)]
    [InlineData(4, 10, 0)]
    [InlineData(6, 10, 1)]
    [InlineData(500, 10, 2)]
    [InlineData(4, 30, 3)]
    [InlineData(16, 30, 5)]
    [InlineData(0, 500, 5)]
    public void DroppedThingsGoWhereTheyAreDropped(double x, double y, int expected) =>
        Assert.Equal(expected, Paste.IndexAt("一二\r三四", x, y, i => i < 3 ? (0, 20, i * 10, i == 2 ? 20 : i * 10 + 10) : (20, 40, (i - 3) * 10, (i - 3) * 10 + 10)));

    // ---- 存图 ----

    [Fact]
    public async Task DownloadedPicturesGetShortNamesAndFailuresKeepTheAddress()
    {
        _format = ".jpg";
        Assert.Equal([1, 2, 3], await Stored(await _images.Download("https://a.test/a.png")));
        _format = null;
        Assert.Null(await _images.Download("https://a.test/a.png"));
        _web = _ => throw new HttpRequestException("offline");
        Assert.Null(await _images.Download("https://a.test/a.png"));
    }

    [Fact]
    public async Task PicturesAreDownloadedOneAtATime()
    {
        var running = 0;
        _web = _ =>
        {
            Assert.Equal(1, Interlocked.Increment(ref running));
            Thread.Sleep(5);
            Interlocked.Decrement(ref running);
            return [1];
        };
        var names = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => _images.Download($"https://a.test/{i}.png")));
        Assert.Equal(10, names.OfType<string>().Distinct().Count());
    }

    [Fact]
    public async Task AFailedWriteLeavesNothingBehind()
    {
        var done = new TaskCompletionSource();
        _images.Save(".png", async temporary =>
        {
            await File.WriteAllTextAsync(temporary, "一半");
            done.SetResult();
            throw new IOException("盘满了");
        });
        await done.Task;
        for (var i = 0; i < 300 && Directory.EnumerateFiles(_data.PastedImages).Any(); i++) await Task.Delay(10);
        Assert.Empty(Directory.EnumerateFiles(_data.PastedImages));
    }

    [Fact]
    public void TidyingKeepsWhatTheLastProjectionUsesAndWhatWasJustPasted()
    {
        _images.Tidy("", DateTime.UtcNow); // 还没有这个文件夹
        Directory.CreateDirectory(_data.PastedImages);
        foreach (var name in (string[])["20261101-1.png", "20261101-2.png", "20261101-3.jpg", ".20261101-4.png.tmp"])
        {
            File.WriteAllText(Path.Combine(_data.PastedImages, name), "x");
            File.SetLastWriteTimeUtc(Path.Combine(_data.PastedImages, name), DateTime.UtcNow.AddMinutes(-1));
        }
        File.WriteAllText(Path.Combine(_data.PastedImages, "20261129-1.png"), "x");
        _images.Tidy("**【数学】**\n![](粘贴图片/20261101-1.png)\n![](<粘贴图片/20261101-3.jpg>)", DateTime.UtcNow.AddSeconds(-30));
        Assert.Equal(["20261101-1.png", "20261101-3.jpg", "20261129-1.png"], Directory.EnumerateFiles(_data.PastedImages).Select(Path.GetFileName).Order());
    }

    [GeneratedRegex(@"^粘贴图片/[0-9]{8}-[0-9]+\.[a-z]+$")]
    private static partial Regex ShortName();
}
