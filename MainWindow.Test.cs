using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;

namespace Onefixes;

public partial class MainWindow
{
    // ---------- Общие секции результатов ----------

    async Task<PingStats> PingSection(Panel host, string target, int count, CancellationToken ct,
        ProgressBar bar, double from, double to)
    {
        var inner = Ui.Section(host, $"Пинг · {target}", "\uE916");
        var spark = new Sparkline { Height = 70, Margin = new Thickness(0, 0, 0, 12) };
        inner.Children.Add(spark);
        var row = new WrapPanel();
        inner.Children.Add(row);
        row.Children.Add(Ui.T("Измерение…", 12, Ui.Muted));

        int n = 0;
        var st = await NetTools.PingSeries(target, count, 1500, 200, v =>
        {
            spark.Add(v);
            n++;
            Ui.SetProgress(bar, from + (to - from) * n / count);
        }, ct);

        row.Children.Clear();
        if (!st.Resolved)
        {
            row.Children.Add(Ui.T("Не удалось определить адрес. Проверьте имя сервера и работу DNS.", 13, Ui.Bad));
            return st;
        }
        if (st.Received == 0)
        {
            row.Children.Add(Ui.Stat("Пинг", "—"));
            row.Children.Add(Ui.Stat("Потери", "100%", Ui.Bad));
            row.Children.Add(Ui.Stat("Время проверки", $"{st.ElapsedSec:0.0} с"));
            row.Children.Add(Ui.Stat("Статус", "Недоступен", Ui.Bad));
            return st;
        }
        string status = st.Loss >= 5 || st.Jitter > 30 ? "Нестабильно" : "Стабильно";
        var statusColor = status == "Стабильно" ? Ui.Good : Ui.Warn;
        row.Children.Add(Ui.Stat("Пинг", $"{st.Avg:0} мс", Ui.PingColor(st.Avg)));
        row.Children.Add(Ui.Stat("Потери", $"{st.Loss:0.#}%", Ui.LossColor(st.Loss)));
        row.Children.Add(Ui.Stat("Jitter", $"{st.Jitter:0.0} мс", Ui.JitterColor(st.Jitter)));
        row.Children.Add(Ui.Stat("Время проверки", $"{st.ElapsedSec:0.0} с"));
        row.Children.Add(Ui.Stat("Статус", status, statusColor));
        inner.Children.Add(Ui.T($"Адрес {st.Address} · мин {st.Min:0} / макс {st.Max:0} мс · отправлено {st.Sent}, получено {st.Received}",
            11.5, Ui.Muted));
        if (st.Mode != "ICMP")
            inner.Children.Add(Ui.T("Сервер не отвечает на ICMP, поэтому задержка измерена через TCP-соединение (порт 443).",
                11.5, Ui.Muted, null, true));
        return st;
    }

    async Task MultiPingSection(Panel host, string extra, CancellationToken ct, ProgressBar bar, double from, double to)
    {
        var inner = Ui.Section(host, "Несколько адресов", "\uE774");
        var targets = new List<(string name, string addr)>
        {
            ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Quad9", "9.9.9.9")
        };
        if (!targets.Any(t => t.addr == extra)) targets.Add(("Выбранный адрес", extra));

        inner.Children.Add(Ui.Row(("Адрес", 190, Ui.Muted), ("Пинг", 90, Ui.Muted), ("Потери", 90, Ui.Muted), ("Jitter", 0, Ui.Muted)));
        var tasks = targets.Select(t => NetTools.PingSeries(t.addr, 6, 1500, 150, null, ct)).ToList();
        for (int i = 0; i < targets.Count; i++)
        {
            var st = await tasks[i];
            var label = $"{targets[i].name} · {targets[i].addr}";
            if (!st.Resolved || st.Received == 0)
                inner.Children.Add(Ui.Row((label, 190, null), ("—", 90, Ui.Bad), (st.Resolved ? "100%" : "—", 90, Ui.Bad), ("недоступен", 0, Ui.Bad)));
            else
                inner.Children.Add(Ui.Row((label, 190, null), ($"{st.Avg:0} мс", 90, Ui.PingColor(st.Avg)),
                    ($"{st.Loss:0.#}%", 90, Ui.LossColor(st.Loss)), ($"{st.Jitter:0.0} мс", 0, Ui.JitterColor(st.Jitter))));
            Ui.SetProgress(bar, from + (to - from) * (i + 1) / targets.Count);
        }
    }

