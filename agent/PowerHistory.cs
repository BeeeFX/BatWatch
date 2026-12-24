using System;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;

namespace PowerTracker
{
    /// <summary>
    /// Since when this PC is on. With Windows "fast startup" the uptime counter goes on across a shutdown,
    /// so the System log is asked too: it notes each start and each wake.
    /// </summary>
    public static class PowerHistory
    {
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
        [DllImport("kernel32.dll")] private static extern bool QueryUnbiasedInterruptTime(out ulong hundredNs);

        /// <summary>Milliseconds that this PC was awake: stands still during sleep.</summary>
        public static long AwakeMs() { QueryUnbiasedInterruptTime(out var t); return (long)(t / 10000); }

        public static DateTime OnSince()
        {
            var since = DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64());
            foreach (var query in new[] {
                "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]",
                "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]" })
            {
                var t = LastEvent(query);
                if (t > since && t <= DateTime.UtcNow) since = t.Value;
            }
            return since;
        }

        /// <summary>
        /// "Shut down" with fast startup reaches a service as a sleep. Windows logs event 1074 when someone
        /// asks for a shutdown, so a fresh one tells the two apart.
        /// </summary>
        public static bool ShutdownWasAsked(DateTime onSince)
        {
            var t = LastEvent("*[System[Provider[@Name='User32'] and EventID=1074]]");
            return t > onSince && t > DateTime.UtcNow.AddMinutes(-3);
        }

        private static DateTime? LastEvent(string xpath)
        {
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath) { ReverseDirection = true }))
                using (var e = reader.ReadEvent())
                    return e?.TimeCreated?.ToUniversalTime();
            }
            catch (EventLogException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
