using OurTaiko.World;
using UnityEngine;
using static OurTaiko.Editor.HallDraft;

namespace OurTaiko.Editor
{
    /// <summary>
    /// The first hall, "arcade-1", drawn in code: a drum arcade on a festival night. Polished stone with brass in
    /// it, a stage of boards along the far wall where the four cabinets stand, each on its own colour's drumhead; the
    /// sign and a row of lanterns over them; a mural and red benches on the left, drinks and capsule machines on the
    /// right; the great drum and the barrels in the far corners; the street behind the door.
    /// Measures and places are HallPlan's, which the server keeps to as well.
    /// </summary>
    public static class HallModel
    {
        static Color Rgb(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
        static readonly Color Night = Rgb(0x4a3f8c), Vermilion = Rgb(0xe2452b), Brass = Rgb(0xd9a75a), Dark = Rgb(0x2a1a1c), Amber = Rgb(0xffc46a), Rose = Rgb(0xff5aa5), Ice = Rgb(0x6fdcff);
        /// <summary>The colour each cabinet stands on.</summary>
        static readonly Color[] Bays = { Rgb(0xff6a45), Rgb(0x4fd0c4), Rgb(0xffcf52), Rgb(0xb08cff) };

        static readonly Finish Beam = new Finish("slats", Rgb(0x9a7a70), 0, 0.04f), Felt = new Finish("plaster", Rgb(0xd8302a)), Metal = new Finish("white", Brass, 0, 0.35f),
            Black = new Finish("white", Rgb(0x18121e), 0, 0.1f), Timber = new Finish("plaster", Rgb(0x5a2418), 0, 0.1f), Red = new Finish("plaster", Vermilion, 0, 0.14f);

        const float Side = HallPlan.HalfWidth, Far = HallPlan.HalfDepth, Top = HallPlan.Height;
        /// <summary>Where the stone ends and the boards begin.</summary>
        const float StageAt = 2.3f;

        public static HallDraft Draw(string atlasList, int atlasSize)
        {
            var draft = new HallDraft(atlasList, atlasSize);
            Floor(draft); Walls(draft); Ceiling(draft); CabinetWall(draft); Door(draft); WestSide(draft); EastSide(draft); Pillars(draft); Lanterns(draft);
            GreatDrum(draft, new Vector3(-7.35f, 0, 4.7f)); Barrels(draft); Plants(draft);
            return draft;
        }

        static void Floor(HallDraft d)
        {
            d.Sheet(new Vector3(-Side, 0, -Far), Vector3.right, Vector3.forward, Side * 2, StageAt + Far, new Finish("floor", 0, 0.55f), 2);
            d.Sheet(new Vector3(-Side, 0, StageAt), Vector3.right, Vector3.forward, Side * 2, Far - StageAt, new Finish("wood", 0, 0.3f), 2);
            // The stage's edge: brass, and a running line of light let into it.
            d.Box(new Vector3(0, 0.004f, StageAt), new Vector3(Side * 2, 0.012f, 0.14f), Metal, 0, Faces.Up | Faces.South);
            for (int i = 0; i < 36; i++)
                d.Sheet(new Vector3(-Side + 0.06f + i * 0.5f, 0.0125f, StageAt - 0.022f), Vector3.right, Vector3.forward, 0.38f, 0.044f, new Finish("white", Amber, 1, 0, 0.02f + i / 36f));
            for (int i = 0; i < HallPlan.Cabinets; i++)
                d.Disc(new Vector3(HallPlan.CabinetX(i + 1), 0.006f, 3.62f), Vector3.up, Vector3.forward, 0.98f, 48, new Finish("crest", Color.Lerp(Bays[i], Color.white, 0.12f), 0.12f, 0.25f));
        }

        /// <summary>The upper wall, the slats below it and the lines between, along one side; `right` as somebody who looks at it has it.</summary>
        static void Wall(HallDraft d, Vector3 from, Vector3 right, float width)
        {
            var into = Vector3.Cross(Vector3.up, right);
            d.Sheet(from + Vector3.up * 1.1f, right, Vector3.up, width, Top - 1.1f, new Finish("plaster", Night), 2);
            d.Sheet(from + into * 0.06f + Vector3.up * 0.14f, right, Vector3.up, width, 0.9f, new Finish("slats", 0, 0.05f), 0.9f, 0.9f);
            void Rail(float low, float high, float deep, in Finish finish)
            {
                var at = from + Vector3.up * low;
                d.Sheet(at + into * deep, right, Vector3.up, width, high - low, finish, 3);
                d.Sheet(at + into * deep + Vector3.up * (high - low), right, -into, width, deep, finish, 3);
                if (low > 0) d.Sheet(at, right, into, width, deep, finish, 3);
            }
            Rail(0, 0.14f, 0.08f, Black);
            Rail(1.04f, 1.12f, 0.1f, Metal);
            // Light hidden behind a ledge under the ceiling.
            Rail(3.52f, 3.62f, 0.16f, new Finish("white", Rgb(0x5a3a2a), 0, 0.05f));
            d.Sheet(from + Vector3.up * 3.63f + into * 0.015f, right, Vector3.up, width, 0.05f, new Finish("white", Rose, 1), 3);
        }

        static void Walls(HallDraft d)
        {
            Wall(d, new Vector3(-Side, 0, Far), Vector3.right, Side * 2);
            Wall(d, new Vector3(-Side, 0, -Far), Vector3.forward, Far * 2);
            Wall(d, new Vector3(Side, 0, Far), Vector3.back, Far * 2);
            // The wall with the door in it.
            const float half = 1.35f, high = 2.45f;
            Wall(d, new Vector3(Side, 0, -Far), Vector3.left, Side - half);
            Wall(d, new Vector3(-half, 0, -Far), Vector3.left, Side - half);
            d.Sheet(new Vector3(half, high, -Far), Vector3.left, Vector3.up, half * 2, Top - high, new Finish("plaster", Night), 2);
            foreach (float s in new[] { -1f, 1f })
            {
                d.Solid(new Vector3(0, 2, s * (Far + 0.5f)), new Vector3(20, 6, 1));
                d.Solid(new Vector3(s * (Side + 0.5f), 2, 0), new Vector3(1, 6, 14));
            }
            d.Solid(new Vector3(0, -0.5f, 0), new Vector3(20, 1, 14)); d.Solid(new Vector3(0, Top + 0.5f, 0), new Vector3(20, 1, 14));
        }

        static void Ceiling(HallDraft d)
        {
            d.Sheet(new Vector3(-Side, Top, Far), Vector3.right, Vector3.back, Side * 2, Far * 2, new Finish("ceiling"), 1.5f);
            foreach (float z in new[] { -4.4f, -1.4f, 1.6f }) d.Box(new Vector3(0, Top - 0.14f, z), new Vector3(Side * 2, 0.28f, 0.24f), Beam, 2, Faces.North | Faces.South | Faces.Down);
            foreach (float x in new[] { -5.6f, 5.6f }) d.Box(new Vector3(x, Top - 0.11f, 0), new Vector3(0.22f, 0.22f, Far * 2), Beam, 2, Faces.East | Faces.West | Faces.Down);
            // Paper light boxes between the beams.
            foreach (float z in new[] { -2.9f, 0.1f })
                foreach (float x in new[] { -3.2f, 0, 3.2f })
                {
                    d.Box(new Vector3(x, Top - 0.05f, z), new Vector3(2.56f, 0.1f, 1.36f), new Finish("white", Dark), 0, Faces.Round | Faces.Down);
                    d.Sheet(new Vector3(x - 1.2f, Top - 0.105f, z + 0.6f), Vector3.right, Vector3.back, 2.4f, 1.2f, new Finish("shoji", Rgb(0xffe6c8), 0.92f), 1.2f);
                }
        }

        /// <summary>Behind and over the cabinets: a bay of each one's colour between posts, the lintel, the sign.</summary>
        static void CabinetWall(HallDraft d)
        {
            for (int i = 0; i < HallPlan.Cabinets; i++)
            {
                float x = HallPlan.CabinetX(i + 1);
                d.Sheet(new Vector3(x - 1.16f, 0.14f, Far - 0.115f), Vector3.right, Vector3.up, 2.32f, 2.86f, new Finish("wave", Color.Lerp(Bays[i], Rgb(0x241a4a), 0.45f)), 0.58f);
                foreach (float s in new[] { -1f, 1f }) d.Box(new Vector3(x + s * 1.13f, 1.55f, Far - 0.14f), new Vector3(0.035f, 2.8f, 0.03f), new Finish("white", Bays[i], 1, 0, 0.1f + i * 0.2f), 0, Faces.All);
                foreach (float s in new[] { -1f, 1f }) d.Haze(new Vector3(x + s * 1.13f, 1.55f, Far - 0.16f), Vector3.right, new Vector2(0.03f, 2.8f), 0.2f, Bays[i], 0.4f);
            }
            // What the queues' boards (HallCabinet) hang in.
            for (int i = 1; i <= HallPlan.Cabinets; i++)
            {
                var at = HallPlan.Board(i) + Vector3.forward * 0.035f;
                d.Box(at, new Vector3(HallPlan.BoardWidth + 0.08f, HallPlan.BoardHeight + 0.08f, 0.05f), Metal, 0, Faces.All);
                d.Box(at + Vector3.back * 0.012f, new Vector3(HallPlan.BoardWidth + 0.03f, HallPlan.BoardHeight + 0.03f, 0.04f), Black, 0, Faces.All & ~Faces.North);
            }
            for (int i = 0; i <= HallPlan.Cabinets; i++)
            {
                float x = -5.2f + i * 2.6f;
                d.Box(new Vector3(x, 1.5f, Far - 0.14f), new Vector3(0.24f, 3, 0.28f), Red, 1, Faces.Round);
                d.Box(new Vector3(x, 0.12f, Far - 0.16f), new Vector3(0.3f, 0.24f, 0.34f), Black, 0, Faces.Round | Faces.Up);
                d.Box(new Vector3(x, 2.86f, Far - 0.16f), new Vector3(0.3f, 0.08f, 0.34f), Metal);
            }
            // The lintel, as a festival stall's: a long beam with a small roof on it.
            d.Box(new Vector3(0, 3.02f, Far - 0.3f), new Vector3(10.9f, 0.2f, 0.6f), Red, 1, Faces.All & ~Faces.North);
            d.Box(new Vector3(0, 2.905f, Far - 0.6f), new Vector3(10.9f, 0.03f, 0.03f), new Finish("white", Amber, 1), 0, Faces.All);
            d.Face(new Vector3(-5.7f, 3.12f, Far - 0.86f), new Vector3(5.7f, 3.12f, Far - 0.86f), new Vector3(5.5f, 3.34f, Far - 0.2f), new Vector3(-5.5f, 3.34f, Far - 0.2f), new Finish("white", Rgb(0x2b2552), 0, 0.08f));
            for (int i = 0; i <= 38; i++)
            {
                float x = -5.7f + i * 0.3f, back = Mathf.Lerp(-5.5f, 5.5f, i / 38f);
                d.Bar(new Vector3(x, 3.13f, Far - 0.87f), new Vector3(back, 3.355f, Far - 0.2f), 0.05f, new Finish("white", Rgb(0x3a3270), 0, 0.1f));
                d.Disc(new Vector3(x, 3.13f, Far - 0.9f), Vector3.back, Vector3.up, 0.042f, 8, Metal);
            }
            d.Box(new Vector3(0, 3.1f, Far - 0.85f), new Vector3(11.5f, 0.035f, 0.05f), Metal, 0, Faces.All);
            // The sign on the roof, bulbs running round it.
            d.Box(new Vector3(0, 3.62f, Far - 0.62f), new Vector3(2.76f, 0.68f, 0.14f), Black, 0, Faces.All);
            d.Sheet(new Vector3(-1.34f, 3.285f, Far - 0.7f), Vector3.right, Vector3.up, 2.68f, 0.67f, new Finish("sign", 1));
            d.Haze(new Vector3(0, 3.62f, Far - 0.5f), Vector3.right, new Vector2(2.7f, 0.6f), 0.5f, Rose, 0.3f);
            for (int i = 0; i < 46; i++)
            {
                float t = i / 46f * 6.88f;
                var at = t < 2.76f ? new Vector3(-1.38f + t, 3.965f, 0) : t < 3.44f ? new Vector3(1.38f, 3.965f - (t - 2.76f), 0) : t < 6.2f ? new Vector3(1.38f - (t - 3.44f), 3.285f, 0) : new Vector3(-1.38f, 3.285f + (t - 6.2f), 0);
                at.z = Far - 0.71f;
                d.Box(at, Vector3.one * 0.034f, new Finish("white", Amber, 1, 0, 0.02f + i / 46f), 0, Faces.All & ~Faces.North);
            }
        }

        static void Door(HallDraft d)
        {
            const float z = -Far;
            // The street, a little way behind the glass.
            d.Face(new Vector3(1.75f, -0.05f, z - 0.5f), new Vector3(-1.75f, -0.05f, z - 0.5f), new Vector3(-1.75f, 2.65f, z - 0.5f), new Vector3(1.75f, 2.65f, z - 0.5f), new Finish("street", 0.95f), new Rect(0.04f, 0, 0.92f, 1));
            foreach (float s in new[] { -1f, 1f })
            {
                d.Sheet(new Vector3(s * 1.35f, 0, s < 0 ? z - 0.5f : z), s < 0 ? Vector3.forward : Vector3.back, Vector3.up, 0.5f, 2.45f, new Finish("plaster", Rgb(0x6a4a58)));
                // The sliding leaves' frames.
                for (int i = 0; i < 3; i++) d.Box(new Vector3(s * (0.03f + i * 0.63f), 1.22f, z - 0.08f), new Vector3(0.06f, 2.44f, 0.05f), Beam, 1, Faces.Round);
                d.Box(new Vector3(s * 0.66f, 0.13f, z - 0.08f), new Vector3(1.3f, 0.26f, 0.045f), Beam, 1);
                d.Box(new Vector3(s * 0.66f, 1.05f, z - 0.08f), new Vector3(1.3f, 0.06f, 0.045f), Metal);
                // A gate round it, as before a shrine.
                d.Turned(new Vector3(s * 1.62f, 0, z + 0.2f), Vector3.up, 14, Red, 2, new Vector2(0.125f, 0), new Vector2(0.115f, 2.95f));
                d.Turned(new Vector3(s * 1.62f, 0, z + 0.2f), Vector3.up, 14, Black, 1, new Vector2(0.17f, 0), new Vector2(0.17f, 0.26f), new Vector2(0.12f, 0.3f));
                d.Solid(new Vector3(s * 1.62f, 1.5f, z + 0.2f), new Vector3(0.34f, 3, 0.4f));
            }
            d.Sheet(new Vector3(1.35f, 2.45f, z), Vector3.left, Vector3.back, 2.7f, 0.5f, new Finish("white", Dark));
            d.Box(new Vector3(0, 2.62f, z + 0.2f), new Vector3(3.8f, 0.17f, 0.13f), Red, 1, Faces.All);
            d.Box(new Vector3(0, 2.8f, z + 0.2f), new Vector3(0.3f, 0.24f, 0.1f), Metal, 0, Faces.All);
            // The gate's top beam, its ends rising.
            for (int i = 0; i < 16; i++)
            {
                float x0 = -2.25f + i * 0.28125f, x1 = x0 + 0.28125f;
                float Rise(float x) => 2.93f + 0.16f * Mathf.Pow(Mathf.Abs(x) / 2.25f, 2.6f);
                void Slab(float low, float high, float deep, in Finish f)
                {
                    Vector3 P(float x, float y, float dz) => new Vector3(x, Rise(x) + y, z + 0.2f + dz);
                    d.Face(P(x1, low, deep), P(x0, low, deep), P(x0, high, deep), P(x1, high, deep), f);
                    d.Face(P(x0, low, -deep), P(x1, low, -deep), P(x1, high, -deep), P(x0, high, -deep), f);
                    d.Face(P(x0, high, -deep), P(x1, high, -deep), P(x1, high, deep), P(x0, high, deep), f);
                    d.Face(P(x0, low, deep), P(x1, low, deep), P(x1, low, -deep), P(x0, low, -deep), f);
                    if (i == 0) d.Face(P(x0, low, deep), P(x0, low, -deep), P(x0, high, -deep), P(x0, high, deep), f);
                    if (i == 15) d.Face(P(x1, low, -deep), P(x1, low, deep), P(x1, high, deep), P(x1, high, -deep), f);
                }
                Slab(0, 0.15f, 0.1f, Red);
                Slab(0.15f, 0.22f, 0.15f, Black);
            }
            // The curtain, in four strips.
            for (int i = 0; i < 4; i++)
            {
                float x = 1.18f - i * 0.59f, sway = 0.03f * Mathf.Sin(i * 2.1f);
                var part = new Rect(i * 0.25f, 0, 0.25f, 1);
                d.Face(new Vector3(x, 1.86f, z + 0.14f + sway), new Vector3(x - 0.575f, 1.86f, z + 0.14f - sway), new Vector3(x - 0.59f, 2.5f, z + 0.14f), new Vector3(x, 2.5f, z + 0.14f), new Finish("noren", 0.06f), part);
                d.Face(new Vector3(x - 0.575f, 1.86f, z + 0.135f - sway), new Vector3(x, 1.86f, z + 0.135f + sway), new Vector3(x, 2.5f, z + 0.135f), new Vector3(x - 0.59f, 2.5f, z + 0.135f), new Finish("noren", 0.06f), part);
            }
            d.Bar(new Vector3(-1.45f, 2.5f, z + 0.14f), new Vector3(1.45f, 2.5f, z + 0.14f), 0.035f, Metal);
            // The mat.
            d.Box(new Vector3(0, 0.006f, z + 0.95f), new Vector3(2.2f, 0.012f, 1.1f), new Finish("plaster", Rgb(0x8c2430)), 1.1f);
            // Paper windows and posters on both sides.
            foreach (float s in new[] { -1f, 1f }) Window(d, new Vector3(s * 3.55f, 2.1f, z), Vector3.left, 2.4f, 1.6f);
            string[] posters = { "poster_festival", "poster_wave", "poster_duo", "poster_night" };
            for (int i = 0; i < 4; i++) Poster(d, new Vector3(i < 2 ? -7.9f + i * 1.25f : 6.65f + (i - 2) * 1.25f, 2.05f, z), Vector3.left, 0.92f, posters[i], i % 2 == 0 ? -1.2f : 0.9f);
        }

        /// <summary>A paper window in its frame; `right` as somebody who looks at it has it.</summary>
        static void Window(HallDraft d, Vector3 middle, Vector3 right, float width, float height)
        {
            var into = Vector3.Cross(Vector3.up, right);
            var low = middle - right * width / 2 - Vector3.up * height / 2;
            d.Sheet(low + into * 0.03f, right, Vector3.up, width, height, new Finish("shoji", Rgb(0xffd49c), 0.62f), 0.8f);
            Frame(d, middle, right, into, width, height, 0.09f, Beam);
        }

        static void Frame(HallDraft d, Vector3 middle, Vector3 right, Vector3 into, float width, float height, float thick, in Finish finish)
        {
            middle += into * 0.05f;
            foreach (float s in new[] { -1f, 1f })
            {
                Vector3 side = right * (s * width / 2), tall = Vector3.up * (height / 2 + thick / 2), end = Vector3.up * (s * height / 2), wide = right * (width / 2 + thick / 2);
                d.Bar(middle + side - tall, middle + side + tall, thick, finish);
                d.Bar(middle + end - wide, middle + end + wide, thick, finish);
            }
        }

        static void Poster(HallDraft d, Vector3 middle, Vector3 right, float width, string picture, float tilt)
        {
            var into = Vector3.Cross(Vector3.up, right);
            var q = Quaternion.AngleAxis(tilt, into);
            Vector3 r = q * right, u = q * Vector3.up;
            float height = width * 296 / 208;
            d.Sheet(middle + into * 0.012f - r * width / 2 - u * height / 2, r, u, width, height, new Finish(picture, 0.1f, 0.1f));
        }

        static void WestSide(HallDraft d)
        {
            const float x = -Side, z = -0.55f, w = 5.4f, h = 5.4f * 448 / 1024, low = 1.13f;
            d.Sheet(new Vector3(x + 0.05f, low, z - w / 2), Vector3.forward, Vector3.up, w, h, new Finish("mural", 0.42f, 0.06f));
            Frame(d, new Vector3(x, low + h / 2, z), Vector3.forward, Vector3.right, w, h, 0.11f, Metal);
            foreach (float s in new[] { -1.35f, 1.35f }) Bench(d, new Vector3(x + 0.62f, 0, z + s), new Vector3(0.52f, 0.43f, 2.2f));
            Window(d, new Vector3(x, 2.1f, -4.5f), Vector3.forward, 1.6f, 1.6f);
        }

        /// <summary>A bench under red felt.</summary>
        static void Bench(HallDraft d, Vector3 at, Vector3 size)
        {
            d.Box(at + Vector3.up * (size.y - 0.05f), new Vector3(size.x, 0.1f, size.z), new Finish("wood", Rgb(0xd0a080)), 1, Faces.All);
            d.Box(at + Vector3.up * (size.y + 0.012f), new Vector3(size.x + 0.02f, 0.03f, size.z * 0.82f), Felt, 1, Faces.All);
            foreach (float s in new[] { -1f, 1f })
            {
                d.Box(at + new Vector3(s * (size.x / 2 + 0.012f), size.y - 0.1f, 0), new Vector3(0.016f, 0.22f, size.z * 0.82f), Felt, 1, Faces.All);
                foreach (float e in new[] { -1f, 1f }) d.Box(at + new Vector3(s * (size.x / 2 - 0.07f), (size.y - 0.1f) / 2, e * (size.z / 2 - 0.14f)), new Vector3(0.08f, size.y - 0.1f, 0.08f), Beam, 1, Faces.Round);
            }
            d.Solid(at + Vector3.up * 0.4f, new Vector3(size.x, 0.8f, size.z));
        }

        static void EastSide(HallDraft d)
        {
            // Drinks.
            string[] fronts = { "drinks_red", "drinks_blue", "drinks_red" };
            for (int i = 0; i < 3; i++)
            {
                const float wide = 0.98f, high = wide * 480 / 256, deep = 0.72f;
                var at = new Vector3(Side - 0.12f - deep / 2, high / 2, -3.9f + i * 1.06f);
                d.Box(at, new Vector3(deep, high, wide), new Finish("white", i == 1 ? Rgb(0x1f5fae) : Rgb(0xc8281e), 0, 0.12f), 0, Faces.North | Faces.South | Faces.Up);
                d.Sheet(at + new Vector3(-deep / 2, -high / 2, wide / 2), Vector3.back, Vector3.up, wide, high, new Finish(fronts[i], 0.78f, 0.15f));
                d.Solid(new Vector3(at.x, 1.2f, at.z), new Vector3(deep, 2.4f, wide + 0.08f));
            }
            // Capsule machines, two high.
            for (int i = 0; i < 4; i++)
                for (int k = 0; k < 2; k++)
                {
                    const float wide = 0.52f, deep = 0.46f;
                    var at = new Vector3(Side - 0.1f - deep / 2, 0.16f + wide / 2 + k * (wide + 0.03f), -0.55f + i * (wide + 0.02f));
                    d.Box(at, new Vector3(deep, wide, wide), new Finish("white", Rgb(0xe9dfcc), 0, 0.08f), 0, Faces.North | Faces.South | Faces.Up);
                    d.Sheet(at + new Vector3(-deep / 2, -wide / 2, wide / 2), Vector3.back, Vector3.up, wide, wide, new Finish("capsules", 0.35f, 0.12f));
                }
            d.Box(new Vector3(Side - 0.36f, 0.08f, 0.26f), new Vector3(0.52f, 0.16f, 2.24f), Black);
            d.Solid(new Vector3(Side - 0.34f, 0.7f, 0.26f), new Vector3(0.52f, 1.4f, 2.24f));
            Poster(d, new Vector3(Side, 2.18f, -0.35f), Vector3.back, 0.86f, "poster_duo", 1); Poster(d, new Vector3(Side, 2.18f, 0.75f), Vector3.back, 0.86f, "poster_festival", -1.4f);
            Window(d, new Vector3(Side, 2.75f, -2.84f), Vector3.back, 3.2f, 0.8f);
            Bench(d, new Vector3(Side - 0.62f, 0, 2.75f), new Vector3(0.52f, 0.43f, 1.9f));
            Window(d, new Vector3(Side, 2.1f, 2.75f), Vector3.back, 2.4f, 1.6f);
        }

        static void Pillars(HallDraft d)
        {
            foreach (float s in new[] { -1f, 1f })
            {
                var at = new Vector3(s * 5.6f, 0, -1.4f);
                const float wide = 0.46f;
                d.Box(at + Vector3.up * 0.55f, new Vector3(wide + 0.04f, 1.1f, wide + 0.04f), new Finish("slats", 0, 0.05f), 0.5f, Faces.Round);
                d.Box(at + Vector3.up * 1.13f, new Vector3(wide + 0.08f, 0.07f, wide + 0.08f), Metal, 0, Faces.All);
                d.Box(at + Vector3.up * 2.55f, new Vector3(wide, 2.9f, wide), Red, 1, Faces.Round);
                d.Box(at + Vector3.up * 3.32f, new Vector3(wide + 0.08f, 0.07f, wide + 0.08f), Metal, 0, Faces.All);
                foreach (float x in new[] { -1f, 1f }) foreach (float z in new[] { -1f, 1f })
                    d.Box(at + new Vector3(x * (wide / 2 + 0.004f), 2.22f, z * (wide / 2 + 0.004f)), new Vector3(0.022f, 2.1f, 0.022f), new Finish("white", s < 0 ? Ice : Rose, 1), 0, Faces.All);
                foreach (float z in new[] { -1f, 1f }) d.Haze(at + new Vector3(0, 2.22f, z * (wide / 2 + 0.02f)), Vector3.right, new Vector2(wide, 2.1f), 0.22f, s < 0 ? Ice : Rose, 0.14f);
                Poster(d, at + new Vector3(0, 1.95f, -wide / 2), Vector3.right, 0.4f, s < 0 ? "poster_night" : "poster_wave", 0);
                Poster(d, at + new Vector3(0, 1.95f, wide / 2), Vector3.left, 0.4f, s < 0 ? "poster_festival" : "poster_duo", 0);
                // A round seat about it.
                d.Turned(at, Vector3.up, 28, new Finish("slats", 0, 0.05f), 7, new Vector2(0.6f, 0), new Vector2(0.6f, 0.36f));
                d.Turned(at, Vector3.up, 28, Felt, 7, new Vector2(0.68f, 0.36f), new Vector2(0.7f, 0.4f), new Vector2(0.68f, 0.45f), new Vector2(0.64f, 0.46f), new Vector2(0.2f, 0.46f));
                d.Turned(at, Vector3.up, 28, Metal, 1, new Vector2(0.62f, 0), new Vector2(0.62f, 0.05f), new Vector2(0.6f, 0.05f));
                d.Solid(at + Vector3.up * 0.4f, new Vector3(1.2f, 0.8f, 1.2f)); d.Solid(at + Vector3.up * 2, new Vector3(wide, 4, wide));
            }
            // The way to the drums, over the entrance.
            foreach (float s in new[] { -1f, 1f }) d.Bar(new Vector3(s * 0.45f, 3.05f, -4.4f), new Vector3(s * 0.45f, 3.75f, -4.4f), 0.018f, Metal);
            d.Box(new Vector3(0, 2.85f, -4.4f), new Vector3(1.24f, 0.62f, 0.08f), Black, 0, Faces.All);
            d.Sheet(new Vector3(-0.58f, 2.56f, -4.443f), Vector3.right, Vector3.up, 1.16f, 0.58f, new Finish("arrow", 1));
            d.Sheet(new Vector3(0.58f, 2.56f, -4.357f), Vector3.left, Vector3.up, 1.16f, 0.58f, new Finish("arrow", 1));
            foreach (float s in new[] { -1f, 1f }) d.Haze(new Vector3(0, 2.85f, -4.4f + s * 0.05f), Vector3.right, new Vector2(1.1f, 0.5f), 0.28f, Ice, 0.12f);
        }

        static void Lantern(HallDraft d, Vector3 at, float radius, float height, Color color, int segments)
        {
            var outline = new Vector2[7];
            for (int i = 0; i < 7; i++) { float t = i / 6f * 2 - 1; outline[i] = new Vector2(radius * Mathf.Sqrt(1 - 0.78f * Mathf.Pow(Mathf.Abs(t), 5)), t * height / 2); }
            d.Turned(at, Vector3.up, segments, new Finish("lantern", color, 0.9f), 1, outline);
            d.Haze(at, null, new Vector2(radius, height * 0.6f), radius * 2.2f, color, 0.2f);
            float end = outline[0].x + 0.004f;
            foreach (float s in new[] { -1f, 1f }) d.Turned(at + Vector3.up * (s * height / 2 - 0.018f), Vector3.up, 8, Black, 1, new Vector2(0, 0), new Vector2(end, 0), new Vector2(end, 0.036f), new Vector2(0, 0.036f));
            d.Bar(at + Vector3.up * height / 2, at + Vector3.up * (height / 2 + 0.07f), 0.012f, Black);
        }

        static void Lanterns(HallDraft d)
        {
            Color red = Rgb(0xff6a42), white = Rgb(0xffe2b0);
            // Sagging lines across the hall and along it.
            void Line(Vector3 from, Vector3 to, int spans, int each, float sag)
            {
                for (int s = 0; s < spans; s++)
                {
                    Vector3 a = Vector3.Lerp(from, to, (float)s / spans), b = Vector3.Lerp(from, to, (s + 1f) / spans);
                    Vector3 On(float t) => Vector3.Lerp(a, b, t) + Vector3.down * (sag * 4 * t * (1 - t));
                    for (int i = 0; i < 10; i++) d.Bar(On(i / 10f), On((i + 1) / 10f), 0.014f, Black);
                    for (int i = 0; i < each; i++) Lantern(d, On((i + 0.5f) / each) + Vector3.down * 0.23f, 0.125f, 0.3f, (i + s) % 2 == 0 ? red : white, 10);
                }
            }
            foreach (float z in new[] { 1.45f, -4.6f }) Line(new Vector3(-Side, 3.86f, z), new Vector3(Side, 3.86f, z), 4, 5, 0.22f);
            foreach (float x in new[] { -5.6f, 5.6f }) Line(new Vector3(x, 3.8f, -4.4f), new Vector3(x, 3.8f, 1.6f), 2, 3, 0.16f);
            // Large ones on the roof over the cabinets, on both sides of the sign.
            for (int i = 0; i < 6; i++) foreach (float s in new[] { -1f, 1f }) Lantern(d, new Vector3(s * (1.85f + i * 0.72f), 3.6f, Far - 0.62f), 0.19f, 0.46f, i % 2 == 0 ? red : white, 14);
        }

        static void GreatDrum(HallDraft d, Vector3 at)
        {
            var axis = new Vector3(0.62f, 0, -0.78f).normalized;
            var middle = at + Vector3.up * 1.42f;
            const float r = 0.82f, half = 0.62f;
            var body = new Vector2[9];
            for (int i = 0; i < 9; i++) { float t = i / 8f * 2 - 1; body[i] = new Vector2(r + 0.1f * (1 - t * t), t * half); }
            d.Turned(middle, axis, 32, new Finish("lacquer", 0, 0.2f), 8, body);
            foreach (float s in new[] { -1f, 1f }) d.Disc(middle + axis * (s * (half + 0.004f)), axis * s, Vector3.up, r, 40, new Finish("skin", 0.05f, 0.04f));
            // Its stand: two crossed legs at each end and a base.
            var side = Vector3.Cross(Vector3.up, axis);
            foreach (float e in new[] { -0.42f, 0.42f })
            {
                foreach (float s in new[] { -1f, 1f }) d.Bar(at + axis * e + side * (s * 0.78f) + Vector3.up * 0.06f, at + axis * e - side * (s * 0.1f) + Vector3.up * 0.72f, 0.11f, Timber);
                d.Bar(at + axis * e - side * 0.95f + Vector3.up * 0.07f, at + axis * e + side * 0.95f + Vector3.up * 0.07f, 0.13f, Timber);
            }
            foreach (float s in new[] { -0.8f, 0.8f }) d.Bar(at - axis * 0.55f + side * s + Vector3.up * 0.07f, at + axis * 0.55f + side * s + Vector3.up * 0.07f, 0.1f, Timber);
            d.Solid(at + Vector3.up, new Vector3(1.7f, 2, 1.7f));
        }

        /// <summary>Festival barrels, stacked in the corner.</summary>
        static void Barrels(HallDraft d)
        {
            const float r = 0.31f, h = 0.6f;
            void Barrel(float x, float y, float z, float turn)
            {
                var at = new Vector3(x, y, z);
                d.Turned(at, Vector3.up, 20, new Finish("barrel", 0.04f), 2, new Vector2(r * 0.93f, 0), new Vector2(r, h * 0.3f), new Vector2(r, h * 0.7f), new Vector2(r * 0.93f, h));
                d.Disc(at + Vector3.up * h, Vector3.up, Quaternion.Euler(0, turn, 0) * Vector3.forward, r * 0.93f, 20, new Finish("lid"));
            }
            for (int row = 0; row < 3; row++)
                for (int i = 0; i < 4 - row; i++) Barrel(6.35f + row * 0.32f + i * 0.64f, row * h, 5.35f, i * 40);
            for (int i = 0; i < 3; i++) Barrel(6.7f + i * 0.64f, 0, 4.78f, i * 70);
            Barrel(7.02f, h, 4.8f, 10); Barrel(7.66f, h, 4.8f, 60);
            d.Solid(new Vector3(7.32f, 0.9f, 5.2f), new Vector3(2.7f, 1.8f, 1.5f));
        }

        static void Plants(HallDraft d)
        {
            void Plant(float x, float z, float size, int seed)
            {
                var at = new Vector3(x, 0, z);
                d.Turned(at, Vector3.up, 14, new Finish("wave", Rgb(0x3f62b8), 0, 0.12f), 3, new Vector2(0.15f * size, 0), new Vector2(0.23f * size, 0.38f * size), new Vector2(0.245f * size, 0.42f * size), new Vector2(0.21f * size, 0.42f * size), new Vector2(0.2f * size, 0.38f * size));
                d.Disc(at + Vector3.up * 0.385f * size, Vector3.up, Vector3.forward, 0.2f * size, 12, new Finish("white", Rgb(0x3a2418)));
                // Leaves in three arcs, each bent in the middle and seen from both sides.
                var random = new System.Random(seed);
                float Next() => (float)random.NextDouble();
                for (int i = 0; i < 22; i++)
                {
                    float a = i * 2.4f + Next(), reach = size * (0.55f + 0.45f * Next()), lift = 0.55f + 0.42f * (i % 3) + 0.2f * Next();
                    Vector3 way = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)), across = new Vector3(-way.z, 0, way.x) * (0.055f * size);
                    var root = at + Vector3.up * 0.4f * size + way * 0.04f;
                    Vector3 up = (way + Vector3.up * (lift * 2.2f)).normalized, over = (way + Vector3.up * (lift - 0.75f)).normalized;
                    Vector3 bend = root + up * (reach * 0.55f), tip = bend + over * (reach * 0.6f);
                    var leaf = new Finish("leaf", Color.Lerp(Color.white, Rgb(0xb8e07a), Next()), 0.03f);
                    void Blade(Vector3 p, Vector3 q, float w0, float w1, Rect part)
                    {
                        d.Face(p - across * w0, p + across * w0, q + across * w1, q - across * w1, leaf, part);
                        d.Face(p + across * w0, p - across * w0, q - across * w1, q + across * w1, leaf, part);
                    }
                    Blade(root, bend, 0.35f, 1, new Rect(0, 0, 1, 0.5f)); Blade(bend, tip, 1, 0.08f, new Rect(0, 0.5f, 1, 0.5f));
                }
                d.Solid(at + Vector3.up * 0.5f, new Vector3(0.4f, 1, 0.4f));
            }
            Plant(-2.25f, -5.45f, 1, 1); Plant(2.25f, -5.45f, 1, 2); Plant(-8.35f, 2.35f, 1.15f, 3); Plant(8.4f, 4.05f, 1, 4); Plant(-8.4f, -3.4f, 1, 5); Plant(8.4f, -5.2f, 1.1f, 6); Plant(8.45f, 1.6f, 0.8f, 7);
        }
    }
}
