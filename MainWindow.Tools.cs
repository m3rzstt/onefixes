using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Onefixes;

public partial class MainWindow
{
    AdapterInfo _toolsAdapter;

    // ---------- Адаптеры ----------

    async Task RefreshTools()
    {
        var ads = await Task.Run(() => NetTools.GetAdapters(true));
        var keep = _toolsAdapter?.Name;
        var sel = ads.FirstOrDefault(a => a.Name == keep) ?? NetTools.GetPrimary(ads.Where(a => a.Up).ToList()) ?? ads.FirstOrDefault();

        ToolsAdapters.Children.Clear();
        foreach (var a in ads)
        {
            var rb = new RadioButton
            {
                Style = ChipStyle, GroupName = "toolsad", Content = a.Name + (a.Up ? "" : " (отключён)"),
                Tag = a, IsChecked = a == sel, ToolTip = a.Description
            };
            rb.Checked += (s, e) =>
            {
                _toolsAdapter = (AdapterInfo)((FrameworkElement)s).Tag;
                ShowAdapterInfo(_toolsAdapter);
            };
            ToolsAdapters.Children.Add(rb);
        }
        _toolsAdapter = sel;
        ShowAdapterInfo(sel);
    }

    void ShowAdapterInfo(AdapterInfo a)
    {
        ToolsInfo.Children.Clear();
        if (a == null)
        {
            ToolsInfo.Children.Add(Ui.T("Сетевые адаптеры не найдены.", 13, Ui.Muted));
            return;
        }
        void Add(string k, string v) =>
            ToolsInfo.Children.Add(Ui.Row((k, 150, Ui.Muted), (string.IsNullOrWhiteSpace(v) ? "—" : v, 0, null)));
        Add("Имя", a.Name);
        Add("Описание", a.Description);
        Add("Тип", a.Type);
        Add("Состояние", a.Up ? "подключён" : "отключён");
        Add("MAC-адрес", a.Mac);
        Add("Скорость", a.SpeedMbps > 0 ? $"{a.SpeedMbps} Мбит/с" : "");
        Add("IPv4", a.IPv4);
        Add("IPv6", a.IPv6);
        Add("Шлюз", a.Gateway);
        Add("DHCP", a.Dhcp ? "включён" : "выключен");
        Add("DNS (IPv4)", string.Join(", ", a.Dns4));
        Add("DNS (IPv6)", string.Join(", ", a.Dns6));
    }

    // ---------- Действия ----------

    async void ToolsRestart_Click(object s, RoutedEventArgs e)
    {
        if (_toolsAdapter == null) { ShowToast(ToastKind.Warning, "Выберите адаптер", "Сначала выберите сетевой адаптер."); return; }
        var name = _toolsAdapter.Name;
        if (!await ConfirmAsync("Перезапустить адаптер?",
                $"Адаптер «{name}» будет отключён и включён заново. Соединение прервётся на несколько секунд, загрузки и онлайн-игры могут отключиться.",
                "Перезапустить", "Отмена", true)) return;

        await Exclusive("Перезапуск адаптера", async ct =>
        {
            var r = await Shell.RunAsync(
                $"netsh interface set interface name=\"{name}\" admin=disabled && netsh interface set interface name=\"{name}\" admin=enabled",
                Elev.Required);
            if (!CheckResult(r, "Не удалось перезапустить адаптер", "Проверьте права администратора и имя адаптера.")) return;

            bool up = false;
            for (int i = 0; i < 20 && !up; i++)
            {
                await Task.Delay(1000);
                var a = (await Task.Run(() => NetTools.GetAdapters(true))).FirstOrDefault(x => x.Name == name);
                up = a != null && a.Up;
            }
            await RefreshTools();
            _ = RefreshStatus();
            if (up) ShowToast(ToastKind.Success, "Адаптер перезапущен", "Подключение восстановлено.");
            else ShowToast(ToastKind.Warning, "Адаптер включён, но не подключился",
                "Подождите несколько секунд и проверьте кабель или Wi-Fi.");
        }, cancelable: false);
    }

