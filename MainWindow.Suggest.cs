using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Onefixes;

/// <summary>Результат замера одного пути до сервера.</summary>
public class RouteOption
{
    public string Key = "", Label = "", Sub = "";
    public double Avg = double.NaN, Loss = 100;
    public bool Ok => !double.IsNaN(Avg) && Loss < 100;
    /// <summary>Чем меньше, тем лучше: средний пинг плюс штраф за потери пакетов.</summary>
    public double Score => Avg + Loss * 4;
}

public partial class MainWindow
{
    const string SuggestHint = "Программа измерит пинг до выбранного сервера через каждый доступный путь и покажет их по порядку.";
    string _manualAdapter = "", _manualAutoGw = "";

    void ClearRouteSuggestions()
    {
        RouteSuggest.Children.Clear();
        SuggestNote.Text = SuggestHint;
    }

    void SelectPath(string key)
    {
        foreach (var rb in RoutePaths.Children.OfType<RadioButton>())
            if (rb.Tag is PathChoice p && p.Key == key) { rb.IsChecked = true; return; }
        var found = _paths.FirstOrDefault(p => p.Key == key);
        if (found != null) { _path = found; Store.Settings.RoutePath = key; Store.SaveSettings(); }
    }

    // ================= Подбор маршрутов =================

    async void RouteSuggest_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        var sv = _server;

