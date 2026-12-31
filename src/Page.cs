using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Straznik
{
    public enum Tone { None, Good, Doubt, Bad, Quiet }

    // One of several possibilities, or something that is on or off.
    public sealed class Option
    {
        public readonly string Title, Text; public readonly bool On; public readonly Action Do;
        public Option(string title, string text, bool on, Action what) { Title = title; Text = text; On = on; Do = what; }
    }

    // A line of a list. Properties, because the drawing reads them by name.
    public sealed class Item
    {
        public object Key { get; set; }
        public string Header { get; set; } public string Title { get; set; } public string Text { get; set; } public string Side { get; set; } public Tone Tone { get; set; } public List<Choice> Choices { get; set; }
        public string Spoken { get { return string.Join(". ", new string[] { Title, Text, Side }.Where(x => !string.IsNullOrEmpty(x)).ToArray()); } }
        public Item(object key, string title, string text) { Key = key; Title = title; Text = text ?? ""; Side = ""; Choices = new List<Choice>(); }
    }

    public sealed class Fact { public string Group, What, State, More; public Tone Tone; public Fact(string group, string what, string state, string more, Tone tone) { Group = group; What = what; State = state; More = more; Tone = tone; } }

    // What is known about the chosen line.
    public sealed class Detail { public string Title = "", Sub = "", Text = "", Long; public List<Choice> Choices = new List<Choice>(); public Option Switch; public List<Fact> Facts = new List<Fact>(); }

    // Everything a page shows. Built anew from the current state, so that it can be checked without drawing it.
    public sealed class Page
    {
        public string Head = "", Text = "", Empty = "", Foot = ""; public bool Split; public object Picked; public Action<object> Pick; public Detail Detail;
        public List<Choice> Actions = new List<Choice>(); public List<Option> Cards = new List<Option>(), Switches = new List<Option>(), Filters = new List<Option>(); public List<Item> Items = new List<Item>();
    }

    internal sealed class PageView
    {
        public readonly Grid View; private readonly FrameworkElement styles; private readonly ListBox list; private string top, rows, side, name; private bool filling; private Page page;

        public PageView(FrameworkElement styles)
        {
            this.styles = styles; View = (Grid)Look.Load("page.xaml"); list = Part<ListBox>("list");
            list.SelectionChanged += delegate { Item i = list.SelectedItem as Item; if (!filling && i != null && page.Pick != null) page.Pick(i.Key); };
            list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object o, RoutedEventArgs e) { Button b = e.OriginalSource as Button; Choice c = b == null ? null : b.DataContext as Choice; if (c != null) c.Do(); }));
        }

        private T Part<T>(string n) where T : class { return View.FindName(n) as T; }
        private Style Styled(string n) { return (Style)styles.Resources[n]; }
        private static string Key(params IEnumerable<string>[] l) { return string.Join("\n", l.SelectMany(x => x.Concat(new string[] { "--" })).ToArray()); }
        private static IEnumerable<string> Of(IEnumerable<Option> l) { return l.Select(o => o.Title + "|" + o.Text + "|" + o.On); }

        // Only what changed is drawn again: otherwise the keyboard focus and the place in the list would be lost every two seconds.
        public void Show(string page, Page p)
        {
            bool other = name != page; name = page; this.page = p;
            string k = Key(new string[] { page, p.Head, p.Text, p.Foot, p.Split.ToString() }, p.Actions.Select(c => c.Text), Of(p.Cards), Of(p.Switches), Of(p.Filters));
            if (k != top) { top = k; Top(p); }
            k = Key(new string[] { page, p.Empty }, p.Items.Select(i => i.Header + "|" + i.Title + "|" + i.Text + "|" + i.Side + "|" + i.Tone + "|" + string.Join("|", i.Choices.Select(c => c.Text).ToArray())));
            filling = true;
            if (k != rows) { rows = k; Rows(p, other); }
            Item now = p.Picked == null ? null : list.Items.Cast<Item>().FirstOrDefault(i => p.Picked.Equals(i.Key));
            if (list.SelectedItem != now) { list.SelectedItem = now; if (now != null) list.ScrollIntoView(now); }
            filling = false;
            Detail d = p.Split ? p.Detail : null; Part<UIElement>("side").Visibility = d == null ? Visibility.Collapsed : Visibility.Visible;
            Part<ColumnDefinition>("right").Width = p.Split ? new GridLength(6, GridUnitType.Star) : new GridLength(0);
            k = d == null ? null : Key(new string[] { d.Title, d.Sub, d.Text, d.Long }, d.Choices.Select(c => c.Text), Of(d.Switch == null ? new Option[0] : new Option[] { d.Switch }), d.Facts.Select(f => f.Group + "|" + f.What + "|" + f.State + "|" + f.More));
            if (k != side) { bool same = side != null && k != null && side.StartsWith(d.Title + "\n" + d.Sub + "\n"); side = k; if (d != null) Side(d, same); }
        }

        private void Top(Page p)
        {
            TextBlock head = Part<TextBlock>("head"), text = Part<TextBlock>("text"), foot = Part<TextBlock>("foot"); Panel cards = Part<Panel>("cards"), switches = Part<Panel>("switches"), filters = Part<Panel>("filters"), actions = Part<Panel>("actions");
            head.Text = p.Head; text.Text = p.Text; foot.Text = p.Foot; foreach (TextBlock t in new TextBlock[] { head, text, foot }) t.Visibility = t.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            string focused = Focused(cards) ?? Focused(switches) ?? Focused(filters) ?? Focused(actions); foreach (Panel x in new Panel[] { cards, switches, filters, actions }) x.Children.Clear();
            foreach (Choice c in p.Actions) { Button b = Look.Button(styles, c); b.Margin = new Thickness(8, 4, 0, 4); actions.Children.Add(b); }
            foreach (Option o in p.Cards)
            {
                StackPanel two = new StackPanel(); two.Children.Add(Words(o.Title, 14, true, "Ink")); TextBlock t = Words(o.Text, 13, false, "Sub"); t.Margin = new Thickness(0, 3, 0, 0); two.Children.Add(t);
                ToggleButton b = Toggle("card", two, o); System.Windows.Automation.AutomationProperties.SetName(b, o.Title + ". " + o.Text); cards.Children.Add(b);
            }
            foreach (Option o in p.Switches) switches.Children.Add(Switch(o));
            foreach (Option o in p.Filters) { ToggleButton b = Toggle("chip", o.Title, o); b.Margin = new Thickness(0, 0, 4, 4); filters.Children.Add(b); }
            foreach (Panel x in new Panel[] { cards, switches, filters, actions }) { x.Visibility = x.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible; foreach (Control c in x.Children) if (focused != null && Name(c) == focused) c.Focus(); }
        }

        private static string Name(Control c) { return System.Windows.Automation.AutomationProperties.GetName(c) + (c is ContentControl ? ((ContentControl)c).Content as string : ""); }
        private static string Focused(Panel p) { return p.Children.OfType<Control>().Where(c => c.IsKeyboardFocusWithin).Select(c => Name(c)).FirstOrDefault(); }

        private ToggleButton Toggle(string style, object content, Option o)
        {
            ToggleButton b = new ToggleButton(); b.Content = content; b.IsChecked = o.On; b.Style = Styled(style); b.Click += delegate { b.IsChecked = o.On; if (!o.On) o.Do(); };
            return b;
        }

        private CheckBox Switch(Option o)
        {
            CheckBox c = new CheckBox(); c.Style = Styled("switch"); c.IsChecked = o.On; c.Margin = new Thickness(0, 2, 0, 10); System.Windows.Automation.AutomationProperties.SetName(c, o.Title);
            StackPanel two = new StackPanel(); two.Children.Add(Words(o.Title, 14, false, "Ink")); if (!string.IsNullOrEmpty(o.Text)) two.Children.Add(Words(o.Text, 13, false, "Sub")); c.Content = two;
            c.Click += delegate { c.IsChecked = o.On; o.Do(); };              // it moves when the change really happened
            return c;
        }

        private static TextBlock Words(string text, double size, bool strong, string color)
        {
            TextBlock t = new TextBlock(); t.Text = text; t.FontSize = size; t.TextWrapping = TextWrapping.Wrap; if (strong) t.FontWeight = FontWeights.SemiBold; t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }

        private void Rows(Page p, bool other)
        {
            ScrollViewer s = Inside(list); double at = s == null || other ? 0 : s.VerticalOffset; bool keys = list.IsKeyboardFocusWithin; object was = list.SelectedItem == null ? null : ((Item)list.SelectedItem).Key;
            // A list without details only shows things: its rows cannot be chosen, and the Tab key goes through the buttons in them.
            list.ItemContainerStyle = Styled(p.Split ? "box" : "still"); KeyboardNavigation.SetTabNavigation(list, p.Split ? KeyboardNavigationMode.Once : KeyboardNavigationMode.Continue); VirtualizingPanel.SetIsVirtualizing(list, p.Split || p.Items.Count > 100);
            list.ItemsSource = p.Items; list.Focusable = p.Split; TextBlock empty = Part<TextBlock>("empty"); empty.Text = p.Empty; empty.Visibility = p.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!list.IsVisible) return;
            list.UpdateLayout(); if (s != null) s.ScrollToVerticalOffset(at);
            Item i = keys && was != null ? p.Items.FirstOrDefault(x => was.Equals(x.Key)) : null; ListBoxItem box = i == null ? null : list.ItemContainerGenerator.ContainerFromItem(i) as ListBoxItem;
            if (box != null) box.Focus();
        }

        private static ScrollViewer Inside(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { DependencyObject c = VisualTreeHelper.GetChild(d, i); ScrollViewer s = c as ScrollViewer ?? Inside(c); if (s != null) return s; }
            return null;
        }

        private void Side(Detail d, bool same)
        {
            ScrollViewer s = Part<ScrollViewer>("scroll"); double at = s.VerticalOffset; Panel p = Part<Panel>("detail"); string focused = p.Children.OfType<Panel>().Select(x => Focused(x)).FirstOrDefault(x => x != null) ?? Focused(p); p.Children.Clear();
            TextBlock title = Words(d.Title, 20, true, "Ink"); p.Children.Add(title); if (d.Sub.Length > 0) p.Children.Add(Words(d.Sub, 12, false, "Sub"));
            if (d.Text.Length > 0) { TextBlock t = Words(d.Text, 14, false, "Ink"); t.LineHeight = 20; t.Margin = new Thickness(0, 10, 0, 0); p.Children.Add(t); }
            if (d.Choices.Count > 0) { WrapPanel w = new WrapPanel(); w.Margin = new Thickness(0, 14, 0, 0); foreach (Choice c in d.Choices) { Button b = Look.Button(styles, c); b.Padding = new Thickness(13, 6, 13, 6); w.Children.Add(b); } p.Children.Add(w); }
            if (d.Switch != null) { CheckBox c = Switch(d.Switch); c.Margin = new Thickness(0, 10, 0, 4); p.Children.Add(c); }
            string group = null;
            foreach (Fact f in d.Facts)
            {
                if (f.Group != group) { group = f.Group; TextBlock g = Words(group, 13, true, "Sub"); g.Margin = new Thickness(0, 16, 0, 2); p.Children.Add(g); }
                Border line = new Border(); line.BorderThickness = new Thickness(0, 1, 0, 0); line.SetResourceReference(Border.BorderBrushProperty, "Line"); line.Padding = new Thickness(0, 6, 0, 6);
                DockPanel row = new DockPanel(); Ellipse dot = new Ellipse(); dot.Width = dot.Height = 9; dot.Margin = new Thickness(0, 6, 10, 0); dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Fill = new SolidColorBrush(f.Tone == Tone.Doubt ? Color.FromRgb(0xD0, 0x8A, 0) : f.Tone == Tone.Bad ? Color.FromRgb(0xC2, 0x41, 0x2D) : Color.FromRgb(0x2E, 0x8B, 0x57));
                if (f.Tone != Tone.None) { DockPanel.SetDock(dot, Dock.Left); row.Children.Add(dot); }
                StackPanel two = new StackPanel(); two.Children.Add(Words(f.What + (string.IsNullOrEmpty(f.State) ? "" : ": " + f.State), 14, false, "Ink")); if (!string.IsNullOrEmpty(f.More)) two.Children.Add(Words(f.More, 12, false, "Sub"));
                row.Children.Add(two); line.Child = row; p.Children.Add(line);
            }
            if (d.Long != null)
            {
                TextBox t = new TextBox(); t.Text = d.Long; t.IsReadOnly = true; t.TextWrapping = TextWrapping.Wrap; t.BorderThickness = new Thickness(0); t.Background = Brushes.Transparent; t.FontSize = 13; t.Margin = new Thickness(-2, 14, 0, 0); t.SetResourceReference(Control.ForegroundProperty, "Ink");
                p.Children.Add(t);
            }
            if (focused != null) foreach (Control c in p.Children.OfType<Panel>().SelectMany(x => x.Children.OfType<Control>()).Concat(p.Children.OfType<Control>()).ToArray()) if (Name(c) == focused) c.Focus();
            if (same) { s.UpdateLayout(); s.ScrollToVerticalOffset(at); } else s.ScrollToVerticalOffset(0);
        }
    }
}
