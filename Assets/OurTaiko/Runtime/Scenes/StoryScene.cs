using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Battle;
using OurTaiko.Multi;
using OurTaiko.Story;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Story.Room, ストーリー's screen, reached from Entry's board. It opens on a black card that
    /// says where the mode comes from. Meanwhile the stories the player has reached are listed, the
    /// unwatched ones due (StoryService); the due ones are then played one after another, each
    /// kept as watched in the player's progress when it ends. After that the screen is the list of
    /// stories, from which one can be watched again.
    ///
    /// The stories, like the battles, are the series' and ship with it, among its resources
    /// (StoryPack). With more than one series in the game the player picks one after the card (and
    /// can pick again from the list), and only then are its stories listed; with one there is
    /// nothing to pick and the screen never shows the choice. Back from a battle of the series, the
    /// series is the one played.
    ///
    /// The mode is a port of the story part of YataiDON's Enso Battle
    /// (https://github.com/Yonokid/YataiDON, GPL-3.0): there the server names the scenes that are
    /// due and the client plays them from files; here the game works out what is due itself.
    /// Stories here are data played by C# (Runtime/Story).
    ///
    /// Don (Enter) goes on; ka (← →) moves in the list; Back skips a story (it stays unwatched) or
    /// leaves the list (or the choice of series).
    /// By touch a story has one way on: a tap anywhere is the next line or page and, after the last,
    /// the end; a swipe turns pages both ways, as a tap on the left edge turns back; a Skip button
    /// stands in for Back. The lists turn their pages by swipe too.
    /// </summary>
    public sealed class StoryScene : MonoBehaviour, ISettledScreen
    {
        public RectTransform stage;
        public AudioSource bgm, sfx;

        public enum Phase { Credits, Series, Loading, Playing, List }

        public Phase Shown { get; private set; } = Phase.Credits;
        /// <summary>Why a story could not be played; empty when all is well.</summary>
        public string Message { get; private set; } = "";
        /// <summary>The story being played.</summary>
        public ChatPlayer Player { get; private set; }
        public bool HasLeft { get; private set; }
        public StoryListing Listing { get; private set; }
        public IReadOnlyList<PlateUi.Control> Controls => ui.Controls;
        public PlateUi.Control Focused => ui.Focused;
        /// <summary>The texts on screen, for tests: the card's, the story's line, or the list's.</summary>
        public string AllText => Shown == Phase.Credits || Shown == Phase.Loading ? cardText.text
            : Shown == Phase.Playing ? Player.LineText : ui.AllText;

        /// <summary>
        /// The credits card's times: the card cannot be passed before it can be read
        /// (CreditsMinSeconds), and passes by itself (CreditsSeconds).
        /// </summary>
        public const double CreditsMinSeconds = 1, CreditsSeconds = 10, FadeSeconds = 0.25;

        SceneSwitcher switcher;
        MultiArt art;
        PlateUi ui;
        RectTransform storyLayer;
        Image cover;
        TextMeshProUGUI cardText, hint;
        RectTransform skip;
        /// <summary>A tap this near the left edge (a share of the width) turns a page back.</summary>
        const float BackEdge = 0.2f;
        /// <summary>Whether the player has no drum to go by: a touch screen without a keyboard. Tests set it.</summary>
        public static bool? TouchOverride;
        static bool ByTouch => TouchOverride ?? (Application.isMobilePlatform && !InputManager.HardwareKeyboardConnected);
        CancellationTokenSource cancel;
        Task<StoryListing> listing;
        readonly Queue<StoryEntry> queue = new Queue<StoryEntry>();
        StoryEntry current;
        double shownAt;
        bool dirty, continueBattle;
        int page, seriesPage;
        const int PageSize = 4, SeriesPageSize = 3;

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            art = MultiArt.Load();
            cancel = new CancellationTokenSource();
            // The mode has one player: whoever led the way here.
            switcher.SeatLeadAlone();
            switcher.PracticeMode = false;
            switcher.SceneChanging += OnSceneChanging;

            var background = SkinUi.Image("Background", stage, art.background, 1920, 1080);
            background.rectTransform.Center(960, 540);
            background.raycastTarget = true;
            background.gameObject.AddComponent<ResultPointerControl>().Swiped = Swipe;
            var title = SkinUi.Text("Title", stage, 58);
            title.alignment = TextAlignmentOptions.Left;
            title.rectTransform.pivot = new Vector2(0, 0.5f);
            title.rectTransform.anchoredPosition = new Vector2(80, -74);
            title.text = StoryText.Get("title");
            ui = new PlateUi(stage, art, Tap);
            ui.Begin();
            storyLayer = SkinUi.Rect("Story", stage, 1920, 1080);
            storyLayer.TopLeft(0, 0);
            var storyTap = SkinUi.Image("Advance", storyLayer, null, 1920, 1080);
            storyTap.rectTransform.TopLeft(0, 0);
            storyTap.color = Color.clear;
            storyTap.raycastTarget = true;
            var touch = storyTap.gameObject.AddComponent<ResultPointerControl>();
            touch.ClickedAt = TapStory;
            touch.Swiped = Swipe;
            var skipBox = SettingsShapes.Box("Skip", storyLayer, new Color(0, 0, 0, 0.6f), 24);
            skip = skipBox.rectTransform;
            skip.sizeDelta = new Vector2(220, 76);
            skip.Center(1780, 66);
            skipBox.raycastTarget = true;
            skipBox.gameObject.AddComponent<PointerRelay>().Clicked = Back;
            var skipText = SkinUi.Text("Text", skip, 32);
            skipText.rectTransform.sizeDelta = skip.sizeDelta;
            skipText.rectTransform.Center(110, 38);
            skipText.text = StoryText.Get("touch.skip");
            skipText.raycastTarget = false;
            cover = SkinUi.Image("Cover", stage, null, 1920, 1080);
            cover.rectTransform.Center(960, 540);
            cover.color = Color.black;
            cover.raycastTarget = true;
            cover.gameObject.AddComponent<PointerRelay>().Clicked = Confirm;
            cardText = SkinUi.Text("Card", stage, 40);
            cardText.rectTransform.sizeDelta = new Vector2(1600, 700);
            cardText.rectTransform.Center(960, 520);
            cardText.lineSpacing = 30;
            hint = SkinUi.Text("Hint", stage, 28);
            hint.rectTransform.Center(960, 1048);
            continueBattle = switcher.FromScene == SceneSwitcher.RpgResultScene;
            bool returning = continueBattle || switcher.FromScene == SceneSwitcher.RpgSelectScene;
            Show(returning ? Phase.Loading : Phase.Credits);
            // A series to pick first: its stories are asked for once it is picked.
            if (returning || !ManySeries) listing = StoryService.ListAsync(cancel.Token);
        }

        static bool ManySeries => BattleSeriesCatalog.All.Count > 1;
        string PlayerKey => BattleProgress.KeyFor(switcher.Lead);
        BattleSeries Series => BattleSeriesCatalog.CurrentFor(PlayerKey);

        void Start()
        {
            if (sfx != null) { sfx.SetAudioGroup(AudioGroup.Effects); sfx.PrepareAudioEffects(art.don, art.ka); }
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
            cancel.Cancel(); cancel.Dispose();
            Player?.Destroy();
        }

        void OnSceneChanging(string scene) { if (bgm != null) bgm.StopAudio(); }

        static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>
        /// Turns the screen to a phase: the black card and its text, the story layer, the hint
        /// line and, by touch, the Skip button follow it; a plate screen is rebuilt next frame.
        /// </summary>
        void Show(Phase phase)
        {
            Shown = phase;
            shownAt = Now;
            bool card = phase == Phase.Credits || phase == Phase.Loading;
            cover.enabled = card;
            storyLayer.gameObject.SetActive(phase == Phase.Playing);
            cardText.enabled = card;
            cardText.text = phase == Phase.Credits ? Credits() : card ? StoryText.Get("loading") : "";
            bool demoChat = phase == Phase.Playing && Player.Pack.Script.Presentation == null, touch = ByTouch;
            // By touch the screen says how to go on, and the scenes' own drum hints stay away.
            StoryReveal.DrumHints = !touch;
            skip.gameObject.SetActive(touch);
            skip.SetAsLastSibling();
            hint.text = touch
                ? phase == Phase.Credits ? StoryText.Get("touch.continue")
                    : phase == Phase.Playing ? StoryText.Get(Player.Paged ? "touch.pages" : "touch.next") : ""
                : phase == Phase.Credits ? StoryText.Get("credits.hint") : demoChat ? StoryText.Get("chat.hint")
                : phase == Phase.List ? StoryText.Get("hint") : phase == Phase.Series ? StoryText.Get("series.hint") : "";
            // Over the card and the story, under nothing.
            cardText.rectTransform.SetAsLastSibling();
            hint.rectTransform.SetAsLastSibling();
            dirty = Plates;
        }

        /// <summary>The screens drawn as plates, which ka, don and taps work through.</summary>
        bool Plates => Shown == Phase.List || Shown == Phase.Series;
        /// <summary>
        /// Rewards (a boss's prize that came after its result board) wait for the list: never over
        /// the credits, the choice of a series or a story being played.
        /// </summary>
        public bool IsSettled => Shown == Phase.List;

        /// <summary>Where the mode comes from, and under which license.</summary>
        public static string Credits() => string.Join("\n", Enumerable.Range(0, 4).Select(i => StoryText.Get("credits." + i)));

        void Update()
        {
            double now = Now;
            switch (Shown)
            {
                case Phase.Credits:
                    // The card's time counts from when it can be seen: once the way in has faded.
                    if (switcher.IsInputBlocked) shownAt = now;
                    else if (now - shownAt >= CreditsSeconds) LeaveCredits();
                    break;
                case Phase.Loading:
                    if (listing?.IsCompleted == true) TakeListing();
                    break;
                case Phase.Playing:
                    Player.Tick(Time.unscaledDeltaTime);
                    if (Player.IsDone) FinishStory(watched: true);
                    break;
            }
            if (dirty) { if (Shown == Phase.Series) BuildSeries(); else BuildList(); }
            if (switcher.IsInputBlocked || HasLeft) return;
            if (InputManager.GetKeyDown(InputKey.Back)) Back();
            else if (InputManager.PlayerKeyDown(InputKey.LeftDon) || InputManager.PlayerKeyDown(InputKey.RightDon) || InputManager.GetKeyDown(InputKey.Confirm)) Confirm();
            else if (InputManager.PlayerKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft) || InputManager.GetKeyDown(InputKey.MenuUp)) Move(-1);
            else if (InputManager.PlayerKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight) || InputManager.GetKeyDown(InputKey.MenuDown)) Move(1);
        }

        void LeaveCredits()
        {
            if (listing == null) { ShowSeries(); return; }
            Show(Phase.Loading);
            if (listing.IsCompleted) TakeListing();
        }

        /// <summary>
        /// Takes the finished listing, queues its due stories and plays the first.
        /// The series' own stories are listed whatever the site answered (BattleSaves.Sync gives
        /// up on a site it cannot reach); should the sync fail otherwise, from this device's progress.
        /// </summary>
        void TakeListing()
        {
            var response = listing;
            listing = null;
            if (response.Status == TaskStatus.RanToCompletion) Listing = response.Result;
            else
            {
                Log.Warn("Story", "The progress could not be brought from the site: " + response.Exception?.GetBaseException().Message);
                Listing = StoryService.List(new BattleProgress(PlayerKey, Series));
            }
            foreach (string id in Listing.Due)
                queue.Enqueue(Listing.Stories.First(s => s.Id == id));
            PlayNext();
        }

        /// <summary>
        /// The next due story; with none left, the list, or back from a battle's result on to the
        /// battle select.
        /// </summary>
        void PlayNext()
        {
            if (queue.Count == 0)
            {
                current = null;
                if (continueBattle)
                {
                    // From the result, wait for this scene's opening transition before changing again.
                    Show(Phase.Loading);
                    StartCoroutine(ContinueBattle());
                    return;
                }
                Show(Phase.List);
                return;
            }
            Begin(queue.Dequeue());
        }

        System.Collections.IEnumerator ContinueBattle()
        {
            while (switcher.IsInputBlocked) yield return null;
            HasLeft = true;
            switcher.SwitchScene(SceneSwitcher.RpgSelectScene);
        }

        /// <summary>
        /// Opens a story's pack and plays it. One that cannot be read drops the queue and leaves
        /// Message on the list.
        /// </summary>
        void Begin(StoryEntry entry)
        {
            Message = "";
            StoryPack pack;
            try { pack = StoryPack.Open(Series, entry.Id); }
            catch (FormatException error)
            {
                // A story that cannot be played is not watched: it is due again next time.
                Log.Warn("Story", error.Message);
                Message = StoryText.Get("unreadable");
                queue.Clear(); current = null;
                Show(Phase.List);
                return;
            }
            current = entry;
            Player = new ChatPlayer(storyLayer, pack, L10n.Language, art.bubble, Series);
            Show(Phase.Playing);
        }

        /// <summary>
        /// Ends the story being played and goes on (PlayNext): watched, it is marked seen in the
        /// player's progress; otherwise the rest of the queue is dropped.
        /// </summary>
        void FinishStory(bool watched)
        {
            var entry = current;
            Player.Destroy();
            Player = null; current = null;
            if (watched && entry != null)
            {
                // Kept in the player's progress; it goes to the site with the rest of it on leaving.
                entry.Seen = true;
                Listing?.Due.Remove(entry.Id);
                new BattleProgress(PlayerKey, Series).MarkSeen(entry.Id);
            }
            else queue.Clear();
            PlayNext();
        }

        // ---------------------------------------------------------------- the list

        void BuildList()
        {
            dirty = false;
            ui.Begin();
            storyLayer.SetAsLastSibling(); cover.rectTransform.SetAsLastSibling();
            cardText.rectTransform.SetAsLastSibling(); hint.rectTransform.SetAsLastSibling();
            var content = ui.Content;
            var stories = Listing?.Stories ?? new List<StoryEntry>();
            if (Message.Length > 0) ui.Label(content, Message, 34, 960, 200, 1500);
            else if (stories.Count == 0) ui.Label(content, StoryText.Get("empty"), 40, 960, 520, 1500);
            const float width = 1100, height = 110, top = 290, step = 134;
            var visibleStories = stories.Skip(page * PageSize).Take(PageSize).ToArray();
            for (int i = 0; i < visibleStories.Length; i++)
            {
                var entry = visibleStories[i];
                var plate = ui.Button("story:" + entry.Id, content, width, height, 960, top + i * step, entry.Seen ? PlateUi.Paper : PlateUi.Orange,
                    () => Begin(entry));
                ui.Label(plate, StoryScript.Pick(entry.Title, L10n.Language), 44, 50, height / 2 - 3, width - 360, true, -1);
                ui.Label(plate, StoryText.Get(entry.Seen ? "seen" : "new"), 32, width - 50, height / 2 - 3, 260, true, 1);
            }
            if (page > 0) ui.TextButton("previous", content, 140, 90, 270, 550, PlateUi.Slate, "‹", 48, () => ChangePage(-1));
            if ((page + 1) * PageSize < stories.Count)
                ui.TextButton("next", content, 140, 90, 1650, 550, PlateUi.Slate, "›", 48, () => ChangePage(1));
            bool battle = Application.CanStreamedLevelBeLoaded(SceneSwitcher.RpgSelectScene), many = ManySeries;
            if (battle)
                ui.TextButton("battle", content, 480, 90, many ? 560 : 690, 950, PlateUi.Orange, Series.Name(L10n.Language), 36, switcher.PickBattleSong);
            if (many)
                ui.TextButton("series", content, 360, 90, battle ? 1040 : 760, 950, PlateUi.Teal, StoryText.Get("series.change"), 36, ShowSeries);
            float back = many ? (battle ? 1420 : 1160) : battle ? 1230 : 960;
            ui.TextButton("back", content, 360, 90, back, 950, PlateUi.Slate, StoryText.Get("back"), 36, Leave);
            ui.Settle("list:" + page, visibleStories.Select(s => "story:" + s.Id).FirstOrDefault() ?? (battle ? "battle" : "back"));
        }

        void ChangePage(int delta)
        {
            page += delta;
            dirty = true;
        }

        // ---------------------------------------------------------------- the series

        void ShowSeries()
        {
            // What was watched in the series so far goes to the site before another may be played,
            // as on leaving; not waited for.
            if (Listing != null) _ = Online.BattleSaves.Sync(switcher.Lead, Series, CancellationToken.None);
            seriesPage = Math.Max(0, BattleSeriesCatalog.All.ToList().IndexOf(Series)) / SeriesPageSize;
            Show(Phase.Series);
        }

        void BuildSeries()
        {
            dirty = false;
            ui.Begin();
            storyLayer.SetAsLastSibling(); cover.rectTransform.SetAsLastSibling();
            cardText.rectTransform.SetAsLastSibling(); hint.rectTransform.SetAsLastSibling();
            var content = ui.Content;
            ui.Label(content, StoryText.Get("series.heading"), 48, 960, 190, 1500);
            var all = BattleSeriesCatalog.All;
            var chosen = Series;
            var shown = all.Skip(seriesPage * SeriesPageSize).Take(SeriesPageSize).ToArray();
            const float width = 520, height = 520, top = 560, step = 580, inset = 30;
            for (int i = 0; i < shown.Length; i++)
            {
                var series = shown[i];
                var plate = ui.Button("series:" + series.Id, content, width, height, 960 + (i - (shown.Length - 1) / 2f) * step, top,
                    series == chosen ? PlateUi.Orange : PlateUi.Paper, () => ChooseSeries(series));
                var card = series.Card;
                if (card != null)
                {
                    float cardWidth = width - 2 * inset, cardHeight = Mathf.Min(320, cardWidth * card.height / card.width);
                    var frame = SkinUi.Rect("Card", plate, cardWidth, cardHeight);
                    frame.Center(width / 2, inset + cardHeight / 2);
                    var picture = frame.gameObject.AddComponent<RawImage>();
                    picture.texture = card;
                    picture.raycastTarget = false;
                }
                ui.Label(plate, series.Name(L10n.Language), 48, width / 2, card != null ? 430 : height / 2 - 3, width - 2 * inset, true);
            }
            if (seriesPage > 0) ui.TextButton("previous", content, 140, 90, 270, top, PlateUi.Slate, "‹", 48, () => ChangeSeriesPage(-1));
            if ((seriesPage + 1) * SeriesPageSize < all.Count)
                ui.TextButton("next", content, 140, 90, 1650, top, PlateUi.Slate, "›", 48, () => ChangeSeriesPage(1));
            ui.TextButton("back", content, 360, 90, 960, 950, PlateUi.Slate, StoryText.Get("back"), 36, Leave);
            ui.Settle("series:" + seriesPage, "series:" + (shown.Contains(chosen) ? chosen : shown[0]).Id);
        }

        void ChangeSeriesPage(int delta)
        {
            seriesPage += delta;
            dirty = true;
        }

        /// <summary>The player's series from now on, here and in its battles; its stories are listed.</summary>
        void ChooseSeries(BattleSeries series)
        {
            BattleSeriesCatalog.Choose(PlayerKey, series);
            Listing = null; Message = ""; page = 0;
            queue.Clear();
            listing = StoryService.ListAsync(cancel.Token);
            Show(Phase.Loading);
            if (listing.IsCompleted) TakeListing();
        }

        // ---------------------------------------------------------------- input

        public void Move(int delta)
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            if (Shown == Phase.Playing)
            {
                if (Player.Pack.Script.Presentation == null) return;
                Player.Move(delta);
                if (Player.IsDone) FinishStory(watched: true);
                return;
            }
            if (!Plates || !ui.Move(delta)) return;
            Play(art.ka);
        }

        public void Confirm()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            switch (Shown)
            {
                case Phase.Credits:
                    if (Now - shownAt < CreditsMinSeconds) return;
                    Play(art.don);
                    LeaveCredits();
                    return;
                case Phase.Playing:
                    Play(art.don);
                    Player.Advance();
                    if (Player.IsDone) FinishStory(watched: true);
                    return;
                case Phase.List:
                case Phase.Series:
                    var control = Focused;
                    if (control == null) return;
                    Play(art.don);
                    control.Press?.Invoke();
                    return;
            }
        }

        /// <summary>A tap or click on a story: on, or back a page from the left edge where there is one.</summary>
        public void TapStory(float x)
        {
            if (Shown == Phase.Playing && x < BackEdge && Player.HasPrevious) Move(-1);
            else Forward();
        }

        /// <summary>The one way on by touch: the next line or page of the story, then its end.</summary>
        public void Forward()
        {
            if (Shown != Phase.Playing) { Confirm(); return; }
            if (HasLeft || switcher.IsInputBlocked) return;
            Play(art.don);
            Player.Forward();
            if (Player.IsDone) FinishStory(watched: true);
        }

        /// <summary>A swipe: 1 brings the next page in (dragged to the left), -1 the one before.</summary>
        public void Swipe(int direction)
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            if (Shown == Phase.Playing) { if (Player.Paged) Move(direction); return; }
            bool series = Shown == Phase.Series;
            if (!Plates) return;
            int at = series ? seriesPage : page, size = series ? SeriesPageSize : PageSize;
            int count = series ? BattleSeriesCatalog.All.Count : Listing?.Stories.Count ?? 0;
            if (at + direction < 0 || (at + direction) * size >= count) return;
            Play(art.ka);
            if (series) ChangeSeriesPage(direction); else ChangePage(direction);
        }

        /// <summary>A tap or click on a plate of the list.</summary>
        public void Tap(string key)
        {
            if (HasLeft || switcher.IsInputBlocked || !Plates || !ui.Focus(key)) return;
            Confirm();
        }

        public void Press(string key) => Tap(key);

        public void Back()
        {
            if (HasLeft || switcher.IsInputBlocked) return;
            Play(art.ka);
            // A story left before its end is not watched; the rest of the queue waits too.
            if (Shown == Phase.Playing) { FinishStory(watched: false); return; }
            Leave();
        }

        void Leave()
        {
            if (HasLeft) return;
            HasLeft = true;
            // What was watched or set here goes to the site; not waited for (the next visit sends it too).
            _ = Online.BattleSaves.Sync(switcher.Lead, Series, CancellationToken.None);
            switcher.SwitchScene(SceneSwitcher.MenuScene);
        }

        void Play(AudioClip clip)
        {
            if (sfx != null && clip != null) sfx.PlayAudioOneShot(clip);
        }
    }

    /// <summary>The mode's text, from the Story string table.</summary>
    public static class StoryText
    {
        public const string Table = "Story";
        public static string Get(string key) => L10n.Get(Table, key);
    }
}
