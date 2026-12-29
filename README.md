# 会话文件树 · Codex Session File Tree

在 Mac 和 Windows 上按 Codex 会话标题查找脚本、图片和交付文件。记得是哪次聊天、却忘了文件名时，展开会话就能看到原来的目录结构。

![会话文件树的示例界面，按标题展开 outputs 和 work](docs/preview.png)

*截图使用虚构的会话和文件。此工具为独立开发，适用于保存在本机的 Codex 非项目会话。*

## 下载与使用

**版本提示**　定时任务、磁盘占用和直接管理会话是本分支的新功能。原始 v1.1 发布包不包含这些功能。试用时请在 [双平台构建记录](https://github.com/ningyuanyueshao/codex-session-file-tree/actions/workflows/platforms.yml) 中核对分支和提交，登录后从对应运行的 Artifacts 区下载 `session-tree-macOS` 或 `session-tree-Windows`，也可按下文从源码构建。

### Windows

解压 Windows 版 ZIP 后双击 **会话文件树.exe**。使用 **Ctrl+F** 搜索，**空格** 预览，**Ctrl+Enter** 在资源管理器中定位。多个盘符的会话目录会自动合并，右上角设置可指定补充目录。

本仓库的 v1.1 原始发布包仅含 macOS 版。Windows 版可在仓库根目录运行 `python -X utf8 Windows/build.py --package` 构建，也可从成功的双平台 Actions 运行中下载对应产物。详见 [Windows 使用和构建说明](Windows/README.md)。

![Windows 版会话文件树，使用虚构数据](docs/preview-windows.png)

### macOS

1. 从 [GitHub Releases](https://github.com/ningyuanyueshao/codex-session-file-tree/releases/tag/v1.1) 下载 [macOS 通用版 ZIP](https://github.com/ningyuanyueshao/codex-session-file-tree/releases/download/v1.1/Codex-Session-Tree-v1.1-macOS-universal.zip)，解压后得到 **会话文件树.app**。
2. 将应用拖到“应用程序”文件夹。如果系统询问“文稿”访问权限，允许后即可读取会话目录。
3. 按 **⌘F** 搜索会话标题、日期、文件名或路径片段。选中结果后，按 **空格** 预览，按 **⌘↩** 在 Finder 中显示，按 **⌘⇧C** 复制完整路径。

Mac 版需要 **macOS 14 或更高版本**。发布包包含 Apple 芯片和 Intel 两种架构，在 Apple 芯片 Mac 上做过本机测试。Intel 架构的回归测试通过 Rosetta 运行，未在 Intel 硬件上实测。Mac 版使用 SwiftUI、AppKit 和 Quick Look，Windows 版在独立目录中使用 WPF。

**签名说明**　发布包使用本地临时签名，未通过 Apple 开发者 ID 签名和公证。从互联网下载后，macOS 可能阻止打开。可以先审阅源码，再按照下方的步骤自行构建。详见 [Apple 关于在 Mac 上安全打开应用的说明](https://support.apple.com/zh-cn/102445)。

## 能找到哪些文件

- **会话目录**　按标题展开 `work` 和 `outputs`，也可以从“最近修改”“交付文件”或文件类型找回原件。
- **定时任务**　单独浏览和搜索由 Codex 定时任务产生的会话。关闭设置中的“其他分类也显示定时任务”后，可将普通会话和定时任务分开查看。
- **磁盘占用**　会话行显示专属文件的磁盘占用。选中会话后可查看最大的五个文件，点击文件名即可在 Finder 或资源管理器中定位。
- **生成图片和可视化文件**　使用本机 Codex 记录中的会话 ID 匹配单独存放的目录。
- **外部文件**　从部分成功的写入命令和文件变更记录中推断输出位置。可以关闭识别、手动关联或解除关联。动态路径可能无法自动识别。
- **管理会话**　右键会话标题可归档或恢复。选择永久删除时默认保留文件，也可一起清理勾选的专属目录。**永久删除会连同派生的子会话一起删除，无法撤销。**
- **已删除会话**　根据已有的会话和路径记录判断。可以逐项核对专属目录，确认后移入废纸篓或回收站。归档会话和外部关联文件不会被单独清理。

详细的收录范围、快捷键、权限和清理方式见 [Mac 使用说明](使用说明.md) 和 [Windows 使用说明](Windows/README.md)。

## 数据与清理范围

两端在本机合并默认目录和索引中已核实的其他会话目录，按会话 ID 匹配改名记录与原文件。已匹配但暂时没有文件的会话也会显示。不会将会话或文件上传到服务器，也不会执行历史命令。标题、会话 ID、路径、收藏和显示偏好等信息保存在本机。

浏览时只读本地索引。归档、恢复和永久删除需要本机安装支持相应操作的 Codex 命令行程序。确认后，应用通过 [Codex App Server](https://learn.chatgpt.com/docs/app-server#delete-a-thread) 请求操作，不直接修改 Codex 数据库。删除并清理时，只有在 Codex 返回成功、本机索引确认删除、目录归属仍匹配后，才会将所选目录移入废纸篓或回收站。

在其他地方删除的会话，删除状态由本地索引推断。清理前请核对完整路径。选择整个会话目录后，隐藏文件、依赖和未展开的内容也会一起移动。

## 双平台维护

Windows 构建会读取现有 Swift 中的分类、扩展名、延迟加载和扫描限制，以及 `Info.plist` 中的版本号。两端使用原有测试样例和[同一组浏览预期](Compatibility/browse.json)。修改索引、搜索或交互逻辑时，请同步检查两端实现。验证命令和对应文件见 [兼容性说明](Compatibility/README.md)。

## Mac 本地编译

安装包含 Swift 的 Xcode 或 Xcode 命令行工具后，进入仓库根目录。以下命令为当前 Mac 的架构构建应用，产物保存在 `Build/`。开发环境为 macOS 15.8.2 和 Swift 6.1.2，使用 Swift 5 语言模式。

```sh
bash build.sh
open "Build/会话文件树.app"
```

构建适合 GitHub Releases 的双架构 ZIP 需要 Python 3。产物位于 `Build/release/`。脚本会解压并验证两种架构的签名，最后输出 ZIP 的 SHA-256 校验值。

```sh
bash package.sh
```

## Mac 回归测试

```sh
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

Codex 的本机目录和表结构可能随版本变化。本工具不修改这些数据库。
