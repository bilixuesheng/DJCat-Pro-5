# CLAUDE.md

DJCat Pro 5 的实现规则和架构约束。领域术语见 `CONTEXT.md`。

`windows/` 是用 C# 和 WinUI 3 重写的 Pro 6，规则见 `windows/CLAUDE.md`；下面写的都是 Pro 5（`app/`、`djcat.py`）和服务端（`server/`）。Pro 5 只修 bug，直到 Promotion。

## Relationships

- 一个 **Home Card** 只能属于 Default、Custom 或 Application 三种来源之一；排序列表可以混排，但执行规则不合并。
- **Application Home Card** 引用一个 Installed Application 的 Open Action 或 Application Preset；Application 被卸载或固定关系被移除后，相应主页和托盘入口同步失效。
- **Application Catalog** 与本机安装清单按稳定 Application ID 合并，形成界面使用的 `installed`、`update_available`、`installed_version` 和架构支持状态。
- **Admin Console** 维护四种互不替代的 Catalog Order；Application Preset 还按所属 Application 分组，任何服务端顺序都不直接覆盖本机 Home Card 排序。
- **Application Update** 与首次安装使用同一 Package 下载和安装链路；差别只在目标目录已有受 DJCat 管理的 Installed Application。是否提供 Application Update 只看版本号：服务端的 `manifest_revision` 在改名、改预设、改动作甚至换下载链接时都会递增，客户端用它判断要不要同步，而不是要不要重下。同版本、更高修订号的目录信息由 `ApplicationStore.syncInstalledMetadata()` 在目录加载的后台线程里原子改写进本机清单。
- **Application Install Location** 是全部 Installed Application 的根文件夹，由 `cfg.appInstallLocation` 决定：空值是默认的 `PROGRAM_DIR`，随 Storage Migration 走；自定义位置存绝对路径，不随它走。**Application Relocation** 在运行中整体搬动应用，全有或全无，进度在 **Relocation Toast** 上；理由见 `docs/adr/0010-application-install-location.md`。
- **Application Launch** 执行 Installed Application 的 Open Action；Application Store 的卡片和详情页共享同一后台运行状态，不创建第二个并发启动。
- **Projection** 的纯文本正文由 `QTextEdit` 渲染，Markdown 正文由 `MarkdownView(largeText=True)` 渲染；两者是同一 Projection 的互斥显示方式。
- Projection 编辑器的标题保存在 `cfg.broadcastTitle`，离开编辑器后仍保留；正文不作为编辑草稿持久化。
- **Projection Snapshot** 保存在 `cfg.lastBroadcast`；开始 Projection 时立即写入，关闭或返回编辑只清除活动状态，不删除可再次导入的内容。
- **Pasted Image** 存在 `PASTED_IMAGE_DIR`（App Data Directory 下的「粘贴图片」），正文里只写 `粘贴图片/…` 短名字，`MarkdownView` 相对 App Data Directory 找，所以随 Storage Migration 一起搬、正文不用改写。启动时 MainWindow 在后台删掉 Projection Snapshot 不再引用的；它不是 Cache，清除缓存不碰它。理由见 `docs/adr/0015-classroom-markdown-dialect.md`。
- **Installed Mode** 与 **Portable Mode** 共享相同的目录结构，Storage Migration 移动的是整个 App Data Directory，不是单独的设置文件。
- **Application Icon** 由个性化设置统一控制，管主窗口和启动页；**Tray Icon** 默认跟随它，也可在「系统托盘」里单独换图。Tray Menu 的"主页"入口跟随 Tray Icon：两者都跟随默认时保留原有的猫图标。
- **Tray Card Shortcut**、主页固定项和 Application Store 共享 `cfg.pinnedHomeCards` 中的稳定引用；图片缓存路径只是可更新的派生元数据。
- **Custom Home Card** 包含一个 Action Sequence；`ActionSequenceWorker` 每次执行前读取最新动作列表，同一动作 ID 在一次运行中至多执行一次。
- Custom Home Card 与 Custom 模式的 **Home Card Task** 共享 `ActionSequenceEditor` 和 Home Action 校验规则；两者只共享编辑与执行能力，不共享标题、图标或持久化对象。
- Broadcast Task、Home Card Task 与 Shutdown Task 持久化在 `cfg`；对应设置页只编辑规则，MainWindow 负责按时间匹配或分发 Application Lifecycle Event。
- **Scheduled Task** 按 **Bell Time** 匹配，即 **Calibrated Time** 加当天的 **Time Offset**；「不偏移」里勾上的种类按 Calibrated Time。**Fullscreen Clock** 只显示 Calibrated Time。**Time Sync** 和 Time Offset 互不依赖，Time Sync 也不改 Windows 时钟；理由见 `docs/adr/0012-djcat-time.md`。
- **Process Guard** 是 `trigger` 为 `guard` 的 Home Card Task，和其他自动任务存在同一个 `cfg.homeCardTasks` 里、共用 Task Master Switch 和各条的启用开关；定时匹配和 Application Lifecycle Event 都跳过它。理由见 `docs/adr/0011-process-guard.md`。
- **Interval Task** 是 `trigger` 为 `interval` 的 Home Card Task，**Wallpaper Task** 是 `mode` 为 `wallpaper` 的 Home Card Task，两者可以任意搭配（Process Guard 除外）。Interval Task 的到点只由起点和间隔决定，错过的由 Catch-up Run 补一次；它的起算时刻、执行到的到点和 Wallpaper Task 的 Current Wallpaper 按任务 ID 记在 `cfg.homeCardTaskState`，不写回任务列表。固定壁纸和 Wallpaper Rotation 各存各的；主页的「设置壁纸」Home Action 只设一张固定的图。理由见 `docs/adr/0013-interval-and-wallpaper-tasks.md`。
- Existing-card 模式的 **Home Card Task** 只保存稳定 Home Card key、用于失效提示的标题快照和打开／关闭动作；关闭只适用于 Default Home Card。Custom 模式直接拥有 Action Sequence，但不会创建 Custom Home Card。
- AI Markdown Conversion 使用 Machine Identity 领取和结算 Daily Quota；Machine Code 只是定位该身份的可见别名。带图的整理与纯文字扣点相同。
- AI Markdown Conversion 把正文里的图片换成 **Image Marker**、图片按编号随请求发给模型，模型输出里写了哪个标记那里就显示哪张原图；理由见 `docs/adr/0016-ai-markdown-sees-images.md`。Prompt Example 的图不发，发的是保存时写好的文字描述；理由见 `docs/adr/0017-prompt-example-images-as-text.md`。**RLHF 模式** 只挑选 Prompt Example，不训练模型。
- **Last Seen** 与 **IP Location** 一起改写：服务端收到某个 Machine Identity 的注册、查额度、整理或 Error Report 请求时记下时间和来源 IP 的属地，只存属地文字，不存 IP。客户端每次启动都向 `/register` 报到一次，已有 Machine Code 也一样；没报到成功（开机自启时网络常常还没通）就由 MainWindow 按 30 秒、1、2、5 分钟、之后每 10 分钟重试，直到成功或退出。
- Projection 编辑器中的"整理并投送"只在 Markdown 模式显示并独立记忆；它复用 AI Markdown Conversion，但启动恢复必须绕过整理流程并原样恢复 Projection Snapshot。已知剩余额度不够本次扣点时，按钮改为"投送（额度不足）"并按原文投送，勾选和配置都不动；查不到额度时照常整理，由服务端判断。
- **Error Report** 由服务端按 **Error Signature** 归并成组，每组按 Machine Identity 和日期各记一行次数；Machine Code 只是显示用的别名。
- **Daily Quota** 按 Machine Identity 取：有 **Quota Override** 用它，否则用 **Default Daily Quota**。Quota Override 只改上限，不碰当天已用的点数，也不改扣点规则。
- **Setting Section** 按 Setting Route 组成一棵树；根只有导航行和排在它们前面的反拦截提示，其他有子 Section 的节点可以在导航行之外放 Setting Card，但 Setting Preview 只在叶子上、每个至多一份，同一条 Route 上不重复（`tests/test_setting_sections.py` 检查）。Setting Suggestion 指向卡片及其 Route，不改变任何页面内容。
- **反弹窗拦截** 开着时把 `djcat.exe` 版本资源里的 ProductName 改成伪装产品名，躲开按产品名误判的「弹窗拦截 / 桌面管理」类软件；关着写回「电教猫 Pro 5」。它只改电教猫自身呈现，不碰任何第三方软件。界面里显示的标题仍是 `APP_NAME`／`cfg.windowTitle`，与版本资源无关。开关在根下的「反弹窗拦截」叶子 Section，反拦截提示是根 Section 的第一块内容，随根页滚动。理由见 `docs/adr/0014-anti-window-close-productname-disguise.md`。

## Ownership rules

**`cfg` 是客户端持久化设置的唯一来源。** 设置页、主页和托盘通过 `cfg.set(...)` 修改值；运行时对象不另建一份需要双向同步的配置副本。

Application Icon 的来源和本地路径由 `cfg.applicationIconSource` 与 `cfg.applicationIconPath` 持久化，Tray Icon 由 `cfg.trayIconSource` 与 `cfg.trayIconPath` 持久化，解析结果统一经 `app/common/application_icon.py` 缓存（`applicationIcon()`、`trayIcon()`、`trayHomeIcon()`）；自定义的托盘图片读不到时退回跟随。主页横幅与设置页的横幅预览共用一份解码后的原图；横幅按物理像素渲染缓存图再标上设备像素比，缓存键包含设备像素比。MainWindow 同步更新 QApplication 和主窗口图标，启动页直接复用主窗口图标；SystemTrayIcon 同时监听两组配置，同步更新系统托盘及已存在的"主页"菜单项，不重建菜单，也不要求重新启动。

Theme Color 由 `cfg.themeColorPreset` 决定：预设取 `THEME_COLOR_PRESETS` 里的颜色，"自定义"取 `cfg.customThemeColor`，统一经 `currentThemeColor()` 解析。`cfg.customThemeColor` 只存 Custom Theme Color，选预设时不得改写它；`cfg.hasCustomThemeColor` 表示它是否存在，旧配置在 `migrateConfig()` 里按当时是否选着"自定义"补上。选色框取消时什么都不变。自绘时，画在软件自己背景上的（进度线、卡片描边、横幅底色）用 QFluentWidgets 推导后的 `themeColor()`，深色主题下与标准控件一样提亮，罗小黑因此显示为白色；Floating Button 和 Corner Button 画在桌面或用户背景上，用原色 `qconfig.themeColor.value`。

**`app/common/app_font.py` 独占 App Font。** 设置存在 `cfg.appFontMode`、`cfg.appFont`、`cfg.latinFont` 和 `cfg.cjkFont`，三个字体各存各的，切换 Font Mode 不改写任何一个；值是字体名，或 `DEFAULT_FONT`、`SYSTEM_FONT`（只用于统一和西文那两档）。统一经 `appFontFamilies()` 解析成一串字体：西文在前、中文在后，末尾总补上默认中文字体（微软雅黑），选的字体没装时按默认，配置不改。Qt 给每个字按顺序取第一款含有它的字体，所以只分得出西文和中文两档：单给英文符号的字体会连字母一起抢走。

QFluentWidgets 的控件经样式表和 `getFont()` 用 `qconfig.fontFamilies`，普通 Qt 控件（主页横幅的"主页"、倒计时和时钟的标题、投送正文、Markdown 正文）不写字体、跟着 QApplication 字体；`applyAppFont()` 把两边设成同一串。`djcat.py` 的 `bindAppFont()` 在创建任何控件之前套用一次，之后跟着配置当场换。少了启动这一步，Qt 6 在 Windows 上把程序字体取成系统消息字体，用户把它换成只有西文的字体后，Qt 不走 Windows 的字体链接（SystemLink），按自己的候补列表找汉字，简体中文区域排第一的是宋体。「跟随系统」读的也是这个系统字体，Windows 里改了要下次启动才跟上。当场换的顺序固定：先改 `qconfig.fontFamilies` 和 QApplication 字体，再重新套用组件库样式表，最后从顶层窗口往下处理仍是旧那串的控件（程序字体的变化传不到自己设过字体的控件、挂着样式表的控件和它们的子控件，Qt 文档也说 QApplication::setFont 不要和样式表混用）：自己设过字体的只换家族，其余的 `setFont(QFont())` 重新从已换好的父控件继承，样式表定的字号粗细照旧；全部换完才发 `signalBus.appFontChanged`。不得改成对控件重新 `polish` 或 `unpolish`：在 Windows 上从这里调 `QStyle.polish`／`unpolish` 会访问冲突（CI 的 test-windows 崩过两次）。按字体量出尺寸或缓存了画面的地方接这个信号重算：主页和应用市场卡片的两行说明、广告文字、倒计时和时钟的字号、Tray Menu、Setting Preview；帧率标签在自己的 `FontChange` 里重算。`tests/test_app_font.py` 检查换完后除列表圆点外没有一个控件停在旧字体上。页面和 `pyqt_github_markdown` 不得在样式表里写 `font-family`，也不得用带字体名的 `QFont` 改正文字体；只改字号和粗细时用 `QFont()` 或控件自己的 `font()`。两处例外：代码块用等宽字体；Markdown 无序列表的圆点是渲染器生成的符号，`MarkdownView` 按渲染器给它的 `kind="bullet"` 固定用默认字体（Segoe UI 加微软雅黑），换了字体它的大小和高低也不变，有序列表的编号仍跟着正文。

`app/view/components/font_picker.py` 的字体选择弹窗用一个自绘的 `FontList` 画全部字体，每行用这款字体自己写名字（符号字体改用界面字体），理由与 `IconGrid` 相同；中文字体那一档只列含简体中文的字体；西文字体那一档只列不含简体中文的字体，「跟随系统」也只在系统字体不含汉字时列出，否则汉字也由西文字体显示、中文字体永远不起作用；竖排的 `@` 字体一律不列。字体列表的高度在 2 到 9 行之间伸缩、内容少时按内容高：主窗口最矮 400 px，卡片被压矮时由它让出高度，固定高度会压到示例文字和按钮上。

Corner Button 只有关闭按钮可能带细边，条件是主题色恰好是纯黑或纯白（接近的不算），边色与按钮反色、不看背景；纯白时图标和文字用黑色，纯黑纯白的悬停和按下用固定灰阶。这套配色统一经 `window_background.closeButtonColors()` 取，真实窗口和 Setting Preview 共用。细边在 `paintEvent` 里用一条圆角路径画完，不用样式表的 `border`：样式表把直边和圆弧分开画，半透明的边在接头处叠出亮点（`tests/test_theme_color.py` 检查）。Corner Button 从 QFluentWidgets 的样式表登记里注销，自己跟着主题和主题色重设样式；登记着的话，组件库每换一次主题或主题色就把它套回自己的按钮样式。

**`app/view/components/projection_content_edit.py` 拥有 Projection 编辑器的粘贴规则。** 「粘贴」按钮、Ctrl+V 和拖入都走 `pasteFrom()`，不另写一套；输入框 `setAcceptRichText(False)`，编辑器里看到的就是投送出来的。顺序固定：资源管理器复制的图片文件（复制的不是图片时只提示，不把 Qt 给的文件地址当文字贴）→ 网页／Word 图文（剪贴板里有文字时；浏览器「复制图片」只有 `<img>` 和图片本身时直接用图片，不去下载）→ 截图等图片本身 → 纯文字 → 什么都没有就提示。HTML 里没有图片、列表、表格或加粗斜体时 `htmlToMarkdown()` 返回 `None`、照纯文字贴：编辑器自己剪切粘贴、VS Code 和聊天软件复制的文字也带 HTML，转一遍只会把正文里的 Markdown 转义坏。图片一律经 `PastedImageStore` 存成 Pasted Image、每张各占一行；网页图片先插网址、后台一张一张下载（远程图片的 DNS 查询名额只有几个，同时开会当场失败），下好再按网址（大小写一致）换成短名字，粘贴后还没动过正文时换名并进那次粘贴的撤销步骤，下载失败留着网址；没勾 Markdown 时图片不插入、只提示，图文只贴文字。光标在哪贴在哪，有选中就替换，一次粘贴是一步撤销。网页／Word 图文由 `app/common/html_markdown.py` 的 `htmlToMarkdown()` 交给 `QTextDocument` 解析后逐段写成 Markdown：只留加粗、斜体、列表、表格和图片，标题写成加粗的一行，链接只留文字，删除线和分割线去掉；Word 用符号字体画的假项目符号（`·`、`Ø`…）和「1.」加空格写成真列表，贴着标点的加粗把标点挪到 `**` 外面（CommonMark 不认「**注意：**明天」），表格里的图片挪到表格后面；不用 `QTextDocument.toMarkdown()`，它按 80 列折行，而单个换行在投送里就是换行。`PastedImageStore` 当场定下名字（日期加序号），在后台写成同目录的 `.名字.tmp` 再改名，投送不会读到写了一半的图；刚粘贴完就投送时，`ImagePlaceholder` 看到这个临时文件就等它写完（最多 30 秒），不当成找不到；本机临时图（Word、QQ）和 `data:` 图片也存成 Pasted Image，网络共享路径不读。

**`app/common/install_location.py` 独占 Application Install Location 与 Application Relocation 的规则。** 其他模块用 `installLocation()` 取位置，不拿 `PROGRAM_DIR` 当安装位置。它管新位置能不能用（`targetProblem()`：程序目录和数据目录里面、与当前位置互相包含、磁盘根目录、网络位置都不行）、能不能写、提权（`grantUsersModify()` 以管理员身份运行 `icacls`，给 Users 组 `S-1-5-32-545` 授继承的"修改"；`Windows` 目录和 `Program Files`、`ProgramData`、`Users` 根目录不提权）、同名冲突、大小与空间、搬动与撤回、迁移记录的收尾，以及提交（`commitInstallLocation()` 一次存盘，搬过应用时按 Storage Migration 的规则改写 `cfg` 里落在旧位置下的绝对路径）。搬动先结束可执行文件在旧位置下的进程；同一个盘逐个改名，跨盘复制进 `.<名>.relocating-<token>` 再改名；任何一步失败都撤回到旧位置。配置里的位置已经是新位置就算提交了：`cfg.appRelocation` 只记旧位置、新位置、文件夹和 token，下次启动由 `recoverRelocation()` 据此收尾到其中一边，旧位置暂时不可用时留着记录下次再试。`relocationState()` 是唯一的进度状态：`RELOCATING` 期间 `applicationsBlocked()` 为真，ApplicationStore 拒绝安装、卸载和打开，应用市场按钮显示"迁移中"。

