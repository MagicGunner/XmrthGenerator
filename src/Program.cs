using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XmrthGenerator;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Dashboard());
            return 0;
        }
        try
        {
            if (args.Length == 1 && args[0] == "--test")
                return Discovery.RouteFor("1.2.3.4:42") == "1.2.3.4/32" && Discovery.RouteFor("") == null ? 0 : 1;
            if (args.Length == 2 && args[0] == "--export")
            {
                var scan = Discovery.Read();
                var script = scan.Build(scan.Peers.Where(p => p.Rdp));
                using var writer = new StreamWriter(new FileStream(args[1], FileMode.CreateNew), new UTF8Encoding(false));
                writer.Write(script);
                return 0;
            }
            if (args.Length == 2 && args[0] == "--ping" && int.TryParse(args[1], out int count) && count >= 1 && count <= 300)
                return Check(count).GetAwaiter().GetResult();
            return 1;
        }
        catch (Exception e) { using var err = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)); err.WriteLine(e.Message); return 2; }
    }

    static async Task<int> Check(int count)
    {
        var peers = Discovery.Read().Peers.Where(p => p.Rdp).ToArray();
        if (peers.Length == 0) return 3;
        var results = await Task.WhenAll(peers.Select(p => Samples.Measure(IPAddress.Parse(p.IP), count, CancellationToken.None)));
        var latest = Discovery.Read();
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        Console.WriteLine("Device | Tailscale IP | Path | N | Avg ms | Min-Max ms | Loss | Errors");
        for (int i = 0; i < peers.Length; i++)
        {
            var p = peers[i];
            var s = results[i];
            var current = latest.Peers.FirstOrDefault(n => n.IP == p.IP);
            Console.WriteLine($"{p.HostName} | {p.IP} | {current?.PathText ?? "未知"} | {s.Attempts} | {s.Average} | {s.Range} | {s.Loss} | {s.Errors}");
        }
        return results.Any(r => r.Errors > 0 || r.Lost == count) ? 4 : 0;
    }
}
