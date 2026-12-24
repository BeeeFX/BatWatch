using System.Reflection;
using System.ServiceProcess;

namespace BatWatch
{
    public sealed class TrackerService : ServiceBase
    {
        public const string Id = "BatWatch";
        private const int AcceptPreShutdown = 0x100, PreShutdown = 0x0F;
        private Tracker tracker;

        public TrackerService()
        {
            ServiceName = Id;
            CanHandlePowerEvent = true;
            CanShutdown = true;
            // "Pre-shutdown" comes while the network still works, but ServiceBase has no switch for it.
            var accepted = typeof(ServiceBase).GetField("acceptedCommands", BindingFlags.Instance | BindingFlags.NonPublic);
            if (accepted != null) accepted.SetValue(this, (int)accepted.GetValue(this) | AcceptPreShutdown);
        }

        protected override void OnStart(string[] args)
        {
            var config = Config.Load();
            if (config == null) return; // installed, but not linked to a relay yet: Pairing restarts us
            tracker = new Tracker(config, s => s.Save());
            tracker.Start();
        }

        protected override void OnCustomCommand(int command)
        {
            if (command != PreShutdown) return;
            tracker?.GoingDown(shutdown: true);
            Stop(); // Windows waits for this before it goes on
        }

        protected override void OnShutdown() => tracker?.GoingDown(shutdown: true);

        protected override bool OnPowerEvent(PowerBroadcastStatus status)
        {
            if (status == PowerBroadcastStatus.Suspend) tracker?.GoingDown(shutdown: false);
            else if (status == PowerBroadcastStatus.ResumeAutomatic) tracker?.Woke();
            return true;
        }

        protected override void OnStop() { tracker?.Dispose(); tracker = null; }
    }
}
