using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Home;

/// <summary>主页上的一张卡片。</summary>
public sealed partial class HomeCardView : UserControl
{
    internal HomeCardView(HomeCard card, string icons)
    {
        InitializeComponent();
        (EditIcon.Glyph, RemoveIcon.Glyph) = (IconLibrary.Glyph("EDIT"), IconLibrary.Glyph("DELETE"));
        Card = card;
        IconHost.Content = CardFace.Icon(card.Icon, icons, 18);
        (TitleText.Text, DescriptionText.Text) = (card.Title, card.Description);
        AutomationProperties.SetName(Face, card.Title);
        AutomationProperties.SetName(RemoveButton, "删除" + card.Title);
        EditButton.Visibility = card.Source == HomeCardSource.Custom ? Visibility.Visible : Visibility.Collapsed;
        // 放不下、显示成省略号的才需要浮出全文。
        foreach (var text in (TextBlock[])[TitleText, DescriptionText])
            text.IsTextTrimmedChanged += (_, _) => ToolTipService.SetToolTip(text, text.IsTextTrimmed ? text.Text : null);
        Face.Click += (_, _) => Clicked?.Invoke(Card);
        EditButton.Click += (_, _) => EditRequested?.Invoke(Card);
        RemoveButton.Click += (_, _) => RemoveRequested?.Invoke(Card);
    }

    internal HomeCard Card { get; }
    internal event Action<HomeCard>? Clicked, EditRequested, RemoveRequested;

    /// <summary>编辑时按住它拖动。</summary>
    internal UIElement DragHandle => Handle;

    internal bool IsEditing
    {
        set
        {
            Handle.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Face.IsTabStop = Face.IsHitTestVisible = !value;
            ToolSpace.Width = value ? Card.Source == HomeCardSource.Custom ? 66 : 28 : 0;
        }
    }
}
