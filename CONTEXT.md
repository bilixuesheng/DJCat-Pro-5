# DJCat Pro 5

面向 Windows 教室场景的桌面助手，提供全屏信息投送、考试倒计时、定时音频播报、按时间或软件行为触发的自动任务、定时关机和可编排的主页入口。配套服务为桌面端提供 AI Markdown 转换和应用市场目录。

## Language

### 主页

**Home Card**:
主页"常用功能"区域中一个用户可见的入口。按来源分为 Default Home Card、Custom Home Card 和 Application Home Card，三者共享排序，但来源和执行规则不同。
_Avoid_: shortcut、tile；不加限定地称 card

**Default Home Card**:
DJCat 自带的 Home Card，目前固定为"全屏投送""考试倒计时""全屏时钟""定时播报""自动任务"和"定时关机"。用户可以移除、恢复和排序，但不能改写它代表的功能。
_Avoid_: built-in app、system card

**Custom Home Card**:
用户在本机创建的 Home Card，包含标题、说明、图标和一个有序 Action Sequence。它不归属于 Application Store 中的 Application。
_Avoid_: Application Home Card、Application Preset

**Home Action**:
Custom Home Card 中的一个本地动作，类型为启动程序、执行 Shell、打开网页、打开本地路径、设置壁纸或延时；设置壁纸只设一张固定的图，不轮换。程序和 Shell 动作可选择是否等待进程结束。
_Avoid_: Application Action、step、command（仅 Shell 类型是命令）

**Action Sequence**:
一次点击 Custom Home Card 后按当前顺序处理的 Home Action 集合。
_Avoid_: workflow、macro

### 系统托盘

**Application Icon（软件图标）**:
DJCat 主窗口和启动页共用的软件图标。默认模式使用原有主 Logo，自定义模式使用一张本地图片替换。Tray Icon 默认跟随它。
_Avoid_: Tray Icon（只在跟随时才相同）、Home Card 图标、Application Store 中 Application 的图标

**Tray Icon（托盘图标）**:
系统托盘里代表 DJCat 的图标，取值只有两种："跟随软件图标"（默认）或"自定义"，自定义时换成另一张本地图片，不影响主窗口和启动页。Tray Menu 的"主页"入口跟着 Tray Icon 变：跟随时和 Application Icon 的规则一样（默认模式显示独立的猫图标，自定义模式显示那张图），Tray Icon 自定义时换成 Tray Icon 那张图。
_Avoid_: Application Icon、托盘图片

**Tray Menu**:
DJCat 系统托盘图标提供的快捷操作集合。右键始终打开它；左键可配置为打开 Tray Menu 或显示主窗口。Tray Menu 不拥有 Home Card，只根据主页快照重建菜单。
_Avoid_: context menu、右键菜单（它不只可由右键打开）

**Tray Click Action**:
用户左键单击或用手指轻点系统托盘图标时的行为，取值为显示主窗口或打开 Tray Menu；右键不受它影响。
_Avoid_: left-click preference、mouse mode

**Tray Card Shortcut**:
Tray Menu 中对现存 Home Card 的引用，复用源卡片的标题、图标和点击行为。源 Home Card 被移除、删除或取消固定后，对应 Tray Card Shortcut 同步消失。
_Avoid_: Tray Home Card、复制卡片、独立托盘动作

### 课堂展示

**Projection**:
"全屏投送"产生的一次文字展示，由标题和正文组成，正文可使用纯文本或 Markdown。Markdown 正文可以插入 Pasted Image、本机盘符路径或网址（http 或 https）的图片，不能用网络共享路径。Projection 可全屏或窗口化显示，也可 Collapse 为 Floating Button。启用启动恢复后，程序退出时仍未关闭的 Projection 会在下一次启动时自动恢复。
_Avoid_: Broadcast（项目中 Broadcast Task 指音频定时播报，不是文字展示）、投屏（不传输屏幕或视频）、presentation

**Projection Snapshot**:
最近一次已经开始的 Projection 的本地快照，保存标题、正文、Markdown 模式和是否仍在投送。关闭投送后保留内容用于手动导入，但不再参与下次启动恢复。
_Avoid_: Projection、editor draft、template

**Pasted Image（粘贴图片）**:
往 Projection 编辑器里粘贴图片时，电教猫在 App Data Directory 里另存的一份图片，正文里只写它的短名字（`粘贴图片/…`）。它随 Storage Migration 一起搬；Projection Snapshot 不再引用它以后，下次启动时删除。它不是 Cache，清除缓存不删它。
_Avoid_: 缓存图片、附件、本地图片（那是用户自己的文件）

**Alert（提示块）**:
Markdown 正文里以 `[!NOTE]`、`[!TIP]`、`[!IMPORTANT]`、`[!WARNING]` 或 `[!CAUTION]` 开头的引用，带标题行和一根该种类颜色的竖条。其后只隔空行的引用仍属于同一个 Alert，遇到下一个标记才另起一个。
_Avoid_: 警告块（WARNING 只是其中一种）、callout、admonition

**Exam Countdown**:
"考试倒计时"产生的一次临时计时，具有初始时长、剩余时长、倒计时标题、结束时标题和语音提醒开关。关闭后不保存进度。
_Avoid_: timer、Scheduled Task

**Fullscreen Clock**:
"全屏时钟"显示当前 Calibrated Time，从不加 Time Offset，默认全屏展示，也可配置为固定大小的窗口。关闭后不保存状态。
_Avoid_: Exam Countdown、timer、Scheduled Task

**Display Window（展示窗口）**:
Projection、Exam Countdown 或 Fullscreen Clock 显示在屏幕上的那个窗口，可在全屏和窗口化之间切换；窗口化时是带阴影的圆角卡片。
_Avoid_: 全屏窗口（它也可以窗口化）、主窗口

**Corner Button（角落按钮）**:
Display Window 角落里的那一排按钮：编辑、最小化、窗口化／全屏、重置和关闭，各窗口只有其中几个。关闭按钮用 Theme Color 原色，其余是半透明底。
_Avoid_: 操作按钮、标题栏按钮（那是主窗口的最小化、最大化、关闭）

