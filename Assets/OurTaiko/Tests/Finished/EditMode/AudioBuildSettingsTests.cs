using System;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEditor;
using UnityEditor.Build;

namespace OurTaiko.Tests
{
    public sealed class AudioBuildSettingsTests
    {
        const string StaticLinking = "__STATIC_LINKING__";

        [Test]
        public void OnlyTheIosPlayerIsCompiledForStaticLinking()
        {
            var ios = new BuildPlayerOptions { target = BuildTarget.iOS, extraScriptingDefines = new[] { "OTHER" } };
            AudioBuildSettings.AddPlayerDefines(ref ios);
            AudioBuildSettings.AddPlayerDefines(ref ios);
            Assert.That(ios.extraScriptingDefines, Is.EqualTo(new[] { "OTHER", StaticLinking }));

            var mac = new BuildPlayerOptions { target = BuildTarget.StandaloneOSX };
            AudioBuildSettings.AddPlayerDefines(ref mac);
            Assert.That(mac.extraScriptingDefines, Is.Null.Or.Empty);
        }

        /// <summary>
        /// A Player Settings symbol is the Editor's as well while its target is the active one. With
        /// iOS active the Editor then compiled BassMix against "__Internal" and every mixer call
        /// threw EntryPointNotFoundException, whatever the test or the scene.
        /// </summary>
        [Test]
        public void TheEditorLoadsTheMixerByNameWhateverTheActiveTarget()
        {
            foreach (var target in new[] { NamedBuildTarget.iOS, NamedBuildTarget.Android, NamedBuildTarget.Standalone })
                Assert.That(PlayerSettings.GetScriptingDefineSymbols(target).Split(';'), Has.No.Member(StaticLinking), target.TargetName);

            var mixer = Type.GetType("ManagedBass.Mix.BassMix, ManagedBass.BassMix", true);
            var version = mixer.GetMethod("BASS_Mixer_GetVersion", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(version.GetCustomAttribute<DllImportAttribute>().Value, Is.EqualTo("bassmix"));
        }
    }
}
