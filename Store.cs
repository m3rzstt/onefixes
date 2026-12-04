using System.Text.Encodings.Web;
using System.Text.Json;

namespace Onefixes;

public class ServerEntry
{
    public string Game { get; set; } = "";
    public string Region { get; set; } = "";
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
}

public class AppSettings
{
    public string PingTarget { get; set; } = "1.1.1.1";
    public string LastGame { get; set; } = "VALORANT";
    public List<ServerEntry> CustomServers { get; set; } = new();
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
}

/// <summary>Данные программы в %AppData%\onefixes: настройки, резервные копии DNS, маршруты, список серверов.</summary>
public static class Store
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "onefixes");
    public static string ServersPath => Path.Combine(Dir, "servers.json");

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
            Save("servers.json", list);
        }
        var all = new List<ServerEntry>(list);
        all.AddRange(Settings.CustomServers);
        return all;
    }

    // Адреса Riot не вшиты «из головы» как IP: используются имена хостов, которые программа
    // разрешает через DNS в момент проверки. Если имя не разрешается — это видно в результатах,
    // а список можно поправить в servers.json или добавить свой адрес в интерфейсе.
    static List<ServerEntry> Defaults()
    {
        var l = new List<ServerEntry>();
        void Lol(string region, string name, string host) =>
            l.Add(new ServerEntry { Game = "LoL", Region = region, Name = name, Host = host });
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
        l.Add(new ServerEntry { Game = "VALORANT", Region = "Общие", Name = "Riot Auth", Host = "auth.riotgames.com" });
        return l;
    }
}
