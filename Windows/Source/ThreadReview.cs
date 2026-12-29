using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SessionTree
{
    sealed partial class Browser
    {
        static string ManageTitle(Session s)
        {
            return s.State == "archived" ? "恢复或删除会话…" : "归档或删除会话…";
        }

        internal DockPanel ThreadPanel(Entry e, ThreadPlan plan, bool ready, Action cancel,
                                      Action<ThreadAction, List<Target>> confirm)
        {
            bool archived = plan.Thread.State == "archived";
            var report = e.Usage;
            var panel = new DockPanel { Margin = new Thickness(23), LastChildFill = true };
            var content = new StackPanel();
            var title = Text("管理会话", 20, "Ink", true);
            content.Children.Add(Pair(title, Text(report == null ? "统计中…" : Row.Total(report), 15, "Ink", true)));
            var subtitle = Paragraph(plan.Thread.Name + " · " + plan.Thread.Day, 13, "Ink", true);
            subtitle.Margin = new Thickness(0,8,0,4);
            content.Children.Add(subtitle);
            content.Children.Add(Paragraph(plan.Thread.Root, 11.5));
            content.Children.Add(new Border { Background = Palette.Get("Divider"), Height = 1, Margin = new Thickness(0,15,0,10) });
            var restore = new RadioButton { Content = Text(archived ? "恢复已归档的会话" : "归档会话（可恢复）", 14), IsChecked = true };
            var delete = new RadioButton { Content = Text("永久删除会话", 14) };
            foreach (var button in new[] { restore, delete })
            {
                button.Margin = new Thickness(0,6,0,7);
                button.VerticalContentAlignment = VerticalAlignment.Center;
                content.Children.Add(button);
            }
            var infoText = Paragraph(archived ? "仅恢复所选会话，已有文件保持原位。" : "Codex 也会尝试归档派生的子会话。保留所有文件，之后可在这里恢复此会话。", 12.5);
            content.Children.Add(infoText);
            var danger = new StackPanel();
            danger.Children.Add(Paragraph("将永久删除此会话和它派生的所有子会话，无法恢复。", 12.5, "Red", true));
            var clean = new CheckBox { Content = Text("同时清理会话文件", 13.5), IsChecked = false,
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0,12,0,6) };
            clean.Visibility = Show(plan.Folders.Count != 0);
            danger.Children.Add(clean);
            var keep = Paragraph(plan.Folders.Count == 0 ? "没有可安全清理的专属目录。仅删除会话，保留本地文件。" :
                "保留本地文件，之后可在“已删除会话”中单独清理。");
            danger.Children.Add(keep);
            if (e.OtherWorkspaces.Any())
                danger.Children.Add(Paragraph("“其他工作目录”中的文件会保留，不参与本次清理。", 12.5));
            var list = new StackPanel();
            var boxes = new Dictionary<CheckBox, Target>();
            foreach (var folder in plan.Folders)
            {
                var path = Paragraph(folder.Path, 11.5);
                path.ToolTip = folder.Path;
                var label = new StackPanel();
                long bytes;
                var amount = report != null && report.FolderBytes.TryGetValue(folder.Path, out bytes)
                    ? (report.Partial ? "≥ " : "") + Row.Bytes(bytes) : "";
                label.Children.Add(Pair(Text(folder.Label, 12.5, "Ink", true), Text(amount, 12)));
                label.Children.Add(path);
                var box = new CheckBox { IsChecked = true, Content = label, Padding = new Thickness(7,0,5,0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
                boxes.Add(box, folder);
                list.Children.Add(new Border { Background = Palette.Get("Page"), CornerRadius = new CornerRadius(8),
                    Child = Pair(box, Tool("tree", "Accent", "在资源管理器中显示", () => LocatePath(folder.Path))),
                    Padding = new Thickness(10), Margin = new Thickness(0,4,0,3) });
            }
            list.Children.Add(Paragraph("勾选的整个目录将移入回收站，包括隐藏文件和未展开的内容。外部关联文件保留。"));
            danger.Children.Add(list);
            content.Children.Add(danger);
            if (!ready) content.Children.Add(Paragraph("未找到 Codex 命令行程序。即使桌面应用已打开，管理会话仍需要 codex.exe。请取消后在右上角设置中选择命令行程序。", 12, "Orange"));
            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                                          Margin = new Thickness(0,13,0,0) };
            var back = Btn("取消", cancel, null, "Soft");
            back.Width = 80;
            back.Height = 32;
            var commit = Btn("", () => {
                bool removing = delete.IsChecked == true;
                var selected = removing && clean.IsChecked == true ? boxes.Where(p => p.Key.IsChecked == true)
                    .Select(p => p.Value).ToList() : new List<Target>();
                confirm(removing ? ThreadAction.Delete : archived ? ThreadAction.Unarchive : ThreadAction.Archive, selected);
            });
            commit.Margin = new Thickness(10,0,0,0);
            commit.Width = 150;
            commit.Height = 32;
            Action update = () => {
                bool removing = delete.IsChecked == true;
                if (!removing) clean.IsChecked = false;
                bool move = removing && clean.IsChecked == true;
                infoText.Visibility = Show(!removing);
                danger.Visibility = Show(removing);
                list.Visibility = Show(move);
                keep.Visibility = Show(!move);
                commit.IsEnabled = ready && (!move || boxes.Keys.Any(box => box.IsChecked == true));
                commit.Background = Palette.Get(removing ? "Red" : "Primary");
                commit.Content = Text(removing ? (move ? "永久删除并清理" : "永久删除") : archived ? "恢复会话" : "归档会话", 13, "White", true);
            };
            delete.Checked += delegate { update(); };
            restore.Checked += delegate { update(); };
            clean.Click += delegate { update(); };
            foreach (var box in boxes.Keys) box.Click += delegate { update(); };
            update();
            footer.Children.Add(back);
            footer.Children.Add(commit);
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            panel.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                                                  HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            return panel;
        }

        async void Manage(Entry e)
        {
            if (reviewing || loading) { Notify("请在刷新完成后重新核对。"); return; }
            if (!e.Root || !e.Session.CanOpen) return;
            reviewing = true;
            bool attempted = false, busy = false;
            try
            {
                var location = index.Locations.Snapshot();
                var plan = await Task.Run(() => new ThreadPlan(e.Session, location));
                var executable = CodexCLI.Executable(prefs.CodexExecutable);
                Window dialog = null;
                var panel = ThreadPanel(e, plan, executable != null, () => dialog.Close(), async (action, chosen) => {
                    if (busy || executable == null) return;
                    attempted = busy = true;
                    dialog.IsEnabled = false;
                    dialog.Title = "正在等待 Codex…";
                    string failure = null;
                    try
                    {
                        var changed = await Task.Run(() => plan.Apply(location, action, chosen,
                            check => CodexCLI.Run(action, plan, location, executable, check)));
                        if (!changed.LinkOnly)
                        {
                            prefs.Known.RemoveAll(s => Paths.Compare.Equals(s.Source, changed.Source) && Paths.Compare.Equals(s.Root, changed.Root));
                            prefs.Known.Add(changed);
                            Save();
                        }
                        if (!changed.Deleted) Notify(action == ThreadAction.Archive ? "会话已归档，文件已保留" : "已恢复会话");
                        else if (chosen.Count == 0) Notify("会话已删除，文件已保留");
                        else
                        {
                            try
                            {
                                var handle = new WindowInteropHelper(window).Handle;
                                Cleanup.Execute(location, changed, chosen, path => RecycleBin.Move(path, handle));
                                Notify("会话已删除，" + chosen.Count + " 个目录已移到回收站");
                            }
                            catch (Exception ex) { failure = "会话已永久删除。文件清理未全部完成。\n" + ex.Message; }
                        }
                    }
                    catch (Exception ex) { failure = ex.GetBaseException().Message + "\n未执行文件清理。"; }
                    finally { busy = false; dialog.Close(); }
                    if (failure != null) MessageBox.Show(window, failure, "会话管理", MessageBoxButton.OK, MessageBoxImage.Warning);
                });
                dialog = Dialog("管理会话", panel, 605, Math.Min(655, SystemParameters.WorkArea.Height));
                dialog.Closing += (sender, args) => { if (busy) args.Cancel = true; };
                dialog.ShowDialog();
            }
            catch (Exception ex) { MessageBox.Show(window, ex.GetBaseException().Message, "会话管理", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { reviewing = false; if (attempted) Refresh(false, true); }
        }
    }
}
