using System.Collections.Generic;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// What the backdrop follows of one player. Gauge is the soul gauge's fill relative to the
    /// player's clear line.
    /// </summary>
    public struct StagePlayer
    {
        public bool Clear, GaugeFull, MissStreak;
        public double Gauge;
    }

    /// <summary>
    /// The play backdrop: it asks the catalog which sets this play gets (the chart's #SCENEPRESET, or
    /// a draw), loads them and hands each to the view that draws it, then tells those views what the
    /// players are doing. Drawn back to front: the scene, the headers, the drumroll effect, the
    /// dancers, the stand, the crowd. A chart's movie or picture is shown over or in place of parts
    /// of it (ChartBackdropView).
    /// </summary>
    public sealed class StageView : MonoBehaviour
    {
        public const string CrowdClip = "full";

        [Tooltip("A catalog of the scene's own, in place of the game's and the player's (tests). Left empty in the game.")]
        public StageCatalog catalog;
        public StageMode mode;
        [Tooltip("The band above each player's lane: 1P's, then 2P's in Play.Double.")]
        public StageBandView[] headers;
        [Tooltip("The scene below the lane, the stand in front of the dancers and the crowd of a full gauge. Play.Double has none of them.")]
        public StageBandView scene, footer, crowd;
        public DancerTroupeView dancers;
        [Tooltip("Each player's drumroll effect: over the whole play area in a single play, over the player's own half in Play.Double.")]
        public StageRendaView[] renda;

        StageRendaView characters;
        StagePlayer[] players = System.Array.Empty<StagePlayer>();

        public StageChoice Choice { get; private set; }
        /// <summary>The characters a pack's hits bring out, over 1P's header; null until a pack has brought some.</summary>
        public StageRendaView Characters => characters;

        /// <summary>Picks and loads this play's backdrop.</summary>
        public void Setup(string preset) => Setup(new[] { preset });

        /// <summary>
        /// The same, for a song asked a backdrop from several places (its chart, then its folders):
        /// the first of `presets` the catalog has for this mode is the one.
        /// </summary>
        /// <param name="draw">What is not named is drawn with it; a draw shared with others is made as theirs is where their files did not come (StageLibrary.ChooseHere).</param>
        public void Setup(IReadOnlyList<string> presets, StageDraw draw = default)
            => Use(draw.IsShared && catalog == null ? StageLibrary.ChooseHere(presets, mode, draw) : Catalog.Choose(presets, mode, draw.Random(), Has));

        /// <summary>The game's catalog with the player's added (StageLibrary), unless the scene was given one.</summary>
        public StageCatalog Catalog => catalog != null ? catalog : StageLibrary.Catalog;

        /// <summary>Only sets whose files are there are drawn at random; a given catalog's are taken as there.</summary>
        bool Has(string part, string set) => catalog != null || StageLibrary.Has(part, set);

        /// <summary>Loads the backdrop `choice` names.</summary>
        public void Use(StageChoice choice)
        {
            Choice = choice;
            var catalog = Catalog;
            StageLibrary.Keep(catalog.Files(choice, headers.Length), this);
            var header = Load(StageCatalog.HeaderFolder, Choice.Header);
            bool alignClear = System.Array.Find(catalog.headers, set => set.name == Choice.Header)?.syncClear ?? false;
            for (int i = 0; i < headers.Length; i++)
            {
                // 2P's own header when the set has one.
                var own = i > 0 && header != null ? StageLibrary.Load(StageCatalog.HeaderFolder, Choice.Header + "_2p", quiet: true) : null;
                headers[i].Use(own != null ? own : header, alignClear: alignClear);
            }
            var rendaSet = Load(StageCatalog.RendaFolder, Choice.Renda);
            var effect = System.Array.Find(catalog.rendas, set => set.name == Choice.Renda);
            if (renda != null) foreach (var view in renda) view.Use(rendaSet, effect?.hitSpread);
            var chibi = Load(StageCatalog.ChibiFolder, catalog.Pack(Choice.Preset)?.chibi?.Trim());
            if (characters == null && chibi != null && headers.Length > 0)
                characters = headers[0].gameObject.AddComponent<StageRendaView>();
            if (characters != null) characters.UseCharacters(chibi);
            if (scene != null)
            {
                var file = Load(StageCatalog.SceneFolder, Choice.Scene);
                if (Choice.Clear == StagePack.None) scene.Use(file, null, null);
                else scene.Use(file, Load(StageCatalog.ClearFolder, Choice.Clear));
            }
            if (footer != null) footer.Use(Load(StageCatalog.FooterFolder, Choice.Footer));
            if (crowd != null) crowd.Use(null, Load(StageCatalog.CrowdFolder, Choice.Crowd), CrowdClip);
            if (dancers != null) dancers.Use(Members(catalog.Troupe(Choice.Troupe)), catalog.Troupe(Choice.Troupe));
        }

        static OtanimAsset Load(string folder, string name) => StageLibrary.Load(folder, name);

        /// <summary>The play is over: its files from outside the game go with it (StageLibrary.Release).</summary>
        void OnDestroy() => StageLibrary.Release(this);

        /// <summary>The troupe's files, in the order its dancers come: one for a movie troupe.</summary>
        static List<OtanimAsset> Members(StageTroupe troupe)
        {
            var members = new List<OtanimAsset>();
            if (troupe == null) return members;
            if (troupe.movie) { var movie = Load(StageCatalog.DancerFolder, troupe.name); if (movie != null) members.Add(movie); return members; }
            for (int i = 0; i < troupe.members; i++)
            {
                var member = Load(StageCatalog.DancerFolder, troupe.name + "_" + i);
                // They come in order, so a missing one ends the troupe there.
                if (member == null) break;
                members.Add(member);
            }
            return members;
        }

        /// <summary>
        /// What the players are doing at chart time `time`: each header follows its own player, the
        /// rest follow 1P.
        /// </summary>
        public void Show(double time, IReadOnlyList<PlayerLane> lanes)
        {
            if (players.Length != lanes.Count) players = new StagePlayer[lanes.Count];
            for (int i = 0; i < players.Length; i++)
            {
                var shown = lanes[i].Shown;
                players[i] = new StagePlayer
                {
                    Clear = shown.IsClear,
                    GaugeFull = shown.IsGaugeFull,
                    MissStreak = lanes[i].MissStreak >= PlayerLane.MissStreakDark,
                    Gauge = shown.GaugePoints / (SoulGauge.MaximumPoints * shown.ClearThreshold),
                };
            }
            Show(time, lanes[0].Shown.BpmAt(time), players);
        }

        /// <summary>The same, from what the backdrop follows of each player; bpm is the chart's at `time`.</summary>
        public void Show(double time, double bpm, IReadOnlyList<StagePlayer> shown)
        {
            for (int i = 0; i < headers.Length && i < shown.Count; i++)
            {
                headers[i].Cleared = shown[i].Clear;
                headers[i].Dark = shown[i].MissStreak;
            }
            var first = shown[0];
            if (scene != null) scene.Cleared = first.Clear;
            if (crowd != null)
            {
                crowd.Cleared = first.GaugeFull;
                crowd.Bpm = bpm > 0 ? bpm : 120;
            }
            if (dancers != null) dancers.ShowTime(time, bpm, first.Gauge, first.Clear);
        }

        /// <summary>
        /// From here on the parts Use has given their files are drawn by Draw alone, not on every frame by themselves:
        /// for a picture with a rate of its own (a cabinet's screen).
        /// </summary>
        public void DrawOnlyWhenAsked()
        {
            foreach (var band in Bands) band.enabled = false;
            if (renda != null) foreach (var view in renda) view.enabled = false;
            if (characters != null) characters.enabled = false;
        }

        IEnumerable<StageBandView> Bands
        {
            get
            {
                foreach (var header in headers) yield return header;
                if (scene != null) yield return scene;
                if (footer != null) yield return footer;
                if (crowd != null) yield return crowd;
            }
        }

        /// <summary>What the scene draws the backdrop with: headers, scene, stand, crowd, drumroll views and dancers.</summary>
        public IEnumerable<MonoBehaviour> Parts
        {
            get
            {
                foreach (var band in Bands) yield return band;
                if (renda != null) foreach (var view in renda) yield return view;
                if (dancers != null) yield return dancers;
            }
        }

        /// <summary>
        /// Draws every part at wall-clock `now`. In a play each part's own Update does this; a
        /// preview outside play has no Update and calls it instead, as does what asked for DrawOnlyWhenAsked.
        /// </summary>
        public void Draw(double now)
        {
            foreach (var band in Bands) band.Show(now);
            if (renda != null) foreach (var view in renda) view.Show(now);
            if (characters != null) characters.Show(now);
        }

        /// <summary>A player's note was judged: 1P's brings out one of the pack's characters.</summary>
        public void Judged(int player, bool missed, double bpm)
        {
            if (player == 0 && characters != null) characters.Judged(missed, bpm);
        }

        /// <summary>A player's drumroll was hit.</summary>
        public void DrumrollHit(int player)
        {
            if (renda == null) return;
            foreach (var view in renda) if (view.player == player) view.Hit();
        }
    }
}
