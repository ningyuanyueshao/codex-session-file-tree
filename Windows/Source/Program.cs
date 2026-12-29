using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace SessionTree
{
    static class Program
    {
        [STAThread]
        public static void Main()
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            try
            {
                var app = new Application();
                bool dark = 0.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1));
                Palette.Set(dark);
                var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CodexSessionFileTree", "preferences.json");
                Preferences prefs;
                try { prefs = Preferences.Load(file); }
                catch (Exception)
                {
                    MessageBox.Show("无法读取偏好设置。本次使用默认设置，原设置文件会保留。\n" + file,
                        "会话文件树", MessageBoxButton.OK, MessageBoxImage.Warning);
                    file = null;
                    prefs = new Preferences();
                }
                var window = new Window {
                    Title = "会话文件树", Width = 1206, Height = 795, MinWidth = 990, MinHeight = 620,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Palette.Get("Page")
                };
                var area = SystemParameters.WorkArea;
                window.MinWidth = Math.Min(area.Width, window.MinWidth);
                window.MinHeight = Math.Min(area.Height, window.MinHeight);
                window.Width = Math.Min(area.Width, window.Width);
                window.Height = Math.Min(area.Height, window.Height);
                var browser = new Browser(Locations.Current(prefs.SelectedRoot), prefs, file, window);
                window.Content = browser.Root;
                window.Icon = browser.Logo;
                window.Loaded += delegate { browser.Refresh(); };
                window.Activated += delegate { browser.AutoRefresh(); };
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                timer.Tick += delegate { if (window.IsActive) browser.AutoRefresh(); };
                timer.Start();
                app.Run(window);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.GetBaseException().Message, "会话文件树 · 无法完成操作", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
