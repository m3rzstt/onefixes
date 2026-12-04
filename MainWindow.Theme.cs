using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Onefixes;

public partial class MainWindow
{
    readonly List<(TextBox box, Border swatch)> _themeFields = new();
    readonly Dictionary<string, RadioButton> _themeCards = new();
    bool _themeSync;

    static readonly string[] ThemeFieldNames = { "Фон окна", "Карточки", "Текст", "Приглушённый текст", "Акцент" };

    static string[] BaseColors(ThemeDef t) => new[] { t.Bg, t.Surface, t.Text, t.Muted, t.Accent };

    /// <summary>Превью темы: полоска с цветами карточки, акцента и текста на фоне темы.</summary>
    static FrameworkElement ThemeCardContent(ThemeDef t)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var hex in new[] { t.Surface, t.Accent, t.Text })
            row.Children.Add(new Border
            {
                Width = 24, Height = 16, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 4, 0),
                Background = new SolidColorBrush(Theme.P(hex))
            });
        var strip = new Border
        {
            Background = new SolidColorBrush(Theme.P(t.Bg)), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left,
            BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Child = row
        };
        var name = Ui.T(t.Name, 12.5, Ui.Text);
        name.Margin = new Thickness(0, 8, 0, 0);
        var sp = new StackPanel();
        sp.Children.Add(strip);
        sp.Children.Add(name);
        return sp;
    }

    void BuildThemeUi()
    {
        ThemePresets.Children.Clear();
        _themeCards.Clear();
        foreach (var t in Theme.Presets.Append(Theme.Custom()))
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ChoiceCard"), GroupName = "theme", Tag = t.Id,
                Content = ThemeCardContent(t), IsChecked = t.Id == Theme.CurrentId,
                Padding = new Thickness(12, 11, 12, 11)
            };
            rb.Checked += (s, e) =>
            {
                if (_themeSync) return;
                SelectTheme((string)((FrameworkElement)s).Tag);
            };
            _themeCards[t.Id] = rb;
            ThemePresets.Children.Add(rb);
        }

        ThemeFields.Children.Clear();
        _themeFields.Clear();
        for (int i = 0; i < ThemeFieldNames.Length; i++)
        {
            int idx = i;
            var swatch = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0),
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1)
            };
            var box = new TextBox { Style = (Style)FindResource("Field"), Width = 130, Tag = "#RRGGBB", MaxLength = 7 };
            box.TextChanged += (s, e) => ThemeField_Changed(idx);

            var label = Ui.T(ThemeFieldNames[i], 12.5, Ui.Muted);
            label.Width = 170;
            label.VerticalAlignment = VerticalAlignment.Center;

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(label);
            row.Children.Add(swatch);
            row.Children.Add(box);
            ThemeFields.Children.Add(row);
            _themeFields.Add((box, swatch));
        }
        FillThemeFields(Theme.Find(Theme.CurrentId));
    }

    /// <summary>Показывает в полях цвета темы (без запуска применения).</summary>
    void FillThemeFields(ThemeDef t)
    {
        _themeSync = true;
        var c = BaseColors(t);
        for (int i = 0; i < _themeFields.Count; i++)
        {
            _themeFields[i].box.Text = c[i];
            _themeFields[i].swatch.Background = new SolidColorBrush(Theme.P(c[i]));
        }
        _themeSync = false;
    }

    void SelectTheme(string id)
    {
        Store.Settings.ThemeId = id;
        Store.SaveSettings();
        Theme.Apply(id);
        FillThemeFields(Theme.Find(id));
    }

    void ThemeField_Changed(int idx)
    {
        if (_themeSync) return;

        var vals = new string[_themeFields.Count];
        bool all = true;
        for (int i = 0; i < vals.Length; i++)
        {
            if (Theme.TryHex(_themeFields[i].box.Text, out var h))
            {
                vals[i] = h;
                _themeFields[i].swatch.Background = new SolidColorBrush(Theme.P(h));
            }
            else all = false;
        }
        if (!all) return;   // пока в одном из полей неполный цвет — тема не меняется

        Store.Settings.CustomTheme = vals;
        Store.Settings.ThemeId = Theme.CustomId;
        Store.SaveSettings();
        Theme.Apply(Theme.CustomId);

        _themeSync = true;
        if (_themeCards.TryGetValue(Theme.CustomId, out var card))
        {
            card.Content = ThemeCardContent(Theme.Custom());
            card.IsChecked = true;
        }
        _themeSync = false;
    }

    void ThemeReset_Click(object s, RoutedEventArgs e)
    {
        Store.Settings.CustomTheme = null;
        SelectTheme("violet");
        _themeSync = true;
        if (_themeCards.TryGetValue("violet", out var v)) v.IsChecked = true;
        if (_themeCards.TryGetValue(Theme.CustomId, out var c)) c.Content = ThemeCardContent(Theme.Custom());
        _themeSync = false;
        ShowToast(ToastKind.Success, "Тема сброшена", "Установлена тема «Фиолетовая ночь».");
    }
}
