using System;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;

namespace OurTaiko.World
{
    /// <summary>Where a cabinet's screen has the songs and the players' looks from: the site (SiteWatchSource), or a trial's own.</summary>
    public interface IWatchSource
    {
        /// <summary>The song as the game knows it, for its titles and jacket; null when it cannot be had.</summary>
        SongDefinition Find(Song song);
        /// <summary>The song's playable chart.</summary>
        Task<string> LoadAsync(Song song, CancellationToken cancel);
        /// <summary>The song's music, to be heard from a place in seconds on; null when it has none.</summary>
        Task<SongAudio> OpenMusicAsync(Song song, double from, CancellationToken cancel);
        /// <summary>Asks for a player's nameplate and Don.</summary>
        void Dress(RemotePartner partner, Phase phase);
    }

    public sealed class SiteWatchSource : IWatchSource
    {
        public SongDefinition Find(Song song)
        {
            try { return Known(song); }
            // A cabinet's room names the chart alone but for the moment its players load it: one outside the game's own
            // lists is then known by the titles the room gives.
            catch (WorldException) { return null; }
        }

        static SongDefinition Known(Song song) => SiteRooms.SongOf(song.Source, song.ChartId, song.ChartJson.ToStringUtf8(), WorldException.Of);

        public async Task<string> LoadAsync(Song song, CancellationToken cancel)
        {
            var online = OnlineManager.EnsureInstance();
            return (await online.Client.PrepareAsync(online.ChartOf(Known(song)), cancel, audio: false)).Tja;
        }

        public Task<SongAudio> OpenMusicAsync(Song song, double from, CancellationToken cancel)
        {
            var online = OnlineManager.EnsureInstance();
            return online.Client.OpenAudioAsync(online.ChartOf(Known(song)), from, cancel);
        }

        public void Dress(RemotePartner partner, Phase phase) => partner.Fetch(phase);
    }
}
