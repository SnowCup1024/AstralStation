# Alpha 更新记录

星间驿站从独立的 WinUI 启动管理工具发展到支持 Steam 国服配置、后台进程监测、运行日历与安装更新的 Windows 游戏工具箱。

共 53 个版本，56 笔提交，56 次推送。按当前主分支各提交首次推送的 UTC 时间倒序排列。未编号提交归入随后首个带版本号的提交。

## Alpha Release · 统一 Alpha 发布名称

2026-12-27 07:48:46（UTC） · 提交 [`7d36a13`](https://github.com/SnowCup1024/AstralStation/commit/7d36a13f59ab26c53f3a3901b74f9f54c2e9188b)

- 窗口、关于页与安装器统一显示 Alpha Release，程序集版本推进到 1.0.0-alpha.109。
- 安装器以 10.9 比较旧版，识别同版修复。安装包更名为 AstralStation-Alpha-Release-Setup.exe，本地更新入口接受新文件名。

## Alpha 10.8 · 自动监测推荐游戏与日历时长

2026-12-05 04:55:22（UTC） · 提交 [`3ea30bb`](https://github.com/SnowCup1024/AstralStation/commit/3ea30bbd3e8dc227b4ce713d0575d96879e2034c)

- 启动时扫描已安装的推荐游戏，设置页可重新扫描。保留用户移除的项目和关闭后台的选择，移出队列时保留仍有其他来源的监测项。
- 日历同时显示起止时间和总时长。合并记录按实际覆盖区间计时，重叠只计一次，中间空档不计入。

## Alpha 10.7 · 识别星布谷地

2026-12-01 05:05:46（UTC） · 提交 [`98df2bc`](https://github.com/SnowCup1024/AstralStation/commit/98df2bc892c47a38f6b3b20b275f2766de5e2ed9)

- 推荐列表新增星布谷地，按中英文安装目录名查找 PetitPlanet.exe，供添加任务与监测时使用。

## Alpha 10.6 · 统一每日重置与 Steam 等待时间

2026-11-02 14:21:23（UTC） · 提交 [`2153ac2`](https://github.com/SnowCup1024/AstralStation/commit/2153ac235940aef1839dbb07e7690bee70715026)

- 监测项支持每日重置，默认本地 04:00。同步项沿用队列任务设置，日历按重置周期归档，跨周期的记录分开显示。
- Steam 初始等待固定为 60 秒，无法读取进程身份时也执行超时。游戏已启动后继续等待退出，移除手动取消入口。
- 国服配置完整后默认开启时长联动，保留手动关闭的选择，入口移到国服页右上角。

## Alpha 10.5 · 识别安装模式并按内容更新

2026-10-28 04:44:26（UTC） · 提交 [`5e04f21`](https://github.com/SnowCup1024/AstralStation/commit/5e04f21d9f2ffeddcf5a4afac7e3a40954d04a49)

- 结合安装目录和卸载登记判断新装、更新、修复或降级，在安装前展示版本变化并阻止旧版覆盖新版。
- 完整安装包为文件生成内容校验信息。解压前跳过相同文件，保留其时间，补齐缺失或损坏的文件。

## Alpha 10.4 · 只接管 Steam 计时与合并日历记录

2026-10-28 04:32:41（UTC） · 提交 [`fbca1e2`](https://github.com/SnowCup1024/AstralStation/commit/fbca1e231da1a1a4f793108680da294e582b9592)

- 从其他入口启动游戏时，后台先写入一次性计时请求。Steam 延迟响应或游戏已退出时，消费请求的进程也不会开关启动器。
- 日历合并同一游戏重叠或间隔不足 5 分钟的记录，保留各来源和原始文件。间隔恰好 5 分钟时分开显示。

## Alpha 10.3 · 安装前安全退出与后台降耗

2026-10-28 04:18:50（UTC） · 提交 [`d08800c`](https://github.com/SnowCup1024/AstralStation/commit/d08800c51195f918bdecb825a6d9a5dbb59f8dad)

- 更新和卸载先请求主程序保存并退出，再停止普通后台。交互未结束、保存失败或 Steam 正在计时时中止操作。
- 后台改为每 30 秒检测一次，每轮共用进程快照，空闲时减少检查点写入。队列和 Steam 等待独立计时。

## Alpha 10.2 · 队列同步与国服配置状态

2026-10-27 16:50:40（UTC） · 提交 [`d65ba6a`](https://github.com/SnowCup1024/AstralStation/commit/d65ba6a4b1e712a2d5d09df87a596d0827791ba8)

- 今日队列自动加入监测，移出时清理仅由队列生成的项。脚本与快捷方式按选定进程名识别，记录实际程序路径。
- 国服配置页根据本地文件刷新状态，无须等待网络检查。Steam 联动使用实际游戏程序进行监测。

## Alpha 10.1 · 改用可选安装目录的安装向导

2026-10-27 14:31:53（UTC） · 提交 [`b474237`](https://github.com/SnowCup1024/AstralStation/commit/b4742371473da048efe05effeba844664197ee95)

- 从 Velopack 切换到 Inno Setup。首次安装手动选目录，确认后安装，更新和本地安装入口共用完整 Setup。
- 卸载默认保留数据，删除默认数据需二次确认，保留自定义目录。登录启动指向安装位置。

## Alpha 10.0 · 无窗口 Steam 时长联动

2026-10-27 13:58:09（UTC） · 提交 [`264ad51`](https://github.com/SnowCup1024/AstralStation/commit/264ad51a003d01d2245709f4b6f9fde71f17c41c)

- 由 Steam 启动独立的 --steam-bridge 进程。游戏已有实例时直接等待，否则复用或启动官方启动器。普通后台退出不影响等待进程。
- 加入从其他入口启动游戏时的自动联动。新配置直接使用后台程序，保留已有自定义脚本与备份。

## Alpha 5.2 · 日历独立导航与后台记录

2026-10-27 07:47:24（UTC） · 提交 [`118aef9`](https://github.com/SnowCup1024/AstralStation/commit/118aef9a3ab84bacec3a7e14f06024ef11d713fe)

- 将运行日历从启动管理移到侧边栏。按日期汇总队列与后台历史，显示来源、未记录退出时间的状态和结束原因。

## Alpha 5.1 · 管理后台监测清单

2026-10-27 07:31:35（UTC） · 提交 [`db2be97`](https://github.com/SnowCup1024/AstralStation/commit/db2be973fc9a783a48bea9c870792024ac47a68d)

- 设置页支持查看、添加和编辑监测项，复用推荐游戏识别。关闭监测时保留清单，启用后可检查并恢复未运行的后台。

## Alpha 5.0 · 独立游戏监测后台

2026-10-27 07:26:15（UTC） · 提交 [`84f84db`](https://github.com/SnowCup1024/AstralStation/commit/84f84db1d2b4b847ec332e1be21d82b81e4dde8d)

- 新增 AstralStation.Monitor.exe，独立于主窗口运行。主程序通过当前用户的命名管道查询状态或请求保存退出。
- 监测清单、活动检查点和按日期保存的历史独立写入，避免后台与启动队列覆盖同一记录。

## Alpha 4.0 · 引入安装与更新包

2026-10-27 07:19:31（UTC） · 提交 [`263ba43`](https://github.com/SnowCup1024/AstralStation/commit/263ba43d47276fb1fecbfcdeb220605965ab22c8)

- 使用 Velopack 打包自包含应用，增加安装器和更新包。应用内增加版本检查与更新入口，调整安装后的登录启动处理。

## Alpha 3.10 · 避免系统图标读取导致闪退

2026-10-24 03:15:10（UTC） · 提交 [`0d926a9`](https://github.com/SnowCup1024/AstralStation/commit/0d926a9ca4d4ba640f9eff27fb72f706ee2882c8)

- 将 Windows Shell 游戏图标读取移至后台，避免 Steam 页面加载期间界面重入。队列和日历共用调整后的图标加载逻辑。

## Alpha 3.9.4 · 提前刷新登录启动登记

2026-10-23 14:59:42（UTC） · 提交 [`bb969e6`](https://github.com/SnowCup1024/AstralStation/commit/bb969e6c265214d67f9e93ec3296179bbab0af1d)

- 在单实例转交之前刷新已有登录启动路径。即使新版没有打开独立窗口，也能更新登记。构建脚本不再改动登录启动设置。

## Alpha 3.9.3 · 保留登录启动与恢复倒计时窗口

2026-10-23 04:26:07（UTC） · 提交 [`8023d83`](https://github.com/SnowCup1024/AstralStation/commit/8023d834391af9b821c26e866889ba506f4f2a32)

- 登录启动使用独立的程序副本，避免旧构建清理后启动路径失效。
- 修复游戏退出后窗口未恢复的问题，让用户看得到完成倒计时并可取消退出。

## Alpha 3.9.2 · 对齐 Steam 卡片边框

2026-10-22 05:03:33（UTC） · 提交 [`d400255`](https://github.com/SnowCup1024/AstralStation/commit/d400255a92609b0787bc505fe04371a7e8a21263)

- 统一游戏卡片的状态边框和交互区域，悬停、按下及键盘聚焦时沿用相同的圆角和边界。

## Alpha 3.9.1 · 返回启动管理时恢复页签

2026-10-22 04:55:26（UTC） · 提交 [`30d7638`](https://github.com/SnowCup1024/AstralStation/commit/30d76389fb375e42e1d9b18516f648ec7da7ef0b)

- 侧边栏切回启动管理时保留本次会话选择的今日队列、任务库或运行日历，避免页签与实际内容不一致。

## Alpha 3.9 · 恢复任务完成倒计时

2026-10-22 04:48:42（UTC） · 提交 [`e64b2e1`](https://github.com/SnowCup1024/AstralStation/commit/e64b2e138f871ce7a2622d4cc870782f932ad2d1)

- 修复全部完成后未触发倒计时的问题。窗口恢复、调整大小或停留在其他页面不再干扰自动退出判断。

2026-10-21 17:26:17（UTC） · 提交 [`814abf2`](https://github.com/SnowCup1024/AstralStation/commit/814abf2fe2147181e4f85c8c2b45484b991db1f6)

- 删除维护规范中关于文档结构参考来源的附注。此次只调整说明，没有改动应用。

## Alpha 3.8.1 · 减少界面和检测的重复工作

2026-10-21 17:17:24（UTC） · 提交 [`a166049`](https://github.com/SnowCup1024/AstralStation/commit/a166049f43be2a7aef0c50128e2aa5f812255158)

- 进度环减少重复绘制，安装检测复用已归一化的名称。减少任务编辑时的重复克隆和国服配置检查中的重复处理。

## Alpha 3.8 · 优化队列轮询和日历查找

2026-10-21 17:11:20（UTC） · 提交 [`f7d4298`](https://github.com/SnowCup1024/AstralStation/commit/f7d42984958fafbe6825c907a9cfcc7974df6dbe)

- 调度轮询复用进程名集合，减少按日期查找日历记录的重复工作。调整并发加载图标时的缓存写入。

## Alpha 3.7.2 · 展开配置状态说明

2026-10-21 17:01:07（UTC） · 提交 [`1287949`](https://github.com/SnowCup1024/AstralStation/commit/12879495a6da547fcf341ea2ad5db35822cbfbd1)

- 给 Steam 配置状态文字留出更多显示空间，移除整套配置的一键应用入口，保留分步操作。

## Alpha 3.7.1 · 按完成状态显示任务操作

2026-10-21 15:00:14（UTC） · 提交 [`a6be1c2`](https://github.com/SnowCup1024/AstralStation/commit/a6be1c2987499393afc8b22499d34987fd03512c)

- 未完成任务提供启动和标注完成，已完成任务提供重试和重置进度。选中任务后只显示符合当前状态的操作。

## Alpha 3.7 · 拆分任务重置与占位文件操作

2026-10-21 14:41:38（UTC） · 提交 [`07194cd`](https://github.com/SnowCup1024/AstralStation/commit/07194cd317315bb5c6a02c8b6a4295ef3d19ad6b)

- 区分选中任务和全部任务的重置操作，调整启动与重试入口。
- 空 EXE 支持直接生成。已有文件时显示实际大小，禁用生成并提供原因，避免覆盖。

## Alpha 3.6 · 简化国服配置和完成退出

2026-10-21 14:19:32（UTC） · 提交 [`9f72307`](https://github.com/SnowCup1024/AstralStation/commit/9f723074ca8cd37acedc73dd276844c902228733)

- 进入游戏配置时补齐缺失的启动脚本，保留已有脚本。将维护约定从产品说明中拆出。
- 本轮任务完成或登录启动发现任务已完成时可倒计时退出。用户手动打开已完成的队列时窗口保持打开。

## Alpha 3.5 · 切换页面时保持配置响应

2026-10-21 13:45:49（UTC） · 提交 [`7686067`](https://github.com/SnowCup1024/AstralStation/commit/76860679c15ad4905ec248db48e024cdee52ad48)

- 后台检查使用独立的配置快照，异步读取版本信息。切换页面时减少重复初始化和等待，避免检查阻塞导航。

## Alpha 3.4.2 · 启动选项改为手动粘贴

2026-10-21 05:02:32（UTC） · 提交 [`8aa2912`](https://github.com/SnowCup1024/AstralStation/commit/8aa291274bfe3f3f802a3b5678cb3e4ee5dec450)

- Steam 启动选项只提供复制入口，由用户在游戏属性中粘贴。配置流程不再直接写入账号 VDF。

## Alpha 3.4.1 · 调整弹窗可用区域

2026-10-21 04:53:18（UTC） · 提交 [`a9218d9`](https://github.com/SnowCup1024/AstralStation/commit/a9218d9c2c8f50770a6dfed6becbe45143b0fdd2)

- 弹窗相对窗口居中，四周预留约 5% 的空间，限制大段配置预览占用的宽度和高度。

## Alpha 3.4 · 启动扫描与文件变更审阅

2026-10-21 04:43:38（UTC） · 提交 [`fdd588e`](https://github.com/SnowCup1024/AstralStation/commit/fdd588e4fb9b10a74ec973ab8d7cbe3ea313f4cb)

- 应用启动时扫描游戏路径，复用扫描结果。调整文件逐行对比和代码文本显示，便于核对配置变更。

## Alpha 3.3 · 重置导航目的页并展开文件对比

2026-10-20 14:37:57（UTC） · 提交 [`b657f86`](https://github.com/SnowCup1024/AstralStation/commit/b657f86fc59b43a01d5e6486c5a9f224569e9072)

- 再次进入启动管理时返回今日队列，进入 Steam 模块时返回游戏列表。配置预览显示完整文件内容，便于检查修改前后差异。

## Alpha 3.2.2 · 自动补齐路径与浮层提示

2026-10-20 14:22:14（UTC） · 提交 [`dc92b45`](https://github.com/SnowCup1024/AstralStation/commit/dc92b45b2fca5853431a34aa83b2a18f3561ba13)

- 检测缺失的游戏和启动器路径，保留已填写的项目。操作结果通过浮层显示，减少提示出现时页面布局移动。

## Alpha 3.2.1 · 后台路径检测与错误提示

2026-10-20 14:12:35（UTC） · 提交 [`ba009c0`](https://github.com/SnowCup1024/AstralStation/commit/ba009c09a91c1b86f63fa68996f23aa0f7498793)

- 将路径搜索与界面更新分开处理。未找到 Endfield.exe 时列出已检查的位置，并提示手动选择游戏目录。

## Alpha 3.2 · 分步配置与保留路径大小写

2026-10-20 14:06:03（UTC） · 提交 [`13c3fc4`](https://github.com/SnowCup1024/AstralStation/commit/13c3fc45f73d6da4bad4eceb8d114974c23e3de0)

- 按前置条件逐步启用 Steam 配置卡片，缺少条件时说明原因。调整路径规范化处理，保留实际路径的大小写。

## Alpha 3.1.2 · 限制自动最小化的触发范围

2026-10-20 04:07:33（UTC） · 提交 [`c6d7d29`](https://github.com/SnowCup1024/AstralStation/commit/c6d7d29620db04e6196c06adceb4243004644929)

- 调度事件区分本次实例主动启动和发现已有进程。仅主动启动游戏时触发最小化，监测到外部启动的游戏不打断当前操作。

## Alpha 3.1.1 · 保留日历选中状态

2026-10-20 03:58:53（UTC） · 提交 [`6ab6ab2`](https://github.com/SnowCup1024/AstralStation/commit/6ab6ab254462ce4f753f9324d27696578c190698)

- 调整日历日期的悬停样式，鼠标经过日期时仍能辨认当前选中的日期。

## Alpha 3.1 · 日历默认定位今天

2026-10-19 15:48:17（UTC） · 提交 [`1e09c3c`](https://github.com/SnowCup1024/AstralStation/commit/1e09c3cb3094260a6b6e7feac8a3b80cb4e5af31)

- 进入日历时默认选中当天，并展示对应日期的运行记录。

## Alpha 3.0 · 增加 Steam 启动国服配置

2026-10-19 15:43:46（UTC） · 提交 [`f8dc10f`](https://github.com/SnowCup1024/AstralStation/commit/f8dc10f9448d6096980d22ef0fc1f934b24c4b76)

- 为终末地加入 Steam 账号选择、路径设置、占位程序、ACF 清单和启动选项配置。
- 生成启动脚本，让 Steam 通过脚本调用实际启动器。配置操作加入文件预览、备份与撤销处理。

## Alpha 2.1.2 · 调整队列进度环与排版

2026-10-18 14:50:43（UTC） · 提交 [`df75607`](https://github.com/SnowCup1024/AstralStation/commit/df75607de05a899097b96072ed2e98f40185bea4)

- 缩小并居中队列进度环，在任务之间加入浅色分隔线。放大页签和任务文字，调整日历及编辑窗口排版。

## Alpha 2.1.1 · 展示任务顺序

2026-10-18 14:19:19（UTC） · 提交 [`7fd53f0`](https://github.com/SnowCup1024/AstralStation/commit/7fd53f071ab902e0507ab2accc1b95b211a2253e)

- 任务列表显示顺序编号，拖动手柄移至右侧。调整排序后更新列表中的序号。

## Alpha 2.1 · 恢复原生 DPI 布局

2026-10-18 14:08:42（UTC） · 提交 [`74ceabf`](https://github.com/SnowCup1024/AstralStation/commit/74ceabf6839caab4058461fcc31d75d8487dad8e)

- 取消固定窗口尺寸和整体缩放，恢复调整大小及最大化。窗口按所在显示器 DPI 布局，扩大窗口时为内容提供更多空间。

## Alpha 2.0.1 · 合并游戏检测实现

2026-10-18 05:47:27（UTC） · 提交 [`b723560`](https://github.com/SnowCup1024/AstralStation/commit/b7235601dca8237063c0695e8f59c65f71bb5e8a)

- 将新增游戏的检测规则并入推荐模块，集中处理启动器和程序名匹配。清理重复的项目文件，整理队列会话和构建入口。

## Alpha 2.0 · 扩展独立客户端识别

2026-10-18 05:34:12（UTC） · 提交 [`68c74f9`](https://github.com/SnowCup1024/AstralStation/commit/68c74f9d07b5dbb13f089b5d7f563a455c15963c)

- 新增重返未来：1999、异环、无限暖暖等游戏的安装检测，利用本机安装信息与快捷方式识别目标。
- 保留快捷方式携带的参数，排除 Steam、模拟器和辅助程序，避免将它们识别为独立客户端。

## Alpha 1.7 · 引入窗口尺寸预设

2026-10-17 18:42:32（UTC） · 提交 [`de3c985`](https://github.com/SnowCup1024/AstralStation/commit/de3c985c1913dd766d0228955fd77e2244547820)

- 提供四档 16:9 窗口尺寸，在外观设置中选择并保存。按预设尺寸缩放界面，同时调整标题栏和窗口控制。

## Alpha 1.6.1 · 进度环适配可用空间

2026-10-17 18:36:00（UTC） · 提交 [`fd7a131`](https://github.com/SnowCup1024/AstralStation/commit/fd7a1313f062eb11f416ce6c88f1ac0a48065281)

- 队列进度环随可用区域调整大小。收紧导航间距，并在侧栏显示模式变化时重新安排内容。

## Alpha 1.6 · 支持新版接管已有实例

2026-10-17 18:10:14（UTC） · 提交 [`7f6e182`](https://github.com/SnowCup1024/AstralStation/commit/7f6e1825fa1a9dfa7822c35145a6e95c5fc9a08e)

- 加入程序版本比较和实例交接。新版启动时可请求旧版移交运行状态，并在接管后恢复正在跟踪的任务。
- 调整启动请求的处理顺序，区分唤起已有窗口与新版接管。

## Alpha 1.5.1 · 异步加载游戏图标

2026-10-17 10:06:47（UTC） · 提交 [`69e6098`](https://github.com/SnowCup1024/AstralStation/commit/69e6098a67f4f2e3c246593ab98f4a36713f08f7)

- 统一任务和日历的图标加载。路径变化时异步刷新图标，并缓存读取失败的结果，减少对无效目标的反复访问。

## Alpha 1.5 · 合并进度显示与精简队列

2026-10-17 05:58:56（UTC） · 提交 [`e3d10df`](https://github.com/SnowCup1024/AstralStation/commit/e3d10dfe12ba74968db46d094931570dc2146640)

- 将队列完成情况集中到进度环，调整暂停操作和空列表提示。移除独立的活动日志入口，保留本地日志文件。
- 全部任务完成且监测结束后可等待 15 秒退出，交互中或历史保存失败时保持打开。

## Alpha 1.4 · 实时倒计时与整月日历

2026-10-17 05:30:10（UTC） · 提交 [`b222eec`](https://github.com/SnowCup1024/AstralStation/commit/b222eec6600fdc73070d491956c3a695754c0de4)

- 任务卡片采用三行布局，实时更新等待倒计时。选中任务后显示对应操作，任务库支持拖动和上移、下移。
- 日历按整月绘制并支持切换月份，增加最近 24 小时活动入口。

## Alpha 1.3 · 紧凑布局与长路径显示

2026-10-17 05:01:16（UTC） · 提交 [`ebab6fb`](https://github.com/SnowCup1024/AstralStation/commit/ebab6fbde797b2f405b75a7a82d8c590fa1d74f2)

- 队列、任务库和日历统一使用 80 像素图标。长路径保留首尾，悬停可查看全文，复制和启动仍使用原始路径。
- 记录旧启动管理日历按原日期合并的结果。保留原文件，不为缺失的退出时间和重置时间补造数据。

## Alpha 1.2 · 调整设置与添加任务流程

2026-10-16 17:04:53（UTC） · 提交 [`3f162ed`](https://github.com/SnowCup1024/AstralStation/commit/3f162ed92ca6ce94d06c935e12db846724835700)

- 运行选项改用等宽下拉框，侧栏展开与折叠时保持菜单位置。
- 将安装检测移入添加任务弹窗，切换回手动填写时保留草稿。新建、编辑和启动选项使用不同标题。

## Alpha 1.1 · 整理操作栏与推荐列表

2026-10-16 15:54:11（UTC） · 提交 [`c137348`](https://github.com/SnowCup1024/AstralStation/commit/c1373486514a8be63e1a4b6d3a981e5dc378ea41)

- 重新组织今日队列和任务库的选中操作，调整推荐列表和任务完成标记。
- 运行记录改用原生日历界面，支持换月及按日期查看记录。

## Alpha 1.0 · 用 C# 重写启动管理

2026-10-16 10:38:31（UTC） · 提交 [`b3d14fa`](https://github.com/SnowCup1024/AstralStation/commit/b3d14fa76058998a982eb69ae453e019ce13bb77)

- 将原有启动管理功能接入 WinUI 应用，提供今日队列、任务库和运行日历。支持编辑任务、推荐添加和调度执行。
- 分开保存任务配置、运行状态与历史。接入托盘、窗口恢复和重复启动时的实例唤起。

2026-10-16 10:16:35（UTC） · 提交 [`00a7692`](https://github.com/SnowCup1024/AstralStation/commit/00a76927848f5e63cf1cc97ec56ed612e6076aec)

- 创建应用工程、解决方案和构建脚本。主窗口负责模块导航，提供设置与介绍页面，为启动管理接入准备入口。

2026-10-16 10:10:34（UTC） · 提交 [`8ad78c7`](https://github.com/SnowCup1024/AstralStation/commit/8ad78c7461789c80bdf8160edcf815f1b04f5920)

- 建立仓库，配置文本换行和忽略规则。记录简体中文 Windows 游戏工具箱的定位，确定先开发启动管理。
