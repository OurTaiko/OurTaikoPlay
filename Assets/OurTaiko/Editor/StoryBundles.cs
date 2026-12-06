using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OurTaiko.Story;
using UnityEditor;
using UnityEngine;

namespace OurTaiko.Editor
{
    // Stories are made as folders, Assets/OurTaiko/Series/EnsoBattle/Stories/<id>: story.json (what happens, see
    // Runtime/Story/StoryScript.cs) and the PNGs it names. Nothing else in the project refers to
    // a story folder, so a story is not part of the player: each folder is built into one
    // AssetBundle per platform, and the site (OurTaikoNet, internal/story/packs) hands those out.
    //
    //   Unity -batchmode -quit -projectPath . -buildTarget <target>
    //     -executeMethod OurTaiko.Editor.StoryBundles.BuildFromCommandLine [-storyPacks <dir>]
    //
    // writes Build/StoryBundles/<platform>/story_<id>, and with -storyPacks also copies each to
    // <dir>/<id>/<platform>.bundle, the layout the site ships.
    public static class StoryBundles
    {
        public const string Root = "Assets/OurTaiko/Series/EnsoBattle/Stories", Output = "Build/StoryBundles", LocalPacks = "Build/StoryPacks";

        // The platform as the site and StoryService.Platform name it.
        public static string PlatformOf(BuildTarget target) => target switch
        {
            BuildTarget.StandaloneOSX => "osx",
            BuildTarget.StandaloneWindows or BuildTarget.StandaloneWindows64 => "windows",
            BuildTarget.Android => "android",
            BuildTarget.iOS => "ios",
            _ => throw new ArgumentException("No story bundles are built for " + target),
        };

        public static IEnumerable<string> StoryIds()
            => AssetDatabase.GetSubFolders(Root).Select(Path.GetFileName).OrderBy(id => id, StringComparer.Ordinal);

        // What is wrong with a story's folder; empty when it can be built.
        public static List<string> Problems(string id)
        {
            var problems = new List<string>();
            string folder = Root + "/" + id;
            var files = Directory.GetFiles(folder).Select(Path.GetFileName).Where(f => !f.EndsWith(".meta") && !f.StartsWith(".")).ToList();
            // A story is data and pictures: nothing in a bundle can run.
            foreach (string file in files.Where(f => f != "story.json" && !f.EndsWith(".png") && !f.EndsWith(".bytes")))
                problems.Add(file + ": a story folder holds story.json, PNGs and encoded audio (.bytes) only");
            if (Directory.GetDirectories(folder).Length > 0) problems.Add("a story folder has no subfolders");
            if (!files.Contains("story.json")) { problems.Add("story.json is missing"); return problems; }
            StoryScript script;
            try { script = StoryScript.Parse(File.ReadAllText(folder + "/story.json")); }
            catch (FormatException error) { problems.Add(error.Message); return problems; }
            if (script.Id != id) problems.Add("story.json says id \"" + script.Id + "\" in folder " + id);
            foreach (string picture in script.Pictures().Where(p => !files.Contains(p + ".png")))
                problems.Add("picture \"" + picture + "\" has no " + picture + ".png");
            if (script.Presentation != null)
                foreach (string sound in script.Presentation.Sounds.Where(name => !files.Contains(name + ".bytes")))
                    problems.Add("sound \"" + sound + "\" has no " + sound + ".bytes");
            return problems;
        }

        // Builds every story for `target`. Returns each story's bundle file by id.
        public static Dictionary<string, string> Build(BuildTarget target, string output = Output)
        {
            var ids = StoryIds().ToList();
            var wrong = ids.SelectMany(id => Problems(id).Select(p => id + ": " + p)).ToList();
            if (wrong.Count > 0) throw new InvalidOperationException("Stories cannot be built:\n" + string.Join("\n", wrong));
            string folder = output + "/" + PlatformOf(target);
            Directory.CreateDirectory(folder);
            var builds = ids.Select(id => new AssetBundleBuild
            {
                assetBundleName = StoryService.BundleName(id),
                assetNames = AssetDatabase.FindAssets("", new[] { Root + "/" + id }).Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray(),
            }).ToArray();
            var manifest = BuildPipeline.BuildAssetBundles(folder, builds,
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, target);
            if (manifest == null) throw new InvalidOperationException("Building story bundles failed; see the log");
            var built = ids.ToDictionary(id => id, id => folder + "/" + StoryService.BundleName(id));
            foreach (var pair in built) Debug.Log($"[Stories] {pair.Key}: {pair.Value} ({new FileInfo(pair.Value).Length} bytes)");
            return built;
        }

        // Copies built bundles to the layout the site ships: <packs>/<id>/<platform>.bundle.
        public static void Publish(BuildTarget target, Dictionary<string, string> built, string packs)
        {
            Directory.CreateDirectory(packs);
            var entries = new JArray();
            foreach (var pair in built)
            {
                var source = JObject.Parse(File.ReadAllText(Root + "/" + pair.Key + "/story.json"));
                entries.Add(new JObject { ["id"] = pair.Key, ["title"] = source["title"]?.DeepClone() });
                Directory.CreateDirectory(packs + "/" + pair.Key);
                File.Copy(pair.Value, packs + "/" + pair.Key + "/" + PlatformOf(target) + ".bundle", true);
            }
            File.WriteAllText(Path.Combine(packs, "catalog.json"), new JObject { ["stories"] = entries }.ToString());
        }

        [MenuItem("OurTaiko/Stories/Build Bundles (Active Platform)")]
        public static void BuildMenu()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            Publish(target, Build(target), LocalPacks);
        }

        public static void BuildFromCommandLine()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            var built = Build(target);
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-storyPacks");
            Publish(target, built, at >= 0 && at + 1 < args.Length ? args[at + 1] : LocalPacks);
        }
    }

    // Pictures in a story folder are sprites as the story players draw them: one sprite per file,
    // no mip maps, the file's own pixels. story.json's "borders" ({"bubble": 40}) names the
    // pictures that are nine-sliced and by how many pixels.
    public sealed class StoryPictureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(StoryBundles.Root + "/", StringComparison.Ordinal)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = 4096;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            float border = 0;
            string script = Path.GetDirectoryName(assetPath) + "/story.json";
            if (File.Exists(script))
                try { border = (float?)JObject.Parse(File.ReadAllText(script))["borders"]?[Path.GetFileNameWithoutExtension(assetPath)] ?? 0; }
                catch (Exception) { }
            importer.spriteBorder = new Vector4(border, border, border, border);
        }
    }
}