**`app/view/windows/application_relocation.py` 拥有更改 Application Install Location 的界面流程。** MainWindow 创建它，设置页的「更改」「重置」只发出 `installLocationChangeRequested(路径)`（空字符串为重置）。顺序固定：禁选位置 → 应用市场有进行中的操作就拒绝 → 当前位置不可用先确认 → 后台查写入权限 → 没权限时问是否提权（非空文件夹加一句已有文件也会开放修改；UAC 点「否」等于取消）→ 后台列应用、查冲突，跨盘才量大小和空间 → 没有应用直接改 → 确认框列出会被强制关闭的应用 → 再查一次应用市场是否空闲 → 写迁移记录、开始搬。确认之前任何一步都不碰进程。成功后先提交配置再在后台删旧文件；失败时 Relocation Toast 写明"应用仍在原位置"，不给「重试」。退出时不等待，下次启动 `recoverAtStartup()` 收尾。它不加载 Application Store 页面，只通过 `LazyAppStorePage.hasActiveOperations()` 询问。

**`app/platform/processes.py` 独占按目录查找和强制结束进程。** 判定一律是"可执行文件位于该目录下面"：应用市场判断应用是否在运行、卸载和 Application Update 替换文件前强制关闭应用、Application Relocation 开始前关闭旧位置里运行的程序、Client Update 交给更新器前关闭从 `APP_DIR` 运行的程序都用它。只是开着里面文件的别的程序不结束，由文件被占用的失败路径报告。电教猫以普通权限运行，结束不了以管理员身份运行的程序：`terminateProcessesUnder()` 返回结束后仍在的 `Survivor`，打不开（`OpenProcess` 拒绝访问）的标为 `elevated`，卸载、Application Update 和 Application Relocation 的"无法关闭"提示据此说明"以管理员身份运行"。Process Guard 用 `runningExecutables()` 判断程序在不在运行：只看当前登录会话里的进程；`ProcessIdToSessionId` 要 `PROCESS_QUERY_INFORMATION`，普通权限读不出提权进程的会话，读不出的当作同一会话（别的用户的进程连有限查询都打不开）。

**`app/platform/elevation.py` 独占以管理员身份启动程序。** `startElevated()` 用 ShellExecuteEx 的 `runas` 弹 UAC，UAC 里点「否」返回 `None`；它一直等到 UAC 有答复，只能在后台线程里调用。普通权限按进程 ID 打不开管理员进程，`ElevatedProcess` 靠 ShellExecuteEx 给的句柄提供 `poll`／`wait`／`kill`。Application Install Location 的 `grantUsersModify()`、Application Launch 和「启动程序」Home Action（主页卡片和 Home Card Task 共用）都经它，先按普通权限启动，报错误 740 才弹 UAC；Home Action 的 UAC 里没点「是」算这个动作失败，照常提示：自动任务会在没人时触发，不说的话没人知道它没执行。Process Guard 不弹 UAC，见 `docs/adr/0011-process-guard.md`。

**`app/common/process_guard.py` 独占 Process Guard 的规则。** MainWindow 创建 `ProcessGuard`，按 `cfg.homeCardTasks` 和 `cfg.homeCardTasksEnabled` 调 `setRules()`；开机静默启动时先 `holdLaunches(60)` 再 `start()`，60 秒内只看不拉，因为被守护的程序可能也在自启。检查在后台线程里每 3 秒一轮，连续两次没看到才拉起，放过程序自我重启的空档；按可执行文件完整路径认定，不弹 UAC。拉起后撑不过 30 秒、连续 6 次，或者拉起失败（文件不存在、错误 740 需要管理员权限、其他报错），这一条在本次运行内停止并发出 `stopped`：MainWindow 弹一次「自动任务执行失败」，并把 `stoppedReasons()` 交给自动任务页显示在卡片摘要里。没变的规则保留检查进度和停止状态；关掉的规则把停止原因留到重新打开为止，重新打开、关开总开关或换了程序、参数、工作目录都从头开始；同一个程序只守护列表里的第一条。新建对话框拒绝重复、非 `.exe` 和不存在的文件；行内编辑在输完（`editingFinished`）时才存，程序路径按同样的规则校验，不合格就退回原值，边打字边存的话，打到一半的路径会被当成新规则去拉起。`runningExecutables()` 列不出进程时返回 `None`，这一轮跳过，不能当成"都没在运行"。一次拉起从最后确认到 `Popen` 返回都握着 `_launchLock`，`shutdown()` 等它放开。从托盘点「退出」的那一刻、Qt 的 `commitDataRequest`（Windows 关机或注销）、定时关机真正执行时和 `_shutdownResources()` 都调 `shutdown()`，之后不再守护：先退出的程序被拉回来会拖住关机，"电教猫关闭时"的自动任务关掉的程序也不能被拉回来。Application Relocation 期间跳过 Application Install Location 下的程序；卸载和 Application Update 不另外避让，它们关掉程序后几毫秒内就换掉目录，赶不上二次确认，「确认卸载」框经 `guardedUnder()` 补一句守护会停止。

**`app/common/interval_tasks.py` 独占 Interval Task 的到点与 Catch-up Run。** MainWindow 的调度循环每轮调 `dueIntervalTasks()`，用「自动任务」那一种的时间（`clock.scheduledTaskTime("home-card", …)`）。它在同一次调用里先核对规则、后判断到点：起点、间隔、这一条的开关或总开关一变，就从这一刻起算，所以改完规则不会接着补执行改之前的到点；再取（起算时刻和最近执行的到点中较晚的那个，现在］里最近的到点，错过多少个都只执行一次，上一次还没跑完被跳过的也算执行过。记下的时刻比现在晚一天以上时当作时钟出过错（主板电池没电后又校正），从现在重新起算。状态存在 `cfg.homeCardTaskState` 而不是任务列表里：每执行一次都改写 `cfg.homeCardTasks` 的话，自动任务页会整页重建、展开着的卡片收起来。删掉的任务的状态在这里一并清掉；没有 ID 的任务不记状态（启动时 MainWindow 已经补齐 ID）。

**`app/common/wallpaper.py` 独占 Wallpaper Task 的规则，`app/platform/wallpaper.py` 独占换壁纸的系统调用。** `nextRotationWallpaper()` 取 Current Wallpaper 之后下一张找得到的图，跟着图片走（比较一律经 `home_card_tasks.wallpaperKey()`，按 Windows 规则不分大小写、不分正反斜杠）；Current Wallpaper 被移出列表时从删它时记下的 `wallpaperNext` 开始。`WallpaperWorker` 在后台线程里换（`SystemParametersInfoW` 要转码图片并向所有窗口广播，可能卡住），换成功才发 `applied`，MainWindow 据此改写 Current Wallpaper；它和 `ActionSequenceWorker` 用同样的 `finished(taskId, errors)`，所以运行中跳过新触发、退出时等待和「自动任务执行失败」提示都共用一套。文件夹导入 `scanWallpaperFolder()` 进各层子文件夹，跳过隐藏和系统文件夹与文件，不跟随符号链接和目录联接，按相对路径自然排序。

**`app/view/components/wallpaper_rotation.py` 拥有 Wallpaper Rotation 的编辑。** 自动任务表单里只放一行概要和「编辑」，列表在单独的对话框里：几百张图放进任务表单会把整页撑长，限高又成了滚动区套滚动区。排序复用 `home_card_dialog.SortableRowList`（左侧手柄拖动，正文上的手指滑动交给列表滚动，与动作列表相同），缩略图和"文件不存在"在一个后台线程里按缩小后的尺寸读。保存时删掉了 Current Wallpaper 的，写下原来排在它后面、仍在列表里的那张作为 `wallpaperNext`。

**`app/common/clock.py` 独占"现在几点"。** 读当前时间来决定行为或给人看的地方一律经它：调度循环用 `scheduledTaskTime(kind, calibrated)`，Fullscreen Clock 和它的 Setting Preview 用 `calibratedNow()`，新建任务的默认时间用 `scheduledTaskNow(kind)`，不得再用 `datetime.now()`、`QTime.currentTime()` 取这些时间。日志、Error Report、Cache 和 Log 的过期清理看的是文件时间，托盘预览里的任务栏时钟模仿 Windows，「设置 › 时间」当前时间卡片本来就要并排显示系统时间，它们仍用系统时间；考试倒计时、Process Guard 和 Shutdown Prompt 的倒数只量经过了多久，校时和偏移都不影响。同步过以后 Calibrated Time 跟着 `perf_counter` 走，不跟系统时钟：Windows 上 Python 3.12 的 `perf_counter` 是 QueryPerformanceCounter，睡眠和休眠期间照样计数，有人改 Windows 时间也不动。Time Offset 在配置里存 `timeOffsetDate` 那一天的值，开着 Daily Drift 时读的时候按日历天数现算，不每天回写；`bindTimeOffset()`（`djcat.py` 启动时绑）在任一开关或每日量改变时按改之前的规则把今天的值折算出来、以今天为新起点，所以关掉时冻结、关着的日子不累计、改每日量不回头重算；用户改偏移经 `setTimeOffset()` 连同今天这个起点一起存，填回原数也从今天重新算。设置页开着过零点时偏移卡片自己刷新。偏移精确到 0.001 秒，每日量 0.1 秒，都不设范围（数值框的边是 `TIME_OFFSET_LIMIT`）。

**`app/common/time_sync.py` 独占 Time Sync。** 只问 NTP（UDP 123）：每次问 4 遍、取一来一回最快的那次，按回答里抄回的随机发送时间认回答，不收闰秒告警（未同步）、stratum 0 和不是服务器发的回答；有 IPv4 地址先用 IPv4。MainWindow 构造时建好 `TimeSync` 并 `start()`，退出时 `shutdown()`。启动时、每小时、换时间服务器（自定义地址停手 1 秒后）、「立即同步」，以及每 5 秒检查一次，发现系统时钟和计数器走得不一样（有人改了 Windows 时间）或两次检查隔了一分钟以上（睡醒）时都同步一次。失败时保留本次运行里上次成功的结果，从没成功过就是系统时间；结果不存盘（主板电池没电的机器每次开机时钟都被重置，存下的偏差反而更错）。关掉 Time Sync 当场回到系统时间。状态经 `timeSyncState()` 和 `signalBus.timeSyncStateChanged` 给设置页，「立即同步」经 `signalBus.timeSyncRequested` 交回 MainWindow 的 `TimeSync`。测试的 `conftest.py` 把 `queryNtp` 换成离线失败，不去问真的时间服务器。

**`app/platform/animation_timer.py` 独占 Qt 全局 Animation Tick 间隔。** View 和业务模块不直接调用 Qt 私有动画 API；私有符号不可用时保留 Qt 默认行为。Super Frame Rate Optimization 默认开，`setSuperFrameRateEnabled()` 跟着开发人员选项「停用超级帧率优化」（`cfg.disableSuperFrameRate`）在 1 ms 和 Qt 默认的 16 ms 之间当场切换；从启动起就停用时不碰私有符号。

**`app/view/components/frame_rate.py` 独占 Frame Rate 的统计和显示。** 开发人员选项「显示帧率」（`cfg.showFrameRate`）打开时，主窗口、投送、考试倒计时和全屏时钟（构造时 `trackFrameRate(self)`，后两者在共用的 `TimerWindow` 里）在 `contentsRect()` 左上角内缩 8 px 显示"N FPS"，每秒数一次 Qt 投给这个顶层窗口的 `UpdateRequest`，也就是它刷到屏幕上的重画次数；标签自己换数字的那一次不算，静止的窗口才稳在 0。Windows 8.1 起 `DwmGetCompositionTimingInfo` 只接受 NULL，拿不到单个窗口实际显示的帧数，所以数的是重画。标签不接收鼠标和触控；窗口每添一个子控件（蒙层弹窗、InfoBar、启动页），它就把自己抬回最上面，此后自己 `raise_()` 的兄弟控件（角落按钮）仍会盖过它，目前都不在左上角。主窗口的标签落在标题栏里，不盖页面栈，不透明滚动照常平移。Window Transition 的快照带着标签，与真窗口一致。悬浮按钮、Shutdown Prompt、Window Transition 动画层和弹出层不挂标签。

**`app/platform/menu_animation.py` 独占 QFluentWidgets 的 Menu Reveal 适配。** 它只替换 `DROP_DOWN` 和 `PULL_UP` 两种动画管理器，并把 `RoundMenu.setShadowEffect` 换成 Silhouette Shadow；其他动画类型及页面组件不再分别接管菜单动画。菜单展开期间不暂停弹窗卡片的阴影：卡片阴影已缓存，暂停和恢复反而各引起一次整卡重绘并让阴影闪一下。Tray Menu 的 `AcrylicMenu` 不走 `RoundMenu.__init__`，不受影响。它还包住 `MenuAnimationManager.make()`：管理器都是用完即弃的（每次 `exec()` 换一个，`MenuActionListWidget.adjustSize()` 量尺寸也借一个），它的位移动画却挂在菜单或列表下，管理器销毁时要一并删掉，否则反复弹出的菜单（设置搜索建议）越攒越多。

**`app/platform/style_sheet.py` 独占 QFluentWidgets 样式表登记的修补。** `updateStyleSheet()` 把控件已登记的 `StyleSheetCompose` 交回 `register()`，原版会再包一层，每换一次主题或主题色就嵌套一层、自定义 QSS 多重复一遍，永不释放；这里让已登记的组合原样留着。原版还会把内容没变的样式表重新套一遍，Qt 不会跳过，整棵子控件都要重新 polish：主窗口页面栈带的窗口样式表不含主题色，换主题色时却每次把所有已加载页面的一千多个控件重排一遍。比较时忽略末尾换行（首次套用的是单个样式源，换主题时套用的组合末尾多一个换行）。换主题仍然一次全部换完：QFluentWidgets 的 `lazy=True` 靠绘制事件补换，项目里自绘标签的过滤器会吞掉绘制事件，实测有页面颜色换不全，而多个窗口必须同时换好。

**`app/platform/nuitka_signals.py` 独占 Nuitka 信号连接泄漏的修补。** Nuitka 的 PySide6 插件把交给 `connect`、`disconnect` 和 `QTimer.singleShot` 的每个编译版绑定方法追加进模块级的 `_protected`，从不删除（Nuitka/Nuitka#4108，我们用的 4.1.3 就有）；绑定方法拿着接收者，打包版里连过自己方法的控件连同它引用的截图、背景图永远释放不了，源码运行和测试看不出来。`djcat.py` 在导入其他任何模块之前调 `releaseSignalReceivers()`，把 `_protected` 换成只留函数、同一个函数只留一份的列表；按 `getattr(method, "im_func", method)` 取函数，上游修好后交进来的已经是函数也不出错。换 Nuitka 版本时在打包版上反复开关投送，看内存回不回落。

**`app/platform/backing_store.py` 独占从窗口后备缓冲复制已画好的像素。** `paintedImage(widget)` 给出窗口上一次画在这个控件位置的像素，窗口还没露出、后备缓冲还没分配图像或不是 `QImage` 时返回 `None`（这时读它会崩溃），调用方改为重新渲染；Window Transition 全屏时的快照和蒙层弹窗打开时的底图都用它，不得各写一份。

**`app/platform/text_rendering.py` 独占 Qt 的大字形缓存上限。** Qt 光栅引擎只把 64 个设备像素以内的字形缓存成位图，更大的每次按轮廓重填；300% 缩放下投送正文的 26 号字约 104 个设备像素，滚动一帧要四分之一秒。`djcat.py` 在创建 QApplication 之前设 `QT_MAX_CACHED_GLYPH_SIZE=256`（已设置的环境变量不覆盖）。上限不再往上抬：时钟和倒计时的大数字每秒只重画一次，而 Windows 上每个缓存像素要占 4 字节。

**`app/platform/shadow_effect.py` 独占 Silhouette Shadow。** 弹窗卡片（圆角 10）、菜单面板（圆角 9）和 Projection／Exam Countdown／Fullscreen Clock 的窗口化背景（圆角 8）都用它；新的不透明圆角容器要阴影时同样用它，不要再直接挂 `QGraphicsDropShadowEffect`。它是 `QGraphicsDropShadowEffect` 的子类，`color`、`blurRadius`、`offset` 属性和属性动画照常可用；模糊仍交给 Qt 生成，但同一圆角和模糊半径只模糊一次最小尺寸，再按九宫格拉伸到当前尺寸（整窗大的卡片整张模糊一次，300% 下要四分之一秒），画出来与原版逐像素相差不超过 2 个色阶。截图要去掉阴影时用 `setShadowHidden()`，不要 `setEnabled()` 来回切：那会把卡片连同压在上面的控件重画两遍。尺寸逐帧变化的形状（Window Transition 的动画层）用 `paintSilhouetteShadow()` 直接画：同一圆角只模糊一次最小尺寸，按九宫格拉伸，中间那块垫在形状底下不画。

**`app/platform/icon_cache.py` 独占 QFluentWidgets SVG 图标的解析与位图缓存。** 它替换 `drawSvgIcon` 和 `writeSvg`，只缓存内容不会变的来源——`:/` 资源路径、随程序发布的 `app/assets`（只有 Client Update 会替换，换完程序就重启）和 SVG 源码字节，其他磁盘路径照旧每次读取；两份解析缓存各有上限。图标落在整设备像素上、画笔没有缩放且是默认合成模式时，按（来源、设备像素尺寸）画一次位图后直接贴，位图缓存限 16 MB；其他情况照旧直接画 SVG。页面不得自己另建图标缓存。QFluentWidgets 没有的图标放在 `app/assets/icons/`，经 `app/view/components/asset_icon.py` 的 `AssetIcon` 使用：取自 Fluent UI System Icons（MIT，许可证随文件放在同一目录），黑白各一份，viewBox 裁到字形边缘，与内置图标一样铺满方框。

