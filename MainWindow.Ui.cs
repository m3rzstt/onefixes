using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Onefixes;

/// <summary>Масштаб интерфейса и звук нажатий.</summary>
public partial class MainWindow
{
    const double ScaleMin = 0.8, ScaleMax = 1.5;
    const double CaptionBase = 60;   // высота шапки при масштабе 100%

    readonly ScaleTransform _scaleTf = new(1, 1);
    readonly DispatcherTimer _scaleSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _uiReady;

    void InitUiExtras()
    {
        // Звук: один обработчик на всё окно ловит нажатие любой кнопки, в том числе созданной из кода
        Sfx.Enabled = Store.Settings.SoundOn;
        Sfx.Init();
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            if (e.OriginalSource is RepeatButton) return;   // стрелки полос прокрутки и дорожка ползунка
            Sfx.Click();
        }), true);

        // Масштаб
        RootGrid.LayoutTransform = _scaleTf;
        _scaleSaveTimer.Tick += (s, e) =>
        {
            _scaleSaveTimer.Stop();
            Store.Settings.UiScale = Math.Round(ScaleSlider.Value, 2);
            Store.SaveSettings();
        };
        var sc = Math.Clamp(Store.Settings.UiScale, ScaleMin, ScaleMax);
        ScaleSlider.Value = sc;
        ApplyScale(sc);

        SndOn.IsChecked = Store.Settings.SoundOn;
        SndOff.IsChecked = !Store.Settings.SoundOn;
        _uiReady = true;

        // Ctrl + колесо мыши меняет масштаб
        PreviewMouseWheel += (s, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            ScaleSlider.Value = Math.Clamp(ScaleSlider.Value + (e.Delta > 0 ? 0.05 : -0.05), ScaleMin, ScaleMax);
            e.Handled = true;
        };
    }

    void ApplyScale(double v)
    {
        v = Math.Clamp(Math.Round(v * 20) / 20, ScaleMin, ScaleMax);
        _scaleTf.ScaleX = v;
        _scaleTf.ScaleY = v;
        ScaleLabel.Text = $"{v * 100:0}%";
        // Шапка вырастает вместе с масштабом, область перетаскивания окна должна расти так же
        try
        {
            var wc = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
            if (wc != null) wc.CaptionHeight = CaptionBase * v;
        }
        catch { }
    }

    void ScaleSlider_ValueChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady) return;
        ApplyScale(e.NewValue);
        _scaleSaveTimer.Stop();
        _scaleSaveTimer.Start();
    }

    void ScaleReset_Click(object s, RoutedEventArgs e) => ScaleSlider.Value = 1.0;

    void Sound_Checked(object s, RoutedEventArgs e)
    {
        if (!_uiReady) return;
        bool on = (string)((FrameworkElement)s).Tag == "on";
        Sfx.Enabled = on;
        Store.Settings.SoundOn = on;
        Store.SaveSettings();
    }
}
