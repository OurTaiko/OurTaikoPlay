using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Gives the player its product name and application icons before every build.
    /// Also runs for Unity's regular Build Profiles button, not only the OurTaiko menus.
    /// </summary>
    [InitializeOnLoad]
    public sealed class PlayerBranding : IPreprocessBuildWithReport
    {
        public const string ProductName = "OurTaikoPlay";
        public const string IconPath = "Assets/OurTaiko/Branding/AppIcon.png";
        const string ForegroundPath = "Assets/OurTaiko/Branding/AndroidForeground.png";
        const string BackgroundPath = "Assets/OurTaiko/Branding/AndroidBackground.png";
        public int callbackOrder => -100;

        static PlayerBranding()
        {
#if UNITY_IOS
            // BuildPipeline validates Append before invoking preprocess callbacks.
            BuildPlayerWindow.RegisterBuildPlayerHandler(options =>
            {
                if (options.target != BuildTarget.iOS) { BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options); return; }
                using var export = IosProjectBranding.Export(options.locationPathName);
                if (export.Appending) options.options |= BuildOptions.AcceptExternalModificationsToPlayer;
                AudioBuildSettings.AddPlayerDefines(ref options);
                BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options);
            });
#endif
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            Configure();
#if UNITY_IOS
            if (report.summary.platform == BuildTarget.iOS)
                IosProjectBranding.PrepareForExport(report.summary.outputPath);
#endif
        }

/// <summary>
/// Sets the product name and every icon slot to the picture at IconPath; Android's adaptive
/// slots take the background and foreground EnsureAdaptiveImages writes from it.
/// </summary>
        [MenuItem("OurTaiko/Build/Configure Name and Icons")]
        public static void Configure()
        {
            PlayerSettings.productName = ProductName;
            PlayerSettings.iOS.applicationDisplayName = ProductName;
            ImportIcon(IconPath);
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (icon == null) throw new BuildFailedException("Missing application icon: " + IconPath);
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            PlayerSettings.SetIcons(NamedBuildTarget.Standalone,
                PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any).Select(_ => icon).ToArray(), IconKind.Any);

            SetPlatformIcons(NamedBuildTarget.iOS, _ => new[] { icon });

            // Same 20% inset and white background as OurTaikoPlayer's adaptive launcher icon.
            EnsureAdaptiveImages();
            var foreground = AssetDatabase.LoadAssetAtPath<Texture2D>(ForegroundPath);
            var background = AssetDatabase.LoadAssetAtPath<Texture2D>(BackgroundPath);
            SetPlatformIcons(NamedBuildTarget.Android, slot => slot.minLayerCount == 2 ? new[] { background, foreground } : new[] { icon });
            AssetDatabase.SaveAssets();
        }

/// <summary>
/// Gives each of the platform's icon slots its pictures. A kind whose slots already hold them is
/// left alone: writing it again moves it to the end of the platform's list in ProjectSettings,
/// so every build would leave the file changed.
/// </summary>
        static void SetPlatformIcons(NamedBuildTarget target, Func<PlatformIcon, Texture2D[]> pictures)
        {
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(target))
            {
                var slots = PlayerSettings.GetPlatformIcons(target, kind);
                bool changed = false;
                foreach (var slot in slots)
                {
                    var wanted = pictures(slot);
                    if (slot.GetTextures().Where(texture => texture != null).SequenceEqual(wanted)) continue;
                    slot.SetTextures(wanted);
                    changed = true;
                }
                if (changed) PlayerSettings.SetPlatformIcons(target, kind, slots);
            }
        }

/// <summary>
/// Imports an icon picture as it is (no mip maps, its own size up to 2048, uncompressed),
/// again only when a setting differs.
/// </summary>
        static void ImportIcon(string path)
        {
            AssetDatabase.ImportAsset(path);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new BuildFailedException("Missing application icon: " + path);
            if (importer.textureType == TextureImporterType.Default && !importer.mipmapEnabled
                && importer.npotScale == TextureImporterNPOTScale.None && importer.maxTextureSize == 2048
                && importer.textureCompression == TextureImporterCompression.Uncompressed) return;
            importer.textureType = TextureImporterType.Default;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

/// <summary>
/// Writes Android's adaptive icon layers from the icon: a 1024 px foreground holding it at
/// 614 px, 205 px in from each side, and a white background.
/// </summary>
        static void EnsureAdaptiveImages()
        {
            var source = new Texture2D(2, 2, TextureFormat.RGB24, false);
            var foreground = new Texture2D(1024, 1024, TextureFormat.RGBA32, false);
            var background = new Texture2D(4, 4, TextureFormat.RGB24, false);
            try
            {
                source.LoadImage(File.ReadAllBytes(IconPath));
                var pixels = new Color32[1024 * 1024];
                const int inset = 205, size = 614;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        pixels[(y + inset) * 1024 + x + inset] = source.GetPixelBilinear((x + .5f) / size, (y + .5f) / size);
                foreground.SetPixels32(pixels); foreground.Apply();
                background.SetPixels(Enumerable.Repeat(Color.white, 16).ToArray()); background.Apply();
                SavePng(ForegroundPath, foreground.EncodeToPNG());
                SavePng(BackgroundPath, background.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(foreground);
                UnityEngine.Object.DestroyImmediate(background);
            }
            ImportIcon(ForegroundPath); ImportIcon(BackgroundPath);
        }

/// <summary>Writes the file only when its bytes differ, so an unchanged picture is not imported again.</summary>
        static void SavePng(string path, byte[] bytes)
        {
            if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
        }
    }
}
