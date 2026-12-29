using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SessionTree
{
    static class ReadPreview
    {
        [StructLayout(LayoutKind.Sequential)]
        struct ImageSize { public int Width, Height; }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
        interface IImageFactory
        {
            void GetImage(ImageSize size, uint flags, out IntPtr bitmap);
        }
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IImageFactory factory);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

        static BitmapSource Thumbnail(string path, int size)
        {
            var iid = typeof(IImageFactory).GUID;
            IImageFactory factory;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                factory.GetImage(new ImageSize { Width = size, Height = size }, 8 /* THUMBNAILONLY */, out bitmap);
                var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                Marshal.FinalReleaseComObject(factory);
            }
        }

        public static object Load(Entry e, bool large)
        {
            if (e.Alias || e.Folder || e.Missing || e.Size == 0 || e.Kind == "archive") return null;
            try
            {
                if (!Paths.PlainChain(Path.GetDirectoryName(e.Path)) || (File.GetAttributes(e.Path) & FileAttributes.ReparsePoint) != 0) return null;
                if (e.Kind == "media" || new[] { "pdf", "docx", "doc", "pptx", "ppt", "xlsx", "xls", "rtf", "epub" }.Contains(e.Ext))
                    return Thumbnail(e.Path, large ? 1024 : 360);
                using (var stream = new FileStream(e.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (e.Kind == "image" && e.Ext != "svg")
                    {
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = stream;
                        image.DecodePixelWidth = large ? 1920 : 600;
                        image.EndInit();
                        image.Freeze();
                        return image;
                    }
                    if (new[] { "db", "sqlite", "exe", "dll", "msi", "jar", "lnk", "iso" }.Contains(e.Ext)) return null;
                    int limit = large ? 512 * 1024 : 36 * 1024;
                    var data = new BinaryReader(stream).ReadBytes(limit + 1);
                    int n = Math.Min(data.Length, limit);
                    var encoding = Encoding.UTF8;
                    if (n >= 2 && data[0] == 255 && data[1] == 254) encoding = Encoding.Unicode;
                    else if (n >= 2 && data[0] == 254 && data[1] == 255) encoding = Encoding.BigEndianUnicode;
                    else if (Array.IndexOf(data, (byte)0) != -1) return null;
                    var text = encoding.GetString(data, 0, n).TrimStart('\uFEFF');
                    if (text.Take(200).Count(c => c == '\ufffd') > 4) return null;
                    return data.Length > limit ? text + "\n\n… 仅显示开头部分，打开原文件可查看全文。" : text;
                }
            }
            catch (Exception) { return null; }
        }
    }

    sealed partial class Browser
    {
        FrameworkElement PreviewBox(Entry e, bool large)
        {
            var zone = new Grid();
            if (!large) zone.Height = 195;
            var slot = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            zone.Children.Add(slot);
            if (!large && !e.Alias)
            {
                var zoom = Tool("zoom", "Muted", "放大预览（空格）", () => Preview(e));
                zoom.HorizontalAlignment = HorizontalAlignment.Right;
                zoom.VerticalAlignment = VerticalAlignment.Top;
                zoom.Margin = new Thickness(5);
                zoom.Background = Palette.Get("Soft");
                zone.Children.Add(zoom);
            }
            var border = new Border { CornerRadius = new CornerRadius(9), Background = Palette.Get("Page"),
                BorderBrush = Palette.Get("Divider"), BorderThickness = new Thickness(1), Child = zone, ClipToBounds = true };
            slot.Loaded += async delegate {
                if (slot.Content != null) return;
                var data = await Task.Run(() => ReadPreview.Load(e, large));
                if (data is BitmapSource)
                    slot.Content = new Image { Source = (BitmapSource)data, Stretch = Stretch.Uniform, Margin = new Thickness(6) };
                else if (data is string)
                    slot.Content = new TextBox {
                        Text = (string)data, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        Background = Brushes.Transparent, Foreground = Palette.Get("Ink"), BorderThickness = new Thickness(0),
                        FontSize = large ? 14 : 12, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), Padding = new Thickness(8,10,8,10)
                    };
                else
                {
                    var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                    panel.Children.Add(new Image { Width = 54, Height = 54, Source = Icons.For(e), Margin = new Thickness(0,0,0,10) });
                    panel.Children.Add(Text(e.Alias ? "目录联接或符号链接" : e.Size == 0 ? "空文件" : "暂无可用预览", 12, "Muted"));
                    slot.Content = panel;
                }
            };
            return border;
        }

        Window Dialog(string title, FrameworkElement child, double width, double height)
        {
            var windowDialog = new Window {
                Title = title, Owner = window, WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = Logo,
                Width = width, Height = height, MinWidth = 460, MinHeight = 360, Content = child, ShowInTaskbar = false,
                Background = Palette.Get("Panel"), Foreground = Palette.Get("Ink"), FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                FontSize = 13, UseLayoutRounding = true
            };
            windowDialog.PreviewKeyDown += delegate(object sender, KeyEventArgs a) {
                if (a.Key == Key.Escape) { windowDialog.Close(); a.Handled = true; }
            };
            return windowDialog;
        }

        void Preview(Entry e)
        {
            var panel = new DockPanel { Margin = new Thickness(15) };
            var dialog = Dialog("快速查看", panel, 820, 610);
            var done = Btn("完成", dialog.Close, null, "Soft");
            done.Padding = new Thickness(16,5,16,5);
            var top = Pair(Text(e.Name, 14, "Ink", true), Pair(Tool("tree", "Accent", "在资源管理器中显示", () => Locate(e)), done));
            top.Margin = new Thickness(0,0,0,12);
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);
            panel.Children.Add(PreviewBox(e, true));
            dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs a) {
                if (a.Key == Key.Space) { dialog.Close(); a.Handled = true; }
            };
            reviewing = true;
            try { dialog.ShowDialog(); }
            finally { reviewing = false; }
        }
    }
}
