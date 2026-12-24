using DJCat.App.Shell;
using DJCat.Core.Diagnostics;
using DJCat.Core.Home;
using DJCat.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Home;

/// <summary>新建或编辑 Custom Home Card。</summary>
public sealed partial class CardForm : UserControl
{
    private readonly PagedDialog _dialog;
    private readonly string _icons;
    private readonly ActionList _actions;
    private readonly string _id;
    private CardIcon _icon;
    private IconImage? _picture; // 选了还没存的图片，保存时才写成文件

    internal CardForm(PagedDialog dialog, CustomCard? card, string icons)
    {
        (_dialog, _icons, _id, _icon) = (dialog, icons, card?.Id ?? HomeAction.NewId(), card?.Icon ?? new(IconLibrary.Fallback));
        InitializeComponent();
        (TitleBox.Text, DescriptionBox.Text) = (card?.Title ?? "", card?.Description ?? "");
        IconHost.Content = CardFace.Icon(_icon, icons, 40);
        IconButton.Content = CardFace.Labeled("PALETTE", "选择图标");
        ActionsHost.Content = _actions = new ActionList(dialog, card?.Actions ?? new(Enumerable.Repeat(new HomeAction(HomeAction.NewId(), ActionKind.Program), 1)));
        Page = new(card is null ? "新建主页卡片" : "编辑主页卡片", this, "保存", Commit);
    }

    internal DialogPage Page { get; }

    internal CustomCard Card => new(_id, TitleBox.Text.Trim(), DescriptionBox.Text.Trim(), _icon, new(_actions.Actions));

    private async Task<string?> Commit()
    {
        if (TitleBox.Text.Trim().Length == 0) return "请输入卡片标题";
        if (_actions.Problem() is { } problem) return problem;
        if (_picture is null) return null;
        var file = HomeAction.NewId() + ".png";
        try { await _picture.SavePng(Path.Combine(_icons, file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"无法保存图标图片: {e.Reason()}"; }
        (_icon, _picture) = (new(IconLibrary.Fallback, file), null);
        return null;
    }

    private void OnPickIcon(object sender, RoutedEventArgs e) => _dialog.Push(new IconPicker(_picture is null && _icon.File is null ? _icon.Name : IconLibrary.Fallback, choice =>
    {
        _picture = choice.Image;
        if (choice.Image is null) _icon = new(choice.Name);
        IconHost.Content = choice.Picture is null ? CardFace.Glyph(choice.Name, 40) : new Image { Source = choice.Picture, Width = 40, Height = 40 };
    }).Page);
}
