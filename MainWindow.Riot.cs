using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Onefixes;

public partial class MainWindow
{
    string _game = "VALORANT", _region;
    ServerEntry _server;

    void BuildRiot()
    {
        _game = Store.Settings.LastGame == "LoL" ? "LoL" : "VALORANT";
        if (!string.IsNullOrEmpty(Store.Settings.LastRegion)) _region = Store.Settings.LastRegion;
        RiotGames.Children.Clear();
        foreach (var (id, name) in new[] { ("VALORANT", "VALORANT"), ("LoL", "League of Legends") })
        {
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "riotgame", Content = name, Tag = id, IsChecked = id == _game
            };
            rb.Checked += (s, e) =>
            {
                _game = (string)((FrameworkElement)s).Tag;
                Store.Settings.LastGame = _game;
                Store.SaveSettings();
                _region = null;
                _server = null;
                BuildRegions();
            };
            RiotGames.Children.Add(rb);
        }
        BuildRegions();
    }

    void BuildRegions()
    {
        RiotRegions.Children.Clear();
        var regs = Store.Servers().Where(x => x.Game == _game).Select(x => x.Region).Distinct().ToList();
        if (_region == null || !regs.Contains(_region)) _region = regs.FirstOrDefault();
        foreach (var r in regs)
        {
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "riotreg", Content = r, Tag = r, IsChecked = r == _region
            };
            rb.Checked += (s, e) =>
            {
                _region = (string)((FrameworkElement)s).Tag;
                Store.Settings.LastRegion = _region;
                Store.SaveSettings();
                _server = null;
                BuildServers();
            };
            RiotRegions.Children.Add(rb);
        }
        BuildServers();
    }

    bool IsCustom(ServerEntry s) => s != null &&
        Store.Settings.CustomServers.Any(c => c.Game == s.Game && c.Region == s.Region && c.Host == s.Host);

    void BuildServers()
    {
        RiotServers.Children.Clear();
        var list = Store.Servers().Where(x => x.Game == _game && x.Region == _region).ToList();
        if (_server == null)
            _server = list.FirstOrDefault(x => x.Host == Store.Settings.LastServer);
        if (_server == null || !list.Any(x => x.Host == _server.Host)) _server = list.FirstOrDefault();
        foreach (var sv in list)
        {
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "riotsrv", Content = sv.Name, Tag = sv,
                ToolTip = sv.Host, IsChecked = _server != null && sv.Host == _server.Host
            };
            rb.Checked += (s, e) =>
            {
                _server = (ServerEntry)((FrameworkElement)s).Tag;
                Store.Settings.LastServer = _server.Host;
                Store.Settings.LastRegion = _server.Region;
                Store.SaveSettings();
                RiotDel.IsEnabled = IsCustom(_server);
            };
            RiotServers.Children.Add(rb);
        }
        RiotDel.IsEnabled = IsCustom(_server);
        RiotNote.Text = _server == null
            ? "Для этого региона нет адресов — добавьте свой ниже."
            : $"Адрес: {_server.Host}. " + (_game == "VALORANT" && _server.Host.EndsWith(".amazonaws.com")
                ? "Это точка замера AWS в этом городе: она показывает задержку и маршрут до облачного региона, но не является игровым сервером Riot. Адрес своего матча можно добавить в форме ниже."
                : _game == "LoL"
                    ? "Если имя не разрешается, поправьте список в Настройки → «Редактировать список серверов» или добавьте свой адрес."
                    : "");
    }

    void RiotAdd_Click(object s, RoutedEventArgs e)
    {
        var host = RiotNewHost.Text.Trim();
        if (!NetTools.ValidHost(host))
        {
            ShowToast(ToastKind.Warning, "Неверный адрес", "Введите IP-адрес или имя хоста без пробелов и протокола.");
            return;
        }
        var region = RiotNewRegion.Text.Trim();
        if (region.Length == 0) region = _region ?? "Свои";
        var name = RiotNewName.Text.Trim();
        if (name.Length == 0) name = host;
        Store.Settings.CustomServers.Add(new ServerEntry { Game = _game, Region = region, Name = name, Host = host });
        Store.SaveSettings();
        _region = region;
        _server = null;
        BuildRegions();
        RiotNewHost.Clear(); RiotNewName.Clear();
        ShowToast(ToastKind.Success, "Адрес добавлен", $"Сервер «{name}» добавлен в список.");
    }

    void RiotDel_Click(object s, RoutedEventArgs e)
    {
        if (!IsCustom(_server)) return;
        var sv = _server;
        Store.Settings.CustomServers.RemoveAll(c => c.Game == sv.Game && c.Region == sv.Region && c.Host == sv.Host);
        Store.SaveSettings();
        _server = null;
        BuildRegions();
        ShowToast(ToastKind.Success, "Адрес удалён", $"Сервер «{sv.Name}» удалён из списка.");
    }

    bool NeedServer()
    {
        if (_server != null) return true;
        ShowToast(ToastKind.Warning, "Выберите сервер", "Выберите регион и сервер или добавьте свой адрес.");
        return false;
    }

    // ---------- Проверки ----------

    async void RiotTest_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        await Exclusive("Тест соединения", async ct =>
        {
            RiotResults.Children.Clear();
            Ui.SetProgress(RiotProgress, 0);
            var st = await PingSection(RiotResults, _server.Host, 30, ct, RiotProgress, 0, 100);
            if (st.Received > 0) ShowToast(ToastKind.Success, "Проверка завершена", "Результаты диагностики готовы.");
            else if (!st.Resolved) ShowToast(ToastKind.Error, "Адрес не определяется",
                $"Имя {_server.Host} не разрешается. Проверьте DNS или поправьте адрес в списке серверов.");
            else ShowToast(ToastKind.Warning, "Сервер не отвечает", "Нет ответа ни по ICMP, ни по TCP 443. Проверьте подключение.");
        });
    }

    async void RiotTrace_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        await Exclusive("Трассировка", async ct =>
        {
            RiotResults.Children.Clear();
            Ui.SetProgress(RiotProgress, 0);
            var hops = await TraceSection(RiotResults, _server.Host, ct, RiotProgress, 0, 100);
            if (hops.Count > 0) ShowToast(ToastKind.Success, "Проверка завершена", $"Маршрут построен: {hops.Count} узл.");
            else ShowToast(ToastKind.Warning, "Маршрут не построен", "Проверьте адрес и подключение.");
        });
    }

    async void RiotCheck_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        await Exclusive("Проверка серверов", async ct =>
        {
            RiotResults.Children.Clear();
            Ui.SetProgress(RiotProgress, 5);
            var list = Store.Servers().Where(x => x.Game == _game && x.Region == _region).ToList();
            var inner = Ui.Section(RiotResults, $"Доступность · {_region}", "\uE774");
            inner.Children.Add(Ui.Row(("Сервер", 170, Ui.Muted), ("Адрес", 0, Ui.Muted), ("Состояние", 250, Ui.Muted)));

            var tasks = list.Select(x => CheckServer(x, ct)).ToList();
            int okCount = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var r = await tasks[i];
                string text; var color = Ui.Good;
                if (r.ip == "") { text = "адрес не определяется"; color = Ui.Bad; }
                else if (r.tcp == null && r.icmp == null) { text = $"не отвечает ({r.ip})"; color = Ui.Bad; }
                else
                {
                    okCount++;
                    text = "доступен · " + (r.tcp.HasValue ? $"TCP {r.tcp:0} мс" : "TCP —") +
                           " · " + (r.icmp.HasValue ? $"ICMP {r.icmp:0} мс" : "ICMP закрыт");
                }
                inner.Children.Add(Ui.Row((list[i].Name, 170, null), (list[i].Host, 0, Ui.Muted), (text, 250, color)));
                Ui.SetProgress(RiotProgress, 5 + 95.0 * (i + 1) / list.Count);
            }
            if (okCount > 0) ShowToast(ToastKind.Success, "Проверка завершена", $"Доступно серверов: {okCount} из {list.Count}.");
            else ShowToast(ToastKind.Warning, "Серверы недоступны",
                "Проверьте интернет и DNS. Если имя сервера устарело, поправьте его в списке серверов.");
        });
    }

    async Task<(string ip, double? tcp, double? icmp)> CheckServer(ServerEntry sv, CancellationToken ct)
    {
        var ip = await NetTools.Resolve(sv.Host, true);
        if (ip == null) return ("", null, null);
        var tcp = await NetTools.TcpConnect(ip.ToString(), 443, 2500, ct);
        var icmp = await NetTools.IcmpOnce(ip.ToString(), 1500);
        return (ip.ToString(), tcp, icmp);
    }

    // ---------- Маршрут ----------

    static (double avg, double loss)? ParsePing(IEnumerable<string> lines)
    {
        var l = lines.Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        int idx = l.FindLastIndex(x => Regex.IsMatch(x, @"\d+\s*%"));
        if (idx < 0) return null;
        double loss = double.Parse(Regex.Match(l[idx], @"(\d+)\s*%").Groups[1].Value);
        if (idx + 1 < l.Count)
        {
            var nums = Regex.Matches(l[idx + 1], @"\d+").Select(m => double.Parse(m.Value)).ToList();
            if (nums.Count >= 3) return (nums[2], loss); // минимум, максимум, среднее
        }
        return (double.NaN, loss);
    }

    async void RiotRoute_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        await Exclusive("Настройка маршрута", async ct =>
        {
            var host = _server.Host;
            var ip = await NetTools.Resolve(host, true);
            if (ip == null)
            {
                ShowToast(ToastKind.Error, "Адрес не определяется", "Не удалось получить IPv4-адрес сервера. Проверьте имя или задайте свой адрес.");
                return;
            }
            var ips = ip.ToString();

            var ads = await Task.Run(() => NetTools.GetAdapters());
            var cands = ads.Where(a => a.Gateway != null && a.Index > 0).ToList();
            if (cands.Count < 2)
            {
                await InfoAsync("Для маршрута нет оснований",
                    "Статический маршрут имеет смысл, когда в системе одновременно активны минимум два адаптера со шлюзом (например, Ethernet и Wi-Fi) и трафик идёт не через лучший из них.\n\n" +
                    $"Сейчас такой адаптер один{(cands.Count == 1 ? ": «" + cands[0].Name + "»" : "")}, поэтому добавление маршрута ничего не изменит. Настройки не менялись.");
                return;
            }
            if (Store.Routes().Any(r => r.Ip == ips))
            {
                await InfoAsync("Маршрут уже добавлен",
                    $"Для {ips} уже есть маршрут, добавленный программой. Отмените его кнопкой «Отменить маршруты», если хотите настроить заново.");
                return;
            }

            int? cur = await NetTools.RouteInterface(ips);
            var trial = cands.Where(a => cur == null || a.Index != cur).ToList();
            if (trial.Count == 0)
            {
                await InfoAsync("Для маршрута нет оснований", "Весь трафик к этому серверу уже идёт через единственный подходящий адаптер.");
                return;
            }

            if (!await ConfirmAsync("Измерить пути через адаптеры?",
                    "Чтобы сравнить пути, программа временно (до конца замера, около минуты) добавит маршруты до сервера через каждый адаптер, измерит пинг и сразу удалит их. Для этого потребуется подтверждение прав администратора. Постоянные маршруты на этом шаге не создаются.",
                    "Измерить")) return;

            // Один запрос UAC: базовый замер + замеры через каждого кандидата
            var sb = new StringBuilder($"echo ==BASE& ping -n 6 -w 1500 {ips}");
            for (int i = 0; i < trial.Count; i++)
            {
                var a = trial[i];
                sb.Append($" & echo ==C{i}& (route add {ips} mask 255.255.255.255 {a.Gateway} metric 1 if {a.Index} >nul && ping -n 6 -w 1500 {ips}) & route delete {ips} mask 255.255.255.255 {a.Gateway} >nul 2>&1");
            }
            Ui.SetProgress(RiotProgress, 20);
            var res = await Shell.RunAsync(sb.ToString(), Elev.Required, ct);
            Ui.SetProgress(RiotProgress, 90);
            if (!CheckResult(res, "Не удалось выполнить замеры", "Проверьте права администратора и повторите.")) return;

            var blocks = new Dictionary<string, List<string>>();
            string curKey = null;
            foreach (var line in res.Output.Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith("==")) { curKey = t[2..]; blocks[curKey] = new List<string>(); }
                else if (curKey != null) blocks[curKey].Add(t);
            }
            var baseRes = blocks.ContainsKey("BASE") ? ParsePing(blocks["BASE"]) : null;
            if (baseRes == null || double.IsNaN(baseRes.Value.avg))
            {
                await InfoAsync("Оценить маршрут нельзя",
                    "Сервер не отвечает на ICMP-запросы, поэтому сравнить пути по задержке невозможно. Маршрут не добавлялся — оснований для него нет.");
                return;
            }

            (AdapterInfo ad, double avg, double loss)? best = null;
            for (int i = 0; i < trial.Count; i++)
            {
                if (!blocks.TryGetValue("C" + i, out var b)) continue;
                var r = ParsePing(b);
                if (r == null || double.IsNaN(r.Value.avg)) continue;
                if (best == null || r.Value.avg < best.Value.avg) best = (trial[i], r.Value.avg, r.Value.loss);
            }
            var bs = baseRes.Value;
            string curName = cur != null ? (ads.FirstOrDefault(a => a.Index == cur)?.Name ?? $"интерфейс {cur}") : "текущий путь";

            bool better = best != null && best.Value.avg <= bs.avg * 0.85 && bs.avg - best.Value.avg >= 3
                          && best.Value.loss <= bs.loss;
            if (!better)
            {
                var other = best != null ? $"\nЧерез «{best.Value.ad.Name}»: {best.Value.avg:0} мс, потери {best.Value.loss:0}%." : "";
                await InfoAsync("Для маршрута нет оснований",
                    $"Текущий путь ({curName}): {bs.avg:0} мс, потери {bs.loss:0}%.{other}\n\nАльтернативный путь не даёт заметного выигрыша, поэтому маршрут не добавлялся. Настройки не менялись.");
                return;
            }

            var cand = best.Value;
            var cmd = $"route -p add {ips} mask 255.255.255.255 {cand.ad.Gateway} metric 1 if {cand.ad.Index}";
            var body =
                $"Сервер: {host} ({ips})\n" +
                $"Сейчас ({curName}): {bs.avg:0} мс, потери {bs.loss:0}%\n" +
                $"Через «{cand.ad.Name}» (шлюз {cand.ad.Gateway}): {cand.avg:0} мс, потери {cand.loss:0}%\n\n" +
                $"Команда:\n{cmd}\n\n" +
                "Маршрут постоянный и сохранится после перезагрузки. Его можно отменить кнопкой «Отменить маршруты». " +
                "Замер сделан по ICMP — улучшение пинга в самой игре не гарантируется.";
            if (!await ConfirmAsync("Добавить маршрут?", body, "Добавить маршрут")) return;

            var add = await Shell.RunAsync(cmd, Elev.Required, ct);
            if (!CheckResult(add, "Не удалось добавить маршрут", "Проверьте права администратора и повторите.")) return;

            var routes = Store.Routes();
            routes.Add(new SavedRoute { Host = host, Ip = ips, Gateway = cand.ad.Gateway, IfIndex = cand.ad.Index, Added = DateTime.Now });
            Store.SaveRoutes(routes);
            Ui.SetProgress(RiotProgress, 100);
            ShowToast(ToastKind.Success, "Маршрут добавлен", "Маршрут сохранён. Отменить его можно кнопкой «Отменить маршруты».");
        }, cancelable: false);
    }

    async void RiotUndo_Click(object s, RoutedEventArgs e)
    {
        var routes = Store.Routes();
        if (routes.Count == 0)
        {
            ShowToast(ToastKind.Info, "Нечего отменять", "Программа не добавляла маршрутов.");
            return;
        }
        var list = string.Join("\n", routes.Select(r => $"• {r.Host} ({r.Ip}) через {r.Gateway}"));
        if (!await ConfirmAsync("Отменить маршруты?", "Будут удалены маршруты, добавленные onefixes:\n" + list, "Удалить маршруты")) return;

        await Exclusive("Отмена маршрутов", async ct =>
        {
            var cmd = string.Join(" & ", routes.Select(r =>
                $"(route delete {r.Ip} mask 255.255.255.255 {r.Gateway} || echo FAIL:{r.Ip})"));
            var res = await Shell.RunAsync(cmd, Elev.Required);
            if (res.Cancelled) { CheckResult(res, "", ""); return; }

            var failed = Regex.Matches(res.Output, @"FAIL:(\S+)").Select(m => m.Groups[1].Value).ToHashSet();
            var left = routes.Where(r => failed.Contains(r.Ip)).ToList();
            Store.SaveRoutes(left);
            if (left.Count == 0)
                ShowToast(ToastKind.Success, "Настройки восстановлены", "Исходная конфигурация сети восстановлена.");
            else
                ShowToast(ToastKind.Error, "Часть маршрутов не удалена",
                    $"Не удалось удалить: {string.Join(", ", left.Select(r => r.Ip))}. Проверьте права администратора или удалите их командой route delete.");
        }, cancelable: false);
    }

    // ---------- Ручной маршрут ----------

    AdapterInfo _routeAdapter;

    async Task RefreshRouteAdapters()
    {
        var ads = (await Task.Run(() => NetTools.GetAdapters())).Where(a => a.Gateway != null && a.Index > 0).ToList();
        var keep = _routeAdapter?.Name;
        var sel = ads.FirstOrDefault(a => a.Name == keep) ?? NetTools.GetPrimary(ads) ?? ads.FirstOrDefault();
        RiotRouteAdapters.Children.Clear();
        if (ads.Count == 0)
        {
            RiotRouteAdapters.Children.Add(Ui.T("Нет активных адаптеров со шлюзом.", 12.5, Ui.Muted));
            _routeAdapter = null;
            return;
        }
        foreach (var a in ads)
        {
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "routead", Content = $"{a.Name} · шлюз {a.Gateway}",
                Tag = a, IsChecked = a == sel, ToolTip = a.Description
            };
            rb.Checked += (s, e) => _routeAdapter = (AdapterInfo)((FrameworkElement)s).Tag;
            RiotRouteAdapters.Children.Add(rb);
        }
        _routeAdapter = sel;
    }

    async void RiotManualRoute_Click(object s, RoutedEventArgs e)
    {
        if (!NeedServer()) return;
        await Exclusive("Ручной маршрут", async ct =>
        {
            if (_routeAdapter == null)
            {
                ShowToast(ToastKind.Warning, "Выберите адаптер", "Нет адаптера со шлюзом, через который можно проложить маршрут.");
                return;
            }
            var host = _server.Host;
            var ip = await NetTools.Resolve(host, true);
            if (ip == null)
            {
                ShowToast(ToastKind.Error, "Адрес не определяется", "Не удалось получить IPv4-адрес сервера. Проверьте имя или задайте IP вручную.");
                return;
            }
            var ips = ip.ToString();
            if (Store.Routes().Any(r => r.Ip == ips))
            {
                await InfoAsync("Маршрут уже добавлен",
                    $"Для {ips} уже есть маршрут, добавленный программой. Сначала отмените его кнопкой «Отменить маршруты».");
                return;
            }

            var a = _routeAdapter;
            int? cur = await NetTools.RouteInterface(ips);
            bool same = cur != null && cur == a.Index;
            var cmd = $"route -p add {ips} mask 255.255.255.255 {a.Gateway} metric 1 if {a.Index}";
            var body =
                $"Сервер: {host} ({ips})\n" +
                $"Адаптер: {a.Name}, шлюз {a.Gateway}\n\n" +
                $"Команда:\n{cmd}\n\n" +
                (same ? "Внимание: сейчас трафик к этому адресу уже идёт через выбранный адаптер, поэтому маршрут ничего не изменит.\n\n" : "") +
                "Маршрут постоянный и действует только на этот IP-адрес. У адресов облачных сервисов IP может меняться, а изменение маршрутизации не гарантирует снижения пинга. Отменить маршрут можно кнопкой «Отменить маршруты».";
            if (!await ConfirmAsync("Проложить маршрут?", body, "Добавить маршрут", "Отмена", same)) return;

            var add = await Shell.RunAsync(cmd, Elev.Required, ct);
            if (!CheckResult(add, "Не удалось добавить маршрут", "Проверьте права администратора и повторите.")) return;

            var routes = Store.Routes();
            routes.Add(new SavedRoute { Host = host, Ip = ips, Gateway = a.Gateway, IfIndex = a.Index, Added = DateTime.Now });
            Store.SaveRoutes(routes);
            ShowToast(ToastKind.Success, "Маршрут добавлен", "Маршрут сохранён. Отменить его можно кнопкой «Отменить маршруты».");
        }, cancelable: false);
    }
}