        // Временные маршруты нельзя прерывать на середине (иначе один может остаться), поэтому «Стоп» тут не показывается.
        await Exclusive("Подбор маршрутов", async ct =>
        {
            SuggestBtn.IsEnabled = false;
            SuggestProgress.Visibility = Visibility.Visible;
            Ui.SetProgress(SuggestProgress, 4);
            try
            {
                SuggestNote.Text = "Определяю адрес сервера…";
                var ip = await NetTools.Resolve(sv.Host, true);
                if (ip == null)
                {
                    SuggestNote.Text = SuggestHint;
                    ShowToast(ToastKind.Error, "Адрес не определяется", $"Не удалось получить IPv4-адрес для {sv.Host}.");
                    return;
                }
                var ips = ip.ToString();

                var ads = await Task.Run(() => NetTools.GetAdapters());
                var cands = ads.Where(a => a.Gateway != null && a.Index > 0).ToList();
                if (cands.Count == 0)
                {
                    SuggestNote.Text = SuggestHint;
                    await InfoAsync("Нет активных адаптеров", "Не найден ни один адаптер со шлюзом, поэтому подбирать маршруты не из чего. Проверьте подключение к сети или включите VPN.");
                    return;
                }
                if (Store.Routes().Any(r => r.Ip == ips))
                {
                    SuggestNote.Text = SuggestHint;
                    await InfoAsync("Сначала снимите текущий маршрут",
                        $"Для {ips} уже проложен маршрут программы, и замер через другие пути был бы искажён. Нажмите «Отключить» (или «Отменить маршруты») и подберите маршруты заново.");
                    return;
                }

                int? cur = await NetTools.RouteInterface(ips);
                var curAd = ads.FirstOrDefault(a => a.Index == cur);
                string curName = curAd?.Name ?? (cur != null ? $"интерфейс {cur}" : "текущий путь");
                var trial = cands.Where(a => cur == null || a.Index != cur).ToList();

                var sys = new RouteOption { Key = "sys", Label = "Системный путь", Sub = $"сейчас через «{curName}», маршрут не меняется" };
                var opts = new List<RouteOption> { sys };
                Ui.SetProgress(SuggestProgress, 10);

                if (trial.Count == 0)
                {
                    SuggestNote.Text = "Других путей нет, замеряю текущий…";
                    var st = await NetTools.PingSeries(ips, 6, 1500, 120, _ => { }, ct);
                    if (st.Received > 0) { sys.Avg = st.Avg; sys.Loss = st.Loss; }
                }
                else
                {
                    int secs = (trial.Count + 1) * 8;
                    if (!await ConfirmAsync("Подобрать маршруты?",
                            $"Программа по очереди (около {secs} с) добавит временные маршруты до сервера через каждый адаптер, измерит пинг и сразу удалит их. " +
                            "Потребуется подтверждение прав администратора. Постоянные маршруты на этом шаге не создаются.",
                            "Подобрать"))
                    {
                        SuggestNote.Text = SuggestHint;
                        return;
                    }

                    SuggestNote.Text = $"Измеряю пинг по {trial.Count + 1} путям, это займёт около {secs} с…";
                    Ui.SetProgress(SuggestProgress, 20);

                    var sb = new StringBuilder($"echo ==BASE& ping -n 6 -w 1500 {ips}");
                    for (int i = 0; i < trial.Count; i++)
                    {
                        var a = trial[i];
                        sb.Append($" & echo ==C{i}& (route add {ips} mask 255.255.255.255 {a.Gateway} metric 1 if {a.Index} >nul && ping -n 6 -w 1500 {ips}) & route delete {ips} mask 255.255.255.255 {a.Gateway} >nul 2>&1");
                    }
                    var res = await Shell.RunAsync(sb.ToString(), Elev.Required);
                    Ui.SetProgress(SuggestProgress, 92);
                    if (!CheckResult(res, "Не удалось выполнить замеры", "Проверьте права администратора и повторите."))
                    {
                        SuggestNote.Text = SuggestHint;
                        return;
                    }

                    var blocks = new Dictionary<string, List<string>>();
                    string key = null;
                    foreach (var line in res.Output.Split('\n'))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("==")) { key = t[2..]; blocks[key] = new List<string>(); }
                        else if (key != null) blocks[key].Add(t);
                    }

                    void Fill(RouteOption o, string k)
                    {
                        if (!blocks.TryGetValue(k, out var b)) return;
                        var r = ParsePing(b);
                        if (r != null && !double.IsNaN(r.Value.avg)) { o.Avg = r.Value.avg; o.Loss = r.Value.loss; }
                    }

                    Fill(sys, "BASE");
                    for (int i = 0; i < trial.Count; i++)
                    {
                        var a = trial[i];
                        var nodes = Store.Settings.RouteNodes.Where(n => n.Adapter == a.Name).Select(n => n.Title).ToList();
                        var o = new RouteOption
                        {
                            Key = "ad:" + a.Name, Label = a.Name,
                            Sub = $"шлюз {a.Gateway}" + (a.Virtual ? " · VPN / виртуальный адаптер" : "") +
                                  (nodes.Count > 0 ? " · узлы: " + string.Join(", ", nodes) : "")
                        };
                        Fill(o, "C" + i);
                        opts.Add(o);
                    }
                }

                var ranked = opts.OrderBy(o => o.Ok ? 0 : 1).ThenBy(o => o.Score).ToList();
                RenderRouteOptions(ranked, sys);
                Ui.SetProgress(SuggestProgress, 100);

                var best = ranked.FirstOrDefault(o => o.Ok);
                if (best == null)
                    SuggestNote.Text = "Сервер не отвечает на ICMP и TCP, сравнить пути по задержке не получилось. Можно выбрать путь вручную в списке ниже.";
                else if (best == sys)
                    SuggestNote.Text = sys.Avg > 0 && trial.Count > 0
                        ? $"Системный путь уже лучший ({sys.Avg:0} мс), менять маршрут не нужно."
                        : $"Доступен один путь: {sys.Avg:0} мс.";
                else if (!sys.Ok)
                    SuggestNote.Text = $"Системный путь не отвечает, а через «{best.Label}» пинг {best.Avg:0} мс.";
                else
                {
                    double gain = sys.Avg - best.Avg;
                    SuggestNote.Text = $"Лучший путь: «{best.Label}», {best.Avg:0} мс против {sys.Avg:0} мс на системном" +
                        (gain >= 3 ? $" (быстрее на {gain:0} мс)." : ". Выигрыш небольшой, маршрут можно не менять.");
                }
            }
            finally
            {
                SuggestBtn.IsEnabled = true;
                SuggestProgress.Visibility = Visibility.Collapsed;
            }
        }, cancelable: false);
    }

    void RenderRouteOptions(List<RouteOption> ranked, RouteOption sys)
    {
        RouteSuggest.Children.Clear();
        var best = ranked.FirstOrDefault(o => o.Ok);
        int rank = 0;
        foreach (var o in ranked)
        {
            bool isBest = o == best;
            if (o.Ok) rank++;

            var badge = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center, Background = isBest ? Ui.Accent : Ui.Line,
                Child = new TextBlock
                {
                    Text = o.Ok ? rank.ToString() : "–", FontWeight = FontWeights.Bold,
                    Foreground = isBest ? Theme.OnAccent : Ui.Muted,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(Ui.T(o.Label, 13, Ui.Text, FontWeights.SemiBold));
            if (isBest)
            {
                var tag = Ui.T("лучший", 10.5, Theme.OnAccent, FontWeights.SemiBold);
                titleRow.Children.Add(new Border
                {
                    Background = Ui.Accent, CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 2),
                    Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = tag
                });
            }
            var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            center.Children.Add(titleRow);
            var sub = Ui.T(o.Sub, 11.5, Ui.Muted, null, true);
            sub.Margin = new Thickness(0, 3, 0, 0);
            center.Children.Add(sub);

            var metrics = new StackPanel { Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, MinWidth = 120 };
            var ping = Ui.T(o.Ok ? $"{o.Avg:0} мс" : "нет ответа", 15, o.Ok ? Ui.PingColor(o.Avg) : Ui.Muted, FontWeights.SemiBold);
            ping.HorizontalAlignment = HorizontalAlignment.Right;
            metrics.Children.Add(ping);
            if (o.Ok)
            {
                var loss = Ui.T($"потери {o.Loss:0}%", 10.5, o.Loss > 0 ? Ui.Warn : Ui.Muted);
                loss.HorizontalAlignment = HorizontalAlignment.Right;
                metrics.Children.Add(loss);
                if (o != sys && sys.Ok)
                {
                    double d = o.Avg - sys.Avg;
                    var delta = Ui.T(Math.Abs(d) < 1 ? "как системный" : d < 0 ? $"быстрее на {-d:0} мс" : $"медленнее на {d:0} мс",
                        10.5, d < -1 ? Ui.Good : d > 1 ? Ui.Warn : Ui.Muted);
                    delta.HorizontalAlignment = HorizontalAlignment.Right;
                    metrics.Children.Add(delta);
                }
            }

            var apply = new Button
            {
                Style = (Style)FindResource(isBest ? "BtnAccent" : "Btn"), Content = "Применить", Tag = o,
                IsEnabled = o.Ok, VerticalAlignment = VerticalAlignment.Center
            };
            apply.Click += RouteOptionApply_Click;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(center, 1); Grid.SetColumn(metrics, 2); Grid.SetColumn(apply, 3);
            grid.Children.Add(badge); grid.Children.Add(center); grid.Children.Add(metrics); grid.Children.Add(apply);

            var card = new Border
            {
                Background = Ui.Surface2, BorderBrush = isBest ? Ui.Accent : Ui.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 8),
                Child = grid
            };
            RouteSuggest.Children.Add(card);
            Ui.FadeIn(card, 220, 8);
        }
    }

    async void RouteOptionApply_Click(object s, RoutedEventArgs e)
    {
        var o = (RouteOption)((FrameworkElement)s).Tag;
        if (!NeedServer()) return;
        SelectPath(o.Key);
        await ApplyServer();
    }

    // ================= Ручной ввод =================

    void BuildManualAdapterChips(List<AdapterInfo> ads)
    {
        ManualAdapters.Children.Clear();
        if (ads.Count == 0)
        {
            ManualAdapters.Children.Add(Ui.T("Нет активных адаптеров со шлюзом.", 12.5, Ui.Muted));
            _manualAdapter = "";
            return;
        }
        if (!ads.Any(a => a.Name == _manualAdapter))
            _manualAdapter = (ads.FirstOrDefault(a => a.Virtual) ?? NetTools.GetPrimary(ads) ?? ads[0]).Name;

        foreach (var a in ads)
        {
            var ad = a;
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "manualad", Content = ad.Name, Tag = ad.Name,
                ToolTip = $"{ad.Description} · шлюз {ad.Gateway}", IsChecked = ad.Name == _manualAdapter
            };
            rb.Checked += (s, e) =>
            {
                _manualAdapter = ad.Name;
                var cur = ManualGateway.Text.Trim();
                // шлюз подставляется сам, пока пользователь не ввёл свой
                if (cur.Length == 0 || cur == _manualAutoGw) { ManualGateway.Text = ad.Gateway; _manualAutoGw = ad.Gateway; }
            };
            ManualAdapters.Children.Add(rb);
        }
        var sel = ads.First(a => a.Name == _manualAdapter);
        var txt = ManualGateway.Text.Trim();
        if (txt.Length == 0 || txt == _manualAutoGw) { ManualGateway.Text = sel.Gateway; _manualAutoGw = sel.Gateway; }
    }

    async void ManualApply_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        var gw = ManualGateway.Text.Trim();
        if (!IPAddress.TryParse(gw, out var gwIp) || gwIp.AddressFamily != AddressFamily.InterNetwork)
        {
            ShowToast(ToastKind.Warning, "Неверный шлюз", "Введите IPv4-адрес шлюза, например 192.168.0.1.");
            return;
        }
        var ad = _routeAdapters.FirstOrDefault(a => a.Name == _manualAdapter);
        if (ad == null)
        {
            ShowToast(ToastKind.Warning, "Выберите адаптер", "Нужен активный адаптер, через который уйдёт трафик.");
            return;
        }
        var path = new PathChoice { Key = "manual", Label = $"Вручную · {gw}", Adapter = ad, Gateway = gw };
        await ApplyServer(path);
    }
}
