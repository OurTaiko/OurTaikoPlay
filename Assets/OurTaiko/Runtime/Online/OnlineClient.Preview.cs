using System.Threading;
using System.Threading.Tasks;

namespace OurTaiko.Online
{
    public sealed partial class OnlineClient
    {
        /// <summary>
        /// The path of the selected chart's preview excerpt in the object cache, downloaded first
        /// when it is not there; PREVIEW_UNAVAILABLE when the chart has none.
        /// Resource manifests are fetched on each selection; only verified content is cached.
        /// Never construct a URL from the catalog's bucket key or forward API credentials.
        /// Without the server, the preview excerpt cached while online plays (never the full audio).
        /// </summary>
        /// <returns>
        /// The path, and the level of the whole song as the server gives it: the excerpt alone measures
        /// louder or quieter, and plays at its song's.
        /// </returns>
        public async Task<(string Path, AudioLevel Level)> PreparePreviewAsync(OnlineChart selected, CancellationToken cancel = default)
        {
            var endpoint = ConnectedEndpoint(selected.Server);
            if (endpoint == null)
            {
                var cached = Offline.Get(selected.Server, selected.Id) ?? throw new OnlineException("SERVER_NOT_CONNECTED");
                if (cached.PreviewHash == null) throw new OnlineException("PREVIEW_UNAVAILABLE");
                string kept = await CachedObjectAsync(cached.PreviewHash, cached.PreviewSize, cancel, new FileProgress(), () => { });
                return (kept, await CacheWork(() => StoredLevel(cached.AudioHash), cancel));
            }
            await endpoint.Transport.WaitAsync(cancel);
            try
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var manifest = await endpoint.ResourcesAsync(selected.Id, cancel);
                    var resource = manifest.Preview;
                    if (resource == null) throw new OnlineException("PREVIEW_UNAVAILABLE");
                    try
                    {
                        string path = await EnsureObjectAsync(endpoint, resource, cancel);
                        cancel.ThrowIfCancellationRequested();
                        return (path, manifest.Level ?? await CacheWork(() => StoredLevel(manifest.Audio.Hash), cancel));
                    }
                    catch (HttpStatusException e) when (attempt == 0 && (e.Status == 403 || e.Status == 404)) { }
                }
            }
            finally { endpoint.Transport.Release(); }
            throw new OnlineException("PREVIEW_UNAVAILABLE");
        }
    }
}
