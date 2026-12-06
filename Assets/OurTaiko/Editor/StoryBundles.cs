using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OurTaiko.Battle;
using OurTaiko.Story;
using UnityEditor;
using UnityEngine;

namespace OurTaiko.Editor
{
    // Stories are made as folders of their series, <series>/Stories/<id>: story.json (what happens,
    // see Runtime/Story/StoryScript.cs) and the PNGs it names. A series' Stories folder says whose
    // it is in series.json ({"series": "<id>"}), so a series brings its stories wherever it lives
    // (in Assets or as a package) and nothing here names one. Nothing else in the project refers
    // to a story folder, so a story is not part of the player: each folder is built into one
    // AssetBundle per platform, and the site (OurTaikoNet, internal/story/packs) hands those out.
    //
    //   Unity -batchmode -quit -projectPath . -buildTarget <target>
    //     -executeMethod OurTaiko.Editor.StoryBundles.BuildFromCommandLine [-storyPacks <dir>]
    //
    // writes Build/StoryBundles/<series>/<platform>/story_<id>, and copies each to
    // <packs>/<series>/<id>/<platform>.bundle beside <packs>/<series>/catalog.json, where packs is
    // Build/StoryPacks (which LocalStoryPacks reads in the Editor) or <dir>. One series' folder
    // there is the layout the site ships.
    public static class StoryBundles
    {
        public const string FolderName = "Stories", Manifest = "series.json", Output = "Build/StoryBundles", LocalPacks = "Build/StoryPacks";

        // One series' Stories folder.
        public sealed class Source
        {
            public readonly string Series, Root;
            internal Source(string series, string root) { Series = series; Root = root; }

            public string Folder(string id) => Root + "/" + id;

            public IEnumerable<string> StoryIds()
                => AssetDatabase.GetSubFolders(Root).Select(Path.GetFileName).OrderBy(id => id, StringComparer.Ordinal);

            // What is wrong with a story's folder; empty when it can be built.
            public List<string> Problems(string id)
            {
                var problems = new List<string>();
                string folder = Path.GetFullPath(Folder(id));
                var files = Directory.GetFiles(folder).Select(Path.GetFileName).Where(f => !f.EndsWith(".meta") && !f.StartsWith(".")).ToList();
                // A story is data and pictures: nothing in a bundle can run.
                foreach (string file in files.Where(f => f != "story.json" && !f.EndsWith(".png") && !f.EndsWith(".bytes")))
                    problems.Add(file + ": a story folder holds story.json, PNGs and encoded audio (.bytes) only");
                if (Directory.GetDirectories(folder).Length > 0) problems.Add("a story folder has no subfolders");
                if (!files.Contains("story.json")) { problems.Add("story.json is missing"); return problems; }
                StoryScript script;
                try { script = StoryScript.Parse(File.ReadAllText(Path.Combine(folder, "story.json"))); }
                catch (FormatException error) { problems.Add(error.Message); return problems; }
                if (script.Id != id) problems.Add("story.json says id \"" + script.Id + "\" in folder " + id);
                foreach (string picture in script.Pictures().Where(p => !files.Contains(p + ".png")))
                    problems.Add("picture \"" + picture + "\" has no " + picture + ".png");
                if (script.Presentation != null)
                    foreach (string sound in script.Presentation.Sounds.Where(name => !files.Contains(name + ".bytes")))
                        problems.Add("sound \"" + sound + "\" has no " + sound + ".bytes");
                return problems;
            }
        }

        // Every series' Stories folder in the project, by series id.
        public static IReadOnlyList<Source> Sources()
        {
            var sources = new List<Source>();
            foreach (string path in AssetDatabase.GetAllAssetPaths().Where(IsManifest).OrderBy(p => p, StringComparer.Ordinal))
            {
                string series;
                try { series = (string)JObject.Parse(File.ReadAllText(Path.GetFullPath(path)))["series"] ?? ""; }
                catch (Exception error) { throw new InvalidOperationException(path + " cannot be read: " + error.Message, error); }
                if (!BattleSeriesCatalog.ValidId(series))
                    throw new InvalidOperationException(path + " names series \"" + series + "\", not 1 to 32 of a-z, 0-9 and _");
                var other = sources.Find(s => s.Series == series);
                if (other != null) throw new InvalidOperationException($"Series {series} has two Stories folders: {other.Root} and {Path.GetDirectoryName(path)}");
                sources.Add(new Source(series, path.Substring(0, path.Length - Manifest.Length - 1)));
            }
            sources.Sort((a, b) => StringComparer.Ordinal.Compare(a.Series, b.Series));
            return sources;
        }

