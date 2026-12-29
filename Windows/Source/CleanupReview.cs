using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SessionTree
{
    sealed partial class Browser
    {
        internal DockPanel ReviewPanel(Entry e, IList<Target> plan, Action cancel, Action<List<Target>> confirm)
        {
            var panel = new DockPanel { Margin = new Thickness(24), LastChildFill = true };
            var heading = new StackPanel();
            heading.Children.Add(Text("清理会话文件", 20, "Ink", true));
            var name = Text(e.Session.Name, 14, "Muted");
            name.Margin = new Thickness(0,6,0,14);
            heading.Children.Add(name);
            heading.Children.Add(Paragraph("请核对勾选的专属目录。选择会话目录会同时移走 work、outputs、隐藏文件及未展开的内容。外部关联文件保留在原处。", 13, "Ink"));
            DockPanel.SetDock(heading, Dock.Top);
            panel.Children.Add(heading);
            var choices = new List<KeyValuePair<CheckBox, Target>>();
            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var back = Btn("取消", cancel, null, "Soft");
            back.Width = 80;
            back.Height = 32;
            var move = Btn(Text("移到回收站", 13, "White", true), () =>
                confirm(choices.Where(p => p.Key.IsChecked == true).Select(p => p.Value).ToList()), null, "Red");
            move.Margin = new Thickness(10,0,0,0);
            move.Width = 115;
            move.Height = 32;
            footer.Children.Add(back);
            footer.Children.Add(move);
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            var list = new StackPanel();
            foreach (var item in plan)
            {
                var label = new StackPanel();
                label.Children.Add(Text(item.Label, 13, "Ink", true));
                var path = Paragraph(item.Path, 12);
                path.FontFamily = new System.Windows.Media.FontFamily("Consolas, Microsoft YaHei UI");
                path.Margin = new Thickness(0,4,0,0);
                label.Children.Add(path);
                var check = new CheckBox { IsChecked = true, Content = label, VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(7,0,5,0) };
                choices.Add(new KeyValuePair<CheckBox, Target>(check, item));
                check.Click += delegate { move.IsEnabled = choices.Any(p => p.Key.IsChecked == true); };
                list.Children.Add(new Border { Background = Palette.Get("Page"), CornerRadius = new CornerRadius(8),
                    Child = Pair(check, Tool("tree", "Accent", "在资源管理器中显示", () => LocatePath(item.Path))),
                    Padding = new Thickness(12), Margin = new Thickness(0,0,0,8) });
            }
            panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0,16,0,10) });
            return panel;
        }

        void Review(Entry e)
        {
            if (reviewing || loading) { Notify("请在刷新完成后重新核对。"); return; }
            if (!e.Root || !e.Session.Deleted || !index.Plans.ContainsKey(e.Id)) return;
            reviewing = true;
            bool confirmed = false;
            try
            {
                Window dialog = null;
                List<Target> chosen = null;
                var panel = ReviewPanel(e, index.Plans[e.Id], () => dialog.Close(), selected => {
                    chosen = selected;
                    dialog.DialogResult = true;
                });
                dialog = Dialog("核对待清理目录", panel, 625, 575);
                if (dialog.ShowDialog() != true || chosen == null || chosen.Count == 0) return;
                confirmed = true;
                var handle = new WindowInteropHelper(window).Handle;
                Try(() => {
                    Cleanup.Execute(index.Locations.Snapshot(), e.Session, chosen, path => RecycleBin.Move(path, handle));
                    Notify("已将 " + chosen.Count + " 个目录移到回收站");
                });
            }
            finally { reviewing = false; if (confirmed) Refresh(false, true); }
        }
    }
}
