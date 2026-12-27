# 星间驿站开发指南

本指南记录工程决策、版本规则和交付物格式。智能体的授权与工作方式见 [AGENTS.md](AGENTS.md)。

## 重构边界

星间驿站是游戏启动管理与运行时间记录工具。v2.0 从 [Alpha Release](https://github.com/SnowCup1024/AstralStation/releases/tag/alpha-release) 开始重构。旧版功能演变见 [Alpha 更新记录](Docs/Changelog/Alpha.md)。

- **兼容基线**为 Alpha 10.8，覆盖其后的 Alpha Release。旧用户应能升级并继续使用已有任务、设置、运行历史和自定义脚本。变更存储格式时明确旧数据的读取、转换和失败恢复方式。更早版本的支持范围尚未确定。
- **数据安全**贯穿重构。退出、更新或卸载工具箱不能结束游戏或丢失用户数据。保存失败时保留原数据，禁止静默覆盖。卸载默认保留数据，删除需要用户明确选择并再次确认，保护自定义目录、游戏文件和 Steam 文件。
- **技术选型和模块划分**随重构决策更新。兼容性按用户可见结果判断。旧界面、进程结构、轮询间隔、存储布局和安装技术均可重新设计，无需复制旧实现或并行保留两套代码。

## 数据目录

以数据根目录为边界，Settings 保存应用设置与监测清单，Launch 保存任务与完成状态，Runtime 保存独立的后台检查点和交接状态，Logs 存放日志。History 下的 Launch 与 Monitor 分属主程序与后台，各自按 yyyy-MM.json 保存，日期作为键。月份首次写入时读取并校验该月旧记录，成功后只读取新文件。旧文件留在原位，校验失败不覆盖。普通 JSON 使用唯一临时文件和原子替换，备份随文件保存。Steam 配置、脚本与回滚清单保持原位置。首次启动主程序或后台时按数据根目录互斥导入 Alpha 配置与运行状态，保留旧文件，不覆盖已存在的目标。完成标记 .layout-v2 防止再次导入已消费的交接记录。

## 版本命名

v2.0 使用四段十进制版本 `主版本.次版本.阶段.轮次`。以 [Version.props](Version.props) 为统一来源，程序集、Windows 文件版本、产品版本和更新比较使用相同的四段数字，按段比较。显示名称与产物名由数字派生。

| 内部版本 | 软件显示 | GitHub 发布标题 | 标签 |
| --- | --- | --- | --- |
| `2.0.1.1` | v2.0 Beta 1.1 | v2.0 Beta 1 | `v2.0-Beta-1` |
| `2.0.1.2` | v2.0 Beta 1.2 | v2.0 Beta 1 | `v2.0-Beta-1` |
| `2.0.2.1` | v2.0 Beta 2.1 | v2.0 Beta 2 | `v2.0-Beta-2` |
| `2.0.3.0` | v2.0 Release | v2.0 Release | `v2.0-Release` |

- 从 `2.0.1.1` 起步。当前阶段已有编号提交时，取已用最高轮次加一。首次提交前的修正和重试属于本轮。未编号文档提交不占轮次。同版本例外见[交付范围](AGENTS.md#判断交付范围)。
- 进入下一 Beta 时阶段加一、轮次回到 1。转正时阶段加一、轮次归零，确保正式版高于最后一轮 Beta。上表以 Beta 2 后转正为例。
- 同阶段各轮共用发布目录和安装包名 `AstralStation-<标签>-Setup.exe`。文件名和标签不含轮次，不能据此判断同阶段升级顺序。日常 Beta 只提交推送，打包不创建或移动标签。按明确要求发布 Beta 时使用预发行版，排除在升级检测之外。应用仅查询 GitHub releases/latest，按正式发行标题和安装包名识别版本。同一主次版本的正式版高于所有 Beta，具体覆盖顺序由安装器核对四段版本。

## 更新日志

[Docs/Changelog](Docs/Changelog) 下的 [Alpha.md](Docs/Changelog/Alpha.md) 记录主分支保留的 Alpha 历史。重构从 `v2.0-Beta-1.md` 开始，每个阶段一个文件，下一阶段使用 `v2.0-Beta-2.md`，正式版使用 `v2.0-Release.md`。文件名取发布标签，首次产生对应版本时创建。

1. 一级标题写阶段名称和“更新记录”。用一句话概括实际交付内容，统计不同轮次和已发生的推送次数。版本、轮次及同轮内的提交全部按时间倒序，最新在上。
2. 二级标题写完整显示版本和主题，例如 `v2.0 Beta 1.1 · 建立应用入口`。每笔提交单独列出实际变化、影响范围及必要原因。经确认的同号提交归入同一轮，保留每笔记录。
3. 未编号提交归入其后首个明确编号的版本。确定版本时从 Git 历史逐笔补录，包括文档提交。没有对应版本前无需预建文件，也不回填上一版。
4. 每组列表上方写 `YYYY-MM-DD HH:mm:ss（UTC） · 提交`，接以短提交号为文字、完整提交地址为目标的链接。时间取 GitHub 主分支实际推送时间。一次推送多笔提交时共用时间，按提交顺序倒排，推送只计一次。
5. 当前提交先标为 **本次更新**，未推送不计入统计。下一次提交前用真实时间和链接补齐已推送条目。若多笔提交待推送，分别保留占位，按 Git 历史核对。除补齐元数据和更新摘要统计外，保留已记录内容。纠错和撤回另记在发生变更的条目下。

## 验证与构建

### 隔离验证

按改动选择边界样本。版本比较可检查最后一轮 Beta 与正式版的顺序。数据升级可用合成的 Alpha 10.8 和 Alpha Release 样本，检查任务、设置和历史是否可读，以及转换中断后原数据是否可恢复。

旧版 `--data-dir` 只指定数据目录，`--steam-root` 只覆盖部分 Steam 路径。涉及登录启动、注册表、快捷方式或进程控制时，另行核实隔离范围。临时配置、样本与验证脚本集中放在 `.build` 的独立临时目录。

### 工程与本地打包

[解决方案](AstralStation.slnx) 收录 四个工程。Core 定义模型和业务规则，不依赖其他项目。Infrastructure 实现平台和数据访问，仅引用 Core。Desktop 与 Monitor 分别引用这两个类库，彼此独立。WinUI、MVVM 和依赖注入仅用于 Desktop，图片与图标位于 Src/Desktop/Assets。SteamLaunchPage 只在主程序中编译。Infrastructure/Steam 分离安装识别、元数据、键值解析和文件事务。后台只调用配置检查，不执行编辑操作。LaunchSession 驱动 Scheduler，CalendarMerger 负责日历区间合并。MonitorEngine 管理采样，SteamSession 和 SteamLinkController 分别处理等待和自动联动。Infrastructure/Windows 管理系统操作，Monitoring 负责后台通信，Storage 负责持久化。Desktop 使用 CommunityToolkit.Mvvm，窗口创建时注册共享服务并在关闭时释放。Views 使用 XAML，ViewModels 管理状态与命令，窗口和弹窗交互留在视图。公共构建属性在 Directory.Build.props，安装向导在 Installer。

Windows x64 上使用 global.json 指定的 .NET SDK、Windows SDK 10.0.26100 和 Inno Setup 7.1。编译器放入 PATH 或 .build/Tools/Inno，也可传入 -InnoCompiler 指定路径。在仓库根目录执行 [Scripts/Build.ps1](Scripts/Build.ps1)，输出到 .build/<标签>/AstralStation-<标签>-Setup.exe。

主程序与同目录的独立后台各自打为单文件。主程序启动时由 .NET 解压 WinUI 资源，定位安装目录使用实际进程路径。Steam 启动选项需重新复制。Inno Setup 另行生成卸载程序及数据文件。

升级成功后按 Installer/AlphaFiles.iss 清理已知旧文件，运行库内容不符、文件被占用或路径经过链接时保留。清单由 Alpha 两版共用的 win-x64 发布项目项生成。

首次安装默认 D:\AstralStation，D 盘不可用时选择系统 Program Files 下的 AstralStation，支持手动更改。升级和修复沿用原目录，注册表分别记录显示版本与四段数值。升级与修复用安装包内的临时程序请求后台退出，不运行待修复的旧主程序。修复时检查文件内容，只补齐缺失或变化的程序。卸载默认保留数据，静默卸载不删除数据。

交付后清理旧构建、缓存与临时产物，保留当前安装包和编译工具。递归删除前核实绝对路径位于本仓库 `.build` 或明确的临时目录，排除链接越界。
