using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SessionTree
{
    sealed partial class Browser
    {
        void Try(Action action)
        {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "无法完成操作", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        void Copy(string value, string message = "已复制完整路径")
        {
            Try(() => { Clipboard.SetDataObject(value, true); Notify(message); });
        }
        static void Start(string program, string arguments)
        {
            using (Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })) { }
        }
        static void ShellOpen(string path)
        {
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" })) { }
        }
        void LocatePath(string path)
        {
            Try(() => Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                "/select,\"" + path + "\""));
        }
        void Locate(Entry e)
        {
            if (e.Root && e.Session.LinkOnly) { OpenSession(e.Session); return; }
            if (!File.Exists(e.Path) && !Directory.Exists(e.Path) && !e.Alias) { Missing(); return; }
            LocatePath(e.Path);
        }
        void Missing()
        {
            Notify("原文件可能已移动或删除。正在重新扫描。");
            Refresh(false, true);
        }
        static readonly HashSet<string> TextTypes = new HashSet<string>(
            "cmd ps1 psd1 psm1 vbs vbe wsf wsh hta js jse reg inf scpt sh command url webloc desktop xml xsl svg json jsonl yaml yml toml ini log md markdown tex".Split(' '));
        static readonly HashSet<string> Documents = new HashSet<string>(
            "txt pdf doc docx ppt pptx xls xlsx csv tsv odt epub rtf png jpg jpeg gif tif tiff webp bmp heic avif mp3 mp4 mov avi m4a wav flac ogg webm mkv aac".Split(' '));
        internal static string OpenMode(Entry e)
        {
            if (e.Alias || e.Unreadable) return "locate";
            if (e.Folder) return "open";
            if (e.Kind == "code" || TextTypes.Contains(e.Ext)) return "text";
            return Documents.Contains(e.Ext) ? "open" : "locate";
        }
        void Open(Entry e)
        {
            if (e.Missing || !(e.Folder ? Directory.Exists(e.Path) : File.Exists(e.Path))) { Missing(); return; }
            Try(() => {
                if (OpenMode(e) == "locate" || (File.GetAttributes(e.Path) & FileAttributes.ReparsePoint) != 0)
                    Locate(e);
                else if (OpenMode(e) == "text") Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + e.Path + "\"");
                else ShellOpen(e.Path);
            });
        }
        void OpenSession(Session s)
        {
            if (!s.CanOpen || !Paths.IsId(s.Id)) return;
            try { ShellOpen("codex://threads/" + s.Id); }
            catch (Exception) { Notify("未找到支持会话链接的应用。可复制会话标题，在 Codex 中搜索。"); }
        }

        string ActiveBase()
        {
            string root = Item == null ? null : Locations.BaseOf(Item.Session.Root);
            if (root != null && Directory.Exists(root)) return root;
            if (Directory.Exists(loc.Base) || index.Locations == null) return loc.Base;
            return index.Locations.Bases.FirstOrDefault(Directory.Exists) ?? loc.Base;
        }
        void OpenBase()
        {
            string root = ActiveBase();
            if (Directory.Exists(root)) Try(() => ShellOpen(root));
            else ChooseBase();
        }
        static string FolderPicker(string title, string initial)
        {
            using (var picker = new Forms.FolderBrowserDialog { Description = title, SelectedPath = initial, ShowNewFolderButton = false })
                return picker.ShowDialog() == Forms.DialogResult.OK ? Paths.Normalize(picker.SelectedPath) : null;
        }
        void ChooseBase()
        {
            string path = FolderPicker("选择包含日期子目录的本地 Codex 目录", loc.Base);
            if (path == null) return;
            if (path.Length <= 3 || !Paths.PlainDirectory(path)) { Notify("请选择本地文件夹。"); return; }
            ChangeBase(path);
        }
        void ChangeBase(string path)
        {
            prefs.SelectedRoot = path;
            loc = Locations.Current(path);
            loaded = false;
            pending = null;
            filter.Expanded.Clear();
            filter.Scope = "tree";
            Clear();
            Save();
            Refresh(true, true);
        }

        void Favorite(Entry e)
        {
            if (prefs.Stars.RemoveAll(id => Paths.Compare.Equals(id, e.Id)) > 0) Notify("已取消收藏");
            else { prefs.Stars.Add(e.Id); Notify("已加入收藏"); }
            Save();
            Rebuild();
        }

        void LinkPicker(Entry e, FrameworkElement target)
        {
            var menu = new ContextMenu();
            AddItem(menu, "选择文件…", () => Files(e));
            AddItem(menu, "选择文件夹…", () => Folder(e));
            Pop(menu, target, false);
        }
        void Files(Entry e)
        {
            var picker = new OpenFileDialog { Title = "关联到“" + e.Session.Name + "”", Multiselect = true, CheckFileExists = true };
            if (picker.ShowDialog(window) == true) Link(e, picker.FileNames);
        }
        void Folder(Entry e)
        {
            string folder = FolderPicker("关联文件夹，仅保存路径，保留原件", loc.Home);
            if (folder != null) Link(e, new[] { folder });
        }
        void Link(Entry e, IEnumerable<string> paths)
        {
            int count = 0;
            foreach (var raw in paths)
            {
                var path = Paths.Normalize(raw);
                if (path == null || path.Length <= 3 || Paths.Overlap(path, e.Session.Root)) continue;
                var key = e.Session.Root + Paths.Separator + path;
                if (!prefs.Links.Contains(key, Paths.Compare)) prefs.Links.Add(key);
                prefs.Ignored.RemoveAll(id => Paths.Compare.Equals(id, key));
                if (count++ == 0) pending = key;
            }
            if (count == 0) { Notify("请选择当前会话目录以外的本地文件或子目录。"); return; }
            Save();
            Refresh(false, true);
            Notify("已关联 " + count + " 项，原件留在原处");
        }
        void Unlink(Entry e)
        {
            if (!e.Linked) return;
            prefs.Links.RemoveAll(id => Paths.Compare.Equals(id, e.Id));
            if (!prefs.Ignored.Contains(e.Id, Paths.Compare)) prefs.Ignored.Add(e.Id);
            prefs.Stars.RemoveAll(id => Paths.Compare.Equals(id, e.Id));
            Save();
            Refresh(false, true);
            Notify("已取消关联，原文件未改动");
        }

        static MenuItem AddItem(ContextMenu menu, string title, Action action, string key = "")
        {
            var item = new MenuItem { Header = title, InputGestureText = key };
            item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }
        static void Pop(ContextMenu menu, FrameworkElement target, bool mouse)
        {
            menu.Placement = mouse ? PlacementMode.MousePoint : PlacementMode.Bottom;
            menu.PlacementTarget = target;
            menu.IsOpen = true;
        }
        void Setting(ContextMenu menu, string title, bool value, Action change, bool scan)
        {
            var item = AddItem(menu, title, () => { change(); Save(); if (scan) Refresh(false, true); else Rebuild(); });
            item.IsCheckable = true;
            item.IsChecked = value;
        }
        void Settings(FrameworkElement anchor)
        {
            var menu = new ContextMenu();
            Setting(menu, "显示空文件夹和未匹配的空目录", prefs.ShowEmpty, () => prefs.ShowEmpty = !prefs.ShowEmpty, false);
            Setting(menu, "其他分类也显示定时任务", !prefs.SkipAutomation, () => prefs.SkipAutomation = !prefs.SkipAutomation, false);
            Setting(menu, "显示隐藏文件", prefs.Hidden, () => prefs.Hidden = !prefs.Hidden, true);
            Setting(menu, "扫描全部依赖（较慢）", prefs.Deep, () => prefs.Deep = !prefs.Deep, true);
            menu.Items.Add(new Separator());
            Setting(menu, "识别外部写入", !prefs.NoExternal, () => prefs.NoExternal = !prefs.NoExternal, true);
            var e = Item;
            if (e != null)
            {
                AddItem(menu, "关联外部文件…", () => Files(e));
                AddItem(menu, "关联外部文件夹…", () => Folder(e));
            }
            if (prefs.Ignored.Count > 0) AddItem(menu, "恢复已忽略的自动关联", () => { prefs.Ignored.Clear(); Save(); Refresh(false, true); });
            menu.Items.Add(new Separator());
            AddItem(menu, "添加或更换补充目录…", ChooseBase).ToolTip = loc.Base;
            if (prefs.SelectedRoot != null) AddItem(menu, "恢复自动识别目录", () => ChangeBase(null));
            menu.Items.Add(new Separator());
            AddItem(menu, "选择 Codex 命令行程序…", ChooseCLI).ToolTip = CodexCLI.Executable(prefs.CodexExecutable);
            if (prefs.CodexExecutable != null)
                AddItem(menu, "恢复自动查找 Codex", () => { prefs.CodexExecutable = null; Save(); Notify("已恢复自动查找 Codex"); });
            Pop(menu, anchor, false);
        }
        void ChooseCLI()
        {
            var picker = new OpenFileDialog { Title = "选择你信任的 Codex 可执行文件", Filter = "Codex|codex.exe", CheckFileExists = true };
            if (picker.ShowDialog(window) != true) return;
            if (CodexCLI.Executable(picker.FileName) == null) { Notify("请选择本机的 codex.exe"); return; }
            prefs.CodexExecutable = picker.FileName;
            Save();
            Notify("已选择 Codex 命令行程序");
        }
        void Actions(Entry e, FrameworkElement anchor, bool mouse)
        {
            var menu = new ContextMenu();
            if (!e.Missing)
            {
                if (OpenMode(e) != "locate") AddItem(menu, OpenMode(e) == "text" ? "以文本打开" : "打开", () => Open(e));
                if (!e.Folder && !e.Alias) AddItem(menu, "快速查看", () => Preview(e), "空格");
                AddItem(menu, "在资源管理器中显示", () => Locate(e), "Ctrl+Enter");
            }
            AddItem(menu, e.Root && e.Session.LinkOnly ? "复制会话链接" : "复制完整路径", () => Copy(e.Path), "Ctrl+Shift+C");
            AddItem(menu, "复制名称", () => Copy(e.Name, "已复制名称"));
            menu.Items.Add(new Separator());
            AddItem(menu, prefs.Stars.Contains(e.Id, Paths.Compare) ? "取消收藏" : "加入收藏", () => Favorite(e), "Ctrl+D");
            AddItem(menu, "关联外部文件…", () => Files(e));
            AddItem(menu, "关联外部文件夹…", () => Folder(e));
            if (e.Linked) AddItem(menu, "取消关联（保留原件）", () => Unlink(e));
            AddItem(menu, "在文件树中显示", () => Reveal(e, true));
            menu.Items.Add(new Separator());
            if (e.Session.CanOpen) AddItem(menu, "回到 Codex 会话", () => OpenSession(e.Session));
            AddItem(menu, "复制会话标题", () => Copy(e.Session.Name, "已复制会话标题"));
            if (e.Root && e.Session.CanOpen) AddItem(menu, ManageTitle(e.Session), () => Manage(e));
            if (e.Root && index.Plans.ContainsKey(e.Id))
            {
                menu.Items.Add(new Separator());
                AddItem(menu, "清理会话文件…", () => Review(e)).Foreground = Palette.Get("Red");
            }
            Pop(menu, anchor, mouse);
        }

        void About()
        {
            MessageBox.Show(window, "从以下目录读取本地会话和索引\n" + String.Join("\n", (index.Locations ?? loc).Bases) + "\n" + loc.Codex +
                "\n\n收藏和关联仅保存路径。生成图片与可视化按会话 ID 匹配。外部写入根据已完成的工具记录推断，不执行历史命令。" +
                "\n\n依赖和大目录按需加载，搜索和数量只包含已加载的文件。已删除状态依赖本机索引和历史记录，清理前请仔细核对路径。" +
                "\n\nCtrl+F 搜索　 Ctrl+R 刷新　 空格预览\nCtrl+D 收藏　 Ctrl+I 详情　 Ctrl+O 关联\nCtrl+Shift+C 复制路径　 Ctrl+Enter 定位",
                "会话文件树 · 收录范围", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