        public static Source SourceOf(string series) => Sources().FirstOrDefault(source => source.Series == series);

        static bool IsManifest(string path) => path.EndsWith("/" + FolderName + "/" + Manifest, StringComparison.Ordinal);

        // Whether the asset sits in a story folder: <a series' Stories folder>/<id>/<file>.
        public static bool InStoryFolder(string assetPath)
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(assetPath) ?? "")?.Replace('\\', '/') ?? "";
            return Path.GetFileName(root) == FolderName && File.Exists(Path.GetFullPath(root + "/" + Manifest));
        }

        // The platform as the site and StoryService.Platform name it.
        public static string PlatformOf(BuildTarget target) => target switch
        {
            BuildTarget.StandaloneOSX => "osx",
            BuildTarget.StandaloneWindows or BuildTarget.StandaloneWindows64 => "windows",
            BuildTarget.Android => "android",
            BuildTarget.iOS => "ios",
            _ => throw new ArgumentException("No story bundles are built for " + target),
        };

        // Builds every series' stories for `target`. Returns each story's bundle file by series and
        // story id.
        public static Dictionary<Source, Dictionary<string, string>> Build(BuildTarget target, string output = Output)
        {
            var sources = Sources();
            var wrong = sources.SelectMany(source => source.StoryIds()
                .SelectMany(id => source.Problems(id).Select(p => source.Series + "/" + id + ": " + p))).ToList();
            if (wrong.Count > 0) throw new InvalidOperationException("Stories cannot be built:\n" + string.Join("\n", wrong));
            var all = new Dictionary<Source, Dictionary<string, string>>();
            foreach (var source in sources)
            {
                var ids = source.StoryIds().ToList();
                // Each series apart: two series may each have a story of the same id.
                string folder = output + "/" + source.Series + "/" + PlatformOf(target);
                Directory.CreateDirectory(folder);
                var builds = ids.Select(id => new AssetBundleBuild
                {
                    assetBundleName = StoryService.BundleName(id),
                    assetNames = AssetDatabase.FindAssets("", new[] { source.Folder(id) }).Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray(),
                }).ToArray();
                var manifest = BuildPipeline.BuildAssetBundles(folder, builds,
                    BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, target);
                if (manifest == null) throw new InvalidOperationException("Building " + source.Series + "'s story bundles failed; see the log");
                var built = ids.ToDictionary(id => id, id => folder + "/" + StoryService.BundleName(id));
                foreach (var pair in built) Debug.Log($"[Stories] {source.Series}/{pair.Key}: {pair.Value} ({new FileInfo(pair.Value).Length} bytes)");
                all[source] = built;
            }
            return all;
        }

        // Copies built bundles to the layout the site ships, a folder per series:
        // <packs>/<series>/catalog.json and <packs>/<series>/<id>/<platform>.bundle.
        public static void Publish(BuildTarget target, Dictionary<Source, Dictionary<string, string>> built, string packs)
        {
            foreach (var (source, stories) in built)
            {
                string folder = packs + "/" + source.Series;
                Directory.CreateDirectory(folder);
                var entries = new JArray();
                foreach (var pair in stories)
                {
                    var script = JObject.Parse(File.ReadAllText(Path.GetFullPath(source.Folder(pair.Key) + "/story.json")));
                    entries.Add(new JObject { ["id"] = pair.Key, ["title"] = script["title"]?.DeepClone() });
                    Directory.CreateDirectory(folder + "/" + pair.Key);
                    File.Copy(pair.Value, folder + "/" + pair.Key + "/" + PlatformOf(target) + ".bundle", true);
                }
                File.WriteAllText(Path.Combine(folder, "catalog.json"), new JObject { ["stories"] = entries }.ToString());
            }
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
            if (!StoryBundles.InStoryFolder(assetPath)) return;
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
