using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace PowerTracker
{
    /// <summary>Average CPU load since the last call.</summary>
    public sealed class CpuMeter
    {
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        private long lastIdle, lastTotal;
        public CpuMeter() { Read(); }
        public double Read()
        {
            GetSystemTimes(out var idle, out var kernel, out var user);
            long total = kernel + user, dIdle = idle - lastIdle, dTotal = total - lastTotal; // kernel time includes idle time
            lastIdle = idle; lastTotal = total;
            return dTotal <= 0 ? 0 : 100.0 * (dTotal - dIdle) / dTotal;
        }
    }

    public static class Machine
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
        }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint QueryDosDevice(string name, StringBuilder target, int max);

        public static (double usedPercent, double totalGb) Memory()
        {
            var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            GlobalMemoryStatusEx(ref m);
            return (100.0 * (m.TotalPhys - m.AvailPhys) / Math.Max(1, m.TotalPhys), m.TotalPhys / 1073741824.0);
        }

        public static object[] Disks() => DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && !IsAlias(d.Name))
            .Select(d =>
            {
                try { return new { name = d.Name.TrimEnd('\\'), freeGb = Math.Round(d.TotalFreeSpace / 1073741824.0), totalGb = Math.Round(d.TotalSize / 1073741824.0) }; }
                catch (IOException) { return null; }                 // locked by BitLocker, or gone
                catch (UnauthorizedAccessException) { return null; }
            })
            .Where(d => d != null).Cast<object>().ToArray();

        /// <summary>A letter made with "subst" is a folder of another disk, not a disk.</summary>
        private static bool IsAlias(string drive)
        {
            var target = new StringBuilder(512);
            return QueryDosDevice(drive.TrimEnd('\\'), target, target.Capacity) > 0 && target.ToString().StartsWith(@"\??\");
        }
    }

    /// <summary>Quality of the connection: one ping every few seconds, summed up over the last minute.</summary>
    public sealed class NetMeter
    {
        private static readonly IPAddress Target = IPAddress.Parse("1.1.1.1");
        private const int Window = 12, TimeoutMs = 2000;
        private readonly Queue<double?> samples = new Queue<double?>();
        private int icmpFailures;

        public void Sample()
        {
            double? ms = null;
            if (icmpFailures < Window)
            {
                ms = Icmp();
                icmpFailures = ms == null ? icmpFailures + 1 : 0;
            }
            // Some networks drop every ping: then time how long a connection takes to open.
            else ms = Tcp();
            samples.Enqueue(ms);
            while (samples.Count > Window) samples.Dequeue();
        }

        public void Reset() { samples.Clear(); icmpFailures = 0; }

        public object Read()
        {
            var good = samples.Where(s => s != null).Select(s => s.Value).ToArray();
            if (good.Length == 0) return new { type = LinkType() };
            var sorted = good.OrderBy(x => x).ToArray();
            var jitter = good.Length < 2 ? 0 : good.Skip(1).Zip(good, (a, b) => Math.Abs(a - b)).Average();
            return new
            {
                ping = sorted[sorted.Length / 2],
                jitter,
                loss = 100.0 * (samples.Count - good.Length) / samples.Count,
                type = LinkType(),
            };
        }

        private static double? Icmp()
        {
            try
            {
                using (var p = new Ping())
                {
                    var r = p.Send(Target, TimeoutMs);
                    return r.Status == IPStatus.Success ? r.RoundtripTime : (double?)null;
                }
            }
            catch (PingException) { return null; }
        }

        private static double? Tcp()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (var c = new TcpClient())
                    return c.ConnectAsync(Target, 443).Wait(TimeoutMs) ? watch.Elapsed.TotalMilliseconds : (double?)null;
            }
            catch (AggregateException) { return null; }
        }

        /// <summary>Kind of the adapter that really carries the traffic (not a virtual one beside it).</summary>
        private static string LinkType()
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect(Target, 53); // sends nothing: only picks the route
                    var local = ((IPEndPoint)s.LocalEndPoint).Address;
                    var card = NetworkInterface.GetAllNetworkInterfaces()
                        .FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(local)));
                    switch (card?.NetworkInterfaceType)
                    {
                        case null: return null;
                        case NetworkInterfaceType.Wireless80211: return "Wi-Fi";
                        case NetworkInterfaceType.Ethernet:
                        case NetworkInterfaceType.GigabitEthernet: return "Ethernet";
                        case NetworkInterfaceType.Wwanpp:
                        case NetworkInterfaceType.Wwanpp2: return "Mobile";
                        default: return "VPN";
                    }
                }
            }
            catch (SocketException) { return null; }
            catch (NetworkInformationException) { return null; }
        }
    }
}
