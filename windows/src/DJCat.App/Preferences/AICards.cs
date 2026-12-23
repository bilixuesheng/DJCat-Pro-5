using DJCat.App.Projection;
using DJCat.App.Shell;
using DJCat.Core.AI;
using DJCat.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Preferences;

/// <summary>设置 › 全屏投送 › AI 整理：Custom Markdown Style、Daily Quota 和 Machine Code。</summary>
internal static class AICards
{
    public static void AddTo(SettingSection projection, AIMarkdownSettings s) =>
        projection.Add(new("AI 整理", "EDIT", "整理风格、每日额度和机器码"))
            .Linked(
                Items.Toggle("EDIT", "自定义微调 Markdown 风格", $"根据偏好调整 AI 输出的 Markdown 格式，最多 {AIMarkdown.LongestStyle} 个字符", s.CustomStyleEnabled),
                SettingItem.Row(bindings => Style(bindings, s)).When(s.CustomStyleEnabled, on => on))
            .Cards(Daily(), new("FINGERPRINT", "当前注册机器码", "首次启动联网后由服务器分配，不包含原始硬件信息", bindings =>
            {
                var code = new TextBlock { IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Center };
                bindings.Follow(s.MachineCode, value => code.Text = value.Length > 0 ? value : "正在注册");
                return code;
            }));

    /// <summary>写风格的输入框。停手一会儿才存；写太长的截到上限，光标留在原处。</summary>
    private static StackPanel Style(Bindings bindings, AIMarkdownSettings s)
    {
        var count = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right };
        var box = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 150, MaxHeight = 320, Text = s.CustomStyle.Value,
            PlaceholderText = "所有关于值日的消息全部使用---与前面的任务分割开，然后使用**⚠️请值日人员到卫生区打扫⚠️**来写入值日内容。",
        };
        AutomationProperties.SetName(box, "自定义微调 Markdown 风格的内容");
        var save = DispatcherQueue.GetForCurrentThread().CreateTimer();
        (save.Interval, save.IsRepeating) = (TimeSpan.FromMilliseconds(400), false);
        save.Tick += (_, _) => Save();
        bindings.OnDispose(() => { if (save.IsRunning) Save(); });
        var cut = false;
        Changed();
        box.TextChanged += (_, _) =>
        {
            Changed();
            save.Start();
        };
        return new() { Spacing = 4, Children = { box, count } };

        void Changed()
        {
            if (box.Text.Length > AIMarkdown.LongestStyle)
            {
                var caret = Math.Min(box.SelectionStart, AIMarkdown.LongestStyle);
                cut = true;
                box.Text = box.Text[..AIMarkdown.LongestStyle]; // 改完还会再来一次，那次不算截过
                box.Select(caret, 0);
                return;
            }
            count.Text = $"{box.Text.Length} / {AIMarkdown.LongestStyle}" + (cut ? " · 已截去超出内容" : "");
            count.Style = (Style)Application.Current.Resources[cut ? "CriticalCaptionStyle" : "CardCaptionStyle"];
            cut = false;
        }

        void Save()
        {
            save.Stop();
            s.CustomStyle.Value = box.Text.ReplaceLineEndings("\n");
        }
    }

    private static SettingItem Daily()
    {
        Action<string>? describe = null;
        return new("HISTORY", "额度", "每天 0 点刷新", bindings =>
        {
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            QuotaWatch watch = null!;
            watch = new(() => Bindings.IsVisible(text), Refresh);
            text.Loaded += (_, _) => watch.Start();
            bindings.Shown += () => { if (text.IsLoaded) watch.Start(); };
            bindings.OnDispose(watch.Stop);
            text.Text = "正在查询";
            return text;

            void Refresh()
            {
                text.Text = watch.Quota is { } quota ? $"{quota.Remaining} / {quota.Limit}" : watch.Remaining;
                describe?.Invoke("每天 0 点刷新" + (watch.Quota is { HasPeak: true } ? $"；{Quota.PeakHours} 每次扣 2 次，其余时段扣 1 次" : ""));
            }
        }) { Describe = (_, write) => describe = write };
    }
}
