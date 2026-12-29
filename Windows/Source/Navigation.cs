using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SessionTree
{
    sealed partial class Browser
    {
        void SearchStyle()
        {
            bool editing = search.IsKeyboardFocusWithin || search.Text.Length != 0;
            At<TextBlock>("Placeholder").Visibility = Show(search.Text.Length == 0);
            At<TextBlock>("SearchKey").Visibility = Show(!editing);
            ButtonAt("ClearSearch").Visibility = Show(editing);
            At<Border>("SearchBorder").BorderBrush = Palette.Get(search.IsKeyboardFocusWithin ? "Accent" : "Divider");
        }
        void ApplySearch()
        {
            debounce.Stop();
            filter.Search = search.Text.Trim();
            filter.Collapsed.Clear();
            Rebuild(true);
        }
        void Clear()
        {
            search.Text = "";
            rows.Focus();
        }
        void Go(string scope)
        {
            filter.Scope = scope;
            filter.Collapsed.Clear();
            Rebuild(true);
        }
        void Toggle(Row row)
        {
            if (!row.Expandable) return;
            string id = row.Item.Id;
            if (row.Item.Lazy)
            {
                prefs.Opened.Add(id);
                filter.Expanded.Add(id);
                filter.Collapsed.Remove(id);
                Refresh(false, true);
                return;
            }
            if (filter.Searching)
            {
                if (row.Open) filter.Collapsed.Add(id); else filter.Collapsed.Remove(id);
            }
            else if (row.Open) filter.Expanded.Remove(id);
            else filter.Expanded.Add(id);
            Rebuild(false, id);
        }
        void Reveal(Entry e, bool expand)
        {
            debounce.Stop();
            updatingSearch = true;
            search.Text = "";
            updatingSearch = false;
            filter.Search = "";
            if (!filter.Tree || !filter.Accepts(e.Session, prefs))
                filter.Scope = e.Session.Automation && prefs.SkipAutomation ? "automation" : "tree";
            filter.Collapsed.Clear();
            for (var parent = e.Parent; parent != null; parent = parent.Parent) filter.Expanded.Add(parent.Id);
            if (e.Folder && !e.Visible(false)) prefs.ShowEmpty = true;
            if (expand && e.Folder)
            {
                filter.Expanded.Add(e.Id);
                if (e.Lazy)
                {
                    prefs.Opened.Add(e.Id);
                    Refresh(false, true);
                }
            }
            Rebuild(false, e.Id);
        }

        static T Parent<T>(DependencyObject value) where T : DependencyObject
        {
            for (var p = value; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
                if (p is T) return (T)p;
            return null;
        }
        void Click(object sender, MouseButtonEventArgs args)
        {
            var source = (DependencyObject)args.OriginalSource;
            var container = Parent<ListBoxItem>(source);
            if (container == null || Parent<Button>(source) != null) return;
            var row = (Row)container.DataContext;
            args.Handled = true;
            rows.Focus();
            rows.SelectedItem = row;
            if (filter.Tree && row.Item.Folder)
            {
                if (args.ClickCount == 1) Toggle(row);
            }
            else if (args.ClickCount == 2) Activate(row.Item);
        }
        void RightClick(object sender, MouseButtonEventArgs args)
        {
            var container = Parent<ListBoxItem>((DependencyObject)args.OriginalSource);
            if (container == null) return;
            args.Handled = true;
            rows.SelectedItem = container.DataContext;
            Actions(Item, container, true);
        }
        void Activate(Entry e)
        {
            if (e.Folder) Reveal(e, true);
            else Open(e);
        }
        void Move(int delta)
        {
            if (rows.Items.Count == 0) return;
            rows.SelectedIndex = Math.Min(rows.Items.Count - 1, Math.Max(0, rows.SelectedIndex + delta));
            rows.ScrollIntoView(Current);
        }
        void Arrow(bool right)
        {
            if (Current == null) return;
            if (!filter.Tree) { if (right) Reveal(Item, true); return; }
            if (Current.Expandable && (Current.Open != right || Item.Lazy)) Toggle(Current);
            else if (right && Current.Open) Move(1);
            else if (!right && Item.Parent != null)
            {
                var parent = Item.Parent;
                rows.SelectedItem = result.Rows.First(r => r.Item == parent);
                rows.ScrollIntoView(Current);
            }
        }
        void KeyDown(object sender, KeyEventArgs args)
        {
            var e = Item;
            var modifiers = Keyboard.Modifiers;
            if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && args.Key == Key.C)
            {
                if (e != null) Copy(e.Path);
            }
            else if (modifiers == ModifierKeys.Control)
            {
                switch (args.Key)
                {
                    case Key.F: search.Focus(); search.SelectAll(); break;
                    case Key.R: Refresh(true, true); break;
                    case Key.I: ToggleDetails(); break;
                    case Key.D: if (e != null) Favorite(e); break;
                    case Key.O: if (e != null) LinkPicker(e, ButtonAt("Settings")); break;
                    case Key.Enter: if (e != null) Locate(e); break;
                    case Key.W: window.Close(); break;
                    default: return;
                }
            }
            else if (modifiers == ModifierKeys.None)
            {
                if (args.Key == Key.Escape) Clear();
                else if (args.Key == Key.F5) Refresh(true, true);
                else if (search.IsKeyboardFocusWithin)
                {
                    if (args.Key != Key.Enter) return;
                    ApplySearch();
                    rows.Focus();
                }
                else
                {
                    switch (args.Key)
                    {
                        case Key.Up: Move(-1); break;
                        case Key.Down: Move(1); break;
                        case Key.Left: Arrow(false); break;
                        case Key.Right: Arrow(true); break;
                        case Key.Enter: if (e != null) Activate(e); break;
                        case Key.Space:
                            if (e != null && !e.Folder && !e.Missing && !e.Alias) Preview(e);
                            else if (Current != null) Toggle(Current);
                            break;
                        default: return;
                    }
                }
            }
            else return;
            args.Handled = true;
        }
    }
}
