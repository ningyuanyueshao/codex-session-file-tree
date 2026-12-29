using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SessionTree
{
    sealed partial class Browser
    {
        static TextBlock Text(string text, double size = 12, string color = "Ink", bool bold = false)
        {
            return new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
                Foreground = Palette.Get(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis };
        }
        static TextBlock Paragraph(string text, double size = 12, string color = "Muted", bool bold = false)
        {
            var label = Text(text, size, color, bold);
            label.TextWrapping = TextWrapping.Wrap;
            label.LineHeight = size * 1.55;
            return label;
        }
        static DockPanel Pair(UIElement left, UIElement right)
        {
            var line = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
            line.Children.Add(left);
            return line;
        }
        static DockPanel WithIcon(string icon, string color, string title, double size = 12.5)
        {
            var panel = new DockPanel();
            var image = Icons.View(icon, color, size + 3);
            image.Margin = new Thickness(0,0,7,0);
            panel.Children.Add(image);
            panel.Children.Add(Text(title, size, color));
            return panel;
        }
        Button Btn(object content, Action click, string help = null, string background = null)
        {
            var b = new Button { Content = content, Style = (Style)Root.Resources[typeof(Button)], ToolTip = help };
            if (background != null) b.Background = Palette.Get(background);
            if (help != null) System.Windows.Automation.AutomationProperties.SetName(b, help);
            b.Click += delegate { click(); };
            return b;
        }
        Button Tool(string icon, string color, string help, Action action)
        {
            var button = Btn(Icons.View(icon, color, 17), action, help);
            button.Width = button.Height = 28;
            return button;
        }
        void Add(FrameworkElement element, double top = 15)
        {
            element.Margin = new Thickness(0,top,0,0);
            info.Children.Add(element);
        }
        void Divider() { Add(new Border { Height = 1, Background = Palette.Get("Divider") }); }

        void Inspect(bool same = false)
        {
            info.Children.Clear();
            if (!same) At<ScrollViewer>("InspectorScroll").ScrollToTop();
            if (prefs.HideDetails) return;
            var e = Item;
            if (e == null)
            {
                var hint = Text("选择会话或文件查看详情", 12, "Muted");
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                Add(hint, 120);
                return;
            }
            var s = e.Session;
            bool star = prefs.Stars.Contains(e.Id, Paths.Compare);
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
            toolbar.Children.Add(Tool(star ? "star" : "starred", star ? "Orange" : "Muted", star ? "取消收藏" : "加入收藏", () => Favorite(e)));
            Button more = null;
            more = Tool("more", "Ink", "更多操作", () => Actions(e, more, false));
            toolbar.Children.Add(more);
            Add(Pair(Text(e.Root ? "会话详情" : e.Folder ? "文件夹详情" : "文件详情", 12, "Muted", true), toolbar), 0);
            if (e.Root && s.LinkOnly) Add(Paragraph("此会话没有独立工作目录，仅显示按会话 ID 关联的文件。"));
            else if (e.Missing && !s.Deleted) Add(Text("原路径已失效或暂时无法访问", 12, "Orange"));
            if (!e.Folder && !e.Missing) Add(PreviewBox(e, false));
            var heading = new DockPanel();
            if (e.Folder)
            {
                var badge = new Border { Background = e.Root ? Palette.Get("Badge") : Brushes.Transparent, Width = 35, Height = 35,
                    CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,2,10,0),
                    Child = new Image { Width = 22, Height = 22, Source = Icons.For(e) } };
                heading.Children.Add(badge);
            }
            var labels = new StackPanel();
            labels.Children.Add(Paragraph(e.Title, e.Root ? 17 : 15.5, "Ink", true));
            var caption = e.Root ? (s.Automation ? "定时任务" : "非项目会话") : e.Folder ? "文件夹" :
                e.Alias ? "目录联接或符号链接" : e.Linked && e.Missing ? "外部文件" : e.Ext.Length == 0 ? "文件" : e.Ext.ToUpperInvariant() + " 文件";
            var small = Text(caption + (e.Alias ? "" : (e.Root ? " · 已载入 " : " · ") + Row.Label(e)), 11.5, "Muted");
            small.Margin = new Thickness(0,2,0,0);
            labels.Children.Add(small);
            heading.Children.Add(labels);
            Add(heading);
            if (s.Deleted) DeletedNotice(e);
            if (e.Root && s.CanOpen)
            {
                var manage = Btn(Text(ManageTitle(s), 12.5, "Accent", true), () => Manage(e), "管理 Codex 会话");
                manage.HorizontalAlignment = HorizontalAlignment.Left;
                Add(manage, 10);
            }
            if (!e.Missing)
            {
                var locate = Btn(WithIcon("tree", "White", "在资源管理器中显示"), () => Locate(e), "选中原件（Ctrl+Enter）", "Primary");
                locate.Height = 32;
                if (OpenMode(e) == "locate") Add(locate);
                else
                {
                    var open = Btn(Text(OpenMode(e) == "text" ? "文本打开" : "打开", 12.5), () => Open(e), "打开原件", "Soft");
                    open.Margin = new Thickness(8,0,0,0);
                    open.Width = 72;
                    open.Height = 32;
                    Add(Pair(locate, open));
                }
            }
            if (e.Root) StoragePanel(e.Usage);
            if (e.Folder) Children(e);
            Divider();
            if (!e.Root)
            {
                Add(Text("来源会话", 11.5, "Muted", true));
                var source = Btn(WithIcon("session", "Accent", s.Name), () => Reveal(index.Items[s.Root], true), s.Name);
                source.HorizontalAlignment = HorizontalAlignment.Left;
                Add(source, 6);
            }
            else Add(Pair(Text("会话日期", 11.5, "Muted", true), Text(s.Day)));
            if (!e.Missing) Add(Pair(Text(e.Root ? "最近活动" : "最后修改", 11.5, "Muted", true), Text(e.Modified.ToString("yyyy-MM-dd HH:mm"))), 8);
            if (e.Linked) Add(Pair(Text("关联来源", 11.5, "Muted", true), Text(e.Origin)), 8);
            if (s.CanOpen)
            {
                var back = Btn(Text("回到 Codex 会话  ↗", 12.5, "Accent"), () => OpenSession(s), "在 Codex 中打开会话");
                back.HorizontalAlignment = HorizontalAlignment.Left;
                Add(back, 10);
            }
            bool threadLink = e.Root && s.LinkOnly;
            var copy = Btn(WithIcon("copy", "Accent", threadLink ? "复制链接" : "复制路径", 11.5),
                () => Copy(e.Path, threadLink ? "已复制会话链接" : "已复制完整路径"), "Ctrl+Shift+C");
            Add(Pair(Text(threadLink ? "会话链接" : "原始路径", 11.5, "Muted", true), copy));
            var path = Paragraph(e.Path, 12);
            path.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            path.ToolTip = e.Path;
            Add(path, 5);
            Divider();
            Button link = null;
            link = Btn(WithIcon("link", "Accent", "关联外部文件或文件夹…"), () => LinkPicker(e, link), "保留原件，仅保存路径（Ctrl+O）");
            link.HorizontalAlignment = HorizontalAlignment.Left;
            Add(link);
            if (e.Linked) Add(Btn(Text("取消关联，保留原件", 12, "Muted"), () => Unlink(e)), 10);
        }

        void StoragePanel(DiskUsage report)
        {
            var content = new StackPanel();
            var amount = Text(report == null ? "统计中…" : Row.Total(report), 15, "Ink", true);
            if (report != null) amount.ToolTip = report.Allocated.ToString("N0") + " 字节";
            content.Children.Add(Pair(Text("磁盘占用", 12.5, "Ink", true), amount));
            if (report != null)
            {
                var total = Text(report.Files.ToString("N0") + " 个文件 · 文件大小合计 " + Row.Bytes(report.Logical), 11.5, "Muted");
                total.Margin = new Thickness(0,6,0,2);
                content.Children.Add(total);
                if (report.Partial) content.Children.Add(Paragraph("部分内容无法读取，仅显示已统计的占用和文件。", 11.5, "Orange"));
                if (report.Largest.Count > 0)
                {
                    content.Children.Add(new Border { Height = 1, Background = Palette.Get("Divider"), Margin = new Thickness(0,7,0,8) });
                    content.Children.Add(Text("最大文件 · 前 " + report.Largest.Count + " 项", 11.5, "Muted", true));
                    int rank = 0;
                    foreach (var file in report.Largest)
                    {
                        var size = Text(Row.Bytes(file.Bytes), 11.5, "Muted");
                        size.Margin = new Thickness(5,0,0,0);
                        var label = new DockPanel();
                        var number = Text((++rank).ToString(), 11.5, "Accent", true);
                        number.Width = 18;
                        label.Children.Add(number);
                        label.Children.Add(Text(Path.GetFileName(file.Path), 12));
                        var button = Btn(Pair(label, size), () => {
                            if (File.Exists(file.Path)) LocatePath(file.Path);
                            else Missing();
                        }, "在资源管理器中定位 · " + file.Bytes.ToString("N0") + " 字节\n" + file.Path);
                        button.Height = 26;
                        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                        content.Children.Add(button);
                    }
                }
            }
            var scope = Paragraph("含隐藏文件和依赖，不含外部关联文件", 11);
            scope.Margin = new Thickness(0,6,0,0);
            content.Children.Add(scope);
            Add(new Border { CornerRadius = new CornerRadius(9), Background = Palette.Get("Soft"),
                Padding = new Thickness(11), Child = content });
        }

        void Children(Entry e)
        {
            var visible = e.Children.Where(c => c.Visible(prefs.ShowEmpty)).ToList();
            if (visible.Count != 0) Add(Text(e.Root ? "会话内容" : "目录内容", 11.5, "Muted", true));
            foreach (var child in visible.Take(5))
            {
                var panel = new DockPanel();
                var arrow = Icons.View("right", "Muted", 12);
                var count = Text(child.Missing ? "未找到" : child.Folder && !child.Lazy ? child.Count.ToString("N0") : "", 11.5, child.Missing ? "Orange" : "Muted");
                count.Margin = new Thickness(5,0,5,0);
                DockPanel.SetDock(arrow, Dock.Right);
                DockPanel.SetDock(count, Dock.Right);
                panel.Children.Add(arrow);
                panel.Children.Add(count);
                panel.Children.Add(new Image { Source = Icons.For(child), Width = 17, Height = 17, Margin = new Thickness(3,0,8,0) });
                panel.Children.Add(Text(child.Title, 12));
                var b = Btn(panel, () => Reveal(child, child.Folder), child.Path);
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Height = 25;
                Add(b, 5);
            }
            if (visible.Count > 5 || e.Lazy)
                Add(Btn(Text(e.Lazy ? "加载这个文件夹" : "在文件树中查看全部 " + visible.Count + " 项", 12, "Accent"), () => Reveal(e, true)), 7);
        }
        void DeletedNotice(Entry e)
        {
            var content = new StackPanel();
            content.Children.Add(WithIcon("deleted", "Orange", "会话已删除"));
            if (e.Root)
            {
                var hint = Paragraph(e.Missing ? "原工作目录已不在，其他位置仍有文件。" : "本机索引中已找不到此会话。清理前请展开查看。", 12, "Ink");
                hint.Margin = new Thickness(0,8,0,6);
                content.Children.Add(hint);
                if (index.Plans.ContainsKey(e.Id))
                {
                    var b = Btn(WithIcon("deleted", "Red", "清理会话文件…"), () => Review(e), "选择目录并确认移到回收站", "Hover");
                    b.Height = 30;
                    content.Children.Add(b);
                }
                else content.Children.Add(Paragraph("没有可安全清理的专属目录。外部文件、项目和当前应用所在目录均保留。"));
            }
            else content.Children.Add(Btn(Text("查看该会话的残留文件", 12, "Accent"), () => Reveal(index.Items[e.Session.Root], true)));
            Add(new Border { CornerRadius = new CornerRadius(8), Background = Palette.Get("Amber"), Child = content, Padding = new Thickness(11) });
        }
    }
}