**`app/platform/background_effect.py` 独占 Background Effect。** 选项、默认值和每种材质的挂法都照 Ghost Downloader 的"窗口背景透明材质"，只作用于主窗口。MainWindow 关掉组件库自带的云母，在构造、每次显示和每次换主题时按 `cfg.backgroundEffect` 重挂；选了材质时窗口底色透明。三处有意照搬 Ghost 的行为保持原样：Win10 上也列出 Mica 和 MicaAlt，选中后材质不生效、窗口透明；Win10 的主窗口按 `AcrylicWindow.updateFrameless` 去框；不跟随系统的"透明效果"开关。Win10 的 Acrylic 跟不上移动中的窗口，所以移动期间换成透明渐变、结束后挂回：鼠标、手指拖标题栏和其他系统移动都走 `MainWindow.nativeEvent` 的 `WM_ENTERSIZEMOVE`／`WM_EXITSIZEMOVE`。

**`app/platform/dialog_animation.py` 独占 QFluentWidgets 蒙层弹窗的公共适配。** 它为卡片装上 Silhouette Shadow 并接管 `showEvent` 和 `done`，时序见"Animation scheduling"。弹窗中的下拉框仍属于 Menu Reveal；页面不得重复修补组件库或改变原有动画曲线。

**`app/view/components/setting_section.py` 独占设置页的层级导航。** Setting Section 的下钻、返回、面包屑对应的 Setting Route，以及层级之间的推移动画都由它提供；页面只负责装配内容。推移沿用 `SlideNavigationTransitionInfo`：进入下一级时旧页左移出场、新页自右入场，返回时反向，两页共用同一条 `cubic-bezier(0,0,0,1)` 曲线和 300 ms 时长并交叉淡入淡出，不得改成"旧页原地淡出"。位移 150 px 是设备无关像素，不得再乘 `devicePixelRatio`。动画期间只改 `pos` 和不透明度，不碰布局。推移的是两页起步时各 `grab()` 一次的快照，真页面在推移期间隐藏；不得再给整页 `ScrollArea` 挂 `QGraphicsOpacityEffect`。理由见 `docs/adr/0003-settings-drill-in-navigation.md`。

**`app/view/components/setting_preview.py` 独占 Setting Preview。** 画主窗口的预览不截取真实页面（会逼 Lazy Page 提前构造，还会截到设置页自己），而是由 `MainWindowReplica` 用真实组件——导航按钮、`BannerWidget`、主页的 `ActionCard`、标题栏按钮——按主窗口当前尺寸摆好，画到目标两倍大小再平滑缩小，结果按尺寸、设备像素比缓存，配置变化时作废。宽高比实时跟随主窗口（监听 `window()` 的尺寸变化），限高 280；复刻在第一次画时才搭。`tests/test_setting_preview.py` 逐项核对复刻和真实主窗口的几何一致，改主窗口或主页的排布时必须同步改复刻。托盘预览的菜单来自 `buildTrayMenu()`，按 `AcrylicMenu`／`RoundMenu` 的定位规则 1:1 摆在任务栏右侧。投送、倒计时和时钟的预览按屏幕比例画全屏，标题、正文和按钮离窗口边的距离照真实窗口的比例；角落按钮用真实图标和 80 × 65 的比例，缩放取屏幕比例与 0.4 中较大的一个，否则图标只剩几个像素；时钟定格在预览出现的那一刻。理由见 `docs/adr/0007-setting-preview-replica.md`。

**Setting Card 默认各自成卡，照 Win11 设置排布。** 相邻两张卡（导航行也一样）隔 4 px，预览、小节标题和其他内容前后隔 10 px。只有 Linked Setting Cards 经 `SettingSectionView.addLinkedSettingCards()` 共用一块底板：控制卡片在前，显隐或取值受它控制的卡片紧随其后，目前是三处背景、主页横幅、字体、软件图标、托盘图标，以及「时间」里的网络校时和时间偏移；其余一律 `addSettingCards()`。新卡片只有显隐或取值跟着另一张卡变时才进组（`tests/test_setting_sections.py` 逐组核对）。关掉「显示主页横幅」时横幅的其余卡片隐藏，按条件隐藏的规则不出现在 Setting Suggestion 里。主题色和 AI 整理风格这类展开卡片各自成卡，展开后的子项仍连在一起。

**Setting Card 的说明放不下就换行，从不省略；标题仍是一行，放不下时省略。** `SettingCardList` 加卡时经 `ContentWrapFilter` 让说明按宽度算高：有说明的卡片一行时仍高 70、没有说明的仍高 50（组件库只在构造时按有没有说明定高，之后 `setContent` 补上说明的卡片也按 70），每多一行就长高一行，文字列上下的留白和一行时相同，字体变了当场重算。卡片的两层布局都不能带垂直对齐：带对齐的布局把高度截到 sizeHint，而 QLabel 的 sizeHint 是按它自己估的宽度排的行，说明一换行就被截短；文字列靠上下边距撑满卡片，右侧控件各自按 sizeHint 居中。`SettingSectionView` 用末尾的弹簧而不是 AlignTop 接走内容比视口矮时多出的高度：Section 里有竖向可伸展的预览时 AlignTop 不起作用，原先靠列表的 Maximum 卡在 sizeHint，卡片按宽度算高以后 sizeHint 按最窄的宽度算，卡不住了。`CollapsibleSettingCard` 的高度也由布局给（表头 + 跟着 `maximumHeight` 动画的展开区），不再固定。导航行不换行，固定高 70。

**设置页搜索只产出 Setting Suggestion。** 页面本身不筛选、不折叠、不重排；建议只按 Setting Card 的标题匹配，条件隐藏的卡片不参与，跨 Section 重名的标题才补完整 Route 前缀。`SettingPage` 提供 `searchSuggestions()` 和 `navigateToRoute()`，弹窗由 MainWindow 拥有——搜索框属于标题栏，设置页不得反向持有它。选中建议后清空搜索框、跳到目标 Route、滚动到卡片并描一圈主题色边框，绝不改写用户的前置设置来让隐藏卡片现身。

**每个 Setting Section 各自是一个 `ScrollArea`，各自记住滚动位置。** 返回上一级时停在离开时的位置，触控仲裁沿用 `ScrollArea` 既有实现，页面不另写一套。

`ScrollArea` 的触控手势抓取只做一次，不能反复抓了又放：抓放循环留下的残留会在之后创建任意窗口时崩溃。Setting Section 用 `ScrollArea(parent, grabTouch=False)` 构造，首次显示时才 `grabTouchGesture()`；是否已抓由实例自己记账，不能拿 `QScroller.grabbedGesture()` 判断。整块要删掉的控件（卸下的 Lazy Page）在删之前调 `releaseTouchGestures()`，把底下有 scroller 的视口各停下、放开一次，和弹窗在 `done()` 里做的一样；没抓过手势的 scroller 放开时 Qt 直接返回。

**`ScrollArea` 统一仲裁单指触控滚动与子控件点击。** 从按钮、下拉框或卡片上起滑时，必须取消该触控序列的按压和释放，不能在滚动结束时触发原控件。「新滑动触控」默认开：页面（`QScroller`）一开始拖动就取消，页面动了就不算点按，没动就算点击，按钮弹起和页面开始滚动在同一刻。开发人员选项「停用新滑动触控」后改回自己量距离：移动达到系统拖动阈值才取消，未达到阈值的短按仍按正常点击处理。页面不得各自复制这套判定。HomePage 进入卡片编辑态时由排序手势独占触控，并依靠卡片拖动的边缘自动滚动跨越视口；退出编辑态后恢复页面触控滚动。

拖动本身就是操作的控件（色板、滑块）用 `scroll_area.registerTouchDragTarget()` 登记：从它们上起滑的整个触控序列归控件，所在 `ScrollArea` 在这一序列内抬高拖动阈值、不取消按压、不吞松开，抬手后复原。颜色选择弹窗的色板和亮度滑块、设置里的横幅亮度、Broadcast Task 的音量滑块都已登记；新增放在 `ScrollArea` 里的滑块同样登记。组件库弹窗里的滚动区（如 `ColorDialog` 的 `SingleDirectionScrollArea`）不抓触控手势，要换成项目 `ScrollArea`（见 `app/view/components/color_dialog.py`），不另写一套触控；这类弹窗在 `done()` 里停止 scroller 并释放一次手势，与 `_ResponsiveMessageBox` 相同，视口随弹窗销毁，不会再抓。

**触控输入交给 Windows，DJCat 只补按下的外观。** Windows 要先分辨轻点、拖动和长按才发出鼠标消息，手指按住控件时本来没有按下态。补按下态是「新触控」，默认开；`djcat.py` 的 `bindDeveloperOptions()` 跟着开发人员选项「停用新触控」（`cfg.disableTouchPressFeedback`）当场卸下或装上（`setTouchPressFeedbackEnabled()`），停用时与 Qt 原样相同。装着时 `app/platform/touch_input.py` 的应用级过滤器在落指时把指下的控件画成鼠标按住时的样子（Pressed Look），不是悬停：按钮 `setDown`，带布尔 `isPressed` 的 QFluentWidgets 控件（如 `CardWidget`）置 `isPressed`，下拉框和下拉按钮的箭头（`arrowAni`）照鼠标按下下沉；菜单（下拉框、右键菜单、托盘菜单和搜索建议，都是 `MenuActionListWidget`）的行不是控件，鼠标按住时那一行既悬停又被选中、列表还拿到焦点（Qt 只在列表有焦点时画 `:active`，文字才变淡），所以给视口补一个 `HoverMove`、照点击焦点规则把焦点交给列表、关掉自动滚动选中那一行（Qt 处理鼠标按下时也关），下拉框的主题色竖条因此跟到按住的行；自绘多个可按区域的控件（字体列表、图标格）提供 `showTouchPress(位置)`，与 `cancelTouchPress()` 配对，平台层顺着父控件找它，不导入页面代码。不发 `pressed`、`itemEntered`，子菜单不会弹出。这个样子一直留到 Windows 自己的按下到来（连点的第二下 Qt 只给控件发双击、不发按下，也算；此后交还控件，抬手时不再复位），或手指抬起、挪出轻点容差（微软触控规范的 2.7 mm，约 10 px）：这时照原样收回，菜单还原原来的选中和焦点（原来的焦点在别的窗口里时只清掉列表的焦点，菜单关闭时 Qt 自己还回去），箭头照鼠标松开弹回。它只改外观，不产生点击；自动连发的按钮、输入框／滑块／数值框／菜单以外的列表上的落指、自己接触控的控件（`WA_AcceptTouchEvents`，滚动区视口除外）一律不碰。长按到方框后松手弹右键菜单、选区、拖标题栏、弹出面板都是 Windows 原本的行为，不得再用 `nomousefromtouch` 之类让 Qt 自己合成按下，也不得在页面里仿造长按菜单或标题栏拖动。从控件上起滑时，`ScrollArea` 的起滑取消经 `touch_input.dropPressedLook()` 把按钮的 `isDown` 和 `isPressed`、`CardWidget` 的 `isPressed`、下沉的箭头，连同登记过的自绘目标一并复位；起滑后的松开被仲裁吞掉，控件自己不会复位（Windows 在起滑那一刻已补发过按下，箭头已经沉下去了）。自己吞掉鼠标按下和松开、自己分辨点击和拖动的控件（Floating Button）要自己 `setDown`，并在松开和起拖时复位：「新触控」把按下态交出去之后不再管它，没人复位就一直按着。理由见 `docs/adr/0008-touch-press-look-only.md`（它取代了 0004）。

**`app/view/components/scroll_area.py` 独占触控滚动的手感。** 所有抓了触控手势的 viewport 都经 `trackTouchScroller()`（`ScrollArea.grabTouchGesture()` 自动调用）由它配置 `QScrollerProperties`，别处不得自己设。默认是「新滑动触控」，照 Edge 调：松手速度上限 3 m/s、`OutCubic` 减速（滑行距离 = 2v²/(9a)，甩得越快滑得越远）、拖到头最多拉出视口的 1/4、甩到头最多冲出 1/10 并在 0.3 秒内弹回、保留连续甩动加速；起滑距离仍是 5 mm（红外框有约 ±2 mm 抖动），换成逻辑像素后限制在 3～12 px，防止大屏报给系统的物理尺寸不对。开发人员选项「停用新滑动触控」（`cfg.disableTunedTouchScroll`）后一律用 Qt 的原值，与以前完全相同。`setTunedTouchScrollEnabled()` 当场作用于所有已有 viewport；被抑制的 viewport 保持抑制，解除时恢复当前手感的阈值。

**滚动区的内容不透明，Qt 才平移像素。** `ScrollArea.enableOpaqueScrolling()` 让内容先铺一层身后的颜色（各层 `render()` 在视口四角和中心叠出来的颜色，五处一致且完全不透明才铺），视口在右边让出悬浮滚动条的 13 px，并从内容布局的右边距里还回去；Qt 于是只平移已画好的像素、补画新露出的一条。平移还要求位移是整物理像素，所以这样的滚动区把滚轮和滚动条的值对齐到整物理像素（滚到底时不对齐）；组件库滚动条把原生滚动条的值原样发回来时不改，触控照旧逐像素跟手。身后不是一种实色（挂了 Background Effect、渐变、图片）或滚动区藏着时，内容保持透明、照旧整块重画。MainWindow 换主题和 Background Effect 后调 `refreshOpaqueScrolling()`。目前只有 Setting Section 和应用市场两个选项卡开了；主页横幅和特别鸣谢的条目铺到了滚动条下面，不开。开了的滚动区视口上方不要再盖兄弟控件，盖着期间 Qt 退回整块重画。理由见 `docs/adr/0009-opaque-scrolling.md`。

需要让出触控的模式调用 `ScrollArea.setTouchScrollSuppressed()`，它把拖动阈值抬到手指够不到的距离，不释放手势；页面不得自己 `QScroller.ungrabGesture()`，也不得对已抓过的 viewport 再调 `QScroller.grabGesture()`（它会先自行 ungrab 再重抓）。不是 `ScrollArea` 的 viewport（Projection 正文的 `QTextEdit`、`MarkdownView`）用 `scroll_area.setTouchScrollSuppressed(viewport, ...)` 做同一件事。Application Store 页面本身不滚动，两个选项卡和详情两栏各自是 `ScrollArea`，进出详情不抑制也不释放任何手势。

**Tray Menu 不拥有 Home Card。** 它只根据 HomePage 提供的入口快照重建菜单，并把稳定 key 交回 MainWindow/HomePage 执行。菜单内容由 `app/view/shell/tray.py` 的 `buildTrayMenu()` 一处决定，SystemTrayIcon 只在它建好的动作上接信号；「系统托盘」的 Setting Preview 用同一个函数建菜单，不得另写一份菜单项清单。

Tray Menu 的外观和弹出方式固定恢复为 v5.1.2：右键由注册的 context menu 打开，左键按配置调用菜单；位置调整保留在 `showEvent()`，不再叠加新的展开或定位方案。左键（含手指轻点）走原生 `QMenu.exec()`，它的事件循环只在 `QMenu.hideEvent` 里退出，而 `RoundMenu.hideEvent` 不调它，所以 AcrylicMenu 的 `hideEvent` 补调一次；少了这一句，一级和二级菜单每打开一次都留下一个退不出去的事件循环，直到重开软件（`tests/test_tray_controls.py` 检查）。Win11 上手指点任务栏既不移动鼠标指针，也不让开着的菜单收起，因此有两条规则。一是只在 Win11：轻点打开时指针不在 Tray Icon 上，就按点了图标正中打开，`QSystemTrayIcon.geometry()` 为空时照旧按指针，之后照旧在 `showEvent()` 里调整，Win10 一律按指针。二是各平台共用、实际只在 Win11 碰到：菜单开着时又轻点托盘，只收起菜单，回到外层的 `exec()` 后按新位置重开，不嵌套第二个 `exec()`。每次从托盘打开菜单都在日志里记下指针、图标和菜单最后摆放的位置，供排查。自定义 AcrylicMenu 在 Windows 10 上统一使用方角窗口和方角边框，一级菜单和主页卡片二级菜单保持一致；Windows 11 继续使用原有系统圆角、亚克力和阴影。该平台差异只属于 Tray Menu，不修改下拉框、输入框右键等 QFluentWidgets 菜单。

**HomePage 按稳定 key 复用 Application Home Card。** 不变快照不得重建卡片或重复发布主页变化；标题、图标和动作更新原有卡片，移除时才释放对应 QWidget。

**Home Card 排序按格子判定。** 编辑态拖动时，浮起那张卡的中心落进哪个格子，它就占哪个格子；格子取 `FlowLayout` 排好后的位置，不取动画途中卡片的位置。格子间的缝隙就是防抖缓冲，所以判定只看当前位置、不记上一次和谁换过：那份记忆曾让刚换过的卡在拖回去时不让开，而按手指位置判定会让换位时机随按住的地方在 0% 到 80% 之间浮动。中心落在空白处时什么都不做。换位后当场重排、绕过 `FlowLayout` 的 80 ms 防抖，邻卡在同一帧开始 180 ms 的动画。

托盘设置都在 Setting Section `个性化 › 系统托盘`（`personalization.tray`），侧边栏没有单独的托盘页。其中的主页卡片开关（`TrayCardShortcutList`）按 Home Card 命名、随主页变化，不属于任何 Setting Card 列表，因此不产生 Setting Suggestion；它只渲染 Tray Card Shortcut 开关，不得在刷新控件时清理 `cfg.trayHomeCardKeys`。MainWindow 必须先恢复 Application Home Card，再用完整的 HomePage 快照移除已经失效的引用，避免启动阶段的临时不完整快照覆盖已保存选择。

