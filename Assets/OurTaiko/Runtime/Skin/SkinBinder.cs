using System;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Puts the skin pack's pictures in a scene, or in a prefab's copy, before any other component
    /// there wakes (it runs first), so that every screen is built from the pack's pictures as it
    /// would be from the game's. Every scene that draws the game's art has one, on an object of
    /// its own (OurTaiko/Skin/Add Binders To Scenes; a test says which scene lacks one), and
    /// Skin.Instantiate adds one to a prefab's copy. A scene's table is written into it as the
    /// scene is built for a player and worked out when it wakes in the Editor
    /// (Editor.SkinTableBuild). It holds its pictures until destroyed. Without a pack in use it
    /// does nothing.
    /// </summary>
    [DefaultExecutionOrder(-32500), DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class SkinBinder : MonoBehaviour
    {
        [Tooltip("Binds everything in its scene. Off for a prefab's copy, which binds itself.")]
        public bool wholeScene;
        [Tooltip("The game's pictures that the owner draws. A scene's is left empty in the scene file: a build fills it in.")]
        public SkinTable table;

        Skin.Scope scope;

        /// <summary>A binder has put the pack's pictures in its scene or object (tests).</summary>
        public static event Action<SkinBinder> Bound;

        void Awake()
        {
            if (!Skin.Active) return;
            var roots = wholeScene ? gameObject.scene.GetRootGameObjects() : new[] { gameObject };
#if UNITY_EDITOR
            if (wholeScene && (table == null || table.IsEmpty)) table = Skin.EditorTable?.Invoke(roots);
#endif
            scope = Skin.Begin(table);
            foreach (var root in roots) Skin.Bind(scope, root);
            // What a pack's maker looks for first: how much of this screen is the pack's.
            Log.Info("Skin", $"{(wholeScene ? gameObject.scene.name : name)}: {Skin.FromPack(scope)} of {table?.pictures?.Length ?? 0} pictures are the pack's");
            Bound?.Invoke(this);
        }

        // A player build replaces large optional sprites with individual Resources tables.
        // The scene binder owns any replacements for the same lifetime as the rest of its art.
        public const string DeferredFolder = "DeferredSkin/";
        internal Sprite LoadSprite(string key)
        {
            var asset = Resources.Load<SkinTableAsset>(DeferredFolder + key);
            if (asset == null) throw new InvalidOperationException("Missing skin resource: " + key);
            var sprite = asset.table.pictures[0].sprites[0];
            if (scope == null) return sprite;
            Skin.Extend(scope, asset.table, true);
            return Skin.Resolve(sprite);
        }

        void OnDestroy()
        {
            Skin.End(scope);
            scope = null;
        }
    }
}
