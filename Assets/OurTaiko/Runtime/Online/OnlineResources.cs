using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace OurTaiko.Online
{
    public sealed class OnlineResource
    {
        /// <summary>
        /// Path is under the distribution root (Distribution), as version 2 of the API gives it.
        /// Format is a lyric file's extension (LyricFile.FormatExtension); null for other files.
        /// </summary>
        public string Path, Hash, ContentType, Format;
        public long Size;

        /// <summary>
        /// One entry of a resource manifest: which file of at most `limit` bytes to download and
        /// how to verify it.
        /// </summary>
        public static OnlineResource From(JObject item, long limit)
        {
            var r = new OnlineResource { Path = Json.Str(item, "path"), Hash = Json.Str(item, "sha256"),
                ContentType = Json.Str(item, "contentType"), Size = Json.Number(item, "size") };
            if (!Json.HexId(r.Hash, 64) || r.Size <= 0 || r.Size > limit) throw new OnlineException("RESOURCE_METADATA_INVALID");
            if (!Distribution.ValidPath(r.Path)) throw new OnlineException("RESOURCE_PATH_INVALID");
            return r;
        }
    }

    public sealed class OnlineResources
    {
        /// <summary>
        /// The chart's files. Tja and Audio are always there, Preview only when the server has one.
        /// Movie: the optional background video (BGMOVIE), an H.264 MP4; null when there is none.
        /// Lyrics: the optional lyric file (LYRICS), with its format; null when there is none.
        /// Cover: the optional jacket picture, a WebP; null when there is none.
        /// BgImage: the optional background picture (BGIMAGE), a WebP; null when there is none.
        /// </summary>
        public OnlineResource Tja, Audio, Preview, Movie, Lyrics, Cover, BgImage;
        /// <summary>
        /// What the server measured of the song, beside its files: the audio's level (null without
        /// one of this game's version of the measurement) and OnlineChart.MeasuredOffsetMs.
        /// </summary>
        public AudioLevel? Level;
        public float MeasuredOffsetMs;
        public const long MovieLimit = 128L * 1024 * 1024, LyricsLimit = 1024 * 1024, CoverLimit = 8L * 1024 * 1024,
            BgImageLimit = 8L * 1024 * 1024;
        /// <summary>
        /// The resource manifest a server gives for `chartId` (/api/v2/charts/{id}/resources). The
        /// TJA and the audio (Ogg or MP3) must be there and a preview must be Ogg; a movie, lyrics,
        /// cover or background picture this game cannot use is left out.
        /// </summary>
        public static OnlineResources Parse(JObject value, string chartId)
        {
            if (Json.Id(value, "chartId") != chartId) throw new OnlineException("RESOURCE_CHART_MISMATCH");
            if (!(value["resources"] is JObject resources)) throw new OnlineException("RESOURCE_MANIFEST_INVALID");
            OnlineResource Read(string kind, long limit) =>
                OnlineResource.From(resources[kind] as JObject ?? throw new OnlineException("RESOURCE_MISSING"), limit);
            var result = new OnlineResources { Tja = Read("tja", 4L * 1024 * 1024), Audio = Read("audio", 256L * 1024 * 1024) };
            if (result.Audio.ContentType != "audio/ogg" && result.Audio.ContentType != "audio/mpeg") throw new OnlineException("API_AUDIO_FORMAT_UNSUPPORTED");
            if (resources["preview"] != null) {
                result.Preview = Read("preview", 32L * 1024 * 1024);
                if (result.Preview.ContentType != "audio/ogg") throw new OnlineException("API_AUDIO_FORMAT_UNSUPPORTED");
            }
            // The chart plays without a movie of another type.
            if (resources["movie"] != null) {
                result.Movie = Read("movie", MovieLimit);
                if (result.Movie.ContentType != "video/mp4") result.Movie = null;
            }
            // The chart plays without lyrics in a format this game does not read. The format is the
            // entry's own (an address the server gives may have no extension), else its path's.
            if (resources["lyrics"] is JObject lyrics)
            {
                result.Lyrics = Read("lyrics", LyricsLimit);
                result.Lyrics.Format = LyricFile.FormatExtension(Json.Optional(lyrics, "format"))
                    ?? LyricFile.FormatExtension(System.IO.Path.GetExtension(result.Lyrics.Path));
                if (result.Lyrics.Format == null) result.Lyrics = null;
            }
            // The jacket is only looked at: an entry this game cannot use (another format, too big,
            // a bad path) is left out and never keeps the chart from being played.
            if (resources["cover"] is JObject cover)
            {
                try { result.Cover = OnlineResource.From(cover, CoverLimit); }
                catch (OnlineException) { result.Cover = null; }
                if (result.Cover != null && result.Cover.ContentType != "image/webp") result.Cover = null;
            }
            // The background picture is the same: without a usable one the chart plays on the stage.
            if (resources["bgimage"] is JObject background)
            {
                try { result.BgImage = OnlineResource.From(background, BgImageLimit); }
                catch (OnlineException) { result.BgImage = null; }
                if (result.BgImage != null && result.BgImage.ContentType != "image/webp") result.BgImage = null;
            }
            // Optional: a server may not have measured the song yet, or not measure at all.
            if (value["audioLevel"] is JObject level && Json.IsNumber(level["meterVersion"]) && (double)level["meterVersion"] == AudioLevel.MeterVersion
                && Json.IsNumber(level["peak"]))
                result.Level = new AudioLevel((float)level["peak"], Json.IsNumber(level["loudness"]) ? (double)level["loudness"] : double.NaN);
            // Only a sure one moves the chart, as with a local song's (AutoOffset.Correction).
            if (value["measuredOffset"] is JObject offset && Json.Optional(offset, "confidence") == "high" && Json.IsNumber(offset["deltaMs"]))
                result.MeasuredOffsetMs = (float)offset["deltaMs"];
            return result;
        }
    }

    public sealed partial class OnlineEndpoint
    {
        /// <summary>
        /// The root this server's files come from: the one its site (or, without one, the server
        /// itself) names for this player (Distribution).
        /// </summary>
        public Task<FileRoot> FilesAsync(CancellationToken cancel = default)
            => Distribution.RootAsync(Config.site.Length > 0 ? Config.site : Config.baseUrl, cancel);

        public async Task<OnlineResources> ResourcesAsync(string chartId, CancellationToken cancel = default)
        {
            if (!Json.ChartId(chartId)) throw new OnlineException("API_ID_INVALID");
            return OnlineResources.Parse(Json.Parse(await AuthorizedAsync("/api/v2/charts/" + chartId + "/resources", cancel: cancel)), chartId);
        }
    }
}
