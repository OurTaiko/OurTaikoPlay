using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The chart's background movie (BGMOVIE) behind the lanes. As in OpenTaiko, while a song has a
    /// movie the stage art (sky, header, festival, dancers, footer) is hidden, the screen is black
    /// until the movie starts and keeps its last frame after it ends, the movie fills the height (a
    /// 4:3 one shows black at the sides) and the lanes' backgrounds turn see-through (Settings >
    /// Display). A movie that cannot be opened gives the stage art back. The scene drives it every
    /// frame with Show (MovieSync). The decoder is a MoviePlayer: FFmpeg in the game, the browser's
    /// in OurTaikoView_Web; this file is the same in both.
    /// </summary>
    public sealed class BackgroundMovieView : MonoBehaviour
    {
        public MoviePlayer player;
        [Tooltip("The movie, sized to the 1080 px height and centred.")]
        public RawImage screen;
        [Tooltip("Black behind the movie, over the hidden stage art.")]
        public Graphic blackout;
        [Tooltip("Hidden while a movie is loaded: the play backdrop, header, festival, dancers, footer.")]
        public CanvasGroup[] stageArt;
        [Tooltip("Each lane's background, branch colour and go-go lane, drawn at the lane opacity setting.")]
        public CanvasGroup[] laneBackgrounds;

        public const float Height = 1080;
        public bool HasMovie { get; private set; }
        /// <summary>
        /// The lane backgrounds' opacity under the movie (the setting, or 1 without a movie). The
        /// lanes multiply the chart's #LANE_ALPHA by it every frame (PlayerLane.ShowLaneAlpha), so
        /// a chart's fades keep working over a movie.
        /// </summary>
        public float LaneAlpha { get; private set; } = 1;
        public bool IsShowing => screen != null && screen.enabled;
        string loaded;

        void Awake()
        {
            player.TextureChanged += OnTexture;
            player.Failed += OnFailed;
            Present(false);
        }

        void OnDestroy()
        {
            if (player == null) return;
            player.TextureChanged -= OnTexture;
            player.Failed -= OnFailed;
        }

        /// <summary>
        /// Opens a song's movie (null or "" for none). A song without one, or with the setting off,
        /// keeps the stage art.
        /// </summary>
        public void Load(string path)
        {
            if (!SettingManager.EnsureInstance().Settings.display.backgroundMovie) path = null;
            if (string.IsNullOrEmpty(path)) { Unload(); return; }
            if (path == loaded && HasMovie) return;
            loaded = path;
            Present(true);
            screen.enabled = false;
            player.Open(path);
        }

        public void Unload()
        {
            loaded = null;
            if (player.IsOpen) player.Close();
            Present(false);
        }

        /// <summary>Brings the movie to where the song is, as MovieSync decides: pause, seek, rate, play and whether it is seen.</summary>
        /// <param name="target">The movie position the song is at (the heard song time - MOVIEOFFSET).</param>
        /// <param name="rate">The song clock's playback rate.</param>
        /// <param name="running">Whether the song clock moves.</param>
        public void Show(double target, double rate, bool running)
        {
            if (!HasMovie) return;
            var plan = MovieSync.Decide(target, rate, running, new MovieSync.Player
            {
                Prepared = player.IsPrepared, Seeking = player.IsSeeking, Playing = player.IsPlaying,
                Ended = player.IsEnded, Position = player.Position, Length = player.Length,
            });
            if (plan.Pause) player.Pause();
            if (plan.SeekTo is double position && player.CanSeek) player.Seek(position);
            if (System.Math.Abs(player.Rate - plan.Rate) > 1e-4) player.Rate = (float)plan.Rate;
            if (plan.Play) player.Play();
            screen.enabled = plan.Visible && screen.texture != null;
        }

        void OnTexture(Texture texture)
        {
            screen.texture = texture;
            if (texture != null && texture.height > 0)
                screen.rectTransform.sizeDelta = new Vector2(Height * texture.width / texture.height, Height);
        }

        void OnFailed(string message)
        {
            Log.Warn("Movie", "Background movie " + loaded + " cannot play: " + message);
            loaded = null;
            Present(false);
        }

        /// <summary>Sets the stage for a movie or for none. With a movie: the stage art hidden, black behind, the lanes see-through.</summary>
        void Present(bool movie)
        {
            HasMovie = movie;
            LaneAlpha = movie ? SettingManager.EnsureInstance().Settings.display.MovieLaneAlpha : 1;
            foreach (var art in stageArt) if (art != null) art.alpha = movie ? 0 : 1;
            foreach (var lane in laneBackgrounds) if (lane != null) lane.alpha = LaneAlpha;
            if (blackout != null) blackout.enabled = movie;
            if (!movie && screen != null) { screen.enabled = false; screen.texture = null; }
        }
    }
}