**Countdown Controls（倒计时控制）**:
Exam Countdown 全屏时，点按画面才在时间下方浮现的三个圆形按钮：倒回 10 秒、暂停／继续、快进 30 秒；10 秒没有操作就自动隐去，窗口化时没有。
_Avoid_: 操作按钮、播放控制、Corner Button

**Collapse（收起）**:
Projection 的 Display Window 暂时让出屏幕、变成 Floating Button 的操作；按钮文字是"最小化"，但窗口不进任务栏。只有 Projection 能 Collapse。
_Avoid_: minimize、最小化（仅保留在按钮文字中）、隐藏

**Floating Button（悬浮按钮）**:
Projection Collapse 后浮在屏幕角落的主题色圆形按钮，可拖动；点按后 Display Window 回到 Collapse 前的全屏或窗口化。
_Avoid_: 恢复入口、恢复圆钮、悬浮球、mini window

**Window Transition（窗口过渡动画）**:
Display Window 在全屏、窗口化和 Floating Button 之间切换时，外形从起点连续变到终点的过渡；过渡期间画面是静止的。可在设置里整体关闭，关闭后直接跳到终点。
_Avoid_: 最大化动画（没有最大化）、缩放动画（圆角和内容也在变）、切页过渡（那是主窗口里的页面切换）

### 时间

**Time Sync（网络校时）**:
电教猫向用户选定的时间服务器（默认阿里云）询问标准时间，得出本机系统时钟快或慢多少。它只校准电教猫自己用的时间，不改 Windows 系统时钟。
_Avoid_: 同步系统时间、改系统时间、对时

**Calibrated Time（校准时间）**:
电教猫认定的标准时间：系统时间加上 Time Sync 测出的偏差；Time Sync 关闭或尚未成功时就是系统时间。Fullscreen Clock 显示它。
_Avoid_: 网络时间、北京时间、系统时间（只在 Time Sync 没起作用时相同）

**Time Offset（时间偏移）**:
为对上学校铃声而加在 Calibrated Time 上的秒数，可带小数：负数抵消铃声滞后，正数抵消铃声提前。它与 Time Sync 互不干扰，Time Sync 关闭时照样加在系统时间上。
_Avoid_: 时差、时区、校准（那是 Time Sync）

**Daily Drift（每天自动偏移）**:
Time Offset 每过一个日历日自动加上的秒数，用来跟上铃声那台钟每天走快或走慢的量；电脑关着的日子也照算。
_Avoid_: 每日校准、自动校时

**Bell Time（铃声时间）**:
Calibrated Time 加上当天的 Time Offset，即电教猫推算的学校铃声那台钟此刻的读数。Scheduled Task 按它匹配，用户设为不偏移的种类改按 Calibrated Time 匹配。
_Avoid_: 偏移时间、校准时间

### 定时与自动任务

**Scheduled Task**:
按对应 Task Master Switch、独立启用状态，以及 Bell Time 的星期和精确时间反复匹配的本地规则；设为不偏移的种类改用 Calibrated Time。Broadcast Task、使用固定时间的 Home Card Task 和 Shutdown Task 属于 Scheduled Task；软件行为触发的 Home Card Task、Interval Task 和 Process Guard 不是 Scheduled Task。
_Avoid_: alarm、job；不加限定地称 task

**Task Master Switch**:
Broadcast Task、Home Card Task 和 Shutdown Task 各自独立的持久化总开关。关闭时保留每条任务原有的启用状态；重新开启后不补执行关闭期间错过的任务。
_Avoid_: 批量启用、批量关闭、改写每条任务的 enabled 状态

**Broadcast Task**:
"定时播报"中的 Scheduled Task，在匹配时播放指定 Audio Source，并带有独立的重复次数和音量。它是音频播放，不是 Projection。
_Avoid_: Projection、全屏投送、Broadcast Window

**Audio Source**:
Broadcast Task 要播放的内容来源，分为内置报时或铃声、系统 TTS、在线 Edge TTS 和本地音频。
_Avoid_: Broadcast Type、media type

**Home Card Task**:
"自动任务"中的本地自动化规则，可按固定时间、Application Lifecycle Event 或间隔（Interval Task）触发，也可作为 Process Guard 持续生效。它可以引用现存 Home Card、关闭正在运行的 Default Home Card、直接拥有一个 Action Sequence，或更换桌面壁纸（Wallpaper Task）。UI 名称"自动任务"不等同于所有 Scheduled Task。
_Avoid_: Broadcast Task、Custom Home Card、复制卡片

**Application Lifecycle Event**:
Home Card Task 可选择的软件行为，当前包括每次启动、开机静默启动和从 Tray Menu 退出。关闭主窗口、更新安装退出或其他非 Tray Menu 退出不触发退出事件。
_Avoid_: Scheduled Task、操作系统关机、主窗口关闭

**Process Guard（进程守护）**:
"自动任务"中的一种 Home Card Task：电教猫运行期间持续确保一个指定程序在当前用户的桌面上运行，发现它不在就把它启动起来。程序按可执行文件的完整路径认定，同名但位置不同的程序不算。它不是一次性触发，不参与定时匹配；不判断程序是否未响应，也不阻止别人关闭它。被拉起后反复撑不过 30 秒或根本启动不了时，这一条在本次运行内停止守护，直到重新打开它的开关或下次启动电教猫；Windows 关机或注销时全部停止。
_Avoid_: 进程保活、看门狗、Application Lifecycle Event（守护不是一次事件）

**Interval Task（间隔任务）**:
触发时机为「间隔时间」的 Home Card Task：从用户定的起点（日期加时刻）开始，每隔若干分钟、小时或天到点一次，到点时刻只由起点和间隔决定，与上次实际何时执行无关。它按固定时间的 Home Card Task 所用的时间走，但没有星期，不是 Scheduled Task；错过的到点由 Catch-up Run 补上，上次执行还没结束时到的点算已执行。
_Avoid_: 周期任务、循环任务、从上次执行起算

**Catch-up Run（补执行）**:
Interval Task 的到点被错过（电教猫没在运行、电脑在睡眠或主线程被卡住）后，一发现就执行的那一次；错过多少个到点都只补一次。只补这条规则存在、开着且起点和间隔没改过期间的到点；时间往回调后，执行过的到点不再执行。固定时间的 Home Card Task 没有 Catch-up Run。
_Avoid_: 重试、补偿（固定时间只补最近 60 秒，那不是它）