### 主窗口与页面

**MainWindow** 是桌面端组合根和长生命周期运行时所有者。它负责：

- 导航、搜索框和系统托盘的页面级绑定；
- Scheduled Task 的定时匹配、Application Lifecycle Event 分发、音频播放、Home Card/Action Sequence 执行和 Client Update 流程；
- Projection、Exam Countdown 与 Shutdown Prompt 的窗口创建和回收；
- 应用退出时停止页面工作线程、音频、下载和待保存编辑。

MainWindow 的 Resize Band 宽度使用统一 DPI 比例计算，以 300% 缩放下 35 个物理像素为基准，即 `round(35 × devicePixelRatio / 3)`；窗口切换屏幕时重新计算，因此所有缩放比例都按同一规则变化。Resize Band 在最小化、最大化与关闭三个标题栏按钮上让位：组件库给出缩放命中码后，`MainWindow.nativeEvent` 若发现消息坐标落在按钮矩形内就改判 `HTCLIENT`。判断用消息坐标而不是光标位置，触控按下时两者可能不同；Win11 最大化按钮的 `HTMAXBUTTON`（贴靠布局）不是缩放命中码，不受影响。右上角因此没有斜向缩放，这是有意的；调整基准或标题栏布局时不得为了找回它把命中带重新铺到按钮上。

**HomePage** 是唯一随 MainWindow 立即创建的导航页面。Application Store、Credits 和 Setting 使用 Lazy Page；Projection 编辑、Exam Countdown、Broadcast Task、Home Card Task 和 Shutdown Task 页面通过 `_getTaskPage()` 系列方法首次打开时创建。不经 `addSubInterface()` 加进页面栈的页面要自己设 `isStackedTransparent`（`_getTaskPage()` 设为假，与主页相同）：少了它，每切过去一次 QFluentWidgets 都对整个页面栈 `setStyle()`，所有已加载页面的控件重新排一遍样式。

只有启用了启动恢复且最近一次 Projection 仍处于活动状态，或启动时触发的 Home Card Task 明确打开 Projection 时，MainWindow 才在启动阶段创建 Projection 编辑页面；仅关闭尚未打开的 Projection 不会破坏懒加载。

Exam Countdown 编辑页的返回栏和"开始倒计时"按钮固定在页面两端，四张配置卡片统一放在中间的 `ScrollArea`；窗口高度不足时只滚动配置区，不得压缩卡片造成内容重叠。

Lazy Page 必须保留外部调用需要的最小接口：

| Lazy Page | 加载前可暂存或转发的状态 |
|---|---|
| `LazyAppStorePage` | 搜索文字、固定卡片信号与应用卡片失败信号，以及第一次建页面时建的 `ApplicationStore`（页面卸下再重建时交回同一个）；清缓存在未加载时为空操作，关闭时只停 store，`hasActiveOperations()` 在未加载时为假 |
| `LazySettingPage` | 缓存清理信号、更改 Application Install Location 的请求信号与最新 Home Card 列表（主页卡片开关和画主窗口、托盘的 Setting Preview 都要用）；搜索建议和 Setting Route 导航一律转发给真实页面（导航到设置页必然已 `ensureLoaded()`，搜索框只在该页可见） |
| `LazyCreditsPage` | 无业务状态 |

调用方不得直接依赖 `lazyPage.page` 的存在；需要真实页面时调用 `ensureLoaded()`，只做关闭或缓存失效时应保持未加载状态。

**`app/view/windows/memory_release.py` 拥有主窗口藏在托盘时交还内存的时机。** 主窗口关到托盘（`isHidden()`；最小化不算，Windows 那时自己会修剪）满 10 分钟，它调 MainWindow 的 `_unloadIdlePages()` 卸下已加载的设置页和应用市场，`gc.collect()`，再由 `app/platform/memory.py` 的 `trimWorkingSet()` 调 `EmptyWorkingSet`，日志记一行修剪前后的工作集和 private bytes；静默启动后 60 秒、主窗口一直没打开过时也修剪一次。主窗口藏着时有页面建起来（从托盘点 Application Home Card 会建应用市场），十分钟重新算。有页面这次卸不掉就每分钟再试，修剪等最后一页卸下后做一次；Display Window 开着时跳过修剪，页面照卸。卸下（`LazyPage.unload()`）先停页面自己的工作（设置页存盘，应用市场 `shutdown()`），照弹窗的做法把抓过触控手势的视口各放开一次（`releaseTouchGestures()`），再当场 `delete`，不等 `deleteLater`，好让紧接着的 `gc.collect()` 收得到；嵌套事件循环里（`loopLevel() > 1`，弹窗 `exec()` 可能正停在页面里）、应用市场有进行中的操作或目录和图片还在后台加载（迟到的目录同步会和重建的页面抢共用的 store）时 `canUnload()` 为假。主窗口停在要卸的那页时先不带动画切回主页。重建的页面从头开始，Setting Route、选项卡和滚动位置都不恢复，外壳暂存的搜索文字和 Home Card 列表照旧交给它。

开发人员选项「停用页面懒加载」（`cfg.eagerPageLoading`）打开时，MainWindow 当场用 `_loadAllPages()` 建好三个 Lazy Page 和五个任务编辑页，以后每次启动也都建好；关掉只能下次启动生效，已建好的页面不拆。开着时主窗口藏多久都不卸页面，也不修剪内存。

**Developer Option 集中在 Setting Section `应用 › 开发人员选项`（`software.developer`）。** 入口说明写明只供开发人员调试；五张卡（停用新触控、停用新滑动触控、停用超级帧率优化、停用页面懒加载、显示帧率）默认全关，都当场生效（停用页面懒加载关掉时除外），不参与 Setting Suggestion。新增开发人员选项放在这里，同样不参与搜索。

主窗口没有返回按钮，`qrouter` 的切页历史从不弹出；`MainWindow._trimNavigationHistory()` 每次切页后只留最近 16 条。

### Scheduled Task 调度

Broadcast Task、Home Card Task 和 Shutdown Task 都按各自 `cfg` 列表的顺序显示；新任务插入列表开头，并连同原有任务顺序一起持久化。页面不得仅反转显示顺序，也不得按触发时间重新排序。

三类 Scheduled Task 共用表单和 `TaskFormSettingCard`，但展示材质取决于表单宿主：新建对话框中的每个配置项保留独立圆角卡片；已有任务的展开区域只绘制分割线并透出外层材质，避免卡片嵌套。表单交给 ScrollArea 后会被 Qt 重新设置父对象，因此材质模式必须在构造时依据原始宿主确定，不能在绘制阶段沿当前父链判断。修改共享表单时应同时验证三类任务的新建和已有任务两种场景。

MainWindow 的单一调度循环在对应管理页面从未打开时也必须执行 Scheduled Task；Interval Task 也在这个循环里判断，但不受下面的 60 秒补偿限制，规则见 `app/common/interval_tasks.py`。Broadcast Task 和固定时间 Home Card Task 最多补偿最近 60 秒内被模态窗口或主线程阻塞错过的触发；Shutdown Task 只补偿最近 5 秒，避免恢复运行后执行过期关机。软件行为 Home Card Task 完全不参与时间匹配。三种任务各按自己的时间（`clock.scheduledTaskTime()`）匹配、各记上一次检查的时刻，往前跳照上面补偿；定时器是单发的 PreciseTimer，每次检查完改约到这几种时间里最近的整秒之后 2 ms，偏移带小数时任务也准点。一次定时触发由任务种类、计划时刻和稳定任务 ID 去重，记一天：时间往回跳（改偏移、校时、零点的 Daily Drift，或两种任务分处零点两侧）时不重复执行。

Custom 模式的 Home Card Task 以稳定任务 ID 读取最新 Action Sequence；任务被删除或切换模式后，尚未开始的动作停止。同一任务仍在运行时跳过新触发，不弹出并发确认框。Existing-card 模式在触发时解析当前 Home Card 快照，不复制源卡片数据；关闭 Projection 时同时识别正常窗口和 Floating Button，关闭未打开的功能不创建页面、不报错。

### 应用市场

**server/app_store.py** 拥有 Application Catalog、Package 配置、Application Download Count 和管理后台写入。桌面端只消费目录和下载重定向，不能自行增加下载次数。

**ApplicationStore** 拥有本机 Application 规则：目录扫描、安装清单、版本合并、ZIP 安全校验、原子覆盖、卸载和 Application Action 执行。它不拥有界面按钮或 InfoBar。根目录是 Application Install Location，`setProgramDir()` 在运行中换；自定义位置不可用时不重建文件夹，`locationAvailable()` 为假，安装直接失败。卸载和 Application Update 替换目录前由 `_closeApplication()` 强制关闭从该安装目录运行的程序（自己启动的进程和按目录找到的进程），关不掉才失败。实例由 `LazyAppStorePage` 持有，不随页面卸下：它记着打开过的进程，再点仍在运行的应用才是唤起而不是再开一份；页面卸下期间换过的安装位置没人通知它，重建的 AppStorePage 按当前位置 `setProgramDir()`，交进来的 store 页面 `shutdown()` 时不停。

**AppStorePage** 拥有一次 UI 会话中的异步状态：

| State | Meaning |
|---|---|
| `_downloadJobs` | 正在传输 Package 的 worker 与线程 |
| `_downloadProgress` | 0–100 的确定下载百分比 |
| `_launching` | 正在后台执行 Open Action 或 Preset Action 的 Application ID |
| `_installing` | 正在解压并原子替换的 Application ID |
| `_uninstalling` | 正在移除的 Application ID |
| `_downloadStates` | 卡片和详情按钮共享的状态文字；下载和安装期间按钮让位给进度环，不显示它 |

下载和安装期间，主按钮照 Ghost-Downloader-3 的 `InstallButton`：文字让位给 16 px 的进度环，环和中间的停止方块在浅色主题为白色、深色主题为黑色，与 Primary 按钮的文字同色。环由按钮自己摆在整数像素上，停止方块按环的矩形画：Ghost 原版交给布局居中、方块按按钮正中画，按钮宽或高为奇数时两者差半个像素。下载有 1–99% 的有效进度时显示确定进度环；刚建立、尚未得到进度或已到 100% 时显示转圈。下载期间两者都带停止方块，按钮保持可用，点按即取消下载：不确认、不提示，由 worker 的 `finished(canceled=True)` 统一复位并释放下载名额；悬停提示首次下载为"取消下载"、Application Update 为"取消更新"。安装是原子替换的提交点，不可取消：转圈不带停止方块，按钮仍保持主题色底（禁用的灰底上看不清转圈），点击由页面忽略，悬停提示"安装中"。页面每次刷新都会重设按钮文字和可用性，进度环显示期间按钮只记下这两项、收起时再还原，不能先禁用再启用——禁用会丢掉正在进行的按压，点下的取消就落空了。确定进度环使用 `ProgressRing` 自带的 150 ms 属性动画（Ghost 关掉了它，这里保留），从当前显示值追到最新目标值，不能瞬间跳变；环收起时直接归零，下次出现不从上次的位置倒退。打开和卸载仍显示状态文字，按钮禁用，底边显示不确定进度线。进度线与 Update Toast 同一画法：高 3 px，轨道和亮段都铺满按钮全宽，只由按钮自己的 5 px 圆角抗锯齿裁切，两端跟着圆弧走；亮段在中间时是平头，不另加圆头；按钮禁用时仍使用当前主题色。卡片和详情页必须从同一组状态读取，不能各自维护进度。

正在运行的应用：点「更新」时先确认一次，下载期间照常可用，替换目录前才强制关闭（下载期间重新打开的也关）；「确认卸载」框补一句会被强制关闭。自定义的 Application Install Location 不可用时，页面顶部一直挂着提示，"下载"按钮置灰，Application Home Card 点开时提示位置不可用，不删除固定。页面在显示时重查可用性，变了才重读安装清单。

Application Launch 在后台线程读取本机安装状态并执行 Open Action；程序要管理员权限时（`Popen` 报错误 740）才改经 `startElevated()` 弹 UAC，等 UAC 期间不握 `_installedLock`（页面在打开期间不允许安装、卸载同一个应用），拿到的 `ElevatedProcess` 与 `Popen` 一样记进 `_launchedProcesses`，仍在运行时再打开只唤起窗口、不再弹 UAC。UAC 里点「否」抛 `ApplicationLaunchCanceled`：页面不提示，Application Home Card 也不弹出主窗口。详情页打开预设同样走这条路径并共用 `_launching`，预设打开期间卡片、详情按钮和预设按钮一起禁用。主页的 Application Home Card 和托盘里对应的 Tray Card Shortcut 也一样：`executePinnedCard()` 不返回结果，只在后台读取安装清单并执行，失败时发 `pinnedCardFailed`，由 MainWindow 弹出主窗口；应用正在下载、安装或卸载时直接提示，不去等锁。完成或失败后通过 Qt Signal 在 GUI 线程恢复卡片和详情按钮；线程创建、启动失败和页面关闭也必须清理 `_launching`，不得留下永久禁用的按钮。首次启动不等待或检查可见窗口，无窗口或仅托盘运行的 Application 仍属于正常启动；只有重新打开仍在运行的进程时才尝试唤起已有窗口。

Application Store 首次显示前同步计算"已安装"和"全部应用"两个网格的最终列数，避免先按旧宽度单列绘制再重新排列。"首次显示前"包括主窗口切页截快照的那一刻：DrillIn 先把尚未显示的页面缩放到位再 `grab()`，此时 `showEvent` 还没来，所以页面隐藏时收到的尺寸变化必须当场重排，否则过渡里会先看到一张卡片占满一整行。页面可见后的尺寸变化仍由现有布局定时器合并，不为修复首帧闪动持续同步重排。

AppStorePage 本身不滚动：选项卡栏固定在顶部，"已安装"和"全部应用"各自是一个 `ScrollArea`，各自记住滚动位置。两个选项卡曾经共用整页一个滚动区，结果是：QStackedWidget 取两页中较高的一页作为高度，"已安装"下面会多出一整片空白可以滚；切换时高度变化会把横移当场掐断；截快照只能截到列表顶部，从列表中段进详情时画面会跳；进出详情还得放开再抓回外层的触控手势。不要改回整页滚动。

应用市场有两种切换动画，按层级区分：选项卡（"已安装 / 全部应用"）、分类（"推荐 / 全部"）和分页是同级之间的横移，按序号决定方向，180 ms `OutCubic`；进入应用详情是往下一级走，用 QFluentWidgets 的 DrillIn，与主窗口切页一致。DrillIn 曾被换掉过：当时进详情要把整页滚动区缩到一屏高，截快照和动画用的是缩之前的尺寸，DrillIn 把快照拉伸到容器大小，详情页先扁一下、动画结束时"啪"地拉长。现在容器尺寸在进出详情时不变，测试逐像素比对 DrillIn 的进场快照与动画结束后的真实页面，改动详情页结构时必须保持它通过。分类和分页的横移只在网格上叠两张快照，网格本身立即换好并保留占位隐藏，不做第二套卡片。网格不预留高度：它占的位置在横移的同一条 180 ms `OutCubic` 里从旧页高度过渡到新页高度，两张快照按当前高度裁切，分页条跟着滑，既不跳也不留空白；途中反向时从当前高度接着走。这是横移期间唯一的逐帧重排，只挪动网格下面的分页条，用 `setFixedHeight` 打脏标记由 Qt 合并。不要改回"预留一整页高度"：最后一页卡片少时分页条会离内容很远，单列时隔着四行空白。换分类或翻页后，若分类栏已滚出视口，就平滑滚回分类栏，让新内容从头显示；分类栏仍在视口内时不滚动，也不滚到广告横幅所在的最顶部。两种堆叠切换都必须能在过渡途中反向：过渡期间 `currentIndex()` 仍是旧页，需要"当前选项卡"的地方以选项卡栏的当前项为准。

"全部应用"与"已安装"一样有空状态卡片：搜索无结果时提供"清除搜索"，目录加载失败且没有已知目录时提供"重试"，加载中只显示说明，"推荐"为空而目录里有应用时提供"查看全部"。

广告触控的 QApplication 全局事件过滤器只在 Application Store 可见时安装；页面隐藏或关闭时移除，避免其他页面的全部输入事件继续经过广告层。它只接手指落在横幅可见部分上的触控，以手指下实际的控件（`QApplication.widgetAt()`）为准，不能只比坐标：横幅滚到选项卡栏后面时，手指点"已安装"或"刷新"曾点中藏在下面的"查看软件"或换广告箭头；横幅被弹窗或菜单盖住时同理。

`ApplicationStore.installZip()` 是安装与更新的共同提交点：先校验并解压到 `.staging-*`，已有版本先改名为 `.backup-*`，再原子替换目标；失败时恢复备份。启动扫描会恢复未完成替换留下的备份并清理残留操作目录。

### Client Update

Client Update 与 Application Store 的 Package 下载共用 `app/common/update_download.py` 中的 `UpdateDownloadWorker`。它只接受全程 HTTPS 的下载，调用方必须传入 `validator`：Client Update 用 `validateClientUpdateZip`，它放在轻量模块里，MainWindow 不能为此提前导入 `application_store`。支持分段的下载默认以 8 个工作线程开始；后续智能扩容和全局并发限制仍由共享下载器统一控制，不能按界面各自复制线程配置。

