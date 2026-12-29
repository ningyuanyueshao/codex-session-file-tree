# 会话文件树 · Codex Session File Tree

按 Codex 非项目会话的标题找回脚本、图片和交付文件。展开一次对话，就能看到它的 `work`、`outputs` 和关联文件，直接预览或定位磁盘原件。

## 下载 v1.2.1

| 系统 | 应用下载 | 运行要求 |
| --- | --- | --- |
| macOS | [下载 Mac 通用版 ZIP](https://github.com/ningyuanyueshao/codex-session-file-tree/releases/download/v1.2.1/Codex-Session-Tree-v1.2.1-macOS-universal.zip) | macOS 14 或更高版本，支持 Apple 芯片和 Intel |
| Windows | [下载 Windows 版 ZIP](https://github.com/ningyuanyueshao/codex-session-file-tree/releases/download/v1.2.1/Codex-Session-Tree-v1.2.1-Windows.zip) | 64 位 Windows 10 / 11，.NET Framework 4.8 或更高版本 |

[发布说明与 SHA-256 校验值](https://github.com/ningyuanyueshao/codex-session-file-tree/releases/tag/v1.2.1) · [Mac 使用说明](使用说明.md) · [Windows 使用说明](Windows/README.md) · [下载 v1.2.1 源码](https://github.com/ningyuanyueshao/codex-session-file-tree/archive/refs/tags/v1.2.1.zip)

- **Mac**　解压后将「会话文件树.app」拖到“应用程序”并打开。若系统询问“文稿”访问权限，允许后即可浏览对应目录。
- **Windows**　解压 ZIP，双击「会话文件树.exe」。无需安装 Python 或开发工具。

Mac 应用使用临时签名，未经 Apple 公证。Windows 应用未签名。系统可能提示无法验证开发者。请核对下载来源和校验值，或从源码构建。另见 [Apple 的应用安全说明](https://support.apple.com/zh-cn/102445)。

## v1.2.1 更新

- **找回同一会话的旧文件**　如果 Codex 在后续对话中更换了工作目录，展开会话下的“其他工作目录”即可查看已核实归属的旧文件。新旧目录一起参与搜索和磁盘统计，原件保持原位。标题相同、ID 不同的会话仍然分开显示。
- **保护旧目录**　删除会话时，即使勾选“同时清理会话文件”，也会保留“其他工作目录”中的文件。被项目占用或已被替换的目录不会自动并入会话。
- **修复 Windows 命令行程序查找**　支持识别 Codex 桌面版安装在版本子目录中的 `codex.exe`。多个版本并存时优先选择正在运行的版本。若之前手动指定的路径已失效，可在设置中选择“恢复自动查找 Codex”。

## 主要功能

- **跨目录查找**　合并本机索引中已核实的多个会话目录，按会话 ID 关联标题。同名会话可以分别展开，改名后仍能找到原件。
- **定时任务**　在左侧单独查看自动生成的会话。关闭“其他分类也显示定时任务”，就能将普通会话和定时任务分开浏览。
- **磁盘占用**　查看每个会话的占用和文件数。选中会话，右侧列出最大的五个文件，点击文件名即可定位。磁盘占用按分配空间估算，排名按文件大小计算。
- **会话管理**　右键会话标题可归档、恢复或永久删除。浏览文件无需启动 Codex。管理会话需要本机安装支持相应操作的 Codex 命令行程序，可在右上角设置中指定路径。

> [!WARNING]
> 默认操作是可恢复的归档。**永久删除会一并删除派生的子会话，无法撤销。** 本地文件默认保留。需要同时清理时，请主动勾选并核对每个目录。还原文件无法恢复对话。

## 快速上手

在左侧选择分类，搜索会话标题、日期或文件名。展开会话，单击文件查看详情。从“最近修改”或文件分类找到结果后，可用“在文件树中显示”返回原目录。

| 操作 | Mac | Windows |
| --- | --- | --- |
| 搜索 | ⌘ F | Ctrl + F |
| 放大预览或关闭预览 | 空格 / Esc | 空格 / Esc |
| 在 Finder 或资源管理器中定位 | ⌘ ↩ | Ctrl + Enter |
| 复制完整路径 | ⌘ ⇧ C | Ctrl + Shift + C |
| 刷新 | ⌘ R | Ctrl + R 或 F5 |

### macOS

![Mac 版按会话标题展示文件树](docs/preview.png)

### Windows

![Windows 版按会话标题展示文件树](docs/preview-windows.png)

*截图使用虚构的会话和文件。此工具为独立开发，适用于保存在本机的 Codex 非项目会话。*

## 能找到哪些文件

- **会话目录**　按标题展开 `work` 和 `outputs`，也可以从“最近修改”“交付文件”或文件类型找回原件。
- **生成图片和可视化文件**　使用本机 Codex 记录中的会话 ID 匹配单独存放的目录。
- **外部文件**　从部分成功的写入命令和文件变更记录中推断输出位置。可以关闭识别、手动关联或解除关联。动态路径可能无法自动识别。
- **已删除会话**　根据已有的会话和路径记录判断。可以逐项核对专属目录，确认后移入废纸篓或回收站。归档会话和外部关联文件不会被单独清理。

详细的收录范围、快捷键、权限和清理方式见 [Mac 使用说明](使用说明.md) 和 [Windows 使用说明](Windows/README.md)。

## 数据与清理范围

两端在本机合并默认目录和索引中已核实的其他会话目录，按会话 ID 匹配改名记录与原文件。已匹配但暂时没有文件的会话也会显示。不会将会话或文件上传到服务器，也不会执行历史命令。标题、会话 ID、路径、收藏和显示偏好等信息保存在本机。

浏览时只读本地索引。归档、恢复和永久删除需要本机安装支持相应操作的 Codex 命令行程序。确认后，应用通过 [Codex App Server](https://learn.chatgpt.com/docs/app-server#delete-a-thread) 请求操作，不直接修改 Codex 数据库。删除并清理时，只有在 Codex 返回成功、本机索引确认删除、目录归属仍匹配后，才会将所选目录移入废纸篓或回收站。

在其他地方删除的会话，删除状态由本地索引推断。清理前请核对完整路径。选择整个会话目录后，隐藏文件、依赖和未展开的内容也会一起移动。

## 从源码构建

Mac 版使用 SwiftUI、AppKit 和 Quick Look。Windows 版使用 C# 和 WPF。两个平台分别编译，各自生成独立的应用。

在 64 位 Windows 上安装 Python 3.11 后，在仓库根目录运行以下命令。测试通过后，压缩包位于 `Build\release`。

```powershell
python -X utf8 Windows/build.py --package
```

Windows 构建会读取现有 Swift 中的分类、扩展名、延迟加载和扫描限制，以及 `Info.plist` 中的版本号。两端使用原有测试样例和[同一组浏览预期](Compatibility/browse.json)。修改索引、搜索或交互逻辑时，请同步检查两端实现。验证命令和对应文件见 [兼容性说明](Compatibility/README.md)。

### Mac 本地编译

安装包含 Swift 的 Xcode 或 Xcode 命令行工具后，进入仓库根目录。以下命令为当前 Mac 的架构构建应用，产物保存在 `Build/`。开发环境为 macOS 15.8.2 和 Swift 6.1.2，使用 Swift 5 语言模式。

```sh
bash build.sh
open "Build/会话文件树.app"
```

构建适合 GitHub Releases 的双架构 ZIP 需要 Python 3。产物位于 `Build/release/`。脚本会解压并验证两种架构的签名，最后输出 ZIP 的 SHA-256 校验值。

```sh
bash package.sh
```

### Mac 回归测试

```sh
bash Compatibility/test-mac.sh
bash Tests/test.sh
```

测试需要 Python 3 和 Swift。测试在 Build/fixture 中创建模拟目录和 SQLite 库，不读取个人会话。可额外传入一个已存在的绝对目录，以短暂显示测试窗口并写入七张模拟界面截图。

```sh
mkdir -p Build/Previews
bash Tests/test.sh "$PWD/Build/Previews"
```

## 源码导航

- Sessions.swift 读取本地会话与归档状态，合并历史对应关系，过滤子代理与内部审核记录。
- ThreadActions.swift 通过本机 Codex 管理会话，操作前后核对会话与目录归属。
- Cleanup.swift 校验目标目录并调用 macOS 废纸篓接口，CleanupReview.swift 显示可勾选的确认窗口。
- Tests/Deletion.swift 在隔离的样例数据库内测试归档、删除、重新出现、目录替换、取消和部分失败等情况，使用测试目录代替系统废纸篓。
- Writes.swift 处理工具记录和常见外部写入目标。所有命令仅按字符串解析。
- Index.swift 扫描本机目录，合并生成图像、可视化与外部关联，分层加载大目录。
- Browse.swift 管理树形和分类视图，Library.swift 处理刷新、收藏、关联和系统操作。
- Window.swift、Tree.swift、Inspector.swift、Preview.swift、Style.swift 和 Sidebar.swift 实现界面。
- Icon.swift 生成应用图标，Info.plist 提供系统权限说明。

Codex 的本机目录和表结构可能随版本变化。应用只读查询这些数据库，会话管理操作由 Codex 执行。
