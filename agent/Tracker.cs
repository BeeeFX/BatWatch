using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace BatWatch
{
    /// <summary>The work of the service: measure, report each minute, and say so before the PC goes down.</summary>
    public sealed class Tracker : IDisposable
    {
        private const int TickMs = 5000, ReportMs = 60000, RetryMs = 15000, UnknownMs = 600000;
        private readonly Config config;
        private readonly RelayClient relay;
        private readonly Action<Status> publish;
        private readonly Status last = new Status { version = Updater.Current.ToString(3) };
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private readonly object sending = new object();
        private readonly Thread worker;
        private CancellationTokenSource report = new CancellationTokenSource();
        private DateTime onSince;
        private volatile bool resumed;
        private long goingDownAt = -1; // AwakeMs when we said "going down", or -1

        public Tracker(Config config, Action<Status> publish)
        {
            this.config = config;
            this.publish = publish;
            last.name = config.Name;
            relay = new RelayClient(config.Relay, config.Key);
            worker = new Thread(Loop) { IsBackground = true, Name = "tracker" };
        }

        public void Start() => worker.Start();

        private void Say(string text, bool ok = false)
        {
            last.text = text; last.ok = ok; last.at = DateTime.UtcNow;
            publish(last);
        }

        private void Loop()
        {
            onSince = PowerHistory.OnSince();
            var cpu = new CpuMeter();
            var net = new NetMeter();
            GpuReading gpu = null;
            long nextReport = 0, nextGpu = 0;
            for (var i = 0; i < 3 && config.SendNet; i++) net.Sample(); // enough for a first report right after the start
            do
            {
                try
                {
                    var now = PowerHistory.AwakeMs();
                    if (resumed) { resumed = false; net.Reset(); nextReport = nextGpu = 0; }
                    // Said "going down" but still here 2 minutes later: it did not happen, so go on.
                    var down = Interlocked.Read(ref goingDownAt);
                    if (down >= 0 && now - down > 120000) { Interlocked.Exchange(ref goingDownAt, -1); down = -1; }
                    if (down >= 0) continue;

                    if (config.SendNet) net.Sample();
                    if (config.SendGpu && now >= nextGpu) { gpu = Gpu.Read(OnBattery()); nextGpu = now + ReportMs / 2; }
                    if (now >= nextReport) nextReport = now + Report(cpu, net, gpu) - TickMs / 2;
                }
                catch (Exception e) { Say("Erreur : " + e.Message); } // one bad reading must not end the service
            } while (!stop.WaitOne(TickMs));
        }

        private static bool OnBattery() => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;

        private int Report(CpuMeter cpu, NetMeter net, GpuReading gpu)
        {
            var (ram, ramTotal) = Machine.Memory();
            last.cpu = cpu.Read(); last.ram = ram; last.gpu = gpu?.load;
            var data = new
            {
                name = config.Name,
                onForSec = (long)Math.Max(0, (DateTime.UtcNow - onSince).TotalSeconds),
                cpu = config.SendCpu ? last.cpu : (double?)null,
                ram = config.SendRam ? ram : (double?)null,
                ramTotalGb = config.SendRam ? Math.Round(ramTotal) : (double?)null,
                gpu = config.SendGpu ? gpu : null,
                disks = config.SendDisks ? Machine.Disks() : new object[0],
                net = config.SendNet ? net.Read() : null,
            };
            lock (sending)
            {
                if (Interlocked.Read(ref goingDownAt) >= 0) return RetryMs;
                try
                {
                    var (status, _) = relay.Post("/v1/report", data, 15000, report.Token);
                    if (status == HttpStatusCode.OK) { Say("Envoi réussi", true); return ReportMs; }
                    if (status == HttpStatusCode.Unauthorized) { Say("Le relais ne connaît plus ce PC : relance l'installation"); return UnknownMs; }
                    Say("Le relais a répondu " + (int)status);
                }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException || e is OperationCanceledException)
                {
                    Say("Relais injoignable");
                }
                return RetryMs;
            }
        }

        /// <summary>Called when Windows shuts down or sleeps. Has only a few seconds.</summary>
        public void GoingDown(bool shutdown)
        {
            if (Interlocked.Exchange(ref goingDownAt, PowerHistory.AwakeMs()) >= 0) return; // said already
            var kind = shutdown || PowerHistory.ShutdownWasAsked(onSince) ? "shutdown" : "sleep";
            report.Cancel(); // a report under way must not arrive after this
            lock (sending)
            {
                try { relay.Post("/v1/down", new { kind }, 3000); Say(kind == "sleep" ? "Mise en veille" : "Arrêt", true); }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException || e is OperationCanceledException) { Say("Arrêt non signalé"); }
                report = new CancellationTokenSource();
            }
        }

        public void Woke()
        {
            onSince = DateTime.UtcNow;
            Interlocked.Exchange(ref goingDownAt, -1);
            resumed = true;
        }

        public void Dispose()
        {
            stop.Set();
            report.Cancel();
            if (worker.IsAlive) worker.Join(5000);
            relay.Dispose();
        }
    }
}
