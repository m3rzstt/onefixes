using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Onefixes;

public class AdapterInfo
{
    public string Name = "", Description = "", Id = "", Mac = "", Type = "";
    public int Index;
    public long SpeedMbps;
    public string IPv4, IPv6, Gateway;
    public List<string> Dns4 = new(), Dns6 = new();
    public List<string> Static4List = new(), Static6List = new();
    public bool Dhcp, Static4, Static6, Virtual, Up;
}

public class PingStats
{
    public int Sent, Received;
    public double Min, Avg, Max, Jitter, ElapsedSec;
    public string Mode = "ICMP", Address = "";
    public bool Resolved = true;
    public double Loss => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
}

public record Hop(int N, string Addr, List<double> Times, int Lost)
{
    public double Avg => Times.Count > 0 ? Times.Average() : double.NaN;
}

public static class NetTools
{
    static readonly Regex HostRx = new(@"^[A-Za-z0-9._:\-]{1,253}$");
    public static bool ValidHost(string h) => !string.IsNullOrWhiteSpace(h) && HostRx.IsMatch(h);

    // ---------- Адаптеры ----------

    public static List<AdapterInfo> GetAdapters(bool includeDown = false)
    {
        var list = new List<AdapterInfo>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            bool up = n.OperationalStatus == OperationalStatus.Up;
            if (!includeDown && !up) continue;
            IPInterfaceProperties ip;
            try { ip = n.GetIPProperties(); } catch { continue; }

            var a = new AdapterInfo
            {
                Name = n.Name,
                Description = n.Description,
                Id = n.Id,
                Up = up,
                Mac = FormatMac(n.GetPhysicalAddress()),
                SpeedMbps = n.Speed > 0 ? n.Speed / 1_000_000 : 0,
                Type = TypeName(n.NetworkInterfaceType)
            };
            foreach (var u in ip.UnicastAddresses)
            {
                if (u.Address.AddressFamily == AddressFamily.InterNetwork) a.IPv4 ??= u.Address.ToString();
                else if (u.Address.AddressFamily == AddressFamily.InterNetworkV6 && !u.Address.IsIPv6LinkLocal)
                    a.IPv6 ??= u.Address.ToString();
            }
            foreach (var g in ip.GatewayAddresses)
                if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
                    a.Gateway ??= g.Address.ToString();
            foreach (var d in ip.DnsAddresses)
            {
                if (d.AddressFamily == AddressFamily.InterNetwork) a.Dns4.Add(d.ToString());
                else if (d.AddressFamily == AddressFamily.InterNetworkV6 && !d.IsIPv6SiteLocal) a.Dns6.Add(d.ToString());
            }
            try { var v4 = ip.GetIPv4Properties(); a.Index = v4.Index; a.Dhcp = v4.IsDhcpEnabled; } catch { }
            a.Static4List = StaticDns(n.Id, false);
            a.Static6List = StaticDns(n.Id, true);
            a.Static4 = a.Static4List.Count > 0;
            a.Static6 = a.Static6List.Count > 0;
            a.Virtual = IsVirtual(a);
            list.Add(a);
        }
        return list;
    }

    public static AdapterInfo GetPrimary(List<AdapterInfo> l = null)
    {
        l ??= GetAdapters();
        return l.Where(a => a.Gateway != null)
                .OrderBy(a => a.Virtual)
                .ThenBy(a => a.Type == "Ethernet" ? 0 : 1)
                .FirstOrDefault()
               ?? l.FirstOrDefault(a => !a.Virtual && a.IPv4 != null);
    }

    static string FormatMac(PhysicalAddress m)
    {
        var b = m.GetAddressBytes();
        return b.Length == 0 ? "" : string.Join(":", b.Select(x => x.ToString("X2")));
    }

    static string TypeName(NetworkInterfaceType t) => t switch
    {
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.Ethernet3Megabit or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.GigabitEthernet => "Ethernet",
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        _ => t.ToString()
    };

    static bool IsVirtual(AdapterInfo a)
    {
        var d = (a.Description ?? "").ToLowerInvariant();
        string[] marks = { "virtual", "vmware", "hyper-v", "vbox", "tap-", "wintun", "wireguard", "loopback",
                           "bluetooth", "tailscale", "zerotier", "vpn" };
        return marks.Any(d.Contains);
    }

    static List<string> StaticDns(string guid, bool v6)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Services\{(v6 ? "Tcpip6" : "Tcpip")}\Parameters\Interfaces\{guid}");
            var s = k?.GetValue("NameServer") as string;
            if (string.IsNullOrWhiteSpace(s)) return new List<string>();
            return s.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }
        catch { return new List<string>(); }
    }

    // ---------- Разрешение имён ----------

    public static async Task<IPAddress> Resolve(string host, bool v4only = false)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        try
        {
            var all = await Dns.GetHostAddressesAsync(host);
            return all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                   ?? (v4only ? null : all.FirstOrDefault());
        }
        catch { return null; }
    }

    // ---------- Пинг и TCP ----------

    public static async Task<double?> IcmpOnce(string host, int timeout)
    {
        try
        {
            using var p = new Ping();
            var sw = Stopwatch.StartNew();
            var r = await p.SendPingAsync(host, timeout);
            sw.Stop();
            return r.Status == IPStatus.Success ? sw.Elapsed.TotalMilliseconds : null;
        }
        catch { return null; }
    }

    public static async Task<double?> TcpConnect(string host, int port, int timeout, CancellationToken ct = default)
    {
        try
        {
            using var c = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            var sw = Stopwatch.StartNew();
            await c.ConnectAsync(host, port, cts.Token);
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds;
        }
        catch { return null; }
    }

    /// <summary>Один быстрый замер: ICMP, а если сервер не отвечает на ICMP — TCP 443.</summary>
    public static async Task<double?> Probe(string host, int timeout = 1500)
    {
        var r = await IcmpOnce(host, timeout);
        return r ?? await TcpConnect(host, 443, timeout);
    }

    public static async Task<PingStats> PingSeries(string host, int count, int timeout, int interval,
        Action<double?> onSample, CancellationToken ct)
    {
        var st = new PingStats();
        var total = Stopwatch.StartNew();
        var addr = await Resolve(host);
        if (addr == null) { st.Resolved = false; return st; }
        st.Address = addr.ToString();

        // Если на 3 ICMP-запроса нет ни одного ответа — сервер, вероятно, фильтрует ICMP: мерим по TCP 443.
        bool tcp = true;
        for (int k = 0; k < 3; k++)
        {
            ct.ThrowIfCancellationRequested();
            if (await IcmpOnce(st.Address, timeout) != null) { tcp = false; break; }
        }
        if (tcp) st.Mode = "TCP 443";

        var rtts = new List<double>();
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            double? rtt = null;
            if (!tcp)
            {
                try
                {
                    var s = Stopwatch.StartNew();
                    var r = await ping.SendPingAsync(addr, timeout);
                    s.Stop();
                    if (r.Status == IPStatus.Success) rtt = s.Elapsed.TotalMilliseconds;
                }
                catch { }
            }
            else rtt = await TcpConnect(st.Address, 443, timeout, ct);

            st.Sent++;
            if (rtt.HasValue) { st.Received++; rtts.Add(rtt.Value); }
            onSample?.Invoke(rtt);
            if (i < count - 1) await Task.Delay(interval, ct);
        }

        if (rtts.Count > 0)
        {
            st.Min = rtts.Min(); st.Max = rtts.Max(); st.Avg = rtts.Average();
            double j = 0;
            for (int k = 1; k < rtts.Count; k++) j += Math.Abs(rtts[k] - rtts[k - 1]);
            st.Jitter = rtts.Count > 1 ? j / (rtts.Count - 1) : 0;
        }
        st.ElapsedSec = total.Elapsed.TotalSeconds;
        return st;
    }

    // ---------- DNS-запрос напрямую к серверу (UDP/53) ----------

    public static async Task<double?> DnsQuery(string server, string domain, int timeoutMs = 2000)
    {
        try
        {
            var srv = IPAddress.Parse(server);
            var id = (ushort)Random.Shared.Next(65536);
            var ms = new MemoryStream();
            void W16(ushort v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            W16(id); W16(0x0100); W16(1); W16(0); W16(0); W16(0);
            foreach (var lbl in domain.Split('.'))
            {
                var b = Encoding.ASCII.GetBytes(lbl);
                ms.WriteByte((byte)b.Length);
                ms.Write(b, 0, b.Length);
            }
            ms.WriteByte(0); W16(1); W16(1);
            var data = ms.ToArray();

            using var udp = new UdpClient(srv.AddressFamily);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(data, data.Length, new IPEndPoint(srv, 53));
            var rec = udp.ReceiveAsync().AsTask();
            var done = await Task.WhenAny(rec, Task.Delay(timeoutMs));
            if (done != rec) return null;
            var res = rec.Result.Buffer;
            sw.Stop();
            if (res.Length < 12 || res[0] != data[0] || res[1] != data[1]) return null;
            if ((res[3] & 0x0F) != 0) return null;
            return sw.Elapsed.TotalMilliseconds;
        }
        catch { return null; }
    }

    // ---------- Маршрут ----------

    public static async Task<List<Hop>> Trace(string host, Action<Hop> onHop, CancellationToken ct)
    {
        var hops = new List<Hop>();
        await Shell.StreamAsync($"tracert -d -w 1000 -h 30 {host}", line =>
        {
            var h = ParseHop(line);
            if (h != null) { hops.Add(h); onHop?.Invoke(h); }
        }, ct);
        return hops;
    }

    static readonly Regex HopRx = new(@"^\s*(\d+)\s+(.*)$");
    static readonly Regex TimeRx = new(@"^<?(\d+)$");

    static Hop ParseHop(string line)
    {
        var m = HopRx.Match(line);
        if (!m.Success) return null;
        var tok = m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var times = new List<double>();
        int lost = 0;
        string addr = "";
        foreach (var raw in tok)
        {
            var t = raw.Trim('[', ']');
            if (t == "*") { lost++; continue; }
            if ((t.Contains('.') || t.Contains(':')) && IPAddress.TryParse(t, out _)) { addr = t; continue; }
            var tm = TimeRx.Match(t);
            if (tm.Success)
                times.Add(t.StartsWith("<") ? 0.5 : double.Parse(tm.Groups[1].Value));
        }
        if (addr == "" && times.Count == 0 && lost == 0) return null;
        return new Hop(int.Parse(m.Groups[1].Value), addr == "" ? "—" : addr, times, lost);
    }

    /// <summary>Индекс интерфейса, через который Windows сейчас отправляет трафик на адрес.</summary>
    public static async Task<int?> RouteInterface(string ip)
    {
        var r = await Shell.RunAsync(
            $"powershell -NoProfile -NonInteractive -Command \"(Find-NetRoute -RemoteIPAddress {ip} | Select-Object -First 1).InterfaceIndex\"");
        if (r.ExitCode == 0 && int.TryParse(r.Output.Trim().Split('\n').Last().Trim(), out var i)) return i;
        return null;
    }
}
