using System.Windows;
using System.Windows.Threading;

namespace StorageAnalyzer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Graphite + Paper. Developer-only previews: "--theme <name>" / "--page <Plain|Paper|Midnight>"
        var (theme, page) = (Themes.Default, Themes.DefaultPage);
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i] == "--theme") theme = Themes.Find(e.Args[i + 1]);
            if (e.Args[i] == "--page") page = Themes.FindPage(e.Args[i + 1]);
        }
        Themes.Apply(theme, page);
        base.OnStartup(e);
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Storage Analyzer – unexpected error",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
