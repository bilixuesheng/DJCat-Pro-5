# 电教猫 Pro 6

用 C#、.NET 10 和 WinUI 3 重写的客户端。Pro 6 只是开发时的叫法：软件里和发出去的文件名都写「电教猫 Pro」「DJCat-Pro」，第几代看版本号；鸣谢里说 Pro 5 的几句指的就是 Pro 5，不改。为什么重写见 `docs/adr/0018-rewrite-client-in-winui.md`，领域术语见根目录 `CONTEXT.md`。功能、布局和流程与 Pro 5 相同；行为拿不准时以 `app/` 里的 Pro 5 为准，但不照搬它为了绕开 Qt 而做的事。

## 结构

| 项目 | 内容 |
|---|---|
| `src/DJCat.Core` | 不碰 Windows 和界面的规则：设置、配色、展示窗口的几何、主页卡片和 Home Action（`Home/`）、投送（`Projection/`）、正文（`Markdown/`）、校时和倒计时（`Time/`）、应用市场（`AppStore/`）、自动执行的任务（`Schedule/`）、托盘（`Tray/`）、在线语音（`Speech/`）、联网（`Network/`）、反弹窗拦截（`Compatibility/`）、数据目录和存储模式（`Storage/`）、日志和报错上报（`Diagnostics/`）。能在任何系统上测试 |
| `src/DJCat.Platform` | 不含 XAML 的 Windows 适配：单实例、托盘、展示窗口的舞台、执行 Home Action、换壁纸、播声音、从文件里取图标、打开和关闭别的程序。Win32 声明由 CsWin32 从 `NativeMethods.txt` 生成 |
| `src/DJCat.App` | WinUI 3 界面和组合根（`App.xaml.cs`） |
| `tests/DJCat.Core.Tests` | xUnit。`tests/golden/` 里的标准答案由同一文件夹里的 `generate_*.py` 跑 Pro 5 的代码得出 |
| `installer` | 安装包和打包脚本 `pack.ps1`（完整的压缩包、增量包、安装包） |
| `tools/ci` | CI 上的安装、更新和卸载（`try-install.ps1`） |
| `tools/DJCat.Probe` | 在 CI 的 Windows 上操作打包好的程序：截图、录下每次过渡逐帧检查、量按下到变样的时间。`measure` 量启动时间和内存，Pro 5 的 `djcat.exe` 也能量，不在每次的 CI 里跑；2026-12-25 两个版本的数字在 #133 |

版本号只写在 `VERSION`。

## 检查

在 `windows/` 下：`dotnet test tests/DJCat.Core.Tests`；`./check.sh` 在 Linux 上核对界面代码（WinUI 的 XAML 编译器只能在 Windows 上跑，它用 `tools/xamlstub.py` 生成等价声明）；真正的编译和探测看 `.github/workflows/windows.yml`，截图在 `shots-*` 产物里。

## 接着做

