using DJCat.Core.AppStore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DJCat.App.Store;

/// <summary>应用的主按钮：平时写着能做什么，下载和安装时换成进度环，打开和卸载时底边走一条线。</summary>
public sealed partial class WorkButton : UserControl
{
    public WorkButton()
    {
        InitializeComponent();
        Face.Click += (_, _) => Clicked?.Invoke();
    }

    internal event Action? Clicked;

    /// <summary>总用主题色：详情页上它是最要紧的那个。列表里一排都是主题色就看不出哪些还没装。</summary>
    public bool IsLead { get; set; }

    /// <param name="isUpdate">下载的是更新，不是第一次装。</param>
    internal void Show(MainButton button, bool isUpdate)
    {
        var (downloading, installing) = (button.Work == AppWork.Downloading, button.Work == AppWork.Installing);
        // 下载时点它是取消；安装取消不了，点了没反应，但不变灰：灰底上看不清转圈。
        Face.IsEnabled = button.IsEnabled;
        var style = (Style)Application.Current.Resources[IsLead || button.IsInstalling ? "AccentButtonStyle" : "DefaultButtonStyle"];
        if (Face.Style != style) Face.Style = style;
        Label.Text = button.Text;
        Label.Visibility = Shown(!downloading && !installing);
        Progress.Visibility = Shown(downloading || installing);
        StopSquare.Visibility = Shown(downloading);
        Ring.IsIndeterminate = button.Percent is 0 or 100;
        Ring.Value = button.Percent;
        Ring.IsActive = downloading || installing;
        Line.Visibility = Shown(button.Work is AppWork.Launching or AppWork.Uninstalling);
        Line.IsIndeterminate = Line.Visibility == Visibility.Visible;
        var hint = downloading ? isUpdate ? "取消更新" : "取消下载" : installing ? "安装中" : null;
        ToolTipService.SetToolTip(Face, hint);
        AutomationProperties.SetName(Face, hint ?? button.Text);
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
