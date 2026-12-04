using System.Text;
using System.Windows;

namespace Onefixes;

public partial class App : Application
{
    public App()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        DispatcherUnhandledException += (s, e) =>
        {
            MessageBox.Show("Непредвиденная ошибка: " + e.Exception.Message, "onefixes",
                MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }
}
