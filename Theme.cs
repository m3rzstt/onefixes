using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Onefixes;

/// <summary>Тема задаётся пятью базовыми цветами, остальные оттенки (карточки, линии, подсказки…) вычисляются.</summary>
public record ThemeDef(string Id, string Name, string Bg, string Surface, string Text, string Muted, string Accent);

/// <summary>
/// Цвета интерфейса. Кисти создаются один раз и никогда не замораживаются: при смене темы меняется только
/// их Color, поэтому и XAML ({DynamicResource ...}), и код (Ui.Text, Ui.Accent…) обновляются сразу, без перезапуска.
/// </summary>
public static class Theme
{
    public const string CustomId = "custom";

    public static readonly ThemeDef[] Presets =
    {
        new("violet",   "Фиолетовая ночь", "#0F0F12", "#17171C", "#ECECF1", "#8A8A99", "#8B7CF6"),
        new("ocean",    "Океан",           "#0B1118", "#111A24", "#E6F0F7", "#7F93A4", "#38BDF8"),
        new("forest",   "Лес",             "#0C120E", "#131B16", "#E7F1EA", "#84968A", "#4ADE80"),
        new("sunset",   "Закат",           "#140E0E", "#1D1414", "#F4EAE6", "#9C8B85", "#FB7185"),
        new("amber",    "Янтарь",          "#110F0A", "#1A1710", "#F3EEE2", "#9A9382", "#FBBF24"),
        new("graphite", "Графит",          "#101010", "#181818", "#EDEDED", "#8E8E8E", "#E5E5E5"),
        new("light",    "Светлая",         "#F2F2F7", "#FFFFFF", "#1B1B22", "#6B6B7B", "#6D5DF0"),
    };

    static SolidColorBrush NewBrush() => new(Colors.Black);

    public static readonly SolidColorBrush
        Bg = NewBrush(), Surface = NewBrush(), Surface2 = NewBrush(), Surface3 = NewBrush(), Line = NewBrush(),
        Text = NewBrush(), Text2 = NewBrush(), Muted = NewBrush(), Hint = NewBrush(),
        Accent = NewBrush(), AccentDim = NewBrush(), OnAccent = NewBrush(),
        Good = NewBrush(), Bad = NewBrush(), Warn = NewBrush(),
        Track = NewBrush(), Thumb = NewBrush(), Hover = NewBrush();

    public static string CurrentId { get; private set; } = "violet";
    public static bool IsLight { get; private set; }

    /// <summary>
    /// Кисти кода (Theme.Text, Ui.Accent…) меняются на месте и никогда не попадают в ресурсы: WPF замораживает
    /// кисти, лежащие в ResourceDictionary, и изменить их потом нельзя. Для XAML при каждой смене темы
    /// в ресурсах создаются НОВЫЕ кисти с теми же ключами — {DynamicResource} подхватывает их сам.
    /// </summary>
    static void Put(string name, SolidColorBrush own, Color c)
    {
        try { own.Color = c; } catch (InvalidOperationException) { /* кисть заморожена — оставляем как есть */ }
        Application.Current.Resources[name + "Brush"] = new SolidColorBrush(c);
    }

    // ---------- Список тем ----------

    public static string[] CustomColors()
    {
        var c = Store.Settings.CustomTheme;
        var d = Presets[0];
        var def = new[] { d.Bg, d.Surface, d.Text, d.Muted, d.Accent };
        if (c == null || c.Length != 5) return def;
        var res = new string[5];
        for (int i = 0; i < 5; i++) res[i] = TryHex(c[i], out var h) ? h : def[i];
        return res;
    }

    public static ThemeDef Custom()
    {
        var c = CustomColors();
        return new ThemeDef(CustomId, "Своя тема", c[0], c[1], c[2], c[3], c[4]);
    }

    public static ThemeDef Find(string id) =>
        id == CustomId ? Custom() : Presets.FirstOrDefault(p => p.Id == id) ?? Presets[0];

    // ---------- Применение ----------

    public static void Apply(string id) => Apply(Find(id));

    public static void Apply(ThemeDef t)
    {
        CurrentId = t.Id;
        var bg = P(t.Bg); var sf = P(t.Surface); var tx = P(t.Text); var mu = P(t.Muted); var ac = P(t.Accent);
        bool light = Luminance(bg) > 0.5;
        IsLight = light;

        var s3 = Mix(sf, tx, 0.018);
        var s2 = Mix(sf, tx, 0.035);
        var line = Mix(sf, tx, 0.09);

        var text2 = Mix(tx, mu, 0.3);
        var on = Contrast(ac, Color.FromRgb(0x10, 0x10, 0x14)) >= Contrast(ac, Colors.White)
            ? Color.FromRgb(0x10, 0x10, 0x14) : Colors.White;

        Put("Bg", Bg, bg); Put("Surface", Surface, sf); Put("Surface2", Surface2, s2); Put("Surface3", Surface3, s3);
        Put("Line", Line, line);
        Put("Text", Text, tx); Put("Text2", Text2, text2); Put("Muted", Muted, mu); Put("Hint", Hint, Mix(s3, mu, 0.6));
        Put("Accent", Accent, ac); Put("AccentDim", AccentDim, Mix(ac, sf, 0.35)); Put("OnAccent", OnAccent, on);
        Put("Good", Good, light ? Color.FromRgb(0x16, 0xA3, 0x4A) : Color.FromRgb(0x4A, 0xDE, 0x80));
        Put("Bad", Bad, light ? Color.FromRgb(0xDC, 0x26, 0x26) : Color.FromRgb(0xF8, 0x71, 0x71));
        Put("Warn", Warn, light ? Color.FromRgb(0xD9, 0x77, 0x06) : Color.FromRgb(0xFB, 0xBF, 0x24));
        Put("Track", Track, Mix(s2, line, 0.5)); Put("Thumb", Thumb, Mix(line, mu, 0.18));
        Put("Hover", Hover, light ? Colors.Black : Colors.White);

        // Цвет для эффектов свечения (DropShadowEffect не принимает кисть)
        Application.Current.Resources["AccentColor"] = ac;
    }

    // ---------- Цветовые утилиты ----------

    static readonly Regex HexRx = new(@"^#?([0-9A-Fa-f]{6})$");

    /// <summary>Проверяет запись вида #RRGGBB (знак # необязателен) и приводит её к виду #RRGGBB.</summary>
    public static bool TryHex(string s, out string hex)
    {
        hex = null;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var m = HexRx.Match(s.Trim());
        if (!m.Success) return false;
        hex = "#" + m.Groups[1].Value.ToUpperInvariant();
        return true;
    }

    public static Color P(string hex)
    {
        TryHex(hex, out var h);
        h ??= "#000000";
        return Color.FromRgb(Convert.ToByte(h.Substring(1, 2), 16), Convert.ToByte(h.Substring(3, 2), 16),
            Convert.ToByte(h.Substring(5, 2), 16));
    }

    static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    static double Lin(byte v)
    {
        double c = v / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    static double Luminance(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);

    static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
