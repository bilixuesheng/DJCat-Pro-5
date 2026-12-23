# 电教猫 Pro 6

用 C#、.NET 10 和 WinUI 3 重写的客户端。为什么重写见 `docs/adr/0018-rewrite-client-in-winui.md`，领域术语见根目录 `CONTEXT.md`。功能、布局和流程与 Pro 5 相同；行为拿不准时以 `app/` 里的 Pro 5 为准，但不照搬它为了绕开 Qt 而做的事。

## 结构

| 项目 | 内容 |
|---|---|
| `src/DJCat.Core` | 不碰 Windows 和界面的规则：设置、配色、展示窗口的几何、主页卡片和 Home Action（`Home/`）、投送（`Projection/`）、正文（`Markdown/`）、校时和倒计时（`Time/`）、数据目录和存储模式（`Storage/`）、日志和报错上报（`Diagnostics/`）。能在任何系统上测试 |
| `src/DJCat.Platform` | 不含 XAML 的 Windows 适配：单实例、托盘、展示窗口的舞台、执行 Home Action、换壁纸、从文件里取图标。Win32 声明由 CsWin32 从 `NativeMethods.txt` 生成 |
| `src/DJCat.App` | WinUI 3 界面和组合根（`App.xaml.cs`） |
| `tests/DJCat.Core.Tests` | xUnit。`tests/golden/` 里的标准答案由同一文件夹里的 `generate_*.py` 跑 Pro 5 的代码得出 |
| `tools/DJCat.Probe` | 在 CI 的 Windows 上操作打包好的程序：截图、录下每次过渡逐帧检查、量按下到变样的时间 |

版本号只写在 `VERSION`。

## 检查

在 `windows/` 下：`dotnet test tests/DJCat.Core.Tests`；`./check.sh` 在 Linux 上核对界面代码（WinUI 的 XAML 编译器只能在 Windows 上跑，它用 `tools/xamlstub.py` 生成等价声明）；真正的编译和探测看 `.github/workflows/windows.yml`，截图在 `shots-*` 产物里。

## 规则

- **设置文件与 Pro 5 共用。** `AppSettings` 读写同一个 `UserConfig.json`：不认识的键原样留着，坏值用默认值，不改已有键的含义。重新装回 Pro 5 时设置还在。
- **展示窗口从不改变大小。** 投送、考试倒计时和全屏时钟各是一扇盖住整个屏幕的透明窗口，全屏、窗口化和悬浮按钮是里面同一张卡片的三种样子（`docs/adr/0019-one-stage-window.md`）。新的展示窗口从 `DisplayWindow` 派生，只给正文和按钮。
- **动画交给合成器。** 逐帧在界面线程上改位置或大小会把教室电脑的卡顿带回来；用 Composition 动画或 WinUI 自带的过渡。元素上的动画用 `UIElement.StartAnimation`，或者全用 `ElementCompositionPreview.GetElementVisual` 拿到的 Visual；同一个元素只能选一套，取过 Visual 或开过 `SetIsTranslationEnabled` 以后，`CenterPoint`、`Scale`、`Translation` 这些属性一碰就报错。要 `Compositor` 用 `CompositionTarget.GetCompositorForCurrentThread()`。
- **触控用控件自带的。** 不在页面里自己分辨点按、滑动和长按；要拖动的地方用 `Pointer*` 事件和 `CapturePointer`。
- **设置页由数据描述。** 有哪些 Setting Section、哪些卡片、什么条件下显示都写在 `Preferences/SettingTree.cs`；做完一项功能就把 Pro 5 对应的卡片加进去，没做完的不出现。
- **主页有哪些卡片只问 `HomeBoard`。** 做完一项功能，把它的 Default Home Card 加进 `App.xaml.cs` 里的那一组，没做完的不出现；设置里认不出的卡片留着原来的位置。
- **拖动排序用 `Shell/SortPanel.cs`**，占哪个格子的规则在 `SortSlots`（与 Pro 5 相同）；**对话框里还要再选东西用 `Shell/PagedDialog.cs` 往里换一页**，WinUI 一次只许开一个对话框。
- **Markdown 只有一套读法。** `DJCat.Core/Markdown` 把正文读成一块一块的内容（与 GitHub 不同的四处见 `docs/adr/0015`），`DJCat.App/Markdown` 只管画，投送和更新日志共用。`tests/golden/markdown.json` 由 Pro 5 的解析器给出；比 Pro 5 读得好的几处写在 `ReadsBetterThanPro5`。图片能不能读只问 `ImageAddress`，网上的图只经 `ImageDownload`。
- **“现在几点”只问 `Clock`**，校准只由 `TimeSync` 做（与 Pro 5 相同，理由见 `docs/adr/0012`）；界面和调度都不直接取系统时间。走着的时间用 `Timers/TimeText.cs` 画，每个数字占一格，走秒不晃。
- **主窗口藏久了会整个关掉，下次打开重建**（`MemoryRelease` 管时机）。页面实现 `IReleasable`：里面有不能丢的内容时说不能关，`Dispose` 里断开对设置等长期对象的监听（经 `Bindings`）；忘了断开，内存就放不掉。长期活着的东西放在 `App.xaml.cs` 的 `Services` 里，不放在窗口上。
- **随程序分发的第三方组件写进 `Assets/licenses.txt`**，加包时一起加。
- **图标用 Pro 5 的那一套。** `Assets/icons.ttf` 和 `IconLibrary` 由 `tools/make_icons.py` 生成，按名字取；主页卡片存的也是这些名字。
- 主题色只经 `Shell/Theme.cs` 设置；界面用系统的 `Accent*` 和 `*FillColor*` 资源，不写死颜色。