**Wallpaper Task（换壁纸任务）**:
任务类型为「更换壁纸」的 Home Card Task，执行时换掉当前用户的 Windows 桌面壁纸，所有屏幕同一张，契合度沿用 Windows 当前设置。分为固定（每次都设回同一张）和 Wallpaper Rotation 两种，两种各存各的，切换不清空任何一边。
_Avoid_: 背景、背景图片（那是电教猫自己窗口的）、主题

**Wallpaper Rotation（壁纸轮换）**:
Wallpaper Task 的有序图片列表，每执行一次换成 Current Wallpaper 之后下一张找得到的图，最后一张之后回到第一张。找不到的图跳过但留在列表里。
_Avoid_: 随机壁纸、幻灯片放映（Windows 自带的那个）

**Current Wallpaper（当前壁纸）**:
Wallpaper Rotation 上一次设上去的那张图。它跟着图片走而不跟着列表位置；之后有人在 Windows 里手动换了壁纸，它也不变。
_Avoid_: 桌面上现在的壁纸（两者可能不同）

**Shutdown Task**:
"定时关机"中的 Scheduled Task，在匹配时直接关闭计算机或先进入 Shutdown Prompt。"本次不关机"只跳过当前触发，不会禁用或删除任务。
_Avoid_: shutdown timer、power plan

**Shutdown Prompt**:
Shutdown Task 可选的全屏确认过程，提供立即关机、延后 1 分钟再次提醒，以及可选的跳过本次。若用户在等待时间内没有操作，则自动关机。
_Avoid_: notification、dialog（它覆盖所有屏幕并参与关机决策）

### 应用市场

**Application Store**:
DJCat 内用于发现、安装、更新、打开和卸载 Application 的用户功能。它消费 Application Catalog，但不负责 DJCat 自身的 Client Update。
_Avoid_: Application Catalog、应用下载页（仅是界面名称）

**Application Catalog**:
服务端发布给桌面端的有序目录快照，包含 Application、可用架构和 Advertisement。它描述远端可获得的内容，不代表本机已经安装的内容。
_Avoid_: Application Store、Installed Application、manifest

**Application**:
Application Catalog 中一个可下载产品，拥有稳定 ID、名称、版本、安装目录、按架构区分的 Package，以及可选的 Application Action 和 Application Preset。
_Avoid_: 软件、程序（仅保留在既有 UI 文案中）、package

**Package**:
一个 Application 面向某一客户端架构发布的 ZIP 安装包；当前架构为 x86_64 或 arm64。Package 带有 SHA-256 完整性校验值。
_Avoid_: Application、Client Installer、binary

**Installed Application**:
已由 Application Store 安装并可被 DJCat 识别的 Application。版本落后于 Application Catalog 中同 ID 的 Application 时形成 Application Update。只有版本变化才形成 Application Update；同一版本下名称、简介、图标、公告、Open Action 或 Application Preset 的变化只同步到本机记录，不重新下载 Package。卸载和 Application Update 替换文件前，都先强制关闭从它安装目录运行的程序。
_Avoid_: downloaded application、Package

**Application Install Location（应用安装位置）**:
本机所有 Installed Application 所在的根文件夹，每个 Application 在其中占一个以它的安装目录名命名的子文件夹。默认是 App Data Directory 下的 `Program`，随 Storage Migration 一起搬动；用户可改为本机磁盘上的其他文件夹，此后它不再随 Storage Migration 移动。DJCat 同一时间只认一个 Application Install Location。
_Avoid_: 安装目录（那是单个 Application 的文件夹）、Program 目录、下载目录

**Application Relocation（应用迁移）**:
更改 Application Install Location 时，先强制关闭从中运行的程序，再把全部 Installed Application 搬到新位置的一次操作。它在 DJCat 运行中进行，开始后不能取消，期间不能安装、更新、卸载或打开任何 Application。全有或全无：任何一步失败都退回旧位置，Application Install Location 不变；中途退出或断电时，下次启动把它收尾到其中一边。没有 Installed Application 时更改位置不产生 Application Relocation。
_Avoid_: Storage Migration（那是整个 App Data Directory）；不加限定地称迁移

**Relocation Toast（迁移进度卡）**:
一次 Application Relocation 从开始到成功或失败，主窗口右下角始终是同一张卡片，外观与 Update Toast 相同。
_Avoid_: Update Toast（只属于 Client Update）、进度条

**Application Action**:
由 Application Catalog 提供、在 Application 边界内执行的受限动作。作为应用默认入口时称 Open Action；由 Application Preset 引用时称 Preset Action。
_Avoid_: Home Action、Shell action

**Application Launch**:
从 Application Store、Application Home Card 或对应的 Tray Card Shortcut 打开一个 Installed Application 或它的 Application Preset 时，对其 Open Action 或 Preset Action 的一次后台执行。同一 Application 同时至多有一次 Application Launch。启动新程序只确认进程已创建，不要求出现可见窗口；再次打开仍在运行的同一程序时才尝试唤起已有窗口。需要管理员权限的程序与在资源管理器里双击一样经 UAC 打开，UAC 里点「否」等于取消；它仍在运行时再次打开不再经过 UAC。
_Avoid_: Application Update、install、等待程序窗口

**Application Preset**:
归属于一个 Application 的命名 Preset Action，由服务端维护标题、说明和顺序。用户将它固定到主页后才产生 Application Home Card。从详情页和从 Application Home Card 打开遵循同一规则：Application Catalog 已加载时，Catalog 不再列出的 Preset 失效，可直接执行的网址或协议以 Catalog 为准，程序及其他协议以本机 Installed Application 记录为准；Catalog 尚未加载时先用本机记录，其次用固定时保存的网址或协议。
_Avoid_: Custom Home Card、template、default setting

**Application Home Card**:
从 Application Store 固定到主页、并归属于一个 Installed Application 的 Home Card。它执行该 Application 的 Open Action 或某个 Preset Action，所属应用未安装时不可用。
_Avoid_: Custom Home Card；不加限定地称 Preset Card

**Recommendation**:
Application Catalog 中对现有 Application 的推荐标记和独立排序。它不是 Application 的副本。
_Avoid_: featured copy、Advertisement

