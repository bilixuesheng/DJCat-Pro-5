using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Automation;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>展示窗口：全屏、窗口化、收起、恢复之间的过渡，拖动、缩放、滚动、点穿，以及手指按下多久看到反应。</summary>
internal static class DisplayProbe
{
    private const string Settings = """
        {"Personalization": {"ThemeMode": "Light", "ThemeColorPreset": "系统蓝"},
         "Broadcast": {"BackgroundMode": "纯色", "BackgroundColor": "#ff10c040"}, "HomePage": {"SchemaVersion": 3}}
        """;

    private readonly record struct Rect(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public (int X, int Y) Center => ((Left + Right) / 2, (Top + Bottom) / 2);
        public bool Near(Rect o, int by = 2) => Math.Abs(Left - o.Left) <= by && Math.Abs(Top - o.Top) <= by && Math.Abs(Right - o.Right) <= by && Math.Abs(Bottom - o.Bottom) <= by;
        public bool Inside(Rect o, int by) => Left >= o.Left - by && Top >= o.Top - by && Right <= o.Right + by && Bottom <= o.Bottom + by;
    }

    public static void Run(Target target, string shots)
    {
        Directory.CreateDirectory(target.Data);
        File.WriteAllText(target.SettingsFile, Settings);
        Console.WriteLine($"屏幕 {Screen.Width} × {Screen.Height}");
        using var desk = new Desk();
        target.Start();
        var main = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(3000); // 启动屏收起以后
        var card = Target.Find(main, "全屏投送", ControlType.Button).Current.BoundingRectangle;
        Input.Click((int)(card.Left + card.Width / 2), (int)(card.Top + card.Height / 2));
        var text = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"{i}. 今天的作业：语文练习册第 {i} 页，数学卷子订正，英语单词听写。"));
        Set(Target.Find(main, "TitleInput"), "今日作业");
        Set(Target.Find(main, "ContentInput"), text);
        Thread.Sleep(500);
        Screen.Capture().Save(Path.Combine(shots, "editor.png"));
        var project = Target.Find(main, "ProjectButton").Current.BoundingRectangle; // 真的点一下：经 Invoke 时程序里抛的错不进它的日志
        Input.Click((int)(project.Left + project.Width / 2), (int)(project.Top + project.Height / 2));
        var window = Target.Wait("投送窗口", () => target.Windows().FirstOrDefault(w => w.Title == "投送").Handle, 15);
        Thread.Sleep(1500);

        var full = Rest("full");
        var work = System.Windows.SystemParameters.WorkArea;
        Check("全屏铺满工作区", full.Near(new((int)work.Left, (int)work.Top, (int)work.Right, (int)work.Bottom)), $"{full}，工作区 {work}");

        // 按下到变样的时间：手指和鼠标各量几次。
        Latency("手指", Touch.Down, (x, y) => { Touch.Move(x, y - 200); Touch.Up(); });
        Latency("鼠标", (x, y) => { Input.Move(x, y); Input.Nudge(); Thread.Sleep(300); Input.Down(); }, SlideOff);

        // 全屏时手指拖动滚动正文。
        var before = Screen.Capture();
        Touch.Drag(full.Center.X, full.Center.Y + 150, full.Center.X, full.Center.Y - 150);
        Thread.Sleep(800);
        var after = Screen.Capture();
        after.Save(Path.Combine(shots, "scrolled.png"));
        Check("手指滚动正文", Differs(before, after) && Card(after).Near(full), $"{Card(after)}");

        var windowed = Transition("to-windowed", () => Click("窗口化"), full);
        Check("窗口化是一半大小", Math.Abs(windowed.Width - full.Width / 2) <= 3 && Math.Abs(windowed.Height - full.Height / 2) <= 3, $"{windowed}");
        Check("窗口化后外面点得穿", ClicksThrough(windowed.Left - 60, windowed.Center.Y));

        // 拖动：标题和正文都行，鼠标和手指都行。
        MouseDrag(windowed.Left + 100, windowed.Top + 40, windowed.Left + 40, windowed.Top + 10);
        var moved = Rest("dragged");
        Check("鼠标拖标题移动窗口", moved.Near(Shift(windowed, -60, -30), 3), $"{windowed} → {moved}");
        Touch.Drag(moved.Center.X, moved.Center.Y, moved.Center.X + 50, moved.Center.Y + 40);
        Thread.Sleep(500);
        var moved2 = Rest("dragged-touch");
        Check("手指拖正文移动窗口", moved2.Near(Shift(moved, 50, 40), 3), $"{moved} → {moved2}");
        Check("拖动后外面点得穿", ClicksThrough(moved2.Left - 60, moved2.Center.Y));

        MouseDrag(moved2.Right - 4, moved2.Bottom - 4, moved2.Right + 56, moved2.Bottom + 36);
        var resized = Rest("resized");
        Check("从右下角缩放", resized.Near(moved2 with { Right = moved2.Right + 60, Bottom = moved2.Bottom + 40 }, 3), $"{moved2} → {resized}");

        var button = Transition("collapse", () => Click("最小化"), resized);
        Check("收起成 60 的圆", Math.Abs(button.Width - 60 * Scale) <= 3 && Math.Abs(button.Height - 60 * Scale) <= 3, $"{button}");
        Check("圆外点得穿", ClicksThrough(button.Left + 3, button.Top + 3));
        MouseDrag(button.Center.X, button.Center.Y, button.Center.X - 200, button.Center.Y - 100);
        var movedButton = Rest("button-dragged");
        Check("悬浮按钮能拖", movedButton.Near(Shift(button, -200, -100), 3), $"{button} → {movedButton}");
        Check("拖完还在", target.Windows().Any(w => w.Handle == window));

        var restored = Transition("restore", () => Input.Click(movedButton.Center.X, movedButton.Center.Y), movedButton);
        Check("恢复到收起前的位置", restored.Near(resized, 3), $"{resized} → {restored}");
        var fullAgain = Transition("to-full", () => Click("全屏"), restored);
        Check("回到全屏", fullAgain.Near(full), $"{fullAgain}");
        var button2 = Transition("collapse-full", () => Click("最小化"), full);
        Transition("restore-full", () => Touch.Tap(button2.Center.X, button2.Center.Y), button2);

        Click("关闭");
        Thread.Sleep(700);
        Screen.Capture().Save(Path.Combine(shots, "close-confirm.png"));
        var confirm = target.Windows().Select(w => AutomationElement.FromHandle(w.Handle).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "确认关闭？"))).FirstOrDefault(e => e is not null);
        Check("关闭前先问", confirm is not null);
        var yes = target.Windows().SelectMany(w => AutomationElement.FromHandle(w.Handle).FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, "关闭"), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))).Cast<AutomationElement>())
            .MinBy(b => b.Current.BoundingRectangle.Bottom)!; // 确认框在角落按钮上面
        ((InvokePattern)yes.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Target.Wait("投送关掉", () => target.Windows().All(w => w.Title != "投送"));
        Target.Wait("回到主窗口", target.MainWindow);
        target.Process.Refresh();
        Console.WriteLine($"投送关掉后的内存：专用 {target.Process.PrivateMemorySize64 / 1048576.0:F1} MB");
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);
        Console.WriteLine(string.Join("\n", log.Split('\n').Where(l => l.Contains("窗口过渡"))));

        // 手机照片当背景：原样解开要 92 MB，只该解到屏幕那么大，关掉以后还回去。
        target.Process.Kill();
        target.Process.WaitForExit();
        var photo = Path.Combine(target.Data, "照片.jpg");
        using (var picture = new Bitmap(6000, 4000))
        {
            using (var paint = Graphics.FromImage(picture))
            {
                paint.Clear(Color.FromArgb(200, 40, 40));
                paint.FillRectangle(Brushes.RoyalBlue, 1500, 1000, 3000, 2000);
            }
            picture.Save(photo, ImageFormat.Jpeg);
        }
        File.WriteAllText(target.SettingsFile, $$"""{"FullscreenClock": {"BackgroundMode": "图片", "BackgroundImagePath": {{System.Text.Json.JsonSerializer.Serialize(photo)}}, "ConfirmBeforeClose": false}, "HomePage": {"SchemaVersion": 3} }""");
        target.Start();
        main = Target.Wait("主窗口", target.MainWindow, 30);
        Thread.Sleep(4000);
        var idle = Private();
        var clockCard = Target.Find(main, "全屏时钟", ControlType.Button).Current.BoundingRectangle;
        Input.Click((int)(clockCard.Left + clockCard.Width / 2), (int)(clockCard.Top + clockCard.Height / 2));
        window = Target.Wait("时钟窗口", () => target.Windows().FirstOrDefault(w => w.Title == "全屏时钟").Handle, 15);
        Thread.Sleep(3000);
        var pictured = Screen.Capture();
        pictured.Save(Path.Combine(shots, "photo.png"));
        var showing = Private();
        Check("照片铺满屏幕", pictured[8, 8] is { R: > 180, B: < 70 } && pictured[Screen.Width / 2, Screen.Height * 2 / 3 + 20] is { R: < 90, B: > 200 });
        Check("照片只解到屏幕那么大", showing - idle < 60, $"{idle} → {showing} MB");
        Click("关闭");
        Target.Wait("时钟关掉", () => target.Windows().All(w => w.Title != "全屏时钟"));
        Thread.Sleep(7000);
        var after2 = Private();
        Check("关掉时钟就还回去", after2 - idle < 25, $"{idle} → {showing} → {after2} MB");

        long Private()
        {
            target.Process.Refresh();
            return target.Process.PrivateMemorySize64 >> 20;
        }

        // 像手推着鼠标那样一路滑出按钮再松开。
        static void SlideOff(int x, int y)
        {
            for (var i = 1; i <= 20; i++)
            {
                Input.Move(x, y - 10 * i);
                Input.Nudge();
                Thread.Sleep(10);
            }
            Thread.Sleep(200);
            Input.Up();
        }

        Rect Rest(string name)
        {
            Thread.Sleep(300);
            var shot = Screen.Capture();
            shot.Save(Path.Combine(shots, name + ".png"));
            return Card(shot);
        }

        void Click(string name)
        {
            var at = Target.Find(window, name, ControlType.Button).Current.BoundingRectangle;
            Input.Click((int)(at.Left + at.Width / 2), (int)(at.Top + at.Height / 2));
        }

        bool ClicksThrough(int x, int y)
        {
            var clicks = desk.Clicks;
            Input.Click(x, y);
            Thread.Sleep(300);
            return desk.Clicks == clicks + 1;
        }

        // 录下一次切换，逐帧检查：卡片只往终点去，不回头、不断开、中间不露桌面。
        Rect Transition(string name, Action act, Rect from)
        {
            Input.Move(from.Left + 5, from.Top + from.Height / 3);
            Thread.Sleep(300);
            var recording = Recording.Of(act, 1200);
            recording.SaveSheet(Path.Combine(shots, name + ".png"));
            var to = Card(recording.Frames[^1].Shot);
            recording.Frames[^1].Shot.Save(Path.Combine(shots, name + "-end.png"));
            var boxes = recording.Frames.AsParallel().AsOrdered().Select(f => (f.Time, Box: Card(f.Shot), f.Shot)).ToList();
            var moving = boxes.Where(b => !b.Box.Near(from) && !b.Box.Near(to)).ToList();
            var starts = boxes.FirstOrDefault(b => !b.Box.Near(from)).Time;
            var ends = boxes.FirstOrDefault(b => b.Box.Near(to)).Time;
            Console.WriteLine($"{name}：点下后 {starts:F0} ms 开始动，{ends:F0} ms 到位，录到 {recording.Frames.Count} 帧，途中 {moving.Select(b => b.Box).Distinct().Count()} 种大小");
            var hull = new Rect(Math.Min(from.Left, to.Left), Math.Min(from.Top, to.Top), Math.Max(from.Right, to.Right), Math.Max(from.Bottom, to.Bottom));
            var growing = to.Width > from.Width;
            Rect? last = null;
            var problems = new List<string>();
            foreach (var (time, box, shot) in boxes)
            {
                if (box.Width <= 0)
                {
                    Bad("整张卡片不见了");
                    continue;
                }
                if (!box.Inside(hull, 3)) Bad($"跑到了路线外面 {box}");
                if (last is { } l && (growing ? box.Width < l.Width - 3 : box.Width > l.Width + 3)) Bad($"大小往回跳 {l} → {box}");
                var bare = 0;
                for (var i = 1; i < 20; i++)
                    for (var j = 1; j < 20; j++)
                    {
                        // 按钮大小的圆只看中间，四角本来就露着。
                        double u = 0.25 + i / 40.0, v = 0.25 + j / 40.0;
                        if (Desk.IsBare(shot[box.Left + (int)(box.Width * u), box.Top + (int)(box.Height * v)])) bare++;
                    }
                if (bare > 0) Bad($"卡片中间露出桌面 {bare} 处");
                last = box;

                void Bad(string what)
                {
                    if (problems.Count < 3) shot.Save(Path.Combine(shots, $"{name}-bad{problems.Count}.png"));
                    problems.Add($"{time:F0} ms {what}");
                }
            }
            Check($"{name} 途中没有闪", problems.Count == 0, $"{problems.Count} 处：{string.Join("；", problems.Take(5))}");
            Check($"{name} 途中有动画", moving.Select(b => b.Box).Distinct().Count() >= 2); // CI 的机器一帧要抓三十多毫秒
            Check($"{name} 用时合理", ends - starts is > 60 and < 900, $"{ends - starts:F0} ms");
            return to;
        }

        void Latency(string what, Action<int, int> down, Action<int, int> up)
        {
            var at = Target.Find(window, "编辑", ControlType.Button).Current.BoundingRectangle;
            int x = (int)(at.Left + 12), y = (int)(at.Top + 12);
            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                Input.Move(full.Left + 5, full.Top + 5);
                Thread.Sleep(500);
                if (what == "鼠标") { Input.Move(x, y); Input.Nudge(); Thread.Sleep(400); }
                var idle = Screen.Pixel(x, y);
                var clock = Stopwatch.StartNew();
                down(x, y);
                if (what == "鼠标") clock.Restart();
                while (Screen.Pixel(x, y) == idle && clock.ElapsedMilliseconds < 1000) { }
                times.Add(clock.Elapsed.TotalMilliseconds);
                Thread.Sleep(250);
                up(x, y);
            }
            Console.WriteLine($"{what}按下到按钮变样：{string.Join("、", times.Select(t => $"{t:F0}"))} ms");
            Check($"{what}按下很快看到反应", times.Order().ElementAt(2) < 150);
            Check("按住滑开不算点", target.Windows().Any(w => w.Handle == window));
        }
    }

    private static double Scale => System.Windows.SystemParameters.PrimaryScreenWidth is var w && w > 0 ? Screen.Width / w : 1;

    private static void Set(AutomationElement box, string text) => ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    private static Rect Shift(Rect r, int dx, int dy) => new(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy);

    private static void MouseDrag(int x, int y, int toX, int toY)
    {
        Input.Move(x, y);
        Input.Nudge();
        Thread.Sleep(100);
        Input.Down();
        for (var i = 1; i <= 20; i++)
        {
            Thread.Sleep(10);
            Input.Move(x + (toX - x) * i / 20, y + (toY - y) * i / 20);
        }
        Thread.Sleep(60);
        Input.Up();
        Input.Move(toX, toY);
    }

    private static bool Differs(Shot a, Shot b)
    {
        var changed = 0;
        for (var i = 0; i < a.Pixels.Length; i += 4) if (a.Pixels[i] != b.Pixels[i] || a.Pixels[i + 1] != b.Pixels[i + 1]) changed++;
        return changed > a.Pixels.Length / 4 / 200;
    }

    /// <summary>卡片的外框：不是桌面的像素从哪到哪。只看工作区，任务栏不算。</summary>
    private static Rect Card(Shot shot)
    {
        var (work, scale) = (System.Windows.SystemParameters.WorkArea, Scale);
        int x0 = (int)(work.Left * scale), x1 = (int)(work.Right * scale), y1 = (int)(work.Bottom * scale);
        int left = int.MaxValue, top = -1, right = -1, bottom = -1;
        for (var y = (int)(work.Top * scale); y < y1; y++)
        {
            // 每行从两头往里找，碰到卡片就停；中间不用看。
            var x = x0;
            while (x < x1 && Desk.IsDesk(shot[x, y])) x++;
            if (x == x1) continue;
            var end = x1;
            while (Desk.IsDesk(shot[end - 1, y])) end--;
            (left, right, bottom) = (Math.Min(left, x), Math.Max(right, end), y + 1);
            if (top < 0) top = y;
        }
        return right < 0 ? default : new(left, top, right, bottom);
    }
}
