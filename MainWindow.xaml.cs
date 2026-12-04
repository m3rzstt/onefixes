using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Onefixes;

public enum ToastKind { Success, Error, Warning, Info }

public partial class MainWindow : Window
{
    readonly Dictionary<string, FrameworkElement> _pages;
    string _current = "home";
    bool _navigating, _busy, _statusBusy;
    string _busyName = "";
    CancellationTokenSource _cts;
    readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    TaskCompletionSource<bool> _confirmTcs;

    Style ChipStyle => (Style)FindResource("Chip");
    Style BtnStyle => (Style)FindResource("Btn");

    public MainWindow()
    {
        InitializeComponent();
        InitUiExtras();
        _pages = new()
        {
            ["home"] = PageHome, ["dns"] = PageDns, ["riot"] = PageRiot, ["clean"] = PageClean,
            ["test"] = PageTest, ["tools"] = PageTools, ["settings"] = PageSettings
        };
        foreach (var p in _pages.Values) p.Visibility = Visibility.Collapsed;
        PageHome.Visibility = Visibility.Visible;

        RestoreWindow();
        Loaded += OnLoaded;
        Closing += (a, b) => SaveUi();
        Application.Current.SessionEnding += (a, b) => SaveUi();
        StateChanged += (s, e) =>
            RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape && Overlay.Visibility == Visibility.Visible && _confirmTcs != null)
            {
                CloseConfirm(false);
                e.Handled = true;
            }
        };
    }

    async void OnLoaded(object s, RoutedEventArgs e)
    {
        Ui.FadeIn(PageHome, 320, 12);
        var st = Store.Settings;
        DnsV4.IsChecked = st.DnsV4;
        DnsV6.IsChecked = st.DnsV6;
        var c = st.DnsCustom ?? new string[4];
        DnsC1.Text = c.Length > 0 ? c[0] : ""; DnsC2.Text = c.Length > 1 ? c[1] : "";
        DnsC3.Text = c.Length > 2 ? c[2] : ""; DnsC4.Text = c.Length > 3 ? c[3] : "";
        BuildProviders();
        BuildRiot();
        InitApplyUi();
        BuildThemeUi();
        BuildClean();
        InitSettings();
        TestHost.Text = string.IsNullOrWhiteSpace(st.TestHost) ? st.PingTarget : st.TestHost;

        _statusTimer.Tick += async (a, b) => await RefreshStatus();
        _statusTimer.Start();
        NetworkChange.NetworkAddressChanged += (a, b) =>
            Dispatcher.BeginInvoke(new Action(async () => { await Task.Delay(800); await RefreshStatus(); }));

        await RefreshStatus();
        await RefreshDns();
        _ = PingDnsProviders();
        _ = RefreshRoutePaths();
        await RefreshTools();
    }

    // ---------- Сохранение состояния между запусками ----------

    void RestoreWindow()
    {
        var st = Store.Settings;
        if (!st.HasWindow || st.WinWidth < MinWidth || st.WinHeight < MinHeight) return;
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
        if (st.WinLeft < vl - 50 || st.WinTop < vt - 50 || st.WinLeft > vr - 120 || st.WinTop > vb - 120) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = st.WinLeft; Top = st.WinTop; Width = st.WinWidth; Height = st.WinHeight;
    }

    void SaveUi()
    {
        try
        {
            var st = Store.Settings;
            st.DnsV4 = DnsV4.IsChecked == true;
            st.DnsV6 = DnsV6.IsChecked == true;
            st.DnsCustom = new[] { DnsC1.Text.Trim(), DnsC2.Text.Trim(), DnsC3.Text.Trim(), DnsC4.Text.Trim() };
            st.TestHost = TestHost.Text.Trim();
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (!b.IsEmpty && b.Width > 0)
            {
                st.HasWindow = true;
                st.WinLeft = b.Left; st.WinTop = b.Top; st.WinWidth = b.Width; st.WinHeight = b.Height;
            }
            Store.SaveSettings();
        }
        catch { }
    }

    // ---------- Окно ----------

    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
    void HeaderStop_Click(object s, RoutedEventArgs e) => _cts?.Cancel();

    // ---------- Навигация ----------

    void Nav_Click(object s, RoutedEventArgs e) => Navigate((string)((FrameworkElement)s).Tag);
    void Gear_Click(object s, RoutedEventArgs e) => Navigate("settings");

    void SyncNav()
    {
        foreach (var rb in new[] { NavHome, NavDns, NavRiot, NavClean, NavTest, NavTools })
            rb.IsChecked = (string)rb.Tag == _current;
    }

    void Navigate(string name)
    {
        if (_navigating || name == _current || !_pages.ContainsKey(name)) { SyncNav(); return; }
        _navigating = true;
        var old = _pages[_current];
        var nw = _pages[name];
        _current = name;
        SyncNav();

        var fo = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(110));
        fo.Completed += (s, e) =>
        {
            old.BeginAnimation(OpacityProperty, null);
            old.Opacity = 1;
            old.Visibility = Visibility.Collapsed;
            nw.Visibility = Visibility.Visible;
            Ui.FadeIn(nw, 230, 10);
            _navigating = false;
            OnPageShown(name);
        };
        old.BeginAnimation(OpacityProperty, fo);
    }

    void OnPageShown(string name)
    {
        SyncLive(name);
        switch (name)
        {
            case "home": _ = RefreshStatus(); break;
            case "dns": _ = RefreshDns(); _ = PingDnsProviders(); break;
            case "riot": ValidateActive(); UpdateActiveUi(); _ = RefreshRoutePaths(); break;
            case "tools": _ = RefreshTools(); break;
            case "settings": InitSettings(); break;
        }
    }

    // ---------- Уведомления ----------

    void ShowToast(ToastKind kind, string title, string text = "")
    {
        var (glyph, brush) = kind switch
        {
            ToastKind.Success => ("\uE73E", Ui.Good),
            ToastKind.Error => ("\uE711", Ui.Bad),
            ToastKind.Warning => ("\uE7BA", Ui.Warn),
            _ => ("\uE946", Ui.Muted)
        };
        var c = ((SolidColorBrush)brush).Color;

        var icon = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph, FontFamily = Ui.IconFont, FontSize = 12, Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };

        var txt = new StackPanel { Margin = new Thickness(12, 0, 12, 0), MaxWidth = 340 };
        txt.Children.Add(Ui.T(title, 13.5, Ui.Text, FontWeights.SemiBold, true));
        if (!string.IsNullOrWhiteSpace(text))
        {
            var d = Ui.T(text, 12, Ui.Muted, null, true);
            d.Margin = new Thickness(0, 3, 0, 0);
            txt.Children.Add(d);
        }

        var close = new Button
        {
            Style = (Style)FindResource("IconBtn"), Content = "\uE711", FontSize = 9, Padding = new Thickness(7),
            VerticalAlignment = VerticalAlignment.Top
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(txt, 1); Grid.SetColumn(close, 2);
        grid.Children.Add(icon); grid.Children.Add(txt); grid.Children.Add(close);

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, Theme.Surface2.Color.R, Theme.Surface2.Color.G, Theme.Surface2.Color.B)),
            BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 8, 12), Margin = new Thickness(0, 8, 0, 0), MinWidth = 320,
            HorizontalAlignment = HorizontalAlignment.Center, Child = grid,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black }
        };
        close.Click += (s, e) => DismissToast(card);

        ToastHost.Children.Add(card);
        while (ToastHost.Children.Count > 3) ToastHost.Children.RemoveAt(0);
        Ui.FadeIn(card, 230, 16);

        int ms = kind == ToastKind.Error ? 8000 : 4500;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (s, e) => { t.Stop(); DismissToast(card); };
        t.Start();
    }

    void DismissToast(Border c)
    {
        if (!ToastHost.Children.Contains(c) || c.Tag as string == "x") return;
        c.Tag = "x";
        var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
        a.Completed += (s, e) => ToastHost.Children.Remove(c);
        c.BeginAnimation(OpacityProperty, a);
    }

    // ---------- Подтверждение ----------

    Task<bool> ConfirmAsync(string title, string body, string ok = "Продолжить", string cancel = "Отмена", bool danger = false)
    {
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = new TaskCompletionSource<bool>();
        CfTitle.Text = title;
        CfBody.Text = body;
        CfOk.Content = ok;
        CfOk.Background = danger ? Ui.Warn : Ui.Accent;
        CfCancel.Content = cancel ?? "";
        CfCancel.Visibility = cancel == null ? Visibility.Collapsed : Visibility.Visible;
        Overlay.Visibility = Visibility.Visible;
        Overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(200);
        CfScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
        CfScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
        return _confirmTcs.Task;
    }

    Task<bool> InfoAsync(string title, string body, string ok = "Понятно") => ConfirmAsync(title, body, ok, null);

    void CloseConfirm(bool result)
    {
        var tcs = _confirmTcs;
        if (tcs == null) return;
        _confirmTcs = null;
        var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(130));
        a.Completed += (s, e) => { if (_confirmTcs == null) Overlay.Visibility = Visibility.Collapsed; };
        Overlay.BeginAnimation(OpacityProperty, a);
        tcs.TrySetResult(result);
    }

    void CfOk_Click(object s, RoutedEventArgs e) => CloseConfirm(true);
    void CfCancel_Click(object s, RoutedEventArgs e) => CloseConfirm(false);

    // ---------- Эксклюзивные операции ----------
    // Одновременно выполняется только одна сетевая операция, чтобы они не конфликтовали.

    async Task<bool> Exclusive(string name, Func<CancellationToken, Task> op, bool cancelable = true)
    {
        if (_busy)
        {
            ShowToast(ToastKind.Warning, "Операция уже выполняется", "Дождитесь завершения: " + _busyName + ".");
            return false;
        }
        _busy = true;
        _busyName = name;
        _cts = new CancellationTokenSource();
        SetBusy(true, name, cancelable);
        try
        {
            await op(_cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            ShowToast(ToastKind.Info, "Остановлено", "Операция «" + name + "» остановлена.");
            return false;
        }
        catch (Exception ex)
        {
            ShowToast(ToastKind.Error, "Ошибка: " + name,
                ex.Message + " Повторите попытку. Если ошибка повторяется — запустите программу от имени администратора (Настройки).");
            return false;
        }
        finally
        {
            _busy = false;
            SetBusy(false, "", false);
            _cts.Dispose();
            _cts = null;
            _ = ResetBarsLater();
        }
    }

    void SetBusy(bool on, string name, bool cancelable)
    {
        Ui.Spin(HeaderSpin, on);
        BusyText.Text = on ? name : "";
        HeaderStop.Visibility = on && cancelable ? Visibility.Visible : Visibility.Collapsed;
    }

    async Task ResetBarsLater()
    {
        await Task.Delay(900);
        if (_busy) return;
        foreach (var b in new[] { HomeProgress, RiotProgress, TestProgress, ToolsProgress })
            Ui.SetProgress(b, 0);
    }

    bool CheckResult(ShellResult r, string failTitle, string hint)
    {
        if (r.Cancelled)
        {
            ShowToast(ToastKind.Warning, "Действие отменено",
                "Для этой операции нужны права администратора — подтвердите запрос Windows.");
            return false;
        }
        if (r.ExitCode == 0) return true;
        var o = (r.Output ?? "").Trim();
        if (o.Length > 170) o = o[..170] + "…";
        if (Regex.IsMatch(o, "(?i)(denied|отказано|elevat|повышен|administrator|администратор)"))
            hint = "Нужны права администратора: откройте «Настройки» и перезапустите программу от администратора.";
        ShowToast(ToastKind.Error, failTitle, (o.Length > 0 ? o + " " : "") + hint);
        return false;
    }

    // ---------- Состояние подключения ----------

    async Task RefreshStatus()
    {
        if (_statusBusy) return;
        _statusBusy = true;
        try
        {
            var ads = await Task.Run(() => NetTools.GetAdapters());
            var p = NetTools.GetPrimary(ads);
            SetHomeFields(p);
            double? ms = null;
            if (p != null) ms = await NetTools.Probe(Store.Settings.PingTarget, 1500);
            SetConnection(ms.HasValue, ms);
        }
        catch { }
        finally { _statusBusy = false; }
    }

    void SetHomeFields(AdapterInfo p)
    {
        HomeIp.Text = p?.IPv4 ?? "—";
        HomeDns.Text = p != null && p.Dns4.Count > 0 ? string.Join(", ", p.Dns4.Take(2)) : "—";
        HomeAdapter.Text = p?.Name ?? "—";
    }

    void SetConnection(bool ok, double? ms)
    {
        var brush = ok ? Ui.Good : Ui.Bad;
        HomeStatus.Text = ok ? "Подключено" : "Отсутствует";
        IndText.Text = ok ? "Подключено" : "Нет соединения";
        HomeDot.Fill = brush;
        IndDot.Fill = brush;
        HomePing.Text = ms.HasValue ? $"{ms.Value:0} мс" : "—";
        HomePing.Foreground = ms.HasValue ? Ui.PingColor(ms.Value) : Ui.Text;
        Ui.Pulse(HomeDot, ok);
        Ui.Pulse(IndDot, ok);
        if (HomeDot.Effect is System.Windows.Media.Effects.DropShadowEffect fx)
        {
            fx.Color = ((SolidColorBrush)brush).Color;
            fx.Opacity = ok ? 0.7 : 0.0;
        }
    }

    // ---------- Главная ----------

    async void HomeCheck_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Проверка соединения", async ct =>
        {
            HomeResult.Text = "Проверка…";
            Ui.SetProgress(HomeProgress, 5);
            var ads = await Task.Run(() => NetTools.GetAdapters());
            var p = NetTools.GetPrimary(ads);
            SetHomeFields(p);
            Ui.SetProgress(HomeProgress, 18);

            string gw = "шлюз не найден";
            if (p?.Gateway != null)
            {
                var g = await NetTools.PingSeries(p.Gateway, 3, 1000, 100, null, ct);
                gw = g.Received > 0 ? $"шлюз {g.Avg:0} мс" : "шлюз не отвечает";
            }
            Ui.SetProgress(HomeProgress, 35);

            int n = 0;
            var st = await NetTools.PingSeries(Store.Settings.PingTarget, 8, 1500, 150,
                _ => { n++; Ui.SetProgress(HomeProgress, 35 + n * 6); }, ct);
            Ui.SetProgress(HomeProgress, 85);

            bool dns = await NetTools.Resolve("cloudflare.com", true) != null
                       || await NetTools.Resolve("google.com", true) != null;
            Ui.SetProgress(HomeProgress, 100);

            bool ok = st.Received > 0;
            double? ms = ok ? st.Avg : null;
            SetConnection(ok, ms);
            HomeResult.Text = ok
                ? $"Пинг {st.Avg:0} мс · потери {st.Loss:0}% · jitter {st.Jitter:0.0} мс\n{gw} · DNS {(dns ? "работает" : "не отвечает")}"
                : $"Нет ответа от {Store.Settings.PingTarget}\n{gw} · DNS {(dns ? "работает" : "не отвечает")}";

            if (ok) ShowToast(ToastKind.Success, "Проверка завершена", "Результаты диагностики готовы.");
            else ShowToast(ToastKind.Warning, "Проверка завершена: нет соединения",
                "Сервер " + Store.Settings.PingTarget + " не отвечает. Нажмите «Сетевые ошибки», чтобы найти причину.");
        });
    }

    void CardDns_Click(object s, RoutedEventArgs e) => Navigate("dns");

    async void CardFlush_Click(object s, RoutedEventArgs e) =>
        await RunCleanAction(CleanActions().First(a => a.Id == "dns"));

    async void CardPing_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Проверка пинга", async ct =>
        {
            HomeResult.Text = "Измерение пинга…";
            Ui.SetProgress(HomeProgress, 0);
            int n = 0;
            var st = await NetTools.PingSeries(Store.Settings.PingTarget, 12, 1500, 150,
                _ => { n++; Ui.SetProgress(HomeProgress, n * 100.0 / 12); }, ct);
            if (!st.Resolved)
            {
                HomeResult.Text = "Адрес не определяется";
                ShowToast(ToastKind.Error, "Не удалось определить адрес", "Проверьте адрес в настройках и работу DNS.");
                return;
            }
            if (st.Received == 0)
            {
                HomeResult.Text = $"Нет ответа от {Store.Settings.PingTarget}";
                ShowToast(ToastKind.Warning, "Нет ответа от сервера", "Проверьте подключение или выберите другой адрес в настройках.");
                return;
            }
            SetConnection(true, st.Avg);
            HomeResult.Text = $"Пинг {st.Avg:0} мс (мин {st.Min:0}, макс {st.Max:0}) · потери {st.Loss:0}% · jitter {st.Jitter:0.0} мс";
            ShowToast(ToastKind.Success, "Проверка завершена", $"Средний пинг до {Store.Settings.PingTarget}: {st.Avg:0} мс.");
        });
    }

    async void CardRoute_Click(object s, RoutedEventArgs e)
    {
        TestHost.Text = Store.Settings.PingTarget;
        Navigate("test");
        await RunTrace();
    }

    async void CardFix_Click(object s, RoutedEventArgs e)
    {
        string navTo = null;
        string report = null;
        await Exclusive("Диагностика ошибок", async ct =>
        {
            var f = new List<string>();
            Ui.SetProgress(HomeProgress, 8);
            var ads = await Task.Run(() => NetTools.GetAdapters());
            var p = NetTools.GetPrimary(ads);
            if (p == null)
            {
                f.Add("• Нет активного сетевого адаптера с подключением. Проверьте кабель или Wi-Fi.");
                navTo = "tools";
            }
            else
            {
                Ui.SetProgress(HomeProgress, 25);
                if (p.Gateway == null)
                {
                    f.Add($"• Адаптер «{p.Name}» не получил шлюз. Попробуйте обновить IP-адрес (раздел «Очистка»).");
                    navTo = "clean";
                }
                else
                {
                    var g = await NetTools.PingSeries(p.Gateway, 3, 1000, 100, null, ct);
                    if (g.Received == 0)
                    {
                        f.Add($"• Шлюз {p.Gateway} не отвечает. Перезапустите роутер или адаптер (раздел «Инструменты»).");
                        navTo = "tools";
                    }
                }
                Ui.SetProgress(HomeProgress, 50);
                var a = await NetTools.Probe("1.1.1.1", 1500);
                var b = await NetTools.Probe("8.8.8.8", 1500);
                Ui.SetProgress(HomeProgress, 70);
                if (a == null && b == null)
                {
                    f.Add("• Нет доступа в интернет даже по IP-адресам (1.1.1.1, 8.8.8.8): проблема на стороне провайдера или роутера.");
                }
                else
                {
                    bool dns = await NetTools.Resolve("cloudflare.com", true) != null
                               || await NetTools.Resolve("google.com", true) != null;
                    if (!dns)
                    {
                        f.Add("• Интернет по IP работает, но имена сайтов не разрешаются — проблема с DNS. Попробуйте Cloudflare или Google DNS.");
                        navTo = "dns";
                    }
                    else
                    {
                        var st = await NetTools.PingSeries("1.1.1.1", 10, 1500, 150, null, ct);
                        if (st.Loss >= 10 || st.Jitter > 30)
                            f.Add($"• Соединение нестабильно: потери {st.Loss:0}%, jitter {st.Jitter:0.0} мс. Проверьте Wi-Fi, кабель и загрузку канала.");
                    }
                }
            }
            Ui.SetProgress(HomeProgress, 100);
            report = f.Count == 0 ? null : string.Join("\n", f);
            if (report == null)
                ShowToast(ToastKind.Success, "Проверка завершена", "Проблем в сети не найдено.");
        });

        if (report != null)
        {
            bool go = await ConfirmAsync("Результаты диагностики", report,
                navTo != null ? "Открыть раздел" : "Понятно", navTo != null ? "Закрыть" : null);
            if (go && navTo != null) Navigate(navTo);
        }
    }
}
