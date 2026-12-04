using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Onefixes;

public partial class MainWindow
{
    record DnsProv(string Id, string Name, string[] V4, string[] V6);

    static readonly DnsProv[] Provs =
    {
        new("cf", "Cloudflare", new[] { "1.1.1.1", "1.0.0.1" }, new[] { "2606:4700:4700::1111", "2606:4700:4700::1001" }),
        new("g", "Google DNS", new[] { "8.8.8.8", "8.8.4.4" }, new[] { "2001:4860:4860::8888", "2001:4860:4860::8844" }),
        new("q9", "Quad9", new[] { "9.9.9.9", "149.112.112.112" }, new[] { "2620:fe::fe", "2620:fe::9" }),
        new("od", "OpenDNS", new[] { "208.67.222.222", "208.67.220.220" }, new[] { "2620:119:35::35", "2620:119:53::53" }),
        new("ag", "AdGuard DNS", new[] { "94.140.14.14", "94.140.15.15" }, new[] { "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff" }),
        new("ya", "Яндекс DNS", new[] { "77.88.8.8", "77.88.8.1" }, new[] { "2a02:6b8::feed:0ff", "2a02:6b8:0:1::feed:0ff" }),
        new("cb", "CleanBrowsing", new[] { "185.228.168.9", "185.228.169.9" }, Array.Empty<string>()),
        new("cm", "Comodo Secure", new[] { "8.26.56.26", "8.20.247.20" }, Array.Empty<string>()),
        new("cd", "Control D", new[] { "76.76.2.0", "76.76.10.0" }, new[] { "2606:1a40::", "2606:1a40:1::" }),
        new("dw", "DNS.WATCH", new[] { "84.200.69.80", "84.200.70.40" }, Array.Empty<string>()),
        new("auto", "Автоматически", Array.Empty<string>(), Array.Empty<string>()),
        new("custom", "Свой DNS", Array.Empty<string>(), Array.Empty<string>())
    };

    AdapterInfo _dnsAdapter;
    DnsProv _dnsProv;

    readonly Dictionary<string, TextBlock> _dnsPing = new();

