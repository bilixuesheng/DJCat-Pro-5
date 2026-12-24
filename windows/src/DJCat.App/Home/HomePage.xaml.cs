using DJCat.App.Shell;
using DJCat.Core.AppStore;
using DJCat.Core.Home;
using DJCat.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Home;

/// <summary>主页：横幅和常用功能卡片。卡片有哪些、怎么排在 <see cref="HomeBoard"/> 里，这里只画和编辑。</summary>
public sealed partial class HomePage : Page, IReleasable
{
    private readonly HomeBoard _board = App.Services.Board;
    private readonly CardRunner _runner = App.Services.Runner;
    private readonly StoreSession _store = App.Services.Store;
    private readonly string _icons = App.Services.Folder.HomeCardIcons;
    private readonly Bindings _bindings = new();
    private bool _isEditing;

    public HomePage()
    {
        var banner = App.Services.Settings.Banner;
        InitializeComponent();
        AddIcon.Glyph = IconLibrary.Glyph("ADD");
        EditIcon.Glyph = IconLibrary.Glyph("EDIT");
        BannerHost.Children.Add(new Banner(banner, _bindings));
        _bindings.Follow(banner.ShowBanner, on => (BannerHost.Visibility, PlainTitle.Visibility) = on ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible));
        Cards.Sorted += () => _board.Arrange(Cards.Items.Cast<HomeCardView>().Select(v => v.Card.Key).ToArray());
        _board.Changed += Refresh;
        Refresh();
    }

    bool IReleasable.CanRelease => true;

    public void Dispose()
    {
        _board.Changed -= Refresh;
        _bindings.Dispose();
    }

    /// <summary>点了一张 Default Home Card。</summary>
    internal event Action<string>? Opened;

    private void Refresh()
    {
        // 没变的卡片接着用，变了的重建。
        var views = Cards.Items.Cast<HomeCardView>().ToDictionary(v => v.Card);
        Cards.SetItems([.. _board.Cards.Select(c => views.GetValueOrDefault(c) ?? Create(c))]);
    }

    private HomeCardView Create(HomeCard card)
    {
        var view = new HomeCardView(card, _icons) { IsEditing = _isEditing };
        Cards.MakeDraggable(view, view.DragHandle);
        view.Clicked += Open;
        view.EditRequested += c => Edit(_board.Custom(c.Key));
        view.RemoveRequested += Remove;
        return view;
    }

    private async void Open(HomeCard card)
    {
        if (_board.Pinned(card.Key) is { } pinned) await _store.OpenPinned(pinned);
        else if (_board.Custom(card.Key) is not { } custom) Opened?.Invoke(card.Key);
        else if (!_runner.IsRunning(custom.Id) || await Dialogs.Ask(this, "卡片正在运行", "是否再运行一遍该卡片的动作？", "运行")) await _runner.Start(custom.Id);
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        _isEditing = !_isEditing;
        Hint.Visibility = AddButton.Visibility = _isEditing ? Visibility.Visible : Visibility.Collapsed;
        EditIcon.Glyph = IconLibrary.Glyph(_isEditing ? "ACCEPT" : "EDIT");
        var name = _isEditing ? "完成调整" : "调整卡片顺序";
        AutomationProperties.SetName(EditButton, name);
        ToolTipService.SetToolTip(EditButton, name);
        foreach (var view in Cards.Items.Cast<HomeCardView>()) view.IsEditing = _isEditing;
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var defaults = new MenuFlyoutSubItem { Text = "默认", Icon = CardFace.Glyph("APPLICATION", 16) };
        foreach (var card in _board.Removed)
        {
            var item = new MenuFlyoutItem { Text = card.Title, Icon = CardFace.Glyph(card.Icon.Name, 16) };
            item.Click += (_, _) => _board.Restore(card.Key);
            defaults.Items.Add(item);
        }
        if (defaults.Items.Count == 0) defaults.Items.Add(new MenuFlyoutItem { Text = "已全部添加", Icon = CardFace.Glyph("INFO", 16), IsEnabled = false });
        var create = new MenuFlyoutItem { Text = "自定义", Icon = CardFace.Glyph("EDIT", 16) };
        create.Click += (_, _) => Edit(null);
        new MenuFlyout { Items = { defaults, create } }.ShowAt(AddButton);
    }

    private async void Edit(CustomCard? card)
    {
        CardForm form = null!;
        if (!await PagedDialog.Show(this, dialog => (form = new CardForm(dialog, card, _icons)).Page)) return;
        _board.Save(form.Card);
        if (card is not null && card.Icon != form.Card.Icon) DeletePicture(card.Icon);
    }

    private async void Remove(HomeCard card)
    {
        if (card.Source == HomeCardSource.Custom)
        {
            if (!await Dialogs.Ask(this, "删除主页卡片", $"确定删除“{card.Title}”吗？", "删除")) return;
            _runner.Cancel(_board.Custom(card.Key)?.Id ?? "");
        }
        _board.Remove(card.Key);
        if (card.Source == HomeCardSource.Custom) DeletePicture(card.Icon); // 应用的图片在缓存里，应用市场还要用
    }

    private void DeletePicture(CardIcon icon)
    {
        if (icon.PathIn(_icons) is not { } path) return;
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Core.Diagnostics.Log.Warn($"旧图标删不掉：{path}", e); }
    }
}
