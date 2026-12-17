using System.Windows;
using System.Windows.Threading;

namespace BlackCleaner;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnUnhandledException;
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "blackcleaner-error.log");
            System.IO.File.WriteAllText(log, e.Exception.ToString());
        }
        catch { }

        MessageBox.Show(
            "Something went wrong:\n\n" + e.Exception.Message,
            "Black Cleaner",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