**Advertisement**:
Application Catalog 中独立排序的推广位，展示标题、说明和图片，并可指向一个 Application、外部 HTTPS 网页或不提供按钮。
_Avoid_: Recommendation、Application

### 管理后台

**Admin Console**:
服务端的浏览器管理界面，负责 AI Markdown 配置、Machine Identity 查询、Application Catalog 维护和 Error Report 查看。
_Avoid_: Application Store、桌面设置页

**Catalog Order**:
Admin Console 中按稳定 ID 持久化的目录顺序。Application、Recommendation、Advertisement 各有独立顺序；Application Preset 的顺序只在所属 Application 内有效。它不改变用户本机的 Home Card 排序。
_Avoid_: Home Card order、全局应用排序

### AI Markdown

**AI Markdown Conversion**:
将作业清单或其他纯文本整理成适合 Projection 展示的 Markdown 的一次请求。
_Avoid_: chat、generation、Projection

**Machine Identity**:
用于把 AI Markdown 使用量和 Error Report 稳定归到同一台设备的匿名身份。它只服务于额度统计和报错归属，不是账号或许可证。服务端只另记它的 Last Seen 和当时的 IP Location，不记 IP 本身。
_Avoid_: account、license、raw hardware ID

**Machine Code**:
服务器为 Machine Identity 分配的用户可见别名，格式为 `DJ-` 加六位起的数字。便于用户和管理员识别额度记录，不具备认证或授权能力。
_Avoid_: Machine Identity、activation code、license key

**Last Seen（最近上线）**:
服务端最近一次收到某个 Machine Identity 请求的时间：DJCat 每次启动后的报到（开机时没联网就过一会儿再报，直到报上）、查询额度、AI Markdown Conversion 或 Error Report 都算。只记最近一次，不留历史；它不表示这台机器现在仍然开着。
_Avoid_: 最后访问（旧叫法，当时只在 AI 整理时更新）、在线状态

**IP Location（IP 属地）**:
Last Seen 那次请求的来源 IP 对应的地区，国内到省和市（如「江苏 南京」），国外只到国家；查不到时为未知。学校里的电脑共用学校的出口 IP，属地通常相同。
_Avoid_: IP、IP 地址（服务端不保存 IP 本身）、定位

**Daily Quota**:
每个 Machine Identity 每个北京时间自然日可用于 AI Markdown Conversion 的额度点数，于 0 点刷新。失败请求不最终占用额度。有 Quota Override 时取它，否则取 Default Daily Quota。
_Avoid_: request count（高峰时一次请求可能消耗两点）、token quota

**Default Daily Quota（默认额度）**:
管理员设定的、所有没有 Quota Override 的 Machine Identity 共用的 Daily Quota。改它不影响已有 Quota Override 的机器。
_Avoid_: 单机额度（旧的后台叫法，容易和 Quota Override 混淆）、全局额度

**Quota Override（专属额度）**:
管理员给单个 Machine Identity 长期指定的 Daily Quota，取值 0–10000，0 表示这台机器停用 AI Markdown Conversion。填多少就是多少，即使和 Default Daily Quota 相等也不跟着它变；只有"恢复默认"才删掉它。修改立即生效，只改上限，不动当天已用的点数；扣点规则（Peak Hours 双倍、节假日豁免）照旧。它跟着 Machine Identity 走：重装 Windows 后得到的新 Machine Identity 没有它。
_Avoid_: 自定义额度（Custom 指桌面用户自建的东西）、单机额度、额度总量

**Peak Hours**:
可由管理员启用的双倍额度时段，当前为北京时间 9:00–12:00 和 14:00–18:00。启用时每次转换扣 2 点，其余时段扣 1 点。管理员另开"节假日豁免"时，只有 **Working Day** 的这两个时段才加倍。
_Avoid_: rate limit window、busy status

**Working Day（工作日）**:
按国务院当年放假安排认定的上班日，与 DeepSeek 空闲时段的定义一致：法定节假日整段放假（含借来的工作日）不是工作日，调休补班的周末是工作日；安排没提到的日子才按周一至周五算。
_Avoid_: weekday（周几不等于是否上班）、holiday（只说了放假，漏了补班）

**Busy Glow（忙碌光晕）**:
一次 AI Markdown Conversion 进行期间，环绕输入框边缘的彩色光带。它只表示"正在进行且尚未出结果"，不表示完成度——转换耗时无法预估。AI Markdown 对话框和 Projection 编辑器的内联整理共用同一个 Busy Glow。
_Avoid_: 进度条／progress bar（它不表达百分比）、loading spinner、忙碌边框（它不是边框，会渗到框内外两侧）

**Custom Markdown Style**:
桌面端用户可选的本机偏好，用来微调 AI Markdown Conversion 的输出格式；与服务端基础规则冲突时以它为准。
_Avoid_: theme、CSS、System Prompt

**Conversion Log（整理记录）**:
一次成功的 AI Markdown Conversion 的完整输入、输出和元数据快照，带图片时连同发给模型的那几张图，存储在服务端供管理员审阅，30 天后清掉。审批后可提升为 Prompt Example。
_Avoid_: request log（那是额度和计费的元数据记录）、history、转化记录

**Image Marker（图片标记）**:
AI Markdown Conversion 时，正文里每张 Markdown 图片换成的编号文字，通常是「【图1】」「【图2】」；正文里本来就有这种写法时改用另一种括号。第 N 张图片本身随请求附上，模型看得到图，也可能把图里的作业写成文字；它在输出里写了哪个 Image Marker，投送时那里就显示哪张原图，没写的就不显示。图片路径始终不发出去。Prompt Example 里统一写成「【图N】」。
_Avoid_: 占位符、图片路径、【图N】标签

**RLHF 模式（基于人类反馈的强化学习模式）**:
后台里逐条审批待审 Conversion Log 的页面：通过的加入 Prompt Example，不通过的标记为未通过。名字借自 RLHF，但它不训练也不微调模型，只决定哪些例子拼进系统提示词。
_Avoid_: 快速审批（旧名）、训练、微调

**Prompt Template（提示词模板）**:
管理员在后台编辑的 AI Markdown Conversion 全局规则文字，服务端自带一份可随时恢复的默认值。发给模型的系统提示词依次由它、Prompt Example 和 Custom Markdown Style 拼成，它只是其中第一段。
_Avoid_: 全局系统提示词（容易误解成整份系统提示词）、提示词上半部分

