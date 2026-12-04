using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Onefixes;

public class ServerEntry
{
    public string Game { get; set; } = "";
    public string Region { get; set; } = "";
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
}

/// <summary>Узел маршрута: город и страна, адрес для замера пинга и адаптер, через который к нему идёт трафик.</summary>
public class RouteNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Country { get; set; } = "";
    public string City { get; set; } = "";
    public string Host { get; set; } = "";
    public string Adapter { get; set; } = "";
    [JsonIgnore]
    public string Title => string.IsNullOrWhiteSpace(Country) ? City : string.IsNullOrWhiteSpace(City) ? Country : $"{Country} · {City}";
}

/// <summary>Сервер, к которому программа применила подключение кнопкой «Применить».</summary>
public class ActiveConn
{
    public string Game { get; set; } = "";
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public string Ip { get; set; } = "";
    public string Via { get; set; } = "";
    public string Gateway { get; set; } = "";
    public bool Routed { get; set; }
    public DateTime Since { get; set; }
}

public class AppSettings
{
    public string PingTarget { get; set; } = "1.1.1.1";
    public string LastGame { get; set; } = "VALORANT";
    public List<ServerEntry> CustomServers { get; set; } = new();

    // Всё ниже запоминается между запусками и перезагрузками
    public string DnsProvider { get; set; } = "";
    public string DnsAdapter { get; set; } = "";
    public bool DnsV4 { get; set; } = true;
    public bool DnsV6 { get; set; } = true;
    public string[] DnsCustom { get; set; } = new[] { "", "", "", "" };
    // Оформление и маршрут
    public double UiScale { get; set; } = 1.0;
    public bool SoundOn { get; set; } = true;
    public string ThemeId { get; set; } = "violet";
    public string[] CustomTheme { get; set; } = null;
    public string RoutePath { get; set; } = "sys";
    public List<RouteNode> RouteNodes { get; set; } = new();
    public ActiveConn Active { get; set; } = null;

    public string LastRegion { get; set; } = "";
    public string LastServer { get; set; } = "";
    public string TestHost { get; set; } = "";
    public bool HasWindow { get; set; }
    public double WinLeft { get; set; }
    public double WinTop { get; set; }
    public double WinWidth { get; set; }
    public double WinHeight { get; set; }
}

public class DnsSnapshot
{
    public List<string> V4 { get; set; } = new();
    public List<string> V6 { get; set; } = new();
    public bool Static4 { get; set; }
    public bool Static6 { get; set; }
    public DateTime Saved { get; set; }
}

public class SavedRoute
{
    public string Host { get; set; } = "";
    public string Ip { get; set; } = "";
    public string Gateway { get; set; } = "";
    public int IfIndex { get; set; }
    public DateTime Added { get; set; }
    public bool Applied { get; set; }   // добавлен кнопкой «Применить» (заменяется при смене сервера)
}

