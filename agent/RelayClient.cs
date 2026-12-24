using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace PowerTracker
{
    public sealed class RelayClient : IDisposable
    {
        private readonly HttpClient http;
        private readonly string relay;

        public RelayClient(string relay, string secret)
        {
            this.relay = relay;
            var point = ServicePointManager.FindServicePoint(new Uri(relay));
            point.Expect100Continue = false;
            // Keep the connection open between two reports: at shutdown there may be no time (or DNS) for a new one.
            point.MaxIdleTime = 5 * 60 * 1000;
            http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        }

        /// <summary>Sends JSON and returns the status and the reply. Throws if the relay cannot be reached in time.</summary>
        public (HttpStatusCode status, Dictionary<string, object> body) Post(string path, object data, int timeoutMs, CancellationToken stop = default)
        {
            var json = new JavaScriptSerializer();
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            using (var content = new StringContent(json.Serialize(data), Encoding.UTF8, "application/json"))
            {
                limit.CancelAfter(timeoutMs);
                using (var r = http.PostAsync(relay + path, content, limit.Token).GetAwaiter().GetResult())
                {
                    Dictionary<string, object> body = null;
                    try { body = json.Deserialize<Dictionary<string, object>>(r.Content.ReadAsStringAsync().GetAwaiter().GetResult()); }
                    catch (ArgumentException) { } // not JSON, such as an error page
                    catch (InvalidOperationException) { }
                    return (r.StatusCode, body);
                }
            }
        }

        public void Dispose() => http.Dispose();
    }
}
