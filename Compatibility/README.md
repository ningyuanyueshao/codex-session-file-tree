# 同一仓库维护 macOS 和 Windows

`Source/`、`Tests/`、`build.sh` 和 `package.sh` 用于 Mac。Windows 的 WPF 入口、平台接口和测试放在 `Windows/`。两端各自生成独立安装包，彼此不需要对方的工具链。不要将 Build 目录、真实会话或本机偏好加入提交。

## 哪些更新会自动带过去

`Windows/build.py` 从 `Info.plist` 读取版本，从 `Source/Browse.swift` 提取侧栏顺序、名称和文件类型映射，从 `Source/Index.swift` 提取区域、扩展名、按需载入目录和扫描阈值。构建时生成 `Build/Windows/Rules.g.cs`，无需提交生成文件。适配器按当前 Swift 声明格式读取。若新增分类或调整声明结构，请检查生成规则和测试覆盖。遇到无法识别的结构时，构建会报错。

数据库适配、交互和系统 API 分别实现。修改行为时，在同一合并请求中核对下表对应文件，并为两端增加相同的预期。运行时的数据和偏好分别留在各自机器上。

| 功能 | macOS，位于 Source | Windows，位于 Windows/Source |
| --- | --- | --- |
| 路径、SQLite、会话与归档 | Sessions.swift | Locations.cs、Database.cs、Sessions.cs、SessionHints.cs |
| 扫描、分类、搜索 | Index.swift、Browse.swift | Index.cs、Browse.cs |
| 定时任务筛选与导航 | Browse.swift、Sidebar.swift、Library.swift | Browse.cs、Window.cs、Navigation.cs |
| 磁盘占用、最大文件、后台刷新 | Storage.swift、Library.swift、Tree.swift、Inspector.swift | Storage.cs、Window.cs、Row.cs、Inspector.cs |
| 工具记录与关联 | Writes.swift、Library.swift | History.cs、Writes.cs、Actions.cs |
| 目录校验、清理与确认 | Cleanup.swift、CleanupReview.swift | Cleanup.cs、CleanupReview.cs、RecycleBin.cs |
| 归档、恢复、永久删除与可选清理 | ThreadActions.swift、CleanupReview.swift | ThreadActions.cs、ThreadReview.cs |
| 窗口、侧栏、树和详情 | Window.swift、Sidebar.swift、Tree.swift、Inspector.swift、Style.swift | Window.cs、Navigation.cs、Row.cs、Inspector.cs、Icons.cs 和 Windows/Main.xaml |
| 预览、定位和打开 | Preview.swift、Library.swift | Preview.cs、Actions.cs |

## 验证和打包

定时任务依据两端会话读取器已有的 automation 标记筛选。磁盘统计在 Mac 上读取文件的已分配块，在 Windows 上按文件句柄查询分配大小。两端用相同的模拟目录验证隐藏文件、未展开目录、硬链接去重、附件归属、空会话与前五名排序。文件系统的分配单位不同，测试对比文件大小和排序，分别检查占用结果。

Windows 的清理调用采用 [IFileOperation 的回收标志](https://learn.microsoft.com/zh-cn/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags)，并在 [PreDeleteItem](https://learn.microsoft.com/zh-cn/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-predeleteitem) 检查[传输标志](https://learn.microsoft.com/zh-cn/windows/win32/api/shobjidl_core/ne-shobjidl_core-_transfer_source_flags)。若没有回收标志，回调会中止操作。

两端都运行原始的 `Tests/fixture.py`，再按 `Compatibility/browse.json` 检查分类数量、搜索、空会话和自动任务。`Compatibility/multi_root.py` 为两端构造同名会话，检查跨目录加载、两种索引的改名先后顺序、重启、空会话、后台审核和无独立目录的旧会话。Windows 在测试目录以目录联接替代需要额外权限的符号链接。两端清理测试都使用临时目录代替系统回收站。

会话管理的回归测试只操作临时索引。Mac 测试通过回调模拟 Codex，Windows 测试使用独立进程模拟本地通信。两端都检查归档、恢复、选择性清理，以及 Codex 已回复成功但索引中仍有会话时停止清理的情况。

两端还会模拟同一会话更换工作目录，分别从已保存的目录标识和首次启动时的输出路径核对归属。检查旧文件能按新标题找到、磁盘统计覆盖新旧目录、管理会话不清理旧目录，以及项目占用或同一路径被重新创建时保持分开。Windows 另测桌面版命令行程序的多版本查找。

在 Mac 仓库根目录运行以下命令。

```sh
bash Compatibility/test-mac.sh
bash Tests/test.sh
bash package.sh
```

在 Windows 仓库根目录运行以下命令。

```powershell
python -X utf8 Windows/build.py --package
```

`.github/workflows/platforms.yml` 在推送、拉取请求和手动运行时分别执行上述检查。Mac 任务在 Intel 运行器上测试，打包时编译并验证 Apple 芯片与 Intel 两种架构。两个任务成功后可从同一次运行下载对应平台的 ZIP。

只有在原仓库推送 `v1.2.1` 标签且两个平台的检查都通过后，发布任务才会把同一次运行的两个 ZIP 和 SHA-256 校验值发布到 GitHub Releases。普通分支、拉取请求和手动测试都不会发布版本。
