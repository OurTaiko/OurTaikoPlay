using System;
using System.Collections.Generic;
using System.Linq;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// Everybody else in the hall as the session has them, where they were a moment ago, and the player's own figure.
    /// The nearest few wear their own models; the rest are plain.
    /// </summary>
    public sealed class HallPeople : MonoBehaviour
    {
        /// <summary>How many besides the player are drawn finely, and how often that is settled anew.</summary>
        const int Fine = 8;
        /// <summary>How many of those without a model of their own are seen from so close that the plain one would not do.</summary>
        const int Close = 4;
        /// <summary>Metres from the eye within which somebody would fill the picture.</summary>
        const float InTheWay = 0.9f;
        const float SettleSeconds = 0.5f;
        /// <summary>The most nameplates at once, how much of one may be behind a nearer one's, and how often that is seen to.</summary>
        const int Plates = 10;
        const float Covered = 0.15f, PlateSeconds = 0.15f;
        /// <summary>Metres one that is fine already counts as nearer, so that two do not take turns.</summary>
        const float Stay = 1;
        /// <summary>How quickly somebody gets from where the server has them to their drum, metres a second.</summary>
        const float ToDrum = 2.2f;

        readonly Dictionary<string, HallPerson> people = new Dictionary<string, HallPerson>();
        WorldSession session;
        Transform eye;
        Camera sight;
        float settleIn, platesIn;
        readonly List<Rect> taken = new List<Rect>();

        /// <summary>The player's own figure, under their HallWalker.</summary>
        public HallPerson Me { get; private set; }

        /// <summary>The cabinet whose play the player watches, if any: nothing hangs before its screen, which names its players.</summary>
        public HallCabinet Watched { get; set; }

        public void Open(WorldSession world, Transform seenFrom, Transform walker)
        {
            session = world; eye = seenFrom; sight = seenFrom.GetComponent<Camera>();
            WorldPerson.Eye = seenFrom;
            Me = HallPerson.Create(walker, world.MyUserId, "", false);
            Me.SetFine(true, true);
            foreach (var player in world.Players.Values) Enter(player);
            world.PlayerEntered += Enter; world.PlayerLeft += Leave; world.EmoteShown += ShowEmote;
            Settle();
        }

        void OnDestroy()
        {
            if (session != null) { session.PlayerEntered -= Enter; session.PlayerLeft -= Leave; session.EmoteShown -= ShowEmote; }
            WorldPerson.Eye = null;
        }

        /// <summary>Somebody drawn here, by their id, the player too; null when there is no such.</summary>
        public HallPerson Of(string userId) => session != null && userId == session.MyUserId ? Me : people.TryGetValue(userId, out var person) ? person : null;

        /// <summary>Whoever sits at a cabinet's seat (1 or 2); null for nobody.</summary>
        public HallPerson At(int cabinet, int seat)
        {
            foreach (var person in people.Values) if (person.Cabinet == cabinet && person.Seat == seat) return person;
            return null;
        }

        void Enter(WorldPlayer player)
        {
            if (player.IsMe || people.ContainsKey(player.UserId)) return;
            var person = HallPerson.Create(transform, player.UserId, WorldText.Name(player.Nickname), true);
            var pose = player.PoseAt(session.Now);
            person.transform.SetPositionAndRotation(new Vector3(pose.X, 0, pose.Z), Quaternion.Euler(0, pose.Yaw, 0));
            people.Add(player.UserId, person);
            settleIn = 0;
        }

        void Leave(WorldPlayer player)
        {
            if (!people.Remove(player.UserId, out var person)) return;
            Destroy(person.gameObject);
            settleIn = 0;
        }

        void ShowEmote(string userId, int emote) => Of(userId)?.Figure.PlayEmote(emote);

        void Update()
        {
            if (session == null) return;
            double now = session.Now;
            foreach (var (id, person) in people)
            {
                if (!session.Players.TryGetValue(id, out var player)) continue;
                person.Sit((int)player.CabinetId, player.Seat + 1);
                person.SetInTheWay(new Vector2(eye.position.x - person.transform.position.x, eye.position.z - person.transform.position.z).magnitude < InTheWay);
                var body = person.transform;
                if (person.Cabinet != 0)
                {
                    var place = person.SeatPlace;
                    var turn = Quaternion.Euler(0, person.SeatYaw, 0);
                    float away = Vector3.Distance(body.position, place);
                    // Walks the last step; from farther it is there, as the server put it there.
                    if (away > 3) body.position = place;
                    body.SetPositionAndRotation(Vector3.MoveTowards(body.position, place, ToDrum * Time.deltaTime), Quaternion.RotateTowards(body.rotation, turn, 360 * Time.deltaTime));
                    person.Figure.Walk(away > 0.05f && away <= 3 ? ToDrum : 0);
                    continue;
                }
                var pose = player.PoseAt(now);
                body.SetPositionAndRotation(new Vector3(pose.X, 0, pose.Z), Quaternion.Euler(0, pose.Yaw, 0));
                person.Figure.Walk(player.SpeedAt(now));
            }
            settleIn -= Time.unscaledDeltaTime;
            if (settleIn <= 0) Settle();
            platesIn -= Time.unscaledDeltaTime;
            if (platesIn <= 0) SettlePlates();
        }

        void Settle()
        {
            settleIn = SettleSeconds;
            if (eye == null) return;
            float Away(HallPerson person) => Vector3.Distance(eye.position, person.transform.position) - (person.Figure.Model != PersonModel.DefaultLow ? Stay : 0);
            int place = 0;
            foreach (var person in people.Values.OrderBy(Away).ToList())
            {
                person.SetFine(place < Fine, place < Close);
                place++;
            }
        }

        /// <summary>The nearest ones' nameplates are shown, and none that a nearer one would cover.</summary>
        void SettlePlates()
        {
            platesIn = PlateSeconds;
            taken.Clear();
            var screen = Watched != null ? ScreenOf(Watched) : default;
            foreach (var person in people.Values.OrderBy(person => (person.transform.position - eye.position).sqrMagnitude))
            {
                bool plays = Watched != null && person.Cabinet == Watched.id;
                var place = taken.Count < Plates && !plays ? person.Plate.PlaceIn(sight) : null;
                person.Plate.HasRoom = place is { } mine && Shared(mine, screen) == 0 && taken.All(other => Shared(mine, other) < Covered * mine.width * mine.height);
                if (person.Plate.HasRoom) taken.Add(place.Value);
            }
        }

        /// <summary>Where a cabinet's screen is in the eye's picture, as PersonPlate.PlaceIn has it.</summary>
        Rect ScreenOf(HallCabinet cabinet)
        {
            var bounds = cabinet.screen.bounds;
            Vector2 least = Vector2.positiveInfinity, most = Vector2.negativeInfinity;
            for (int corner = 0; corner < 8; corner++)
            {
                var at = sight.WorldToViewportPoint(bounds.center + Vector3.Scale(bounds.extents, new Vector3((corner & 1) * 2 - 1, (corner & 2) - 1, (corner >> 2) * 2 - 1)));
                var seen = new Vector2((at.x - 0.5f) * sight.aspect, at.y - 0.5f);
                least = Vector2.Min(least, seen); most = Vector2.Max(most, seen);
            }
            return Rect.MinMaxRect(least.x, least.y, most.x, most.y);
        }

        static float Shared(Rect a, Rect b) => Mathf.Max(0, Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin)) * Mathf.Max(0, Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));

        /// <summary>Whom a line from the eye meets first, within a distance; null for nobody. The player's own figure does not count.</summary>
        public HallPerson Pick(Ray ray, float within)
        {
            HallPerson best = null;
            foreach (var person in people.Values)
            {
                // Against an upright post as thick as somebody is wide.
                var foot = person.transform.position;
                var flat = new Vector2(ray.direction.x, ray.direction.z);
                if (flat.sqrMagnitude < 1e-6f) continue;
                float along = Vector2.Dot(new Vector2(foot.x - ray.origin.x, foot.z - ray.origin.z), flat) / flat.sqrMagnitude;
                if (along <= 0 || along >= within) continue;
                var at = ray.origin + ray.direction * along;
                if (new Vector2(at.x - foot.x, at.z - foot.z).magnitude > 0.38f || at.y < -0.05f || at.y > 2.1f) continue;
                within = along; best = person;
            }
            return best;
        }
    }
}
