using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// What goes on at the cabinets: which plays are watched as they are played (the ones near the eye), the
    /// players' drumming and the drums' light by their strikes, and the plain drumming of those farther off.
    /// </summary>
    public sealed class HallShow : MonoBehaviour
    {
        /// <summary>The most screens that show a play at once.</summary>
        const int Live = 2;
        /// <summary>Metres a watched cabinet may be farther than an unwatched one.</summary>
        const float Slack = 0.7f;

        /// <summary>One cabinet.</summary>
        sealed class Place
        {
            public HallCabinet Model;
            public WatchedPlay Play;
            /// <summary>By seat, the strikes as motion, and how many of the play's inputs it and the drum's light have had.</summary>
            public readonly DrumPerformance[] Drumming = new DrumPerformance[2];
            public readonly int[] Read = new int[2], Lit = new int[2];
            /// <summary>The match the server would not let be watched.</summary>
            public string Refused = "";
        }

        WorldSession session;
        HallPeople people;
        Transform eye;
        Place[] places;

        /// <summary>The cabinet the player watches from up close, which is always live; 0 for none.</summary>
        public int Focused { get; set; }
        /// <summary>A strike shown at a cabinet (1 to 4) on 1P's or 2P's drum (1, 2), on the rim or not.</summary>
        public event Action<int, int, bool> Struck;

        public void Open(WorldSession world, HallPeople crowd, HallCabinet[] cabinets, Transform seenFrom)
        {
            session = world; people = crowd; eye = seenFrom;
            places = cabinets.OrderBy(cabinet => cabinet.id).Select(cabinet => new Place { Model = cabinet }).ToArray();
            session.Watch.Refused += Refuse;
        }

        void OnDestroy()
        {
            if (session == null) return;
            session.Watch.Refused -= Refuse;
            foreach (uint cabinet in session.Watch.Cabinets.ToList()) session.Watch.Unsubscribe(cabinet);
        }

        void Refuse(uint cabinet, string code)
        {
            session.Watch.Unsubscribe(cabinet);
            if (cabinet >= 1 && cabinet <= places.Length) places[cabinet - 1].Refused = session.Cabinet(cabinet)?.Room?.MatchId ?? "";
        }

        /// <summary>The song's time in ms that is shown of a play: as far behind the players as everybody watches, and never past what has come.</summary>
        static double TimeOf(WatchedPlay play) => Math.Min(play.ServerMsNow - play.StartServerMs - play.DelayMs, play.SyncMs);

        void Update()
        {
            if (session == null) return;
            Choose();
            foreach (var place in places)
            {
                int id = place.Model.id;
                var cabinet = session.Cabinet((uint)id);
                place.Model.SeenFrom(eye.position);
                place.Model.ShowSpareSticks(people.At(id, 2) == null);
                var play = session.Watch.PlayAt((uint)id);
                if (play != place.Play) Begin(place, play);
                // A play whose start is not agreed on yet has nobody drumming.
                var state = cabinet == null || cabinet.State == CabinetState.Playing && cabinet.StartServerMs <= 0 ? CabinetState.Choosing : cabinet.State;
                for (int seat = 0; seat < 2; seat++) Move(place, seat, state);
            }
        }

        void Choose()
        {
            float Away(Place place) => place.Model.id == Focused ? -1 : Vector3.Distance(eye.position, HallPlan.Front(place.Model.id) + Vector3.up)
                - (session.Watch.Cabinets.Contains((uint)place.Model.id) ? Slack : 0);
            var live = places.Where(place => session.Cabinet((uint)place.Model.id) is { State: CabinetState.Playing or CabinetState.Result } cabinet
                    && (cabinet.Room?.MatchId ?? "") != place.Refused && Away(place) < HallPlan.ScreenReach)
                .OrderBy(Away).Take(Math.Min(Live, session.Watch.Most)).Select(place => (uint)place.Model.id).ToList();
            foreach (uint cabinet in session.Watch.Cabinets.ToList()) if (!live.Contains(cabinet)) session.Watch.Unsubscribe(cabinet);
            foreach (uint cabinet in live) if (!session.Watch.Cabinets.Contains(cabinet)) session.Watch.Subscribe(cabinet);
        }

        static void Begin(Place place, WatchedPlay play)
        {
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
            if (drumming == null || place.Play.Ended)
            {
                person?.Rest(state);
                return;
            }
            var inputs = place.Play.Inputs[seat];
            for (; place.Read[seat] < inputs.Inputs.Count; place.Read[seat]++) drumming.Append(inputs.Inputs[place.Read[seat]].Ms, inputs.Inputs[place.Read[seat]].Type);
            drumming.Known(inputs.CompleteMs);
            double now = TimeOf(place.Play);
            person?.Drum(drumming, now);
            for (; place.Lit[seat] < inputs.Inputs.Count && inputs.Inputs[place.Lit[seat]].Ms <= now; place.Lit[seat]++)
            {
                // What was played before the player came is not made up for.
                if (inputs.Inputs[place.Lit[seat]].Ms < now - 150) continue;
                bool isKa = inputs.Inputs[place.Lit[seat]].Type is 0 or 3;
                place.Model.Strike(seat + 1, isKa);
                Struck?.Invoke(place.Model.id, seat + 1, isKa);
            }
        }
    }
}
