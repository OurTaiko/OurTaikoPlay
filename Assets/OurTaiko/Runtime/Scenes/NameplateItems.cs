using System;
using System.Collections.Generic;
using System.IO;
using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The layers a nameplate can wear (NameplateSlots) and the plate's own pictures: the few the
    /// game carries itself (Resources/Nameplate/&lt;slot>/&lt;name>: the rank-up effect, which is the
    /// plate's own and no title's part), the items of the set in use (NameplateSet: the titles'
    /// parts and the plate's composition) and the player's own .otanim files in the Nameplate
    /// folder beside their songs, Nameplate/&lt;slot>/&lt;name>.otanim. Each is read when a plate first
    /// wears it, and a player's
    /// file again when it changes. An item draws on the whole plate canvas: its view must be
    /// 0, 0, Width, Height (NameplateLayout), y up, and it plays its "idle" clip (else its first)
    /// over and over. A file that cannot be read, or is drawn for another box, is said in the log
    /// and not worn: the plate is drawn as if the slot were empty.
    /// </summary>
    public static class NameplateItems
    {
        public const string FolderName = "Nameplate", Extension = ".otanim", ClipName = "idle";
        /// <summary>Where the items the game carries are, under Resources.</summary>
        public const string ResourceFolder = "Nameplate/";

        static string folder;
        /// <summary>Where the picture of a hash is kept (whether or not it is there yet).</summary>
        static Func<string, string> pictureOf;
        /// <summary>
        /// Whom to tell of a picture a plate wears that is not there: Online.NameplateDownloads, which
        /// fetches it.
        /// </summary>
        static Action<string> wanted;
        static NameplateSet set;
        static PlateComposition.Catalog catalog;
        /// <summary>The player's files read, by path, with the time each was written (null: it could not be used).</summary>
        static readonly Dictionary<string, (OtanimAsset asset, DateTime stamp)> loaded = new Dictionary<string, (OtanimAsset, DateTime)>();
        /// <summary>
        /// The set's files read, by path. Kept while the game runs, as Resources kept assets: plates
        /// draw them (the layers' mask is cut from one), and a downloaded file's path is its
        /// contents' hash, so a later set naming it names the same picture.
        /// </summary>
        static readonly Dictionary<string, (OtanimAsset asset, DateTime stamp)> fromSet = new Dictionary<string, (OtanimAsset, DateTime)>();
        /// <summary>
        /// Earlier reads of the player's files that changed: plates on screen may still draw them
        /// until they are shown again, so they are freed with the rest.
        /// </summary>
        static readonly List<OtanimAsset> replaced = new List<OtanimAsset>();

        /// <summary>
        /// The set the plates are drawn from and (Catalog) its catalog; null until one is used (a first
        /// launch that has not downloaded it yet): a plate is then its text alone.
        /// </summary>
        public static NameplateSet Set => set;
        public static PlateComposition.Catalog Catalog => catalog;
        /// <summary>Another set is used: plates on screen are drawn again from it.</summary>
        public static event Action SetChanged;

        /// <summary>
        /// Forgets the player's files, their folder and who listens.
        /// The set and what was read of it stay from one Editor Play session to the next (domain
        /// reload is off): they hold no scene objects, and a launch starts from the set last
        /// downloaded too.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Forget();
            folder = null;
            SetChanged = null;
            pictureOf = null;
            wanted = null;
        }

        public static string Folder => folder ??= Path.Combine(GamePaths.Root, FolderName);

        /// <summary>Another folder as the player's (tests, the Editor's preview).</summary>
        public static void UseFolder(string path)
        {
            Forget();
            folder = path;
        }

        /// <summary>
        /// Plates are drawn from `next` from now on (null: none). Throws InvalidDataException when its
        /// catalog cannot be read; the set in use then stays.
        /// </summary>
        public static void Use(NameplateSet next)
        {
            PlateComposition.Catalog read = null;
            if (next != null)
            {
                try { read = new PlateComposition.Catalog(next.Catalog); }
                catch (Exception error) when (error is Newtonsoft.Json.JsonException || error is ArgumentException || error is InvalidCastException || error is FormatException)
                {
                    throw new InvalidDataException("the nameplate catalog cannot be read: " + error.Message, error);
                }
            }
            set = next;
            catalog = read;
            SetChanged?.Invoke();
        }

        /// <summary>Says where pictures told by their hash are found. Null: no part is found by its hash.</summary>
        /// <param name="pathOf">Where the picture of a hash is, there or not.</param>
        /// <param name="missing">Told of one a plate wears that is not there.</param>
        public static void UsePictures(Func<string, string> pathOf, Action<string> missing)
        {
            pictureOf = pathOf;
            wanted = missing;
        }

        /// <summary>A picture a plate was waiting for has come: plates on screen are drawn again.</summary>
        public static void Redraw() => SetChanged?.Invoke();

        /// <summary>Frees what was read of the player's files; the next use reads them again.</summary>
        public static void Forget()
        {
            foreach (var entry in loaded.Values) Release(entry.asset);
            loaded.Clear();
            foreach (var asset in replaced) Release(asset);
            replaced.Clear();
        }

        public static string PathOf(NameplateSlot slot, string name) => Path.Combine(Folder, NameplateSlots.Folder(slot), name + Extension);

        /// <summary>The names of the slot's items, the set's and the player's own files alike, sorted by name.</summary>
        public static List<string> Names(NameplateSlot slot)
        {
            var names = new List<string>();
            string dir = Path.Combine(Folder, NameplateSlots.Folder(slot));
            if (catalog != null)
            {
                foreach (var id in catalog.Ids(slot))
                    if (NameplateSlots.TryParse(id, out _, out string name)) names.Add(name);
                if (slot == NameplateSlot.Icon && NameplateSlots.TryParse(PlateComposition.RankUpItem, out _, out string rankUp)) names.Add(rankUp);
            }
            try
            {
                foreach (string path in Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + Extension) : Array.Empty<string>())
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (NameplateSlots.IsName(name) && !names.Contains(name)) names.Add(name);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log.Warn("Nameplate", $"Could not list {dir}: {error.Message}.");
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>
        /// The item an id names, if it is in the slot it is worn in and can be drawn: the game's own,
        /// else the picture of `hash` when the title says which it is (a site's title), else the
        /// set's of that name, else the player's file of that name; else null. A picture told by its
        /// hash that is not here yet is asked for, and the plate is drawn again when it comes; until
        /// then the part is drawn as the set has it.
        /// </summary>
        public static OtanimAsset Load(NameplateSlot slot, string id, string hash = null)
        {
            if (!NameplateSlots.TryParse(id, out var named, out string name) || named != slot) return null;
            return Carried(slot, name) ?? ByHash(hash, name) ?? LoadPath(set?.PathOf(id), name, fromSet) ?? LoadPath(PathOf(slot, name), name, loaded);
        }

        /// <summary>The picture of a hash, read as an item; one that is not here yet is asked for, and null.</summary>
        static OtanimAsset ByHash(string hash, string name)
        {
            if (hash == null || pictureOf == null) return null;
            string path = pictureOf(hash);
            if (!File.Exists(path)) { wanted?.Invoke(hash); return null; }
            return LoadPath(path, name, fromSet);
        }

        /// <summary>An item the game carries, which needs no set and is Unity's to keep and free.</summary>
        static OtanimAsset Carried(NameplateSlot slot, string name) =>
            Resources.Load<OtanimAsset>(ResourceFolder + NameplateSlots.Folder(slot) + "/" + name);

        /// <summary>One of the plate's own pictures (composition/&lt;name>: plates, badges, blank, dan-*).</summary>
        public static OtanimAsset CompositionPart(string name) =>
            NameplateSlots.IsName(name) ? LoadPath(set?.PathOf("composition/" + name), name, fromSet) : null;

        /// <summary>
        /// The item in the file at a path, read once and again when the file was written since; null
        /// when there is no file or it cannot be used.
        /// </summary>
        /// <param name="name">Names what is read (a downloaded file's own name is its hash).</param>
        /// <param name="read">The files read so far it is kept among: loaded or fromSet.</param>
        static OtanimAsset LoadPath(string path, string name, Dictionary<string, (OtanimAsset asset, DateTime stamp)> read)
        {
            if (path == null) return null;
            DateTime stamp;
            try
            {
                if (!File.Exists(path)) return null;
                stamp = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
            if (read.TryGetValue(path, out var known))
            {
                if (known.stamp == stamp) return known.asset;
                // A set's file written again (the baked folder, baked anew) is left to whoever draws it.
                if (known.asset != null && read == loaded) replaced.Add(known.asset);
                read.Remove(path);
            }
            var asset = Read(path, name);
            read[path] = (asset, stamp);
            return asset;
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OtanimAsset, object> iconLefts =
            new System.Runtime.CompilerServices.ConditionalWeakTable<OtanimAsset, object>();
        const int IconLeftSamples = 32;

        /// <summary>
        /// Where an icon's picture really starts on the plate (canvas x) across the title text's rows:
        /// the leftmost column that is opaque at least half the time over its clip, so a glint
        /// sweeping across the band now and then does not count. Measured once per item from its picture; null when there is
        /// no picture to measure (an item the game carries keeps only its texture on the GPU).
        /// </summary>
        public static float? IconLeft(OtanimAsset icon)
        {
            if (icon == null) return null;
            if (iconLefts.TryGetValue(icon, out object known)) return (float?)known;
            float? left = MeasureLeft(icon.File);
            iconLefts.Add(icon, left);
            return left;
        }

        static float? MeasureLeft(Otanim file)
        {
            var clip = ClipOf(file);
            if (clip == null || file.Texture == null || clip.Frames.Length == 0) return null;
            var picture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
            try
            {
                if (!picture.LoadImage(file.Texture, false)) return null;
                var pixels = picture.GetPixels32();
                // The title's rows on the plate (canvas y down), in the file's view units (y up).
                float top = NameplateLayout.Height - (NameplateLayout.TitleY - NameplateLayout.TitleFontSize / 2);
                float bottom = NameplateLayout.Height - (NameplateLayout.TitleY + NameplateLayout.TitleFontSize / 2);
                int n = clip.Frames.Length, samples = Math.Min(n, IconLeftSamples);
                var covered = new int[(int)NameplateLayout.Width];
                var columns = new bool[covered.Length];
                for (int i = 0; i < samples; i++)
                {
                    Array.Clear(columns, 0, columns.Length);
                    file.MarkOpaqueColumns(clip, i * n / samples, pixels, picture.width, picture.height, bottom, top, columns);
                    for (int x = 0; x < columns.Length; x++) if (columns[x]) covered[x]++;
                }
                for (int x = 0; x < covered.Length; x++)
                    if (2 * covered[x] >= samples) return x;
                return NameplateLayout.Width;
            }
            finally { Destroy(picture); }
        }

        /// <summary>The clip a worn item plays.</summary>
        public static Otanim.Clip ClipOf(Otanim file) =>
            file == null || file.Clips.Length == 0 ? null : file.Find(ClipName) ?? file.Clips[0];

        /// <summary>The box every item draws in: the whole plate canvas.</summary>
        public static readonly Rect View = new Rect(0, 0, NameplateLayout.Width, NameplateLayout.Height);

        /// <summary>Whether the file is drawn for the plate canvas: its view is View, to 0.01.</summary>
        public static bool Fits(Otanim file)
        {
            const float slack = 0.01f;
            var v = file.View;
            return Mathf.Abs(v.xMin - View.xMin) < slack && Mathf.Abs(v.yMin - View.yMin) < slack
                && Mathf.Abs(v.width - View.width) < slack && Mathf.Abs(v.height - View.height) < slack;
        }

        /// <summary>
        /// Reads an item's file. One that cannot be read, is drawn for another box or has no clip is said
        /// in the log, and null.
        /// </summary>
        static OtanimAsset Read(string path, string name)
        {
            OtanimAsset asset = null;
            try
            {
                asset = OtanimAsset.FromBytes(File.ReadAllBytes(path), name);
                var file = asset.File;
                if (!Fits(file))
                    throw new InvalidDataException($"its view is {file.View.xMin} {file.View.yMin} {file.View.xMax} {file.View.yMax}, not the plate's 0 0 {View.width} {View.height}");
                if (file.Clips.Length == 0) throw new InvalidDataException("it has no clip");
                return asset;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is FormatException || error is InvalidDataException
                || error is ArgumentException || error is IndexOutOfRangeException || error is OverflowException)
            {
                Release(asset);
                Log.Warn("Nameplate", $"The nameplate layer {path} is not used: {error.Message}.");
                return null;
            }
        }

        static void Release(OtanimAsset asset)
        {
            if (asset == null) return;
            Destroy(asset.texture);
            Destroy(asset);
        }

        static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
