using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace SessionTree
{
    sealed partial class Browser
    {
        public readonly Grid Root;
        public readonly ImageSource Logo;
        readonly Window window;
        readonly string storage;
        readonly ListBox rows;
        readonly TextBox search;
        readonly StackPanel info;
        readonly Preferences prefs;
        readonly Filter filter = new Filter();
        readonly History history = new History();
        readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(135) };
        readonly DispatcherTimer toast = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1850) };
        readonly Dictionary<string, Button> scopes = new Dictionary<string, Button>();
        Locations loc;
        Index index = new Index();
        Results result;
        bool loading, queued, loaded, reviewing, settingRows, updatingSearch, queuedManual;
        int generation;
        string pending;
        Row Current { get { return rows.SelectedItem as Row; } }
        Entry Item { get { return Current == null ? null : Current.Item; } }

        T At<T>(string name) where T : FrameworkElement { return (T)Root.FindName(name); }
        Button ButtonAt(string name) { return At<Button>(name); }
        static Visibility Show(bool visible) { return visible ? Visibility.Visible : Visibility.Collapsed; }
        static object Resource(string key)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(key))
                return XamlReader.Load(stream);
        }

        public Browser(Locations location, Preferences settings, string file, Window owner)
        {
            loc = location;
            prefs = settings;
            storage = file;
            window = owner;
            Root = (Grid)Resource("Main.xaml");
            Logo = (ImageSource)Resource("Logo.xaml");
            At<Image>("Logo").Source = Logo;
            rows = At<ListBox>("Rows");
            search = At<TextBox>("Search");
            info = At<StackPanel>("Info");
            At<Image>("BaseIcon").Source = Icons.Get("tree", "Ink");
            At<Image>("BaseArrow").Source = Icons.Get("arrow", "Ink");
            At<Image>("SearchIcon").Source = Icons.Get("search", "Muted");
            ButtonAt("About").Content = Icons.View("info", "Muted", 16);
            ButtonAt("ClearSearch").Content = Icons.View("clear", "Muted", 16);
            ButtonAt("Refresh").Content = Icons.View("refresh", "Muted", 18);
            ButtonAt("Settings").Content = Icons.View("settings", "Ink", 16);
            ButtonAt("Collapse").Content = WithIcon("collapse", "Muted", "全部收起", 12);
            ButtonAt("Refresh").Click += delegate { Refresh(true, true); };
            ButtonAt("Details").Click += delegate { ToggleDetails(); };
            ButtonAt("Settings").Click += delegate { Settings(ButtonAt("Settings")); };
            ButtonAt("About").Click += delegate { About(); };
            ButtonAt("BaseButton").Click += delegate { OpenBase(); };
            ButtonAt("ClearSearch").Click += delegate { Clear(); };
            ButtonAt("Reveal").Click += delegate { if (Item != null) Reveal(Item, true); };
            ButtonAt("Collapse").Click += delegate {
                if (filter.Searching) filter.Collapsed.UnionWith(index.Roots.Select(e => e.Id));
                else filter.Expanded.Clear();
                Rebuild();
            };
            ButtonAt("Expand").Click += delegate {
                if (filter.Searching) filter.Collapsed.Clear();
                else filter.Expanded.UnionWith(index.Roots.Select(e => e.Id));
                Rebuild();
            };
            ButtonAt("EmptyAction").Click += delegate {
                if (filter.Searching) Clear();
                else if (filter.Scope != "tree") Go("tree");
                else if (index.Error != null) ChooseBase();
                else if (!prefs.ShowEmpty) { prefs.ShowEmpty = true; Save(); Rebuild(); }
                else Refresh(true, true);
            };
            CreateSidebar();
            UpdateDetails();
            debounce.Tick += delegate { ApplySearch(); };
            toast.Tick += delegate { toast.Stop(); At<Border>("Toast").Visibility = Visibility.Collapsed; };
            search.TextChanged += delegate {
                SearchStyle();
                if (updatingSearch) return;
                debounce.Stop();
                if (search.Text.Length == 0) ApplySearch();
                else debounce.Start();
            };
            search.IsKeyboardFocusWithinChanged += delegate { SearchStyle(); };
            rows.SelectionChanged += delegate { if (!settingRows) Inspect(); };
            rows.PreviewMouseLeftButtonDown += Click;
            rows.PreviewMouseRightButtonDown += RightClick;
            rows.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs args) {
                var button = args.OriginalSource as Button;
                if (button != null && (string)button.Tag == "Locate") Locate(((Row)button.DataContext).Item);
            }));
            if (window != null) window.PreviewKeyDown += KeyDown;
            Root.SizeChanged += delegate {
                At<Border>("SearchBorder").Width = Math.Max(150, Math.Min(365, Root.ActualWidth - 590));
                UpdateDetails();
            };
        }

        void Save()
        {
            if (storage == null) return;
            try { prefs.Save(storage); }
            catch (Exception e) { Notify("偏好设置未保存 · " + e.Message); }
        }

        void Notify(string message)
        {
            At<TextBlock>("ToastText").Text = message;
            At<Border>("Toast").Visibility = Visibility.Visible;
            toast.Stop();
            toast.Start();
        }

        public void AutoRefresh()
        {
            if (loaded && !prefs.Deep && !reviewing && !loading) Refresh();
        }

        public async void Refresh(bool manual = false, bool enqueue = false)
        {
            if (reviewing) return;
            if (loading) { queued |= enqueue; queuedManual |= manual; return; }
            loading = true;
            Status();
            var config = prefs.Snapshot();
            var location = loc;
            var previous = index;
            bool compare = loaded && !manual && !enqueue && pending == null;
            try
            {
                var next = await Task.Run(() => {
                    var scan = new Scanner(location, config).Scan(history, manual);
                    return compare && scan.SameContent(previous) ? null : scan;
                });
                if (next != null && !queued && location == loc)
                {
                    Accept(next, manual);
                    if (manual) Notify("已刷新 · " + next.Items.Values.Count(e => !e.Folder && !e.Missing).ToString("N0") + " 个文件");
                }
                else if (next == null && !queued && location == loc) QueueUsage(index, false);
            }
            catch (Exception ex) { Notify("读取目录失败 · " + ex.Message); }
            finally
            {
                loading = false;
                Status();
                if (queued)
                {
                    bool force = queuedManual;
                    queued = queuedManual = false;
                    Refresh(force);
                }
            }
        }

        internal void Accept(Index next, bool manual = false)
        {
            if (prefs.Remember(next.Meta)) Save();
            if (!loaded)
            {
                var first = next.Roots.FirstOrDefault(e => e.Count > 0 && (!prefs.SkipAutomation || !e.Session.Automation));
                if (first != null)
                {
                    filter.Expanded.Add(first.Id);
                    var output = first.Children.FirstOrDefault(e => e.Area == "outputs" && e.Count > 0);
                    if (output != null) filter.Expanded.Add(output.Id);
                }
            }
            loaded = true;
            var previous = index;
            index = next;
            QueueUsage(previous, manual);
            Entry target;
            if (pending != null && index.Items.TryGetValue(pending, out target))
            {
                pending = null;
                Reveal(target, false);
            }
            else
            {
                pending = null;
                Rebuild();
            }
            Status();
        }

        readonly HashSet<string> usageQueue = new HashSet<string>(Paths.Compare);
        bool measuring;

        static bool SameSource(Entry a, Entry b)
        {
            return a.Root && b.Root && a.Session.Id == b.Session.Id && a.Session.Identity == b.Session.Identity &&
                a.Session.Source == b.Session.Source && a.Session.Day == b.Session.Day &&
                a.OtherWorkspaces.SequenceEqual(b.OtherWorkspaces, Paths.Compare);
        }

        void QueueUsage(Index previous, bool force)
        {
            foreach (var root in index.Roots)
            {
                Entry old;
                if (previous.Items.TryGetValue(root.Id, out old) && SameSource(old, root))
                {
                    root.Usage = old.Usage;
                    if (!force && old.Modified == root.Modified && old.Count == root.Count &&
                        (old.Usage == null || DateTime.UtcNow - old.Usage.Measured < TimeSpan.FromMinutes(5))) continue;
                }
                usageQueue.Add(root.Id);
            }
            NextUsage();
        }

        // Serialize full walks and notify only the row and inspector that changed.
        // A slow scan must not repopulate a replaced or reassigned session.
        void NextUsage()
        {
            if (measuring) return;
            while (usageQueue.Count != 0)
            {
                var selected = Item == null ? null : Item.Session.Root;
                var key = selected != null && usageQueue.Contains(selected) ? selected : usageQueue.First();
                usageQueue.Remove(key);
                Entry root;
                if (!index.Items.TryGetValue(key, out root) || !root.Root) continue;
                var location = index.Locations;
                measuring = true;
                var dispatcher = Root.Dispatcher;
                Task.Run(() => DiskUsage.Measure(location, root.Session, root.OtherWorkspaces)).ContinueWith(task => {
                    var report = task.IsFaulted ? new DiskUsage { Partial = true, Measured = DateTime.UtcNow } : task.Result;
                    dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
                        measuring = false;
                        Entry current;
                        if (index.Items.TryGetValue(key, out current) && SameSource(current, root))
                        {
                            current.Usage = report;
                            if (result != null)
                            {
                                var line = result.Rows.FirstOrDefault(row => row.Item == current);
                                if (line != null) line.UsageChanged();
                            }
                            if (Item == current) Inspect(true);
                        }
                        NextUsage();
                    }));
                });
                break;
            }
        }

        void Status()
        {
            ButtonAt("BaseButton").ToolTip = "打开所选会话所在的 Codex 目录\n" + String.Join("\n", (index.Locations ?? loc).Bases);
            var message = loading ? "正在刷新…" : index.Error != null ? "目录不可用" :
                index.Truncated ? "已达索引上限" : index.Unreadable > 0 ? index.Unreadable + " 个目录不可读" :
                !index.Meta.Available ? "使用文件夹名" : !index.Meta.Reliable ? "暂停判断删除状态" :
                prefs.Deep ? "深度扫描 · 手动刷新" : "本地自动刷新";
            At<TextBlock>("Status").Text = message;
            var warning = index.Error != null || !index.Meta.Reliable || index.Unreadable > 0 || index.Truncated;
            At<System.Windows.Shapes.Ellipse>("StatusMark").Fill = Palette.Get(loading ? "Accent" : warning ? "Orange" : "Teal");
        }

        async void Rebuild(bool top = false, string reveal = null)
        {
            var request = ++generation;
            var view = filter.Snapshot();
            var config = prefs.Snapshot();
            var data = index;
            var next = data.Items.Count > 10000 ? await Task.Run(() => new Results(data, config, view)) : new Results(data, config, view);
            if (request != generation) return;
            var key = reveal ?? (top || Item == null ? null : Item.Id);
            var previous = Item;
            var selected = key == null ? null : next.Rows.FirstOrDefault(r => Paths.Compare.Equals(r.Item.Id, key));
            result = next;
            var scroll = ScrollOf(rows);
            var offset = scroll == null ? 0 : scroll.VerticalOffset;
            settingRows = true;
            rows.ItemsSource = next.Rows;
            rows.SelectedItem = selected ?? next.Rows.FirstOrDefault();
            settingRows = false;
            if (!top && scroll != null) scroll.ScrollToVerticalOffset(offset);
            if ((top || reveal != null) && Current != null) rows.ScrollIntoView(Current);
            bool same = previous != null && Item != null && Item.Id == previous.Id && previous.Modified == Item.Modified;
            Inspect(same);
            Sidebar();
            bool tree = filter.Tree;
            At<TextBlock>("Heading").Text = ScopeLabel(filter.Scope);
            At<TextBlock>("Names").Text = tree ? "会话 / 文件名" : "文件名 / 来源会话";
            At<TextBlock>("Dates").Text = tree ? "日期" : "最后修改";
            At<TextBlock>("Sizes").Text = tree ? "占用 / 大小" : "大小";
            At<StackPanel>("TreeCommands").Visibility = Show(tree);
            ButtonAt("Reveal").Visibility = Show(!tree && Item != null);
            At<TextBlock>("Total").Text = filter.Searching ? "匹配 " + next.Count + (tree ? " 个会话" : " 项")
                : filter.Scope == "deleted" ? next.Count + " 个已删除会话"
                : filter.Scope == "automation" ? next.Count + " 个定时任务会话"
                : tree ? next.Count + " 个会话 · " + next.Counts["recent"].ToString("N0") + " 个文件" : next.Count.ToString("N0") + " 项";
            Empty();
        }

        static ScrollViewer ScrollOf(DependencyObject node)
        {
            if (node is ScrollViewer) return (ScrollViewer)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var found = ScrollOf(VisualTreeHelper.GetChild(node, i));
                if (found != null) return found;
            }
            return null;
        }

        void CreateSidebar()
        {
            var panel = At<StackPanel>("Sidebar");
            foreach (var key in Rules.Order)
            {
                if (key == "tree" || key == "code")
                {
                    var label = Text(key == "tree" ? "浏览" : "文件类型", 11.5, "Muted", true);
                    label.Margin = new Thickness(9, key == "tree" ? 0 : 18, 0, 6);
                    panel.Children.Add(label);
                }
                string scope = key;
                var b = new Button { Height = 33, Margin = new Thickness(0, 1, 0, 1), Padding = new Thickness(10,0,10,0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                b.Click += delegate { Go(scope); };
                scopes[scope] = b;
                panel.Children.Add(b);
            }
            Sidebar();
        }

        string ScopeLabel(string key)
        {
            return key == "tree" && prefs.SkipAutomation ? "普通会话" : Rules.Scopes[key];
        }
        void Sidebar()
        {
            foreach (var key in Rules.Order)
            {
                bool active = key == filter.Scope;
                int count = result == null ? 0 : result.Counts[key];
                var button = scopes[key];
                button.Visibility = Show(active || count > 0 || (key != "archives" && key != "media" && key != "others"));
                var ink = active ? "Accent" : "Ink";
                var tint = active ? "Accent" : key == "starred" || (key == "deleted" && count != 0) ? "Orange" : "Muted";
                var badge = Text(count.ToString("N0"), 11.5, active ? "Accent" : "Muted", active);
                var label = Text(ScopeLabel(key), 13.5, ink, active);
                label.Margin = new Thickness(10,0,3,0);
                var panel = new DockPanel();
                DockPanel.SetDock(badge, Dock.Right);
                panel.Children.Add(badge);
                panel.Children.Add(Icons.View(key, tint, 19));
                panel.Children.Add(label);
                button.Content = panel;
                button.Background = active ? Palette.Get("Selection") : Brushes.Transparent;
            }
        }

        void Empty()
        {
            var panel = At<StackPanel>("Empty");
            panel.Visibility = Show(result.Rows.Count == 0);
            if (result.Rows.Count != 0) return;
            bool deleted = filter.Scope == "deleted";
            string title = "这里暂时没有文件", message = "会话中写入的新文件会自动出现。";
            if (filter.Searching) { title = "没有匹配项"; message = "试试会话标题、日期或文件名。依赖目录可以在设置中启用深度扫描。"; }
            else if (filter.Scope == "starred") { title = "还没有收藏"; message = "选中会话、文件夹或文件，点击详情中的星标即可收藏。"; }
            else if (filter.Scope == "automation") { title = "暂无定时任务会话"; message = "Codex 标记为自动任务的非项目会话会出现在这里。"; }
            else if (deleted)
            {
                title = index.Meta.Reliable ? "没有待清理的会话" : "暂时无法核对会话状态";
                message = index.Meta.Reliable ? "已删除会话保留在本机的文件会出现在这里。归档会话不会列入。" : "Codex 本机索引不可用或无法验证，已暂停清理。";
            }
            else if (filter.Scope == "outside")
                message = prefs.NoExternal ? "自动识别已关闭。可从会话详情手动关联。" : !index.HasHistory ?
                    "工具记录不可用。可以从会话详情手动关联文件或文件夹。" : "没有找到写入会话目录之外的文件。";
            else if (filter.Tree && index.Error != null) { title = "无法读取会话目录"; message = index.Error; }
            At<Image>("EmptyIcon").Source = Icons.Get(filter.Searching ? "search" : filter.Scope, "Muted");
            At<TextBlock>("EmptyTitle").Text = title;
            At<TextBlock>("EmptyText").Text = message;
            ButtonAt("EmptyAction").Visibility = Visibility.Visible;
            ButtonAt("EmptyAction").Content = filter.Searching ? "清除搜索" : filter.Scope != "tree" ? "查看" + ScopeLabel("tree")
                : index.Error != null ? "选择 Codex 目录…" : !prefs.ShowEmpty ? "显示未匹配的空目录" : "重新扫描";
        }

        void ToggleDetails()
        {
            prefs.HideDetails = !prefs.HideDetails;
            Save();
            UpdateDetails();
            Inspect();
        }
        void UpdateDetails()
        {
            bool visible = !prefs.HideDetails && (Root.ActualWidth <= 0 || Root.ActualWidth >= 920);
            At<Border>("Inspector").Visibility = Show(visible);
            ButtonAt("Details").Content = Icons.View("panel", visible ? "Accent" : "Muted", 18);
        }
    }
}
