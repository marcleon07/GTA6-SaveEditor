// Small UI helpers: message boxes, list rows, commands and the two-column quick-edit form.
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gta6SaveEditor
{
    static class Dialogs
    {
        /// <summary>Shows a modal message with the given buttons; returns the button pressed, or null when closed.</summary>
        public static async Task<string> Show(Window owner, string title, string text, params string[] buttons)
        {
            if (buttons == null || buttons.Length == 0) buttons = new[] { "OK" };
            var w = new Window
            {
                Title = title, SizeToContent = SizeToContent.WidthAndHeight, MaxWidth = 620, MinWidth = 320,
                CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            };
            string result = null;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            for (int i = 0; i < buttons.Length; i++)
            {
                string b = buttons[i];
                var btn = new Button { Content = b, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = i == 0 };
                btn.Click += (s, e) => { result = b; w.Close(); };
                row.Children.Add(btn);
            }
            w.KeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            w.Content = new StackPanel
            {
                Margin = new Thickness(20), Spacing = 18,
                Children = { new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 }, row },
            };
            await w.ShowDialog(owner);
            return result;
        }

        public static Task Info(Window owner, string title, string text) { return Show(owner, title, text, "OK"); }

        public static async Task<bool> YesNo(Window owner, string title, string text) { return await Show(owner, title, text, "Yes", "No") == "Yes"; }
    }

    /// <summary>A row of a results list: up to five text columns, a jump target and an edited mark.</summary>
    public sealed class GridRow : INotifyPropertyChanged
    {
        string c2; bool mod;
        public string C0 { get; set; }
        public string C1 { get; set; }
        public string C2 { get { return c2; } set { if (c2 == value) return; c2 = value; Changed("C2"); } }
        public string C3 { get; set; }
        public string C4 { get; set; }
        public object Tag { get; set; }
        public bool Mod { get { return mod; } set { if (mod == value) return; mod = value; Changed("Mod"); Changed("Weight"); Changed("Brush"); } }
        public FontWeight Weight { get { return mod ? FontWeight.Bold : FontWeight.Normal; } }
        public IBrush Brush { get { return mod ? Ui.Modified : null; } }

        public GridRow(params string[] cols)
        {
            C0 = cols.Length > 0 ? cols[0] : ""; C1 = cols.Length > 1 ? cols[1] : ""; c2 = cols.Length > 2 ? cols[2] : "";
            C3 = cols.Length > 3 ? cols[3] : ""; C4 = cols.Length > 4 ? cols[4] : "";
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string p) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(p)); }
    }

    sealed class Command : ICommand
    {
        readonly Action run;
        public Command(Action run) { this.run = run; }
        public bool CanExecute(object p) { return true; }
        public void Execute(object p) { run(); }
        public event EventHandler CanExecuteChanged { add { } remove { } }
    }

    static class Ui
    {
        public static readonly IBrush Modified = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
        public static readonly IBrush Container = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
        public static readonly IBrush Error = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
        public static readonly IBrush Border = new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80));
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, Menlo, SF Mono, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace");
        public const double HintOpacity = 0.7;

        public static TextBlock Hint(string text, double maxWidth = 0)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = HintOpacity, FontSize = 12 };
            if (maxWidth > 0) t.MaxWidth = maxWidth;
            return t;
        }
    }

    /// <summary>The two-column form inside a quick-edit group: labels on the left, fields on the right.</summary>
    sealed class QuickGrid
    {
        public readonly Grid Grid = new Grid { ColumnDefinitions = new ColumnDefinitions("160,*"), Margin = new Thickness(0, 4, 0, 0) };
        int row;

        public void Add(Control label, Control field)
        {
            Grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(label, row); Grid.SetColumn(label, 0);
            Grid.SetRow(field, row); Grid.SetColumn(field, 1);
            label.Margin = new Thickness(0, 3, 8, 3); field.Margin = new Thickness(0, 3, 0, 3);
            Grid.Children.Add(label); Grid.Children.Add(field);
            row++;
        }

        public void Span(Control c)
        {
            Grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(c, row); Grid.SetColumn(c, 0); Grid.SetColumnSpan(c, 2);
            if (c.Margin == default(Thickness)) c.Margin = new Thickness(0, 4, 0, 4);
            Grid.Children.Add(c);
            row++;
        }

        public void Note(string text) { Span(Ui.Hint(text)); }
    }
}
