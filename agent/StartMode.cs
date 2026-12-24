using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace BatWatch
{
    /// <summary>Whether BatWatch starts with Windows: the start type of its service. The icon by the clock follows it.</summary>
    public static class StartMode
    {
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool ChangeServiceConfigW(IntPtr service, uint type, uint start, uint error, string path, string group, IntPtr tag, string dependencies, string account, string password, string displayName);
        private const uint NoChange = 0xFFFFFFFF;

        public static bool WithWindows
        {
            get
            {
                try { using (var s = new ServiceController(TrackerService.Id)) return s.StartType == ServiceStartMode.Automatic; }
                catch (InvalidOperationException) { return true; } // not installed
            }
            set
            {
                using (var s = new ServiceController(TrackerService.Id))
                using (var handle = s.ServiceHandle)
                    if (!ChangeServiceConfigW(handle.DangerousGetHandle(), NoChange, (uint)(value ? ServiceStartMode.Automatic : ServiceStartMode.Manual), NoChange, null, null, IntPtr.Zero, null, null, null, null))
                        throw new Win32Exception();
            }
        }
    }
}
