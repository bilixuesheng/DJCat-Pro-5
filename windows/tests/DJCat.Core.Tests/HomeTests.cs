using System.Text.Json.Nodes;
using DJCat.Core.Home;
using DJCat.Core.Settings;

namespace DJCat.Core.Tests;

public sealed class HomeTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly SettingsFile _file;
    private readonly HomePageSettings _settings;

    public HomeTests()
    {
        _file = new(_folder.File("UserConfig.json"));
        _settings = new AppSettings(_file, true).HomePage;
    }

    public void Dispose()
    {
        _file.Dispose();
        _folder.Dispose();
    }

    private HomeBoard Board(params string[] ready) => new(_settings, ready.Length == 0 ? HomePageSettings.DefaultCards.ToHashSet() : ready.ToHashSet());
    private static string[] Keys(HomeBoard board) => [.. board.Cards.Select(c => c.Key)];
    private static CustomCard Card(string id, string title = "卡片") => new(id, title, "", new("APPLICATION"), new([new("1", ActionKind.Delay)]));

    [Fact]
    public void CustomCardsAreReadLikePro5()
    {
        var golden = Golden.Load("home");
        var expected = golden["cards"]!.AsArray();
        var cards = CustomCard.WriteAll(CustomCard.ReadAll(golden["raw"]));
        // Pro 5 补的 ID 是随机的，标准答案里写成了 "?"。
        foreach (var (theirs, ours) in expected.Zip(cards))
        {
            foreach (var (a, b) in theirs!["actions"]!.AsArray().Prepend(theirs).Zip(ours!["actions"]!.AsArray().Prepend(ours)))
                if ((string?)a!["id"] == "?") b!["id"] = "?";
        }
        Assert.Equal(expected.ToJsonString(), cards.ToJsonString());
    }

    [Fact]
    public void ActionsAreCheckedLikePro5()
    {
        foreach (var item in Golden.Load("home")["problems"]!.AsArray())
            Assert.Equal((item!["action"]!.ToJsonString(), (string?)item["problem"]), (item["action"]!.ToJsonString(), HomeAction.Read(item["action"])!.Problem()));
    }

    [Fact]
    public void ArgumentsAreSplitLikePro5()
    {
        foreach (var item in Golden.Load("home")["arguments"]!.AsArray())
            Assert.Equal(item!["parts"]!.AsArray().Select(p => (string)p!), HomeAction.SplitArguments((string)item["text"]!));
    }

    [Fact]
    public void AnIconNeverPointsOutsideItsFolder()
    {
        Assert.Equal(Path.Combine("icons", "cat.png"), CardIcon.Read(JsonNode.Parse("""{"type": "file", "file": "..\\..\\cat.png"}""")).PathIn("icons"));
        Assert.Null(CardIcon.Read(JsonNode.Parse("""{"type": "file", "file": ".."}""")).PathIn("icons"));
        Assert.Null(new CardIcon("HOME").PathIn("icons"));
    }

    [Fact]
    public void CardsThisVersionDoesNotKnowKeepTheirPlaces()
    {
        _settings.CardOrder.Value = new(["app:1:0", "全屏投送", "定时播报", "app:2:0", "考试倒计时"]);
        var board = Board("全屏投送", "考试倒计时", "全屏时钟");
        Assert.Equal(["全屏投送", "考试倒计时", "全屏时钟"], Keys(board));
        board.Arrange(["全屏时钟", "考试倒计时", "全屏投送"]);
        Assert.Equal(["全屏时钟", "考试倒计时", "全屏投送"], Keys(board));
        Assert.Equal(["app:1:0", "全屏时钟", "定时播报", "app:2:0", "考试倒计时", "全屏投送"], _settings.CardOrder.Value);
    }

    [Fact]
    public void ARemovedDefaultCardComesBackAtTheEnd()
    {
        var board = Board();
        board.Save(Card("a"));
        board.Remove("全屏投送");
        Assert.Equal(["全屏投送"], board.Removed.Select(c => c.Key));
        Assert.DoesNotContain("全屏投送", Keys(board));
        board.Restore("全屏投送");
        Assert.Equal("全屏投送", Keys(board)[^1]);
        Assert.Equal("custom:a", Keys(board)[^2]);
        Assert.Empty(board.Removed);
    }

    [Fact]
    public void SavingACustomCardKeepsItsPlaceAndTellsOnce()
    {
        var board = Board();
        board.Save(Card("a"));
        board.Arrange([.. Keys(board).Reverse()]);
        var told = 0;
        board.Changed += () => told++;
        board.Save(Card("a", "改了名"));
        Assert.Equal((1, "改了名"), (told, board.Cards[0].Title));
        board.Save(Card("a", "改了名"));
        Assert.Equal(1, told);
        board.Remove("custom:a");
        Assert.Null(board.Custom("custom:a"));
        Assert.Equal(HomePageSettings.DefaultCards.Reverse(), Keys(board));
        Assert.Equal("[]", _settings.CustomCards.Value.Text);
    }

    [Fact]
    public void ACardWithoutAnIdGetsOneThatStays()
    {
        _settings.CustomCards.Value = new("""[{"title": "手写的", "actions": [{"type": "delay"}]}]""");
        var first = Keys(Board())[^1];
        Assert.Equal(first, Keys(Board())[^1]);
    }

    [Fact]
    public async Task ASequenceFollowsChangesMadeWhileItRuns()
    {
        HomeAction a = new("a", ActionKind.Delay), b = new("b", ActionKind.Url), c = new("c", ActionKind.Shell) { Target = "x" }, d = new("d", ActionKind.Path) { Target = "y" };
        IReadOnlyList<HomeAction>? actions = [a, b, c];
        List<string> ran = [];
        var failures = await ActionSequence.Run(() => actions, (action, _) =>
        {
            ran.Add(action.Id);
            if (action == a) actions = [d, a, b, c];
            if (action == c) throw new InvalidOperationException("坏了");
            return Task.FromResult<string?>(null);
        }, default);
        Assert.Equal(["a", "d", "c"], ran);
        Assert.Equal(["打开网页：请输入网页地址", "执行 Shell 命令：坏了"], failures);
    }

    [Fact]
    public async Task ASequenceStopsWhenCanceledOrItsCardIsGone()
    {
        using var cancel = new CancellationTokenSource();
        HomeAction a = new("a", ActionKind.Delay), b = new("b", ActionKind.Delay);
        var ran = 0;
        var failures = await ActionSequence.Run(() => [a, b], async (_, token) =>
        {
            ran++;
            cancel.Cancel();
            await Task.Delay(-1, token);
            return null;
        }, cancel.Token);
        Assert.Equal((1, 0), (ran, failures.Count));
        Assert.Empty(await ActionSequence.Run(() => null, (_, _) => throw new InvalidOperationException(), default));
    }

    [Fact]
    public void ACardTakesTheSlotItsCentreIsIn()
    {
        var slots = new SortSlots(649, 5, 210, 120, 10);
        Assert.Equal((2, 3, 380d), (slots.Columns, slots.Rows, slots.Height));
        Assert.Equal(3, new SortSlots(650, 5, 210, 120, 10).Columns);
        Assert.Equal((220d, 130d), (slots[3].X, slots[3].Y));
        Assert.Equal(3, slots.IndexAt(325, 190));
        Assert.Equal(-1, slots.IndexAt(215, 60)); // 缝隙
        Assert.Equal(-1, slots.IndexAt(325, 320)); // 最后一行空着的格子
        Assert.Equal(1, new SortSlots(100, 1, 210, 120, 10).Columns);
        Assert.Equal(0, new SortSlots(100, 0, 210, 120, 10).Height);
    }
}
