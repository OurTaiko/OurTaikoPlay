using System;
using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The note lane of a play: pooled views for the notes, their text (moji) and the bar lines on
    /// screen, placed by NoteScroll and culled by LaneWindow. PlayScene owns the scene objects, the
    /// session and when to draw; this only draws.
    /// </summary>
    public sealed class NoteLaneRenderer
    {
        /// <summary>The scene objects and sprites the lane draws with (PlayScene's serialized fields).</summary>
        public sealed class Assets
        {
            public RectTransform NoteLayer, BarLayer, MojiLayer;
            public Sprite[] NoteSprites, AlternateNoteSprites, AngryNoteSprites, RollBodySprites, RollTailSprites, MojiSprites;
            public Sprite BalloonTailSprite, MojiRollSprite;
            /// <summary>
            /// 手つなぎ (PartnerNotes): the hand-holding big don and big ka (open, closed, missed) and
            /// the arm (swinging, then two frames of letting go). Null where a scene has no two seats.
            /// </summary>
            public Sprite[] PartnerDonSprites, PartnerKaSprites, PartnerArmSprites;
            /// <summary>The lower lane (2P) holds hands upward, its arms flipped above the note.</summary>
            public bool PartnerArmsUp;
        }

        readonly RectTransform noteLayer, barLayer, mojiLayer;
        readonly Sprite[] noteSprites, alternateNoteSprites, angryNoteSprites, rollBodySprites, rollTailSprites, mojiSprites;
        readonly Sprite balloonTailSprite, mojiRollSprite;
        readonly Sprite[] partnerDonSprites, partnerKaSprites, partnerArmSprites;
        readonly bool partnerArmsUp;
        /// <summary>The seat's balloon counter: a balloon whose counter is up hides itself and its text.</summary>
        readonly BalloonCounterView balloonCounter;
        PlaySession Session;
        /// <summary>What a mode draws on the notes (INoteLaneOverlay); empty for most plays.</summary>
        readonly List<INoteLaneOverlay> overlays = new List<INoteLaneOverlay>();
        public double RenderedTime { get; private set; }
        /// <summary>
        /// The partner's lane in remote two-player play: how far from the judge circle, in lane units, a note (with
        /// its text) begins to fade; 0 for every other lane. By distance and not by time, as in the arcade's own
        /// online play: a fast note fades in fewer frames. The notes scroll with this machine's music while
        /// the partner's strikes arrive later, so a note is gone as it reaches the judge circle, whatever
        /// becomes of it, and does not come back: only a strike shown before then takes it away sooner.
        /// Rolls stay as they are and leave by themselves; a balloon waits on the circle and
        /// goes at its tail. Notes and bars of a branch not decided yet are left out, not guessed.
        /// </summary>
        public double PartnerFade
        {
            get => partnerFade;
            set { partnerFade = value; rendered = false; }
        }
        double partnerFade;
        bool IsPartnerLane => partnerFade > 0;

        /// <summary>
        /// A share of the way to full as an alpha that looks like it: the lanes are blended in linear light, where
        /// half an alpha over the dark lane is much more than half as bright.
        /// </summary>
        const double LinearBlend = 1.8;

        /// <summary>A note's opacity on the partner's lane where it is now; 1 on any other and for rolls and balloons.</summary>
        float Fade(ChartNote note, double time, Vector2 pos)
            => !IsPartnerLane || note.IsLong ? 1 : time >= note.Time ? 0 : PartnerAlpha((pos - judge).magnitude, partnerFade);
        public static float PartnerAlpha(double distance, double fade) => (float)Math.Pow(Math.Min(1, distance / fade), LinearBlend);
        /// <summary>
        /// The root of a note's view; MojiRoot and BarRoot below are its text's and a bar line's.
        /// Views come from pools while a note is on the lane; null when it is not drawn.
        /// </summary>
        public RectTransform NoteRoot(int index) => shownNotes[index]?.Root;
        public RectTransform MojiRoot(int index) => shownMoji[index]?.Root;
        public RectTransform BarRoot(int index) => shownBars[index];

        NoteView[] shownNotes = new NoteView[0];
        MojiView[] shownMoji = new MojiView[0];
        RectTransform[] shownBars = new RectTransform[0];
        readonly Stack<NoteView>[] notePool = { new Stack<NoteView>(), new Stack<NoteView>(), new Stack<NoteView>() };
        readonly Stack<MojiView>[] mojiPool = { new Stack<MojiView>(), new Stack<MojiView>() };
        readonly Stack<RectTransform> barPool = new Stack<RectTransform>();
        /// <summary>
        /// Candidates for drawing: notes (with their text) and bar lines whose precomputed lane
        /// interval holds the render time. Built for the current lane width.
        /// </summary>
        LaneWindow noteWindow, barWindow;
        float windowWidth = float.NaN;
        readonly List<int> leftLane = new List<int>(), stackOrder = new List<int>();
        /// <summary>What the last Render drew from; an identical frame (a still pause) is skipped.</summary>
        PlaySession renderedSession;
        int renderedVersion, renderedBalloon;
        bool renderedPreview, rendered;
        /// <summary>Pool keys: the child objects a note or its text needs.</summary>
        const int PlainShape = 0, BalloonShape = 1, RollShape = 2;
        sealed class NoteView
        {
            public int Shape;
            public RectTransform Root, Body, Tail;
            public LaneSprite Head, BodyImage, TailImage, BalloonTail;
            public float TailAspect;
            /// <summary>A plain note's two arms, made the first time it holds hands.</summary>
            public LaneSprite[] Arms;
            /// <summary>The opacity its head was last drawn with; the pools hold opaque views only.</summary>
            public float Alpha = 1;
        }
        sealed class MojiView
        {
            public int Shape;
            public RectTransform Root, Mid, Tail;
            public LaneSprite Head;
            public float MidAspect, Alpha = 1;
        }

        /// <summary>
        /// Big notes (and the Kadon) rest open-mouthed: their first crop is the angry open face and
        /// their second the angry closed one, the other way round from the small notes.
        /// </summary>
        static bool RestsOpen(NoteKind kind) => kind is NoteKind.BigDon or NoteKind.BigKa or NoteKind.BigRoll or NoteKind.Kadon;

        /// <summary>
        /// The face for a NoteExpression frame. Every note opens its mouth on the same steps; a note
        /// without an angry face (the big notes, the kusudama, the mine) opens its mouth instead.
        /// </summary>
        Sprite HeadSprite(NoteKind kind, int expression)
        {
            int k = (int)kind;
            if (expression == NoteExpression.Rest) return noteSprites[k];
            bool open = expression != NoteExpression.Closed;
            if (RestsOpen(kind)) return open ? noteSprites[k] : alternateNoteSprites[k];
            if (!open) return noteSprites[k];
            if (expression == NoteExpression.Angry && angryNoteSprites != null && k < angryNoteSprites.Length && angryNoteSprites[k] != null)
                return angryNoteSprites[k];
            return alternateNoteSprites[k];
        }

        public NoteLaneRenderer(Assets assets, BalloonCounterView balloonCounter)
        {
            noteLayer = assets.NoteLayer; barLayer = assets.BarLayer; mojiLayer = assets.MojiLayer;
            noteSprites = assets.NoteSprites; alternateNoteSprites = assets.AlternateNoteSprites; angryNoteSprites = assets.AngryNoteSprites;
            rollBodySprites = assets.RollBodySprites; rollTailSprites = assets.RollTailSprites; mojiSprites = assets.MojiSprites;
            balloonTailSprite = assets.BalloonTailSprite; mojiRollSprite = assets.MojiRollSprite;
            partnerDonSprites = assets.PartnerDonSprites; partnerKaSprites = assets.PartnerKaSprites; partnerArmSprites = assets.PartnerArmSprites;
            partnerArmsUp = assets.PartnerArmsUp;
            this.balloonCounter = balloonCounter;
        }

        /// <summary>
        /// Adds something a mode draws on the notes. An overlay added before Prepare is prepared with
        /// the lane, behind the loading cover.
        /// </summary>
        public void AddOverlay(INoteLaneOverlay overlay)
        {
            overlays.Add(overlay);
            if (Session != null) overlay.Prepare(Session, clocks, noteLayer);
            rendered = false;
        }

        static RectTransform Rect(string name, Transform parent, float width, float height)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false); r.anchorMin = r.anchorMax = new Vector2(0, 1);
            r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = new Vector2(width, height); return r;
        }
        static LaneSprite Image(RectTransform r, Sprite sprite)
        {
            var image = r.gameObject.AddComponent<LaneSprite>();
            image.Initialize(r.GetComponentInParent<LaneSpriteLayer>(), sprite, r.GetSiblingIndex());
            return image;
        }
        static int ShapeOf(NoteKind kind) => kind == NoteKind.Balloon ? BalloonShape : kind is NoteKind.Roll or NoteKind.BigRoll ? RollShape : PlainShape;
        static int MojiShapeOf(ChartNote note) => note.IsDrumroll ? RollShape - 1 : PlainShape;

        /// <summary>
        /// Puts a session's chart on the lane.
        /// Only the notes on the lane own views; prewarm enough that the first screens do not allocate.
        /// A 段位 course prepares the same renderer again for its next song: what the song before left
        /// on the lane goes back to the pools first, and the lane windows are built for the new chart.
        /// </summary>
        public void Prepare(PlaySession session)
        {
            for (int i = 0; i < shownNotes.Length; i++) { if (shownNotes[i] != null) ReleaseNote(i); if (shownMoji[i] != null) ReleaseMoji(i); }
            for (int i = 0; i < shownBars.Length; i++) if (shownBars[i] != null) ReleaseBar(i);
            noteWindow = barWindow = null; rendered = false; renderedSession = null;
            bool warm = notePool[PlainShape].Count > 0;
            Session = session;
            clocks = new ScrollClockTimeline(session.Chart);
            judgeTravel = JudgeShift.MaxAcross(session.Chart.JudgeMoves);
            shownNotes = new NoteView[Session.Chart.Notes.Count];
            shownMoji = new MojiView[Session.Chart.Notes.Count];
            shownBars = new RectTransform[Session.Chart.Bars.Count];
            foreach (var overlay in overlays) overlay.Prepare(session, clocks, noteLayer);
            if (warm) return;
            for (int i = 0; i < 32; i++) notePool[PlainShape].Push(NewNote(PlainShape));
            for (int i = 0; i < 2; i++) notePool[RollShape].Push(NewNote(RollShape));
            notePool[BalloonShape].Push(NewNote(BalloonShape));
            if (mojiLayer != null)
            {
                for (int i = 0; i < 32; i++) mojiPool[0].Push(NewMoji(0));
                for (int i = 0; i < 2; i++) mojiPool[1].Push(NewMoji(1));
            }
            for (int i = 0; i < 8; i++) barPool.Push(NewBar());
        }
        /// <summary>A note view of one shape for the pool: the head, a roll's body and tail, a balloon's tail.</summary>
        NoteView NewNote(int shape)
        {
            var root = Rect("Note", noteLayer, NoteSize, NoteSize);
            root.gameObject.AddComponent<UnityEngine.Rendering.SortingGroup>();
            var view = new NoteView { Shape = shape, Root = root };
            if (shape == RollShape)
            {
                view.Body = Rect("RollBody", root, 0, 0);
                view.Body.anchorMin = new Vector2(0.5f, 0);
                view.Body.anchorMax = new Vector2(0.5f, 1);
                view.Body.pivot = new Vector2(0, 0.5f);
                view.BodyImage = Image(view.Body, null);
                view.Tail = Rect("RollTail", root, 0, 0);
                view.Tail.anchorMin = view.Body.anchorMin;
                view.Tail.anchorMax = view.Body.anchorMax;
                view.Tail.pivot = view.Body.pivot;
                view.TailImage = Image(view.Tail, null);
            }
            var head = Rect("Head", root, 0, 0);
            // Match draw_balloon's balloon_offset as a fraction of the note width.
            // Stretch anchors keep the face aligned when the note or Canvas scales.
            float faceOffset = shape == BalloonShape ? BalloonFace : 0;
            head.anchorMin = new Vector2(-faceOffset, 0);
            head.anchorMax = new Vector2(1 - faceOffset, 1);
            view.Head = Image(head, null);
            if (shape == BalloonShape)
            {
                // notes/10 joins the right edge of notes/7 in draw_balloon.
                var tail = Rect("BalloonTail", root, 0, 0);
                tail.anchorMin = new Vector2(1 - faceOffset, 0);
                tail.anchorMax = new Vector2(2 - faceOffset, 1);
                view.BalloonTail = Image(tail, balloonTailSprite);
            }
            root.gameObject.SetActive(false);
            return view;
        }
        /// <summary>
        /// A text view for the pool; shape 1 is a roll's, with its strip and tail text.
        /// draw_notes' second pass draws every text after every note, so the text sits in its
        /// own layer above the notes; within it earlier notes again paint over later ones.
        /// </summary>
        MojiView NewMoji(int shape)
        {
            var root = Rect("Moji", mojiLayer, MojiWidth, MojiHeight);
            root.gameObject.AddComponent<UnityEngine.Rendering.SortingGroup>();
            var view = new MojiView { Shape = shape, Root = root };
            if (shape == 1)
            {
                // draw_drumroll: moji_drumroll_mid from head to tail, then the head and tail text.
                view.Mid = Rect("Mid", root, 0, 0);
                view.Mid.anchorMin = new Vector2(0.5f, 0);
                view.Mid.anchorMax = new Vector2(0.5f, 1);
                view.Mid.pivot = new Vector2(0, 0.5f);
                Image(view.Mid, mojiRollSprite);
                view.MidAspect = mojiRollSprite.rect.width / mojiRollSprite.rect.height;
            }
            var head = Rect("Head", root, 0, 0);
            head.anchorMin = Vector2.zero; head.anchorMax = Vector2.one;
            view.Head = Image(head, null);
            if (view.Mid != null)
            {
                view.Tail = Rect("Tail", root, 0, 0);
                view.Tail.anchorMin = Vector2.zero; view.Tail.anchorMax = Vector2.one;
                Image(view.Tail, mojiSprites[NoteMoji.Tail]);
            }
            root.gameObject.SetActive(false);
            return view;
        }
        RectTransform NewBar()
        {
            var root = Rect("Measure", barLayer, 3, 200);
            Image(root, null);
            root.gameObject.SetActive(false);
            return root;
        }

        // Pool reuse should not format enum names or concatenate labels during play.
        static readonly Dictionary<NoteKind, (string Note, string Moji)> names = BuildNames();
        static Dictionary<NoteKind, (string, string)> BuildNames()
        {
            var result = new Dictionary<NoteKind, (string, string)>();
            foreach (NoteKind kind in Enum.GetValues(typeof(NoteKind)))
            {
                string name = kind.ToString();
                result[kind] = (name, name + "Moji");
            }
            return result;
        }

        NoteView AcquireNote(int index, ChartNote note)
        {
            var kind = Session.KindOf(index);
            int shape = ShapeOf(kind);
            var view = notePool[shape].Count > 0 ? notePool[shape].Pop() : NewNote(shape);
            view.Root.name = names[kind].Note;
            view.Head.sprite = noteSprites[(int)kind];
            if (shape == RollShape)
            {
                int size = note.Kind == NoteKind.BigRoll ? 1 : 0;
                view.BodyImage.sprite = rollBodySprites[size];
                view.TailImage.sprite = rollTailSprites[size];
                view.TailAspect = RollTailAspect(note);
            }
            shownNotes[index] = view;
            view.Root.gameObject.SetActive(true);
            return view;
        }
        void ReleaseNote(int index)
        {
            var view = shownNotes[index];
            SetAlpha(view, 1);
            view.Root.gameObject.SetActive(false);
            notePool[view.Shape].Push(view);
            shownNotes[index] = null;
            for (int k = 0; k < overlays.Count; k++) overlays[k].HideNote(index);
        }
        MojiView AcquireMoji(int index, ChartNote note)
        {
            int shape = MojiShapeOf(note);
            var view = mojiPool[shape].Count > 0 ? mojiPool[shape].Pop() : NewMoji(shape);
            var kind = Session.KindOf(index);
            view.Root.name = names[kind].Moji;
            view.Head.sprite = mojiSprites[kind == note.Kind ? note.Moji : NoteMoji.Balloon];
            shownMoji[index] = view;
            view.Root.gameObject.SetActive(true);
            return view;
        }
        void ReleaseMoji(int index)
        {
            var view = shownMoji[index];
            SetAlpha(view, 1);
            view.Root.gameObject.SetActive(false);
            mojiPool[view.Shape].Push(view);
            shownMoji[index] = null;
        }
        /// <summary>
        /// The face carries a note's rim and shadow; a roll's body and tail and a balloon's tail are not faded.
        /// </summary>
        static void SetAlpha(NoteView view, float alpha)
        {
            if (view.Alpha == alpha) return;
            view.Alpha = alpha;
            view.Head.color = new Color(1, 1, 1, alpha);
        }
        static void SetAlpha(MojiView view, float alpha)
        {
            if (view.Alpha == alpha) return;
            view.Alpha = alpha;
            view.Head.color = new Color(1, 1, 1, alpha);
        }
        float RollTailAspect(ChartNote note)
        {
            var sprite = rollTailSprites[note.Kind == NoteKind.BigRoll ? 1 : 0];
            return sprite.rect.width / sprite.rect.height;
        }

        /// <summary>
        /// Puts the shown views in drawing order.
        /// draw_notes walks draw_note_buffer in reverse, so earlier notes paint over
        /// later ones. SortingGroups keep each note's parts together. Pooled views are re-stacked
        /// whenever a note enters, since a reused view keeps its old sibling slot.
        /// Only candidates hold views, so walking them in descending index order is enough.
        /// </summary>
        static void Restack<T>(T[] shown, List<int> order, Func<T, Transform> root) where T : class
        {
            for (int k = order.Count - 1; k >= 0; k--)
                if (shown[order[k]] != null)
                {
                    var transform = root(shown[order[k]]);
                    transform.SetAsLastSibling();
                    transform.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = order.Count - k;
                }
        }
        void SortCandidates(LaneWindow window)
        {
            stackOrder.Clear();
            for (int k = 0; k < window.Count; k++) stackOrder.Add(window[k]);
            stackOrder.Sort();
        }
        void ReleaseBar(int index)
        {
            var root = shownBars[index];
            root.gameObject.SetActive(false); barPool.Push(root); shownBars[index] = null;
        }

        /// <summary>
        /// Builds the lane windows for the lane's width when it has none for it.
        /// Lane intervals depend on the chart and the lane width (the travel distance), so a
        /// width change rebuilds them and starts again from an empty lane.
        /// </summary>
        /// <returns>True when the windows were rebuilt.</returns>
        bool EnsureLaneWindows()
        {
            float width = noteLayer.rect.width;
            if (noteWindow != null && width == windowWidth) return false;
            for (int i = 0; i < shownNotes.Length; i++) { if (shownNotes[i] != null) ReleaseNote(i); if (shownMoji[i] != null) ReleaseMoji(i); }
            for (int i = 0; i < shownBars.Length; i++) if (shownBars[i] != null) ReleaseBar(i);
            windowWidth = width;
            // Measured from the screen's left edge: OpenTaiko draws a chip until it has left the screen.
            leftMargin = LeftMargin();
            noteWindow = LaneCull.ForNotes(Session.Chart.Notes, clocks, width + leftMargin, JudgeLocalX + leftMargin, Math.Max(NoteSize, MojiWidth), TravelDistance, judgeTravel);
            barWindow = LaneCull.ForBars(Session.Chart.Bars, clocks, width + leftMargin, JudgeLocalX + leftMargin, NoteSize, TravelDistance, judgeTravel);
            return true;
        }

        /// <summary>Nijiiro: lane x=498/y=276, judge x=618, note top=14 with 192-pixel sprites.</summary>
        const float JudgeLocalX = 120, JudgeLocalY = -110;
        /// <summary>notes/moji frames are 256x48; skin moji.y=209 against notes.y=14, centre to centre.</summary>
        const float MojiWidth = 256, MojiHeight = 48, MojiDrop = 209 - 14 + MojiHeight / 2 - NoteSize / 2;
        /// <summary>Nijiiro note frames are 192x192; draw_balloon shifts the face by 12/128 of the width.</summary>
        const float NoteSize = 192, BalloonFace = 12f / 128f;
        /// <summary>A measure's length on the lane, whatever the lane's width (NoteScroll.MeasureWidth).</summary>
        const double TravelDistance = NoteScroll.MeasureWidth;
        /// <summary>The beat clock of BM/HB-scroll notes (the chart's, the same for every session of it).</summary>
        ScrollClockTimeline clocks;

        /// <summary>How far #JPOSSCROLL may move the judge across (culling margin), and where it is this frame.</summary>
        double judgeTravel;
        Vector2 judge;

        /// <summary>Where a note (or bar line) is in its layer at `time`, from this frame's judge point.</summary>
        Vector2 Position(ChartNote note, double time)
        {
            var (x, y) = NoteScroll.Distance(note, time, clocks, TravelDistance);
            return new Vector2(judge.x + (float)x, judge.y - (float)y);
        }
        /// <summary>
        /// How fast the lane scrolls at a time, in lane units a chart second: the speed of the bar line of
        /// the measure it lies in, with its BPM, SCROLL and scroll mode. Kept near what the BPM alone gives,
        /// as a chart may stop a bar or throw it across the lane.
        /// </summary>
        public double ScrollSpeed(PlaySession session, double time, bool preview)
        {
            Session = session;
            double plain = Math.Max(1, Math.Abs(session.BpmAt(time, preview))) / 240 * TravelDistance;
            ChartNote measure = null;
            foreach (var bar in session.Chart.Bars)
            {
                if (!Reads(bar, preview)) continue;
                if (measure != null && bar.Time > time + 1e-7) break;
                measure = bar;
            }
            if (measure == null) return plain;
            // Distances are cut to whole units: measured on a lane a thousand times as long, the cut is nothing.
            const double seconds = 0.01, fine = 1000;
            double At(double t) => NoteScroll.RawDistance(measure, t, clocks, TravelDistance * fine).X / fine;
            return Math.Max(plain / 4, Math.Min(plain * 8, Math.Abs(At(time) - At(time + seconds)) / seconds));
        }
        /// <summary>
        /// Draws `session` at `time`.
        /// </summary>
        /// <param name="preview">Shows the routes a paused practice would play.</param>
        /// <param name="hideSkipped">Hides notes the practice attempt skipped.</param>
        /// <returns>False for an unchanged frame.</returns>
        public bool Render(PlaySession session, double time, bool preview, bool hideSkipped)
        {
            Session = session;
            // #JPOSSCROLL moves the origin notes are placed from (OpenTaiko GetNoteOriginX/Y).
            var shift = JudgeShift.At(session.Chart.JudgeMoves, time);
            judge = new Vector2(JudgeLocalX + (float)shift.X, JudgeLocalY - (float)shift.Y);
            bool rebuilt = EnsureLaneWindows();
            bool overlayChanged = false;
            for (int k = 0; k < overlays.Count; k++) overlayChanged |= overlays[k].BeginFrame(Session, time, preview);
            if (!rebuilt && !overlayChanged && rendered && time == RenderedTime && Session == renderedSession && Session.Version == renderedVersion
                && balloonCounter.NoteIndex == renderedBalloon && preview == renderedPreview) return false;
            rendered = true; renderedSession = Session; renderedVersion = Session.Version;
            renderedBalloon = balloonCounter.NoteIndex; renderedPreview = preview;
            RenderedTime = time;
            int expression = Session.NoteExpressionFrame(time, preview);
            bool notesEntered = false, mojiEntered = false;
            var chartNotes = Session.Chart.Notes;
            // Outside its interval a note is off the lane, exactly as the full cull would find it.
            leftLane.Clear();
            noteWindow.Seek(time, leftLane);
            foreach (int i in leftLane)
            {
                if (shownNotes[i] != null) ReleaseNote(i);
                if (shownMoji[i] != null) ReleaseMoji(i);
            }
            for (int k = 0; k < noteWindow.Count; k++)
            {
                int i = noteWindow[k];
                // An Ad-Lib is not drawn, nor any text for it.
                if (chartNotes[i].IsAdLib) continue;
                var note = chartNotes[i]; var view = shownNotes[i]; var pos = Position(note, time);
                if (note.IsBalloon && time >= note.Time) pos = judge;
                // The tail is placed (and cut to whole pixels) on its own, as OpenTaiko's roll end:
                // `length` across the lane, `rise` up it (a vertical SCROLL turns the roll).
                var tail = note.IsDrumroll ? NoteScroll.TailDistance(note, time, clocks, TravelDistance) : default;
                float length = note.IsDrumroll ? (float)(tail.X + judge.x) - pos.x : 0;
                float rise = note.IsDrumroll ? (float)(judge.y - tail.Y) - pos.y : 0;
                // ドロン hides the notes; they are still judged. Like draw_note_buffer,
                // only a hit removes a note: a 5/6 roll resolved at its tail, a note
                // missed by timeout and a mine left alone keep scrolling until they leave the lane.
                bool scrollsOn = note.IsDrumroll || note.IsMine && !Session.Exploded[i];
                // #SUDDEN hides a note and its text until it appears; it is still judged.
                bool alive = note.Display && NoteScroll.Appeared(note, time) && !(hideSkipped && Session.Skipped[i]) && Reads(note, preview) && (scrollsOn || Session.Missed[i] || !Session.Resolved[i])
                    && !Struck(i);
                float fade = Fade(note, time, pos);
                alive &= fade > 0 && !(IsPartnerLane && note.IsBalloon && time > note.EndTime);
                // Roots have coincident anchors. sizeDelta tracks live resizing without
                // resolving the dirty RectTransform hierarchy for every candidate.
                var size = view != null ? view.Root.sizeDelta : new Vector2(NoteSize, NoteSize);
                bool visible = alive && InLane(pos.x, Reach(i, note, view, size, length));
                if (mojiLayer != null) mojiEntered |= RenderMoji(i, note, pos, length, rise, alive, fade);
                if (!visible)
                {
                    if (view != null) ReleaseNote(i);
                    continue;
                }
                if (view == null) { view = AcquireNote(i, note); notesEntered = true; }
                else if (!view.Root.gameObject.activeSelf) view.Root.gameObject.SetActive(true);
                bool hands = HoldsHands(i, note);
                view.Head.sprite = hands ? PartnerSprite(i, note, time, expression) : HeadSprite(Session.KindOf(i), expression);
                ShowArms(view, hands, i, note, time);
                SetAlpha(view, fade);
                view.Root.anchoredPosition = pos;
                for (int o = 0; o < overlays.Count; o++) overlays[o].ShowNote(i, note, view.Root);
                if (view.BalloonTail != null) view.BalloonTail.enabled = balloonCounter.NoteIndex != i;
                if (view.Body != null)
                {
                    // draw_drumroll adds the strip's native width to length +
                    // drumroll_width_offset: (48 - 47) / 128 of the note height.
                    // OpenTaiko DisplayRoll turns the body and tail toward the tail; the head stays
                    // upright. Mirroring keeps a leftward roll as before; the turn adds the rise.
                    float overlap = size.y / 128f;
                    var turn = RollTurn(length, rise, out float direction, out float span);
                    view.Body.sizeDelta = new Vector2(span + overlap, 0);
                    view.Body.localScale = new Vector3(direction, 1, 1);
                    view.Body.localRotation = turn;
                    view.Tail.anchoredPosition = new Vector2(length, rise);
                    view.Tail.sizeDelta = new Vector2(size.y * view.TailAspect, 0);
                    view.Tail.localScale = view.Body.localScale;
                    view.Tail.localRotation = turn;
                }
            }
            if (notesEntered || mojiEntered) SortCandidates(noteWindow);
            if (notesEntered) Restack(shownNotes, stackOrder, v => v.Root);
            if (mojiEntered) Restack(shownMoji, stackOrder, v => v.Root);
            leftLane.Clear();
            barWindow.Seek(time, leftLane);
            foreach (int i in leftLane) if (shownBars[i] != null) ReleaseBar(i);
            for (int k = 0; k < barWindow.Count; k++)
            {
                int i = barWindow[k];
                var bar = Session.Chart.Bars[i];
                var pos = Position(bar, time); pos.y -= 4;
                float half = (bar.IsBranchStart ? 6 : 3) / 2f;
                bool visible = bar.Display && Reads(bar, preview) && InLane(pos.x, new Vector2(-half, half));
                var root = shownBars[i];
                if (!visible)
                {
                    if (root != null) ReleaseBar(i);
                    continue;
                }
                if (root == null)
                {
                    root = shownBars[i] = barPool.Count > 0 ? barPool.Pop() : NewBar();
                    root.sizeDelta = new Vector2(bar.IsBranchStart ? 6 : 3, 200);
                    root.GetComponent<LaneSprite>().color = bar.IsBranchStart ? new Color(1, 0.8f, 0.2f, 0.8f) : new Color(1, 1, 1, 0.35f);
                    root.gameObject.SetActive(true);
                }
                root.anchoredPosition = pos;
            }
            return true;
        }

        /// <summary>
        /// A roll from its head to a tail `length` across and `rise` up the lane: the turn that lays a
        /// strip drawn rightward (mirrored by `direction` for a leftward roll) along it, and its span.
        /// </summary>
        static Quaternion RollTurn(float length, float rise, out float direction, out float span)
        {
            direction = length < 0 ? -1 : 1;
            span = Mathf.Sqrt(length * length + rise * rise);
            return Quaternion.Euler(0, 0, Mathf.Atan2(direction * rise, Mathf.Abs(length)) * Mathf.Rad2Deg);
        }

        /// <summary>
        /// 手つなぎ's layout, these constants and the two lines below.
        /// 手つなぎ, laid out as YataiDON's draw_tetunagi in PyTaikoGreen's units, a 128-unit note frame (Nijiiro
        /// has no such art; ours is PyTaikoGreen's scaled 1.5 times into notes_atlas): the arms hang from
        /// the note and swing in opposite phase every 2/3 second; a missed note shuts its eyes and lets go
        /// over the 67 ms after its window passes.
        /// </summary>
        const float PartnerFrame = 128, ArmWidth = 64, ArmHeight = 88, ArmSwing = 32;
        const double SwingPeriod = 666.67;
        static readonly float[] MissArmX = { 15, 28, 32 }, MissArmY = { 74, 78, 74 };

        bool HoldsHands(int index, ChartNote note) => partnerArmSprites != null && note.IsBigNote && Session.HoldsHands(index);

        /// <summary>Milliseconds since a missed note's window passed; negative while it is not missed.</summary>
        double MissedFor(int index, ChartNote note, double time)
            => Session.Missed[index] ? (time - note.Time) * 1000 - Session.BadWindowMs : -1;
        /// <summary>The arm's frame of letting go: the first for 33 ms, the second until 67 ms, then the last.</summary>
        static int LetGoFrame(double missedFor) => missedFor < 33 ? 0 : missedFor < 67 ? 1 : 2;

        /// <summary>A hand-holding note's face: missed, or closed or open with the other notes.</summary>
        Sprite PartnerSprite(int index, ChartNote note, double time, int expression)
        {
            var frames = note.IsKa ? partnerKaSprites : partnerDonSprites;
            if (MissedFor(index, note, time) >= 0) return frames[2];
            return frames[expression == NoteExpression.Closed ? 1 : 0];
        }

        /// <summary>
        /// A hand-holding note's two arms, swinging or letting go once it is missed; any other note's
        /// are hidden.
        /// </summary>
        void ShowArms(NoteView view, bool hands, int index, ChartNote note, double time)
        {
            if (!hands)
            {
                if (view.Arms != null) foreach (var arm in view.Arms) arm.gameObject.SetActive(false);
                return;
            }
            view.Arms ??= new[] { NewArm(view.Root), NewArm(view.Root) };
            int frame = 0;
            float lx = 15, rx = 53, ly, ry;
            double missedFor = MissedFor(index, note, time);
            if (missedFor >= 0)
            {
                frame = LetGoFrame(missedFor);
                lx = MissArmX[frame];
                rx = lx + (frame == 0 ? 38 : 40);
                ly = ry = MissArmY[frame];
            }
            else
            {
                // From the chart's start, so the countdown (negative times) swings the same way.
                double t = (time * 1000 % SwingPeriod + SwingPeriod) % SwingPeriod / (SwingPeriod / 2);
                float swing = ArmSwing * (float)(t < 1 ? t : 2 - t);
                ly = 58 + swing;
                ry = 90 - swing;
            }
            // The 2P lane's arms reach up: flipped above the note, the two swinging in swapped phase.
            if (partnerArmsUp) (ly, ry) = (41 - ry, 41 - ly);
            PlaceArm(view.Arms[0], frame, lx, ly);
            PlaceArm(view.Arms[1], frame, rx, ry);
        }

        /// <summary>An arm on a note's view. Arms draw under the face; they stretch with the note as its head does.</summary>
        LaneSprite NewArm(RectTransform root)
        {
            var arm = Image(Rect("Arm", root, 0, 0), partnerArmSprites[0]);
            arm.Renderer.sortingOrder = -1;
            if (partnerArmsUp) arm.transform.localScale = new Vector3(1, -1, 1);
            return arm;
        }

        /// <summary>An arm's frame with its top-left corner at (x, y) of the 128-unit note frame, y down.</summary>
        void PlaceArm(LaneSprite arm, int frame, float x, float y)
        {
            var rect = (RectTransform)arm.transform;
            rect.anchorMin = new Vector2(x / PartnerFrame, 1 - (y + ArmHeight) / PartnerFrame);
            rect.anchorMax = new Vector2((x + ArmWidth) / PartnerFrame, 1 - y / PartnerFrame);
            rect.sizeDelta = Vector2.zero; rect.anchoredPosition = Vector2.zero;
            arm.sprite = partnerArmSprites[frame];
            if (!arm.gameObject.activeSelf) arm.gameObject.SetActive(true);
        }

        /// <summary>Whether a note or bar is on the route the lane shows.</summary>
        bool Reads(ChartNote note, bool preview) => preview ? Session.IsPracticePreviewActive(note)
            : IsPartnerLane ? Session.IsActive(note) : Session.IsShown(note);

        /// <summary>skip_note: a kusudama whose ball is up (hit by either seat) draws neither the note nor its text.</summary>
        bool Struck(int index) => Session.KusudamaOf(index) is Kusudama ball && ball.Hits > 0;

        /// <summary>
        /// Draws a note's text under it, a roll's along the roll.
        /// The text follows its note's lifetime and is culled by its own extent.
        /// </summary>
        /// <returns>Whether a pooled view was taken for it this frame.</returns>
        bool RenderMoji(int index, ChartNote note, Vector2 pos, float length, float rise, bool alive, float fade)
        {
            // skip_note: a balloon whose counter is up draws neither the note nor its text.
            // A note without text (a mine) has none to draw.
            alive &= balloonCounter.NoteIndex != index && note.Moji >= 0;
            bool roll = MojiShapeOf(note) == 1;
            var view = shownMoji[index];
            // The text follows its head, rolls too (OpenTaiko draws SE notes at the head's y).
            var at = new Vector2(pos.x, pos.y - MojiDrop);
            var size = view != null ? view.Root.sizeDelta : new Vector2(MojiWidth, MojiHeight);
            LaneCull.MojiReach(roll, size.x, length, out double min, out double max);
            var reach = new Vector2((float)min, (float)max);
            if (!alive || !InLane(at.x, reach))
            {
                if (view != null) ReleaseMoji(index);
                return false;
            }
            bool entered = view == null;
            if (entered) view = AcquireMoji(index, note);
            else if (!view.Root.gameObject.activeSelf) view.Root.gameObject.SetActive(true);
            SetAlpha(view, fade);
            view.Root.anchoredPosition = at;
            if (!roll) return entered;
            // The strip is drawn native width + length wide from the head, like t_moji_drumroll_mid's x2.
            // It turns with the roll's body (a vertical SCROLL); the head text stays upright, and the
            // tail text sits under the roll's tail, turned with the strip so the two stay joined.
            // Along the roll the native width points the way it always did, rightward on the lane.
            var turn = RollTurn(length, rise, out float direction, out float span);
            float width = span + direction * size.y * view.MidAspect;
            view.Mid.sizeDelta = new Vector2(Mathf.Abs(width), 0);
            view.Mid.localScale = new Vector3(width < 0 ? -direction : direction, 1, 1);
            view.Mid.localRotation = turn;
            view.Tail.anchoredPosition = new Vector2(length, rise);
            view.Tail.localRotation = turn;
            return entered;
        }

        /// <summary>
        /// Whether something at x reaching from reach.x to reach.y about it is drawn.
        /// The lane clip mask is the visible area, in Canvas units that follow the
        /// window resolution, so cull against its live rect instead of fixed pixels.
        /// A note is drawn from the screen's left edge to the lane's right edge (CStage演奏ドラム画面
        /// t進行描画_チップ_Taiko: x > -note size and x &lt; the resolution); left of the lane it is under the cover.
        /// The width is the one EnsureLaneWindows read at the start of this frame: reading
        /// RectTransform.rect for every note costs microseconds each once the layout is dirty.
        /// </summary>
        bool InLane(float x, Vector2 reach) => LaneCull.InLane(x + leftMargin, reach.x, reach.y, windowWidth + leftMargin);
        float leftMargin;
        /// <summary>
        /// How far the note layer's left edge is from the lane's (the screen's) left edge, in lane
        /// units: summed down the hierarchy, so it holds before the canvas has been scaled.
        /// </summary>
        float LeftMargin()
        {
            var lane = noteLayer.parent != null ? noteLayer.parent.parent as RectTransform : null;
            if (lane == null) return 0;
            float x = noteLayer.rect.xMin;
            for (var t = (Transform)noteLayer; t != lane && t != null; t = t.parent) x += t.localPosition.x;
            return Math.Max(0, x - lane.rect.xMin);
        }

        /// <summary>
        /// Horizontal extent of a note's sprites relative to its centre, from the current
        /// size of its view, or the design size while it has none.
        /// </summary>
        Vector2 Reach(int index, ChartNote note, NoteView view, Vector2 size, float length)
        {
            float aspect = note.IsDrumroll ? view?.TailAspect ?? RollTailAspect(note) : 0;
            LaneCull.NoteReach(Session.KindOf(index), size.x, size.y, length, aspect, BalloonFace, out double min, out double max);
            return new Vector2((float)min, (float)max);
        }
    }
}
