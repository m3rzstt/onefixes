using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Onefixes;

/// <summary>Вариант пути до сервера: системный, адаптер (в том числе VPN) или узел в городе/стране.</summary>
public class PathChoice
{
    public string Key = "", Label = "", Sub = "", Caption = "";
    public AdapterInfo Adapter;
    public RouteNode Node;
    public string Gateway;        // ручной шлюз; если пусто — шлюз адаптера
    public Func<string> Target;   // что пинговать в реальном времени
    public TextBlock Ping;
}

/// <summary>Строка процесса «Применить»: ожидание → выполнение → готово / предупреждение / ошибка.</summary>
sealed class StepView
{
    readonly System.Windows.Shapes.Ellipse _idle = new() { Width = 7, Height = 7, Fill = Ui.Muted, Opacity = 0.5 };
    readonly System.Windows.Shapes.Ellipse _spin = new()
    {
        Width = 16, Height = 16, Stroke = Ui.Accent, StrokeThickness = 2,
        StrokeDashArray = new DoubleCollection { 6, 16 }, StrokeDashCap = PenLineCap.Round,
        RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(),
        Visibility = Visibility.Collapsed
    };
    readonly TextBlock _icon = Ui.Icon("\uE73E", 12);
    readonly TextBlock _label, _detail;
    public Grid Row { get; } = new() { Margin = new Thickness(0, 4, 0, 4) };

    public StepView(string label)
    {
        Row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        Row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var mark = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        _idle.HorizontalAlignment = HorizontalAlignment.Center; _idle.VerticalAlignment = VerticalAlignment.Center;
        _spin.HorizontalAlignment = HorizontalAlignment.Center; _spin.VerticalAlignment = VerticalAlignment.Center;
        _icon.HorizontalAlignment = HorizontalAlignment.Center; _icon.Visibility = Visibility.Collapsed;
        mark.Children.Add(_idle); mark.Children.Add(_spin); mark.Children.Add(_icon);

        _label = Ui.T(label, 13, Ui.Muted);
        _detail = Ui.T("", 11.5, Ui.Muted, null, true);
        _detail.Margin = new Thickness(0, 2, 0, 0);
        _detail.Visibility = Visibility.Collapsed;
        var txt = new StackPanel();
        txt.Children.Add(_label); txt.Children.Add(_detail);
        Grid.SetColumn(txt, 1);
        Row.Children.Add(mark); Row.Children.Add(txt);
    }

    void SetMark(string glyph, Brush color)
    {
        Ui.Spin(_spin, false);
        _idle.Visibility = Visibility.Collapsed;
        _icon.Text = glyph; _icon.Foreground = color; _icon.Visibility = Visibility.Visible;
    }

    public void Detail(string text)
    {
        _detail.Text = text;
        _detail.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Run(string detail = "")
    {
        _idle.Visibility = Visibility.Collapsed; _icon.Visibility = Visibility.Collapsed;
        Ui.Spin(_spin, true);
        _label.Foreground = Ui.Text;
        Detail(detail);
    }

    public void Ok(string detail = "") { SetMark("\uE73E", Ui.Good); _label.Foreground = Ui.Text; Detail(detail); }
    public void Warn(string detail = "") { SetMark("\uE7BA", Ui.Warn); _label.Foreground = Ui.Text; Detail(detail); }
    public void Fail(string detail = "") { SetMark("\uE711", Ui.Bad); _label.Foreground = Ui.Text; Detail(detail); }
    public void Skip(string detail = "") { Ui.Spin(_spin, false); _idle.Visibility = Visibility.Visible; Detail(detail); }
}

public partial class MainWindow
{
    List<PathChoice> _paths = new();
    PathChoice _path;
    string _nodeAdapter = "";
    List<AdapterInfo> _routeAdapters = new();
    Sparkline _spark;
    int _liveSent, _liveLost;
    bool _liveBusy;
    readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    const string ApplyBusyName = "Смена сервера";

    void InitApplyUi()
    {
        _spark = new Sparkline { Height = 52, Max = 60 };
        ApplySparkHost.Child = _spark;
        _liveTimer.Tick += async (a, b) => await RefreshLive();
        ValidateActive();
        UpdateActiveUi();
    }

    // ================= Пути маршрута =================

