using System.Windows;
using System.Windows.Controls;

namespace Onefixes;

public partial class MainWindow
{
    record CleanAct(string Id, string Glyph, string Title, string Desc, Func<string> Cmd, Elev Elev,
                    string Warn, string OkTitle, string OkText, string Badge, string FailHint);

    List<CleanAct> CleanActions() => new()
    {
        new("dns", "\uE74D", "Очистить DNS-кэш",
            "Удаляет сохранённые соответствия «имя сайта → IP». Помогает, если сайт или сервер не открывается после смены DNS или сбоя у провайдера.",
            () => "ipconfig /flushdns", Elev.TryFirst, null,
            "Сетевой кэш очищен", "DNS-кэш успешно очищен.", "Безопасно",
            "Повторите попытку или перезапустите программу от администратора."),

        new("arp", "\uE72C", "Очистить ARP-кэш",
            "Сбрасывает таблицу соответствия IP- и MAC-адресов в локальной сети. Нужно при конфликте адресов или после замены роутера.",
            () => "netsh interface ip delete arpcache", Elev.Required, null,
            "Сетевой кэш очищен", "ARP-кэш успешно очищен.", "Нужны права администратора",
            "Проверьте права администратора и повторите."),

        new("winsock", "\uE895", "Сбросить Winsock",
            "Восстанавливает каталог сетевых сокетов Windows по умолчанию. Помогает при «битых» сетевых надстройках после VPN, прокси или вредоносного ПО.",
            () => "netsh winsock reset", Elev.Required,
            "Сброс Winsock вернёт каталог сокетов к значениям по умолчанию. Сторонние сетевые надстройки (VPN, прокси-драйверы, часть антивирусов) могут перестать работать до переустановки. Подключение может прерваться, а для завершения потребуется перезагрузка компьютера.",
            "Winsock сброшен", "Перезагрузите компьютер, чтобы изменения вступили в силу.",
            "Права администратора · перезагрузка", "Проверьте права администратора и повторите."),

        new("tcpip", "\uE713", "Сбросить TCP/IP",
            "Возвращает параметры стека TCP/IP к значениям по умолчанию. Помогает при глубоких сетевых сбоях, когда остальные способы не помогли.",
            () => "netsh int ip reset", Elev.Required,
            "Сброс TCP/IP вернёт настройки IP-стека к значениям по умолчанию — это может сбросить статические IP-адреса адаптеров и прервать соединение. Для завершения потребуется перезагрузка компьютера. Если вы используете статический IP, запишите его заранее.",
            "TCP/IP сброшен", "Перезагрузите компьютер, чтобы изменения вступили в силу.",
            "Права администратора · перезагрузка", "Проверьте права администратора и повторите."),

        new("renew", "\uE72C", "Обновить IP-адрес",
            "Освобождает текущий IP-адрес и запрашивает новый у DHCP-сервера (роутера или провайдера) для активного адаптера.",
            () =>
            {
                var p = NetTools.GetPrimary();
                return p != null
                    ? $"ipconfig /release \"{p.Name}\" && ipconfig /renew \"{p.Name}\""
                    : "ipconfig /release && ipconfig /renew";
            }, Elev.Required,
            "Соединение на активном адаптере кратковременно прервётся: идущие загрузки и онлайн-игры могут отключиться. Если адаптер использует статический IP, операция завершится ошибкой.",
            "IP-адрес обновлён", "Получен новый IP-адрес от DHCP-сервера.",
            "Права администратора · кратко прервёт связь", "Адаптер должен получать адрес автоматически (DHCP)."),

        new("temp", "\uE894", "Очистить временные сетевые данные",
            "Сбрасывает кэш имён NetBIOS и кэш маршрутов назначения. Безопасная процедура: данные автоматически создаются заново.",
            () => "nbtstat -R & netsh interface ip delete destinationcache", Elev.Required, null,
            "Временные данные очищены", "Кэш NetBIOS и кэш маршрутов назначения сброшены.",
            "Нужны права администратора", "Проверьте права администратора и повторите."),
    };

    void BuildClean()
    {
        CleanList.Children.Clear();
        foreach (var a in CleanActions())
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = Ui.Surface2,
                VerticalAlignment = VerticalAlignment.Top, Child = Ui.Icon(a.Glyph, 16)
            };
            ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;

            var txt = new StackPanel { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(Ui.T(a.Title, 14, Ui.Text, FontWeights.SemiBold));
            var d = Ui.T(a.Desc, 12, Ui.Muted, null, true);
            d.Margin = new Thickness(0, 4, 0, 0);
            txt.Children.Add(d);
            var b = Ui.T(a.Badge, 11, a.Warn != null ? Ui.Warn : Ui.Muted);
            b.Margin = new Thickness(0, 6, 0, 0);
            txt.Children.Add(b);

            var btn = new Button
            {
                Style = BtnStyle, Content = "Выполнить", Padding = new Thickness(20, 9, 20, 9),
                VerticalAlignment = VerticalAlignment.Center
            };
            var act = a;
            btn.Click += async (s, e) => await RunCleanAction(act);

            Grid.SetColumn(txt, 1); Grid.SetColumn(btn, 2);
            grid.Children.Add(icon); grid.Children.Add(txt); grid.Children.Add(btn);
            CleanList.Children.Add(Ui.Card(grid, 16));
        }
    }

    async Task RunCleanAction(CleanAct a)
    {
        if (a.Warn != null && !await ConfirmAsync(a.Title, a.Warn, "Выполнить", "Отмена", true)) return;
        bool done = await Exclusive(a.Title, async ct =>
        {
            var r = await Shell.RunAsync(a.Cmd(), a.Elev, ct);
            if (!CheckResult(r, "Не удалось выполнить: " + a.Title.ToLower(), a.FailHint)) return;
            ShowToast(ToastKind.Success, a.OkTitle, a.OkText);
        }, cancelable: a.Elev != Elev.Required);
        if (done && a.Id == "renew")
        {
            await Task.Delay(1500);
            _ = RefreshStatus();
        }
    }
}
