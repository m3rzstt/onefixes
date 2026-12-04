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
                UpdateActiveUi();
                ClearRouteSuggestions();
            };
            RiotServers.Children.Add(rb);
        }
        RiotDel.IsEnabled = IsCustom(_server);
        UpdateActiveUi();
        ClearRouteSuggestions();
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
            var act = Store.Settings.Active;
            if (act != null && act.Routed && !left.Any(r => r.Ip == act.Ip))
            {
                Store.Settings.Active = null;
                Store.SaveSettings();
            }
            UpdateActiveUi();
            if (left.Count == 0)
                ShowToast(ToastKind.Success, "Настройки восстановлены", "Исходная конфигурация сети восстановлена.");
            else
                ShowToast(ToastKind.Error, "Часть маршрутов не удалена",
                    $"Не удалось удалить: {string.Join(", ", left.Select(r => r.Ip))}. Проверьте права администратора или удалите их командой route delete.");
        }, cancelable: false);
    }
}