    async Task RefreshRoutePaths()
    {
        var ads = (await Task.Run(() => NetTools.GetAdapters())).Where(a => a.Gateway != null && a.Index > 0).ToList();
        _routeAdapters = ads;
        var st = Store.Settings;

        var list = new List<PathChoice>
        {
            new() { Key = "sys", Label = "Системный путь (авто)", Caption = "до сервера",
                    Sub = "Windows сама выбирает адаптер, маршрут не меняется",
                    Target = () => _server?.Host }
        };
        foreach (var a in ads)
        {
            var gw = a.Gateway;
            list.Add(new PathChoice
            {
                Key = "ad:" + a.Name, Label = a.Name, Adapter = a, Caption = "до шлюза",
                Sub = $"шлюз {a.Gateway}" + (a.Virtual ? " · VPN / виртуальный адаптер" : ""),
                Target = () => gw
            });
        }
        foreach (var n in st.RouteNodes)
        {
            var node = n;
            var a = ads.FirstOrDefault(x => x.Name == node.Adapter);
            list.Add(new PathChoice
            {
                Key = "node:" + node.Id, Label = node.Title, Node = node, Adapter = a, Caption = "до узла",
                Sub = $"узел {node.Host} · через «{node.Adapter}»" + (a == null ? " · адаптер не подключён" : ""),
                Target = () => node.Host
            });
        }

        _paths = list;
        _path = list.FirstOrDefault(p => p.Key == st.RoutePath) ?? list[0];
        BuildPathRows();
        BuildNodeAdapterChips(ads);
        BuildManualAdapterChips(ads);
    }

    void BuildPathRows()
    {
        RoutePaths.Children.Clear();
        foreach (var p in _paths)
        {
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Ui.T(p.Label, 13, Ui.Text, FontWeights.SemiBold));
            var sub = Ui.T(p.Sub, 11.5, Ui.Muted, null, true);
            sub.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(sub);

            p.Ping = Ui.T("…", 14, Ui.Muted, FontWeights.SemiBold);
            p.Ping.HorizontalAlignment = HorizontalAlignment.Right;
            var cap = Ui.T(p.Caption, 10.5, Ui.Muted);
            cap.HorizontalAlignment = HorizontalAlignment.Right;
            var right = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MinWidth = 86 };
            right.Children.Add(p.Ping); right.Children.Add(cap);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(right, 1);
            grid.Children.Add(left); grid.Children.Add(right);

            if (p.Node != null)
            {
                var del = new Button
                {
                    Style = (Style)FindResource("IconBtn"), Content = "\uE74D", ToolTip = "Удалить узел",
                    Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(9), VerticalAlignment = VerticalAlignment.Center,
                    Tag = p.Node.Id
                };
                del.Click += NodeDel_Click;
                Grid.SetColumn(del, 2);
                grid.Children.Add(del);
            }

