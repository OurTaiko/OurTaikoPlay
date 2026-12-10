using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;

namespace OurTaiko.Online
{
    /// <summary>
    /// A signed-in player's 演奏バトル progress on the site (OurTaikoNet internal/battle, GET and PUT
    /// /api/v2/game/battle/{series}), so that another device goes on from it; each series is kept
    /// apart, as on the device (BattleProgress.Prefix). The game works the progress out and
    /// keeps it on the device (BattleProgress); the site only keeps a copy, with the
    /// revision it was written at. Sync brings the two together: what the site keeps is merged
    /// into the device's, and the result is sent when it differs. A write made from an older
    /// revision is refused (409), and the two are merged again.
    ///
    /// It never fails a screen: a guest, an unreachable site or a refused write leave the device's
    /// progress as it is, to be sent at the next sync.
    /// </summary>
    public static class BattleSaves
    {
        const string Path = "/api/v2/game/battle/";
        const int Attempts = 3;

        /// <summary>
        /// Brings a side's progress in a series together with the site's (SyncAsync). A field, so
        /// a test can stand in for the site.
        /// </summary>
        public static Func<Side, BattleSeries, CancellationToken, Task<bool>> Sync = SyncAsync;
        public static void Reset() => Sync = SyncAsync;

        /// <summary>The server a seat's signed-in player keeps progress on; null for a guest or with none connected.</summary>
        static OnlineEndpoint EndpointOf(int seat)
        {
            var client = OnlineManager.Instance != null ? OnlineManager.Instance.Client : null;
            return client?.Endpoints.FirstOrDefault(e => e.IsConnected && e.Seats[seat].IsAuthenticated);
        }

        /// <summary>Whether the side's player has an account whose progress the site can keep.</summary>
        public static bool SignedIn(Side side) => EndpointOf(side.Index()) != null;

        /// <summary>
        /// Merges what the site keeps into the device's progress in `series` and sends the result
        /// when it differs, reading again when another device wrote first (Attempts times at most).
        /// </summary>
        /// <returns>Whether the device and the site now hold the same progress in `series`.</returns>
        static async Task<bool> SyncAsync(Side side, BattleSeries series, CancellationToken cancel)
        {
            if (series == null) throw new ArgumentNullException(nameof(series));
            int seat = side.Index();
            var endpoint = EndpointOf(seat);
            if (endpoint == null) return false;
            string path = Path + series.Id;
            try
            {
                for (int attempt = 0; attempt < Attempts; attempt++)
                {
                    var kept = Json.Parse(await endpoint.AuthorizedAsync(path, cancel: cancel, seat: seat));
                    long revision = (long?)kept["revision"] ?? 0;
                    // The player may have left the seat while the site answered.
                    if (!endpoint.Seats[seat].IsAuthenticated) return false;
                    var progress = BattleProgress.For(side, series);
                    if (!progress.Merge(kept["state"] as JObject)) return true;
                    string body = new JObject { ["revision"] = revision, ["state"] = progress.Export() }.ToString(Newtonsoft.Json.Formatting.None);
                    try
                    {
                        await endpoint.AuthorizedAsync(path, body, cancel: cancel, seat: seat, method: HttpMethod.Put);
                        return true;
                    }
                    // Another device wrote first: read what it wrote and merge again.
                    catch (HttpStatusException error) when (error.Status == 409) { }
                }
                Log.Warn("Battle", "The progress was not saved on the site: it kept changing there");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) when (error is OnlineException || error is Newtonsoft.Json.JsonException)
            {
                Log.Warn("Battle", "The progress was not brought together with the site's: " + error.Message);
            }
            return false;
        }
    }
}
