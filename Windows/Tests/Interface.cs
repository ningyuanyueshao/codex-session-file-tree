using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SessionTree
{
    static partial class Checks
    {
        static partial void Interface(Locations loc, Preferences prefs, Index index, string screens, string phase)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Palette.Set(false);
            string root = Path.Combine(loc.Base, @"2026-12-28\chat-0");
            var browser = new Browser(loc, prefs, null, null);
            browser.Accept(index);
            if (phase == "sample") browser.Example(screens, loc.Home);
            else if (phase == "initial") browser.TestViews(screens, root);
            else
            {
                var item = index.Items[root];
                var panel = browser.ReviewPanel(item, index.Plans[root], () => { }, chosen => { throw new Exception("Unexpected confirmation"); });
                Capture(new Border { Background = Palette.Get("Panel"), Child = panel }, screens, "confirm", 605, 540);
                Check(Directory.Exists(root), "review did not move anything");
            }
            app.Shutdown();
        }

        public static void Capture(FrameworkElement view, string dest, string name, int width = 1160, int height = 720, Action after = null)
        {
            var options = new HwndSourceParameters("Session Tree tests") { WindowStyle = unchecked((int)0x80000000),
                Width = width, Height = height, AdjustSizingForNonClientArea = false };
            using (var surface = new HwndSource(options))
            {
                view.Width = width;
                view.Height = height;
                surface.RootVisual = view;
                view.Measure(new Size(width, height));
                view.Arrange(new Rect(0, 0, width, height));
                view.UpdateLayout();
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                view.UpdateLayout();
                var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                image.Render(view);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var file = File.Create(Path.Combine(dest, name + ".png"))) encoder.Save(file);
                if (after != null) after();
                surface.RootVisual = null;
            }
        }
    }

    sealed partial class Browser
    {
        internal void Example(string dest, string home)
        {
            var first = index.Roots[0];
            Checks.Check(result.Count == 9 && result.Counts["deleted"] == 1, "sample sessions");
            prefs.Stars.Add(index.Roots[1].Id);
            prefs.Stars.Add(first.Id + @"\work\clean_notes.py");
            filter.Expanded.Add(first.Id + @"\work");
            // Keep the local build path out of the README screenshot.
            first.Path = Path.Combine(@"C:\Users\Demo", first.Path.Substring(home.Length + 1));
            Rebuild(true);
            Checks.Capture(Root, dest, "windows");
        }

        internal void TestViews(string dest, string root)
        {
            var first = index.Items[root];
            var script = index.Items[root + @"\work\clean_notes.py"];
            var note = index.Items[root + @"\outputs\访谈纪要.md"];
            Checks.Check(ReadPreview.Load(script, false).ToString().StartsWith("from pathlib"), "read script preview");
            Checks.Check(OpenMode(script) == "text" && OpenMode(new Entry { Ext = "exe" }) == "locate", "safe open modes");
            prefs.Stars.Add(script.Id);
            prefs.Stars.Add(index.Roots[1].Id);
            filter.Expanded.Add(root + @"\work");
            string original = first.Session.Name;
            first.Session.Name = String.Concat(Enumerable.Repeat("长标题兼容性测试", 16));
            Rebuild(true);
            Checks.Capture(Root, dest, "home", after: () => {
                var scroller = ScrollOf(rows);
                scroller.ScrollToVerticalOffset(110);
                Root.UpdateLayout();
                double offset = scroller.VerticalOffset;
                Checks.Check(offset > 0, "scrollable rows");
                Rebuild();
                Root.UpdateLayout();
                Checks.Check(Math.Abs(scroller.VerticalOffset - offset) < 2, "preserve scroll on redraw");
                Arrow(false);
                Checks.Check(Current.Item.Root && !Current.Open, "collapse via keyboard");
                Arrow(true);
                Arrow(true);
                Checks.Check(Item.Area == "outputs", "navigate to child");
                Arrow(false);
                Arrow(false);
                Checks.Check(Item.Root, "navigate to parent");
            });
            first.Session.Name = original;
            bool confirmed = false;
            var manage = ThreadPanel(first, new ThreadPlan(first.Session, index.Locations), true,
                () => { }, (choice, selected) => { confirmed = true; });
            Checks.Capture(manage, dest, "manage", 605, 565);
            Checks.Check(!confirmed && Directory.Exists(first.Path), "management needs confirmation");
            prefs.SkipAutomation = true;
            Go("automation");
            Checks.Check(result.Count == 1 && result.Counts["tree"] == 12 && result.Counts["automation"] == 1, "automation sidebar");
            Reveal(Item, true);
            Checks.Check(filter.Scope == "automation" && result.Rows.Count > 1, "expand scheduled session");
            Checks.Capture(Root, dest, "automation");
            prefs.SkipAutomation = false;
            Reveal(script, false);
            Checks.Check(Item.Id == script.Id && filter.Scope == "tree", "reveal");
            Checks.Capture(Root, dest, "script");
            search.Text = "整理 访谈纪要.md";
            ApplySearch();
            Checks.Check(result.Rows.Count(r => r.Item.Name == note.Name) == 2, "search results in UI");
            Clear();
            Go("starred");
            Checks.Check(result.Count == 2, "stars");
            ToggleDetails();
            Checks.Check(At<Border>("Inspector").Visibility == Visibility.Collapsed, "hide details");
            ToggleDetails();
            Palette.Set(true);
            var night = new Browser(loc, prefs, null, null);
            night.Accept(index);
            night.Go("outside");
            Checks.Capture(night.Root, dest, "links", 980, 610);
            Checks.Check(night.result.Count == 2, "external items");
        }
    }
}