    void BuildProviders()
    {
        DnsProviders.Children.Clear();
        _dnsPing.Clear();
        foreach (var p in Provs)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ChoiceCard"),
                GroupName = "dnsprov",
                Width = 214,
                Tag = p
            };
            var sp = new StackPanel();
            sp.Children.Add(Ui.T(p.Name, 14, Ui.Text, FontWeights.SemiBold));
            var sub = Ui.T(p.Id == "auto" ? "DNS от провайдера (DHCP)"
                         : p.Id == "custom" ? "Указать адреса вручную"
                         : $"{p.V4[0]} / {p.V4[1]}", 11.5, Ui.Muted);
            sub.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(sub);
            if (p.V4.Length > 0)
            {
                var ping = Ui.T("пинг…", 11.5, Ui.Muted);
                ping.Margin = new Thickness(0, 4, 0, 0);
                sp.Children.Add(ping);
                _dnsPing[p.Id] = ping;
            }
            rb.Content = sp;
            rb.Checked += (s, e) =>
            {
                _dnsProv = p;
                Store.Settings.DnsProvider = p.Id;
                Store.SaveSettings();
                DnsCustom.Visibility = p.Id == "custom" ? Visibility.Visible : Visibility.Collapsed;
                if (p.Id == "custom") Ui.FadeIn(DnsCustom, 200, 6);
            };
            if (p.Id == Store.Settings.DnsProvider) rb.IsChecked = true;
            DnsProviders.Children.Add(rb);
        }
    }

    bool _dnsPinging;

    /// <summary>Пингует все DNS-серверы и показывает результат на карточках.</summary>
    async Task PingDnsProviders()
    {
        if (_dnsPinging) return;
        _dnsPinging = true;
        try
        {
            foreach (var t in _dnsPing.Values) { t.Text = "пинг…"; t.Foreground = Ui.Muted; }
            await Task.WhenAll(Provs.Where(p => p.V4.Length > 0).Select(async p =>
            {
                var icmp = await NetTools.IcmpOnce(p.V4[0], 1500);
                var q = await NetTools.DnsQuery(p.V4[0], "example.com", 1500);
                if (!_dnsPing.TryGetValue(p.Id, out var tb)) return;
                if (icmp.HasValue || q.HasValue)
                {
                    tb.Text = (icmp.HasValue ? $"пинг {icmp:0} мс" : "пинг —") + (q.HasValue ? $" · DNS {q:0} мс" : "");
                    tb.Foreground = Ui.PingColor(icmp ?? q.Value);
                }
                else
                {
                    tb.Text = "нет ответа";
                    tb.Foreground = Ui.Bad;
                }
            }));
        }
        catch { }
        finally { _dnsPinging = false; }
    }

    async Task RefreshDns()
    {
        var ads = await Task.Run(() => NetTools.GetAdapters());
        var keep = _dnsAdapter?.Name ?? Store.Settings.DnsAdapter;
        var sel = ads.FirstOrDefault(a => a.Name == keep) ?? NetTools.GetPrimary(ads) ?? ads.FirstOrDefault();

        DnsAdapters.Children.Clear();
        foreach (var a in ads)
        {
            var rb = new RadioButton
            {
                Style = ChipStyle,
                GroupName = "dnsad",
                Content = a.Name,
                Tag = a,
                IsChecked = a == sel,
                ToolTip = a.Description
            };
            rb.Checked += (s, e) =>
            {
                _dnsAdapter = (AdapterInfo)((FrameworkElement)s).Tag;
                Store.Settings.DnsAdapter = _dnsAdapter.Name;
                Store.SaveSettings();
                ShowDnsCurrent();
            };
            DnsAdapters.Children.Add(rb);
        }
        _dnsAdapter = sel;
        ShowDnsCurrent();
    }

    void ShowDnsCurrent()
    {
        if (_dnsAdapter == null)
        {
            DnsCur4.Text = "Активные сетевые адаптеры не найдены.";
            DnsCur6.Text = "";
            return;
        }
        var a = _dnsAdapter;
        DnsCur4.Text = "IPv4: " + (a.Static4
            ? "вручную — " + string.Join(", ", a.Static4List)
            : "автоматически" + (a.Dns4.Count > 0 ? " — " + string.Join(", ", a.Dns4) : " (адреса не получены)"));
        DnsCur6.Text = "IPv6: " + (a.Static6
            ? "вручную — " + string.Join(", ", a.Static6List)
            : "автоматически" + (a.Dns6.Count > 0 ? " — " + string.Join(", ", a.Dns6) : " (адреса не получены)"));
    }

    static List<string> BuildDnsCmds(string name, bool v6, bool auto, List<string> addrs)
    {
        var l = new List<string>();
        if (auto)
        {
            l.Add(v6 ? $"netsh interface ipv6 set dnsservers name=\"{name}\" source=dhcp"
                     : $"netsh interface ip set dns name=\"{name}\" source=dhcp");
            return l;
        }
        if (addrs.Count == 0) return l;
        l.Add(v6 ? $"netsh interface ipv6 set dnsservers name=\"{name}\" source=static address={addrs[0]} validate=no"
                 : $"netsh interface ip set dns name=\"{name}\" source=static address={addrs[0]} validate=no");
        for (int i = 1; i < addrs.Count; i++)
            l.Add(v6 ? $"netsh interface ipv6 add dnsservers name=\"{name}\" address={addrs[i]} index={i + 1} validate=no"
                     : $"netsh interface ip add dns name=\"{name}\" addr={addrs[i]} index={i + 1} validate=no");
        return l;
    }

    static bool ParseIps(IEnumerable<string> raw, AddressFamily fam, out List<string> result)
    {
        result = new List<string>();
        foreach (var r in raw)
        {
            var t = (r ?? "").Trim();
            if (t.Length == 0) continue;
            if (!IPAddress.TryParse(t, out var ip) || ip.AddressFamily != fam) return false;
            result.Add(ip.ToString());
        }
        return true;
    }

    async void DnsRefresh_Click(object s, RoutedEventArgs e)
    {
        await RefreshDns();
        _ = PingDnsProviders();
    }

    async void DnsApply_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Смена DNS", async ct =>
        {
            if (_dnsAdapter == null) { ShowToast(ToastKind.Warning, "Выберите адаптер", "Сначала выберите сетевой адаптер."); return; }
            if (_dnsProv == null) { ShowToast(ToastKind.Warning, "Выберите DNS", "Выберите один из вариантов DNS."); return; }
            bool v4 = DnsV4.IsChecked == true, v6 = DnsV6.IsChecked == true;
            if (!v4 && !v6) { ShowToast(ToastKind.Warning, "Выберите протокол", "Отметьте IPv4, IPv6 или оба."); return; }

            bool auto = _dnsProv.Id == "auto";
            List<string> a4, a6;
            if (_dnsProv.Id == "custom")
            {
                if (!ParseIps(new[] { DnsC1.Text, DnsC2.Text }, AddressFamily.InterNetwork, out a4))
                { ShowToast(ToastKind.Warning, "Неверный IPv4-адрес", "Проверьте адреса IPv4, например 1.1.1.1."); return; }
                if (!ParseIps(new[] { DnsC3.Text, DnsC4.Text }, AddressFamily.InterNetworkV6, out a6))
                { ShowToast(ToastKind.Warning, "Неверный IPv6-адрес", "Проверьте адреса IPv6, например 2606:4700:4700::1111."); return; }
            }
            else { a4 = _dnsProv.V4.ToList(); a6 = _dnsProv.V6.ToList(); }

            var name = _dnsAdapter.Name;
            var cmds = new List<string>();
            if (v4) cmds.AddRange(BuildDnsCmds(name, false, auto, a4));
            if (v6) cmds.AddRange(BuildDnsCmds(name, true, auto, a6));
            if (cmds.Count == 0)
            {
                ShowToast(ToastKind.Warning, "Нет адресов", "Для выбранного протокола не указано ни одного адреса.");
                return;
            }

            Store.SaveSnapshot(name, new DnsSnapshot
            {
                V4 = _dnsAdapter.Static4List.ToList(),
                V6 = _dnsAdapter.Static6List.ToList(),
                Static4 = _dnsAdapter.Static4,
                Static6 = _dnsAdapter.Static6
            });

            var r = await Shell.RunAsync("ipconfig /flushdns >nul & " + string.Join(" && ", cmds), Elev.Required);
            if (!CheckResult(r, "Не удалось изменить DNS", "Проверьте, что адаптер подключён, и повторите.")) return;

            await Task.Delay(700);
            await RefreshDns();

            bool verified = auto
                || (v4 && _dnsAdapter != null && a4.Count > 0 && _dnsAdapter.Dns4.Contains(a4[0]))
                || (!v4 && v6 && _dnsAdapter != null && a6.Count > 0 && _dnsAdapter.Dns6.Contains(a6[0]));
            if (verified)
                ShowToast(ToastKind.Success, "DNS успешно изменён", "Настройки DNS-сервера успешно применены.");
            else
                ShowToast(ToastKind.Warning, "Команда выполнена",
                    "Windows пока показывает другие значения. Нажмите «Обновить» через несколько секунд.");
        }, cancelable: false);
    }

    async void DnsRestore_Click(object s, RoutedEventArgs e)
    {
        if (_dnsAdapter == null) { ShowToast(ToastKind.Warning, "Выберите адаптер", "Сначала выберите сетевой адаптер."); return; }
        var snap = Store.GetSnapshot(_dnsAdapter.Name);
        if (snap == null)
        {
            ShowToast(ToastKind.Info, "Нечего откатывать", "Для этого адаптера нет сохранённой конфигурации.");
            return;
        }
        var desc = $"IPv4: {(snap.Static4 ? string.Join(", ", snap.V4) : "автоматически")}\n" +
                   $"IPv6: {(snap.Static6 ? string.Join(", ", snap.V6) : "автоматически")}";
        if (!await ConfirmAsync("Вернуть прежние настройки DNS?",
                $"Адаптер «{_dnsAdapter.Name}» будет возвращён к настройкам от {snap.Saved:dd.MM.yyyy HH:mm}:\n{desc}",
                "Вернуть")) return;

        await Exclusive("Откат DNS", async ct =>
        {
            var name = _dnsAdapter.Name;
            var cmds = new List<string>();
            cmds.AddRange(BuildDnsCmds(name, false, !snap.Static4, snap.V4));
            cmds.AddRange(BuildDnsCmds(name, true, !snap.Static6, snap.V6));
            var r = await Shell.RunAsync("ipconfig /flushdns >nul & " + string.Join(" && ", cmds), Elev.Required);
            if (!CheckResult(r, "Не удалось восстановить настройки", "Проверьте, что адаптер подключён, и повторите.")) return;
            await Task.Delay(700);
            await RefreshDns();
            ShowToast(ToastKind.Success, "Настройки восстановлены", "Исходная конфигурация сети восстановлена.");
        }, cancelable: false);
    }
}