    async Task GatewaySection(Panel host, CancellationToken ct, ProgressBar bar, double to)
    {
        var inner = Ui.Section(host, "Шлюз", "\uE701");
        var p = await Task.Run(() => NetTools.GetPrimary());
        if (p?.Gateway == null)
        {
            inner.Children.Add(Ui.T("Шлюз по умолчанию не найден — адаптер не получил маршрут в сеть.", 13, Ui.Bad));
            Ui.SetProgress(bar, to);
            return;
        }
        var st = await NetTools.PingSeries(p.Gateway, 6, 1000, 150, null, ct);
        if (st.Received == 0)
            inner.Children.Add(Ui.Row(($"{p.Gateway} · {p.Name}", 0, null), ("не отвечает", 140, Ui.Bad)));
        else
        {
            inner.Children.Add(Ui.Row(($"{p.Gateway} · {p.Name}", 0, null),
                ($"{st.Avg:0.#} мс · потери {st.Loss:0.#}%", 220, Ui.PingColor(st.Avg))));
            if (st.Loss > 0 || st.Avg > 20)
                inner.Children.Add(Ui.T("Отклик шлюза нестабилен или высок — проблема, вероятно, в локальной сети (Wi-Fi, кабель, роутер).",
                    11.5, Ui.Muted, null, true));
        }
        Ui.SetProgress(bar, to);
    }

    async Task DnsSection(Panel host, CancellationToken ct, ProgressBar bar, double from, double to)
    {
        var inner = Ui.Section(host, "DNS-разрешение доменов", "\uE774");
        var p = await Task.Run(() => NetTools.GetPrimary());
        inner.Children.Add(Ui.T("Текущий DNS: " + (p != null && p.Dns4.Count > 0 ? string.Join(", ", p.Dns4) : "не определён"),
            12, Ui.Muted));
        string[] doms = { "google.com", "cloudflare.com", "microsoft.com", "riotgames.com" };
        int ok = 0;
        for (int i = 0; i < doms.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            IPAddress ip = null;
            var sw = Stopwatch.StartNew();
            try { ip = (await Dns.GetHostAddressesAsync(doms[i], ct)).FirstOrDefault(); }
            catch (OperationCanceledException) { throw; }
            catch { }
            sw.Stop();
            if (ip != null) ok++;
            inner.Children.Add(Ui.Row((doms[i], 170, null),
                (ip?.ToString() ?? "не разрешён", 0, ip != null ? Ui.Text : Ui.Bad),
                (ip != null ? $"{sw.Elapsed.TotalMilliseconds:0} мс" : "—", 80, Ui.Muted)));
            Ui.SetProgress(bar, from + (to - from) * (i + 1) / doms.Length);
        }
        var sum = Ui.T($"Разрешено доменов: {ok} из {doms.Length}. Время может быть меньше из-за кэша Windows.", 11.5, Ui.Muted, null, true);
        sum.Margin = new Thickness(0, 6, 0, 0);
        inner.Children.Add(sum);
    }

