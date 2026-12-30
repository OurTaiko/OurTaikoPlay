using System;
using System.Linq;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Nijiiro single-player Entry (scenes/entry.cpp + Scripts/entry/*.lua, entry_credit_arcade):
    /// the credit screen waits for a drum face hit, 1P joins (nameplate and control guide fade in),
    /// and once the join animation would have finished the mode list opens with 演奏ゲーム selected and
    /// ゲーム設定 below it; ka moves between the boards and a face hit picks one: 演奏ゲーム goes to
    /// CourseSelect.Enso, ゲーム設定 opens the settings overlay. The arcade's 60 s timer is not shown (user
    /// decision: the simulator does not limit the player's time). 2P joins at any
    /// time with its own don (issue #5): its nameplate fades in on the right and the invite goes away;
    /// the play mode then plays both seats. A 2P don on the credit screen joins 2P alone: its plate
    /// fades in on the right, the 2P drum works the boards, every board stays open, and the player
    /// sits on the 2P side (SceneSwitcher.Seated) in the screens that follow; 1P may still join with its don,
    /// which makes two players. Each player's 3D Don jumps up beside its plate when it
    /// joins (EntryDons). Not ported: the join cloud (neither drawn nor its sound: the original's
    /// cloud.ogg is a second drum boom that made one hit sound like two), the other
    /// boards (特訓モード / きせかえ), the costume menu and the ALL.Net indicator. The screen is saved
    /// in the scene (EntryView); Awake only binds it. Not the arcade's: the game's version and the
    /// links to its GitHub project in the top corners (EntryAbout).
    /// </summary>
    public sealed class EntryScene : MonoBehaviour, ISettledScreen
    {
        public RectTransform stage;
        public EntryView view;

        [Header("Global chrome")]
        public ArcadeOverlayArt overlay;

        [Header("Timelines")]
        public TextAsset backgroundTimeline;
        public TextAsset creditRowTimeline, creditFadeTimeline, modeBoardTimeline, cursorGlowTimeline, modeListTimeline;

        [Header("Audio")]
        public AudioSource bgm;
        public AudioSource sfx, voice;
        public AudioClip don, ka, entryStart, selectMode;
        public AudioClip entryStart2P;

        public EntryFlow Flow { get; private set; }
        public EntryCredit Credit { get; private set; }
        public EntryModeList Board { get; private set; }
        public EntryMode[] Modes { get; private set; }
        public ControlGuideView Guide { get; private set; }
        public CoinOverlayView Coins { get; private set; }
        public NameplateView Nameplate { get; private set; }
        public EntryAbout About { get; private set; }
        public bool HasLeft { get; private set; }
        public bool Joined2P => joined2PAt.HasValue;
        public bool Joined1P => joined1PAt.HasValue;
        /// <summary>2P joined first, and 1P has not joined since.</summary>
        public bool Lone2P => Joined2P && !Joined1P;
        public bool TwoJoined => Joined1P && Joined2P;
        /// <summary>
        /// "1P's OurTaiko sign-in has expired…" when the account center refused a remembered
        /// sign-in since the last Entry; empty otherwise.
        /// </summary>
        public string AccountNotice { get; private set; } = "";
        /// <summary>How long the notice's bar stays, its last half second fading out.</summary>
        public const double AccountNoticeMs = 8000;

        SceneSwitcher switcher;
        EntryBackground backdrop;
        CanvasGroup nameplateGroup, nameplateGroup2P;
        double? joined1PAt, joined2PAt;
        bool announced, creditGone;
        double modeShownAt = double.NaN;
        CanvasGroup accountNotice;
        double accountNoticeAt;
        EntryDons dons;

        public double Now => GameTimeline.FrameTime * 1000;

        /// <summary>
        /// Waiting for a side, or the mode boards have opened and nothing is chosen: not while the
        /// cloud gate opens or a choice fades out.
        /// </summary>
        public bool IsSettled => Flow != null && !HasLeft
            && (Flow.State == EntryFlow.Phase.SelectSide ? Flow.CanJoin(Now) : Flow.IsModeReady(Now) && !Flow.IsSelected);

        static LumenClip Clip(TextAsset asset) => asset != null ? LumenClip.Parse(asset.text) : LumenClip.Empty;

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            // A new credit: whoever plays joins again.
            switcher.SetSeats(Side.P1);
            double now = Now;
            Bind();
            Flow = new EntryFlow(now, Modes.Length);
            dons = new EntryDons(view);
            About = new EntryAbout(stage, () => !switcher.IsInputBlocked && !HasLeft) { Starred = ShowUnannounced };
            switcher.SceneChanging += OnSceneChanging;
            ShowExpiredAccounts(now);
            Show(now);
        }

        void Start()
        {
            bgm.SetAudioGroup(AudioGroup.Bgm);
            voice.SetAudioGroup(AudioGroup.Voice);
            sfx.PrepareAudioEffects(don, ka);
            voice.PrepareAudioTracks(entryStart, selectMode, entryStart2P);
            bgm.loop = true;
            bgm.PlayAudio();
        }

        void OnDestroy()
        {
            if (switcher != null) switcher.SceneChanging -= OnSceneChanging;
        }

        void OnSceneChanging(string scene)
        {
            bgm.StopAudio(); voice.StopAudio();
        }

        /// <summary>A seat whose sign-in expired plays as a guest; a bar at the top says so for a while.</summary>
        void ShowExpiredAccounts(double now)
        {
            var online = OnlineManager.Instance;
            if (online == null) return;
            var seats = Enumerable.Range(0, OnlineEndpoint.SeatCount).Where(online.TakeExpired).Select(s => (s + 1) + "P").ToArray();
            if (seats.Length == 0) return;
            string who = seats.Length == 1 ? seats[0] : L10n.Format("Menu", "entry.seatsAnd", seats[0], seats[1]);
            AccountNotice = L10n.Format("Menu", "entry.accountExpired", who);
            var bar = SkinUi.Image("AccountNotice", stage, null, 1500, 84);
            bar.color = new Color(0, 0, 0, 0.72f);
            bar.rectTransform.Center(960, 150);
            var text = SkinUi.Text("Message", bar.transform, 40);
            text.UseCommonFont();
            text.text = AccountNotice;
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.rectTransform.anchoredPosition = Vector2.zero;
            accountNotice = bar.gameObject.AddComponent<CanvasGroup>();
            accountNotice.blocksRaycasts = false;
            accountNoticeAt = now;
        }

        /// <summary>
        /// The boards (box_manager.cpp's order: 演奏ゲーム first, ゲーム設定 last), their texts and the
        /// touch areas are saved in the scene; here they only get their clips and callbacks. A board
        /// whose mode the game does not have is left out, and the others close up behind it: ストーリー
        /// without a battle series, whose content is not installed (SceneSwitcher.Offers).
        /// </summary>
        void Bind()
        {
            backdrop = new EntryBackground(view, Clip(backgroundTimeline));
            var shown = view.boards.Where(board => SceneSwitcher.Offers(board.scene)).ToArray();
            Board = new EntryModeList(view, shown, Clip(modeBoardTimeline), Clip(cursorGlowTimeline), Clip(modeListTimeline));
            Modes = new EntryMode[Board.Boards.Count];
            for (int i = 0; i < Modes.Length; i++) Modes[i] = Board.Boards[i].Mode;
            Credit = new EntryCredit(view, Clip(creditRowTimeline), Clip(creditFadeTimeline));
            Guide = new ControlGuideView(view.controlGuide, overlay);
            Nameplate = view.nameplate;
            nameplateGroup = view.nameplateGroup;
            if (nameplateGroup != null) nameplateGroup.alpha = 0;
            nameplateGroup2P = view.nameplateGroup2P;
            if (nameplateGroup2P != null) nameplateGroup2P.alpha = 0;
            Coins = new CoinOverlayView(overlay, view.inviteBubble, view.invitePlayer, view.inviteMessage);
            // Touch: on the credit screen a tap anywhere joins (the drum's face). On the mode list taps
            // work like CourseSelect.Enso's boards: tap another board to move to it, tap the open board to
            // pick it; elsewhere a tap does nothing. Vertical swipes move through the boards. The
            // full-stage area sits under the boards so their own tap areas win.
            TouchArea = view.touchArea;
            view.touchRelay.Clicked = TapBackground;
            view.touchSwipe.Swiped = SwipeBoards;
            view.boardSwipe.Swiped = SwipeBoards;
            for (int i = 0; i < Modes.Length; i++)
            {
                int index = i;
                Board.Boards[i].View.hitRelay.Clicked = () => TapBoard(index);
            }
        }

        /// <summary>
        /// A click on the stars pill puts remote two-player play and world mode on Entry, for good: what the settings
        /// overlay's SecretCodes do, which take a keyboard's A and B and so are not for a touch screen. It does not hide
        /// them again. The boards are made once, so Entry is loaded anew for them.
        /// </summary>
        void ShowUnannounced()
        {
            var manager = SettingManager.EnsureInstance();
            if (manager.Settings.general.remoteTwoPlayer && manager.Settings.general.worldMode) return;
            var settings = manager.Settings.Clone();
            settings.general.remoteTwoPlayer = settings.general.worldMode = true;
            manager.Set(settings);
            switcher.Reload();
        }

        /// <summary>The full-stage tap area, under the boards so their own tap areas win.</summary>
        public Image TouchArea { get; private set; }

        /// <summary>A tap outside the boards: joins on the credit screen, nothing on the mode list.</summary>
        public void TapBackground()
        {
            if (Flow.State == EntryFlow.Phase.SelectSide) Don();
        }

        /// <summary>A tap on a board: the open (selected) one is picked, another one is moved to.</summary>
        public void TapBoard(int index)
        {
            if (Flow.State != EntryFlow.Phase.SelectMode) { Don(); return; }
            if (index == Flow.SelectedMode) Decide();
            else Ka(index - Flow.SelectedMode);
        }

        /// <summary>Swiping the list up brings the board below to the centre, like a right ka.</summary>
        public void SwipeBoards(int delta)
        {
            if (Flow.State == EntryFlow.Phase.SelectMode) Ka(delta);
        }

        void Update()
        {
            double now = Now;
            if (!switcher.IsInputBlocked && !HasLeft)
            {
                // A lone 2P's drum works the boards; 1P's don then joins 1P.
                var p1 = InputManager.P1;
                var p2 = InputManager.P2;
                var lead = Lone2P ? p2 : p1;
                if (p2.DonDown) Don2P();
                if (p1.DonDown) Don();
                else if (InputManager.GetKeyDown(InputKey.Confirm)) Decide();
                else if (lead.GetKeyDown(InputKey.LeftKa) || InputManager.GetKeyDown(InputKey.MenuLeft) || InputManager.GetKeyDown(InputKey.MenuUp)) Ka(-1);
                else if (lead.GetKeyDown(InputKey.RightKa) || InputManager.GetKeyDown(InputKey.MenuRight) || InputManager.GetKeyDown(InputKey.MenuDown)) Ka(1);
            }
            if (!announced && Flow.IsModeReady(now) && !voice.IsAudioPlaying())
            {
                announced = true;
                Play(voice, selectMode);
            }
            if (Flow.IsFinished(now) && !HasLeft)
            {
                HasLeft = true;
                switcher.PracticeMode = Modes[Flow.SelectedMode].Practice;
                if (TwoJoined) switcher.SetSeats(Side.P1, Side.P2);
                else switcher.SetSeats(Lone2P ? Side.P2 : Side.P1);
                string scene = Modes[Flow.SelectedMode].Scene;
                // On the way to song select every folder closes and the songs folder is read again,
                // so songs added since the last visit appear. The online songs are already listed:
                // OnlineManager rebuilds them whenever they change.
                if (scene == SceneSwitcher.SongSelectScene)
                {
                    SongSelectManager.EnsureInstance().Reset();
                    LocalSongLibrary.EnsureInstance().Refresh();
                }
                // 段位道場's whole door intro begins on black (its scrim, frames 5–45): the cover leaves it
                // at once rather than fading black off black before the doors start.
                switcher.SwitchScene(scene, skipReveal: scene == SceneSwitcher.DanSelectScene);
            }
            Show(now);
        }

        /// <summary>
        /// 1P's don: 1P joins on the credit screen (or beside a lone 2P), then decides on the board.
        /// Joining first asks the player who they are (LoginPanel); they are in once it has seated
        /// them, and not at all if they turn back there.
        /// </summary>
        public void Don()
        {
            if (switcher.IsInputBlocked || HasLeft) return;
            if (Flow.State == EntryFlow.Phase.SelectSide)
            {
                if (!Flow.CanJoin(Now)) return;
                Play(sfx, don, oneShot: true);
                LoginPanel.Ask(0, joined => { if (joined) Enter1P(); });
                return;
            }
            if (Lone2P) { Join1P(); return; }
            Decide();
        }

        /// <summary>
        /// The login panel has seated 1P: joins on the credit screen, or beside a lone 2P, with the
        /// entry voice. Nothing once the screen has left or a board is picked.
        /// </summary>
        void Enter1P()
        {
            if (this == null || HasLeft || Joined1P) return;
            double now = Now;
            if (Flow.State == EntryFlow.Phase.SelectSide && !Flow.Join(now)) return;
            if (Flow.IsSelected) return;
            joined1PAt = now;
            Play(voice, entryStart);
        }

        /// <summary>2P's don: 2P joins (alone on the credit screen, or beside 1P); a lone 2P's picks the board.</summary>
        public void Don2P()
        {
            if (Lone2P) Decide();
            else Join2P();
        }

        /// <summary>The decide on the mode list, by whoever leads it (a tap, Enter, or the player's don).</summary>
        public void Decide()
        {
            if (switcher.IsInputBlocked || HasLeft || Flow.State != EntryFlow.Phase.SelectMode) return;
            double now = Now;
            if (!Flow.IsModeReady(now) || Flow.IsSelected) return;
            if (TwoJoined && IsSinglePlayerOnly(Flow.SelectedMode)) return;
            Play(sfx, don, oneShot: true);
            // ゲーム設定 opens the settings overlay over the mode list instead of leaving Entry.
            if (Modes[Flow.SelectedMode].Scene == SceneSwitcher.SettingScene) { SettingsOverlay.Open(); return; }
            Flow.Select(now);
        }

        /// <summary>2P's don: 2P joins (entry_start_2p), once: alone on the credit screen, or beside 1P.</summary>
        public void Join2P()
        {
            // Once a board is picked the players are settled (段位道場 must not take a late 2P).
            if (switcher.IsInputBlocked || HasLeft || Joined2P || Flow.IsSelected) return;
            if (Flow.State == EntryFlow.Phase.SelectSide && !Flow.CanJoin(Now)) return;
            Play(sfx, don, oneShot: true);
            LoginPanel.Ask(1, joined => { if (joined) Enter2P(); });
        }

        /// <summary>The login panel has seated 2P: joins (the credit screen's join when 2P is first) with entry_start_2p.</summary>
        void Enter2P()
        {
            if (this == null || HasLeft || Joined2P || Flow.IsSelected) return;
            double now = Now;
            if (Flow.State == EntryFlow.Phase.SelectSide && !Flow.Join(now)) return;
            joined2PAt = now;
            Play(voice, entryStart2P);
        }

        /// <summary>1P's don after 2P joined alone: 1P joins too, and the two play together.</summary>
        public void Join1P()
        {
            if (switcher.IsInputBlocked || HasLeft || !Lone2P || Flow.IsSelected) return;
            Play(sfx, don, oneShot: true);
            LoginPanel.Ask(0, joined => { if (joined) Enter1P(); });
        }

        /// <summary>
        /// A rim hit on the mode list: left ka selects the board above, right ka the one below. The
        /// ka answers even at either end of the list, as the original's does.
        /// </summary>
        public void Ka(int delta)
        {
            if (switcher.IsInputBlocked || HasLeft) return;
            double now = Now;
            if (Flow.State != EntryFlow.Phase.SelectMode || !Flow.IsModeReady(now) || Flow.IsSelected) return;
            Play(sfx, ka, oneShot: true);
            Flow.MoveMode(delta, now);
        }

        /// <summary>
        /// Whether a board's mode takes one player only (greyed and not picked once two have joined).
        /// 段位道場 is single-player only (box_manager.cpp leaves its board out once 2P is in), and so is
        /// 練習モード: its scene has one lane.
        /// 段位道場, 練習モード, ゴーストバトル (one player against a recording), マルチ演奏 (one
        /// player of this game in an online room), 远程双人 (one at each machine) and ストーリー (one account's stories) take one player.
        /// </summary>
        public bool IsSinglePlayerOnly(int mode) => Modes[mode].Scene == SceneSwitcher.DanSelectScene || Modes[mode].Scene == SceneSwitcher.GhostSelectScene
            || Modes[mode].Scene == SceneSwitcher.MultiRoomScene || Modes[mode].Scene == SceneSwitcher.RemoteRoomScene || Modes[mode].Scene == SceneSwitcher.WorldScene || Modes[mode].Scene == SceneSwitcher.StoryRoomScene
            || Modes[mode].Practice;

        /// <summary>Darkens a board's plates and title to 0.45, or restores them; their alpha is kept.</summary>
        static void Grey(EntryView.BoardView board, bool grey)
        {
            float v = grey ? 0.45f : 1;
            foreach (var graphic in new Graphic[] { board.closed, board.open, board.title })
                if (graphic != null) graphic.color = new Color(v, v, v, graphic.color.a);
        }

        /// <summary>Plays a clip on a source: a one-shot over what it plays, or in place of it.</summary>
        static void Play(AudioSource source, AudioClip clip, bool oneShot = false)
        {
            if (source == null || clip == null) return;
            if (oneShot) { source.PlayAudioOneShot(clip); return; }
            source.StopAudio();
            source.clip = clip;
            source.PlayAudio();
        }

        /// <summary>A nameplate's fade-in over EntryFlow.NameplateFadeMs since its player joined; 0 before that.</summary>
        static float PlateAlpha(double? joinedAt, double now)
            => joinedAt.HasValue ? (float)Math.Min(1, Math.Max(0, now - joinedAt.Value) / EntryFlow.NameplateFadeMs) : 0;

        void Show(double now)
        {
            backdrop.Show(now - Flow.StartedAt);
            bool modeReady = Flow.IsModeReady(now);
            if (modeReady && double.IsNaN(modeShownAt)) modeShownAt = now;
            Board.Root.gameObject.SetActive(modeReady);
            if (modeReady)
                Board.Show(now, now - modeShownAt, Flow.SelectedMode, Flow.BoardFade(now), Flow.SelectedAt.HasValue ? now - Flow.SelectedAt.Value : -1);
            // With 2P in, the single-player boards stay greyed and cannot be picked.
            for (int i = 0; i < Modes.Length; i++)
                if (IsSinglePlayerOnly(i)) Grey(Board.Boards[i].View, TwoJoined);

            if (Flow.State == EntryFlow.Phase.SelectSide) Credit.ShowWaiting(now - Flow.StartedAt, now - Flow.StartedAt);
            else if (!creditGone) creditGone = !Credit.ShowDecided(now - Flow.JoinedAt.Value, 0);

            // The guide runs from the scene start over the credit rows, then restarts with the
            // player's own indicator, fading in with the nameplate.
            float plate = Flow.NameplateAlpha(now);
            if (Flow.JoinedAt.HasValue) Guide.Show(now - Flow.JoinedAt.Value, plate);
            else Guide.Show(now - Flow.StartedAt, 1);
            if (nameplateGroup != null) nameplateGroup.alpha = PlateAlpha(joined1PAt, now);
            if (nameplateGroup2P != null) nameplateGroup2P.alpha = PlateAlpha(joined2PAt, now);
            dons.Show(joined1PAt, joined2PAt, now);
            // coin_overlay: the 2P invite appears once the credit rows are gone and only 1P is in.
            Coins.ShowInvite(Joined1P && creditGone && !Joined2P, now - Flow.StartedAt);
            // The expiry notice holds, then fades out over its last half second.
            if (accountNotice != null)
                accountNotice.alpha = (float)Math.Max(0, Math.Min(1, (AccountNoticeMs - (now - accountNoticeAt)) / 500));
        }
    }
}
