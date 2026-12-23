using DJCat.Core.AppStore;
using DJCat.Core.Settings;

namespace DJCat.Core.Home;

public enum HomeCardSource { Default, Custom, Application }

/// <summary>主页上的一张卡片。<see cref="Key"/> 稳定不变，排序、托盘和自动任务都靠它认卡片。</summary>
public sealed record HomeCard(string Key, HomeCardSource Source, string Title, string Description, CardIcon Icon);

/// <summary>
/// 主页有哪些卡片、按什么顺序，以及对它们的改动；设置是唯一的来源，这里不另存一份。
/// 顺序里认不出的卡片（这个版本还没有的功能）留在原来的位置，不因为别的改动而丢。
/// </summary>
/// <param name="ready">这个版本已经有的 Default Home Card；其余的不出现。</param>
public sealed class HomeBoard
{
    public static readonly HomeCard[] Defaults =
    [
        Default("全屏投送", "FULL_SCREEN", "将信息以大字全屏展示"),
        Default("考试倒计时", "STOP_WATCH", "设定考试时长并全屏显示倒计时"),
        Default("全屏时钟", "SHIFTS", "全屏显示当前系统时间"),
        Default("定时播报", "MEGAPHONE", "设置每日定点语音播报时间或播放音频"),
        Default("自动任务", "HISTORY", "按时间或软件行为执行主页卡片和自定义动作"),
        Default("定时关机", "POWER_BUTTON", "设置指定时间提示或自动关闭计算机"),
    ];

    private readonly HomePageSettings _settings;
    private readonly HomeCard[] _ready;

    public HomeBoard(HomePageSettings settings, IReadOnlySet<string> ready)
    {
        (_settings, _ready) = (settings, [.. Defaults.Where(c => ready.Contains(c.Key))]);
        // 补上的 ID 要存下来，不然每次启动都是另一张卡片。
        CustomCards = CustomCard.ReadAll(settings.CustomCards.Value.Node());
        SaveCustomCards();
        Cards = Read();
        settings.CardOrder.Changed += _ => Refresh();
        settings.VisibleDefaultCards.Changed += _ => Refresh();
        settings.CustomCards.Changed += cards =>
        {
            CustomCards = CustomCard.ReadAll(cards.Node());
            Refresh();
        };
        settings.PinnedApplicationCards.Changed += _ =>
        {
            Refresh();
            // 刚固定的排在最后，位置要存下来。
            Arrange([.. Cards.Select(c => c.Key)]);
        };
    }

    public IReadOnlyList<HomeCard> Cards { get; private set; }
    public EquatableList<CustomCard> CustomCards { get; private set; }
    /// <summary>移除了、可以加回来的 Default Home Card。</summary>
    public IEnumerable<HomeCard> Removed => _ready.Where(c => !_settings.VisibleDefaultCards.Value.Contains(c.Key));
    public event Action? Changed;

    public CustomCard? Custom(string key) => CustomCards.FirstOrDefault(c => c.Key == key);
    public PinnedCard? Pinned(string key) => PinnedCard.ReadAll(_settings.PinnedApplicationCards.Value).FirstOrDefault(c => c.Key == key);

    /// <summary>主页上的卡片排成 <paramref name="keys"/> 这个顺序。</summary>
    public void Arrange(IReadOnlyList<string> keys)
    {
        var next = new Queue<string>(keys);
        var order = _settings.CardOrder.Value.Select(k => keys.Contains(k) ? next.Dequeue() : k).ToList();
        _settings.CardOrder.Value = new(order.Concat(next));
    }

    public void Restore(string key)
    {
        if (_settings.VisibleDefaultCards.Value.Contains(key)) return;
        _settings.VisibleDefaultCards.Value = new(_settings.VisibleDefaultCards.Value.Append(key));
        Arrange([.. Cards.Select(c => c.Key)]);
    }

    /// <summary>移除一张卡片；Custom Home Card 就是删掉，Application Home Card 是取消固定，应用还在。</summary>
    public void Remove(string key)
    {
        _settings.CardOrder.Value = new(_settings.CardOrder.Value.Where(k => k != key));
        _settings.VisibleDefaultCards.Value = new(_settings.VisibleDefaultCards.Value.Where(k => k != key));
        CustomCards = new(CustomCards.Where(c => c.Key != key));
        SaveCustomCards();
        if (Pinned(key) is not null) _settings.PinnedApplicationCards.Value = PinnedCard.WriteAll(PinnedCard.ReadAll(_settings.PinnedApplicationCards.Value).Where(c => c.Key != key));
    }

    /// <summary>新建，或者换掉 ID 相同的那一张。</summary>
    public void Save(CustomCard card)
    {
        var isNew = Custom(card.Key) is null;
        CustomCards = new(isNew ? CustomCards.Append(card) : CustomCards.Select(c => c.Id == card.Id ? card : c));
        SaveCustomCards();
        if (isNew) Arrange([.. Cards.Select(c => c.Key)]);
    }

    private void SaveCustomCards() => _settings.CustomCards.Value = new(CustomCard.WriteAll(CustomCards).ToJsonString());

    /// <summary>重新读一遍卡片；应用的图片下回来以后也要调，设置没变，图标变了。</summary>
    public void Refresh()
    {
        var cards = Read();
        if (Cards.SequenceEqual(cards)) return;
        Cards = cards;
        Changed?.Invoke();
    }

    private HomeCard[] Read()
    {
        var cards = _ready.Where(c => _settings.VisibleDefaultCards.Value.Contains(c.Key))
            .Concat(CustomCards.Select(c => new HomeCard(c.Key, HomeCardSource.Custom, c.Title, c.Description, c.Icon)))
            .Concat(PinnedCard.ReadAll(_settings.PinnedApplicationCards.Value).Select(c => new HomeCard(c.Key, HomeCardSource.Application, c.Title, c.Description, new(IconLibrary.Fallback, File.Exists(c.IconPath) ? c.IconPath : null)))).ToList();
        var order = _settings.CardOrder.Value.Distinct().ToList();
        return [.. cards.OrderBy(c => order.IndexOf(c.Key) is >= 0 and var i ? i : int.MaxValue)];
    }

    private static HomeCard Default(string name, string icon, string description) => new(name, HomeCardSource.Default, name, description, new(icon));
}