**Prompt Example**:
每次 AI Markdown Conversion 都发给模型的 few-shot 输入输出对，输入可以带图片（一条至多 5 张）；图片保存时由整理模型写成文字描述，整理时只发描述、不发图。来源有两种：管理员从 Conversion Log 中选取并编辑后加入，或在后台直接编写；两者加入后没有区别。运行时按顺序跟在 Prompt Template 之后，Prompt Template 本身不应再写示例。
_Avoid_: sample、template、system prompt（Prompt Example 是提示词的一部分，不是提示词本身）

**Built-in Example（内置示例）**:
服务端自带的那几条 Prompt Example，建库和"恢复默认"时写入。管理员改了内容仍算内置；Example Denoise 永远不碰它们。
_Avoid_: 默认示例（容易理解成"没改过的示例"）

**Example Denoise（示例去噪）**:
管理员一键让整理模型从 Built-in Example 以外的 Prompt Example 里，挑出意义不大的（如只有一行"化学做98页"）或者规律已被别的示例教过的。示例里的图片按保存时写好的文字描述交给模型。模型只给建议并说明理由，管理员勾选确认后才清出：示例删除，来源 Conversion Log 改为未通过。
_Avoid_: 清理、去重（不只是删重复的）、自动删除（不经确认什么都不删）

### 更新

**Client Update**:
DJCat Pro 5 自身的新版本。先照 Release List 从 GitHub 或镜像只下载变了的文件，走不通时改用专用更新信息和完整的更新 ZIP；两种都是 DJCat 退出后由独立的更新器整目录替换程序目录。它独立于 Application Store，不使用 Application Catalog 或 Package。程序目录里有别的程序占着时整次退回原版本；从程序目录运行的程序（Portable Mode 下的 Installed Application）在确认一次后、替换前强制关闭。
_Avoid_: Application Update；不加限定地称 update

**Release List（发布清单）**:
每个正式 Release 附带的 `SHA256SUMS.txt`：这一版全部安装包和压缩包的 SHA-256。Client Update 从它的文件名里读版本号，按它核对下载的文件；GitHub 自己给的算数，镜像给的要两家一字不差才算数。
_Avoid_: files.txt（那是增量包里一个版本全部文件的清单）、更新信息（那是更新接口的回答）

**Update Toast（更新通知卡）**:
一次 Client Update 下载从开始到完成或失败，主窗口右下角始终是同一张卡片：下载中显示进度且不可关闭，完成时提供立即更新或稍后，失败时提供重试。它只属于 Client Update；Application Update 的进度显示在 Application Store 的按钮上。
_Avoid_: 进度条（那只是卡片底边的一条线）、StateToolTip、ProgressToast（QFluentWidgets Pro 的组件名）、Relocation Toast（外观相同，但属于 Application Relocation）

**Client Version**:
用户可见的 DJCat 版本号，唯一来源是 `app/common/config.py`。
_Avoid_: Python Distribution Version、把构建元数据中的 `+` 版本展示给用户

**KB Release**:
同一 Client Version 正式发布之后的修订发布，在版本号后加 `-kb` 和发布日期（如 `5.2.0-kb261007`）。它排在同号正式版之后、下一个版本号之前，Client Update 照常提示。
_Avoid_: 补丁版、预发布（kb 不是 pre，排序在正式版之后而不是之前）

**Pro 6（软件里叫「电教猫 Pro」）**:
接替 DJCat Pro 5 的下一代客户端，名字里不再带数字，第几代看版本号；界面换成 Windows 原生的 WinUI。布局、功能和操作流程与 Pro 5 相同，沿用同一个 App Data Directory；Client Version 从 6.0.0 起。
_Avoid_: WinUI 版（只在和 Pro 5 对比时用）、新 UI、皮肤（换的是整个客户端，不只是外观）

**WinUI Preview（WinUI 预览体验版，界面上叫「C# 通道」）**:
Pro 6 转正之前发给自愿用户的版本，版本号带 `-pre`。Pro 5 里打开「接收 C# 通道的更新」后，Client Update 才会提示它，Pro 5 自己的新版本照常提示，更新哪个由用户选；更新过去以后，不重新安装就不能退回 Pro 5。默认关。
_Avoid_: 测试版、内测版、KB Release（那是正式版之后的修订）

**Promotion（转正）**:
Pro 6 从 WinUI Preview 变成正式版的那一次发布。从这时起，没开预览选项的 Pro 5 也会通过 Client Update 收到它。
_Avoid_: 上线、正式发布（每个正式版都叫正式发布）

**Release Category（发版分类）**:
一次 Client Version 发布在标题上的唯一笼统分类：功能更新、体验更新、稳定更新或性能更新，两类势均力敌时可写「体验与稳定更新」。它按 DJCat 用户在客户端里能感知到的变化来定；只随 Server Update 上线的管理后台和 AI 整理改动写进发版说明，但不决定分类。
_Avoid_: 具体名目（如"定时任务更新"）、按提交数量或服务端改动定分类

**Client Distribution**:
用户首次获取 DJCat 时下载的发布文件，分为安装程序（`Setup.exe`）和免安装压缩包（`.zip`）两种。它只描述文件形态，与存储模式无关：两种形态全新使用时都默认 Portable Mode。
_Avoid_: 安装版、便携版（与 Installed Mode、Portable Mode 混淆）；安装包（那是 Application 的 Package）

**Application Update**:
同一 Application 在 Application Catalog 中的版本高于 Installed Application 时形成的更新。Application Store 的"全部"分类保持发现和打开语义，Application Update 只在"已安装"和详情页提供。
_Avoid_: Client Update；不加限定地称 update

**Server Version（服务端版本）**:
整个服务端的版本号，与 Client Version 各自独立编号（例如客户端 5.2.0 时服务端为 1.4.8）。AI Markdown 接口、Application Catalog 接口和 Admin Console 同属一个服务端，共用这一个版本号。
_Avoid_: 后台版本号（不只是后台页面）、Client Version

