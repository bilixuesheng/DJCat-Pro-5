using DJCat.App.Home;
using DJCat.App.Shell;
using DJCat.Core.Home;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>Setting Card 的内容：图标、标题、说明和右边的控件。标题放不下时省略，说明放不下时换行。底板由外面给。</summary>
public sealed partial class SettingCard : UserControl
{
    public SettingCard(string icon, string title, string description, FrameworkElement? side) : this(CardFace.Glyph(icon, 16), title, description, side) { }

    public SettingCard(FrameworkElement icon, string title, string description, FrameworkElement? side)
    {
        InitializeComponent();
        Icon.Content = icon;
        Label(title, description);
        Side.Content = side;
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        IsEnabledChanged += (_, _) => Icon.Opacity = TitleText.Opacity = DescriptionText.Opacity = IsEnabled ? 1 : 0.4; // 右边的控件自己会变灰
    }

    internal void Label(string title, string description) =>
        (TitleText.Text, DescriptionText.Text, DescriptionText.Visibility) = (title, description, description.Length > 0 ? Visibility.Visible : Visibility.Collapsed);

    /// <summary>表单里的一行：矮一点，一屏放得下更多项。</summary>
    internal SettingCard Compact()
    {
        (Line.MinHeight, Line.Padding) = (52, new(16, 8, 16, 8));
        return this;
    }

    /// <summary>进入下一级的一行。</summary>
    internal static Button Entry(SettingSection section, Action open)
    {
        var card = new SettingCard(CardFace.Glyph(section.Icon, 24), section.Title, section.Description, CardFace.Glyph("CHEVRON_RIGHT_MED", 12));
        card.TitleText.Style = (Style)Application.Current.Resources["BodyStrongTextStyle"];
        card.DescriptionText.ClearValue(TextBlock.ForegroundProperty);
        var button = new Button { Style = (Style)Application.Current.Resources["CardButtonStyle"], Content = card };
        AutomationProperties.SetName(button, section.Title);
        button.Click += (_, _) => open();
        return button;
    }

    internal static FrameworkElement For(SettingItem item, Bindings bindings)
    {
        var card = new SettingCard(item.Icon, item.Title, item.Description, item.Control?.Invoke(bindings));
        item.Describe?.Invoke(bindings, text => card.Label(item.Title, text));
        if (item.Details is null) return card;
        card.Margin = new(-16, 0, 0, 0); // 展开卡片的表头自带 16 的左边距，抵掉才和别的卡片对齐
        var expander = new Expander { Header = card, Content = item.Details(bindings), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(expander, item.Title);
        return expander;
    }
}