**`app/common/incremental_update.py` 独占 Client Update 的增量路。** 正式版先走它，走不通才走整包下载，理由见 `docs/adr/0020-incremental-client-update.md`。`latestRelease()` 同时问 GitHub 和全部镜像要 Release List：GitHub 自己答了就用它的，没答时要两家镜像给得一字不差才算数（同一家的几个域名算一家），两家对上之后再等 2 秒、取版本最高的；版本号只从清单里的文件名读。`UpdateWorker` 有它的答案就用它，更新接口（`UPDATE_API`）只用来补更新日志：版本对不上或 5 秒内没答就没有日志，提示里也没有「更新日志」按钮；定不下来才用更新接口的结果。`IncrementalUpdateWorker` 继承 `UpdateDownloadWorker`，只换下载什么、放到哪、怎么核对（`_aim()`），不另写下载器：谁先答复这一版的清单先从谁下，文件和清单对不上或断了就换下一个。它在 `UPDATE_DIR` 的 `staging-<随机>` 里拼出完整的新版本，没变的从 `APP_DIR` 硬链接、不行再复制，变了的不全在增量包里就下载完整的 ZIP，拼完逐个和 `files.txt` 核对，交给 `UpdateApplyWorker` 的是这个目录。`djcat.exe` 永远不硬链接：反弹窗拦截会原地改写它，连着的备份会一起变。任何一步失败都清掉暂存、记日志、自动改走整包下载；这时更新服务器还没有这个版本就直说，不下旧包。

**`app/view/components/update_toast.py` 独占 Update Toast。** Relocation Toast 是同一个组件去掉按钮的子类 `RelocationToast`：进行中没有 ×，成功 5 秒后自动收起，失败留着等用户关。Client Update 下载从开始到完成或失败都由同一张卡片表达，MainWindow 只给标题和正文、接 `installClicked`／`retryClicked`；不用 `StateToolTip`，也不另弹「下载完成」或「下载失败」的 InfoBar。下载中没有 ×；宽度在开始时按最长的进度文字预留一次，进度刷新只换文字不重新量尺寸。没有有效百分比（连接中、服务器不给总大小、重试中）时显示不确定线，确定进度沿用应用市场按钮的 150 ms 属性动画。换状态时先藏起按钮容器再换按钮，并在 `_adjustText()` 之后再 `adjustSize()` 一次，少了任何一步卡片都会停在被撑宽的尺寸；随后照 InfoBarManager 的规则重摆位置，滑入或下落动画还在跑时只改它的终点，不直接 `move()`，否则卡片会被动画拉回按旧宽度算的位置（下载一开始就失败时必然发生）。卡片在场时检查到同一版本不再弹「检测到新版本」，下载中别的版本也不弹。结构借鉴 Ghost Downloader 3 的 `progress_toast.py`，来源见文件头。

**WinUI Preview 与正式版的更新各走各的。** 正式版问 `UPDATE_API`（宝塔脚本维护，版本和包地址都固定）；打开「关于」里的「接收 C# 通道的更新」（`cfg.receiveWinUIPreview`，默认关，打开前确认一次）后，`UpdateWorker` 再问一次 `PREVIEW_UPDATE_API`，两边都有新版本时各弹一张「检测到新版本」，正式版在上，更新哪个由用户选；点了其中一个，另一张跟着收起，下载期间不再弹。比正式版旧的预览版不报（Promotion 之后）。预览接口出任何错都只记日志、照正式版的结果来；预览包用接口给的地址下载并核对 SHA-256。

**从 DJCat 打开的程序不得继承 `APP_DIR` 作为工作目录。** 有进程的工作目录或可执行文件在里面时，Windows 不许给 `APP_DIR` 改名，更新器的整目录换名就整次退回（5.2.2 升 5.2.3 时，主页卡片打开的程序继承了 DJCat 的工作目录，就这样失败过）。所以 `djcat.py` 启动时把工作目录换到用户文件夹，资源和配置一律按绝对路径取；「启动程序」的 Home Action 和 Process Guard 没填工作目录时经 `programWorkingDirectory()` 用程序所在的文件夹，只写程序名的和 Shell 命令跟着 DJCat。点「立即更新」时，可执行文件在 `APP_DIR` 下的进程（Portable Mode 的 Installed Application 就装在 `APP_DIR\DJCatPro\Program`）先列出来确认一次，`UpdateApplyWorker` 在启动更新器前强制关闭；`_applyUpdate()` 先让 Process Guard `holdLaunches()`，刚关掉的被守护程序不会在更新器动手前被拉回来。这些应用自己再拉起的、可执行文件在 `APP_DIR` 外面的程序会继承应用的工作目录，不在关闭之列，挡住时由更新器报告被占用。

Client Update 下载完成后，MainWindow 使用后台 `UpdateApplyWorker` 解压更新 ZIP 到暂存目录并启动 `updater.exe`，期间显示不可取消且只含不确定进度环的蒙层弹窗。确认更新器进程创建成功后才关闭 DJCat；启动失败时关闭蒙层并保留当前进程显示错误，不能在 GUI 线程等待更新器启动。更新包在更新器进程创建成功之后才删除，任何一步失败都还能重来；残留的包由下次启动的 `clearUpdateDirectory()` 清掉。