**Server Update（服务端更新）**:
管理员在 Admin Console 中把服务端换成更新的 Server Version 的一次操作。换的是整个服务端，不影响任何已安装的 DJCat 或 Application。
_Avoid_: 后台更新、部署（部署指首次安装和 Nginx 配置）；Client Update、Application Update；不加限定地称 update

**Application Download Count**:
服务端记录的 Application 下载请求累计值。不证明 Package 已完整下载或安装；数值来自 Application Catalog，不由客户端本地推算。
_Avoid_: 本机安装次数、当前用户下载次数、完成安装次数

### 配置存储

**App Data Directory**:
DJCat 所有可迁移数据的根目录。进程启动时只确定一次，运行期间不切换。
_Avoid_: APP_DIR（程序文件所在目录）、只把它称为配置目录

**Installed Mode**:
App Data Directory 位于系统用户数据目录的存储模式。这里的 Installed 指 DJCat 自身的存储模式，不是 Installed Application。
_Avoid_: Application 安装状态、用户模式

**Portable Mode**:
App Data Directory 位于程序旁 `DJCatPro/` 的存储模式。全新安装默认选择此模式；已有 User Data Directory 时保持 Installed Mode。
_Avoid_: 便携 ZIP 的文件格式、Application 的安装目录

**Storage Migration**:
切换 Installed Mode 与 Portable Mode 时，复制整个 App Data Directory 并改写配置中的绝对路径。迁移发生在进程退出阶段，运行中不切换路径。自定义的 Application Install Location 不在 App Data Directory 中，不随之搬动。
_Avoid_: 只复制 `UserConfig.json`、运行中热切换路径；Application Relocation

**Cache（缓存）**:
DJCat 在本机留下、清理后不影响任何设置或已安装内容的数据：Application Store 的图片和临时 Package，以及除正在写入那一份之外的日志。图片和 Package 清理后会在需要时重新下载，Application Home Card 正在用的图片清理后马上补下，每次启动时发现缺了也补下，都不等打开 Application Store；日志删掉就没有了。它属于整个 DJCat，不只属于 Application Store。
_Avoid_: 应用市场缓存（它不再只装 Application Store 的东西）；把 Custom Home Card 的图标当缓存（那是用户数据）

**Log（日志）**:
DJCat 运行时按天写下的诊断记录，以及更新器在程序目录留下的那份更新记录，都只保留最近 14 天。按天的日志属于 App Data Directory，Client Update 和 Storage Migration 之后仍在。用户可以随 Cache 一起清理，正在写入的那一份除外。
_Avoid_: 错误日志（它记录的不只是错误）

### 报错

**Error Report（报错上报）**:
DJCat 发行版遇到用户可见的异常（弹出"软件可能遇到异常"的那种）时，自动发给服务端的一份记录：异常类型、消息、调用栈、Client Version、系统版本和 Machine Identity。路径换成相对程序目录的写法，用户目录换成 `~`，不带日志。同一次运行里同一处代码的同一种异常只发一次。源码运行和测试不上报。
_Avoid_: 崩溃报告（多数异常不会让 DJCat 退出）、日志上传（不发日志）

**Error Signature（报错指纹）**:
服务端判断两份 Error Report 是不是同一个错误的依据：异常类型、去掉时间、内存地址、路径和数字之后的消息，以及每一帧的文件和函数名。不含行号和日志，所以同一个 bug 换了电脑、时间或版本仍归到同一组。Admin Console 按它分组，每组再按电脑和日期各记一行次数。
_Avoid_: 报错 ID、hash（它是归并规则，不只是一个散列值）

### 窗口

**Resize Band（缩放命中带）**:
可缩放窗口沿边缘的一圈区域，在其中按下并拖动会改变窗口大小。主窗口和窗口化的 Projection 各有一条；主窗口右上角的最小化、最大化、关闭三个按钮上没有 Resize Band，按下去一律是点按钮。
_Avoid_: 边框（窗口化时那条 1 px 灰线才是边框）、缩放像素、拖拽边

**Background Effect（窗口背景透明材质）**:
由 Windows 在主窗口背后合成的透明材质，可选 Acrylic、Mica、MicaAlt、Aero 或 None，切换后立即生效；未设置时 Win11 为 Mica、Win10 为 None。只作用于主窗口和画在主窗口上的蒙层弹窗；投送、考试倒计时和全屏时钟各自的背景设置以及 Tray Menu 的亚克力都不受它影响。
_Avoid_: 背景（投送、倒计时和时钟的背景设置）、卡片材质、透明度

**Super Frame Rate Optimization（超级帧率优化）**:
动画不再按约每秒 60 步推进，而是机器跑得动多少就推进多少，所以高刷新率屏幕上的动画不再卡在 60 帧。它只解除 DJCat 自己的上限，不保证屏幕实际显示的帧数，那仍受刷新率和绘制快慢限制。默认开，可在 Developer Option 里停用。
_Avoid_: 解除 60 帧限制（容易理解成绕过垂直同步）、高帧率模式

**Frame Rate（帧率）**:
某个 DJCat 窗口每秒被重画的次数，由「显示帧率」标在主窗口、投送、考试倒计时和全屏时钟的左上角。窗口不动时为 0；开着 Super Frame Rate Optimization 时可以高于屏幕刷新率，多出来的帧系统不会都显示。它不是屏幕实际显示的帧数，Windows 不提供单个窗口的那个数。
_Avoid_: 刷新率、FPS（用它时要说清数的是重画次数）

### 触控

**Drag（拖动）**:
手指按在可滚动的区域上移动、页面跟着手指走的那一段。好不好看"跟手"：手指按住的那块内容是否一直待在手指下。
_Avoid_: 滑动（不分拖动和惯性，说清是哪一段；只在「新滑动触控」这种两段都管的名字里用）、拖拽（Home Card 排序时拖的是卡片，不是页面）

**Fling（惯性滑动）**:
手指带着速度离开之后，页面自己继续滚动、逐渐减速停下的那一段；手指再按下就停住，转回 Drag。好不好看"自然"：松手时的初速、减速的快慢和滚到尽头时的样子。
_Avoid_: 滑动、甩动（那是手势本身）、惯性滚动