    void ToolsSettings_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:network") { UseShellExecute = true });
            ShowToast(ToastKind.Info, "Настройки открыты", "Сетевые параметры Windows открыты в отдельном окне.");
        }
        catch (Exception ex)
        {
            ShowToast(ToastKind.Error, "Не удалось открыть настройки", ex.Message + " Откройте «Параметры → Сеть и Интернет» вручную.");
        }
    }

    async void ToolsDnsCheck_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Проверка DNS-серверов", async ct =>
        {
            ToolsResults.Children.Clear();
            Ui.SetProgress(ToolsProgress, 0);
            var inner = Ui.Section(ToolsResults, "Доступность DNS-серверов", "\uE774");
            inner.Children.Add(Ui.Row(("Сервер", 200, Ui.Muted), ("Пинг", 100, Ui.Muted), ("DNS-запрос", 0, Ui.Muted)));
            var servers = new (string name, string ip)[]
            {
                ("Cloudflare", "1.1.1.1"), ("Cloudflare", "1.0.0.1"), ("Google", "8.8.8.8"), ("Google", "8.8.4.4"),
                ("Quad9", "9.9.9.9"), ("Quad9", "149.112.112.112"), ("OpenDNS", "208.67.222.222"), ("AdGuard", "94.140.14.14")
            };
            var tasks = servers.Select(x => Task.WhenAll(
                NetTools.IcmpOnce(x.ip, 1500), NetTools.DnsQuery(x.ip, "example.com", 2000))).ToList();
            int ok = 0;
            for (int i = 0; i < servers.Length; i++)
            {
                var r = await tasks[i];
                var ping = r[0]; var q = r[1];
                if (q.HasValue) ok++;
                inner.Children.Add(Ui.Row(($"{servers[i].name} · {servers[i].ip}", 200, null),
                    (ping.HasValue ? $"{ping:0} мс" : "—", 100, ping.HasValue ? Ui.PingColor(ping.Value) : Ui.Muted),
                    (q.HasValue ? $"отвечает · {q:0} мс" : "не отвечает", 0, q.HasValue ? Ui.Good : Ui.Bad)));
                Ui.SetProgress(ToolsProgress, 100.0 * (i + 1) / servers.Length);
            }
            if (ok > 0) ShowToast(ToastKind.Success, "Проверка завершена", $"DNS-серверов отвечает: {ok} из {servers.Length}.");
            else ShowToast(ToastKind.Warning, "DNS-серверы недоступны",
                "Ни один сервер не ответил по UDP/53. Возможно, нет интернета или порт 53 блокируется.");
        });
    }

    async void ToolsGames_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Проверка игровых сервисов", async ct =>
        {
            ToolsResults.Children.Clear();
            Ui.SetProgress(ToolsProgress, 0);
            var inner = Ui.Section(ToolsResults, "Игровые сервисы (TCP 443)", "\uE701");
            inner.Children.Add(Ui.Row(("Сервис", 200, Ui.Muted), ("Адрес", 0, Ui.Muted), ("Состояние", 160, Ui.Muted)));
            var list = new (string name, string host)[]
            {
                ("Riot Games", "auth.riotgames.com"), ("Steam", "store.steampowered.com"),
                ("Epic Games", "www.epicgames.com"), ("Battle.net", "eu.battle.net"), ("Discord", "discord.com")
            };
            var tasks = list.Select(x => NetTools.TcpConnect(x.host, 443, 3000, ct)).ToList();
            int ok = 0;
            for (int i = 0; i < list.Length; i++)
            {
                var ms = await tasks[i];
                if (ms.HasValue) ok++;
                inner.Children.Add(Ui.Row((list[i].name, 200, null), (list[i].host, 0, Ui.Muted),
                    (ms.HasValue ? $"доступен · {ms:0} мс" : "недоступен", 160, ms.HasValue ? Ui.Good : Ui.Bad)));
                Ui.SetProgress(ToolsProgress, 100.0 * (i + 1) / list.Length);
            }
            if (ok == list.Length) ShowToast(ToastKind.Success, "Проверка завершена", "Все игровые сервисы доступны.");
            else if (ok > 0) ShowToast(ToastKind.Warning, "Проверка завершена", $"Доступно сервисов: {ok} из {list.Length}. Недоступные могут быть заблокированы провайдером.");
            else ShowToast(ToastKind.Error, "Сервисы недоступны", "Проверьте интернет и DNS (раздел «Проверка»).");
        });
    }

    async void ToolsReport_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Создание отчёта", async ct =>
        {
            Ui.SetProgress(ToolsProgress, 5);
            var sb = new StringBuilder();
            sb.AppendLine("onefixes — отчёт о состоянии сети");
            sb.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Права администратора: " + (Shell.IsAdmin ? "да" : "нет"));
            sb.AppendLine(Environment.OSVersion.VersionString);
            sb.AppendLine();

            var ads = await Task.Run(() => NetTools.GetAdapters(true));
            sb.AppendLine("== Адаптеры ==");
            foreach (var a in ads)
            {
                sb.AppendLine($"[{(a.Up ? "up" : "down")}] {a.Name} — {a.Description}");
                sb.AppendLine($"    тип {a.Type}, MAC {a.Mac}, скорость {(a.SpeedMbps > 0 ? a.SpeedMbps + " Мбит/с" : "—")}");
                sb.AppendLine($"    IPv4 {a.IPv4 ?? "—"}, IPv6 {a.IPv6 ?? "—"}, шлюз {a.Gateway ?? "—"}, DHCP {(a.Dhcp ? "да" : "нет")}");
                sb.AppendLine($"    DNS IPv4: {(a.Dns4.Count > 0 ? string.Join(", ", a.Dns4) : "—")} ({(a.Static4 ? "вручную" : "авто")})");
                sb.AppendLine($"    DNS IPv6: {(a.Dns6.Count > 0 ? string.Join(", ", a.Dns6) : "—")} ({(a.Static6 ? "вручную" : "авто")})");
            }
            Ui.SetProgress(ToolsProgress, 25);

            var targets = new List<string> { "1.1.1.1", "8.8.8.8", "9.9.9.9" };
            if (!targets.Contains(Store.Settings.PingTarget)) targets.Add(Store.Settings.PingTarget);
            var p = NetTools.GetPrimary(ads.Where(a => a.Up).ToList());
            var pingTasks = targets.Select(t => NetTools.PingSeries(t, 8, 1500, 150, null, ct)).ToList();
            Task<PingStats> gwTask = p?.Gateway != null ? NetTools.PingSeries(p.Gateway, 6, 1000, 150, null, ct) : null;

            sb.AppendLine();
            sb.AppendLine("== Пинг ==");
            for (int i = 0; i < targets.Count; i++)
            {
                var st = await pingTasks[i];
                sb.AppendLine(!st.Resolved ? $"{targets[i]}: адрес не определён"
                    : st.Received == 0 ? $"{targets[i]}: нет ответа (потери 100%)"
                    : $"{targets[i]}: {st.Avg:0.#} мс (мин {st.Min:0.#}, макс {st.Max:0.#}), потери {st.Loss:0.#}%, jitter {st.Jitter:0.0} мс [{st.Mode}]");
            }
            if (gwTask != null)
            {
                var g = await gwTask;
                sb.AppendLine(g.Received == 0 ? $"Шлюз {p.Gateway}: не отвечает"
                    : $"Шлюз {p.Gateway}: {g.Avg:0.#} мс, потери {g.Loss:0.#}%");
            }
            else sb.AppendLine("Шлюз: не найден");
            Ui.SetProgress(ToolsProgress, 70);

            sb.AppendLine();
            sb.AppendLine("== DNS-разрешение ==");
            foreach (var d in new[] { "google.com", "cloudflare.com", "riotgames.com" })
            {
                ct.ThrowIfCancellationRequested();
                var sw = Stopwatch.StartNew();
                var ip = await NetTools.Resolve(d, true);
                sw.Stop();
                sb.AppendLine(ip != null ? $"{d}: {ip} ({sw.Elapsed.TotalMilliseconds:0} мс)" : $"{d}: не разрешён");
            }
            Ui.SetProgress(ToolsProgress, 90);

            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                $"onefixes-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            try
            {
                await File.WriteAllTextAsync(path, sb.ToString(), new UTF8Encoding(true), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ShowToast(ToastKind.Error, "Не удалось сохранить отчёт", ex.Message + " Проверьте доступ к папке «Документы».");
                return;
            }
            Ui.SetProgress(ToolsProgress, 100);
            try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
            ShowToast(ToastKind.Success, "Отчёт создан", "Файл сохранён в папке «Документы».");
        });
    }

    // ---------- Настройки ----------

    void InitSettings()
    {
        SetPing.Text = Store.Settings.PingTarget;
        SetVersion.Text = "onefixes 1.1.0 · данные: " + Store.Dir;
        bool admin = Shell.IsAdmin;
        SetAdminText.Text = admin
            ? "Программа запущена от администратора: подтверждения Windows для сетевых операций не потребуются."
            : "Сейчас права администратора не используются. Windows запросит подтверждение только перед операциями, которым они нужны (DNS, сброс сети, маршруты). Чтобы не подтверждать каждый раз, перезапустите программу от администратора.";
        SetAdminBtn.IsEnabled = !admin;
    }

    void SetSave_Click(object s, RoutedEventArgs e)
    {
        var h = SetPing.Text.Trim();
        if (!NetTools.ValidHost(h))
        {
            ShowToast(ToastKind.Warning, "Неверный адрес", "Введите IP-адрес или имя хоста без пробелов и протокола.");
            return;
        }
        Store.Settings.PingTarget = h;
        Store.SaveSettings();
        TestHost.Text = h;
        ShowToast(ToastKind.Success, "Настройки сохранены", $"Пинг на главной теперь измеряется до {h}.");
        _ = RefreshStatus();
    }

    void SetAdmin_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ShowToast(ToastKind.Warning, "Запуск отменён", "Запрос прав администратора был отклонён.");
        }
    }

    void SetFolder_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Store.Dir);
            Process.Start("explorer.exe", $"\"{Store.Dir}\"");
        }
        catch (Exception ex) { ShowToast(ToastKind.Error, "Не удалось открыть папку", ex.Message); }
    }

    void SetServers_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Store.Servers(); // создаёт файл со списком по умолчанию, если его ещё нет
            Process.Start("notepad.exe", $"\"{Store.ServersPath}\"");
        }
        catch (Exception ex) { ShowToast(ToastKind.Error, "Не удалось открыть файл", ex.Message); }
    }
}
