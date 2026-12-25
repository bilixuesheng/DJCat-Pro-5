using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI.Text;

namespace DJCat.App.Timers;

/// <summary>
/// 一串时间，每个数字占一格，格宽是最宽的那个数字。比例字体里 1 比 0 窄，照原宽排的话，每走一秒整串都左右晃。
/// 行高和基线也自己定：系统给中文界面的行按微软雅黑的高度排，数字会偏上，大字号时差出三十多像素。
/// </summary>
/// <param name="gap">冒号两边各空多少，以字号为单位。</param>
internal sealed partial class TimeText : StackPanel
{
    // Segoe UI 的一行：数字的底线离行顶和行底多远，以字号为单位，加起来 1.33，与 Pro 5 的排法相同。别的字体也摆在这条线上。
    private const double Ascent = 1.079, Below = 0.251;
    private readonly FontWeight _weight;
    private readonly double _gap, _digit, _colon, _height; // 都以字号为单位
    private string _text = "";
    private double _size = 14;

    public TimeText(bool bold = false, double gap = 0)
    {
        (_weight, _gap) = (bold ? FontWeights.Bold : FontWeights.Normal, gap);
        Orientation = Orientation.Horizontal;
        _digit = "0123456789".Max(c => Measure(c).Width);
        (_colon, _height) = (Measure(':').Width, Measure('0').Height);

        Size Measure(char c)
        {
            var probe = new TextBlock { Text = c.ToString(), FontWeight = _weight, FontSize = 100, FontFamily = App.Services.Theme.Font, TextLineBounds = TextLineBounds.Tight };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new(probe.DesiredSize.Width / 100, probe.DesiredSize.Height / 100);
        }
    }

    /// <summary>形如 12:34:56；长度没变，冒号就还在原处。</summary>
    public string Text
    {
        get => _text;
        set
        {
            var (old, isNew) = (_text, value.Length != _text.Length);
            _text = value;
            if (isNew)
            {
                Children.Clear();
                foreach (var c in value) Children.Add(new TextBlock { Text = c.ToString(), FontWeight = _weight, TextAlignment = TextAlignment.Center, TextLineBounds = TextLineBounds.Tight });
                Size = _size;
            }
            else
            {
                for (var i = 0; i < value.Length; i++)
                    if (value[i] != old[i]) ((TextBlock)Children[i]).Text = value[i].ToString();
            }
            AutomationProperties.SetName(this, value);
        }
    }

    public double Size
    {
        get => _size;
        set
        {
            _size = value;
            for (var i = 0; i < Children.Count; i++)
            {
                var piece = (TextBlock)Children[i];
                piece.FontSize = value;
                var (width, side) = _text[i] == ':' ? (double.NaN, _gap * value) : (_digit * value, 0);
                (piece.Width, piece.Margin) = (width, new(side, (Ascent - _height) * value, side, Below * value));
            }
        }
    }

    /// <summary>字号为 1 时整串多宽。</summary>
    public double UnitWidth => _text.Sum(c => c == ':' ? _colon + 2 * _gap : _digit);

    // 面板本来不出现在辅助功能树里；读屏软件念整串，不一格一格念。
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(TimeText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override IList<AutomationPeer> GetChildrenCore() => [];
    }
}
