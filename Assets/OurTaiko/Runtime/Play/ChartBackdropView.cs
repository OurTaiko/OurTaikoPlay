using System;
using System.IO;
using OurTaiko.Online;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>What a play shows behind its lanes (ChartBackdropView.Shown).</summary>
    public enum ChartBackdrop { Stage, Picture, Movie }

    /// <summary>
    /// The chart's own background behind the lanes, chosen as OpenTaiko chooses it: the movie (BGMOVIE)
    /// where one is on and opens, else the picture (BGIMAGE) where one is on and loaded, else the
    /// stage. What is shown decides what of the stage art stays:
    /// <list type="bullet">
    /// <item>Movie: the stage art is hidden (stageArt: the play backdrop, headers, scene, dancers,
    /// drumroll effect, stand, crowd). The screen is black until the movie starts and keeps its last
    /// frame after it ends, the movie fills the height (a 4:3 one shows black at the sides) and the
    /// lanes' backgrounds turn see-through (Settings > Display).</item>
    /// <item>Picture: it takes the place of the headers and the scene (pictureCovers) and covers the
    /// play area with its proportions kept; the dancers, the drumroll effect, the stand and the
    /// crowd stay over it.</item>
    /// <item>Stage: all of the stage art.</item>
    /// </list>
    /// A movie that cannot be opened gives way to the picture, or the stage. Whether each is on (the
    /// settings, the pause menu) is the scene's to say: UseMovie and UsePicture with the song's files,
    /// ShowMovie and ShowPicture to turn them. The scene drives the movie every frame with Show
    /// (MovieSync); the decoder is a MoviePlayer (FFmpeg).
    /// </summary>
    public sealed class ChartBackdropView : MonoBehaviour
    {
        public MoviePlayer player;
        [Tooltip("The movie, sized to the 1080 px height and centred.")]
        public RawImage screen;
        [Tooltip("Black behind the movie, over the hidden stage art.")]
        public Graphic blackout;
        [Tooltip("The chart's picture, stretched over the play area. None where the scene shows no picture (Play.Dan).")]
        public RawImage picture;
        [Tooltip("The stage art a movie hides: the play backdrop, headers, scene, dancers, drumroll effect, stand, crowd.")]
        public CanvasGroup[] stageArt;
        [Tooltip("The stage art a picture takes the place of: the headers and the scene.")]
        public CanvasGroup[] pictureCovers;
        [Tooltip("Each lane's background, branch colour and go-go lane, drawn at the lane opacity setting under a movie.")]
        public CanvasGroup[] laneBackgrounds;

        public const float Height = 1080;
        /// <summary>
        /// The longest side a picture is kept at (the play area is 1920 design pixels wide), the
        /// widest or tallest one read, and the most bytes its file may have.
        /// </summary>
        public const int PictureSide = 2560, PictureLimit = 8192;
        public const long PictureFileLimit = 32L * 1024 * 1024;

        /// <summary>What is shown: the movie, the picture or the stage.</summary>
        public ChartBackdrop Shown { get; private set; } = ChartBackdrop.Stage;
        public bool ShowsMovie => Shown == ChartBackdrop.Movie;
        public bool ShowsPicture => Shown == ChartBackdrop.Picture;
        /// <summary>The chart's picture is loaded, shown or not (UsePicture).</summary>
        public bool HasPicture => picture != null && picture.texture != null;
        /// <summary>
        /// The lane backgrounds' opacity: the setting under a movie, else 1. The lanes multiply the
        /// chart's #LANE_ALPHA by it every frame (PlayerLane.ShowLaneAlpha), so a chart's fades keep
        /// working over a movie.
        /// </summary>
        public float LaneAlpha { get; private set; } = 1;
        /// <summary>A movie frame is on the screen.</summary>
        public bool IsShowing => screen != null && screen.enabled;

        string moviePath;
        bool movieOn, pictureOn;
        /// <summary>The movie that is open; null for none, or once it failed.</summary>
        string opened;

        void Awake()
        {
            if (player != null)
            {
                player.TextureChanged += OnTexture;
                player.Failed += OnFailed;
            }
            Choose();
        }

        void OnDestroy()
        {
            if (player != null)
            {
                player.TextureChanged -= OnTexture;
                player.Failed -= OnFailed;
            }
            ReleasePicture();
        }

        // -- What the scene says ----------------------------------------------------------------

        /// <summary>The song's movie (null or "" for none), opened while `on`.</summary>
        public void UseMovie(string path, bool on)
        {
            moviePath = path;
            movieOn = on;
            OpenMovie();
        }

        /// <summary>Turns the movie on, opened where the song is once Show runs, or off and closed.</summary>
        public void ShowMovie(bool on)
        {
            movieOn = on;
            OpenMovie();
        }

        /// <summary>
        /// The song's picture at `path`, loaded whether `on` or not so that ShowPicture can turn it on.
        /// null, a missing file or one that is not a picture (PNG, JPEG, WebP) leaves none, said in
        /// the log; the play goes on.
        /// </summary>
        public void UsePicture(string path, bool on)
        {
            ReleasePicture();
            pictureOn = on;
            Texture2D texture = null;
            if (picture != null && !string.IsNullOrEmpty(path))
            {
                try
                {
                    if (new FileInfo(path).Length > PictureFileLimit) throw new IOException("the file is over " + PictureFileLimit / (1024 * 1024) + " MB");
                    texture = Pictures.Decode(File.ReadAllBytes(path), PictureLimit, PictureSide, readable: false);
                    if (texture == null) Log.Warn("Stage", "Background picture " + path + " is not a picture this game shows (PNG, JPEG or WebP, at most " + PictureLimit + " px a side).");
                }
                // A picture that cannot be read or decoded (the WebP decoder throws on a broken file)
                // leaves none.
                catch (Exception error)
                {
                    Log.Warn("Stage", "Background picture " + path + " cannot be read: " + error.Message);
                }
            }
            if (texture != null)
            {
                texture.name = "BGIMAGE " + Path.GetFileName(path);
                texture.hideFlags = HideFlags.DontSave;
                texture.wrapMode = TextureWrapMode.Clamp;
                picture.texture = texture;
                picture.uvRect = Cover(picture.rectTransform.rect.size, new Vector2(texture.width, texture.height));
            }
            Choose();
        }

        /// <summary>Turns the loaded picture on or off.</summary>
        public void ShowPicture(bool on)
        {
            pictureOn = on;
            Choose();
        }

        /// <summary>Brings the movie to where the song is, as MovieSync decides: pause, seek, rate, play and whether it is seen.</summary>
        /// <param name="target">The movie position the song is at (the heard song time - MOVIEOFFSET).</param>
        /// <param name="rate">The song clock's playback rate.</param>
        /// <param name="running">Whether the song clock moves.</param>
        public void Show(double target, double rate, bool running)
        {
            if (!ShowsMovie) return;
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

        /// <summary>
        /// The part of a picture of size `own` that covers an area of size `area` with its
        /// proportions kept: all of it one way, its middle the other.
        /// </summary>
        public static Rect Cover(Vector2 area, Vector2 own)
        {
            if (area.x <= 0 || area.y <= 0 || own.x <= 0 || own.y <= 0) return new Rect(0, 0, 1, 1);
            float areaAspect = area.x / area.y, ownAspect = own.x / own.y;
            if (ownAspect > areaAspect)
            {
                float width = areaAspect / ownAspect;
                return new Rect((1 - width) / 2, 0, width, 1);
            }
            float height = ownAspect / areaAspect;
            return new Rect(0, (1 - height) / 2, 1, height);
        }

        // -- The choice -------------------------------------------------------------------------

        /// <summary>Opens the movie while it is on, unless it is open already; closes it while off.</summary>
        void OpenMovie()
        {
            string path = movieOn ? moviePath : null;
            if (string.IsNullOrEmpty(path)) CloseMovie();
            else if (path != opened)
            {
                CloseMovie();
                opened = path;
                player.Open(path);
            }
            Choose();
        }

        void CloseMovie()
        {
            opened = null;
            if (player != null && player.IsOpen) player.Close();
            if (screen != null) { screen.enabled = false; screen.texture = null; }
        }

        /// <summary>The movie over the picture over the stage, and the stage art that stays with it.</summary>
        void Choose()
        {
            Shown = opened != null ? ChartBackdrop.Movie
                : pictureOn && HasPicture ? ChartBackdrop.Picture
                : ChartBackdrop.Stage;
            bool movie = Shown == ChartBackdrop.Movie, covered = movie || Shown == ChartBackdrop.Picture;
            LaneAlpha = movie ? SettingManager.EnsureInstance().Settings.display.MovieLaneAlpha : 1;
            if (stageArt != null) foreach (var art in stageArt) if (art != null) art.alpha = movie ? 0 : 1;
            if (pictureCovers != null) foreach (var art in pictureCovers) if (art != null) art.alpha = covered ? 0 : 1;
            if (laneBackgrounds != null) foreach (var lane in laneBackgrounds) if (lane != null) lane.alpha = LaneAlpha;
            if (blackout != null) blackout.enabled = movie;
            if (picture != null) picture.enabled = Shown == ChartBackdrop.Picture;
            if (!movie && screen != null) screen.enabled = false;
        }

        void OnTexture(Texture texture)
        {
            screen.texture = texture;
            if (texture != null && texture.height > 0)
                screen.rectTransform.sizeDelta = new Vector2(Height * texture.width / texture.height, Height);
        }

        /// <summary>A movie that cannot play gives way to the picture or the stage; turned off and on, it is tried again.</summary>
        void OnFailed(string message)
        {
            Log.Warn("Movie", "Background movie " + opened + " cannot play: " + message);
            opened = null;
            if (screen != null) { screen.enabled = false; screen.texture = null; }
            Choose();
        }

        void ReleasePicture()
        {
            if (picture == null || picture.texture == null) return;
            var texture = picture.texture;
            picture.texture = null;
            if (Application.isPlaying) Destroy(texture);
            else DestroyImmediate(texture);
        }
    }
}
