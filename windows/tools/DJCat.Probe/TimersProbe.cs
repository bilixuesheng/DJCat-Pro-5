using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>设置 › 时间、全屏时钟和考试倒计时。</summary>
internal static partial class TimersProbe
{
    [GeneratedRegex(@"^\d\d:\d\d:\d\d$")]
    private static partial Regex Clockwise();

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, """{"Personalization": {"ThemeMode": "Light", "ThemeColorPreset": "系统蓝"}, "HomePage": {"SchemaVersion": 3}, "Software": {"Geometry": "300,60,1100,900"}}""");
        var ui = new Ui(target, shots, "timers");
        ui.Start();
        Settings(ui);

        ui.Tap("主页");
        ui.Tap("全屏时钟", ControlType.Button);
        var window = Open("全屏时钟");
        ui.Save("clock-full");
        var (full, before) = (Rect(window), Text(window));
        Check("时钟走着", Math.Abs((Moment(before) - DateTime.Now.TimeOfDay).TotalSeconds) < 5, $"{before}，系统时间 {DateTime.Now:HH:mm:ss}");
        Thread.Sleep(3000);
        Check("走秒时时间不挪位置", Rect(window) == full && Text(window) != before, $"{before} {full} → {Text(window)} {Rect(window)}");
        Check("时间在屏幕正中", Math.Abs(full.Left + full.Width / 2 - Screen.Width / 2.0) < 2 && full.Height > 150, $"{full}");
        // 数字的上下位置照 Pro 5 的算法：标题和时间按 1.33 倍字号占行高，剩下的空白分成四份，上面一份、中间一份、下面两份。
        double height = System.Windows.SystemParameters.WorkArea.Height, title = Math.Floor(height / 14), size = Math.Floor(height * 9 / 40);
        var baseline = 20 + (height - 40 - 1.33 * (title + size)) / 2 + 1.33 * title + 1.079 * size;
        var digits = Digits(new(0, 0, Screen.Width, height));
        Check("数字和 Pro 5 一样高低", Math.Abs(digits.Bottom - baseline) < 5, $"数字的底边在 {digits.Bottom}，应该在 {baseline:F0}");
        Press("窗口化");
        ui.Save("clock-windowed");
        Check("窗口化是一小条", Rect(window) is { Height: < 130, Width: < 570 }, $"{Rect(window)}");
        var close = Target.Find(window, "关闭", ControlType.Button).Current.BoundingRectangle; // 离卡片右边和下边各 12
        double cardTop = close.Bottom + 12 - 190, small = Math.Floor(190 * 9 / 20.0), line = 12 + (190 - 12 - 56 - 1.33 * small) / 2 + 1.079 * small;
        digits = Digits(new(close.Right + 14 - 600, cardTop + 2, 596, 130));
        Check("窗口化时数字也和 Pro 5 一样高低", Math.Abs(digits.Bottom - cardTop - line) < 4, $"数字的底边离卡片顶 {digits.Bottom - cardTop}，应该是 {line:F0}");
        Check("时钟不能最小化", Ui.Buttons(window) is var names && !names.Contains("最小化") && names.Contains("关闭"), string.Join(" ", names));
        Press("关闭");
        ui.Save("clock-close");
        Confirm(target, "关闭");
        Target.Wait("时钟关掉", () => target.Windows().All(w => w.Title != "全屏时钟"));
        Target.Wait("回到主窗口", target.MainWindow);

        ui.Tap("考试倒计时", ControlType.Button);
        Thread.Sleep(500);
        ui.Save("editor");
        Pick("1时0分0秒", 0, 0, 0, "picker");
        ui.Tap("开始倒计时");
        ui.Find("倒计时时长不能为 0，请先设置时长。");
        ui.Save("editor-zero");
        ui.Tap("确定");
        ui.Type("倒计时标题", "数学考试还剩");
        ui.Type("结束时标题", "请停止答题");
        // 手指往上推两格多一点，停下时正好是一格。
        OpenPicker("0时0分0秒");
        var (x, y) = Ui.Center(Column("分"));
        Touch.Drag(x, y + 40, x, y - 50);
        Thread.Sleep(900);
        ui.Save("picker-swiped");
        var swiped = Value("分");
        Check("手指能拨动，停在整格上", swiped is 1 or 2, $"{swiped}");
        Confirm(target, "取消");
        Thread.Sleep(500);
        Check("点 ✕ 不改", ui.Exists("倒计时时长：0时0分0秒"));
        Pick("0时0分0秒", 0, 0, 40);
        ui.Save("editor-filled");
        ui.Tap("开始倒计时");
        window = Open("考试倒计时");
        ui.Save("countdown-full");
        Check("和时钟在同一处", Rect(window) is var at && Math.Abs(at.Top - full.Top) < 2 && Math.Abs(at.Left - full.Left) < 2, $"时钟 {full}，倒计时 {at}");
        Check("标题是填的那个", Has(window, "数学考试还剩"));
        Touch.Tap(Screen.Width / 2, 200);
        ui.Save("countdown-controls");
        Click(window, "暂停或继续");
        Thread.Sleep(300);
        var paused = Text(window);
        ui.Save("countdown-paused");
        Thread.Sleep(2500);
        Check("暂停就不走", Text(window) == paused, $"{paused} → {Text(window)}");
        Click(window, "倒回10秒");
        Thread.Sleep(300);
        Check("倒回加十秒", Moment(Text(window)) - Moment(paused) == TimeSpan.FromSeconds(10), $"{paused} → {Text(window)}");
        Click(window, "暂停或继续");
        Thread.Sleep(1500);
        Check("继续走", Moment(Text(window)) < Moment(paused) + TimeSpan.FromSeconds(10));
        Click(window, "快进30秒");
        Click(window, "快进30秒");
        Thread.Sleep(500);
        ui.Save("countdown-end");
        Check("到时间换标题", Text(window) == "00:00:00" && Has(window, "请停止答题"), Text(window));
        Press("重置");
        ui.Save("countdown-reset");
        Confirm(target, "重置");
        Thread.Sleep(500);
        Check("重置后从头走", Moment(Text(window)).TotalSeconds is > 35 and <= 40 && Has(window, "数学考试还剩"), Text(window));
        Press("窗口化");
        ui.Save("countdown-windowed");
        close = Target.Find(window, "关闭", ControlType.Button).Current.BoundingRectangle;
        var windowed = Rect(window);
        var (right, bottom) = ((int)close.Right + 9, (int)close.Bottom + 9);
        Touch.Drag(right, bottom, right + 80, bottom + 60);
        Thread.Sleep(500);
        Check("拖右下角不改大小", Math.Abs(Rect(window).Width - windowed.Width) < 2 && Math.Abs(Rect(window).Height - windowed.Height) < 2, $"{windowed} → {Rect(window)}");
        Press("全屏");
        Press("关闭");
        Confirm(target, "关闭");
        Target.Wait("倒计时关掉", () => target.Windows().All(w => w.Title != "考试倒计时"));
        Target.Wait("回到主窗口", target.MainWindow);
        ui.Tap("考试倒计时", ControlType.Button);
        Thread.Sleep(500);
        Check("填的内容还在", ((ValuePattern)ui.Find("倒计时标题", ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern)).Current.Value == "数学考试还剩");
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);
        Console.WriteLine(string.Join("\n", log.Split('\n').Where(l => l.Contains("网络校时"))));

        AutomationElement Column(string unit) => Target.Wait($"“{unit}”那一列", () => target.Windows().Select(w => AutomationElement.FromHandle(w.Handle).FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, unit), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Spinner)))).FirstOrDefault(found => found is not null));

        double Value(string unit) => ((RangeValuePattern)Column(unit).GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;

        void OpenPicker(string now)
        {
            var button = ui.Find($"倒计时时长：{now}", ControlType.Button);
            ui.Tap($"倒计时时长：{now}", ControlType.Button);
            Target.Wait("时间选择器排好", () => !Column("时").Current.BoundingRectangle.IsEmpty);
            var (row, face) = (Middle(Column("时").Current.BoundingRectangle), Middle(button.Current.BoundingRectangle));
            Check("选中的那一行盖在按钮上", Math.Abs(row - face) < 6, $"那一行在 {row}，按钮在 {face}");
            Thread.Sleep(500);
            // 系统忙时打开，三列曾经是空的，停在错的数上。每一列选中的那一行都得有字。
            var screen = Screen.Capture();
            Check("三列都停在原来的数上", new[] { "时", "分", "秒" }.All(unit =>
            {
                var column = Column(unit).Current.BoundingRectangle;
                var (x, y) = ((int)(column.Left + column.Width / 2), (int)Middle(column));
                return ShellProbe.ColorCount(screen.Crop(x - 20, y - 10, x + 20, y + 10)) > 3;
            }) && $"{Value("时")}时{Value("分")}分{Value("秒")}秒" == now, $"{Value("时")}时{Value("分")}分{Value("秒")}秒");
        }

        void Pick(string now, int hours, int minutes, int seconds, string? shot = null)
        {
            OpenPicker(now);
            if (shot is not null) ui.Save(shot);
            foreach (var (unit, value) in new[] { ("时", hours), ("分", minutes), ("秒", seconds) }) ((RangeValuePattern)Column(unit).GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(value);
            Thread.Sleep(900);
            if (shot is not null) ui.Save(shot + "-set");
            Confirm(target, "确定");
            Thread.Sleep(500);
            Check("点 ✓ 就是选的时间", ui.Exists($"倒计时时长：{hours}时{minutes}分{seconds}秒"));
        }

        nint Open(string title)
        {
            var found = Target.Wait(title, () => target.Windows().FirstOrDefault(w => w.Title == title).Handle);
            Thread.Sleep(1200);
            Check($"{title}开着时主窗口让开", target.MainWindow() == 0);
            return found;
        }

        void Press(string name)
        {
            Click(window, name);
            Thread.Sleep(900);
        }
    }

    private static void Settings(Ui ui)
    {
        ui.Tap("设置");
        ui.Tap("时间", ControlType.Button);
        Thread.Sleep(3000); // 等第一次校时有结果
        ui.Save("settings");
        Check("说得出同步得怎么样", new[] { "上次同步", "同步失败", "正在同步", "未同步" }.Any(ui.Says));
        Check("只开着校时：两种时间", Times(ui.Window).Count == 2, string.Join(" ", Times(ui.Window)));
        var first = Times(ui.Window);
        Thread.Sleep(2100);
        Check("当前时间在走", Times(ui.Window)[0] != first[0], string.Join(" ", Times(ui.Window)));
        Flip("时间偏移");
        Target.Wait("时间偏移存盘", () => (bool?)ui.Saved("Time", "OffsetEnabled") is true);
        // 数字框里的输入框叫“偏移 最小值… 最大值…”。
        var box = Target.Wait("偏移的输入框", () => AutomationElement.FromHandle(ui.Window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>().FirstOrDefault(e => e.Current.Name.StartsWith("偏移")));
        ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue("-90.5");
        box.SetFocus();
        ui.Find("每天自动偏移", ControlType.Button).SetFocus(); // 离开输入框才存
        Target.Wait("偏移存盘", () => (double?)ui.Saved("Time", "Offset") is -90.5);
        Check("今天就是起点", (string?)ui.Saved("Time", "OffsetDate") == DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), $"{ui.Saved("Time", "OffsetDate")}");
        Flip("每天自动偏移");
        Flip("定时关机", ControlType.CheckBox);
        Target.Wait("不偏移存盘", () => ui.Saved("Time", "OffsetExemptions")?.ToJsonString() == "[\"shutdown\"]");
        Thread.Sleep(300);
        ui.Save("settings-offset");
        var times = Times(ui.Window).Select(Moment).ToList();
        Check("铃声时间晚 90.5 秒", times.Count == 3 && (times[1] - times[2]).TotalSeconds is 90 or 91, string.Join(" ", times));
        Flip("时间偏移"); // 后面的时钟看校准时间

        void Flip(string name, ControlType? type = null) => ((TogglePattern)ui.Find(name, type ?? ControlType.Button).GetCurrentPattern(TogglePattern.Pattern)).Toggle();
    }

    private static IEnumerable<AutomationElement> Clocks(nint window) => AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Where(e => Clockwise().IsMatch(e.Current.Name));

    private static List<string> Times(nint window) => [.. Clocks(window).Select(e => e.Current.Name)];

    private static string Text(nint window) => Times(window).FirstOrDefault("");

    private static System.Windows.Rect Rect(nint window) => Clocks(window).First().Current.BoundingRectangle;

    private static double Middle(System.Windows.Rect rect) => rect.Top + rect.Height / 2;

    /// <summary>黑底上最下面的那行大字占的地方，按画出来的像素量；角落按钮比它矮，不算。</summary>
    private static System.Windows.Rect Digits(System.Windows.Rect area)
    {
        var shot = Screen.Capture();
        var (top, found) = (-1, default(System.Windows.Rect));
        for (var y = (int)area.Top; y <= (int)area.Bottom; y++)
        {
            var isInk = y < (int)area.Bottom && Enumerable.Range((int)area.Left, (int)area.Width).Any(x => shot[x, y] is { R: > 200, G: > 200, B: > 200 });
            if (isInk && top < 0) top = y;
            if (isInk || top < 0) continue;
            if (y - top > 40) found = new(area.Left, top, area.Width, y - top);
            top = -1;
        }
        return found;
    }

    private static TimeSpan Moment(string text) => TimeSpan.ParseExact(text, "c", CultureInfo.InvariantCulture);

    private static bool Has(nint window, string text) => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, text)) is not null;

    private static void Click(nint window, string name)
    {
        var (x, y) = Ui.Center(Target.Find(window, name, ControlType.Button));
        Input.Click(x, y);
    }

    /// <summary>点确认框里的按钮：它在角落按钮上面。</summary>
    internal static void Confirm(Target target, string yes)
    {
        // 角落按钮也叫“关闭”：等确认框的「取消」出来了再找，不然会点到它上面去。
        var button = Target.Wait($"确认框里的“{yes}”", () => Buttons("取消").Count > 0 ? Buttons(yes).MinBy(b => b.Current.BoundingRectangle.Bottom) : null);
        Thread.Sleep(300); // 弹出来的动画自动化接口看不见，位置从头到尾都一样
        for (var last = default(System.Windows.Rect); last != button.Current.BoundingRectangle; Thread.Sleep(100)) last = button.Current.BoundingRectangle; // 还在弹出来
        var (x, y) = Ui.Center(button);
        Input.Click(x, y);

        List<AutomationElement> Buttons(string name) =>
            [.. target.Windows().SelectMany(w => AutomationElement.FromHandle(w.Handle).FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))).Cast<AutomationElement>())];
    }
}
