using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// What goes on at the cabinets: which plays are watched as they are played (the ones near the player), what the
    /// screens show of them and how loud each is heard, the players' drumming and the drums' light by their strikes, and
    /// the plain drumming of those farther off.
    /// </summary>
    public sealed class HallShow : MonoBehaviour
    {
        /// <summary>The most screens that show a play at once, and where the player saves power.</summary>
        const int Live = 2, FewerLive = 1;
        /// <summary>Metres a watched cabinet may be farther than an unwatched one.</summary>
        const float Slack = 0.7f;
        /// <summary>How often it is settled which plays are watched.</summary>
        const float SettleSeconds = 0.25f;
        /// <summary>
        /// The loudness of a play right before its cabinet, to one in a play or watched from up close: half (6 dB less), so
        /// that watching closely is still to hear better. Metres up to which it stays so: a step back from the drums.
        /// </summary>
        const float Loudest = 0.5f, Beside = 1.2f;
        /// <summary>A play's picture for those who pass by, and for who watches it from up close.</summary>
        static readonly Vector2Int Passing = new Vector2Int(960, 540), Close = new Vector2Int(1920, 1080), CloseSaving = new Vector2Int(1280, 720);

        /// <summary>One cabinet.</summary>
        sealed class Place
        {
            public HallCabinet Model;
            public CabinetScreen Screen;
            /// <summary>What the screen's card tells of.</summary>
            public Cabinet Card;
            /// <summary>How large the play is drawn.</summary>
            public Vector2Int Size;
            public WatchedPlay Play;
            /// <summary>By seat, the strikes as motion, and how many of the play's inputs it and the drum's light have had.</summary>
            public readonly DrumPerformance[] Drumming = new DrumPerformance[2];
            public readonly int[] Read = new int[2], Lit = new int[2];
            /// <summary>The match the server would not let be watched.</summary>
            public string Refused = "";
        }

        WorldSession session;
        HallPeople people;
        Transform eye, walker;
        Place[] places;
        /// <summary>From the nearest to the farthest, as last settled.</summary>
        Place[] byDistance;
        readonly List<uint> live = new List<uint>(), former = new List<uint>();
        float settleIn;
        int focused;

        /// <summary>The cabinet the player watches from up close, which is always live; 0 for none.</summary>
        public int Focused
        {
            get => focused;
            set { if (focused != value) (focused, settleIn) = (value, 0); }
        }
        /// <summary>Fewer and coarser pictures.</summary>
        public bool SavesPower { get; set; }
        public CabinetScreen ScreenOf(int cabinet) => places[cabinet - 1].Screen;

        public void Open(WorldSession world, HallPeople crowd, HallCabinet[] cabinets, Transform seenFrom, Transform player)
        {
            session = world; people = crowd; eye = seenFrom; walker = player;
            places = cabinets.OrderBy(cabinet => cabinet.id).Select(cabinet => new Place { Model = cabinet, Screen = CabinetScreen.Create(cabinet.screen) }).ToArray();
            foreach (var place in places) place.Screen.IsBlocked = session.IsBlocked;
            byDistance = (Place[])places.Clone();
            session.Watch.Refused += Refuse;
            session.PlayerEntered += Know; session.PlayerLeft += Know;
        }

        void OnDestroy()
        {
            if (session == null) return;
            session.Watch.Refused -= Refuse;
            session.PlayerEntered -= Know; session.PlayerLeft -= Know;
            foreach (uint cabinet in session.Watch.Cabinets.ToList()) session.Watch.Unsubscribe(cabinet);
        }

        /// <summary>Somebody at a cabinet may have been blocked, or no longer be: it is told in the same way as their coming and going.</summary>
        void Know(WorldPlayer player)
        {
            foreach (var place in places) place.Screen.KnowPlayers();
        }

        void Refuse(uint cabinet, string code)
        {
            session.Watch.Unsubscribe(cabinet);
            if (cabinet >= 1 && cabinet <= places.Length) places[cabinet - 1].Refused = session.Cabinet(cabinet)?.Room?.MatchId ?? "";
        }

        /// <summary>
        /// The song's time in ms that is shown of a play: the screen's; and where the screen cannot show it, as far
        /// behind the players as everybody watches, and never past what has come.
        /// </summary>
        static double TimeOf(Place place) => place.Screen.IsLive ? place.Screen.ViewTime * 1000
            : Math.Min(place.Play.ServerMsNow - place.Play.StartServerMs - place.Play.DelayMs, place.Play.SyncMs);

        void Update()
        {
            if (session == null) return;
            settleIn -= Time.unscaledDeltaTime;
            if (settleIn <= 0) Choose();
            foreach (var place in places)
            {
                int id = place.Model.id;
                var cabinet = session.Cabinet((uint)id);
                place.Model.SeenFrom(eye.position);
                place.Model.ShowSpareSticks(people.At(id, 2) == null);
                if (cabinet != null && cabinet != place.Card) place.Screen.ShowCard(place.Card = cabinet);
                var play = session.Watch.PlayAt((uint)id);
                if (play != place.Play) Begin(place, play);
                Show(place);
                // A play whose start is not agreed on yet has nobody drumming.
                var state = cabinet == null || cabinet.State == CabinetState.Playing && cabinet.StartServerMs <= 0 ? CabinetState.Choosing : cabinet.State;
                for (int seat = 0; seat < 2; seat++) Move(place, seat, state);
            }
        }

        /// <summary>Metres from the player to a cabinet, less for one that is watched already; nearest of all is the one watched from up close.</summary>
        float Away(Place place) => place.Model.id == Focused ? -1 : Vector3.Distance(walker.position, HallPlan.Front(place.Model.id))
            - (session.Watch.Cabinets.Contains((uint)place.Model.id) ? Slack : 0);

        /// <summary>
        /// How loud a play is heard, by the metres to its cabinet: with the square of what is left of the way to where the
        /// screen goes dark, so that it comes from nothing there and goes to nothing without a step.
        /// </summary>
        public static float LoudnessAt(float metres)
        {
            float left = Mathf.Clamp01((HallPlan.ScreenReach - metres) / (HallPlan.ScreenReach - Beside));
            return Loudest * left * left;
        }

        void Choose()
        {
            settleIn = SettleSeconds;
            Array.Sort(byDistance, (a, b) => Away(a).CompareTo(Away(b)));
            int most = Math.Min(SavesPower ? FewerLive : Live, session.Watch.Most);
            live.Clear();
            foreach (var place in byDistance)
            {
                uint id = (uint)place.Model.id;
                if (live.Count < most && session.Cabinet(id) is { State: CabinetState.Playing or CabinetState.Result } cabinet
                    && (cabinet.Room?.MatchId ?? "") != place.Refused && Away(place) < HallPlan.ScreenReach) live.Add(id);
            }
            former.Clear();
            former.AddRange(session.Watch.Cabinets);
            foreach (uint cabinet in former) if (!live.Contains(cabinet)) session.Watch.Unsubscribe(cabinet);
            foreach (uint cabinet in live) if (!former.Contains(cabinet)) session.Watch.Subscribe(cabinet);
        }

        /// <summary>The play on the cabinet's screen, in the size it is looked at, and its sound: all of it, and of no other, for who watches; otherwise every play that is seen, as loud as it is near.</summary>
        void Show(Place place)
        {
            bool focused = place.Model.id == Focused;
            var size = !focused ? Passing : SavesPower ? CloseSaving : Close;
            if (place.Play != null)
            {
                if (size != place.Size) place.Screen.Watch(place.Play, place.Size = size, focused && !SavesPower ? 60 : 30);
            }
            // The end of a play is shown to the end, also once its players have gone on; not to somebody who walks away.
            else if (place.Screen.IsLive && Away(place) > HallPlan.ScreenReach) place.Screen.Stop();
            place.Screen.Loudness = LoudnessAt(Vector3.Distance(walker.position, HallPlan.Front(place.Model.id)));
            place.Screen.Hearing = focused ? WatchHearing.Focus : Focused == 0 && Away(place) < HallPlan.ScreenReach ? WatchHearing.Nearby : WatchHearing.Nothing;
        }

        static void Begin(Place place, WatchedPlay play)
        {
            place.Size = Vector2Int.zero;
            if (play == null && !place.Play.Ended) place.Screen.Stop();
            place.Play = play;
            for (int seat = 0; seat < 2; seat++)
            {
                place.Drumming[seat] = play?.Inputs[seat] == null ? null : new DrumPerformance();
                place.Read[seat] = place.Lit[seat] = 0;
            }
        }

        void Move(Place place, int seat, CabinetState state)
        {
            var person = people.At(place.Model.id, seat + 1);
            var drumming = place.Drumming[seat];
            if (drumming == null || place.Play.Ended && !place.Screen.IsLive)
            {
                person?.Rest(state);
                return;
            }
            var inputs = place.Play.Inputs[seat];
            for (; place.Read[seat] < inputs.Inputs.Count; place.Read[seat]++) drumming.Append(inputs.Inputs[place.Read[seat]].Ms, inputs.Inputs[place.Read[seat]].Type);
            drumming.Known(inputs.CompleteMs);
            double now = TimeOf(place);
            if (double.IsNegativeInfinity(now))
            {
                // Nothing of it has come yet.
                person?.Rest(CabinetState.Choosing);
                return;
            }
            person?.Drum(drumming, now);
            for (; place.Lit[seat] < inputs.Inputs.Count && inputs.Inputs[place.Lit[seat]].Ms <= now; place.Lit[seat]++)
            {
                // What was played before the player came is not made up for.
                if (inputs.Inputs[place.Lit[seat]].Ms < now - 150) continue;
                place.Model.Strike(seat + 1, isKa: inputs.Inputs[place.Lit[seat]].Type is 0 or 3);
            }
        }
    }
}
