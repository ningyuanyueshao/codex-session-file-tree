using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace SessionTree
{
    sealed partial class Row : INotifyPropertyChanged
    {
        public string Title { get { return Item.Title; } }
        public string Hint { get { return Item.Title + "\n" + Item.Path; } }
        public bool Exists { get { return !Item.Missing; } }
        public int BadgeSize { get { return Item.Root ? 29 : 25; } }
        public int IconSize { get { return Item.Root ? 18 : 19; } }
        public int Height { get { return Subtitle != "" ? 50 : Item.Root ? 43 : 33; } }
        public int Indent { get { return Level < 0 ? 6 : 20 + Math.Min(7, Level) * 16; } }
        public double Size { get { return Item.Root ? 14.5 : 13.5; } }
        public FontWeight Weight { get { return Item.Root ? FontWeights.SemiBold : FontWeights.Normal; } }
        public ImageSource Icon { get { return Icons.For(Item); } }
        public ImageSource Chevron { get { return Expandable ? Icons.Get(Open ? "down" : "right", "Muted") : null; } }
        public ImageSource Star { get { return Icons.Get("star", "Orange"); } }
        public object LocateIcon { get { return Icons.View("tree", "Accent", 16); } }
        public Brush Tint { get { return Item.Root ? Palette.Get("Badge") : Brushes.Transparent; } }
        public string Tag { get { return Level == 1 && (Item.Area == "work" || Item.Area == "outputs") ? Rules.Areas[Item.Area] : ""; } }
        public string State
        {
            get
            {
                if (!Item.Root) return "";
                switch (Item.Session.State)
                {
                    case "archived": return "已归档";
                    case "deleted": return "会话已删除";
                    case "unknown": return "未匹配";
                    default: return "";
                }
            }
        }
        public Brush StateInk { get { return Palette.Get(Item.Session.Deleted ? "Orange" : "Muted"); } }
        public Brush StateBackground { get { return Palette.Get(Item.Session.Deleted ? "Amber" : "Soft"); } }
        public Visibility StateVisibility { get { return State == "" ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility StarVisibility { get { return Starred ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility SubtitleVisibility { get { return Subtitle == "" ? Visibility.Collapsed : Visibility.Visible; } }
        public string Subtitle
        {
            get
            {
                var s = Item.Session;
                if (Level < 0) return Item.Root ? s.Day : s.Name + "  /  " + Item.Relative;
                if (Item.Linked) return "外部 · " + Item.Path;
                if (Item.Root && s.Deleted) return Item.Missing ? "原会话目录已不在 · 仍有其他文件" : s.Folder;
                return Item.Root && s.Automation ? "定时任务 · " + s.Folder : "";
            }
        }
        public string Date
        {
            get
            {
                if (Item.Root) return Item.Session.Day;
                var d = Item.Modified;
                if (d == DateTime.MinValue) return "—";
                if (d.Date == DateTime.Today) return "今天 " + d.ToString("HH:mm");
                if (d.Date == DateTime.Today.AddDays(-1)) return "昨天 " + d.ToString("HH:mm");
                return d.ToString(d.Year == DateTime.Today.Year ? "MM-dd HH:mm" : "yyyy-MM-dd");
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public void UsageChanged()
        {
            var notify = PropertyChanged;
            if (notify != null) notify(this, new PropertyChangedEventArgs("Amount"));
        }
        public string Amount
        {
            get
            {
                if (!Item.Root) return Label(Item);
                var usage = Item.Usage;
                return usage == null ? "统计中…\n" + Label(Item)
                    : Total(usage) + "\n" + usage.Files.ToString("N0") + " 个文件";
            }
        }
        public static string Total(DiskUsage usage)
        {
            return (usage.Partial ? "≥ " : "") + Bytes(usage.Allocated);
        }
        public static string Label(Entry e)
        {
            if (!e.Root && e.Missing) return "未找到";
            if (e.Unreadable) return "不可读取";
            if (e.Lazy) return "按需载入";
            if (e.Folder) return e.Count.ToString("N0") + " 个文件";
            if (e.Alias) return "—";
            return Bytes(e.Size);
        }
        public static string Bytes(long bytes)
        {
            double size = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
            int n = 0;
            while (size >= 1000 && n < units.Length - 1) { n++; size /= 1000; }
            return size.ToString(n == 0 ? "0" : "0.#") + " " + units[n];
        }
    }
}
