using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PowerTracker
{
    public sealed class GpuReading
    {
        public string name;
        public double load;
        public double? temp, mem;
    }

    public static class Gpu
    {
        /// <summary>NVIDIA's own library if there is one, else the counters that Task Manager uses (load only).</summary>
        public static GpuReading Read(bool onBattery)
        {
            // Asking the NVIDIA driver wakes a laptop's second GPU, so leave it asleep on battery.
            if (!onBattery)
            {
                try { var r = Nvidia(); if (r != null) return r; }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                catch (BadImageFormatException) { }
            }
            var name = BiggestAdapter();
            var load = name == null ? null : WindowsLoad();
            return load == null ? null : new GpuReading { name = name, load = load.Value };
        }

        // --- NVIDIA -------------------------------------------------------------------------------
        [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)] private struct MemoryInfo { public ulong Total, Free, Used; }
        private const string Nvml = "nvml.dll";
        [DllImport(Nvml, EntryPoint = "nvmlInit_v2"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Init();
        [DllImport(Nvml, EntryPoint = "nvmlShutdown"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Shutdown();
        [DllImport(Nvml, EntryPoint = "nvmlDeviceGetHandleByIndex_v2"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Handle(uint index, out IntPtr device);
        [DllImport(Nvml, EntryPoint = "nvmlDeviceGetUtilizationRates"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Rates(IntPtr device, out Utilization u);
        [DllImport(Nvml, EntryPoint = "nvmlDeviceGetTemperature"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Temperature(IntPtr device, int sensor, out uint celsius);
        [DllImport(Nvml, EntryPoint = "nvmlDeviceGetMemoryInfo"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Memory(IntPtr device, out MemoryInfo m);
        [DllImport(Nvml, EntryPoint = "nvmlDeviceGetName", CharSet = CharSet.Ansi), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int Name(IntPtr device, StringBuilder name, uint length);

        private static GpuReading Nvidia()
        {
            if (Init() != 0) return null;
            try
            {
                if (Handle(0, out var device) != 0 || Rates(device, out var use) != 0) return null;
                var name = new StringBuilder(96);
                Name(device, name, (uint)name.Capacity);
                return new GpuReading
                {
                    name = Short(name.ToString()),
                    load = use.Gpu,
                    temp = Temperature(device, 0, out var t) == 0 ? t : (double?)null,
                    mem = Memory(device, out var m) == 0 && m.Total > 0 ? 100.0 * m.Used / m.Total : (double?)null,
                };
            }
            finally { Shutdown(); }
        }

        // --- Any brand ----------------------------------------------------------------------------
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
        private const uint FormatDouble = 0x200, MoreData = 0x800007D2;
        private const int ItemSize = 24; // name pointer, status, value: the same on 32 and 64 bits

        /// <summary>Like Task Manager: add up the processes on each engine, and take the busiest engine.</summary>
        public static double? WindowsLoad()
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out var query) != 0) return null;
            var items = IntPtr.Zero;
            try
            {
                if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out var counter) != 0) return null;
                PdhCollectQueryData(query);
                Thread.Sleep(1000);
                PdhCollectQueryData(query);
                uint size = 0;
                if (PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out _, IntPtr.Zero) != MoreData) return null;
                items = Marshal.AllocHGlobal((int)size);
                if (PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out var count, items) != 0) return null;
                var engines = new Dictionary<string, double>();
                for (var i = 0; i < count; i++)
                {
                    var item = items + i * ItemSize;
                    if (Marshal.ReadInt32(item, 8) > 1) continue; // no valid value for this process
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                    var at = name.IndexOf("luid_", StringComparison.Ordinal);
                    if (at < 0) continue;
                    var engine = name.Substring(at);
                    engines.TryGetValue(engine, out var sum);
                    engines[engine] = sum + BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                }
                return engines.Count == 0 ? (double?)null : Math.Min(100, engines.Values.Max());
            }
            finally
            {
                if (items != IntPtr.Zero) Marshal.FreeHGlobal(items);
                PdhCloseQuery(query);
            }
        }

        public static string BiggestAdapter()
        {
            string best = null;
            long bestMemory = 0; // virtual displays (remote desktop, Parsec) have no memory of their own
            using (var cards = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            {
                foreach (var id in cards?.GetSubKeyNames().Where(n => n.All(char.IsDigit)) ?? Enumerable.Empty<string>())
                    using (var card = cards.OpenSubKey(id))
                        if (card?.GetValue("HardwareInformation.qwMemorySize") is long memory && memory > bestMemory)
                        {
                            bestMemory = memory;
                            best = card.GetValue("DriverDesc") as string;
                        }
            }
            return best == null ? null : Short(best);
        }

        private static string Short(string name) =>
            name.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("(TM)", "").Replace("(R)", "").Trim();
    }
}
