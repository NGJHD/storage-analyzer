using System.Windows;
using System.Windows.Threading;

namespace StorageAnalyzer;

public partial class App : Application
{
    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Storage Analyzer – unexpected error",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
