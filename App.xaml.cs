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

    protected override void OnStartup(StartupEventArgs e)
    {
        // Ресурсы App.xaml уже загружены, окно ещё не создано: тема применяется без «мигания» цветов.
        Theme.Register();
        Theme.Apply(Store.Settings.ThemeId);
        base.OnStartup(e);
    }
}
