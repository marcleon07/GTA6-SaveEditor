// GTA6 SaveEditor - application entry point (Avalonia: Windows, Linux and macOS).
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Gta6SaveEditor
{
    static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
        }
    }

    public sealed class App : Application
    {
        public override void Initialize()
        {
            Name = "GTA6 SaveEditor";
            RequestedThemeVariant = ThemeVariant.Default;     // follow the system's light or dark mode
            Styles.Add(new FluentTheme());
            Styles.Add(new StyleInclude(new Uri("avares://GTA6SaveEditor/")) { Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml") });
            // a denser layout than Fluent's touch-sized defaults
            Resources["TabItemHeaderFontSize"] = 15.0;
            Resources["TabItemMinHeight"] = 34.0;
            Styles.Add(new Style(x => x.OfType<TabItem>()) { Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 0)) } });
            Styles.Add(new Style(x => x.OfType<ListBoxItem>()) { Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 3)) } });
            Styles.Add(new Style(x => x.OfType<TreeViewItem>()) { Setters = { new Setter(Layoutable.MinHeightProperty, 24.0) } });
            Styles.Add(new Style(x => x.OfType<MenuItem>()) { Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 4)) } });
        }

        public override void OnFrameworkInitializationCompleted()
        {
            var desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (desktop != null)
            {
                string start = desktop.Args != null && desktop.Args.Length > 0 ? desktop.Args[0].Trim('"') : null;   // a file or a folder
                desktop.MainWindow = new MainWindow(start);
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
