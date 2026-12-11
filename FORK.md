# Fork 说明

本仓库 fork 自 [files-community/Files](https://github.com/files-community/Files)，自行编译、签名后安装使用（包名 `FilesDev`）。安装、从官方版迁移、构建打包的步骤见 [INSTALL.md](INSTALL.md)。

## 上游基线

- 基于官方版本：**v4.4**（及其后至下述提交的上游 main）
- 最近一次同步到的上游提交：`81b4f5907`（2026-12-10）

每次从上游同步后，更新以上两项。

## 版本号

本 fork 独立维护 `src/Files.App/Package.appxmanifest` 中的 `Version`，不跟随上游：

- 当前版本：**4.4.0.5**（4.3.1.3、4.3.3.2 为未提交的诊断构建，4.3.3.4、4.3.3.5 为未提交的中间测试构建，已跳过）
- 每次打包安装前都要递增版本号，必须大于已安装的版本，否则无法覆盖升级。
- 同步上游后，综合本 fork 的版本号和上游版本号决定新的版本号：大改动升大版本，小改动只升小版本。`Version` 这一行冲突时，按这个原则定新值，不要直接取任意一方的版本号。

## 相对上游的改动

| 版本 | 改动 |
|---|---|
| 4.3.1.1 | 修复拖动窗口时卡顿、帧率低的问题：标题栏拖动区域只在窗口尺寸或显示模式变化时刷新 |
| 4.3.1.2 | 修复「设为默认文件管理器」在包内文件被 Application Protected 加密时复制 Launcher 失败、Win+E 报「找不到应用程序」；「使用 Files 作为打开文件对话框」因缺少组件而置灰并提示 |
| 4.3.1.4 | 修复启动后固定项图标大多不显示：并发向 Shell 请求图标时多数静默返回空，改为逐个获取，返回空时记录警告日志 |
| 4.3.1.5 | 主页小组件加载加诊断日志：记录每次重载的判定、刷新后的小组件列表，以及原本被吞掉的插入/重载异常（排查主页偶发只显示驱动器） |
| 4.3.2.1 | 同步上游 v4.3.2（至 `3836c9cd2`，2026-11-06），保留以上全部修复 |
| 4.3.2.2 | 修复详细信息布局「自适应列宽」算宽：原先用「每字平均宽度 × 最长字数」估算，中英混排时名称列多出约 40% 空白（上游原有问题）；改为从全部项中挑出最长的 10 个文本逐个实测，取最大实际宽度；大小列原先误按同步状态列处理、实际未按内容适配，一并修正 |
| 4.3.2.3 | 新增按住 Shift 滚动鼠标滚轮横向滚动（WinUI 的 ScrollViewer 不支持，上游以此为由关闭 files-community/Files#10006）：详细信息布局横向滚动文件列表（列标题随之滚动），列布局横向滚动整排列；内容无需横向滚动时保持原有行为，触控板横向滑动和 Ctrl+滚轮缩放不受影响；步长按系统「一次滚动的行数」设置 |
| 4.3.3.1 | 同步上游至 `f6f35e798`（2026-11-11），含 v4.3.3（Win11 新式右键菜单项 #19092）、详细信息布局列拖动重排（#19122，列改按 `columnId` 区分）、Launcher 改用 PackageReference（#19076）、修复 Win10 上 WinRT 结构体封送崩溃（#19132）等；自适应列宽实测（4.3.2.2）和 Shift+滚轮横向滚动（4.3.2.3）在新列结构上重新移植，行为不变；以上其余修复全部保留 |
| 4.3.3.3 | 修复详细信息布局中指针位于文件行下方空白区时 Shift+滚轮不横向滚动（4.3.2.3 起就有的缺口）：空白区命中的是列表 ScrollViewer 模板里的背景，事件不经过内容层，且被 ScrollViewer 先标记 Handled；改为同时在 ScrollViewer 上以 handledEventsToo 接收，仅当事件不来自内容层、且列表无法纵向滚动时接管 |
| 4.3.3.6 | 修复默认布局为「自适应」时，部分目录打开后文件列表一闪即变空白（状态栏仍显示项目数）：导航时按目录前 200 项预测布局（上游 #18888 引入），枚举完成后按全部项重新判定；两者结果不同时，布局切换处理会再次调用预测把判定结果覆盖回去，页面不跳转、`IsLayoutModeChanging` 停在 true，列表被隐藏。改为布局切换时不再预测，仅导航时预测。同时预测改为统计全部项（按与列表相同的隐藏项、系统文件、点开头文件显示规则过滤，只统计文件），与最终判定一致，避免打开时先显示大图标再跳到详细信息；超过 5000 项的目录自适应时固定用详细信息（预测与枚举完成后的判定都如此），不必统计完、加载后也不跳 |
| 4.3.4.1 | 同步上游至 `d06004dac`（2026-11-26），含 v4.3.4：Windows 属性列与按任意列排序/分组（#19131）、按位置保存排序/分组/列（#19146）、选择列/排序/分组的窗口（#19154）、列布局列宽按项目名称适配（#19159）、详细信息布局首列缩进统一（#19169）、删除含占用文件的文件夹时卡死（#19186）等；自适应列宽实测（4.3.2.2）扩展到新的 Windows 属性列：与单元格同样取 `ColumnValueHelper.GetText` 的显示文本测量，评分列按实际显示的星形字形测量；以上其余修复全部保留 |
| 4.3.4.2 | 补齐 zh-Hans 中仍为英文原文的界面字符串，共 62 条（上游 Crowdin 尚未翻译，`zh-Hans/Resources.resw` 里填的是英文源文本）：选择列/排序/分组窗口 13 条、排序/分组菜单 8 条、按日期单位分组的「日/月/年」18 条、属性列与属性分组 5 条、文件夹别名 17 条、设置 1 条；只改这些条目的 `<value>`，条目位置不变。**以后同步上游时，zh-Hans 以上游为准**（见下方「同步上游注意事项」） |
| 4.3.5.1 | 同步上游至 `a1d6218f3`（2026-12-02），含 v4.3.5：方向键从上一个文件夹的焦点位置继续的问题（详细信息 #19229，网格/列表/卡片 #19233）、修改扩展名后重命名的文件仍保留旧类型和大小（#19181）、地址栏长路径被截断（#19189）、搜索结果中 Ctrl+滚轮崩溃（#19184）、所有者和权限修改失败未提示（#18883）、标签小组件仍显示已删除标签（#19185）、重装打包的构建跳过 Sentry 等多项崩溃与问题修复；仅 `Package.appxmanifest` 的 `Version` 冲突，其余自动合并，以上全部修复保留且相对上游的差异与同步前逐行一致 |
| 4.3.5.2 | **诊断构建**（排查「返回上一级偶尔一次退两级」，暂无稳定复现步骤）：在全部后退/前进/向上入口加导航诊断日志，统一以 `[NavDiag]` 开头写入 `debug_unprivileged.log`，只记录、不改变行为——鼠标侧键 PointerPressed、热键（含 XButton1/XButton2 键事件与 `keyReleased` 状态）、工具栏命令、双击空白向上、触控板横向滑动手势、历史记录下拉；`Back_Click`/`Forward_Click`/`Up_Click` 附应用内调用链；内容 Frame 每次 Navigating/Navigated 前后的回退栈（最后 5 条）、前进栈、当前页和工作目录；自适应布局切换里 Navigate 的返回值、`RemoveLastPageFromBackStack` 删掉的条目和 `ResetNavigationStackLayoutMode` 改写的条目。日志路径改用正斜杠输出，以免被日志脱敏成 `%Private%`。诊断代码集中在 `Utils/Diagnostics/NavDiag.cs`，排查结束后删除该文件和全部 `NavDiag` 调用即可移除 |
| 4.4.0.1 | 同步上游至 `d158ff8ea`（2026-12-03），含 v4.4：离开仍在加载的文件夹后该文件夹仍保持打开、其变更显示到下一个文件夹（#19230）、被其他进程关闭时窗口不关闭（#19214）、已关闭的标签页完成导航或加载时崩溃（#19212）、占用文件的进程退出时崩溃（#19209）、列布局标签页加载中激活 Files 时异常（#19211）、翻译更新；补齐 zh-Hans 中上游新增、仍为英文原文的 5 条权限相关字符串（来自 #18883）：`SecurityRequireChangePermissions`、`SecurityFailedToChangeOwner`、`SecurityChangingOwner`、`SecurityFailedToAddAccessControlEntry`、`SecurityFailedToRemoveAccessControlEntry`，只改 `<value>`，条目位置不变；仅 `Package.appxmanifest` 的 `Version` 冲突，其余自动合并，以上全部修复（含 4.3.5.2 的 `[NavDiag]` 诊断日志）保留且相对上游的差异与同步前逐行一致 |
| 4.4.0.2 | 同步上游至 `81b4f5907`（2026-12-10，上游版本号仍为 4.4.0.0，共 72 个提交）：中文名称排序与资源管理器一致（#19268）、计算当前文件夹中所有文件夹大小的命令（#19319）、地址栏显示 Shell 文件夹友好名称（#19195）、支持 FTP 地址中的用户名和密码（#19308）、改排序方式时保留选择（#19220、#19305）、文件夹加载过程中新增的项目不显示（#19258）、详细信息布局 End 键不滚到最后一项（#19262）、重命名多项修复（#19254、#19217、#19322、列布局 #19219）、双击空白在错误窗格中向上（#19264）、标签（#19266、#19310、#19331、#19277）、列布局（横向滚轮让列纵向滚动 #19259、列滚动后双击父列文件不打开 #19235、切换标签页丢失选择 #19221、信息窗格 #19330）、压缩包（#19317、#19323、#19304、#19177、#19329）、预览模糊（#19256、#19314）等多项修复，14 个崩溃修复（#19282、#19346、#19279 等）及 9 处多余异常/警告日志清理。冲突 4 处，均与本 fork 的诊断日志相邻：`HomeViewModel` 取上游 `WidgetItems.ToList()` 并保留 4.3.1.5 的刷新日志；详细信息/网格布局双击空白改为上游的 `ParentShellPageInstance?.Up_Click()`，`[NavDiag]` 打点保留，文本由「NavigateUp」改为「Up_Click」；`MainPage` 热键按 #19311 只有 OpenItem 排队、其余直接 await，`NavDiag.HotKeyDispatch` 增加 `queued` 参数，日志区分「排队执行」「直接执行」。补齐 zh-Hans 中上游新增的 2 条：`CalculateFolderSize`（计算文件夹大小）、`CalculateFolderSizeDescription`（计算当前文件夹中所有文件夹的大小），按 en-US 位置插入。除上述诊断打点调整与补译外，相对上游的差异与同步前逐行一致 |
| 4.4.0.3 | 新增 Win+E 全局键盘钩子（参照 Arke 的做法）：Windows 11 26300 起 explorer 在进程内直接处理 Win+E，不再读 `{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow`，设为默认文件管理器后 Win+E 仍打开资源管理器。**机制**：`Files.App.Server` 进程里一个专用线程安装 `WH_KEYBOARD_LL` 钩子，只在按住左或右 Win、且没有同时按 Ctrl/Alt/Shift 时吞掉 E 的按下和抬起（按住不放的自动重复一并吞掉，只开一次窗口），其他按键一律放行、不记录；吞掉 E 后立即注入一次带标记的占位键 `0xE8`，让系统把这次按键当成组合键，松开 Win 时不弹开始菜单；回调只做判断，打开窗口投递到 Server 调度线程，用 `files-dev:` 协议激活 Files（与 Launcher 无参调用、托盘图标单击同一路径，效果同原来注册表方式的 Win+E）。钩子装在 Server，是因为 Files.App 一个窗口一个进程、关窗即退出，Server 是包内单实例进程、负责后台运行；管理员权限的 Server 不装钩子，另用命名互斥体 `Local\Files.App.Server.WinEHook` 保证同一登录会话只有一个进程持有钩子，进程退出时卸下钩子、释放互斥体。**启用条件**：已设为默认文件管理器（与设置页共用 `DefaultFileManagerHelpers.IsSetAsDefaultFileManager`；监视 HKCU、HKLM 的 `Software\Classes\Folder\shell\open\command`，在设置里切换后即时装上或卸下钩子，不用重启），且 Files 正在运行（有窗口开着，或开启「关闭窗口后在后台继续运行」后 Server 仍常驻）。**已知限制**：前台是管理员权限的窗口时，UIPI 让钩子收不到按键，Win+E 照常打开资源管理器；Files 没有运行时拦截不到。日志统一以 `[WinEHook]` 开头写入 `debug_server_unprivileged.log`（安装、卸载、拦截一次 Win+E、打开窗口的结果、失败时的错误码） |
| 4.4.0.4 | 修复 4.4.0.3 在设置里取消「设为默认文件管理器」后钩子没有卸下、Win+E 仍打开 Files：原因是打包的 Server 进程里 `RegNotifyChangeKeyValue` 收不到设置页经 regedit 写入的改动，钩子线程从未重新判定（4.4.0.4 实测：切换两次，日志里只有「设置页通知」触发的判定，注册表监视一次都没触发）。改为设置页写完注册表后置位命名事件 `Local\Files.App.Server.WinEHook.DefaultFileManagerChanged`（名称在 `DefaultFileManagerHelpers.ChangedEventName`），钩子线程等到后立即重新判定、装上或卸下钩子；注册表监视保留，用来覆盖手动导入 .reg 等不经过设置页的改动。每次判定都写一行日志，带触发来源（钩子线程启动、设置页通知、注册表变化、取得互斥体）和结果，结果没变也记；设置页一侧在 `debug_unprivileged.log` 记「已通知 Server 重新判定」或「未找到 Server 的 Win+E 钩子线程，跳过通知」 |
| 4.4.0.5 | 删除 Win+E 钩子线程里不起作用的注册表监视（HKCU、HKLM 的 `Software\Classes\Folder\shell\open\command`）：4.4.0.4 实测切换两次都只有「设置页通知」触发判定，注册表监视一次也没触发。现在只靠设置页的命名事件触发判定；不经过设置页的改动（如手动导入 .reg）要等 Server 进程退出后重新启动才生效。判定日志的来源只剩钩子线程启动、设置页通知、取得互斥体 |

## 同步上游注意事项

- **翻译文件一律以上游为准**：`src/Files.App/Strings/*/Resources.resw` 由上游 Crowdin 维护（定期以「Updated translations」提交覆盖）。同步时 zh-Hans 或其他语言的 resw 冲突，直接取上游版本；上游已为某条目提供官方译文时，同样以上游为准，本 fork 在 4.3.4.2 补的译文被覆盖也没关系。取上游后若仍有条目是英文原文，再按需自行补译并在改动表记一行。
- **Win+E 钩子由本 fork 维护**（4.4.0.3）：`src/Files.App.Server/WinEHook.cs`、`src/Files.Storage/Windows/Helpers/DefaultFileManagerHelpers.cs` 是本 fork 新增的文件；上游文件中只改了 `src/Files.App.Server/ServerHost.cs`（`Initialize`、`ShutdownAsync` 各加一行启停钩子）、`AdvancedViewModel.DetectIsSetAsDefaultFileManager`（改为调用共用判定）、`AdvancedViewModel.SetAsDefaultExplorerAsync`（写完注册表后调用新增的 `NotifyWinEHook` 通知 Server，4.4.0.4）和 `src/Files.Storage/NativeMethods.txt`（末尾追加一段 API）。同步时这些位置冲突，以保留本 fork 的改动为准；上游若自己实现了 Win+E 接管，再评估是否删掉本 fork 的实现。
- **合并后核对本 fork 改动是否完整**：在改版本号和 FORK.md 之前，`git diff <上次基线> <合并前 main>` 与 `git diff upstream/main`（合并结果相对上游）的增删行应完全一致；不一致说明有本 fork 改动被上游改动吞掉或改写，需逐处确认。