**Pressed Look（按下的样子）**:
鼠标左键按住一个控件、还没松开时它显示的样子，比如按钮变色、下拉框的箭头下沉、菜单行变成选中的底色且文字变淡。它和 Hover 不是一回事：鼠标按住时两者同时显示，只是指着时只有 Hover。
_Avoid_: 悬停、高亮（不能拿 Hover 顶替 Pressed Look）

**Hover（悬停）**:
鼠标指着控件、没有按下时它显示的样子。手指不会悬停。
_Avoid_: 按下、选中

**Touch Press Feedback（新触控）**:
手指按住控件、Windows 还没认定这次触控是轻点、拖动还是长按时，DJCat 先替控件显示它的 Pressed Look。它只改样子，从不产生点击；Windows 自己的按下一到，就交还给控件。
_Avoid_: 触摸反馈、按压效果

### 外观

**Theme Color（主题色）**:
全软件的强调色，取自某个 Theme Color Preset 或 Custom Theme Color。深色主题下，软件自己背景上的控件显示它提亮后的样子（纯黑因此显示为白色）；Floating Button 和 Corner Button 始终用原色。
_Avoid_: 投送、倒计时和时钟背景里的"主题色"选项（历史名称，指默认底色，不是强调色）、强调色

**Theme Color Preset（预设主题色）**:
内置的命名 Theme Color：树人绿（默认）、系统蓝、罗小黑（纯黑）。主题色的罗小黑与横幅预设的罗小黑只是同名，互不联动。
_Avoid_: 默认颜色

**Custom Theme Color（自定义主题色）**:
用户最近一次在选色框里确定的颜色，只记一个。切到 Theme Color Preset 后仍然保留，可以一键切回；从未自定义过时不存在。
_Avoid_: 当前主题色（切到预设时两者不同）、上次颜色、颜色历史

**App Font（软件字体）**:
DJCat 显示文字所用的字体，覆盖主窗口、弹窗、Tray Menu、Display Window 和 Markdown 正文；代码保持等宽字体，Markdown 列表的圆点保持默认字体，都不跟随。Font Mode 为「统一」时由一款字体决定，中文缺字时用默认中文字体补上；为「中西文分开」时由 Latin Font 和 CJK Font 共同决定。只能选本机已安装的字体，选的字体在这台电脑上没装时显示为默认。
_Avoid_: 全局字体、界面字体（Display Window 也跟随）、系统字体（那是 Windows 的设置，「跟随系统」只是其中一个选项）

**Font Mode（字体模式）**:
App Font 的两种取法：「统一」和「中西文分开」。三个字体值各自保存，切换模式不改写任何一个。
_Avoid_: 普通模式、高级模式（与 Developer Option 的"高级设置"混淆）

**Latin Font（西文字体）**:
「中西文分开」时显示字母、数字和英文符号的字体，只能选不含汉字的字体（否则汉字也由它显示）；英文符号始终跟着它，不单独设字体。
_Avoid_: 英文字体、数字字体、符号字体

**CJK Font（中文字体）**:
「中西文分开」时显示汉字和中文标点的字体，只能选含简体中文的字体。
_Avoid_: 汉字字体、中文补充字体

### 设置

**Setting Section**:
设置页层级中的一个节点，由稳定 key、标题、图标和可选说明构成。顶层的"设置"是根 Section，只放通往子 Section 的导航行，以及排在它们前面、至多一条的反拦截提示。其他有子 Section 的节点可以在导航行之外再放 Setting Card 和纯文字小节（如全屏投送的「背景」「AI 整理」入口和下面的窗口、关闭行为卡片），但不放 Setting Preview。
_Avoid_: group（可折叠分组已退役）、页面（它不是导航页面，MainWindow 不感知它）

**Setting Route**:
从根到某个 Setting Section 的稳定 key 序列，如 `broadcast.background`。面包屑显示它，Setting Suggestion 指向它。
_Avoid_: path（与文件路径混淆）、breadcrumb（那是控件不是数据）

**Setting Card**:
Setting Section 中的一张设置卡片，通常绑定一个 `cfg` 配置项或一个动作按钮，不属于 Linked Setting Cards 时单独成卡。部分 Setting Card 只在前置配置取特定值时可见。它的说明一行放不下时换行，卡片随之长高，说明从不被省略；标题仍是一行。
_Avoid_: 设置项（泛指值本身）、Home Card

**Linked Setting Cards（联动卡片组）**:
一张控制卡片，加上显隐或取值受它控制、紧排在它后面的 Setting Card，连在同一块底板上。例如背景模式与纯色颜色、背景图片、缩放方式；显示主页横幅与横幅的其余设置。没有这种联动的卡片不连在一起。
_Avoid_: group、分组（可折叠分组已退役）、卡片列表

**Setting Preview**:
Setting Section 中目标界面按当前配置等比缩小后的样子，随所在 Section 的配置项变化立即重绘。它照真实的排布、尺寸和用户自己的数据（例如主页上实际存在的 Home Card）来画，而不是孤立地摆一张图片或一段文字。目标是主窗口时，宽高比跟着主窗口当前的宽高比实时变化。只显示状态，不接受输入。只放在叶子 Section 上，每个至多一个；不同叶子可以画同一个目标界面（主页横幅和外观都画主窗口），但同一条 Setting Route 上不重复。
_Avoid_: 缩略图、示意图（静态图片）、截图

**Developer Option（开发人员选项）**:
只供开发人员调试的开关，集中在 设置 › 应用 › 开发人员选项，默认全部关闭；目前有停用新触控、停用新滑动触控、停用超级帧率优化、停用页面懒加载和显示帧率。它们改的是软件的手感、帧率或加载方式，或者显示调试信息，不是老师日常要调的设置，所以不出现在 Setting Suggestion 里。
_Avoid_: 实验性功能（旧名）、高级设置、测试版功能

**Setting Suggestion**:
搜索框输入时弹出的一条建议，指向某个 Setting Card 及其所属 Setting Route。只在有输入时存在，不持久化，也不改变页面内容。
_Avoid_: 搜索结果（设置页不再有结果列表）、筛选项

### 反弹窗拦截

