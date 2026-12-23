using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace XmrthGenerator;

internal sealed class Samples
{
    readonly List<long> times = new List<long>();
    internal int Lost { get; private set; }
    internal int Errors { get; private set; }
    internal int Attempts => times.Count + Lost + Errors;
    internal double? LossPercent => times.Count + Lost == 0 ? (double?)null : 100.0 * Lost / (times.Count + Lost);
    internal string Last { get; private set; } = "—";
    internal string Average => times.Any() ? times.Average().ToString("0.0") : "—";
    internal string Range => times.Any() ? times.Min() + " – " + times.Max() : "—";
    internal string Loss => LossPercent?.ToString("0.#") + (LossPercent.HasValue ? "%" : "—");
    internal void Add(long? ms)
    {
        if (ms.HasValue) times.Add(ms.Value);
        else Lost++;
        Last = ms?.ToString() ?? "未回应";
    }

    internal void Error() { Errors++; Last = "探测错误"; }

    internal static async Task<long?> PingOnce(IPAddress address)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(address, 1200);
        return reply.Status == IPStatus.Success ? reply.RoundtripTime : (long?)null;
    }

    // Each device has its own loop. A slow peer never delays samples for another one.
    internal static async Task<Samples> Measure(IPAddress address, int count, CancellationToken cancel,
        Action<Samples> report = null, Func<IPAddress, Task<long?>> probe = null, int pause = 350)
    {
        var stats = new Samples();
        probe ??= PingOnce;
        while (stats.Attempts < count && !cancel.IsCancellationRequested)
        {
            try { stats.Add(await probe(address)); }
            catch (PingException) { stats.Error(); }
            catch (System.Net.Sockets.SocketException) { stats.Error(); }
            report?.Invoke(stats);
            if (stats.Attempts < count && !cancel.IsCancellationRequested)
            {
                try { await Task.Delay(pause, cancel); }
                catch (OperationCanceledException) { break; }
            }
        }
        return stats;
    }
}