- **现在到哪了（2027-01-02）：** 功能都齐了，和 Pro 5 逐页对照过，第一个预览版 [6.0.0-pre.1](https://github.com/bilixuesheng/DJCat-Pro-5/releases/tag/v6.0.0-pre.1) 已经发了，只差转正（#134）。
- **还没在真机上试过的：** 触屏手感；喇叭真的出声（录好的、Edge 和系统语音）；UAC 点「否」；真的关机；把应用搬到另一块硬盘；选文件夹的对话框；手动装一遍 Setup.exe；服务端传到雨云；正式版和预览版同时有更新的提示；没装运行库的电脑；Win10 1809；希沃管家真的不再关换了产品名的窗口；装在 Program Files 里换产品名要过的 UAC；教室电脑和国内网络。作者试过哪项就从这里划掉。
- **做到哪了看 GitHub Issues。** 规格书是 [#106](https://github.com/bilixuesheng/DJCat-Pro-5/issues/106)，#107–#134 是拆开的任务，关掉的就是做完的。每个任务写着先要做完哪几个，从前置都做完的、编号最小的开始。开工前也看一眼有没有开着的 PR，上一批可能还没合并。
- **一次做一批。** 做完一两个任务就提交、推送、开一个 PR（写上 `Closes #…`），CI 全绿就合并，再把 `DJCat-Pro-win-x64` 产物的压缩包直接发给作者，附上 `https://nightly.link/bilixuesheng/DJCat-Pro-5/actions/artifacts/<产物编号>.zip`（GitHub 自己的产物链接他点开是 404），说清楚哪些没在真机上试过。作者不一定有空马上测，不用等，接着做下一批。没推送的提交会随云端容器一起消失，长的任务做到一半也先推。
- **每项功能连同探测一起做。** `tools/DJCat.Probe` 每种模式管一块（在 `Program.cs` 里登记，在 `windows.yml` 的矩阵里加一行）；CI 上看 `shots-*` 截图，不只看有没有报错。
- **发预览版要作者开口。** 改 `VERSION`，写 `release-notes/v<版本>.md`，合并进 main，`.github/workflows/preview.yml` 就从头编译、测试，发成 GitHub 上的预发布，再由 `try-preview.yml` 让更旧的版本自己更新上来；改了更新的代码，PR 里也对着最新的预览版跑它。Pro 5 里打开了「接收 C# 通道的更新」的人要等服务端搬过去才收得到：作者得在后台把服务端更新到 1.9.1 以上，并在「WinUI 预览版」页面填好雨云密钥（只在那里填，不要他发到对话里）；`https://api.djcatpro.top/app-store/client-preview` 还是 404 就是还没更新。宝塔脚本作者说不用管，别再提。
- **不做的：** Pro 5 开发人员选项里只为 Qt 准备的四项和「显示帧率」。
- **以后要补的小事：**
  - Pro 5 设置里「接收 C# 通道的更新」的两处说明还写着「电教猫 Pro 6」，该是「电教猫 Pro」（`app/view/pages/setting_page.py`），下次发 Pro 5 时顺便改。
  - `display` 探测 2027-01-01 和 01-02 在 windows-2025 上各有一次录不到全屏切窗口化的中间几帧。翻了十几次录像，每次投送的第一次切换都比后面的晚动几十毫秒，推断是合成器第一次画裁剪和阴影时停顿，已经改成等它画过再动（`Morph.Prepare`），日志里“准备”就是这段时间。再出现就说明不是它，接着查，不要只重跑。
  - 作者 2026-12-24 定的：6.0.0 之前，主窗口标题栏的默认标题写「电教猫 Pro Beta」，6.0.0 是「电教猫 Pro」：`Program.Title` 看版本号带不带后缀，不用手改。作者只说了标题栏，托盘提示、快捷方式、卸载入口和文件名用 `Program.Name`；用户自定义的标题照旧优先。
  - 同一天定的：版本号照 Pro 5 早期的写法，`6.0.0-pre.N` → `6.0.0-rc.N` → `6.0.0`。从比较版本到同步、打包、发布都认得 pre 早于 rc、rc 早于正式版；服务端从 1.9.1 起才认 rc，发第一个 rc 之前作者要在后台更新过。
  - 转正时仓库改名为 `DJCat-Pro`（作者同意了）：先发一版新旧名字都认的服务端（`server_update.py` 写死了仓库名），作者看过宝塔脚本再改；`Core/Update/Mirrors.cs` 里的地址和镜像用新名字试过再换。

## 规则

- **行为以 Pro 5 的代码为准，先从头读一遍再写**，不只对着样子还原，也不加它没有的按钮（考试倒计时没有最小化，只有投送能收成悬浮按钮和改大小）。发现 Pro 5 的 bug 就在这边修好，不带过来。
- **WinUI 自带的控件、材质、文字样式和过渡优先。** Pro 5 为了模仿系统而自己做的（设置页的推移动画、菜单展开、窗口背景材质、标题粗细……）不照抄，也不拿它的数值去改 WinUI 原生的（作者 2026-12-25 说的）；只有主页卡片的标题作者要加粗（12-27）。微软雅黑没有半粗，中文要粗写 `Bold`，`SemiBold` 看着和不粗一样；用系统样式的名字之前，先确认它在 `Microsoft.UI.Xaml.Controls.pri` 的 themeresources 里，只在 `generic.xaml` 里的（如 `NavigationBackButtonNormalStyle`）外面取不到，WinUI 不报错，悄悄给 Windows 10 1903 的老样式；页面布局觉得 Pro 5 排得不好可以改。系统没有的才自己做，用系统的部件拼：`SecondsTimePicker` 是带秒的时间选择器。
- **要等的事显示进度。** 都在主窗口里：页面上的进度环、右下角的通知，或 `Shell/MovingDialog`（切换存储模式：别的都停下，主窗口留着显示进度，搬完重新打开；规则在 `StorageSwitch`、`StorageMigration`，抄文件都走 `FolderCopy`）。
- **设置文件与 Pro 5 共用。** `AppSettings` 读写同一个 `UserConfig.json`：不认识的键原样留着，坏值用默认值，不改已有键的含义。重新装回 Pro 5 时设置还在。窗口位置存的是看得见的那一块，不含 Windows 藏起来的边。
- **展示窗口从不改变大小。** 投送、考试倒计时和全屏时钟各是一扇盖住整个屏幕的透明窗口，全屏、窗口化和悬浮按钮是里面同一张卡片的三种样子（`docs/adr/0019-one-stage-window.md`）。新的展示窗口从 `DisplayWindow` 派生，只给正文和按钮。
- **动画交给合成器。** 逐帧在界面线程上改位置或大小会把教室电脑的卡顿带回来；用 Composition 动画或 WinUI 自带的过渡。元素上的动画用 `UIElement.StartAnimation`，或者全用 `ElementCompositionPreview.GetElementVisual` 拿到的 Visual；同一个元素只能选一套，取过 Visual 或开过 `SetIsTranslationEnabled` 以后，`CenterPoint`、`Scale`、`Translation` 这些属性一碰就报错。要 `Compositor` 用 `CompositionTarget.GetCompositorForCurrentThread()`。
- **触控用控件自带的。** 不在页面里自己分辨点按、滑动和长按；要拖动的地方用 `Pointer*` 事件和 `CapturePointer`。
- **换页用 `Frame`。** 要留着的页面是带 `NavigationCacheMode="Required"` 的 `Page`，构造函数没有参数，长期对象从 `App.Services` 取；每次新建的内容（设置的一级、应用市场的一页）放进空的 `HostPage`，用 `frame.Show(内容, 过渡)`。同一个控件不能放进第二个 `HostPage`，会崩溃。
- **返回按钮只有标题栏左边那一个**，比侧边栏低一级的页面实现 `ILeveled` 就有，页面里不另放；鼠标侧键、Alt+← 和键盘的后退键也走它。
- **设置页由数据描述。** 有哪些 Setting Section、哪些卡片、什么条件下显示都写在 `Preferences/SettingTree.cs`；做完一项功能就把 Pro 5 对应的卡片加进去，没做完的不出现。
- **搜设置只给建议。** `SettingIndex` 按卡片标题找，`SettingsPage.Reveal` 过去、滚到看得见、描一圈边；不筛选页面，也不替人改设置。卡片写进设置树就搜得到。
- **设置里的预览用真的控件画**（`Preferences/Previews.cs`）：主窗口是 `MainLayout` 加真的 `HomePage`，展示窗口是 `DisplayFace`，托盘菜单是 `TrayMenu.Items`，再缩小。改了这些地方，预览自己跟着变，不另画一份。只有投送的正文照 Pro 5 画成几道横条。
- **启动屏（`Shell/Splash.xaml`）先出来，再建主页**，建好了淡出（`MainWindow.Start`）；窗口刚建好时还没有页面，被带去别的页面的就不再回主页。
- **主页有哪些卡片只问 `HomeBoard`。** 设置里认不出的卡片留着原来的位置。
- **拖动排序用 `Shell/SortPanel.cs`**，占哪个格子的规则在 `SortSlots`（与 Pro 5 相同）；**对话框里还要再选东西用 `Shell/PagedDialog.cs` 往里换一页**，WinUI 一次只许开一个对话框。
- **Markdown 只有一套读法。** `DJCat.Core/Markdown` 把正文读成一块一块的内容（与 GitHub 不同的四处见 `docs/adr/0015`），`DJCat.App/Markdown` 只管画，投送和更新日志共用。`tests/golden/markdown.json` 由 Pro 5 的解析器给出；比 Pro 5 读得好的几处写在 `ReadsBetterThanPro5`。图片能不能读只问 `ImageAddress`，网上的图只经 `ImageDownload`。
- **往正文里粘贴只走 `Projection/ContentPaster.cs`**（按钮、快捷键、右键菜单、拖入、「插入图片」），先看什么、贴成什么在 `DJCat.Core/Projection/Paste.cs`，网页和 Word 的 HTML 由 `RichText` 转成 Markdown（与 Pro 5 相同，标准答案在 `tests/golden/paste.json`）。图片经 `PastedImages` 存，正文只写短名字；一次粘贴是一步撤销。系统不让以管理员身份运行的程序收拖放，所以 `paste` 探测以普通用户启动。
- **AI 整理的规则在 `DJCat.Core/AI`**，接口和说法与 Pro 5 相同；边收边显示和光带只走 `Projection/LiveConversion.cs`，额度只经 `QuotaWatch` 问。光带 `Shell/BusyGlow.cs` 是合成器里的几张九宫格图片乘渐变，图片由 `tools/make_glow.py` 画出来，整理时界面线程不参与动画。
- **“现在几点”只问 `Clock`**，校准只由 `TimeSync` 做（与 Pro 5 相同，理由见 `docs/adr/0012`）；界面和调度都不直接取系统时间。走着的时间用 `Timers/TimeText.cs` 画，每个数字占一格，走秒不晃；它按 Segoe UI 的字高摆，中文字体的行框偏高，直接居中会歪。
- **到点的事只由 `Schedule/Scheduler.cs` 管**，它在主窗口之外一直跑，开没开过页面都准点；补多久、怎么不重复与 Pro 5 相同。三类任务的页面共用 `App/Schedule/TaskBoard`（列表、总开关、新建），各自只写一份 `TaskForm` 表单；任务的读写和校验在 `Core/Schedule` 的记录里，存法与 Pro 5 相同。
- **自动任务**：做事的是 `HomeTaskRunner`（同一条还在跑就跳过，退出时等它做完），间隔和补执行在 `IntervalTasks`，守护在 `ProcessGuard`，都与 Pro 5 相同（理由见 `docs/adr/0011`、`0013`），由 `App/Schedule/AutoTasks` 拼起来。从托盘退出先让守护放手，再做「电教猫关闭时」的任务，做完才走。
- **定时关机**：提醒、等一分钟、睡醒不补都在 `ShutdownRunner`；提醒每块屏幕上都有一份（`ShutdownHost`），在哪块上点都算。探测用环境变量 `DJCAT_SHUTDOWN` 换掉真正的关机程序。
- **选项的名字和下面的小字与 Pro 5 一字不差**，设置和各个表单都一样；排版可以重做，字不改（作者 2026-12-25 指出过改短的）。
- **新建和编辑的窗口先放最要紧的。** 默认窗口只有 800×450：标题和图标占一行，动作从菜单里选好种类直接填。任务表单的行和顺序照 Pro 5，不另加分组标题（作者 2026-12-25 问过为什么要加「播什么」）；Pro 5 没有的说明和悬停提示也不加。
- **托盘菜单有哪些行只由 `TrayRow.All` 决定**，真的菜单和设置里的预览都用 `TrayMenu.Items` 画。样子照 Pro 5（作者 2026-12-25 说原来那版不像）：一行高 28、图标 14，写在 `App.xaml` 的 `Tray*Style`；三个总开关写着「关闭」时图标都是暂停，写着「开启」时都是播放，不用系统菜单按手指大小排的那一套；背景是 WinUI 自带的薄亚克力（`Tray/ThinAcrylic.cs`）。菜单是 WinUI 自己的 `MenuFlyout`，从一扇只剩一个像素的透明窗口（`Display/Stage.cs`，关机提醒也用它）上弹出来。放进菜单的卡片只经 `TrayShortcuts` 改，跟着主页增减。软件图标和托盘图标是哪个文件只问 `AppIcons`，做成 Windows 图标用 `SystemIcon`（SVG 由 Direct2D 画）。
- **声音只经 `BroadcastQueue` 放**，一条接一条；`Speaker` 不出声时抛的说明直接给人看。Edge TTS 的协议在 `Speech/EdgeSpeech.cs`，移植自 edge-tts。
- **更新只有 `Core/Update/UpdateSession` 一处在做**：设置 › 关于最上面的更新卡片（`Preferences/UpdateCard.cs`）和主窗口的提示（`MainWindow.TellUpdate`）都只照它画。卡片开着时不另外提示，藏在托盘里时等打开再说。更新日志不写在卡片上，点「更新日志」单独弹出来（`UpdateNotes`，作者 2027-01-02 要的）。侧边栏「应用下载」和「设置」图标上的点表示里面有更新（`MainWindow.MarkUpdates`）；应用市场没打开过也要知道，所以装着应用时 `StoreSession.Start` 在启动后悄悄读一次目录，关掉「在应用程序启动时检查更新」就都不查。先从 GitHub 和镜像（`Mirrors`）拿清单（`ReleaseList`），只下变了的文件、没变的用硬链接，在 `UpdateFolder` 里拼成完整的一份；哪一步不成就改下整个的包（理由见 `docs/adr/0020`）。换文件夹交给与 Pro 5 共用的 `updater.exe`，`update` 探测真的下载、换掉、重启，也试换不了的情况。
- **反弹窗拦截的规则都在 `Compatibility/AntiPopupBlock.cs`**（与 Pro 5 相同，理由见 `docs/adr/0014`），设置里的卡片和提示在 `Preferences/AntiPopupBlockCards.cs`。改程序文件的产品名只由 `updater.exe` 做，先存盘再重启。到点换名、重装换掉了程序文件要写回伪装名，都在 `Program.Run` 里判断，那时 WinUI 都还没起来，启动时的自动任务不会跑两遍；交给更新器以后没改成的（`AntiPopupBlockRenaming` 记着）不再自己重启，改成请人点「立即恢复」：启动时就要重启的事都放在这一步，不放进 `App.Start`。
- **卸载靠每个版本都带着的 `updater.exe`**：更新会换掉整个目录，留不住安装包放的卸载程序，所以安装包不放，入口直接写 `updater.exe --uninstall`；从 Pro 5 更新上来的由 `UninstallEntry` 在启动时改过去。它删掉整个文件夹，所以安装包遇到已经有东西的文件夹会在里面单独建一个。`tools/ci/try-install.ps1` 在 CI 上真的装一遍发布过的 Pro 5，更新成这一版、用安装包盖过去，再卸载。
- **主窗口藏久了会整个关掉，下次打开重建**（`MemoryRelease` 管时机）。页面实现 `IReleasable`：里面有不能丢的内容时说不能关，`Dispose` 里断开对设置等长期对象的监听（经 `Bindings`）；忘了断开，内存就放不掉：用完的窗口和页面经 `Memory.LetGo` 登记，修剪之后还在的，日志里会点名是第几个，`data` 探测见到就算失败。长期活着的东西放在 `App.xaml.cs` 的 `Services` 里，不放在窗口上。
- **应用市场的状态都在 `StoreSession`**，页面没打开过也在；页面、主页和托盘只照它画、把点击交给它，不另记一份。界面是这边重新排的（作者 2026-12-27 让我按自己的想法来）：「已安装」「推荐」「全部应用」一排标签，各是一张整页，列表都是 `AppList`；广告只在「推荐」；不分页，一直往下滑，窗口越宽列越多；列表里只有「下载」和「更新」用主题色。换安装位置的流程在 `RelocationSession`，文件怎么搬、怎么撤回和收尾在 `Relocation`（与 Pro 5 相同，理由见 `docs/adr/0010`）。
- **不在代码里从 InfoBar、Button 这类控件派生**，拿一个来用。WinUI 认不出没有 XAML 的派生类，套样式时报错；非派生不可的，像 `PagedDialog` 那样自己指定 `Style`。
- **定时器只用 `Shell/Ticker.cs`**（过一会儿做一件事是 `Ticker.After`）。系统的 `DispatcherQueueTimer` 和回调互相拿着，.NET 的垃圾回收看不穿，回调用到的整页界面就放不掉；没人拿着的又会被回收、再也不响。凡是不属于界面控件的系统对象（`AppWindow`、`MediaPlayer`、合成器……）都一样：回调里不要再拿着它，用参数里给的那个，或者用完就断开。反过来，`LoadedImageSurface` 只交给画笔、自己不留着，图还没解码完就可能被回收，画面上就是空的：用着的一直放在字段里。
- **给人看的出错原因用 `e.Reason()`**，不用 `e.Message`：.NET 自己的说明只有英文，它换成 Windows 的说法。
- **随程序分发的第三方组件写进 `Assets/licenses.txt`**，加包时一起加。
- **图标用 Windows 自带的字体**（`FontIcon` 默认的那款），不搬 Pro 5 的。`IconLibrary` 按 Pro 5 的名字对到系统字形，主页卡片存的就是这些名字；新图标也从里面挑，Win11 的 Segoe Fluent Icons 和 Win10 的 Segoe MDL2 Assets 都要有（`fonts` 探测检查）。唯一的例外是 GitHub 的标志，字体在 `Assets/github.ttf`，经 `CardFace.FontOf` 用；代码里用 `PathIcon` 画它试过，画不出来。
- 主题色只经 `Shell/Theme.cs` 设置；界面用系统的 `Accent*` 和 `*FillColor*` 资源，不写死颜色。
- **字体也只经 `Shell/Theme.cs` 换**，用哪几款由 Core 的 `AppFont` 决定（西文在前、中文在后，规则同 Pro 5）。界面里不写字体名；文字样式用 `App.xaml` 里的 `TitleTextStyle`、`BodyTextStyle` 这几种，不用系统的 `*TextBlockStyle`，它们把字体写死了；对话框从 `AppDialog` 派生；每扇窗口最外面放一个 `UserControl` 交给 `Theme.Follow`。`fonts` 探测会拿当场换的和重新打开的逐个像素比。
- 取主题画笔写成 `App.xaml` 里的样式，不在代码里 `Application.Current.Resources["…Brush"]`：那样取到的是程序的深浅，不是窗口的。