`updater.exe` 的提交点是整目录换名，不是逐文件复制：更新包换名到 `<APP_DIR>.new`，原目录换名为 `<APP_DIR>.backup`，再把新目录换成 `APP_DIR`；失败时把备份换回去。更新器不能从 `APP_DIR` 里面运行，它先把自己复制到 `%TEMP%\djcat_updater` 再以 `CREATE_NO_WINDOW` 重启；路径比对前把 `/` 规范成 `\`。

Portable Mode 的 `APP_DIR\DJCatPro` 在换名前**改名**进新目录，不是复制。安装目录不可写时申请提权；提权后必须借 `Shell_TrayWnd` 的令牌用 `CreateProcessAsUserW` 降权重启 DJCat。更新失败时更新器在 `APP_DIR` 写 `update-failed.txt`，MainWindow 启动时用 `takeUpdateFailure()` 读走并提示一次；换名因为被占用而放弃时，原因写成"安装目录正被其他程序占用，请先关闭从电教猫打开的程序"。以上理由见 `tools/updater/updater.c` 文件头和各函数注释。

整目录换名会把 Inno Setup 放的 `unins000.exe`／`unins000.dat` 一起换掉，更新一次以后 Windows「设置 › 应用」里的卸载入口就指向不存在的文件。`unins000.dat` 只认得安装那一刻的文件，不能带进新目录。所以 `updater.exe` 自带卸载（`--uninstall`，先问一句，再从 `%TEMP%` 里的副本动手），`djcat.py` 每次启动经 `app/platform/uninstall_entry.py` 核对入口：`InstallLocation` 是本目录、而 `unins000.exe` 不在时，改指 `updater.exe --uninstall`，显示的版本一并改对；重新运行安装包会换回 Inno Setup 的。换名之前就做不下去时（UAC 点了「否」、更新包移不出来），更新器也会把原来的版本再打开，不会让电教猫就此消失。卸载不删 App Data Directory（与 Inno Setup 的卸载相同），只有入口说的就是这个目录时才删入口和快捷方式。

`restoreUpdaterBinary()` 只为从旧版本升上来的那一次保留：旧更新器仍会留下 `updater.exe.old`。新更新器不再改名自己。

**`app/common/anti_popup_block.py` 独占反弹窗拦截的规则。** 开着时的伪装产品名默认 `DJCat Pro`，`randomDisguisedName()` 换成英文词拼接加一位 2–9 数字的随机名；`desiredProductName()` 给出目标名（开=伪装名、关=`APP_NAME`），`needsReapply()` 用 `exeProductName()`（只读读取磁盘上现有产品名，读不到返回 None、不触发）比对决定要不要重套，`tipShouldShow()` 决定反拦截提示显隐。它不写文件：运行中的 exe 被锁，改写交给 `updater.exe` 的 `--stamp-product-name` 模式在退出后做——从现有版本资源重建 VS_VERSIONINFO、只换 ProductName/FileDescription、带备份校验和失败回滚，再降权重启（和 Client Update 共用那套等待退出、提权、降权重启）。界面开关、换名按钮和反拦截提示由设置页拥有：提示经 `SettingSectionView.addTip()` 放在根 Section 最前面，随根页滚动、随根页一起被推走，藏起来时连同它和第一行之间的间距一起收掉；配色照 InfoBar 的 Warning 档，黄色只为醒目。「前往开启」不替用户进去：只在根页把「反弹窗拦截」导航行描边（与 Setting Suggestion 同一个 `SettingCardHighlight`），看不全时才经 `scrollCardIntoView()` 滚到露出来。开关所在的「反弹窗拦截」是根下叶子 Section、可被设置搜索搜到。开/关/换名都要重启，由 MainWindow 的 `_applyAntiPopupBlock(silent=)` 起 updater 后退出；Client Update 把目标名作第 6 个参数交给 updater，换完目录重启前顺带重套，省一次重启；启动自检 `_checkAntiPopupBlockAtStartup()` 发现被更新或重装还原了就弹一次 InfoBar 让用户「立即恢复」，不静默自动重启以免成环。源码运行和非 Windows 只存设置、不改 exe。管理模式分自动/手动（`cfg.antiPopupBlockMode`，默认自动）：手动管理用 `randomDisguisedName()` 随机换名或 `normalizeCustomName()` 校验过的自定义名（最低校验：非空、不等于诚实名，不拦中文）；自动管理按 `cfg.antiPopupBlockRotateDays`（默认 3，1–30）在**启动时**经 `startupRotationPlan()` 判到点，由 MainWindow 的 `_maybeAutoRotateDisguise()` 换随机名重启，**先把 `cfg.antiPopupBlockRotatedOn`（上次换名日期）落定再重启**以防改名失败时成环，启动时和静默启动时的 Application Lifecycle Event 等它判断完、不用重启才派发（`_finishStartup()`），先派发的话重启回来又做一遍；到点语义与 `interval_tasks` 同形（经 `clock.py`、错过只补一次、基线落未来当时钟错）。切模式、改间隔不重启。开机静默启动时轮换重启必须仍静默：`_applyAntiPopupBlock(silent=True)` 给 updater 传静默标志，updater 重启带 `--silence`，否则主窗口会在教室投影上凭空弹出。理由见 `docs/adr/0014-anti-window-close-productname-disguise.md`。

### CI

`updater.exe` 由发版流水线在 windows-2022 上用 MSVC 构建，本地不需要环境。`.github/workflows/tests.yml` 在每次推送和 PR 时跑全量测试并用同样的命令构建一次 updater（`windows.yml` 的 `install` 任务拿它真的更新和卸载一遍）；`main.yml` 发版前通过 `workflow_call` 再调用它。编译和打包在 `build.yml`，`main.yml` 用它编译要发布的版本，也用同样的代码编译一个 0.0.1，发布以后由 `try-update.yml` 让 0.0.1 自己更新上来，正常一次、`hosts` 里挡住 GitHub 一次。正式 Release 的附件必须一次带齐，其中 `SHA256SUMS.txt` 是增量更新认版本和核对文件用的。`main.yml` 本身在发版触发路径里，改它合并到 main 时若没改版本号，`prepare` 会因 tag 已存在失败退出，不会发版。工作流里每条原生命令单独占一步；Windows 上的 offscreen 测试需要 `QT_QPA_FONTDIR` 指向系统字体目录。

### AI Markdown

Conversion Log 提升为 Prompt Example 必须在同一事务里完成状态变更和插入，且只在状态真正改变时插入（审批页双击或开两个标签页都会重复提交）。Prompt Example 的新顺序必须恰好是当前示例的一个排列。整理记录的过期清理挂在写入路径上（每天至多执行一次），不能只挂在管理员打开的页面上。

**`server/ai_images.py` 独占 Image Marker 的写法和 AI 整理图片的存取。** 发给模型的是系统提示词（Prompt Template 加 Custom Markdown Style）、每条 Prompt Example 一问一答两条消息、最后是老师的正文；图片只能放在消息里，所以示例不再拼进系统提示词。带图的消息先放正文，再按编号每张图前垫一句「【图N】：」；不带图的消息仍是纯字符串，纯文字请求与以前一字不差。老师的请求在 `images` 里按 Image Marker 附图：至多 `MAX_REQUEST_IMAGES`（5）张、每张至多 1.5 MB，标记必须出现在正文里，不合格整次 400、不扣额度；请求上限 12 MB，Nginx 的 `client_max_body_size` 要跟着放到 12m。图片按内容哈希存在数据库旁的 `ai-images/logs`、`ai-images/examples`，行里只存 `[{n, file, marker}]`（`marker` 是 〔图N〕 这类非标准写法时才存）；加进示例时从 logs 复制一份到 examples。整理记录的图和待审记录一样 30 天后清掉，已审批的记录只清图、留文字；没有行引用的文件随清理删除，写入不满一小时的不删（请求可能刚存图、还没提交那一行）。Prompt Example 的图保存时写成文字（docs/adr/0017）：每张图在 `images` 里带一段 `text`，管理员没填的由 `_storeExampleImages()` 在开事务之前让整理模型看图写好（几张一起问、120 秒内放弃），写不成就整次 400、什么都不存；整理和 Example Denoise 只发这段文字，接在示例输入后面写成「【图N】（这张图片已转成文字）：…」，不再发图，所以示例的图不限总数，只限一条示例至多 `MAX_REQUEST_IMAGES`（5）张。之前加入、还没有 `text` 的图照旧按图片发：提示词示例页这时多一个「图片转成文字」按钮，`_describeOldExampleImages()` 一次全部问完再在一个事务里写回，期间被改过的示例跳过（它保存时已经写好了）；打开所在示例保存一次也行。编辑页在每张图下面显示这段描述，可以改，清空等于让模型重写。审批页（RLHF 模式、加入示例、编辑示例）的表单字段 `image` 是 `n|log:<文件>`、`n|example:<文件>` 或 `n|data:…`，只认这条记录自己的图，每张图的 【图n】 必须在输入里。页面打开时把整条记录只用一种括号写的标记换成 【图N】，图片用的那种括号与老师自己写的 【图N】 冲突时不换。Image Marker 的检查、一键修复、上传压缩（长边 2400 px、1.5 MB 以内的 JPEG）和输出预览都在 admin.js 里：只有输入里没有或重复的标记算问题（投送时会原样显示成文字），丢了、乱序、加粗只用灰色标出；一键修复只删多余的、去掉加粗，不补图。预览照投送的方言排版（docs/adr/0015），列表照 CommonMark 按正文起始列嵌套、每层无序列表都是同一个圆点，颜色挂在类名上，后台 CSP 不允许 `style` 属性。

Built-in Example 由 `builtin` 列标记，建库和「恢复默认示例」时写入，Example Denoise 永不挑它。Prompt Example 的 `source_log_id` 记它来自哪条 Conversion Log；加列以前的示例按内容和已加入的记录一字不差才认来源。Example Denoise 用整理模型（`response_format: json_object`、是否思考由确认框里的开关定（默认开，开时固定 `reasoning_effort: low`），思考过程不给页面，120 秒内放弃并单独提示超时以免撞上 150 秒的网关超时）只给建议：结果连同每条示例的指纹交给页面，确认时指纹变了（期间改过或删了）就跳过，删掉的示例的来源记录改为未通过。

节假日豁免按 **Working Day** 判断：先查国务院放假安排（holiday-cn 数据），安排里没有的日子才按周末兜底；不能用 nager.at。日历拉取失败也要记下当天已试过，没拉到的年份保留已知日期。

AI Markdown Conversion 失败时由服务端按 DeepSeek 的回应归因：只有 DeepSeek 离线（连不上或 5xx）才说"不是我们的问题"，4xx（密钥失效、余额不足、提示词超长）要请管理员处理。客户端收到服务端 JSON 就原样显示；5xx 且没有 JSON 时显示基础服务器离线；一个回应都没收到时先提示检查本机网络。

AI Markdown 数据库的 schema 初始化缓存同时使用文件身份和 SQLite schema version；同一路径下的数据库文件被替换后必须重新初始化，普通额度和请求记录写入不能反复触发 schema 初始化。

IP Location 由 `server/ip_location.py` 查随服务端发布的 ip2region IPv4 离线库 `server/ip2region_v4.xdb`（Apache-2.0 或 MIT，许可证 `server/ip2region_LICENSE.md`），不调外部接口；`api.djcatpro.top` 没有 IPv6 地址，所以不带 IPv6 库，服务端加了 IPv6 时要一并换上。来源 IP 取 Nginx 设置的 `X-Real-IP`：Nginx 用自己看到的地址覆盖它，后端只监听 127.0.0.1，所以可信。`machines.last_location` 为 NULL 表示加上属地以来还没上线过（后台显示「—」），空串表示上线了但属地查不到（显示「未知」），两者不能混用。换数据就是换掉 xdb 文件并升 Server Version；整个仓库压缩包要留在 Server Update 的 64 MB 下载上限以内。

一台机器的上限一律经 `_dailyQuota(machineId)` 取：先查 `quota_overrides` 表，没有才用 `_defaultDailyQuota()`（设置键仍叫 `daily_limit`）。Quota Override 可以是 0，取上限的地方不能写 `limit or 默认值` 这类真值判断，否则停用的机器会回到默认额度。`/quota`、整理请求的 `X-RateLimit-Limit` 和后台表格都报这台机器自己的上限，所以 Quota Override 只需一次 Server Update，客户端不用跟着升级。

### Error Report

**`app/common/error_report.py` 独占客户端的 Error Report。** `djcat.py` 的 `exceptionHook` 在记日志之后、发 `signalBus.catchException` 之前调用 `reportError()`；另外发 `catchException` 的地方（目前只有设置页的开机启动）也要先调它，因为"软件可能遇到异常"的 InfoBar 告诉用户报错会自动发出。`reportError()` 只在发行版里上报（`isPackaged()`），源码运行和测试不得往线上服务端发；在后台线程里 POST，不跟随跳转，失败只记日志。同一次运行里按异常类型和每一帧的文件、函数、行号去重，最多发 20 份。路径换成相对 `APP_DIR` 的写法、用户目录换成 `~`；不发日志，日志每行都带时间。

**`server/error_reports.py` 独占服务端的 Error Report。** `POST /error-reports` 只在 API 域名上接收，机器标识照 AI Markdown 加盐成 Machine Identity 再存。Error Signature 在服务端算：异常类型 + 去掉路径、`0x` 地址、长十六进制串和所有数字后的消息 + 每一帧的"文件:函数名"；文件去掉安装位置（`site-packages/` 之前的部分、绝对路径只留文件名），不取行号、回溯全文或日志。改归并规则会把已有的组拆开，改之前想清楚。每组按（组, Machine Identity, 日期）各一行累计次数，组里只留最近一次的消息和回溯。一台机器一天最多 100 次、全站一天最多新出现 200 组，超出返回 429；过期（90 天）清理挂在写入路径上，没有出现记录的组随之删除。

### 管理后台

`server/templates/admin_base.html` 拥有 Admin Console 的共享导航布局；`server/static/admin.css` 和 `server/static/admin.js` 拥有后台共用的导航、表格拖拽和异步交互，不在各页面模板复制相同逻辑。移动端打开侧边栏时锁定页面滚动，但导航列表本身必须保留独立的纵向触控滚动。

后台整页用衬线，控件、表格和仪表盘数字也不例外，只有代码、链接和提示词编辑框用等宽。西文用 Anthropic Serif：40px 起的大字用 Display，其余用 Text，`server/static/fonts/` 只放页面用到的 6 个字重的 WOFF2，新增字重从原始字体包转换。它没有汉字，中文用思源宋体（Noto Serif SC，OFL）的一个整包：GB2312 子集、可变字重截到 400–600，后台界面的汉字都在里面，子集外的生僻字落到系统宋体；改界面文案用到 GB2312 以外的字时要重新出子集。中文句子里的弯引号也交给它显示成全角，靠的是同一文件挂上 `unicode-range` 的第二个 `@font-face`。后台响应一律 `no-store`，唯一例外是 `/static/fonts/` 下成功返回的字体，按一年 `immutable` 缓存，所以换字体文件时要连文件名一起改。

后台能不刷新就不刷新。异步表单（`data-async-form`）的结果由服务端 JSON 决定页面怎么变：`redirect` 表示成功后跳到别的页面，提示经 flash 带过去，失败时停在原页不动；`fill` 把值写进 `[data-fill]` 输入框；`replace` 用服务端渲染的 HTML 换掉 `[data-replace]` 的内容，排序表、确认框和异步表单的事件都挂在外层，换进来的新行照常可用。`watch` 表示事情在服务端后台做，页面开始看同名的进度条（见「长操作的进度」）。后台的 CSP 不允许内联脚本，页面交互只能写进 admin.js。编辑长内容用独立页面，不在排序表里插行内编辑表单。

所有排序接口都接收 admin.js 提交的 `item_id` / `expected_item_id`，页面不得改写 `window.fetch` 去适配别的载荷格式。

表格搜索（`data-table-search`，目前只有提示词示例页）在浏览器里按行上 `data-search-text` 的完整正文即时筛选，不按截断显示的单元格；有搜索词时停用拖拽和方向键排序，因为排序提交的是完整顺序，只看得到部分行时拖到哪里难以预料。行被删掉或被服务端换掉后照当前搜索词重新筛，条数显示「匹配数 / 总数」。

确认框（`data-confirm`）只有确定和取消；要在确认时顺带选一项的，把选项放进表单里的 `[data-confirm-options]`，确认框打开时把它搬进来显示、关上时搬回表单原处，值随表单提交，同一页面里下次打开仍是上次的选择。

admin.js 提交的表单里，控件不能取名 `action` 或 `method`：同名控件会遮住 `form.action`／`form.method`，请求就发到了 `[object RadioNodeList]`。一个表单有多个提交按钮时（如专属额度弹窗的「保存」和「恢复默认」），`submitAsync()` 带上按下的那个；它先取 `FormData` 再让按钮进入加载态，因为禁用的按钮不会被收进表单数据。

Catalog Order 由 `server/app_store.py` 按稳定 ID 写入数据库。拖拽和键盘排序提交完整新顺序及原始顺序快照；服务端在事务内核对原始顺序，过期快照返回 HTTP 409。保存失败或拖拽取消时，浏览器恢复原顺序；拖拽浮影只是临时视觉状态，不参与命中测试或持久化。Application Preset 排序必须限定在所属 Application 内。

### 长操作的进度

**`server/job_progress.py` 独占同步预览版和 Server Update 的进度。** 这类操作在后台线程里做，POST 当场返回 `watch`，不占着请求等（装依赖、搬包都会超过 Nginx 的时限）。进度写在数据库旁的小文件里（`preview-sync.json`、`server-update/progress.json`），因为 gunicorn 有两个 worker，也因为刷新页面要接着看：页面由服务端用 `_job_progress.html` 先画好当前的样子，`admin.js` 的 `watchProgress()` 再每秒问一次 `data-progress-url`，期间停用带 `data-progress-start` 的按钮。「还在做」以锁有没有被拿着为准：文件在而锁空着，就是进程中途没了，照实说没做完。结果先写下、锁后放开，进度写不下去不打断正事。每一步占进度条一样长，步骤里知道总字节数才往前走，不知道时只报已经做了多少，不猜百分比。

### 服务端更新

**`server/server_update.py` 独占 Server Update。** 服务端自己从写死的 GitHub 仓库下载、替换代码并给 gunicorn 主进程发 `SIGHUP`，理由见 `docs/adr/0006-server-self-update.md`。仓库地址不得改成可配置：后台密码泄露时，攻击者最多只能把服务端更新到已发布的版本。是否提供更新只看 Server Version（`server/version.py`，与 Client Version 各自编号），同版本号的新提交不提示。点「更新」时页面交回检查时读到的提交，服务端只装这一个，并先用 compare 接口确认它在 main 上：GitHub 按提交号也能取到 fork 里的提交，不核实就等于能装任意代码。`SERVER_COMMIT` 由 `.gitattributes` 的 `export-subst` 在压缩包里填上，更新后按换上的 `version.py` 报版本，与新 worker 读到的一致。

一次更新的顺序是下载并只取 `server/` → 依赖有变化时 pip 安装 → 用数据库副本试导入（导入 `ai_markdown` 就会迁移表结构，不能连正在用的数据库）→ 备份数据库（数据库旁的 `server-update/`，留 3 份）→ 当前代码连同记录存进一个快照目录 → 逐个原子替换，中途出错全部复原 → 快照目录一次改名成为上一版本 → 记下要等哪个版本启动 → `SIGHUP`。任何一步失败，旧代码都原样保留；复原不了的时候保留快照并在报错里给出路径，不删唯一的旧副本。pip 不设超时，被杀到一半会留下装了一半的 `.venv`。只写包里的文件，`.venv`、`data/`、宝塔的配置文件和 `__pycache__` 永远不碰；新版删掉的文件只按上一次更新记下的清单删除，第一次更新一个都不删。回滚就是当前版本和上一版本对调，不还原数据库、不降级依赖。同一时间只能有一个更新或回滚，后来的直接失败而不是排队。

页面等新 worker 报出新版本才刷新：进度里带着 `awaitVersion` 时，`admin.js` 轮询 `/admin/server-update/running`，不能一换好文件就跳转，否则刷新出来的还是旧 worker；也不能改成只问 `/progress`，回滚到 1.9.2 以前的版本时没有这个地址。结果由新 worker 画页面时说一次，中途关掉页面、后来再打开也看得到。gunicorn 不能开 `preload_app`，`graceful_timeout` 要放到 150 秒，否则 `SIGHUP` 换下的旧 worker 会打断进行中的 AI 整理；新版若升级了 gunicorn 本身，`SIGHUP` 换不了主进程，页面提示到宝塔面板重启。

### WinUI Preview 的发布

**`server/preview_channel.py` 独占 WinUI Preview 的同步和公布。** 只认 GitHub 上标记为预发布、标签是 `vX.Y.Z-pre.N`（X 从 6 起）、附件 `DJCat-Pro-<标签>-Windows-x86_64.zip` 传完且带 digest 的 Release。顺序固定：下载并核对 digest → 签名上传到雨云对象存储（名字带内容哈希，不覆盖旧包；按 8 MB 分片，断了只重传那一片，与宝塔脚本用的 aws 命令行相同。整包一次 `PUT` 在服务器上行慢的时候会发送超时，而且 requests 发送时用的是连接超时那个数）→ 不带密钥重新取一次再核对 → 改写公布的版本；任何一步失败，正在提供的版本不变。每个 gunicorn worker 收到第一个请求后起一个后台线程，满一小时才做，靠数据库旁的 `preview-sync.lock` 保证同一时间只有一个；Server Update 的试导入不会触发联网。对象存储的地址和密钥整份用 `DJCATAI_SETTINGS_KEY` 加密存放，后台不再显示；换了地域节点必须重填密钥。客户端接口放在 `/app-store/client-preview`，因为 Nginx 只转发固定的几个路径。

### 配置和文件

`app/config/paths.py` 是 App Data Directory 及其所有派生目录的唯一来源。其他模块使用 `CONFIG_PATH`、`LOG_DIR`、`PROGRAM_DIR`、`APP_STORE_CACHE_DIR`、`HOME_CARD_ICON_DIR` 和 `PASTED_IMAGE_DIR`，不得自行重新拼接另一套根目录。`PASTED_IMAGE_DIR` 的文件夹名就是正文里短名字的前缀，改名会让已有的投送找不到图。`PROGRAM_DIR` 只是默认的 Application Install Location，实际位置经 `install_location.installLocation()` 取。`rebasePaths()` 是 Storage Migration 与 Application Relocation 共用的路径改写规则。

Storage Migration 的安全约束：

- 迁移必须发生在 `qconfig.load` 之后、进程退出阶段；运行中的模块仍使用启动时的路径常量。
- `migrateAppData()` 先 `logger.remove()` 再复制：日志在 App Data Directory 里，开着的日志文件复制不全，Windows 也不允许给还开着文件的 Portable 源目录改名。迁移之后的退出日志不再落盘。
- Installed → Portable 先写入 `.migrating`，成功后再提交为 Portable 目录；失败时清理临时目录，原数据和当前模式不变。
- Portable → Installed 复制并改写目标配置成功后，才把 Portable 源目录改名为唯一 `.bak` 目录；源目录仍存在时下一次启动仍保持 Portable Mode。
- 只改写配置值中位于旧 App Data Directory 下的绝对路径，不改写普通文案或外部路径。
- 每次启动只读取当前 App Data Directory 的 `UserConfig.json`；迁移后的 Installed Application 连同清单和安装目录继续支持打开、更新及卸载，不回退读取旧模式目录。

**ImageCache** 拥有应用图片和临时 Package 所在缓存根目录的清理互斥。设置页「应用」里的「缓存」卡片是 Cache：ImageCache 加上可清理的日志。存在下载或安装操作时整次拒绝，日志也不清；设置页只发出用户意图，显示 `ImageCache.size()` 与 `clearableLogSize()` 之和。点删除按钮先弹「清除缓存」确认框；有下载或安装时直接报错、不弹框，点「清除」后 `clearAppStoreCache()` 仍在锁里再查一次。

Pasted Image 不属于 Cache：它在 App Data Directory 的「粘贴图片」文件夹，不在缓存根目录下，清除缓存不碰它，只由启动时的清理按 Projection Snapshot 删除。

Application Home Card 的图片由 MainWindow 的 `_refillPinnedIcons()` 补齐，不等 Application Store 页面加载目录：清理缓存后和每次启动各跑一次，还在的图片刷新修改时间（ImageCache 7 天自动清理只看修改时间，而只有应用市场核对图片时才会碰它），缺了的在后台按卡片自己存的 `icon_url` 补下，已下架的应用也补得回来。图片路径由网址算出，补下的图落回原路径，清理时不清空 `icon_path`：主页卡片手里已经读进内存的图标照常显示，不闪默认图标。显示着默认图标的 Application Home Card（建卡时文件不在）在 HomePage 每收到一次固定卡片快照时重读一次图片，所以补图完成后 MainWindow 照发快照，应用市场的图片核对在路径不变时也照发，Tray Menu 跟着主页快照换图。只有真缺图时才在后台线程里导入 `application_store`，启动不为此提前加载它。补下失败只记日志、不重试，等下次启动或打开应用市场。

**`app/common/logs.py` 独占 Log。** 日志每天一份，写在 App Data Directory 下的 `LOG_DIR`，因此 Client Update（Portable Mode 的 `DJCatPro` 被改名进新目录，Installed Mode 不碰用户目录）和 Storage Migration 之后都还在；保留 14 天。loguru 设了 `rotation` 后只在跨零点轮转时执行 `retention`，进程退出时不执行，每天开关机的电脑从不触发，所以 `configureLogging()` 启动时先按同一期限自己清一次。更新器的 `updater.log` 留在 `APP_DIR`（它可能以提权身份运行，找不准用户的 App Data Directory），同样按 14 天清、随 Cache 清理。清理 Cache 时跳过最新的一份日志：loguru 正写着它，Windows 上删不掉；显示的大小也不算它，否则清完按钮仍亮着。旧版本留在 `APP_DIR\Log` 的日志在启动时搬进 `LOG_DIR`，同名文件不覆盖。

Custom Home Card 的图标选择器用 `app/view/components/icon_grid.py` 的 `IconGrid` 一个控件绘制整个图标库，不为每个图标建 `ToggleToolButton`。`IconGrid` 按 `ToggleToolButton` 的样式表配色和 FlowLayout 的排布绘制，背景状态和图标都按设备像素缓存成位图；提示沿用 QFluentWidgets `ToolTip`。自绘的可按区域控件通过 `scroll_area.registerTouchPressTarget()` 登记，触控起滑时与按钮一样被取消按压；再提供 `showTouchPress(位置)`，「新触控」在手指按住时据此画出按下的那一格，`cancelTouchPress()` 收回时连同悬停一起收回（手指不会悬停）。

Application 图标允许使用 PNG、JPEG、WebP、GIF、BMP、SVG 和 ICO。`ImageCache` 保留普通图片已识别的 URL 文件后缀；ICO 在临时文件中由 Pillow 读取最大尺寸帧并规范化为 PNG，再原子替换到 `.png` 缓存路径。Application Store、主页和 Tray Menu 只复用规范化后的路径，不应各自承担 ICO 解码兼容。Application Store 渲染卡片、详情和广告横幅时，缓存里已有的图直接用（`ApplicationStore.cachedImagePath()` 由网址算出缓存路径，文件在就用，不下载也不解码），不等目录到达或后台逐张核对；后台核对仍照旧，坏图删掉重下后经 `imageLoaded` 换上。服务端换了图片网址而新图还没缓存时，同一个 Application 保留当前显示的图标，不退回占位。

### Projection 渲染

Projection Snapshot 的内容和活动状态必须作为同一份配置立即落盘，不能等到程序退出时保存，否则无法恢复意外退出。只有 `cfg.restoreBroadcastAtStartup` 已启用且快照内容合法、仍处于活动状态时才自动恢复；恢复关闭或快照损坏时只清除活动标记，不创建 Projection 编辑页面。没有合法快照时，手动导入入口保持禁用。

Projection 的两种正文渲染器必须保持这些共同约束：

- 左侧和顶部正文起点一致。大字号 `MarkdownView` 的内容边距固定为 4 px，与 `QTextDocument.documentMargin()` 默认值一致；普通更新日志的 MarkdownView 保留渲染器默认边距。
- 纯文本和 Markdown 正文控件都延伸到 Projection 窗口底边；外层布局不保留底部空隙，内容自身的 4 px 边距不受影响。
- 纯文本与大字号 Markdown 正文共享 96% 行高；Markdown 顶层块之间不额外留白，普通更新日志保留默认块间距。
- 全屏时纯文本和 Markdown 都使用 QFluentWidgets `SmoothScrollDelegate`，并在 viewport 上注册 `QScroller.TouchGesture`（构造时各抓一次；切到窗口化只抬高拖动阈值，不 ungrab），支持鼠标滚轮和平滑单指触控；窗口化时正文不响应滚轮或拖动滚动，只能操作垂直滚动条，正文区域的鼠标或触控拖动用于移动 Projection 窗口。
- Projection 关闭文本选择，手指拖动用于滚动而不是选择文字。
- Projection 切换正文类型或关闭时释放旧正文控件，并立即取消其远程 Markdown 图片下载；返回编辑时仍从独立的 Projection 内容快照恢复。
- 全屏时 Markdown 正文未处理的鼠标按压和拖动必须在 `MarkdownView` 边界停止，不能冒泡到外层无边框 Projection 窗口；窗口化时由 Projection 统一接管正文拖动，但短按链接和操作按钮仍需保持可用。

Projection 的 Markdown 在四处有意和 GitHub 不同，投送和更新日志用同一套，理由见 `docs/adr/0015-classroom-markdown-dialect.md`：只隔一个换行就换行（`inline.py` 把 softbreak 写成 `<br>`）；只隔空行的引用并入上一个引用或 Alert，遇到下一个 `[!KIND]` 才另起（`renderer._groupQuotes()`）；图片认 http 和 https 网址（都只连 DNS 校验过的公网地址，连接钉在校验过的那个 IP 上）、盘符路径（含中文、空格、「复制为路径」的双引号，`markdown_service` 解析前包进 `<>`）、`file:///C:/…` 和相对 `imageRoot` 的短名字，网络共享（`\\server\…`、`file://server/…`）一律不读，读这种路径时 Windows 会递上本机登录凭据的哈希；`resolveImageSource()` 是唯一的判定。和文字写在同一行的图片拆成单独一行。图片在后台线程解码成不超过 3840 宽、400 万像素的 `QImage`，回到 GUI 线程才变 `QPixmap`；显示时按正文宽度缩小、不放大，窗口变了跟着变。画图的 `_ImageView` 不能有自己的布局：`QWidgetItem` 遇到带布局的控件只问布局的 `heightForWidth`，不调控件自己的，图片会被排成 0 高。显示不出来时占位写明原因：找不到图片、无法读取图片、图片下载失败或不支持的图片地址。

