using DJCat.Core.Settings;
using DJCat.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置 › 个性化 › 字体。统一、西文、中文各存各的，换「字体模式」时不互相改。</summary>
internal static class FontCards
{
    public static void AddTo(SettingSection personalization, Services services)
    {
        var (mode, font) = (services.Settings.Personalization.AppFontMode, services.Font);
        personalization.Add(new SettingSection("字体", "FONT", "软件字体，可统一设置或中西文分开设置")).Own(bindings => Previews.MainWindow(services, bindings)).Linked(
            Items.Choice("FONT", "字体模式", "统一用一款字体，或中西文各用一款", mode, (FontMode.Single, "统一"), (FontMode.LatinAndCjk, "中西文分开")),
            Pick("字体", "软件显示文字所用的字体；选的字体没有汉字时，中文用默认字体", FontSlot.App).When(mode, m => m == FontMode.Single),
            Pick("西文字体", "字母、数字和英文符号，只能选不含汉字的字体", FontSlot.Latin).When(mode, m => m == FontMode.LatinAndCjk),
            Pick("中文字体", "汉字和中文标点，只能选含简体中文的字体", FontSlot.Cjk).When(mode, m => m == FontMode.LatinAndCjk));

        SettingItem Pick(string title, string description, FontSlot slot) => new("FONT", title, description, bindings =>
        {
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis };
            var button = new Button { Content = "选择" };
            AutomationProperties.SetName(button, $"选择{title}");
            bindings.Follow(font.Setting(slot), value => name.Text = font.Describe(value));
            button.Click += async (_, _) => await FontPicker.Show(button, $"选择{title}", font, slot);
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { name, button } };
        });
    }
}
