using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace XmrthGenerator;

internal sealed class TailState
{
    public string BackendState { get; set; }
    public Dictionary<string, Peer> Peer { get; set; }
}

internal sealed class Peer
{
    public string HostName { get; set; }
    public string CurAddr { get; set; }
    public string[] TailscaleIPs { get; set; }
    public bool Online { get; set; }
    public bool Active { get; set; }
    public string Relay { get; set; }
    public string PeerRelay { get; set; }
    internal bool Rdp;
    internal string IP => TailscaleIPs.FirstOrDefault(ip => !ip.Contains(":")) ?? TailscaleIPs.First();
    internal string Route => Discovery.RouteFor(CurAddr);
    internal string PathText => Route == "" ? "局域网直连" : Route != null ? "公网直连" :
        !Active ? "暂无路径" : !string.IsNullOrEmpty(PeerRelay) ? "节点中继" :
        string.IsNullOrEmpty(CurAddr) && !string.IsNullOrEmpty(Relay) ? "中继 " + Relay : "未确认";
}

internal sealed class Discovery
{
    internal List<Peer> Peers = new List<Peer>();
    internal int Port;
    internal bool Tun;
    internal string Status => (Port > 0 ? "SSRRAY   127.0.0.1:" + Port + "    ·    SOCKS5 已验证" :
        "未确认 SSRRAY 端口，可单独测试延迟") + (Tun ? "    ·    请关闭 SSRRAY 的 TUN" : "");

    static string Run(string path, string args)
    {
        var info = new ProcessStartInfo(path, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        using var p = Process.Start(info);
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(12000))
        {
            if (!p.HasExited) p.Kill();
            throw new TimeoutException(Path.GetFileName(path) + " 查询超时。");
        }
        if (p.ExitCode != 0) throw new IOException(Path.GetFileName(path) + " 查询失败，请检查服务和登录状态。");
        return output.Result;
    }

    static string Host(string s) => s.Substring(0, s.LastIndexOf(':')).Trim('[', ']');

    // Empty = already covered by LAN exclusions. Null = never add a route.
    internal static string RouteFor(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        int i = endpoint.LastIndexOf(':');
        if (i < 1 || !ushort.TryParse(endpoint.Substring(i + 1), out var port) || port == 0 ||
            !IPAddress.TryParse(Host(endpoint), out var ip)) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (IPAddress.IsLoopback(ip)) return null;
        if (b.Length == 16)
        {
            if ((b[0] & 224) != 32 || ip.ScopeId != 0 || (b[0] == 32 && b[1] == 1 && b[2] == 13 && b[3] == 184)) return null;
            return ip + "/128";
        }
        if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)) return "";
        if (b[0] == 0 || b[0] >= 224 || (b[0] == 169 && b[1] == 254) ||
            (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 198 && (b[1] == 18 || b[1] == 19)) ||
            (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2)) ||
            (b[0] == 198 && b[1] == 51 && b[2] == 100) || (b[0] == 203 && b[1] == 0 && b[2] == 113)) return null;
        return ip + "/32";
    }

    static bool Socks(int port)
    {
        try
        {
            using var c = new TcpClient();
            if (!c.ConnectAsync(IPAddress.Loopback, port).Wait(1200)) return false;
            using var s = c.GetStream();
            s.ReadTimeout = 1500;
            s.Write(new byte[] { 5, 1, 0 }, 0, 3);
            return s.ReadByte() == 5 && s.ReadByte() == 0;
        }
        catch (Exception ex) when (ex is IOException || ex is SocketException || ex is AggregateException) { return false; }
    }

    internal static void ReadSockets(string rows, string[] pids, HashSet<int> ports, HashSet<string> rdp)
    {
        foreach (var row in rows.Split('\n'))
        {
            var a = Regex.Split(row.Trim(), @"\s+");
            if (a.Length < 5 || !a[0].StartsWith("TCP") || !a[2].Contains(":")) continue;
            if (pids.Contains(a[4]) && a[1].StartsWith("127.0.0.1:") && a[2].EndsWith(":0") &&
                ushort.TryParse(a[1].Split(':')[1], out var port)) ports.Add(port);
            if (a[3] == "ESTABLISHED" && (a[1].EndsWith(":3389") || a[2].EndsWith(":3389"))) rdp.Add(Host(a[2]));
        }
    }

    internal static Discovery Read()
    {
        var result = new Discovery();
        var ports = new HashSet<int>();
        var rdp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pids = Process.GetProcessesByName("SSRRAY").Select(p => p.Id.ToString()).ToArray();
        ReadSockets(Run(Path.Combine(Environment.SystemDirectory, "netstat.exe"), "-ano"), pids, ports, rdp);
        var ok = ports.Where(Socks).ToList();
        if (ok.Count == 1) result.Port = ok[0];
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var data = Path.Combine(local, @"SSRRAY\data.json");
        try { if (File.Exists(data)) result.Tun = Regex.IsMatch(File.ReadAllText(data), "\"tun\"\\s*:\\s*true"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var dirs = new[]{Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),local};
        string path = dirs.Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d, @"Tailscale\tailscale.exe")).FirstOrDefault(File.Exists);
        if (path == null) throw new FileNotFoundException("未在标准位置找到 Tailscale。");
        var tail = new JavaScriptSerializer { MaxJsonLength = 16777216 }.Deserialize<TailState>(Run(path, "status --json"));
        if (tail?.BackendState != "Running" || tail.Peer == null) throw new InvalidOperationException("请先连接 Tailscale，再重新检测。");
        foreach (var p in tail.Peer.Values)
        {
            if (p.TailscaleIPs == null || !p.TailscaleIPs.Any()) continue;
            p.Rdp = p.TailscaleIPs.Any(rdp.Contains);
            if (p.Online || p.Rdp) result.Peers.Add(p);
        }
        result.Peers = result.Peers.OrderByDescending(p => p.Rdp).ThenBy(p => p.HostName).ToList();
        return result;
    }

    internal string Build(IEnumerable<Peer> peers)
    {
        if (Port < 1 || Port > 65535) throw new InvalidOperationException("请先连接 SSRRAY 并验证端口。");
        var routes = peers.Select(p => p.Route).Where(s => !string.IsNullOrEmpty(s)).Distinct().OrderBy(s => s).ToArray();
        using var r = new StreamReader(typeof(Discovery).Assembly.GetManifestResourceStream("template"), Encoding.UTF8);
        return r.ReadToEnd().Replace("__PORT__", Port.ToString()).Replace("__ROUTES__", new JavaScriptSerializer().Serialize(routes));
    }
}
