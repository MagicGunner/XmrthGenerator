using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using XmrthGenerator;

static class Tests
{
    static int passed;
    static void Expect(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        Console.WriteLine("PASS " + label); passed++;
    }

    static async Task Stats()
    {
        var target = IPAddress.Loopback;
        var samples = new Queue<long?>(new long?[] { 0, 20, null, 40 });
        var s = await Samples.Measure(target, 4, CancellationToken.None, null, _ => Task.FromResult(samples.Dequeue()), 0);
        Expect(s.Attempts == 4 && s.LossPercent == 25 && s.Range == "0 – 40" && double.Parse(s.Average) == 20, "partial loss and zero latency");
        s = await Samples.Measure(target, 3, CancellationToken.None, null, _ => Task.FromResult<long?>(null), 0);
        Expect(s.LossPercent == 100 && s.Average == "—" && s.Range == "—", "all missing");
        s = await Samples.Measure(target, 2, CancellationToken.None, null, _ => throw new PingException("local"), 0);
        Expect(s.Errors == 2 && s.LossPercent == null && s.Lost == 0, "local error excluded");
        using var c = new CancellationTokenSource();
        s = await Samples.Measure(target, 20, c.Token, _ => c.Cancel(), _ => Task.FromResult<long?>(5));
        Expect(s.Attempts == 1 && s.Last == "5", "cancel preserves partial results");
        var local = await Samples.Measure(target, 2, CancellationToken.None, null, null, 0);
        Expect(local.Errors == 0 && local.Lost == 0, "real loopback ping");
    }

    static Discovery Fixture() => new Discovery
    {
        Port = 17890,
        Peers = new List<Peer>{
        new Peer{HostName="Office-PC",Rdp=true,CurAddr="10.0.0.8:4000",TailscaleIPs=new[]{"100.64.0.8"}},
        new Peer{HostName="Studio",CurAddr="1.2.3.4:41641",TailscaleIPs=new[]{"100.64.0.9"}},
        new Peer{HostName="Laptop",Active=true,Relay="fra",TailscaleIPs=new[]{"100.64.0.10"}}}
    };

    static void Rules()
    {
        var d = Fixture();
        var ports = new HashSet<int>(); var peers = new HashSet<string>();
        Discovery.ReadSockets("TCP 127.0.0.1:17890 0.0.0.0:0 LISTENING 42\nTCP 127.0.0.1:7890 0.0.0.0:0 LISTENING 5\n" +
          "TCP 100.64.0.7:3389 100.64.0.8:5000 ESTABLISHED 99\nTCP 100.64.0.7:4900 100.64.0.9:3389 ESTABLISHED 100\n" +
          "TCP 100.64.0.7:4901 100.64.0.10:3389 TIME_WAIT 0", new[] { "42" }, ports, peers);
        Expect(ports.SetEquals(new[] { 17890 }) && peers.SetEquals(new[] { "100.64.0.8", "100.64.0.9" }), "listener and both RDP directions");
        Expect(d.Peers[0].Route == "" && d.Peers[1].Route == "1.2.3.4/32" && d.Peers[2].Route == null, "LAN, public, relay");
        Expect(Discovery.RouteFor("[2606:4700::1]:22") == "2606:4700::1/128", "IPv6 endpoint");
        Expect(new[] { null, "", "0.0.0.0:60", "bad:0", "100.64.0.1:80", "198.18.0.5:19", "[::1]:50", "127.0.0.1:9" }.All(a => Discovery.RouteFor(a) == null), "skip invalid and special addresses");
        var code = d.Build(d.Peers.Concat(d.Peers));
        Expect(code.Split(new[] { "1.2.3.4/32" }, StringSplitOptions.None).Length == 2 && !code.Contains("10.0.0.8") && !code.Contains("Office-PC"), "deduplicate routes, no hostnames");
        Expect(!code.Contains("__PORT__") && !code.Contains("__ROUTES__") && code.Contains("port:17890") && code.Contains("ChatGPT.exe,AI-Exit") && !code.Contains("chatgpt.com") && !code.Contains("AI-Auto"), "desktop-only manual rules");
        d.Port = 0;
        try { d.Build(d.Peers); throw new Exception("invalid port accepted"); } catch (InvalidOperationException) { Expect(true, "missing proxy blocks export"); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Rules(); Stats().GetAwaiter().GetResult();
            if (args.Length == 2 && args[0] == "--preview")
            {
                Application.EnableVisualStyles();
                using var form = new Dashboard(Fixture);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-10000, -10000);
                Exception failure = null;
                form.Shown += async (s, e) =>
                {
                    try
                    {
                        for (int i = 0; i < 100 && !form.SelectedRows().Any(); i++) await Task.Delay(50);
                        Expect(form.SelectedRows().Count() == 1, "only RDP preselected");
                        var grid = form.SelectedRows().First().DataGridView;
                        Expect(!grid.Columns[0].ReadOnly && grid.Columns[1].ReadOnly, "selection editable only");
                        var stats = new Samples(); stats.Add(14); stats.Add(26);
                        Dashboard.UpdateRow(grid.Rows[0], stats);
                        await Task.Delay(150);
                        using var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height);
                        form.Controls[0].DrawToBitmap(bitmap, form.ClientRectangle);
                        bitmap.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                        // Exercise the actual UI test loop using loopback, without a proxy.
                        ((Peer)grid.Rows[0].Tag).TailscaleIPs = new[] { "127.0.0.1" };
                        var toolbar = form.Controls[0].Controls.OfType<FlowLayoutPanel>()
                            .Single(bar => bar.Controls.OfType<NumericUpDown>().Any());
                        toolbar.Controls.OfType<NumericUpDown>().Single().Value = 2;
                        await form.Measure();
                        Expect((int)grid.Rows[0].Cells[4].Value == 2 &&
                            (string)grid.Rows[0].Cells[8].Value == "0%", "UI completed live loopback test");
                        Expect((int)grid.Rows[1].Cells[4].Value == 0, "unselected peer not tested");
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { form.Close(); }
                };
                Application.Run(form);
                if (failure != null) throw failure;
            }
            Console.WriteLine(passed + " checks passed"); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
