using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    /// <summary>One of a player's own playlists, asked about with a chart in mind (OnlineClient.OwnPlaylistsAsync).</summary>
    public sealed class OwnPlaylist
    {
        public string Id = "", Name = "";
        /// <summary>The chart is in it.</summary>
        public bool HasChart;
        /// <summary>It holds as many charts as the server allows.</summary>
        public bool IsFull;
    }

    /// <remarks>
    /// A player's own playlists and putting a chart in one, the website's own
    /// (GET /api/v2/game/me/playlists, PUT /api/v2/game/playlists/{id}/items/{chart}). The folders song
    /// select makes of them are apart (Playlists): those leave out the empty ones.
    /// </remarks>
    public sealed partial class OnlineClient
    {
        /// <summary>
        /// The seat's own playlists, the empty and private ones too, in the server's order. null when
        /// they cannot be told: the server is not connected or the seat not signed in there, the
        /// server has no such call, or the request failed.
        /// </summary>
        public async Task<IReadOnlyList<OwnPlaylist>> OwnPlaylistsAsync(OnlineChart chart, int seat = 0, CancellationToken cancel = default)
        {
            var endpoint = chart != null ? ConnectedEndpoint(chart.Server) : null;
            if (endpoint == null || !endpoint.Seats[seat].IsAuthenticated) return null;
            try
            {
                var reply = Json.Parse(await endpoint.AuthorizedAsync("/api/v2/game/me/playlists?chart=" + System.Uri.EscapeDataString(chart.Id), cancel: cancel, seat: seat));
                if (!(reply["owned"] is JArray owned)) throw new OnlineException("API_PLAYLIST_INVALID");
                long most = Json.Number(reply, "maxItems");
                var playlists = new List<OwnPlaylist>();
                foreach (var item in owned)
                    playlists.Add(new OwnPlaylist
                    {
                        Id = Json.Str(item, "id"), Name = Json.Str(item, "name"), IsFull = Json.Number(item, "chartCount") >= most,
                        HasChart = item["containsChart"] is JValue has && has.Type == JTokenType.Boolean && (bool)has,
                    });
                return playlists;
            }
            catch (OnlineException error)
            {
                Log.Debug("Online", "Own playlists for " + chart.Id + " not read: " + error.Message);
                return null;
            }
        }

        /// <summary>
        /// Puts the chart in one of the seat's own playlists; one it is in already stays as it is.
        /// False when the server did not do it.
        /// </summary>
        public async Task<bool> AddToPlaylistAsync(OnlineChart chart, string playlist, int seat = 0, CancellationToken cancel = default)
        {
            var endpoint = chart != null ? ConnectedEndpoint(chart.Server) : null;
            if (endpoint == null || !endpoint.Seats[seat].IsAuthenticated) return false;
            try
            {
                await endpoint.AuthorizedAsync("/api/v2/game/playlists/" + System.Uri.EscapeDataString(playlist) + "/items/" + System.Uri.EscapeDataString(chart.Id),
                    cancel: cancel, seat: seat, method: HttpMethod.Put);
                return true;
            }
            catch (OnlineException error)
            {
                Log.Warn("Online", "Chart " + chart.Id + " not added to a playlist: " + error.Message);
                return false;
            }
        }

        /// <summary>
        /// Reads 1P's playlists of a server again (Playlists). False when they stay as they were: 1P
        /// is not signed in there, or the request failed.
        /// </summary>
        public async Task<bool> ReloadPlaylistsAsync(string server, CancellationToken cancel = default)
        {
            var endpoint = ConnectedEndpoint(server);
            if (endpoint == null) return false;
            await endpoint.Transport.WaitAsync(cancel);
            try
            {
                var seat = endpoint.Seats[0];
                if (!seat.IsAuthenticated) return false;
                var session = seat.Session;
                var playlists = await PersonalPlaylistsAsync(endpoint, cancel);
                lock (sync)
                {
                    // Signed out, or someone else signed in, while the answer was on its way.
                    if (seat.Session != session) return false;
                    SetPersonalPlaylists(endpoint, playlists);
                }
            }
            catch (OnlineException error)
            {
                Log.Warn("Online", "Playlists of " + endpoint.Config.DisplayName + " not read again: " + error.Message);
                return false;
            }
            finally { endpoint.Transport.Release(); }
            Interlocked.Increment(ref revision);
            return true;
        }

        /// <summary>GET /game/playlists of 1P, as received.</summary>
        static async Task<JToken> PersonalPlaylistsAsync(OnlineEndpoint e, CancellationToken cancel)
            => Json.Parse(await e.AuthorizedAsync("/api/v2/game/playlists", cancel: cancel))["playlists"];

        /// <summary>1P's own playlists as received; null for none. Called with `sync` held.</summary>
        void SetPersonalPlaylists(OnlineEndpoint e, JToken playlists)
        {
            if (playlists == null) personalPlaylists.Remove(e.Id);
            else personalPlaylists[e.Id] = playlists.DeepClone(); // a node of the answer it came in would hold all of it in memory
            ReadPersonalPlaylists(e);
        }
    }
}
