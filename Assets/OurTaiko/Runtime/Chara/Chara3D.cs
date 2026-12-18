using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OurTaiko.Chara
{
    /// <summary>
    /// The motions of animations.glb, in its order (YataiDON's AnimIndex): 26 motions, the same 26
    /// for a Don facing the other way, 58 later ones (from ExtraStart), and those 58 facing the other
    /// way (from ExtraMirrorStart). Chara3D picks a turned or 2P motion itself when mirrored.
    /// </summary>
    public enum DonAnim
    {
        BalloonFailure = 0, BalloonLoop = 1, BalloonNoBeat = 2, BalloonSuccess = 3, Bind = 4, Combo = 5,
        EntryIn = 6, EntryLoop = 7, FukkatuLoop = 8, FukkatuStart = 9, FullCombo = 10, FullGage = 11,
        GeneralJump = 12, GeneralLoop = 13, Miss = 14, Miss6 = 15, MissNormal = 16, NormDown = 17,
        NormLoop = 18, NormUp = 19, Normal = 20, Sabi = 21, SabiStart = 22, SelectLoop = 23,
        SelectPanelDown = 24, SelectPanelUp = 25,
        MirrorOffset = 26,
        Miss6Mirror = 40, MissMirror = 41,
        Entry1PCoschIn = 52, Entry1PCoschOut = 53, Entry1POut = 54, Entry1PSelect = 55, Entry1PSelectLoop = 56,
        Entry2PCoschIn = 57, Entry2PCoschOut = 58, Entry2POut = 59, Entry2PSelect = 60, Entry2PSelectLoop = 61,
        EntryOut = 62, Fukkatu1PSuccess = 63, Fukkatu2PSuccess = 64,
        FukkatuFace01 = 65, FukkatuFace02 = 66, FukkatuFace03 = 67,
        General1PFullGage = 68, General1PItemIn = 69, General1PItemLoop = 70, General1PItemOut = 71,
        General2PFullGage = 72, General2PItemIn = 73, General2PItemLoop = 74, General2PItemOut = 75,
        Kusu1PFailure = 76, Kusu1PIn = 77, Kusu1PLoop = 78, Kusu1PNoBeat = 79, Kusu1PSuccess01 = 80, Kusu1PSuccess02 = 81,
        Kusu2PFailure = 82, Kusu2PIn = 83, Kusu2PLoop = 84, Kusu2PNoBeat = 85, Kusu2PSuccess01 = 86, Kusu2PSuccess02 = 87,
        Result2PFailure = 88, Result2PFailureLoop = 89,
        ResultClear = 90, ResultClearKoshibai = 91, ResultClearLoop = 92,
        ResultFailure = 93, ResultFailureKoshibai = 94, ResultFailureLoop = 95,
        ResultFull = 96, ResultFullKoshibai = 97, ResultFullLoop = 98, ResultIn = 99, ResultLoop = 100,
        ResultPercious = 101, ResultPerciousKoshibai = 102, ResultPerciousLoop = 103,
        Select1PGin = 104, Select1POut = 105, Select2PGin = 106, Select2POut = 107,
        Swing01 = 108, Swing02 = 109,
        ExtraStart = Entry1PCoschIn,
        ExtraMirrorStart = 110,
    }

    /// <summary>
    /// How a Don looks: a whole costume, or a head and a body; the three body colours, the face of
    /// the sheet it starts with, the puchichara beside it (0: none) and its makeup (0: none):
    /// YataiDON's PlayerData chara_* fields. And the background it stands in (0: none), a still
    /// model in the Don's own space (OurTaikoNet's `background` part).
    /// </summary>
    [Serializable]
    public struct DonLook
    {
        public bool costume;
        public int cos, head, body, face, puchi, paint, background;
        public Color32 color1, color2, color3;

        public static readonly Color32 Rim = new Color32(249, 240, 225, 255);

        /// <summary>YataiDON chara_default_color_1/2: 1P is the blue-rimmed red Don, 2P the reverse.</summary>
        public static DonLook Default(int seat = 0) => new DonLook
        {
            costume = true,
            color1 = seat == 0 ? new Color32(104, 191, 192, 255) : new Color32(249, 71, 40, 255),
            color2 = seat == 0 ? new Color32(249, 71, 40, 255) : new Color32(104, 191, 192, 255),
            color3 = Rim,
        };
    }

    /// <summary>
    /// A 3D Don (YataiDON's Chara3D): its parts from Resources/Chara, the motion it plays (stepped
    /// by the song's tempo), its face, colours and puchichara. It draws itself into a render target
    /// in glTF space with YataiDON's camera; DonView puts that target on a canvas with the black
    /// outline and tint pass. Plain object: DonView owns one and disposes it.
    /// </summary>
    public sealed class Chara3D : IDisposable
    {
        /// <summary>
        /// YataiDON Chara3DConfig defaults and the PyTaikoGreen skin's chara_3d (which the Nijiiro skin
        /// inherits): the Don's size in 720-line pixels and its turn in degrees. Most places draw with
        /// the defaults; play and the AI window use the skin's 23° (useSkinPose).
        /// </summary>
        public const float Scale720 = 650f, RotX = 181.25f, RotY = 27.5f, SkinRotY = 23f, RotZ = 0f;

        const int Mirror = (int)DonAnim.MirrorOffset;
        const int ExtraStart = (int)DonAnim.ExtraStart;
        const int ExtraMirror = (int)DonAnim.ExtraMirrorStart - ExtraStart;

        /// <summary>
        /// A part as this Don wears it: its own meshes (skinned on the CPU), materials and recoloured
        /// textures over the shared part data.
        /// </summary>
        sealed class Part
        {
            public DonPart Data;
            public Mesh[] Meshes;
            public Vector3[][] Positions, Normals;
            /// <summary>
            /// The bind positions skinning starts from: the part's own, but the face plates' are
            /// this Don's own copy while it wears makeup (the part data is shared).
            /// </summary>
            public Vector3[][] Bind;
            public Material[] Materials;
            public Texture2D[] Recolored;
            public int[] JointMap;
            public Matrix4x4[] Skin;
        }

        readonly List<Part> parts = new List<Part>();
        /// <summary>
        /// The background the Don stands in (none or one): never posed, recoloured or given a face,
        /// and not one of `parts`, since it is drawn as a layer of its own (RenderBackground) and
        /// only hides the Don where it stands in front of it (Render).
        /// </summary>
        readonly List<Part> background = new List<Part>(1);
        readonly DonMotions motions;
        static Shader modelShader;

        public bool IsEmpty => parts.Count == 0;
        public bool HasBackground => background.Count > 0;
        /// <summary>The picture RenderBackground draws changed (the Don was turned) since it last drew.</summary>
        public bool BackgroundDirty { get; private set; } = true;
        /// <summary>The part of the area the last RenderBackground drew in, as Covered is the Don's.</summary>
        public Rect BackgroundCovered { get; private set; }

        int animFrame, appliedAnim = -1, appliedFrame = -1;
        /// <summary>
        /// The motion playing (a turned or 2P one when mirrored), the one asked for, and the one a
        /// one-shot goes back to (as asked for: it is turned again when it starts).
        /// </summary>
        int animIndex = (int)DonAnim.Normal, requestedAnim = (int)DonAnim.Normal, prevAnim = (int)DonAnim.Normal;
        /// <summary>
        /// How the motion runs: looping, or held where it is (SetFrozen).
        /// holding: a one-shot that stays on its last frame (YataiDON holds_last_frame).
        /// </summary>
        bool looping = true, frozen, holding;
        double lastFrameMs;
        /// <summary>The chart's beat (SetBeat), and whether it moved on since the last one.</summary>
        double beat = double.NegativeInfinity;
        bool beatAdvanced;
        int currentFace = -1;
        Texture2D faceSheet;
        int faceCount;

        public float Bpm { get; set; } = 100;
        public bool Mirrored { get; private set; }
        public float RotationX { get; private set; } = RotX;
        public float RotationY { get; private set; } = RotY;
        public float RotationZ { get; private set; } = RotZ;
        public Color TintColor { get; private set; } = Color.black;
        public float TintAmount { get; private set; }
        public int PuchiIndex { get; private set; }
        public Texture2D PuchiTexture { get; private set; }
        /// <summary>The puchichara's animation when it is an .otanim (PuchiTexture is then its texture).</summary>
        public Otanim PuchiAnim { get; private set; }
        /// <summary>The clock the two-frame puchichara is drawn at (YataiDON draw_puchi: 850 ms a frame, whatever the tempo).</summary>
        public double PuchiMs { get; private set; }
        /// <summary>
        /// The tempo an .otanim puchichara's frame rates are for: at it, a clip plays as authored.
        /// The Don's own resting tempo (Bpm's default), so menus show it as made.
        /// </summary>
        public const float PuchiAnimBpm = 100;
        /// <summary>
        /// The clock an .otanim puchichara plays on: it follows the Don's tempo, running Bpm /
        /// PuchiAnimBpm as fast as PuchiMs, so it keeps pace with the Don on slow and fast charts.
        /// It never runs backwards, and a change of tempo changes its pace from then on.
        /// </summary>
        public double PuchiAnimMs { get; private set; }
        double puchiAnimAt = double.NaN;
        public int PaintIndex { get; private set; }
        /// <summary>The sheet the face plates show: the plain one, or the makeup's.</summary>
        public Texture2D FaceSheet => faceSheet;
        /// <summary>Something the drawn picture shows changed since the last Render.</summary>
        public bool Dirty { get; set; } = true;
        /// <summary>
        /// The part of the area the last Render drew in, black line included (units, y down from the
        /// area's top left; it may reach past the area). Empty when there was nothing to draw.
        /// </summary>
        public Rect Covered { get; private set; }
        public DonAnim Anim => (DonAnim)animIndex;
        /// <summary>The motion last asked for (SetAnim), before it was turned for a mirrored Don.</summary>
        public DonAnim Requested => (DonAnim)requestedAnim;
        /// <summary>YataiDON is_balloon_result: cheering or sulking about a balloon.</summary>
        public bool IsBalloonResult => BaseAnim(animIndex) is (int)DonAnim.BalloonSuccess or (int)DonAnim.BalloonFailure;
        public int Face => currentFace;

        public static double NowMs => Time.realtimeSinceStartupAsDouble * 1000;

        /// <summary>A costume (look.costume) or a head and a body, recoloured, with its face and puchichara.</summary>
        public Chara3D(DonLook look, bool mirror = false, bool useSkinPose = false)
        {
            motions = DonLibrary.Motions;
            if (modelShader == null) modelShader = Resources.Load<Shader>(DonLibrary.Root + "DonModel");
            Mirrored = mirror;
            if (useSkinPose) RotationY = SkinRotY;
            faceSheet = DonLibrary.FaceSheet;
            faceCount = SheetFaces(faceSheet);
            if (look.costume)
            {
                AddPart(MakePart(DonLibrary.Acquire("cos", look.cos) ?? DonLibrary.Acquire("cos", 0)));
            }
            else
            {
                AddPart(MakePart(DonLibrary.Acquire("body", look.body) ?? DonLibrary.Acquire("body", 0)));
                AddPart(MakePart(DonLibrary.Acquire("head", look.head, true) ?? DonLibrary.Acquire("head", 0, true)));
            }
            // A background that is not here (not downloaded) is none: no other one stands in for it.
            if (look.background > 0 && MakePart(DonLibrary.Acquire("background", look.background)) is Part back) background.Add(back);
            // YataiDON's order: the constructor's first face and motion, then make_chara_from_player_data's
            // colours, face and puchichara (the motion's own faces take over at its next frame).
            ApplyFace(0);
            SetAnim(DonAnim.Normal);
            SetDonColors(look.color1, look.color2, look.color3);
            ApplyFace(look.face);
            SetPuchi(look.puchi);
            SetPaint(look.paint);
        }

        void AddPart(Part part)
        {
            if (part != null) parts.Add(part);
        }

        /// <summary>
        /// This Don's own copy of a part: a mesh per primitive, a material per its materials, and its
        /// joints matched to the motions' by name. Null for a part that is not there.
        /// </summary>
        Part MakePart(DonPart data)
        {
            if (data == null) return null;
            var part = new Part
            {
                Data = data,
                Meshes = new Mesh[data.Primitives.Count],
                Positions = new Vector3[data.Primitives.Count][],
                Normals = new Vector3[data.Primitives.Count][],
                Bind = new Vector3[data.Primitives.Count][],
                Materials = new Material[data.Materials.Count],
                Recolored = new Texture2D[data.Materials.Count],
                JointMap = new int[data.JointNames.Length],
                Skin = new Matrix4x4[data.JointNames.Length],
            };
            for (int j = 0; j < part.JointMap.Length; j++)
            {
                part.JointMap[j] = motions.Joints.TryGetValue(data.JointNames[j], out int k) ? k : -1;
                part.Skin[j] = Matrix4x4.identity;
            }
            for (int m = 0; m < data.Materials.Count; m++)
            {
                var info = data.Materials[m];
                var material = new Material(modelShader) { name = info.Name, hideFlags = HideFlags.DontSave };
                if (info.Face) material.mainTexture = faceSheet;
                else if (info.Image >= 0 && info.Image < data.Images.Length) material.mainTexture = data.Images[info.Image];
                material.SetColor("_Color", info.Color);
                // glTF space (right-handed, as raylib draws it) through Unity's matrices turns the
                // winding round: raylib's back-face culling is Front here and its Front (the outline
                // hull) is Back.
                material.SetFloat("_Cull", (float)(info.TwoSided ? CullMode.Off : CullMode.Front));
                material.SetFloat("_OutlineCull", (float)CullMode.Back);
                material.SetFloat("_AlphaClip", info.Face ? 0 : 1);
                material.SetVector("_UvRect", new Vector4(1, 1, 0, 0));
                part.Materials[m] = material;
            }
            for (int p = 0; p < data.Primitives.Count; p++)
            {
                var prim = data.Primitives[p];
                var mesh = new Mesh { name = "Don part", hideFlags = HideFlags.DontSave };
                if (prim.Positions.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.MarkDynamic();
                part.Bind[p] = prim.Positions;
                part.Positions[p] = (Vector3[])prim.Positions.Clone();
                part.Normals[p] = (Vector3[])prim.Normals.Clone();
                mesh.vertices = part.Positions[p];
                mesh.normals = part.Normals[p];
                mesh.uv = prim.Uv;
                var colors = new Color[prim.Thickness.Length];
                for (int i = 0; i < colors.Length; i++) colors[i] = new Color(1, prim.Thickness[i], 1, 1);
                mesh.colors = colors;
                mesh.SetTriangles(prim.Indices, 0, false);
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10);
                part.Meshes[p] = mesh;
            }
            return part;
        }

        public void Dispose()
        {
            foreach (var part in parts) Free(part);
            parts.Clear();
            foreach (var part in background) Free(part);
            background.Clear();
        }

        static void Free(Part part)
        {
            foreach (var mesh in part.Meshes) Destroy(mesh);
            foreach (var material in part.Materials) Destroy(material);
            foreach (var texture in part.Recolored) Destroy(texture);
            DonLibrary.Release(part.Data);
        }

        static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        // ---- look ----

        static int SheetFaces(Texture2D sheet) => sheet != null && sheet.width > 0 ? sheet.height / sheet.width : 0;

        /// <summary>Shows a face of the sheet (they run down it) on the face plates; one the sheet does not have changes nothing.</summary>
        public void ApplyFace(int face)
        {
            int count = faceCount;
            if (face < 0 || face >= count) return;
            var rect = new Vector4(1, 1f / count, 0, 1f - (face + 1f) / count);
            foreach (var part in parts)
                if (part.Data.FaceMaterial >= 0) part.Materials[part.Data.FaceMaterial].SetVector("_UvRect", rect);
            currentFace = face;
            Dirty = true;
        }

        /// <summary>
        /// YataiDON recolor_texture: on the recolourable textures, reddish texels take the body
        /// colour, greenish the face colour and bluish the rim; greys and near-blacks stay.
        /// </summary>
        public void SetDonColors(Color32 body, Color32 face, Color32 rim)
        {
            foreach (var part in parts)
            {
                for (int m = 0; m < part.Materials.Length; m++)
                {
                    var info = part.Data.Materials[m];
                    if (!info.Recolor || info.Image < 0 || info.Image >= part.Data.Images.Length) continue;
                    var source = part.Data.Images[info.Image];
                    if (source == null) continue;
                    var pixels = source.GetPixels32();
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        var c = pixels[i];
                        int strongest = Math.Max(c.r, Math.Max(c.g, c.b)), weakest = Math.Min(c.r, Math.Min(c.g, c.b));
                        if (strongest <= 0.05f * 255 || strongest - weakest <= 0.08f * 255) continue;
                        Color32 o = c.b > c.r && c.b >= c.g ? rim : c.g > c.r && c.g > c.b ? face : body;
                        pixels[i] = new Color32(o.r, o.g, o.b, c.a);
                    }
                    var texture = part.Recolored[m];
                    if (texture == null || texture.width != source.width || texture.height != source.height)
                    {
                        Destroy(texture);
                        texture = part.Recolored[m] = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true)
                        {
                            name = "Don recoloured", hideFlags = HideFlags.DontSave,
                            filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat,
                        };
                    }
                    texture.SetPixels32(pixels);
                    texture.Apply(true, false);
                    part.Materials[m].mainTexture = texture;
                }
            }
            Dirty = true;
        }

        public void SetPuchi(int index)
        {
            if (index == PuchiIndex && (index <= 0 || PuchiTexture != null)) return;
            PuchiIndex = index;
            PuchiTexture = DonLibrary.Puchi(index);
            PuchiAnim = DonLibrary.PuchiAnim(index);
        }

        /// <summary>
        /// YataiDON Chara3D::set_paint: the makeup's face sheet (3dchara/paint/&lt;index>.png, downloaded)
        /// in place of the plain one, on the same face plates; 0 is the plain face again. A makeup
        /// that is not here changes nothing.
        /// </summary>
        public void SetPaint(int index)
        {
            if (index < 0) index = 0;
            if (index == PaintIndex) return;
            var sheet = index > 0 ? DonLibrary.Paint(index) : DonLibrary.FaceSheet;
            if (sheet == null) return;
            PaintIndex = index;
            faceSheet = sheet;
            faceCount = SheetFaces(sheet);
            foreach (var part in parts)
                if (part.Data.FaceMaterial >= 0) part.Materials[part.Data.FaceMaterial].mainTexture = sheet;
            int face = Math.Max(currentFace, 0);
            currentFace = -1;
            ApplyFace(face);
            Dirty = true;
        }

        public void SetTint(Color color, float amount)
        {
            if (TintColor == color && TintAmount == amount) return;
            TintColor = color; TintAmount = amount;
        }

        public void SetRotation(float x, float y, float z)
        {
            if (RotationX == x && RotationY == y && RotationZ == z) return;
            RotationX = x; RotationY = y; RotationZ = z;
            Dirty = BackgroundDirty = true;
        }

        /// <summary>Back to YataiDON's default size and turn, facing the given way.</summary>
        public void UseDefaultPose(bool mirror)
        {
            RotationX = RotX; RotationY = RotY; RotationZ = RotZ;
            Mirrored = mirror;
            SetAnim((DonAnim)requestedAnim);
            Dirty = BackgroundDirty = true;
        }

        /// <summary>Turns the Don round, keeping the running motion's place.</summary>
        public void SetMirror(bool value)
        {
            if (Mirrored == value) return;
            Mirrored = value;
            int frame = animFrame;
            double frameMs = lastFrameMs;
            SetAnim((DonAnim)requestedAnim);
            animFrame = frame;
            lastFrameMs = frameMs;
            Dirty = BackgroundDirty = true;
        }

        // ---- motion ----

        /// <summary>
        /// The motion a (possibly turned) index is. In the turned half of the first 26 miss6 comes
        /// before miss (the glb's names sort that way), so 40 is DON_MISS6 and 41 DON_MISS; YataiDON's
        /// base_anim (index % 26) has them the wrong way round, which turned a mirrored Don's miss into
        /// miss6 when it was turned round or went back to it.
        /// </summary>
        static int BaseAnim(int index) => index == (int)DonAnim.Miss6Mirror ? (int)DonAnim.Miss6
            : index == (int)DonAnim.MissMirror ? (int)DonAnim.Miss
            : index >= (int)DonAnim.ExtraMirrorStart ? index - ExtraMirror
            : index >= ExtraStart ? index : index % Mirror;

        /// <summary>The motion `anim` is, whichever way it faces and whichever player's it is.</summary>
        public static DonAnim BaseOf(DonAnim anim) => (DonAnim)BaseAnim((int)anim);

        /// <summary>The same motion facing the other way.</summary>
        static int MirrorOf(int b) => b + (b >= ExtraStart ? ExtraMirror : Mirror);

        /// <summary>
        /// YataiDON two_player_of: the later motions that have a 2P version play it on a mirrored Don
        /// instead of being turned round.
        /// </summary>
        static int TwoPlayerOf(int b)
        {
            switch ((DonAnim)b)
            {
                case DonAnim.Entry1PCoschIn: case DonAnim.Entry1PCoschOut: case DonAnim.Entry1POut:
                case DonAnim.Entry1PSelect: case DonAnim.Entry1PSelectLoop:
                    return b + DonAnim.Entry2PCoschIn - DonAnim.Entry1PCoschIn;
                case DonAnim.Fukkatu1PSuccess: return (int)DonAnim.Fukkatu2PSuccess;
                case DonAnim.General1PFullGage: case DonAnim.General1PItemIn: case DonAnim.General1PItemLoop:
                case DonAnim.General1PItemOut:
                    return b + DonAnim.General2PFullGage - DonAnim.General1PFullGage;
                case DonAnim.Kusu1PFailure: case DonAnim.Kusu1PIn: case DonAnim.Kusu1PLoop: case DonAnim.Kusu1PNoBeat:
                case DonAnim.Kusu1PSuccess01: case DonAnim.Kusu1PSuccess02:
                    return b + DonAnim.Kusu2PFailure - DonAnim.Kusu1PFailure;
                case DonAnim.ResultFailure: return (int)DonAnim.Result2PFailure;
                case DonAnim.ResultFailureLoop: return (int)DonAnim.Result2PFailureLoop;
                case DonAnim.Select1PGin: case DonAnim.Select1POut:
                    return b + DonAnim.Select2PGin - DonAnim.Select1PGin;
                default: return -1;
            }
        }

        /// <summary>YataiDON holds_last_frame: these one-shots stay on their last frame.</summary>
        static bool HoldsLastFrame(int b) => b == (int)DonAnim.Entry1POut || b == (int)DonAnim.Entry2POut
            || b == (int)DonAnim.Select1POut || b == (int)DonAnim.Select2POut;

        /// <summary>The kusudama pump is named a loop but plays once a hit.</summary>
        static bool IsKusuPump(int b) => b == (int)DonAnim.Kusu1PLoop || b == (int)DonAnim.Kusu2PLoop;

        public int AnimCount => motions.Count;
        public string AnimName(int index) => index >= 0 && index < motions.Count ? motions.Names[index] : "";

        /// <summary>
        /// The motion of the file this Don plays for a base motion: itself, or on a mirrored Don its
        /// 2P version (which `b` then becomes) or its turned copy.
        /// </summary>
        int MotionOf(ref int b)
        {
            if (!Mirrored) return b;
            int twoP = TwoPlayerOf(b);
            if (twoP >= 0) return b = twoP;
            int i = MirrorOf(b);
            if (b == (int)DonAnim.Miss || b == (int)DonAnim.Miss6) i = (int)DonAnim.Miss6Mirror + (int)DonAnim.MissMirror - i;
            return i;
        }

        /// <summary>
        /// Bakes the motions SetAnim would play for `anims` now, while there is time for it: a motion
        /// is otherwise baked in the frame that first plays it (DonMotions), a few milliseconds each.
        /// </summary>
        public void Prepare(IReadOnlyList<DonAnim> anims)
        {
            foreach (var anim in anims)
            {
                int b = BaseAnim((int)anim);
                motions.Bake(MotionOf(ref b));
            }
        }

        /// <summary>
        /// YataiDON Chara3D::set_anim. Loops (and the motions that hold) become what a one-shot
        /// returns to when it ends; ENTRY_IN and FUKKATU_START queue their loop first. A motion the
        /// file does not have plays DON_NORMAL. (YataiDON also loops DON_MISS, for a miss that its
        /// Player ends at the next good note; here a miss is a one-shot, as the lane drives it.)
        /// </summary>
        public void SetAnim(DonAnim anim)
        {
            int requested = (int)anim;
            int b = BaseAnim(requested);
            if (b == (int)DonAnim.EntryIn) SetAnim(DonAnim.EntryLoop);
            else if (b == (int)DonAnim.FukkatuStart) SetAnim(DonAnim.FukkatuLoop);
            int i = MotionOf(ref b);
            if (i >= motions.Count && motions.Count > 0 && b != (int)DonAnim.Normal)
            {
                SetAnim(DonAnim.Normal);
                return;
            }
            if (i < 0 || i >= motions.Count) return;
            if (b == (int)DonAnim.Normal || b == (int)DonAnim.Sabi || b == (int)DonAnim.BalloonNoBeat ||
                b == (int)DonAnim.Miss6 || b == (int)DonAnim.Kusu1PNoBeat || b == (int)DonAnim.Kusu2PNoBeat ||
                b == (int)DonAnim.FukkatuFace01 || AnimName(i).Contains("loop") && !IsKusuPump(b))
                looping = true;
            else
            {
                if (looping) prevAnim = requestedAnim; // not while chaining one-shots, or one would return to itself
                looping = false;
            }
            animIndex = i;
            requestedAnim = requested;
            animFrame = 0;
            holding = false;
            lastFrameMs = 0;
            Dirty = true;
            ApplyAnimFace();
            if (frozen) ApplyPose();
        }

        /// <summary>YataiDON apply_anim_face: the face the motion shows at this frame, when it sets one.</summary>
        void ApplyAnimFace()
        {
            if (animIndex < 0 || animIndex >= motions.Count) return;
            var track = motions.Faces(animIndex);
            if (track.Length == 0) return;
            int face = track[Math.Min(animFrame, track.Length - 1)];
            if (face != currentFace) ApplyFace(face);
        }

        /// <summary>Frozen, the motion stays on the frame it is at: Update no longer steps it.</summary>
        public void SetFrozen(bool value)
        {
            if (frozen == value) return;
            frozen = value;
            if (frozen) ApplyPose(); else lastFrameMs = 0;
        }

        /// <summary>Holds the running motion at a point of its loop (0..1, wrapped).</summary>
        public void SetAnimProgress(float progress)
        {
            if (animIndex < 0 || animIndex >= motions.Count) return;
            int loopFrames = motions.FrameCounts[animIndex] - 1;
            if (loopFrames <= 0) return;
            float cycle = progress - Mathf.Floor(progress);
            animFrame = Math.Min(loopFrames - 1, (int)(cycle * loopFrames));
            ApplyPose();
        }

        /// <summary>
        /// The chart's beat at this frame (YataiDON set_beat): a looping motion of the first 52 then
        /// follows the beat instead of the clock.
        /// </summary>
        public void SetBeat(double chartBeat)
        {
            beatAdvanced = chartBeat > beat;
            beat = chartBeat;
        }

        /// <summary>
        /// YataiDON Chara3D::update. A loop of the first 52 motions lasts a beat (DON_NORMAL four,
        /// DON_NORM_LOOP two, DON_SABI eight, the balloon loop half, the entry and select loops a
        /// little less); while the chart's beat moves on, a loop shows the frame of its place in the
        /// beat, otherwise frames are stepped by the clock. The later motions play at 60 frames a
        /// second. A one-shot then goes back, or holds its last frame.
        /// </summary>
        public void Update(double currentMs)
        {
            PuchiMs = currentMs;
            if (currentMs > puchiAnimAt) PuchiAnimMs += (currentMs - puchiAnimAt) * Math.Max(0f, Bpm) / PuchiAnimBpm;
            puchiAnimAt = currentMs;
            if (frozen || holding || animIndex < 0 || animIndex >= motions.Count || Bpm <= 0) return;
            int kf = motions.FrameCounts[animIndex];
            if (kf <= 0) return;
            double msPerBeat = 60000.0 / Bpm;
            int b = BaseAnim(animIndex);
            bool beatSynced = b < ExtraStart || kf <= 2;
            if (!beatSynced) msPerBeat = (kf - 1) * 1000.0 / DonMotions.FrameRate;
            else if (b == (int)DonAnim.Normal) msPerBeat *= 4;
            else if (b == (int)DonAnim.NormLoop) msPerBeat *= 2;
            else if (b == (int)DonAnim.Sabi) msPerBeat *= 8;
            if (b == (int)DonAnim.EntryLoop || b == (int)DonAnim.SelectLoop) msPerBeat /= 1.20;
            if (b == (int)DonAnim.BalloonLoop) msPerBeat /= 2;
            int loopFrames = kf - 1;
            if (loopFrames <= 0)
            {
                if (currentMs - lastFrameMs >= msPerBeat && !looping)
                {
                    lastFrameMs = currentMs;
                    SetAnim((DonAnim)prevAnim);
                    looping = true;
                }
            }
            else if (looping && beatSynced && beatAdvanced)
            {
                double beatsPerLoop = msPerBeat * Bpm / 60000.0;
                double phase = beat % beatsPerLoop;
                if (phase < 0) phase += beatsPerLoop;
                int frame = Math.Min((int)(phase / beatsPerLoop * loopFrames), loopFrames - 1);
                lastFrameMs = currentMs;
                if (frame != animFrame)
                {
                    animFrame = frame;
                    ApplyPose();
                }
            }
            else
            {
                double msPerFrame = msPerBeat / loopFrames;
                int steps = (int)((currentMs - lastFrameMs) / msPerFrame);
                if (steps > loopFrames * 2)
                {
                    // a motion just started (or the clock jumped): one frame, not a burst
                    steps = 1;
                    lastFrameMs = currentMs - msPerFrame;
                }
                for (int i = 0; i < steps; i++)
                {
                    lastFrameMs += msPerFrame;
                    animFrame = (animFrame + 1) % loopFrames;
                    if (!looping && animFrame == loopFrames - 1 && HoldsLastFrame(b))
                    {
                        animFrame = loopFrames;
                        holding = true;
                        break;
                    }
                    if (!looping && animFrame == loopFrames - 1)
                    {
                        SetAnim((DonAnim)prevAnim);
                        looping = true;
                        break;
                    }
                }
                if (steps > 0) ApplyPose();
            }
        }

        /// <summary>Skins the parts to the motion's frame, unless they already are in that pose, and shows its face.</summary>
        void ApplyPose()
        {
            if (appliedAnim == animIndex && appliedFrame == animFrame) return;
            if (animIndex < 0 || animIndex >= motions.Count) return;
            var poses = motions.Poses(animIndex);
            int joints = motions.JointCount;
            int frame = Math.Min(animFrame, motions.FrameCounts[animIndex] - 1);
            foreach (var part in parts)
            {
                for (int j = 0; j < part.Skin.Length; j++)
                {
                    int k = part.JointMap[j];
                    // bones the glb does not animate stay at the part's bind pose
                    part.Skin[j] = k >= 0 ? poses[frame * joints + k] * part.Data.InverseBind[j] : Matrix4x4.identity;
                }
                SkinPart(part);
            }
            appliedAnim = animIndex;
            appliedFrame = animFrame;
            ApplyAnimFace();
            Dirty = true;
        }

        /// <summary>
        /// Skins a part's meshes: each vertex by its up to four weighted joints; one without weights
        /// stays where its bind pose has it.
        /// </summary>
        static void SkinPart(Part part)
        {
            var data = part.Data;
            for (int p = 0; p < data.Primitives.Count; p++)
            {
                var prim = data.Primitives[p];
                if (prim.Joints == null || part.Skin.Length == 0) continue;
                var pos = part.Positions[p];
                var nrm = part.Normals[p];
                for (int v = 0; v < pos.Length; v++)
                {
                    Matrix4x4 m = default;
                    float total = 0;
                    for (int w = 0; w < 4; w++)
                    {
                        float weight = prim.Weights[v * 4 + w];
                        if (weight <= 0) continue;
                        int j = prim.Joints[v * 4 + w];
                        if (j < 0 || j >= part.Skin.Length) continue;
                        Add(ref m, part.Skin[j], weight);
                        total += weight;
                    }
                    if (total <= 0) { pos[v] = part.Bind[p][v]; nrm[v] = prim.Normals[v]; continue; }
                    pos[v] = m.MultiplyPoint3x4(part.Bind[p][v]);
                    nrm[v] = m.MultiplyVector(prim.Normals[v]);
                }
                part.Meshes[p].vertices = pos;
                part.Meshes[p].normals = nrm;
            }
        }

        /// <summary>m += s * w, over the three rows a point's transform uses.</summary>
        static void Add(ref Matrix4x4 m, in Matrix4x4 s, float w)
        {
            m.m00 += s.m00 * w; m.m01 += s.m01 * w; m.m02 += s.m02 * w; m.m03 += s.m03 * w;
            m.m10 += s.m10 * w; m.m11 += s.m11 * w; m.m12 += s.m12 * w; m.m13 += s.m13 * w;
            m.m20 += s.m20 * w; m.m21 += s.m21 * w; m.m22 += s.m22 * w; m.m23 += s.m23 * w;
        }

        // ---- drawing ----

        /// <summary>YataiDON rotation_xyz (angles in degrees, negated as it does).</summary>
        static Matrix4x4 RotationXyz(float ax, float ay, float az)
        {
            float cx = Mathf.Cos(-ax), sx = Mathf.Sin(-ax);
            float cy = Mathf.Cos(-ay), sy = Mathf.Sin(-ay);
            float cz = Mathf.Cos(-az), sz = Mathf.Sin(-az);
            // raylib layout: m0 m4 m8 is the first row, m1 m5 m9 the second, m2 m6 m10 the third.
            var r = Matrix4x4.identity;
            r[0, 0] = cz * cy;                  r[0, 1] = sz * cy;                  r[0, 2] = -sy;
            r[1, 0] = cz * sy * sx - sz * cx;   r[1, 1] = sz * sy * sx + cz * cx;   r[1, 2] = cy * sx;
            r[2, 0] = cz * sy * cx + sz * sx;   r[2, 1] = sz * sy * cx - cz * sx;   r[2, 2] = cy * cx;
            return r;
        }

        /// <summary>The Don's transform onto a 2D area (y down) where it stands at (x, y), `size` units a metre.</summary>
        public Matrix4x4 ModelMatrix(float x, float y, float size)
        {
            float yAngle = Mirrored ? -RotationY : RotationY;
            var rot = RotationXyz(RotationX * Mathf.Deg2Rad, yAngle * Mathf.Deg2Rad, RotationZ * Mathf.Deg2Rad);
            return Matrix4x4.Translate(new Vector3(x, y, 400f)) * Matrix4x4.Scale(Vector3.one * size) * rot;
        }

        /// <summary>
        /// Draws into `target` the area width × height (units, y down from its top left) with the
        /// Don standing at (x, y): YataiDON's orthographic camera from z = -100 looking at +z, up -y.
        /// outlinePx is the black line's width in target pixels (YataiDON: 2.5 per 720 lines).
        /// A background is not drawn here but only written to the depth, black line included, so
        /// that what of the Don stands behind it is left out: the background's own picture is the
        /// layer RenderBackground draws, which DonView shows under this one.
        /// </summary>
        public void Render(CommandBuffer cmd, RenderTexture target, float width, float height, float x, float y, float size, float outlinePx)
        {
            Begin(cmd, target, width, height, outlinePx);
            Covered = default;
            if (parts.Count == 0) { Dirty = false; return; }
            var model = ModelMatrix(x, y, size);
            Covered = CoveredBy(parts, model, outlinePx * width / target.width);
            Draw(cmd, background, model, MaskPass);
            Draw(cmd, parts, model, 0);
            Dirty = false;
        }

        /// <summary>Draws the background alone into `target`, placed as Render places the Don.</summary>
        public void RenderBackground(CommandBuffer cmd, RenderTexture target, float width, float height, float x, float y, float size, float outlinePx)
        {
            Begin(cmd, target, width, height, outlinePx);
            BackgroundCovered = default;
            BackgroundDirty = false;
            if (background.Count == 0) return;
            var model = ModelMatrix(x, y, size);
            BackgroundCovered = CoveredBy(background, model, outlinePx * width / target.width);
            Draw(cmd, background, model, 0);
        }

        /// <summary>DonModel.shader: the passes after the two drawn ones write the same shapes to the depth only.</summary>
        const int MaskPass = 2;

        /// <summary>
        /// Clears `target` and sets up what both renders draw with: YataiDON's camera over the area and
        /// the black line's width.
        /// </summary>
        void Begin(CommandBuffer cmd, RenderTexture target, float width, float height, float outlinePx)
        {
            // The whole target is cleared and drawn again, and only its picture is read afterwards:
            // nothing of the last one is loaded, the samples are resolved without being kept, and
            // the depth is thrown away. Loading and storing the multisampled colour and depth of a
            // target this size on every redraw is memory traffic a phone's GPU feels.
            var color = target.antiAliasing > 1 ? RenderBufferStoreAction.Resolve : RenderBufferStoreAction.Store;
            cmd.SetRenderTarget(target, RenderBufferLoadAction.DontCare, color, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cmd.ClearRenderTarget(true, true, Color.clear);
            float cx = width * 0.5f, cy = height * 0.5f;
            var view = Matrix4x4.identity;
            view[0, 0] = 1; view[0, 3] = -cx;
            view[1, 1] = -1; view[1, 3] = cy;
            view[2, 2] = -1; view[2, 3] = -100f;
            var projection = Matrix4x4.Ortho(-cx, cx, -cy, cy, 0.01f, 1000f);
            cmd.SetViewProjectionMatrices(view, projection);
            cmd.SetGlobalVector(OutlineId, new Vector4(outlinePx, 0.3f, 0, 0));
            cmd.SetGlobalVector(ScreenSizeId, new Vector4(target.width, target.height, 0, 0));
        }

        /// <summary>The model, then its black line, with the shader's passes from firstPass on.</summary>
        static void Draw(CommandBuffer cmd, List<Part> drawn, Matrix4x4 model, int firstPass)
        {
            foreach (var part in drawn)
            {
                var data = part.Data;
                // 1. opaque and alpha-tested meshes 2. the face plane 3. alpha-blended sheets (front
                // hair, plates, glints) last, so their clear texels do not hide the face behind them.
                for (int stage = 0; stage < 3; stage++)
                for (int p = 0; p < part.Meshes.Length; p++)
                {
                    int mat = data.Primitives[p].Material;
                    if (mat < 0 || mat >= part.Materials.Length) continue;
                    var info = data.Materials[mat];
                    int at = info.Face ? 1 : info.Blend ? 2 : 0;
                    if (at == stage) cmd.DrawMesh(part.Meshes[p], model, part.Materials[mat], 0, firstPass);
                }
            }
            // The black line: back faces pushed out along their normals, under the model.
            foreach (var part in drawn)
                for (int p = 0; p < part.Meshes.Length; p++)
                {
                    int mat = part.Data.Primitives[p].Material;
                    if (mat < 0 || mat >= part.Materials.Length || part.Data.Materials[mat].Face) continue;
                    cmd.DrawMesh(part.Meshes[p], model, part.Materials[mat], 0, firstPass + 1);
                }
        }

        /// <summary>
        /// The area the meshes fall on as posed now: the model matrix puts a vertex at its place in
        /// the area (the camera only looks down z), so it is the bounds of every posed vertex (the
        /// meshes' own bounds are a fixed box that keeps them from being culled), widened by the
        /// black line pushed out of them. A few thousand vertices, once a redraw.
        /// </summary>
        static Rect CoveredBy(List<Part> drawn, Matrix4x4 model, float outline)
        {
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (var part in drawn)
                foreach (var positions in part.Positions)
                    foreach (var position in positions)
                    {
                        var at = model.MultiplyPoint3x4(position);
                        if (at.x < left) left = at.x;
                        if (at.x > right) right = at.x;
                        if (at.y < top) top = at.y;
                        if (at.y > bottom) bottom = at.y;
                    }
            return left > right ? default : Rect.MinMaxRect(left - outline, top - outline, right + outline, bottom + outline);
        }

        static readonly int OutlineId = Shader.PropertyToID("_DonOutline");
        static readonly int ScreenSizeId = Shader.PropertyToID("_DonScreenSize");
    }
}