/// <summary>Данные программы в %AppData%\onefixes: настройки, резервные копии DNS, маршруты, список серверов.</summary>
public static class Store
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "onefixes");
    public static string ServersPath => Path.Combine(Dir, "servers-v2.json");

    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static T Load<T>(string file) where T : new()
    {
        try
        {
            var p = Path.Combine(Dir, file);
            if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p)) ?? new T();
        }
        catch { }
        return new T();
    }

    static void Save<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, file), JsonSerializer.Serialize(value, Opt));
        }
        catch { }
    }

    static AppSettings _settings;
    public static AppSettings Settings => _settings ??= Load<AppSettings>("settings.json");
    public static void SaveSettings() => Save("settings.json", Settings);

    public static DnsSnapshot GetSnapshot(string adapter)
    {
        var d = Load<Dictionary<string, DnsSnapshot>>("dns-backup.json");
        return d.TryGetValue(adapter, out var s) ? s : null;
    }

    public static void SaveSnapshot(string adapter, DnsSnapshot s)
    {
        var d = Load<Dictionary<string, DnsSnapshot>>("dns-backup.json");
        s.Saved = DateTime.Now;
        d[adapter] = s;
        Save("dns-backup.json", d);
    }

    public static List<SavedRoute> Routes() => Load<List<SavedRoute>>("routes.json");
    public static void SaveRoutes(List<SavedRoute> r) => Save("routes.json", r);

    /// <summary>Список серверов: servers.json (можно править вручную) + пользовательские адреса.</summary>
    public static List<ServerEntry> Servers()
    {
        List<ServerEntry> list = null;
        try
        {
            if (File.Exists(ServersPath))
                list = JsonSerializer.Deserialize<List<ServerEntry>>(File.ReadAllText(ServersPath));
        }
        catch { }
        if (list == null)
        {
            list = Defaults();
            Save("servers-v2.json", list);
        }
        var all = new List<ServerEntry>(list);
        all.AddRange(Settings.CustomServers);
        return all;
    }

    // Серверы. Для League of Legends — имена хостов клиента. Для VALORANT Riot не публикует адреса
    // игровых серверов, поэтому здесь точки замера AWS в тех же городах (публичные адреса
    // dynamodb.<регион>.amazonaws.com): они показывают задержку и маршрут до облачного региона,
    // но это не сами игровые серверы Riot. Реальный адрес своего матча можно добавить вручную.
    static List<ServerEntry> Defaults()
    {
        var l = new List<ServerEntry>();
        void Lol(string region, string name, string host) =>
            l.Add(new ServerEntry { Game = "LoL", Region = region, Name = name, Host = host });
        void Val(string region, string city, string awsRegion) =>
            l.Add(new ServerEntry { Game = "VALORANT", Region = region, Name = city,
                                    Host = $"dynamodb.{awsRegion}.amazonaws.com" });

        // VALORANT
        Val("EU", "Франкфурт", "eu-central-1");
        Val("EU", "Стокгольм", "eu-north-1");
        Val("EU", "Париж", "eu-west-3");
        Val("EU", "Лондон", "eu-west-2");
        Val("EU", "Дублин", "eu-west-1");
        Val("EU", "Милан", "eu-south-1");
        Val("EU", "Мадрид", "eu-south-2");
        Val("EU", "Бахрейн", "me-south-1");
        Val("NA", "Северная Вирджиния", "us-east-1");
        Val("NA", "Огайо", "us-east-2");
        Val("NA", "Орегон", "us-west-2");
        Val("NA", "Северная Калифорния", "us-west-1");
        Val("NA", "Канада", "ca-central-1");
        Val("LATAM", "Северная Вирджиния", "us-east-1");
        Val("LATAM", "Сан-Паулу", "sa-east-1");
        Val("BR", "Сан-Паулу", "sa-east-1");
        Val("AP", "Сингапур", "ap-southeast-1");
        Val("AP", "Токио", "ap-northeast-1");
        Val("AP", "Мумбаи", "ap-south-1");
        Val("AP", "Сидней", "ap-southeast-2");
        Val("AP", "Гонконг", "ap-east-1");
        Val("KR", "Сеул", "ap-northeast-2");
        l.Add(new ServerEntry { Game = "VALORANT", Region = "Общие", Name = "Riot Auth", Host = "auth.riotgames.com" });

        // League of Legends
        Lol("EUW", "Европа (Запад)", "prod.euw1.lol.riotgames.com");
        Lol("EUNE", "Европа (Север и Восток)", "prod.eun1.lol.riotgames.com");
        Lol("NA", "Северная Америка", "prod.na2.lol.riotgames.com");
        Lol("KR", "Корея", "prod.kr.lol.riotgames.com");
        Lol("BR", "Бразилия", "prod.br.lol.riotgames.com");
        Lol("LAN", "Латинская Америка (Север)", "prod.la1.lol.riotgames.com");
        Lol("LAS", "Латинская Америка (Юг)", "prod.la2.lol.riotgames.com");
        Lol("TR", "Турция", "prod.tr1.lol.riotgames.com");
        Lol("RU", "Россия", "prod.ru.lol.riotgames.com");
        Lol("OCE", "Океания", "prod.oc1.lol.riotgames.com");
        Lol("JP", "Япония", "prod.jp1.lol.riotgames.com");
        l.Add(new ServerEntry { Game = "LoL", Region = "Общие", Name = "Riot Auth", Host = "auth.riotgames.com" });
        return l;
    }
}