    async Task<List<Hop>> TraceSection(Panel host, string target, CancellationToken ct, ProgressBar bar, double from, double to)
    {
        var inner = Ui.Section(host, $"Маршрут · {target}", "\uE707");
        inner.Children.Add(Ui.Row(("№", 36, Ui.Muted), ("Узел", 0, Ui.Muted), ("Ответ", 90, Ui.Muted), ("Потери", 70, Ui.Muted)));
        var note = Ui.T("Трассировка… (это может занять до минуты)", 12, Ui.Muted);
        note.Margin = new Thickness(0, 6, 0, 0);
        inner.Children.Add(note);

        int count = 0;
        var hops = await NetTools.Trace(target, h =>
        {
            count++;
            var avg = h.Times.Count > 0 ? $"{h.Avg:0.#} мс" : "—";
            var row = Ui.Row((h.N.ToString(), 36, Ui.Muted), (h.Addr, 0, h.Addr == "—" ? Ui.Muted : null),
                (avg, 90, h.Times.Count > 0 ? Ui.PingColor(h.Avg) : Ui.Muted),
                (h.Lost > 0 ? $"{h.Lost}/{h.Lost + h.Times.Count}" : "0", 70, h.Lost > 0 ? Ui.Warn : Ui.Muted));
            inner.Children.Insert(inner.Children.IndexOf(note), row);
            Ui.SetProgress(bar, from + (to - from) * Math.Min(count / 14.0, 1));
        }, ct);

        note.Text = hops.Count == 0
            ? "Не удалось построить маршрут. Проверьте адрес и подключение."
            : $"Всего узлов: {hops.Count}. «—» означает, что узел не ответил: многие маршрутизаторы скрывают ICMP, это нормально.";
        note.TextWrapping = TextWrapping.Wrap;
        Ui.SetProgress(bar, to);
        return hops;
    }

    // ---------- Страница «Проверка» ----------

    bool TestHostOk(out string host)
    {
        host = TestHost.Text.Trim();
        if (NetTools.ValidHost(host)) return true;
        ShowToast(ToastKind.Warning, "Неверный адрес", "Введите IP-адрес или имя хоста без пробелов и протокола.");
        return false;
    }

    async void TestFull_Click(object s, RoutedEventArgs e)
    {
        if (!TestHostOk(out var host)) return;
        await Exclusive("Полный тест", async ct =>
        {
            TestResults.Children.Clear();
            Ui.SetProgress(TestProgress, 0);
            var st = await PingSection(TestResults, host, 20, ct, TestProgress, 0, 30);
            await MultiPingSection(TestResults, host, ct, TestProgress, 30, 45);
            await GatewaySection(TestResults, ct, TestProgress, 55);
            await DnsSection(TestResults, ct, TestProgress, 55, 70);
            await TraceSection(TestResults, host, ct, TestProgress, 70, 100);
            if (st.Resolved && st.Received > 0)
                ShowToast(ToastKind.Success, "Проверка завершена", "Результаты диагностики готовы.");
            else
                ShowToast(ToastKind.Warning, "Проверка завершена", "Выбранный адрес не отвечает — смотрите результаты ниже.");
        });
    }

    async void TestPing_Click(object s, RoutedEventArgs e)
    {
        if (!TestHostOk(out var host)) return;
        await Exclusive("Проверка пинга", async ct =>
        {
            TestResults.Children.Clear();
            var st = await PingSection(TestResults, host, 30, ct, TestProgress, 0, 100);
            if (st.Received > 0) ShowToast(ToastKind.Success, "Проверка завершена", "Результаты диагностики готовы.");
            else ShowToast(ToastKind.Warning, "Нет ответа", "Адрес недоступен или не определяется.");
        });
    }

    Task RunTrace() => TestHostOk(out var host)
        ? Exclusive("Трассировка", async ct =>
        {
            TestResults.Children.Clear();
            Ui.SetProgress(TestProgress, 0);
            var hops = await TraceSection(TestResults, host, ct, TestProgress, 0, 100);
            if (hops.Count > 0) ShowToast(ToastKind.Success, "Проверка завершена", $"Маршрут построен: {hops.Count} узл.");
            else ShowToast(ToastKind.Warning, "Маршрут не построен", "Проверьте адрес и подключение.");
        })
        : Task.CompletedTask;

    async void TestTrace_Click(object s, RoutedEventArgs e) => await RunTrace();

    async void TestDns_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Проверка DNS", async ct =>
        {
            TestResults.Children.Clear();
            await DnsSection(TestResults, ct, TestProgress, 0, 100);
            ShowToast(ToastKind.Success, "Проверка завершена", "Результаты диагностики готовы.");
        });
    }

    async void TestGw_Click(object s, RoutedEventArgs e)
    {
        await Exclusive("Проверка шлюза", async ct =>
        {
            TestResults.Children.Clear();
            await GatewaySection(TestResults, ct, TestProgress, 100);
            ShowToast(ToastKind.Success, "Проверка завершена", "Результаты диагностики готовы.");
        });
    }
}
