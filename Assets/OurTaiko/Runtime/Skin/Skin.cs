using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OurTaiko
{
    /// <summary>
    /// Puts the pictures of the skin pack in use (SkinLibrary.Active) in the place of the game's own.
    /// The game's scenes, prefabs and clips name its own sprites; Resolve answers one of them with the
    /// pack's picture of the same key, cut the same way (rectangle, pivot, border, pixels per unit),
    /// or with itself when the pack has none. The keys come from the tables the Editor writes
    /// (SkinTable); a sprite no table names is not the game's art and is left alone.
    /// </summary>
    /// <remarks>
    /// A pack's picture is decoded when the first owner that draws it arrives and destroyed when the
    /// last has gone and the next scene is in: a SkinBinder holds its table's pictures while its
    /// scene or object lives (Begin and End), and whatever is resolved with no binder at work is
    /// kept until the game ends. A picture that cannot be used (unreadable, or of another size) is
    /// said in the log once and the game's own is drawn.
    /// </remarks>
    public static class Skin
    {
        sealed class Entry
        {
            public SkinTable.Picture Picture;
            /// <summary>The pack's picture; null until it is asked for, and when the pack has none that can be used.</summary>
            public Texture2D Texture;
            /// <summary>The pack's picture as its bundle has it, when it comes from there: its sprites are the bundle's, not made here.</summary>
            public SkinPicture Packed;
            /// <summary>The decoded file Texture is of, by its name in `decoded`; null for none, and for a bundle's.</summary>
            public string File;
            public bool Tried;
            /// <summary>The pack's sprite for each of the game's.</summary>
            public readonly Dictionary<Sprite, Sprite> Sprites = new Dictionary<Sprite, Sprite>();
            /// <summary>The game's sprites the pack's picture has no room for, each said in the log once.</summary>
            public readonly HashSet<Sprite> Refused = new HashSet<Sprite>();
            /// <summary>How many scopes draw it.</summary>
            public int Holds;
            /// <summary>Drawn by something no scope answers for: kept until Forget.</summary>
            public bool Pinned;
            public bool Deferred;
        }

        /// <summary>
        /// One of the pack's files, decoded: shared by the keys the pack's manifest gives the same
        /// file, and destroyed when the last of them lets go.
        /// </summary>
        sealed class Decoded
        {
            /// <summary>Null for a file that cannot be used, so it is read and said in the log once.</summary>
            public Texture2D Texture;
            public int Uses;
        }

        /// <summary>What one binder draws, held from Begin to End.</summary>
        public sealed class Scope
        {
            internal readonly HashSet<object> Held = new HashSet<object>();
        }

        static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        static readonly Dictionary<Sprite, Entry> bySprite = new Dictionary<Sprite, Entry>();
        static readonly Dictionary<Texture, Entry> byTexture = new Dictionary<Texture, Entry>();
        /// <summary>Released by every scope; destroyed by Collect unless held again by then.</summary>
        static readonly HashSet<Entry> idle = new HashSet<Entry>();
        static readonly Dictionary<UnityEngine.Object, SkinTable> resourceTables = new Dictionary<UnityEngine.Object, SkinTable>();
        static readonly Dictionary<ScriptableObject, ScriptableObject> bound = new Dictionary<ScriptableObject, ScriptableObject>();
        /// <summary>The pack's decoded files, by the file and how the game draws it (Decoding).</summary>
        static readonly Dictionary<string, Decoded> decoded = new Dictionary<string, Decoded>();
        static Scope current;
        static bool pinning, watching;
        /// <summary>The pack's bundle of pictures, opened when the first picture is asked for.</summary>
        static AssetBundle bundle;
        static bool bundleTried;

#if UNITY_EDITOR
        /// <summary>
        /// The table of what the objects draw, made on the spot: the Editor writes tables into
        /// scenes and beside the assets under Resources only for a player. Set by
        /// Editor.SkinTableBuild.
        /// </summary>
        public static Func<UnityEngine.Object[], SkinTable> EditorTable;
#endif

        /// <summary>Whether a pack is in use. Without one nothing here touches the game's art.</summary>
        public static bool Active => SkinLibrary.Active != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Forget();
            watching = false;
        }

        /// <summary>Destroys every picture made from the pack and forgets the tables.</summary>
        public static void Forget()
        {
            foreach (var entry in entries.Values) Unload(entry);
            decoded.Clear();
            entries.Clear();
            bySprite.Clear();
            byTexture.Clear();
            idle.Clear();
            resourceTables.Clear();
            foreach (var clone in bound.Values) Destroy(clone);
            bound.Clear();
            if (bundle != null) bundle.Unload(true);
            bundle = null;
            bundleTried = false;
            current = null;
            pinning = false;
        }

        static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }

        /// <summary>Makes the table's pictures known by their keys. A picture two tables name is one picture.</summary>
        public static void Register(SkinTable table)
        {
            if (table == null || table.IsEmpty) return;
            foreach (var picture in table.pictures)
            {
                if (string.IsNullOrEmpty(picture.key)) continue;
                if (!entries.TryGetValue(picture.key, out var entry)) entries[picture.key] = entry = new Entry { Picture = picture };
                if (picture.texture != null)
                {
                    entry.Picture.texture = picture.texture;
                    byTexture[picture.texture] = entry;
                }
                if (picture.sprites == null) continue;
                foreach (var sprite in picture.sprites)
                    if (sprite != null) bySprite[sprite] = entry;
            }
        }

        /// <summary>
        /// Starts a binder's hold: its table's pictures are known, and those the pack has are decoded
        /// now, while the scene is still behind its cover.
        /// </summary>
        /// <summary>How many of the pictures the scope holds the pack has, for the log.</summary>
        public static int FromPack(Scope scope)
        {
            int count = 0;
            if (scope != null)
                foreach (object held in scope.Held)
                    if (held is Entry entry && (entry.Texture != null || entry.Packed != null)) count++;
            return count;
        }

        public static Scope Begin(SkinTable table)
        {
            Watch();
            var scope = new Scope();
            Extend(scope, table, false);
            return scope;
        }

        internal static void Extend(Scope scope, SkinTable table, bool deferred)
        {
            if (table == null || table.IsEmpty) return;
            Register(table);
            foreach (var picture in table.pictures)
                if (!string.IsNullOrEmpty(picture.key) && entries.TryGetValue(picture.key, out var entry))
                {
                    entry.Deferred = deferred;
                    Hold(scope, entry);
                    Ensure(entry);
                }
        }

        /// <summary>Ends a binder's hold. What nothing else holds is destroyed once the next scene is in (Collect).</summary>
        public static void End(Scope scope)
        {
            if (scope == null) return;
            foreach (Entry entry in scope.Held)
            {
                if (--entry.Holds > 0 || entry.Pinned) continue;
                if (entry.Deferred)
                {
                    // These tables are loaded again on demand. Keeping their originals in the
                    // static lookup maps would retain every visited strip across scene changes.
                    entries.Remove(entry.Picture.key);
                    if (entry.Picture.texture != null) byTexture.Remove(entry.Picture.texture);
                    foreach (var sprite in entry.Picture.sprites) bySprite.Remove(sprite);
                    Unload(entry);
                }
                else idle.Add(entry);
            }
            scope.Held.Clear();
        }

        /// <summary>Destroys the pack's pictures that no scope holds any more.</summary>
        public static void Collect()
        {
            foreach (var entry in idle)
                if (entry.Holds <= 0 && !entry.Pinned) Unload(entry);
            idle.Clear();
        }

        /// <summary>
        /// Collects after every scene load: by then the scene left has let go and the one entered
        /// holds what the two share, so a shared picture is not decoded twice.
        /// </summary>
        static void Watch()
        {
            if (watching || !Application.isPlaying) return;
            watching = true;
            SceneManager.sceneLoaded += (_, _) => Collect();
        }

        static void Hold(Scope scope, Entry entry)
        {
            if (scope.Held.Add(entry)) entry.Holds++;
        }

        /// <summary>
        /// Lets go of the pack's picture. One decoded from a file is destroyed with the sprites made
        /// from it; a bundle's is the bundle's, and Unity unloads it once nothing draws it.
        /// </summary>
        static void Unload(Entry entry)
        {
            if (entry.Packed == null)
                foreach (var sprite in entry.Sprites.Values) Destroy(sprite);
            if (entry.File != null && decoded.TryGetValue(entry.File, out var file) && --file.Uses <= 0)
            {
                Destroy(file.Texture);
                decoded.Remove(entry.File);
            }
            entry.Sprites.Clear();
            entry.Refused.Clear();
            entry.Texture = null;
            entry.Packed = null;
            entry.File = null;
            entry.Tried = false;
        }

        /// <summary>Counts the use: to the binder at work, else for good.</summary>
        static void Touch(Entry entry)
        {
            if (pinning) entry.Pinned = true;
            else if (current != null) Hold(current, entry);
            else if (entry.Holds <= 0) entry.Pinned = true;
        }

        /// <summary>The pack's sprite for one of the game's; the sprite itself when there is none.</summary>
        public static Sprite Resolve(Sprite sprite)
        {
            if (sprite == null || !Active || !bySprite.TryGetValue(sprite, out var entry)) return sprite;
            Ensure(entry);
            if (entry.Packed != null) return FromBundle(entry, sprite);
            if (entry.Texture == null) return sprite;
            Touch(entry);
            if (entry.Sprites.TryGetValue(sprite, out var made) && made != null) return made;
            var rect = sprite.rect;
            if (rect.xMin < 0 || rect.yMin < 0 || rect.xMax > entry.Texture.width || rect.yMax > entry.Texture.height || rect.width <= 0 || rect.height <= 0)
            {
                if (entry.Refused.Add(sprite))
                    Log.Warn("Skin", $"{entry.Picture.key}: the sprite {sprite.name} does not lie in the picture; the game's own is drawn.");
                return sprite;
            }
            // FullRect: a Tight mesh traces the picture's pixels, seconds for a large sheet.
            made = Sprite.Create(entry.Texture, rect, new Vector2(sprite.pivot.x / rect.width, sprite.pivot.y / rect.height),
                sprite.pixelsPerUnit, 0, SpriteMeshType.FullRect, sprite.border);
            made.name = sprite.name;
            return entry.Sprites[sprite] = made;
        }

        /// <summary>
        /// The bundle's sprite of the same name, when it is of the same size: the screens are laid
        /// out for the game's sizes. A picture of one sprite is found by its size alone: the
        /// manifest may give the key another file, whose sprite has that file's name. Otherwise the
        /// game's own, said in the log once.
        /// </summary>
        static Sprite FromBundle(Entry entry, Sprite sprite)
        {
            if (entry.Sprites.TryGetValue(sprite, out var found) && found != null)
            {
                Touch(entry);
                return found;
            }
            if (entry.Refused.Contains(sprite)) return sprite;
            bool alone = entry.Packed.sprites.Length == 1 && entry.Picture.sprites != null && entry.Picture.sprites.Length == 1;
            foreach (var candidate in entry.Packed.sprites)
                if (candidate != null && (alone || candidate.name == sprite.name) && candidate.rect.size == sprite.rect.size)
                {
                    Touch(entry);
                    return entry.Sprites[sprite] = candidate;
                }
            entry.Refused.Add(sprite);
            Log.Warn("Skin", $"{entry.Picture.key}: the pack's bundle has no sprite {sprite.name} of {sprite.rect.width}x{sprite.rect.height}; the game's own is drawn.");
            return sprite;
        }

        /// <summary>The pack's picture for one of the game's textures; the texture itself when there is none.</summary>
        public static Texture Resolve(Texture texture)
        {
            if (texture == null || !Active || !byTexture.TryGetValue(texture, out var entry)) return texture;
            Ensure(entry);
            if (entry.Texture == null) return texture;
            Touch(entry);
            return entry.Texture;
        }

        /// <summary>Decodes the pack's picture for the entry, once.</summary>
        static void Ensure(Entry entry)
        {
            if (entry.Tried) return;
            entry.Tried = true;
            var pack = SkinLibrary.Active;
            if (pack == null) return;
            string path = pack.Picture(entry.Picture.key);
            if (path != null)
            {
                entry.File = Decoding(entry.Picture, path);
                if (!decoded.TryGetValue(entry.File, out var file)) decoded[entry.File] = file = new Decoded { Texture = Read(entry.Picture, path) };
                file.Uses++;
                entry.Texture = file.Texture;
                return;
            }
            string source = pack.PictureSource(entry.Picture.key);
            var packed = Bundle();
            if (packed == null || !packed.Contains(source)) return;
            entry.Packed = packed.LoadAsset<SkinPicture>(source);
            if (entry.Packed != null) entry.Texture = entry.Packed.texture;
        }

        /// <summary>
        /// The name of a file as one picture decodes it: two keys share a decoded file only when the
        /// game draws both at the same size and with the same sampling.
        /// </summary>
        static string Decoding(SkinTable.Picture picture, string path) =>
            $"{path}|{picture.width}x{picture.height}|{picture.sourceWidth}x{picture.sourceHeight}|{picture.filter}|{picture.wrap}|{picture.mipmaps}";

        /// <summary>
        /// The pack's bundle of pictures for this platform; null without one, or, said in the log,
        /// when it cannot be opened (one built by another version of Unity, or damaged).
        /// </summary>
        static AssetBundle Bundle()
        {
            if (bundleTried) return bundle;
            bundleTried = true;
            string path = SkinLibrary.Active?.Bundle();
            if (path == null) return null;
            bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null) Log.Warn("Skin", $"{path} is not used: the game cannot open it.");
            return bundle;
        }

        /// <summary>
        /// The pack's file as a texture of the size the game draws the picture at; null, said in the
        /// log, for a file that cannot be read or is of another size. A file of the size of the
        /// game's own file is scaled as the game's import scales that one.
        /// </summary>
        static Texture2D Read(SkinTable.Picture picture, string path)
        {
            byte[] bytes;
            try { bytes = File.ReadAllBytes(path); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log.Warn("Skin", $"{path} is not used: {error.Message}");
                return null;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, picture.mipmaps);
            if (!texture.LoadImage(bytes, true))
            {
                Destroy(texture);
                Log.Warn("Skin", $"{path} is not used: it is not a picture the game can read.");
                return null;
            }
            if (texture.width != picture.width || texture.height != picture.height)
            {
                if (texture.width != picture.sourceWidth || texture.height != picture.sourceHeight)
                {
                    Log.Warn("Skin", $"{path} is not used: it is {texture.width}x{texture.height}, and the picture it replaces is {picture.sourceWidth}x{picture.sourceHeight}.");
                    Destroy(texture);
                    return null;
                }
                var scaled = Scaled(texture, picture.width, picture.height, picture.mipmaps);
                Destroy(texture);
                texture = scaled;
            }
            texture.name = SkinLibrary.Active.PictureSource(picture.key);
            texture.filterMode = picture.filter;
            texture.wrapMode = picture.wrap;
            return texture;
        }

        /// <summary>The texture drawn into one of another size, no longer readable.</summary>
        static Texture2D Scaled(Texture2D source, int width, int height, bool mipmaps)
        {
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            try
            {
                source.filterMode = FilterMode.Bilinear;
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                var scaled = new Texture2D(width, height, TextureFormat.RGBA32, mipmaps);
                scaled.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                scaled.Apply(mipmaps, true);
                return scaled;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>Puts the pack's pictures in everything under `root`, counted to `scope`.</summary>
        public static void Bind(Scope scope, GameObject root)
        {
            if (root == null || !Active) return;
            var before = current;
            current = scope;
            try { SkinReferences.Bind(root); }
            finally { current = before; }
        }

        /// <summary>
        /// Resources.Load for a prefab or art set that draws the game's art: with a pack in use its
        /// table is read too, so Instantiate and Bound know its pictures.
        /// </summary>
        public static T Load<T>(string resourcePath) where T : UnityEngine.Object
        {
            var asset = Resources.Load<T>(resourcePath);
            if (asset == null || !Active || resourceTables.ContainsKey(asset)) return asset;
            SkinTable table = null;
#if UNITY_EDITOR
            table = EditorTable?.Invoke(new UnityEngine.Object[] { asset is Component component ? component.gameObject : asset });
#else
            var file = Resources.Load<SkinTableAsset>(SkinTableAsset.Folder + resourcePath);
            if (file != null) table = file.table;
#endif
            resourceTables[asset] = table;
            Register(table);
            return asset;
        }

        /// <summary>
        /// An art set with the pack's pictures in the place of the game's: a copy, made once, since
        /// the asset itself is the game's and stays as it is. The asset itself without a pack.
        /// </summary>
        public static T Bound<T>(T asset) where T : ScriptableObject
        {
            if (asset == null || !Active || !SkinReferences.Draws(asset.GetType())) return asset;
            if (bound.TryGetValue(asset, out var made) && made != null) return (T)made;
            var copy = UnityEngine.Object.Instantiate(asset);
            copy.name = asset.name;
            bound[asset] = copy;
            // The copy outlives the scenes that show it.
            bool before = pinning;
            pinning = true;
            try { SkinReferences.BindFields(copy); }
            finally { pinning = before; }
            return copy;
        }

        /// <summary>
        /// Object.Instantiate for a prefab that draws the game's art. With a pack in use the copy
        /// gets the pack's pictures before any of its components wakes: it is made asleep under an
        /// inactive holder with a SkinBinder, which wakes first when the copy moves to its parent.
        /// </summary>
        public static T Instantiate<T>(T prefab, Transform parent = null) where T : Component
        {
            if (!Active) return parent != null ? UnityEngine.Object.Instantiate(prefab, parent, false) : UnityEngine.Object.Instantiate(prefab);
            var holder = new GameObject("Skin Holder");
            holder.SetActive(false);
            try
            {
                var copy = UnityEngine.Object.Instantiate(prefab, holder.transform, false);
                var binder = copy.gameObject.AddComponent<SkinBinder>();
                if (resourceTables.TryGetValue(prefab, out var table)) binder.table = table;
                copy.transform.SetParent(parent, false);
                return copy;
            }
            finally { Destroy(holder); }
        }
    }
}
