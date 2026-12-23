using DJCat.App.Shell;
using DJCat.App.Timers;
using DJCat.Core.Settings;
using DJCat.Core.Time;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Globalization.NumberFormatting;

namespace DJCat.App.Preferences;

/// <summary>设置 › 时间：现在几点、网络校时和时间偏移。规则都在 <see cref="Clock"/> 和 <see cref="TimeSync"/> 里。</summary>
internal static class TimeCards
{
    public static void AddTo(SettingSection root, TimeSettings s, Clock clock, TimeSync sync) =>
        root.Add(new("时间", "DATE_TIME", "网络校时和对铃用的时间偏移"))
            .Cards(Current(s, clock))
            .Linked(
                Items.Toggle("GLOBE", "网络校时", "从时间服务器取标准时间，只校准电教猫自己用的时间，不改 Windows 时间", s.SyncEnabled),
                Items.Choice("WIFI", "时间服务器", "默认阿里云，同步不上时可以换一个试试", s.Server,
                    (TimeServer.Aliyun, "阿里云"), (TimeServer.Tencent, "腾讯云"), (TimeServer.NationalTimeService, "国家授时中心"), (TimeServer.Microsoft, "微软"), (TimeServer.Custom, "自定义")).When(s.SyncEnabled, on => on),
                Items.Text("EDIT", "自定义时间服务器", "填写时间服务器的域名或 IP 地址", s.CustomServer, "ntp.example.com").When(s.SyncEnabled, on => on).When(s.Server, server => server == TimeServer.Custom),
                Status(clock, sync).When(s.SyncEnabled, on => on))
            .Linked(
                Items.Toggle("RINGER", "时间偏移", "对齐学校铃声：定时任务按校准时间加上偏移执行，全屏时钟不受影响", s.OffsetEnabled),
                Offset(s, clock).When(s.OffsetEnabled, on => on),
                Items.Toggle("UPDATE", "每天自动偏移", "铃声的钟每天走快或走慢时，让偏移每天自动变化", s.DailyDriftEnabled).When(s.OffsetEnabled, on => on),
                Seconds("CALENDAR", "每天偏移", "每过一天，偏移自动加上这个数，负数就往负的方向走", 1, () => s.DailyDrift.Value, value => s.DailyDrift.Value = value,
                    (bindings, refresh) => bindings.Watch(s.DailyDrift, _ => refresh())).When(s.OffsetEnabled, on => on).When(s.DailyDriftEnabled, on => on),
                Exemptions(s).When(s.OffsetEnabled, on => on));