Projection、Exam Countdown 和 Fullscreen Clock 共用的 `WindowBackground` 会覆盖整个窗口背景。窗口化时的 `1 px #808080` 边界线必须由该组件在主题色、纯色或图片绘制完成后最后绘制；全屏时不绘制。不得恢复为父窗口 QSS 边框，否则背景子控件会再次把它盖住。配置值 `主题色` 是历史名称，不是强调色：Projection 取跟随深浅主题的窗口底色（`projectionThemeBackground()`），Exam Countdown 和 Fullscreen Clock 不论主题都铺黑底；设置页把它分别显示为"跟随主题"和"默认黑色"，存储值不变，预览与真实窗口共用同一个底色函数。

背景图片按物理像素缩放后标上设备像素比，缓存键包含设备像素比，与主页横幅同理。解码后的原图先经 `screens.fitToScreens()` 缩到最大屏幕的物理尺寸（仍盖满屏幕），Display Window 和设置里的预览共用模块级的一份，只记最近三张；主页横幅同样只留屏幕大小的一份。Projection、Exam Countdown 与 Fullscreen Clock 的窗口化背景、图片裁剪和边框共用 8 px 圆角；首次显示前启用透明窗口表面，不依赖 Win11 系统圆角。Qt 阴影只附着在背景组件上，四周各留 12 px 透明空间，Exam Countdown 与 Fullscreen Clock 的可见内容仍为 600 × 190，Projection 初始可见尺寸仍为可用屏幕的一半；字体、布局与角落按钮按 `contentsRect()` 定位，不能把阴影空间算进正文尺寸。切回全屏（含保留任务栏模式）时清除透明边距、圆角、边框和阴影，背景重新铺满窗口。Projection 保留窗口化缩放：Windows 命中测试使用消息中的坐标，按 DPI 转为背景局部坐标，在可见圆角边界内侧 12 px、外侧 2 px 的圆角区域判断四边及四角，不将透明阴影外沿作为边框。圆角外的空白和角落按钮不触发缩放；全屏禁用缩放。

**`app/view/components/time_text.py` 独占 Display Window 的时间排字。** Exam Countdown 和 Fullscreen Clock 的时间由 `TimeLabel` 画：每个数字占一格，格宽是当前字体里最宽的数字，数字在格里居中，冒号和空格保持原宽；Setting Preview 画时间用同一个 `paintTimeText()` 和 `timeTextWidth()`。不能退回 `QLabel` 或只开 OpenType `tnum`：比例字体里 "1" 比 "0" 窄，按原宽居中时每走一秒整串都左右晃，而 `tnum` 不是每种系统字体都有。自适应字号同样按数字格量宽，走秒期间字号不变，只随窗口尺寸和全屏／窗口化切换重算。Exam Countdown 的时、分、秒都补成两位，与 Fullscreen Clock 一致。

Exam Countdown 与 Fullscreen Clock 的标题和时间在同一处、同样大（`TimerWindow` 统一按窗口高度取字号，`tests/test_timer_window.py` 检查）。Countdown Controls 不进布局，跟着时间浮在它下方 20 px：占着位置的话，上下的弹性空白会把标题和时间顶高。倒计时窗口只在按下和松开都落在空白处时才显示或收起 Countdown Controls，按钮没接住的松开（按住滑出去）也会传到窗口上。

**`app/view/components/window_transition.py` 独占 Window Transition。** 三个 Display Window 的全屏／窗口化切换，以及 Projection 的 Collapse 和从 Floating Button 恢复，都经 `WindowTransition.run(source, change, target)`；`source`、`target` 返回两端的 `TransitionSurface`，Display Window 一端由 `backgroundSurface()` 给出，Floating Button 一端由它自己的 `transitionSurface()` 给出。顺序不能换：置顶透明层先以全透明的样子显示，确认它已摆上屏幕（之后的 `repaint()` 才是同步刷到屏幕的），切换那一步里才同步画出起点快照、紧接着把真窗口调成全透明并执行 `change`；终点窗口落定（尺寸与系统一致、已 Expose，且连续两个节拍不再收到系统送来的 Expose／Resize／Move：它们晚于切换本身到达）之后，先处理掉排着的排版请求和排队调用，再同步重画整窗、截终点快照。Collapse 例外：终点在切换前就知道，`collapse()` 先摆好按钮不显示，动画层一盖上就开始形变，起点窗口只调成全透明；藏窗口、亮按钮挪到末帧画完之后，按钮先全透明亮出、落定才现身；半路取消要还原起点窗口的不透明度。Collapse 用 350 ms `InOutCubic`，其余三种是 250 ms `OutCubic`。不透明的直角起点（全屏）动画层第一次显示就带着起点画面，交接时不再整屏重画。动画进行时真窗口一次也不能重画：它虽然全透明，Qt 照样要画，4K 下整窗重画比整段动画还长，动画就只剩首尾两帧；形变完先画出末帧、再还原真窗口的不透明度、同一步里把透明层刷成全透明再藏。反过来做，任意一步都会闪出桌面或让卡片跳一下；透明层与真窗口同时画着同一张卡时，阴影和圆角边缘会叠深一层，所以两者只在相邻两次调用之间短暂重叠。透明层藏起来前必须先刷成全透明：透明窗口藏起来后仍留着最后一帧，下次显示、还没重画就先亮出来，窗口会在上一次的位置闪一下。透明层的原生窗口在构造时就建好，不让第一次点击多等。`change` 里的每一毫秒都推迟动画开始，切换路径上不要做重复工作（如重设同样的样式表）。快照经 `WindowBackground.grabCard()` 截取，不带阴影：阴影也垫在透明圆角底下，带着截会和动画层自己画的阴影叠成两层。全屏时没有阴影和圆角，直接复制窗口缓冲区里已画好的像素，不再 `grab()` 重新渲染整窗；窗口化才不带阴影地重新渲染，它最多只有四分之一屏。形变两端快照只按矩形裁、阴影也不裁，与真窗口逐像素一致；途中才按插值后的圆角裁。重绘按屏幕刷新率自限，只重画形状经过的区域。过渡期间 Display Window 和 Floating Button 的按钮看 `isRunning()` 直接忽略；开始和关闭 Display Window 不播放过渡，`start*()` 与 `closeEvent()` 调 `cancel()` 丢掉尚未执行的切换。`cfg.windowTransitionEnabled` 关掉时 `run()` 和 `collapse()` 直接执行切换。每次走完的过渡在日志里记一行点击到开始动、各阶段和最长一帧的耗时，教室实机上的卡顿靠它定位。理由见 `docs/adr/0005-window-transition-snapshot.md`。

**`app/view/components/busy_glow.py` 独占 Busy Glow。** AI Markdown 对话框和 Projection 编辑器内联整理的输入框共用同一个 `BusyGlowOverlay`；它是输入框的兄弟层而不是子控件，不碰输入框的样式表，也不要回到 QSS 渐变边框。光晕启动时用 `dialog_animation.fadeDialogShadow()` 把卡片阴影渐隐、结束时渐回。

改动 Busy Glow 前先读 `docs/adr/0002-busy-glow-custom-paint.md`。要守住的：重绘自限 60 Hz；已长出的部分是以底边中点为中心的单段圆弧，入场窗口乘进渐变 alpha，不另画遮罩；锥形渐变按周长弧长参数化，几何变化时在 `resizeEvent` 重建，动画期间只转相位、改 alpha；光晕在 `HALO_PIXEL` 倍的低分辨率缓冲里画，只有边线按设备像素描，不要退回多遍宽笔叠加；深色主题光晕按 `Plus` 加性合成、边线正常叠加，深浅主题是两套配方。

内联整理必须保存开始时的标题和正文快照；完成后投送完整结果，用户取消时先停止接收迟到信号，再立即投送快照正文。

正文里的图片换成 Image Marker 发给 AI，图片本身随请求附上（docs/adr/0016）：`_AIMarkdownRequest` 用 `ai_markdown.protectImages()` 把每张图换成【图N】（正文里老师自己写着「【图1】」时换一种括号），在工作线程里由 `loadImagesForAI()` 读图：经 `pyqt_github_markdown` 的 `loadImage()`，与投送显示同一套来源规则（Pasted Image、盘符路径、公网网址，不读网络共享），缩到长边 2400 px、透明处垫白，压成 1.5 MB 以内的 JPEG；读不到的只发标记。`resultText()`／`restoreImages()` 再换回原样，被 AI 包上加粗、斜体或删除线的标记整个换掉；AI 没写的标记那张图就不显示，不再补在末尾（AI 看得到图，没写多半是把图里的作业写成了文字）。正文超过 `MAX_AI_IMAGES`（5）张图时不整理：「整理并投送」弹提示、什么都不投送，AI 整理对话框弹框后留在原处；额度不足按原文投送时不受这条限制。内联整理和 AI 整理对话框都经它；流式显示途中看到的是【图N】，结束时才换回。

「粘贴」右边的「插入图片」用系统文件对话框多选图片，经 `ProjectionContentEdit.insertImageFiles()` 与从资源管理器复制图片文件后粘贴走同一条路：存成 Pasted Image，每张各占一行插在光标处，一次撤销。没勾 Markdown 或整理进行中时置灰。

Projection 编辑器只在自己可见且处于整理模式时查额度：显示时、勾上"整理并投送"时、AI Markdown 对话框关闭后，以及期间每 30 秒一次（跟上 0 点刷新、双倍时段起止和管理员改额度）；整理结束时直接用回应带回的剩余点数，整理进行中不查。启动恢复时编辑器不可见，不会为此发请求。它和 AI Markdown 对话框各查各的，不共享额度状态。

## Module topology

### Desktop

| Module | Responsibility |
|---|---|
| `djcat.py` | 进程入口、工作目录、单实例应用、日志、配置加载和 MainWindow 创建 |
| `app/platform/` | Windows 单实例/IPC、唤起窗口、开机启动及 Qt 运行时适配 |
| `app/platform/animation_timer.py` | Super Frame Rate Optimization：Qt 全局 Animation Tick 间隔的私有 API 适配和安全回退 |
| `app/platform/dialog_animation.py` | QFluentWidgets 蒙层弹窗的阴影复用，以及只贴两张截图的淡入淡出 |
| `app/platform/backing_store.py` | 从窗口后备缓冲复制控件位置上已画好的像素，复制不了时返回 `None` |
| `app/platform/shadow_effect.py` | Silhouette Shadow：按尺寸缓存模糊的圆角矩形投影 |
| `app/platform/menu_animation.py` | QFluentWidgets 全局 Menu Reveal 管理器适配，不改变原版展开视觉 |
| `app/platform/icon_cache.py` | QFluentWidgets SVG 图标的解析和位图缓存，只缓存资源路径和源码 |
| `app/platform/style_sheet.py` | QFluentWidgets 样式表登记：换主题不再层层嵌套，样式没变的控件不重新套用 |
| `app/platform/nuitka_signals.py` | 让打包版放开连过信号的控件：Nuitka 永久留着的绑定方法只留函数 |
| `app/platform/text_rendering.py` | Qt 大字形缓存上限，让投送的大字按位图缓存 |
| `app/platform/touch_input.py` | 「新触控」：手指按住时给指下的按钮、卡片、下拉箭头、菜单行和自绘格子画上鼠标按住时的样子；触控输入本身仍由 Windows 判定 |
| `app/platform/background_effect.py` | Background Effect：照 Ghost Downloader 给主窗口挂 Windows 透明材质，Win10 的 Acrylic 在窗口移动时暂停模糊 |
| `app/platform/processes.py` | 按可执行文件所在目录查找和强制结束 Windows 进程，标出因以管理员身份运行而结束不了的；列出当前会话里运行着的可执行文件（Process Guard 用） |
| `app/platform/elevation.py` | 经 UAC 以管理员身份启动程序，并靠进程句柄查询、等待和结束它 |
| `app/platform/uninstall_entry.py` | 启动时核对 Windows 里的卸载入口：安装包的卸载程序被更新换掉后改指 `updater.exe --uninstall`，版本号改对 |
| `app/platform/memory.py` | `EmptyWorkingSet` 修剪本进程的工作集，日志记下修剪前后的工作集和 private bytes |
| `app/platform/screens.py` | 取窗口所在屏幕，绕开 PySide 把 QScreen 挂成控件子对象的返回值启发式；把解码的大图缩到最大屏幕的物理尺寸 |
| `app/config/` | 配置 schema、常量和 App Data Directory |
| `app/common/` | 不依赖具体页面的 AI、更新下载、应用市场、主页动作和进程环境规则 |
| `app/common/incremental_update.py` | Client Update 的增量路：Release List、镜像、只下载变了的文件并拼出完整的新版本 |
| `app/common/install_location.py` | Application Install Location 与 Application Relocation 的规则：位置、校验、权限、搬动与撤回、迁移记录收尾、提交；不涉及界面 |
| `app/common/home_card_tasks.py` | Home Card Task schema 归一化、稳定 ID、触发事件和动作常量；不负责计时或 QWidget |
| `app/common/process_guard.py` | Process Guard：守护规则、后台检查、拉起和停止原因；不知道自动任务页和 InfoBar |
| `app/common/interval_tasks.py` | Interval Task：到点、下次到点和 Catch-up Run 的起算核对 |
| `app/common/wallpaper.py` | Wallpaper Task：轮换取图、文件夹导入和后台换壁纸 |
| `app/platform/wallpaper.py` | 用 `SystemParametersInfoW` 换当前用户的桌面壁纸 |
| `app/common/clock.py` | Calibrated Time、Time Offset（含 Daily Drift）和 Bell Time：所有"现在几点"的来源 |
| `app/common/pasted_images.py` | Pasted Image：后台存截图、复制图片文件和下载网页图片，当场定短名字；启动时清掉不再引用的 |
| `app/common/html_markdown.py` | 把网页／Word 粘贴来的图文写成 Projection Markdown，只留加粗、斜体、列表、表格和图片 |
| `app/common/time_sync.py` | Time Sync：NTP 查询、后台同步、何时重新同步和同步状态；不知道设置页 |
| `tools/updater/updater.c` | Client Update 的独立更新器：等待进程退出、把暂存目录整目录换名为程序目录（失败时换回备份）、重启 DJCat；另有 `--uninstall` 模式卸载电教猫，和 `--stamp-product-name` 模式供反弹窗拦截改写版本资源里的产品名（重建 VS_VERSIONINFO、备份校验回滚），可带静默标志，重启时透传 `--silence`，供开机静默启动的自动轮换用 |
| `app/view/windows/main_window.py` | 桌面组合根、导航、长期运行任务和 Client Update UI |
| `app/view/windows/application_relocation.py` | 更改 Application Install Location 的界面流程：检查、提权、确认、后台迁移和 Relocation Toast |
| `app/view/windows/memory_release.py` | 主窗口藏在托盘时交还内存的时机：十分钟后卸页面、修剪，静默启动后修剪一次 |
| `app/view/pages/` | 页面、临时展示窗口和页面级 worker 编排 |
| `app/view/pages/home_card_task_page.py` | Home Card Task 的懒加载编辑页面；不拥有调度计时器 |
| `app/view/components/task_page.py` | 三类 Scheduled Task 页面共用的列表页、任务卡片与新建对话框外壳；各页面只提供表单、数据映射和摘要 |
| `app/view/pages/timer_window.py` | Exam Countdown 与 Fullscreen Clock 共用的窗口：背景、全屏／窗口化切换、字号、角落按钮与关闭确认；子类只给配置项和各自的时间与控件 |
| `app/view/components/` | 多页面复用的 Markdown、背景、滚动和设置卡片组件 |
| `app/view/components/busy_glow.py` | Busy Glow 的几何、配色和绘制；不知道 AI Markdown 的业务规则 |
| `app/view/components/update_toast.py` | Update Toast 的三种状态、按钮和底边进度线；不知道下载、版本和安装的规则 |
| `app/view/components/frame_rate.py` | Frame Rate：数每个登记窗口每秒的重画次数，标在它的左上角 |
| `app/view/components/time_text.py` | Display Window 的时间：按固定数字格排字，比例字体走秒也不晃 |
| `app/view/components/window_transition.py` | Window Transition：Display Window 在全屏、窗口化和 Floating Button 之间切换的快照形变、动画层和交接顺序 |
| `app/view/components/setting_section.py` | Setting Section 的下钻容器、导航行、推移动画和命中高亮 |
| `app/view/components/projection_content_edit.py` | Projection 编辑器的正文输入框：「粘贴」按钮、Ctrl+V 和拖入共用的粘贴规则，以及「插入图片」 |
| `app/view/components/setting_preview.py` | Setting Preview：`MainWindowReplica` 用真实组件按主窗口当前尺寸复刻整个主窗口（主页横幅、外观、字体、软件图标四处共用）、托盘菜单与任务栏、投送／倒计时／时钟窗口（标题、正文或大时间、角落按钮） |
| `app/view/components/wallpaper_rotation.py` | Wallpaper Rotation 的概要行和编辑对话框：加图、文件夹导入、拖动排序、清空 |
| `app/view/components/asset_icon.py` | `AssetIcon`：QFluentWidgets 没有、随程序发布在 `app/assets/icons/` 的 Fluent 风格图标 |
| `app/view/components/color_dialog.py` | QFluentWidgets 颜色选择弹窗换上项目 `ScrollArea`，色板和亮度滑块登记为触控拖动目标 |
| `app/view/components/font_picker.py` | App Font 的设置卡片和字体选择弹窗：搜索、每行用字体自己写名字、示例文字 |
| `app/view/components/time_setting_cards.py` | 「设置 › 时间」的当前时间、同步状态、偏移秒数和不偏移卡片 |
| `app/view/components/setting_suggestion_menu.py` | Setting Suggestion 弹窗；选中后交回 Route，不把文本写回搜索框 |
| `app/common/app_font.py` | App Font：解析字体设置，让 QApplication 字体与 QFluentWidgets 的字体是同一串，并当场换到所有控件上 |
| `app/common/application_icon.py` | Application Icon 与 Tray Icon 的解析：主窗口、启动页、托盘与 Tray Menu“主页”共用一处 |
| `app/common/logs.py` | Log 的位置、14 天保留、Cache 中可清理的日志，以及旧 `APP_DIR\Log` 的迁入 |
| `app/common/error_report.py` | Error Report 的客户端一侧：整理调用栈、去掉安装位置和用户名、同一次运行去重、后台上报 |
| `app/common/anti_popup_block.py` | 反弹窗拦截的规则：伪装产品名的取值与随机换名、只读读出磁盘上现有产品名、启动自检与提示显隐；不写 exe、不碰 Qt |
| `app/view/components/anti_block_tip.py` | 反拦截提示：InfoBar Warning 配色的黄色卡片，文案、× 本次隐藏、「前往开启」与「不再显示」三个信号；显隐与持久化由设置页决定 |
| `pyqt_github_markdown/` | 项目内置 Markdown 渲染器；不承载 DJCat 业务规则（Pasted Image 的位置由 `MarkdownView` 以 `imageRoot` 交进来），但投送 Markdown 与 GitHub 不同的四处写在这里，见 ADR 0015 |

