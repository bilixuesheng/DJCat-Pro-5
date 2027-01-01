using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static DJCat.Probe.ShellProbe;

namespace DJCat.Probe;

/// <summary>窗口是默认大小、设置是默认值时，每一页、每一级设置、每种对话框和展示窗口各截一张，给人看。</summary>
internal static class TourProbe
{
    // 设置的各级；上一级用“›”隔开。
    private static readonly string[] Sections = ["全屏投送", "全屏投送›背景", "全屏投送›AI 整理", "考试倒计时", "考试倒计时›背景", "全屏时钟", "全屏时钟›背景", "时间", "个性化", "个性化›外观", "个性化›字体", "个性化›主页横幅", "个性化›软件图标", "个性化›系统托盘", "应用", "应用›应用市场", "关于"];

    public static void Run(Target target, string shots)
    {
        using var server = new StoreServer(Directory.CreateTempSubdirectory().FullName);
        target.Server = StoreServer.Address;
        Directory.CreateDirectory(target.Data);
        var ui = new Ui(target, shots, "tour");
        var count = 0;
        Walk("Light", full: true);
        Walk("Dark", full: false);
        var log = target.Log();
        Check("日志里没有错误", !log.Contains("| ERROR"), log);

        void Walk(string theme, bool full)
        {
            if (File.Exists(target.SettingsFile)) File.Delete(target.SettingsFile);
            File.WriteAllText(target.SettingsFile, new JsonObject { ["Personalization"] = new JsonObject { ["ThemeMode"] = theme }, ["HomePage"] = new JsonObject { ["SchemaVersion"] = 3 } }.ToJsonString());
            ui.Start();
            Window("主页");
            if (full)
            {
                ui.Tap("调整卡片顺序", ControlType.Button);
                Window("主页-调整卡片");
                ui.Tap("新建主页卡片", ControlType.Button);
                Window("主页-新建菜单");
                ui.Tap("自定义", ControlType.MenuItem);
                Window("主页-新建卡片");
                ui.Tap("添加动作", ControlType.Button);
                Window("主页-添加动作");
                ui.Tap("直接启动程序", ControlType.MenuItem);
                Thread.Sleep(400);
                Window("主页-启动程序");
                Input.Key(VIRTUAL_KEY.VK_ESCAPE);
                Thread.Sleep(600);
                ui.Tap("选择图标", ControlType.Button);
                Window("主页-选择图标");
                for (var i = 0; i < 2; i++) // 先回到新建卡片，再关掉
                {
                    Input.Key(VIRTUAL_KEY.VK_ESCAPE);
                    Thread.Sleep(600);
                }
                ui.Tap("完成调整", ControlType.Button);
                ui.Scroll(100);
                Window("主页-下半");
            }

            ui.Tap("应用下载");
            Thread.Sleep(1500); // 图片
            if (full) Window("应用下载-已安装");
            ui.Tap("推荐");
            Window("应用下载-推荐");
            ui.Tap("全部应用");
            Window("应用下载-全部应用");
            Below("应用下载-全部应用");
            ui.Scroll(0);
            Go("画板");
            Window("应用下载-详情");
            ui.Tap("返回", ControlType.Button);
            if (full)
            {
                ui.Tap("特别鸣谢");
                Window("特别鸣谢");
                Below("特别鸣谢");
            }

            ui.Tap("设置");
            Window("设置");
            Below("设置");
            foreach (var section in full ? Sections : ["时间", "个性化›外观"])
            {
                var route = section.Split('›');
                foreach (var name in route) Go(name);
                Window($"设置-{string.Join('-', route)}");
                Below($"设置-{string.Join('-', route)}");
                ui.Tap("设置", ControlType.Button); // 面包屑
            }

            Thread.Sleep(700); // 换页时焦点回到主窗口，开着的菜单会跟着收起来
            var tray = TrayProbe.Open(target);
            Thread.Sleep(400);
            Save("托盘菜单", Screen.Capture());
            Input.Key(VIRTUAL_KEY.VK_ESCAPE);
            Target.Wait("菜单收起来", () => target.Windows().All(w => w.Handle != tray));
            ui.Bring();

            Card("全屏投送");
            ui.Tap("导入");
            ui.Tap("中午作业模板");
            Window("全屏投送");
            if (full)
            {
                ui.Tap("MarkdownBox");
                ui.Tap("OrganizeBox");
                Window("全屏投送-整理并投送");
                ui.Tap("AI 整理 Markdown", ControlType.Button);
                Thread.Sleep(500);
                Window("全屏投送-AI 整理");
                ui.Tap("取消", ControlType.Button);
                ui.Tap("OrganizeBox");
                Thread.Sleep(300);
            }
            ui.Tap("ProjectButton");
            Showing("投送", "投送窗口");

            Card("考试倒计时");
            Window("考试倒计时");
            if (full)
            {
                Go("倒计时时长：1时0分0秒");
                Window("考试倒计时-选时间");
                Input.Key(VIRTUAL_KEY.VK_ESCAPE);
                Thread.Sleep(400);
            }
            ui.Tap("开始倒计时");
            Showing("考试倒计时", "倒计时窗口");
            Card("全屏时钟");
            Showing("全屏时钟", "时钟窗口");

            Card("定时播报");
            if (full) Window("定时播报-没有任务");
            ui.Tap("添加播报任务", ControlType.Button);
            if (full)
            {
                Window("定时播报-添加");
                ui.Pick("播报类型", "Edge TTS（需要联网）");
                Thread.Sleep(3000); // 音色问回来，或者问不到
                ui.Wheel();
                Window("定时播报-添加-下半");
                Check("滚到底就停在底下，焦点不动", ui.Scrolled() > 90 && Ui.Focused == "播报类型", $"在 {ui.Scrolled():F1}%，焦点在“{Ui.Focused}”");
            }
            ui.Tap("确定", ControlType.Button);
            Window("定时播报");
            ui.Expand("未命名任务");
            Window("定时播报-展开");
            Below("定时播报-展开");

            Card("自动任务");
            if (full) Window("自动任务-没有任务");
            ui.Tap("添加自动任务", ControlType.Button);
            if (full)
            {
                Window("自动任务-添加");
                Below("自动任务-添加");
                ui.Pick("任务类型", "自定义");
                Window("自动任务-添加-自定义动作");
                ui.Pick("触发时机", "进程守护");
                Window("自动任务-添加-进程守护");
                ui.Pick("触发时机", "间隔时间");
                Window("自动任务-添加-间隔时间");
                ui.Pick("任务类型", "更换壁纸");
                ui.Pick("壁纸", "轮换");
                ui.Reveal("编辑轮换列表");
                Window("自动任务-添加-更换壁纸");
                ui.Tap("编辑轮换列表", ControlType.Button);
                Thread.Sleep(400);
                Window("自动任务-添加-轮换列表");
                Input.Key(VIRTUAL_KEY.VK_ESCAPE);
                Thread.Sleep(600);
                ui.Pick("任务类型", "已有卡片");
                ui.Pick("触发时机", "固定时间");
            }
            ui.Tap("保存", ControlType.Button);
            Window("自动任务");
            ui.Expand("未命名任务");
            Window("自动任务-展开");
            Below("自动任务-展开");

            Card("定时关机");
            if (full) Window("定时关机-没有任务");
            ui.Tap("添加关机任务", ControlType.Button);
            if (full)
            {
                Window("定时关机-添加");
                Below("定时关机-添加");
            }
            ui.Tap("确定", ControlType.Button);
            Window("定时关机");
            ui.Expand("未命名任务");
            Window("定时关机-展开");
            Below("定时关机-展开");
            target.Process.Kill();
            target.Process.WaitForExit();
        }

        void Card(string card)
        {
            ui.Tap("主页", ControlType.RadioButton);
            Go(card);
        }

        void Go(string button)
        {
            ui.Reveal(button);
            ui.Tap(button, ControlType.Button);
        }

        void Window(string name)
        {
            Thread.Sleep(700);
            var rect = target.Windows().First(w => w.Handle == ui.Window).Rect;
            Save(name, Screen.Capture().Crop(rect.left - 8, rect.top - 8, rect.right + 8, rect.bottom + 8));
        }

        // 一屏放不下的，滚到底再来一张。
        void Below(string name)
        {
            if (!ui.CanScroll) return;
            ui.Scroll(100);
            Window(name + "-下半");
        }

        // 一打开是全屏，再切成窗口化，最后关掉。
        void Showing(string title, string name)
        {
            var window = Target.Wait(name, () => target.Windows().FirstOrDefault(w => w.Title == title).Handle);
            Thread.Sleep(900);
            Save(name + "-全屏", Screen.Capture());
            Press("窗口化");
            Thread.Sleep(900);
            Save(name + "-窗口化", Screen.Capture());
            Press("关闭");
            Thread.Sleep(600);
            if (target.Windows().Any(w => w.Title == title))
            {
                Save(name + "-退出前询问", Screen.Capture());
                TimersProbe.Confirm(target, "关闭");
            }
            Target.Wait("回到主窗口", target.MainWindow);
            Thread.Sleep(600);

            void Press(string button)
            {
                var (x, y) = Ui.Center(Target.Find(window, button, ControlType.Button));
                Input.Click(x, y);
            }
        }

        void Save(string name, Shot shot) => shot.Save(Path.Combine(shots, $"tour-{++count:00}-{name}.png"));
    }
}