    /// <summary>系统、校准、铃声三种时间并排，每个整秒刷新；没开的不显示。看不见的时候不走。</summary>
    private static SettingItem Current(TimeSettings s, Clock clock) => new("DATE_TIME", "当前时间", "每秒刷新，对铃时看这里", bindings =>
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        var (system, calibrated, bell) = (Add("系统时间"), Add("校准时间"), Add("铃声时间"));
        var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { if (Bindings.IsVisible(row)) Refresh(); };
        bindings.OnDispose(timer.Stop);
        bindings.Follow(s.SyncEnabled, on => Show(calibrated.Column, on));
        bindings.Follow(s.OffsetEnabled, on => Show(bell.Column, on));
        bindings.Watch(s.Offset, _ => Refresh());
        bindings.Shown += Refresh;
        row.Loaded += (_, _) => Refresh(); // 换页时先离开再回来，中间那一秒可能停了
        return row;

        (StackPanel Column, TimeText Time) Add(string name)
        {
            var time = new TimeText { HorizontalAlignment = HorizontalAlignment.Right };
            var column = new StackPanel { Children = { new TextBlock { Text = name, Style = (Style)Application.Current.Resources["CardCaptionStyle"], HorizontalAlignment = HorizontalAlignment.Right }, time } };
            row.Children.Add(column);
            return (column, time);
        }

        void Show(StackPanel column, bool on)
        {
            column.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        }

        void Refresh()
        {
            var now = clock.Now;
            DateTime[] times = [clock.SystemNow, now, clock.BellTime(now)];
            foreach (var (text, time) in new[] { system.Time, calibrated.Time, bell.Time }.Zip(times)) text.Text = time.ToString("HH:mm:ss");
            timer.Interval = Clock.UntilNextSecond(times);
            timer.Start();
        }
    });

    private static SettingItem Status(Clock clock, TimeSync sync) => new("SYNC", "同步状态", "", bindings =>
    {
        var button = new Button { Content = "立即同步" };
        button.Click += (_, _) => sync.Sync();
        Follow(bindings, sync, () => button.IsEnabled = !sync.State.Syncing);
        return button;
    })
    {
        Describe = (bindings, write) =>
        {
            Follow(bindings, sync, Write);
            bindings.Shown += Write; // 过了一天，“上次同步”要带上日期

            void Write() => write(sync.State.Describe(clock.Now));
        },
    };

    private static void Follow(Bindings bindings, TimeSync sync, Action changed)
    {
        changed();
        sync.StateChanged += changed;
        bindings.OnDispose(() => sync.StateChanged -= changed);
    }

    /// <summary>显示今天实际生效的偏移（含每天自动偏移累计的部分）；改它就以今天为新起点。</summary>
    private static SettingItem Offset(TimeSettings s, Clock clock) =>
        Seconds("HISTORY", "偏移", "铃声比标准时间晚几秒就填负几，早几秒就填几", 3, () => clock.OffsetOn(clock.Now), clock.SetOffset, (bindings, refresh) =>
        {
            bindings.Watch(s.Offset, _ => refresh());
            bindings.Watch(s.OffsetDate, _ => refresh());
            bindings.Watch(s.OffsetEnabled, _ => refresh());
            bindings.Watch(s.DailyDriftEnabled, _ => refresh());
            bindings.Watch(s.DailyDrift, _ => refresh());
            bindings.Shown += refresh;
            // 开着设置页过了零点，每天自动偏移就该加上一天。
            var midnight = DispatcherQueue.GetForCurrentThread().CreateTimer();
            midnight.IsRepeating = false;
            midnight.Tick += (_, _) => Wait();
            bindings.OnDispose(midnight.Stop);
            Wait();

            void Wait()
            {
                refresh();
                midnight.Interval = clock.Now.Date.AddDays(1) - clock.Now + TimeSpan.FromMilliseconds(2);
                midnight.Start();
            }
        });

    /// <summary>一个秒数。输完（回车、离开输入框、点上下箭头）才存：边打字边存的话，打到一半的数会让铃声时间来回跳，跳过去的任务会被补执行。</summary>
    /// <param name="watch">什么时候该重新读一次现在的值。</param>
    private static SettingItem Seconds(string icon, string title, string description, int decimals, Func<double> read, Action<double> save, Action<Bindings, Action> watch) => new(icon, title, description, bindings =>
    {
        var box = new NumberBox
        {
            MinWidth = 160, Minimum = -TimeSettings.Limit, Maximum = TimeSettings.Limit, SmallChange = 0.1, LargeChange = 1, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            NumberFormatter = new DecimalFormatter { IntegerDigits = 1, FractionDigits = 0, IsGrouped = false, NumberRounder = new IncrementNumberRounder { Increment = Math.Pow(10, -decimals) } },
        };
        AutomationProperties.SetName(box, title);
        Refresh();
        watch(bindings, Refresh);
        box.ValueChanged += (_, e) =>
        {
            var value = Math.Round(e.NewValue, decimals);
            if (double.IsNaN(value)) Refresh(); // 清空了：放回原来的数
            else if (value != read()) save(value);
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { box, new TextBlock { Text = "秒", VerticalAlignment = VerticalAlignment.Center } } };

        void Refresh() => box.Value = read();
    });

    private static SettingItem Exemptions(TimeSettings s) => new("REMOVE_FROM", "不偏移", "勾上的仍按校准时间执行", null)
    {
        Options = bindings =>
        {
            var boxes = ScheduledTaskKind.All.Select(kind => (Kind: kind, Box: new CheckBox { Content = kind.Name, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 36 })).ToArray();
            foreach (var (_, box) in boxes) box.Click += (_, _) => s.OffsetExemptions.Value = new(boxes.Where(b => b.Box.IsChecked is true).Select(b => b.Kind.Key));
            bindings.Follow(s.OffsetExemptions, exempt => { foreach (var (kind, box) in boxes) box.IsChecked = exempt.Contains(kind.Key); });
            return boxes.Select(b => b.Box);
        },
    };
}