`app/common/application_version.py` 只包含架构和版本比较等纯函数，允许 MainWindow 在启动阶段导入。重量较大的 `app/common/application_store.py`、Custom Home Card 编辑器和 Markdown 渲染器分别在对应页面、编辑操作或更新日志首次需要时导入；`edge_tts` 依赖只在实际查询音色或合成语音时导入。

### Server

| Module | Responsibility |
|---|---|
| `server/ai_markdown.py` | Machine Identity、Daily Quota、Last Seen、AI Markdown Conversion 和管理接口 |
| `server/ai_images.py` | Image Marker 的写法与归一、图片校验、按内容哈希存取和清理、带图消息的拼装 |
| `server/ip_location.py` | IP Location：用随服务端发布的 ip2region IPv4 离线库把来源 IP 换成「省 市」 |
| `server/app_store.py` | Application Catalog、下载重定向/计数和应用市场管理页面 |
| `server/error_reports.py` | Error Report：公开的上报接口、Error Signature 归并、过期清理和「客户端报错」页面 |
| `server/preview_channel.py` | WinUI Preview：每小时同步 GitHub 上的预发布到对象存储，公布给客户端，以及「WinUI 预览版」页面 |
| `server/job_progress.py` | 后台长操作的进度文件，以及画进度条要的标题、百分比和细节 |
| `server/server_update.py` | Server Update：检查 main 上的 Server Version、下载替换、回滚，以及「服务端更新」页面 |
| `server/version.py` | Server Version 的唯一来源 |
| `server/templates/admin_base.html` | Admin Console 的共享页面结构、侧边栏和导航入口 |
| `server/static/admin.css`、`server/static/admin.js` | Admin Console 的共享样式、移动端导航、目录排序和异步表单 |

服务端模块不能导入桌面 View；桌面端通过 HTTPS API 消费服务端结果。桌面配置中的 `DJCATAI_API_BASE_URL` 环境变量只改变 API 根地址，不改变业务所有权。

## App lifecycle

### Startup (`djcat.py`)

```text
chdir to the user folder, not APP_DIR (programs DJCat opens inherit it and would block a Client Update)
  → releaseSignalReceivers (Nuitka keeps functions, not receivers, before anything connects)
  → cacheLargeGlyphs (QT_MAX_CACHED_GLYPH_SIZE, before QApplication draws any text)
  → SingletonApplication (Windows single instance + IPC)
  → optimizeFluentDialogs + optimizeFluentMenus (before MainWindow or its popups are created)
  → cacheFluentSvgIcons (before any QFluentWidgets icon is painted)
  → optimizeFluentStyleSheets (no ever-deeper style registry, no re-polish of unchanged QSS)
  → installTranslators (Qt qtbase + QFluentWidgets Chinese strings)
  → configure logging (adopt legacy APP_DIR\Log, drop logs older than 14 days) and clear stale Client Update files
  → qconfig.load(CONFIG_PATH, cfg)
  → bindAppFont (QApplication font and qconfig.fontFamilies carry the App Font before any widget
    is created, then follow 个性化 › 字体)
  → bindDeveloperOptions (touch press look, touch scroll feel, Super Frame Rate Optimization
    and Frame Rate follow their switches; before any QWidget animation is created)
  → bindTimeOffset (changing a Time Offset rule restarts the count from today)
  → MainWindow(isSilent)
      → HomePage eagerly
      → register Lazy Pages without constructing their real pages
        (all of them, and the task pages, when 停用页面懒加载 is on)
      → restore Application Home Card from cfg.pinnedHomeCards
      → refill missing Application Home Card images in a background thread (touch the ones present)
      → publish the complete Home Card snapshot to the Setting page and Tray Menu
      → finish an interrupted Application Relocation from cfg.appRelocation in a background thread
      → report Last Seen to the AI Markdown server in a background thread
        (retried at 30 s, 1, 2, 5 min, then every 10 min until it gets through)
      → create tray and long-lived timers/workers: the schedule timer, Time Sync (started at once:
        asks the time server in a background thread, system time until it answers),
        Process Guard (rules from cfg.homeCardTasks) and MemoryRelease (after silent startup
        it trims once at 60 s; hidden for 10 min, the Settings page and Application Store go)
      → restore valid active Projection Snapshot only when recovery is enabled
      → delete Pasted Images the Projection Snapshot no longer uses, in a background thread
      → start Process Guard (after silent startup it only watches for the first 60 s)
  → bind activation request and aboutToQuit
  → Qt event loop
      → rotate the disguised ProductName when it is due (quits and restarts, so nothing below runs)
      → dispatch startup event and, when applicable, silent-startup event
```

App Data Directory 必须在导入 `cfg` 和调用 `qconfig.load` 前由 `app/config/paths.py` 确定。第二个 Windows 实例只通知现有实例显示窗口，然后退出；它不创建 MainWindow。

Super Frame Rate Optimization 读出配置才知道开不开，所以由 `bindDeveloperOptions()` 设置：在 QApplication 创建之后、任何动画启动之前、GUI 主线程上。之后的切换当场生效，正在跑的动画也一样（Qt 换间隔时重启自己的动画驱动）。私有符号只从进程里已经加载的那份 QtCore 取（Windows 用 `GetModuleHandleW`，Linux 用 `RTLD_NOLOAD`，其他平台取不到），不按 `QLibraryInfo` 的路径去找：Nuitka 把 Qt 的 DLL 放在 `djcat.exe` 旁边，PySide6 报的 Prefix 却仍是 `PySide6\`，按路径找在发行版里一次也没找到过。进程里没有 QtCore 或找不到符号时记录一次警告并保留 Qt 默认 16 ms 间隔，不允许加载另一份 Qt 来凑合。

`installTranslators()` 装两份中文翻译：`FluentTranslator` 管 QFluentWidgets 自带文案（开关、输入框右键菜单、颜色对话框），Qt 的 `qtbase_zh_CN.qm` 管原生控件（Markdown 链接的"复制链接地址"等 Qt 自带文案；数字框用的是 QFluentWidgets 的 `LineEditMenu`，归前者）。Nuitka 只在用到 QtWebEngine 时才打包 Qt 的 translations 目录，所以 `deploy.py` 单独把 qtbase 这一份打进 `QT_TRANSLATIONS_DIR`；源码运行时先用 PySide6 自带的目录。

`optimizeFluentDialogs()` 和 `optimizeFluentMenus()` 重复调用保持幂等。菜单适配覆盖所有使用 QFluentWidgets 下拉或上拉管理器的菜单，包括对话框内部的下拉框和输入框右键菜单；其他 Popup 和 Flyout 不会自动继承蒙层弹窗优化。

### Navigation loading

```text
switchTo(target)
  → if another snapshot transition is active, keep only latest target
  → ensureLoaded(target) when it is first requested
  → run stacked-widget transition
  → after currentChanged, navigate to the one queued target
```

排队目标在首个过渡期间可以提前构造，以免页面构造时间叠加到第二段动画；重复目标只执行一次。

### Shutdown

```text
Tray Menu quit → MainWindow.requestQuit()
  → stop Process Guard, so quit tasks can close guarded programs
  → dispatch application-quit Home Card Tasks
  → wait asynchronously for newly started custom Action Sequences
  → MainWindow._shutdownResources()
  → stop navigation animation, timers, MemoryRelease and Time Sync
  → cancel Edge TTS and stop audio players
  → flush loaded Setting / Scheduled Task editors
  → shutdown HomePage, loaded Application Store page and loaded Projection editor workers
  → cancel running custom Home Card Task workers
  → cancel Client Update download and close InfoBars
  → stop waiting for an Application Relocation (the next startup finishes it from its journal)
  → optional Storage Migration connected after normal shutdown
  → QApplication exits and releases the single-instance lock
```

`_shutdownResources()` 必须幂等。Application Lifecycle Event 的退出触发只归属于 Tray Menu 请求，不应接到 `aboutToQuit` 或其他关闭路径；自定义退出动作完成前不能提前取消对应 worker。Lazy Page 未加载时，关闭流程不能为了清理而创建它。正常退出期间未被主动关闭的 Projection 必须保留 Projection Snapshot 的活动状态；用户主动关闭、自动任务明确关闭投送或返回编辑才结束下次启动恢复。

## Animation scheduling

`app/platform/animation_timer.py` 通过 Qt 私有 `QUnifiedTimer::setTimingInterval()` 把默认 16 ms Animation Tick 间隔改为 1 ms，即 Super Frame Rate Optimization。

该适配有四条边界：

- 动画 duration 仍按真实经过时间计算，不能按 tick 次数累计时间。
- 不读取显示器刷新率，也不按 60/120/160 Hz 切换间隔；机器负载决定实际可处理的 tick 数。
- 不承诺 Presented Frame 数；DWM、VSync 和绘制耗时仍可限制屏幕实际帧率。
- Qt 版本或打包布局变化导致私有符号不可用时必须安全退回默认动画驱动；升级 PySide6 或改打包方式时需要在 Windows x64 重新验证导出符号和端到端动画时长，并且要在打包后的程序上验证（日志里没有"无法解除 Qt 动画帧率限制"）：源码运行时测试全绿，不代表发行版也开得起来。

1 ms 间隔只对改位置和透明度的动画是净收益。凡是每帧要调操作系统或强制同步布局的回调，都必须自己限流，否则 tick 变密等于把这类开销放大十几倍：`setMask` 在顶层菜单上落到 `SetWindowRgn`，`QLayout.activate()` 是不受 `LayoutRequest` 事件压缩保护的同步重排。只打脏标记的调用（`setFixedHeight`、`update()`）由 Qt 自行合并，不要给它们加限流——那只会让控件几何落后于动画值。顶层透明窗口是例外：它的每次重绘都要把位图交给系统合成，Window Transition 的整屏动画层因此按屏幕刷新率自限，Busy Glow 自限 60 Hz。

Menu Reveal 是另一层独立优化：保留 QFluentWidgets 原始的 250 ms 时长、`OutQuad` 缓动、窗口位移、逐帧遮罩和阴影，只把每次属性变化触发的 viewport 强制刷新合并为动画结束时的一次；悬停状态同步仍逐帧执行。逐帧遮罩只按位移去重，不能改成按时间采样（遮罩滞后于窗口位置会让内容错位）。不能改成只淡入、删除遮罩或阴影，也不能把 `NONE`、`FADE_IN_DROP_DOWN` 等其他管理器替换成下拉实现。

带蒙层的 `MaskDialogBase` 淡入 200 ms（`InSine`）、淡出 100 ms，期间暂停卡片阴影；淡入结束后阴影 `color` alpha 再以 150 ms / `OutCubic` 从 0 渐变到目标值；淡出直接禁用阴影后开始。两段都由盖在弹窗最上面的 `_FadeLayer` 画，只贴两张截图：弹窗底下的画面和弹窗本身（蒙层、卡片和控件，不带阴影），按当前透明度叠起来，与透明度效果的合成方式相同；弹窗这期间声明 `WA_OpaquePaintEvent`，Qt 不再重画它底下的页面。打开时底下的画面直接从窗口后备缓冲复制（弹窗还没画过），弹窗等第一次绘制过后由零延时定时器截，不能在这一层的 `paintEvent` 里截：渲染弹窗会再画一遍这一层，Qt 报递归重画，这次绘制作废；关闭时弹窗已经画在窗口上，底下的画面按祖先链逐层渲染各层自己画的和压在下面的兄弟控件（弹窗可能挂在透明的页面上，只渲染父控件会漏掉窗口底色）。关闭的最后一帧画成弹窗全透明再收掉这一层，紧接着打开的弹窗从后备缓冲复制底图时才不会带上残影；动画途中弹窗尺寸变了（窗口被拉大）就直接走到终点；主窗口从最小化还原时 Qt 补发给弹窗的系统 Show 不再淡入，那时后备缓冲里已经有弹窗。不能改回 `QGraphicsOpacityEffect`：它每帧把整个弹窗离屏重画一遍，半透明蒙层底下的页面也跟着重画。不能改用 `setWindowOpacity`：`MaskDialogBase` 去掉窗口标志后，带父窗口时 `isWindow()` 为假，`setWindowOpacity()` 直接返回，动画会静默失效。也不能通过缩短动画、改变蒙层透明度或永久删除阴影换取性能。

## Code shape

### Naming

项目自有 Python 名称沿用现有风格：类使用 `PascalCase`，函数、方法和局部变量使用 `camelCase`，常量使用 `UPPER_SNAKE_CASE`，内部实现加 `_` 前缀。Qt 事件重载保留 Qt 名称，如 `showEvent`、`resizeEvent`。

业务名称优先使用 `CONTEXT.md` Language 中定义的词。特别注意：

- Projection 与 Broadcast Task 不能共用无修饰的 `broadcast` 业务含义；
- Client Update 与 Application Update 必须写明种类；
- Home Action 与 Application Action 不能互换；
- `APP_DIR` 是程序目录，`APP_DATA_DIR` 是可迁移数据目录。

### QWidget initialization

新增的复杂 QWidget/SettingCard 优先按四阶段组织：

```python
def __init__(self, parent=None):
    super().__init__(parent)
    self._initWidget()
    self._initLayout()
    self._bind()
```

`_initWidget()` 创建并设置子控件，`_initLayout()` 只组装布局，`_bind()` 最后连接信号。小型且只含少量控件的类可以保持内联，不为形式增加一次性包装函数。

### Threads and Qt

- 网络、文件复制、ZIP 解压、卸载和 Application Launch 不得阻塞 Qt 主线程。
- worker 在线程中工作，通过 Qt Signal 把结果送回页面；只有主线程更新 QWidget。
- 页面关闭时先设置 shutdown/cancel 状态，再等待有文件提交风险的线程；超时后也不能让回调访问已销毁控件。
- 可计算总字节数的下载使用确定进度；无法可靠估计的文件操作使用不确定进度，不伪造百分比。
- 新的私有 Qt/Windows API 必须封装、可失败、可回退，并有锁定版本的真实二进制验证。
- 要加按钮的 InfoBar 先构造 `InfoBar(...)`、`addWidget()` 完再 `show()`，不用 `InfoBar.error()` 这类便捷方法后再加：它们当场显示，InfoBarManager 按加控件前的宽度算定滑入终点，多出的部分落在窗口外。
- 依赖 QFluentWidgets `exec(pos, ani, aniType)` 签名的菜单 Python 子类，在自己的类体里重新声明 `exec`（如 `exec = CompleterMenu.exec`）：PySide6 在实例上查找 `exec` 时跳过继承来的 Python 重写，落到 `QMenu.exec`（6.9–6.11 均如此）。托盘 `AcrylicMenu` 走原生 `QMenu.exec` 属于 v5.1.2 固定行为，保持原样。
- 监听主题色变化用 `qconfig.themeColor.valueChanged`，不用 `qconfig.themeColorChanged`：启动时 `qconfig.load(CONFIG_PATH, cfg)` 之后，组件库把 `themeColorChanged` 发在 `cfg` 上，`qconfig` 自己的这个信号再也不发，监听它不报错也不生效。`themeChanged` 有组件库转发，不受影响。
- 取窗口所在屏幕用 `app/platform/screens.py` 的 `screenFor()`，不得调用 `QWidget.screen()` 或 `QWindow.screen()`（原因见 `screens.py` 文件头）。只需要设备像素比时直接用 `devicePixelRatioF()`。`tests/test_screens.py` 会扫描 `app/` 拦下新的调用。

### Comments

代码默认依靠清晰命名表达行为。注释只解释隐藏约束、平台差异或看似多余但不能删除的顺序，例如原子替换、触控手势和 Qt 动画时序；不写逐行复述代码的注释。

## Flagged ambiguities

- "下载次数"并不证明 Package 已完整下载或安装。它是服务端去重后的下载重定向请求累计值。
- "懒加载页面"不等于只隐藏 QWidget。真实页面及其重量级依赖必须尚未构造；纯版本比较被拆到轻量模块，避免 MainWindow 提前初始化应用市场缓存。
- Application Store 的"全部"与"已安装"是两个操作上下文：即使存在 Application Update，"全部"卡片仍显示"打开"；"已安装"和详情页才显示"更新"。
- 主窗口右上角关闭曾被理解为退出。已消歧：**close** 只隐藏主窗口；**quit** 才清理资源并结束进程。
- "解除 Qt 60 帧限制"和"超级帧率优化"容易被理解为绕过 VSync 或保证某个 FPS。已消歧：本实现只把 **Animation Tick** 的默认 16 ms 间隔改为 1 ms，不控制 **Presented Frame**；「显示帧率」数的是每个窗口的重画次数，也不是 Presented Frame。
- Application Store 的"全部应用 → 全部"分类固定每页最多展示 6 个 Application；"推荐"分类展示全部推荐项，不参与分页。
- 应用市场里的"选项卡"有三层，说的时候要指明是哪一层：顶部的"已安装 / 全部应用"（Catalog 选项卡），"全部应用"里的"推荐 / 全部"（分类），以及"全部"下面的分页。三者都是同级横移；进入应用详情不是选项卡切换。