**反弹窗拦截（Anti Popup-Block）**:
一个默认关闭的开关。开启后，电教猫显示给系统的产品名称（Windows 文件属性里的 ProductName）换成伪装产品名，使按产品名误判的「弹窗拦截 / 桌面管理 / 安全防护」类软件（如希沃管家）不再把它的窗口当成广告弹窗关闭；关闭开关则还原成原来的名字（Pro 5 是「电教猫 Pro 5」，Pro 6 是「电教猫 Pro」）。开启和关闭都在重启后生效。它只改变电教猫自身呈现给系统的名字，不注入、不挂钩、不修改也不关闭任何第三方软件。
_Avoid_: 拦弹窗、拦广告（它不拦截任何东西，只是避免自己被误当成弹窗）、注入、挂钩、免杀、杀毒

**伪装产品名（Disguised ProductName）**:
反弹窗拦截开启时，电教猫呈现给系统的那个普通英文名，默认 `DJCat Pro`。可随机换成「英文词拼接加一位数字」的新名、由用户填一个自定义名，或在自动管理下按轮换间隔每隔几天自动随机换（见 管理模式）。它只影响在 Windows 文件属性和任务管理器里看到的名字，不影响软件界面上的标题——界面标题不变，由个性化设置决定、可被用户自定义。
_Avoid_: 窗口标题（那是可被用户自定义的个性化项，不是这个）、进程名、文件名（都不变）、给产品本身改名

**管理模式（Management Mode）**:
反弹窗拦截开启后，对伪装产品名的管理方式，分「自动管理」和「手动管理」两种。自动管理按轮换间隔每隔几天自动换一个随机伪装名；手动管理不自动换，由用户手动随机换名或填一个自定义名。首次开启默认落在自动管理。切换管理模式不需要重启——只改设置，下次换名时才体现。
_Avoid_: 总开关（先有反弹窗拦截开着，才谈管理模式，两者不是一回事）、自动/手动「更新」（Client Update、Application Update 才叫更新）

**轮换间隔（Rotation Interval）**:
自动管理下两次自动换名相隔的天数，默认 3，可填 1–30。从上次换名日期算起、到点才换；错过多个周期只补换一次。只有自动管理用它。
_Avoid_: Scheduled Task、定时任务（它不走调度循环，在启动时判定）、倒计时

**上次换名日期（Last Rename Date）**:
伪装产品名最近一次被改掉的日期，是自动轮换到点判定的基线。任何一次换名——自动轮换、手动随机、手动自定义、首次开启落名——都把它更新为当天。它落在未来（机器时钟被重置）时当作时钟出错，立即换名并重设基线。
_Avoid_: 安装日期、上次启动时间

**反拦截提示（Anti-Block Tip）**:
根 Section 最上面、排在导航行之前的一条黄色提示，建议「主页以外的窗口刚打开几秒就自动消失」的用户尝试开启反弹窗拦截。它是根 Section 内容的一部分，随根页一起滚动、一起被推走，不固定在页面顶部。它是无条件提示，不检测窗口是否真被关闭；黄色只是为了醒目，不表示出了错。「前往开启」不替用户进入，只在根页上把「反弹窗拦截」导航行描一圈边，看不全时才先滚到它露出来，由用户自己点进去。右上角的关闭只隐藏本次启动、下次启动再次出现，「不再显示」永久隐藏；反弹窗拦截已开启时绝不显示。
_Avoid_: 检测、告警（它不检测任何东西）、InfoBar、弹窗、Setting Suggestion（那是搜索建议）

## Example dialogue

> **Dev:** "定时播报是不是把全屏投送安排到某个时间？"
> **Domain expert:** "不是。Projection 显示文字；Broadcast Task 到点播放 Audio Source。"

> **Dev:** "关闭主窗口时，会不会触发'电教猫关闭时'的自动任务？"
> **Domain expert:** "不会。关闭主窗口只是隐藏；该 Application Lifecycle Event 只由 Tray Menu 的退出程序触发。"

> **Dev:** "想让班级优化大师一直开着，加一条'电教猫启动时'打开它的自动任务就行吧？"
> **Domain expert:** "那只在启动时打开一次，学生关掉就没了。要它一直开着，用 Process Guard：电教猫运行期间它一不在就被拉起来。"

> **Dev:** "发现新版本后直接走应用市场更新就行吗？"
> **Domain expert:** "先说清是哪一种版本。Client Update 更新 DJCat；Application Update 更新市场里的某个 Application。"

> **Dev:** "预览版发了，所有班级都会收到吗？"
> **Domain expert:** "不会。只有打开 WinUI Preview 选项的 Pro 5 才会提示。等 Promotion 之后，所有人才会收到 Pro 6。"

> **Dev:** "后台点了更新，学生机上的 DJCat 也会跟着升级吗？"
> **Domain expert:** "不会。那是 Server Update，只换服务端，Server Version 从 1.4.8 往上走；DJCat 5.2.0 要等 Client Update。"

> **Dev:** "每天换一张壁纸，周末两天没开机，周一会连换三张吗？"
> **Domain expert:** "不会。Interval Task 错过多少个到点都只做一次 Catch-up Run，周一开机换一张，Current Wallpaper 往后挪一位。"

> **Dev:** "在设置里搜'背景颜色'，页面会只留下匹配的卡片吗？"
> **Domain expert:** "不会。设置搜索只弹 Setting Suggestion，点一条才跳到对应的 Setting Route，页面本身从不筛选。"

> **Dev:** "设置里的「应用」那一节是管应用市场的吧？"
> **Domain expert:** "不是。那一节管 DJCat 自己的检查更新、开机启动、存储模式、Cache 和 Log；应用市场里可安装的东西才叫 Application，它们没有设置项。"

> **Dev:** "大屏上滑设置页不跟手。"
> **Domain expert:** "是 Drag 还是 Fling？手指按着时页面落后于手指，是 Drag；松手后滑得太近、停得太急，是 Fling。两段分开调。"

> **Dev:** "学校的铃比标准时间晚 3 秒，把全屏时钟也调慢 3 秒吧？"
> **Domain expert:** "全屏时钟显示 Calibrated Time，不跟偏移。把 Time Offset 设成 −3，Bell Time 就慢 3 秒，到点的定时播报和铃同时响。"

> **Dev:** "把主窗口的边框再调宽一点，手指好拖。"
> **Domain expert:** "你说的是 Resize Band，不是边框。可以加宽，但它在右上角三个按钮上始终让位，按钮上一律是点击。"
