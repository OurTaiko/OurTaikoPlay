using Newtonsoft.Json.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// Where the cabinet's drums are and every number the drumming is made with, read from drum.json, which OTView
    /// writes from its own sources (pnpm export:cabinet). The names are OTView's: what a number is for is said beside
    /// its namesake in src/hands (drum.ts, motion.ts, person.ts, grip.ts).
    ///
    /// Everything in this folder reckons as OTView does, in glTF's axes: +x right, +y up, the player looking to -z.
    /// Only DrumModel's makers and DrumPoser turn that into Unity's, whose z is the other way.
    /// </summary>
    public sealed class DrumGeometry
    {
        /// <summary>How close two hits of one hand are when they are one swing, in seconds: alone, and beside another such swing.</summary>
        public readonly struct RollGaps
        {
            public readonly double2 Alone, Chained;
            internal RollGaps(JToken t) { Alone = Pair64(t["alone"]); Chained = Pair64(t["chained"]); }
        }

        /// <summary>One seat's drum: the turn about the upright of whoever faces it, its middle, and what its player looks at.</summary>
        public readonly struct Seat
        {
            public readonly float Turn;
            public readonly float3 Centre;
            /// <summary>The middle of what the player watches of their own lane on the screen.</summary>
            public readonly float3 Lane;
            internal Seat(JToken t) { Turn = (float)t["turn"]; Centre = Vector(t["centre"]); Lane = Vector(t["lane"]); }
        }

        // drum, stick
        public readonly float Tilt, FaceRadius, RimRadius, StickLength, StickRadius, GripToTip;
        // stroke; a pair is of a stream's strokes and of one the whole arm makes.
        public readonly float Strike, Swing, Rise, RisingOut, RisingUp, Open, DonOff, KaOff, KaStray;
        public readonly float2 DonAside, DonUp, DonStray, KaDegrees, Stray, InwardDon, InwardKa;
        // motion, in seconds
        public readonly double OneStroke, Flowing, Stream, Apart, Together, Change;
        public readonly float Rest, Down, Raise, There, UpPart, LeastArm, Bounce, HighestBounce;
        public readonly int Settle;
        public readonly float ReboundLift, ReboundUp, ReboundSettles, PeakLeast, PeakFull, PeakPower, OverFrom, OverPart;
        public readonly RollGaps Same, KaDon, DonKa;
        // person
        public readonly float Away, EyesOverHead, HeadTurns, Straight, Stretch, Lean, StrikeLean, Sway, SwayTilt, BreathRate, BreathBy, BreathChest, NeckSway, HeadUp, HeadNod;
        public readonly float3 Palm, Hang;
        public readonly float2 Twist, NeckBack;
        // grip
        public readonly float GripLean, GripAhead, GripGive, GripYield, GripPress;
        /// <summary>How the game's own person holds the sticks: left, right.</summary>
        internal readonly DrumGrip[] DefaultGrips;

        readonly Seat first, second;

        /// <param name="seat">1 (the left drum) or 2.</param>
        public Seat Of(int seat) => seat == 1 ? first : second;

        /// <summary>Where the feet are of whoever stands so far from a seat's drum, from the middle of the cabinet's floor.</summary>
        public float3 StandAt(int seat, float away)
        {
            var drum = Of(seat);
            return new float3(drum.Centre.x, 0, drum.Centre.z) + math.rotate(quaternion.RotateY(drum.Turn), new float3(0, 0, away));
        }

        static DrumGeometry shared;
        /// <summary>The game's own, from Resources/World/drum.json.</summary>
        public static DrumGeometry Default => shared ??= new DrumGeometry(Resources.Load<TextAsset>("World/drum").text);

        public DrumGeometry(string json)
        {
            var root = JObject.Parse(json);
            first = new Seat(root["seats"]["1"]);
            second = new Seat(root["seats"]["2"]);

            JToken drum = root["drum"], stick = root["stick"];
            Tilt = (float)drum["tilt"]; FaceRadius = (float)drum["faceRadius"]; RimRadius = (float)drum["rimRadius"];
            StickLength = (float)stick["length"]; StickRadius = (float)stick["radius"]; GripToTip = (float)stick["gripToTip"];

            JToken stroke = root["stroke"], don = stroke["don"], ka = stroke["ka"];
            Strike = (float)stroke["strike"]; Swing = (float)stroke["swing"]; Rise = (float)stroke["rise"];
            RisingOut = (float)stroke["rising"]["out"]; RisingUp = (float)stroke["rising"]["up"]; Open = (float)stroke["open"];
            DonAside = Pair(don["aside"]); DonUp = Pair(don["up"]); DonOff = (float)don["off"]; DonStray = Pair(don["stray"]);
            KaDegrees = Pair(ka["degrees"]); KaOff = (float)ka["off"]; KaStray = (float)ka["stray"];
            Stray = Pair(stroke["stray"]);
            InwardDon = Pair(stroke["inward"]["don"]); InwardKa = Pair(stroke["inward"]["ka"]);

            JToken motion = root["motion"], rebound = motion["rebound"], peak = motion["peak"], rolls = motion["rolls"];
            OneStroke = (double)motion["oneStroke"]; Flowing = (double)motion["flowing"]; Stream = (double)motion["stream"];
            Apart = (double)motion["apart"]; Together = (double)motion["together"]; Change = (double)motion["change"];
            Rest = (float)motion["rest"]; Down = (float)motion["down"]; Raise = (float)motion["raise"]; There = (float)motion["there"];
            UpPart = (float)motion["upPart"]; LeastArm = (float)motion["leastArm"]; Settle = (int)motion["settle"];
            Bounce = (float)motion["bounce"]; HighestBounce = (float)motion["highestBounce"];
            ReboundLift = (float)rebound["lift"]; ReboundUp = (float)rebound["up"]; ReboundSettles = (float)rebound["settles"];
            PeakLeast = (float)peak["least"]; PeakFull = (float)peak["full"]; PeakPower = (float)peak["power"];
            OverFrom = (float)motion["over"]["from"]; OverPart = (float)motion["over"]["part"];
            Same = new RollGaps(rolls["same"]); KaDon = new RollGaps(rolls["kd"]); DonKa = new RollGaps(rolls["dk"]);

            JToken person = root["person"], arms = person["arms"], body = person["body"];
            Away = (float)person["away"]; EyesOverHead = (float)person["eyesOverHead"]; HeadTurns = (float)person["headTurns"]; Straight = (float)person["straight"];
            Palm = Vector(arms["palm"]); Hang = Vector(arms["hang"]); Stretch = (float)arms["stretch"]; Twist = Pair(arms["twist"]);
            Lean = (float)body["lean"]; StrikeLean = (float)body["strike"]; Sway = (float)body["sway"]; SwayTilt = (float)body["tilt"];
            BreathRate = (float)body["breath"]["rate"]; BreathBy = (float)body["breath"]["by"]; BreathChest = (float)body["breath"]["chest"];
            NeckBack = Pair(body["neck"]["back"]); NeckSway = (float)body["neck"]["sway"];
            HeadUp = (float)body["head"]["up"]; HeadNod = (float)body["head"]["nod"];

            var grip = root["grip"];
            GripLean = (float)grip["lean"]; GripAhead = (float)grip["ahead"]; GripGive = (float)grip["give"];
            GripYield = (float)grip["yield"]; GripPress = (float)grip["press"];
            DefaultGrips = new[] { new DrumGrip(grip["default"]["left"]), new DrumGrip(grip["default"]["right"]) };
        }

        static double2 Pair64(JToken t) => new double2((double)t[0], (double)t[1]);
        static float2 Pair(JToken t) => (float2)Pair64(t);
        internal static float3 Vector(JToken t) => new float3((float)t[0], (float)t[1], (float)t[2]);
        internal static quaternion Turn(JToken t) => new quaternion((float)t[0], (float)t[1], (float)t[2], (float)t[3]);
    }
}
