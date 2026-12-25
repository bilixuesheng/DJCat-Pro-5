using DJCat.Core.Schedule;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DJCat.App.Schedule;

/// <summary>Shutdown Prompt 在一块屏幕上的样子：压暗的底和中间的卡片。</summary>
public sealed partial class PromptView : UserControl
{
    internal PromptView(ShutdownPrompt prompt)
    {
        InitializeComponent();
        (TitleText.Text, MessageText.Text) = (prompt.Task.Title, prompt.Task.Message);
        SkipButton.Visibility = prompt.Task.CanSkip ? Visibility.Visible : Visibility.Collapsed;
        NowButton.Click += (_, _) => prompt.Answer(ShutdownAnswer.Now);
        WaitButton.Click += (_, _) => prompt.Answer(ShutdownAnswer.Wait);
        SkipButton.Click += (_, _) => prompt.Answer(ShutdownAnswer.Skip);
        KeyDown += (_, e) => { if (e.Key == VirtualKey.Escape) prompt.Answer(ShutdownAnswer.Wait); };
        Loaded += (_, _) => WaitButton.Focus(FocusState.Programmatic); // 正打着字时弹出来，敲到空格也不会关机
        Unloaded += (_, _) => prompt.Ticked -= Count;
        prompt.Ticked += Count;
        Count();

        void Count() => CountText.Text = $"{prompt.Remaining} 秒后将自动关机";
    }
}