            var rb = new RadioButton
            {
                Style = (Style)FindResource("ChoiceCard"), GroupName = "routepath", Content = grid, Tag = p,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8),
                IsChecked = p == _path
            };
            rb.Checked += (s, e) =>
            {
                _path = (PathChoice)((FrameworkElement)s).Tag;
                Store.Settings.RoutePath = _path.Key;
                Store.SaveSettings();
            };
            RoutePaths.Children.Add(rb);
        }
    }

    void BuildNodeAdapterChips(List<AdapterInfo> ads)
    {
        NodeAdapters.Children.Clear();
        if (ads.Count == 0)
        {
            NodeAdapters.Children.Add(Ui.T("Нет активных адаптеров со шлюзом.", 12.5, Ui.Muted));
            _nodeAdapter = "";
            return;
        }
        if (!ads.Any(a => a.Name == _nodeAdapter))
            _nodeAdapter = (ads.FirstOrDefault(a => a.Virtual) ?? NetTools.GetPrimary(ads) ?? ads[0]).Name;
        foreach (var a in ads)
        {
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "nodead", Content = a.Name, Tag = a.Name,
                ToolTip = a.Description, IsChecked = a.Name == _nodeAdapter
            };
            rb.Checked += (s, e) => _nodeAdapter = (string)((FrameworkElement)s).Tag;
            NodeAdapters.Children.Add(rb);
        }
    }

    async void NodeAdd_Click(object s, RoutedEventArgs e)
    {
        var country = NodeCountry.Text.Trim();
        var city = NodeCity.Text.Trim();
        var host = NodeHost.Text.Trim();
        if (country.Length == 0 && city.Length == 0)
        {
            ShowToast(ToastKind.Warning, "Укажите город или страну", "Например: Германия и Франкфурт.");
            return;
        }
        if (!NetTools.ValidHost(host))
        {
            ShowToast(ToastKind.Warning, "Неверный адрес узла", "Введите IP-адрес или имя хоста без пробелов и протокола.");
            return;
        }
        if (string.IsNullOrEmpty(_nodeAdapter))
        {
            ShowToast(ToastKind.Warning, "Выберите адаптер", "Нужен активный адаптер со шлюзом, через который идёт трафик на этот узел.");
            return;
        }
        var node = new RouteNode { Country = country, City = city, Host = host, Adapter = _nodeAdapter };
        Store.Settings.RouteNodes.Add(node);
        Store.Settings.RoutePath = "node:" + node.Id;
        Store.SaveSettings();
        NodeCountry.Clear(); NodeCity.Clear(); NodeHost.Clear();
        await RefreshRoutePaths();
        ShowToast(ToastKind.Success, "Узел добавлен", $"«{node.Title}» добавлен в список путей и выбран.");
        _ = RefreshLive();
    }

    async void NodeDel_Click(object s, RoutedEventArgs e)
    {
        var id = (string)((FrameworkElement)s).Tag;
        var node = Store.Settings.RouteNodes.FirstOrDefault(n => n.Id == id);
        if (node == null) return;
        Store.Settings.RouteNodes.Remove(node);
        if (Store.Settings.RoutePath == "node:" + id) Store.Settings.RoutePath = "sys";
        Store.SaveSettings();
        await RefreshRoutePaths();
        ShowToast(ToastKind.Success, "Узел удалён", $"«{node.Title}» убран из списка.");
    }

    // ================= Пинг в реальном времени =================

    void SyncLive(string page)
    {
        if (page == "riot") { _liveTimer.Start(); _ = RefreshLive(); }
        else _liveTimer.Stop();
    }

    async Task RefreshLive()
    {
        if (_liveBusy || _busy || _current != "riot") return;
        _liveBusy = true;
        try
        {
            var tasks = _paths.Where(p => p.Target != null).Select(PingPath).ToList();
            var act = Store.Settings.Active;
            if (act != null) tasks.Add(PingActive(act));
            await Task.WhenAll(tasks);
        }
        catch { }
        finally { _liveBusy = false; }
    }

    async Task PingPath(PathChoice p)
    {
        var host = p.Target();
        if (string.IsNullOrWhiteSpace(host))
        {
            if (p.Ping != null) { p.Ping.Text = "—"; p.Ping.Foreground = Ui.Muted; }
            return;
        }
        var ms = await NetTools.Probe(host, 1000);
        if (p.Ping == null || _current != "riot") return;
        p.Ping.Text = ms.HasValue ? $"{ms.Value:0} мс" : "нет ответа";
        p.Ping.Foreground = ms.HasValue ? Ui.PingColor(ms.Value) : Ui.Muted;
    }

    async Task PingActive(ActiveConn a)
    {
        var ms = await NetTools.Probe(a.Ip, 1200);
        if (Store.Settings.Active != a || _current != "riot") return;
        _liveSent++;
        if (!ms.HasValue) _liveLost++;
        _spark?.Add(ms);
        ApplyLivePing.Text = ms.HasValue ? $"{ms.Value:0} мс" : "нет ответа";
        ApplyLivePing.Foreground = ms.HasValue ? Ui.PingColor(ms.Value) : Ui.Bad;
        double loss = _liveSent == 0 ? 0 : 100.0 * _liveLost / _liveSent;
        ApplyLiveSub.Text = $"потери {loss:0}% · замеров {_liveSent}";
    }

    // ================= Состояние подключения =================

    /// <summary>Если маршрут, добавленный через «Применить», удалён вручную — состояние сбрасывается.</summary>
    void ValidateActive()
    {
        var a = Store.Settings.Active;
        if (a != null && a.Routed && !Store.Routes().Any(r => r.Ip == a.Ip))
        {
            Store.Settings.Active = null;
            Store.SaveSettings();
        }
    }

    void UpdateActiveUi()
    {
        if (_busy && _busyName == ApplyBusyName) return;
        var a = Store.Settings.Active;
        if (a == null)
        {
            ApplyTitle.Text = "Подключение к серверу";
            ApplyStatus.Text = _server == null
                ? "Выберите сервер и нажмите «Применить»."
                : $"Выбрано: {_server.Name} · {_server.Host}. Нажмите «Применить», чтобы переключиться на этот сервер.";
            ApplyOffBtn.Visibility = Visibility.Collapsed;
            ApplyLive.Visibility = Visibility.Collapsed;
            return;
        }
        ApplyTitle.Text = $"Подключено: {a.Name}";
        ApplyStatus.Text = $"{a.Host} ({a.Ip}) · " +
            (a.Routed ? $"маршрут через «{a.Via}»" : a.Via == "системный путь" ? "системный путь" : $"трафик уже идёт через «{a.Via}»") +
            $" · с {a.Since:HH:mm}";
        ApplyOffBtn.Visibility = Visibility.Visible;
        ApplyLive.Visibility = Visibility.Visible;
    }

    // ================= Применить сервер =================

    async void RiotApply_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        await ApplyServer();
    }

    StepView AddStep(string label)
    {
        var v = new StepView(label);
        ApplySteps.Children.Add(v.Row);
        Ui.FadeIn(v.Row, 180, 6);
        return v;
    }

    static string IfName(List<AdapterInfo> ads, int? idx) =>
        idx == null ? "—" : ads.FirstOrDefault(a => a.Index == idx)?.Name ?? $"интерфейс {idx}";

    async Task ApplyServer(PathChoice custom = null)
    {
        var sv = _server;
        var path = custom ?? _path ?? _paths.FirstOrDefault();
        if (path == null)
        {
            ShowToast(ToastKind.Warning, "Выберите путь", "Список путей ещё не загружен — повторите через секунду.");
            return;
        }

        bool started = false, applied = false;
        ApplyBtn.IsEnabled = false;
        ApplyOffBtn.IsEnabled = false;
        await Exclusive(ApplyBusyName, async ct =>
        {
            started = true;
            ApplySteps.Children.Clear();
            ApplyLive.Visibility = Visibility.Collapsed;
            ApplyProgress.Visibility = Visibility.Visible;
            Ui.SetProgress(ApplyProgress, 0);
            ApplyTitle.Text = $"Смена сервера: {sv.Name}";
            ApplyStatus.Text = $"{sv.Host} · путь: {path.Label}";

            // 1. Адрес сервера
            var s1 = AddStep("Определение адреса сервера");
            s1.Run();
            var ip = await NetTools.Resolve(sv.Host, true);
            if (ip == null)
            {
                s1.Fail("имя не разрешается — проверьте DNS или поправьте адрес");
                ShowToast(ToastKind.Error, "Адрес не определяется", $"Не удалось получить IPv4-адрес для {sv.Host}.");
                return;
            }
            var ips = ip.ToString();
            s1.Ok(ips);
            Ui.SetProgress(ApplyProgress, 12);

            // 2. Замер текущего пути
            var s2 = AddStep("Замер текущего пути");
            s2.Run();
            int n = 0;
            var before = await NetTools.PingSeries(ips, 6, 1500, 120, _ =>
            {
                n++;
                s2.Detail($"замер {n} из 6");
                Ui.SetProgress(ApplyProgress, 12 + n * 3);
            }, ct);
            if (before.Received > 0) s2.Ok($"{before.Avg:0} мс · потери {before.Loss:0}% · jitter {before.Jitter:0.0} мс");
            else s2.Warn("нет ответа по ICMP и TCP 443 — сравнить пинг до и после не получится");
            Ui.SetProgress(ApplyProgress, 32);

            // 3. План маршрута
            var s3 = AddStep("Подготовка маршрута");
            s3.Run();
            var adsNow = await Task.Run(() => NetTools.GetAdapters());
            bool wantRoute = path.Key != "sys";
            AdapterInfo ad = null;
            string gw = null;   // следующий узел: ручной шлюз или шлюз адаптера
            if (wantRoute)
            {
                var adName = path.Adapter?.Name ?? path.Node?.Adapter;
                ad = adsNow.FirstOrDefault(a => a.Name == adName && a.Gateway != null && a.Index > 0);
                if (ad == null)
                {
                    s3.Fail($"адаптер «{adName}» не подключён или не имеет шлюза — включите его (например, VPN) и повторите");
                        ShowToast(ToastKind.Warning, "Путь недоступен", $"Адаптер «{adName}» сейчас не активен.");
                    return;
                }
                gw = string.IsNullOrWhiteSpace(path.Gateway) ? ad.Gateway : path.Gateway.Trim();
            }

            var allRoutes = Store.Routes();
            var oldApplied = allRoutes.Where(r => r.Applied).ToList();
            var sameOld = oldApplied.FirstOrDefault(r => r.Ip == ips);
            int? curIf = await NetTools.RouteInterface(ips);
            bool alreadyThere = wantRoute && sameOld != null && sameOld.Gateway == gw && sameOld.IfIndex == ad.Index;
            bool nativeSame = wantRoute && string.IsNullOrWhiteSpace(path.Gateway) && sameOld == null && curIf != null && curIf == ad.Index;
            bool addRoute = wantRoute && !alreadyThere && !nativeSame;

            var cmds = new List<string>();
            foreach (var r in oldApplied.Where(r => !(alreadyThere && r.Ip == ips)))
                cmds.Add($"(route delete {r.Ip} mask 255.255.255.255 {r.Gateway} >nul 2>&1)");
            if (addRoute)
                cmds.Add($"route -p add {ips} mask 255.255.255.255 {gw} metric 1 if {ad.Index}");
            else if (cmds.Count > 0)
                cmds.Add("ver >nul");   // удаление уже снятого маршрута не должно считаться ошибкой

            string plan =
                addRoute ? $"route -p add {ips} … через «{ad.Name}» (шлюз {gw})" +
                           (oldApplied.Count > 0 ? "; прежний маршрут будет заменён" : "")
                : alreadyThere ? $"маршрут через «{ad.Name}» уже проложен"
                : nativeSame ? $"трафик и так идёт через «{ad.Name}» — отдельный маршрут не нужен"
                : oldApplied.Count > 0 ? "системный путь: прежний маршрут будет снят"
                : "системный путь: маршрут не меняется";
            s3.Ok(plan);
            Ui.SetProgress(ApplyProgress, 45);

            // 4. Прокладка / снятие маршрута
            var s4 = AddStep(addRoute ? "Прокладка маршрута" : oldApplied.Count > 0 && !alreadyThere ? "Снятие прежнего маршрута" : "Изменение маршрута");
            if (cmds.Count == 0) s4.Skip("не требуется");
            else
            {
                s4.Run("Windows запросит подтверждение прав администратора");
                var res = await Shell.RunAsync(string.Join(" & ", cmds), Elev.Required);   // без токена отмены: прерывать изменение маршрутов на середине нельзя
                if (res.Cancelled)
                {
                    s4.Fail("запрос прав администратора отклонён — маршрут не изменён");
                        CheckResult(res, "", "");
                    return;
                }
                if (res.ExitCode != 0)
                {
                    var o = (res.Output ?? "").Trim();
                    s4.Fail(o.Length > 0 ? (o.Length > 140 ? o[..140] + "…" : o) : "команда route завершилась с ошибкой");
                        // прежние маршруты могли быть уже сняты — состояние сбрасываем, чтобы не показывать неверное
                    Store.SaveRoutes(Store.Routes().Where(r => !r.Applied).ToList());
                    Store.Settings.Active = null;
                    Store.SaveSettings();
                    CheckResult(res, "Не удалось проложить маршрут", "Проверьте права администратора и повторите.");
                    return;
                }
                s4.Ok("готово");

                var routes = Store.Routes();
                routes.RemoveAll(r => r.Applied && !(alreadyThere && r.Ip == ips));
                if (addRoute)
                    routes.Add(new SavedRoute { Host = sv.Host, Ip = ips, Gateway = gw, IfIndex = ad.Index, Added = DateTime.Now, Applied = true });
                Store.SaveRoutes(routes);
            }
            Ui.SetProgress(ApplyProgress, 62);

            // 5. Проверка
            var s5 = AddStep("Проверка маршрута");
            s5.Run();
            var nowIf = await NetTools.RouteInterface(ips);
            var nowAds = await Task.Run(() => NetTools.GetAdapters());
            if (!wantRoute) s5.Ok($"трафик идёт через «{IfName(nowAds, nowIf)}»");
            else if (nowIf == ad.Index) s5.Ok($"Windows направляет трафик через «{ad.Name}»");
            else if (nowIf == null) s5.Warn("не удалось проверить, через какой интерфейс идёт трафик");
            else s5.Warn($"Windows всё ещё выбирает интерфейс «{IfName(nowAds, nowIf)}» — у него приоритетнее маршрут");
            Ui.SetProgress(ApplyProgress, 72);

            // 6. Новый замер
            PingStats after = before;
            bool changed = cmds.Count > 0;
            var s6 = AddStep("Замер нового пути");
            if (!changed) s6.Skip("путь не менялся — действует замер выше");
            else
            {
                s6.Run();
                int m = 0;
                after = await NetTools.PingSeries(ips, 6, 1500, 120, _ =>
                {
                    m++;
                    s6.Detail($"замер {m} из 6");
                    Ui.SetProgress(ApplyProgress, 72 + m * 4);
                }, ct);
                if (after.Received == 0) s6.Warn("нет ответа — проверьте, что выбранный путь ведёт в интернет");
                else if (before.Received > 0)
                {
                    double d = after.Avg - before.Avg;
                    string cmp = Math.Abs(d) < 1 ? "без изменений" : d < 0 ? $"быстрее на {-d:0} мс" : $"медленнее на {d:0} мс";
                    s6.Ok($"{after.Avg:0} мс · потери {after.Loss:0}% · было {before.Avg:0} мс ({cmp})");
                }
                else s6.Ok($"{after.Avg:0} мс · потери {after.Loss:0}%");
            }
            Ui.SetProgress(ApplyProgress, 100);

            // Итог
            Store.Settings.Active = new ActiveConn
            {
                Game = _game, Name = sv.Name, Host = sv.Host, Ip = ips,
                Via = wantRoute ? (string.IsNullOrWhiteSpace(path.Gateway) ? ad.Name : $"{ad.Name}, шлюз {gw}") : "системный путь", Gateway = gw ?? "",
                Routed = addRoute || alreadyThere, Since = DateTime.Now
            };
            Store.SaveSettings();
            _liveSent = 0; _liveLost = 0;
            _spark?.Clear();

            string tail = addRoute || alreadyThere ? $"маршрут через «{ad.Name}»" : "без изменения маршрута";
            applied = true;
            if (after.Received > 0)
                ShowToast(ToastKind.Success, $"Сервер применён: {sv.Name}", $"Пинг {after.Avg:0} мс, {tail}.");
            else
                ShowToast(ToastKind.Warning, $"Сервер применён: {sv.Name}", $"Но он не отвечает на пинг ({tail}).");
        });

        ApplyBtn.IsEnabled = true;
        ApplyOffBtn.IsEnabled = true;
        UpdateActiveUi();
        if (started && !applied && Store.Settings.Active == null)
        {
            ApplyTitle.Text = "Сервер не применён";
            ApplyStatus.Text = "Смотрите шаги ниже: там указано, на каком этапе остановилась смена сервера.";
        }
        _ = RefreshLive();
    }

    // ================= Отключить =================

    async void RiotDisconnect_Click(object s, RoutedEventArgs e)
    {
        var a = Store.Settings.Active;
        if (a == null) return;

        if (!a.Routed)
        {
            Store.Settings.Active = null;
            Store.SaveSettings();
            UpdateActiveUi();
            ShowToast(ToastKind.Success, "Отключено", "Маршрут не менялся, трафик идёт как обычно.");
            return;
        }

        await Exclusive("Отключение", async ct =>
        {
            var routes = Store.Routes().Where(r => r.Applied || r.Ip == a.Ip).ToList();
            if (routes.Count == 0) routes.Add(new SavedRoute { Ip = a.Ip, Gateway = a.Gateway });
            var cmd = string.Join(" & ", routes.Select(r => $"(route delete {r.Ip} mask 255.255.255.255 {r.Gateway} >nul 2>&1)")) + " & ver >nul";
            var res = await Shell.RunAsync(cmd, Elev.Required, ct);
            if (!CheckResult(res, "Не удалось снять маршрут", "Проверьте права администратора и повторите.")) return;

            var ips = routes.Select(r => r.Ip).ToHashSet();
            Store.SaveRoutes(Store.Routes().Where(r => !(r.Applied || ips.Contains(r.Ip))).ToList());
            Store.Settings.Active = null;
            Store.SaveSettings();
            ShowToast(ToastKind.Success, "Отключено", "Маршрут снят, трафик идёт системным путём.");
        }, cancelable: false);
        UpdateActiveUi();
    }
}
