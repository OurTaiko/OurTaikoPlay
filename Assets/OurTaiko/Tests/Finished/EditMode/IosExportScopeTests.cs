using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEditor;
using UnityEditor.Build;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The Xcode rename is replaced by a plain directory move: the real one needs the iOS build module
    /// and an exported project, and Unity's append check needs a real export.
    /// </summary>
    public sealed class IosExportScopeTests
    {
        const string Branded = "OurTaikoPlay.xcodeproj", Original = "Unity-iPhone.xcodeproj";
        string root;
        List<string> renames;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "OurTaikoIosExport-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            renames = new List<string>();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, true);

        /// <summary>Stands in for the Xcode rename: notes it in `renames` and moves the project directory.</summary>
        void Rename(string from, string to)
        {
            renames.Add(from + ">" + to);
            Directory.Move(Path.Combine(root, from + ".xcodeproj"), Path.Combine(root, to + ".xcodeproj"));
        }

        bool Exists(string project) => Directory.Exists(Path.Combine(root, project));

        [TestCase(CanAppendBuild.No)]
        public void AnExportUnityCannotAppendFailsEarlyAndKeepsItsName(CanAppendBuild answer)
        {
            Directory.CreateDirectory(Path.Combine(root, Branded));
            bool checkedUnbranded = false;
            var error = Assert.Throws<BuildFailedException>(() => new IosExportScope(root, Rename, () =>
            {
                checkedUnbranded = Exists(Original) && !Exists(Branded);
                return answer;
            }));
            Assert.That(checkedUnbranded, Is.True, "Unity checks the export under its own project name");
            Assert.That(error.Message, Does.Contain("cannot be appended").And.Contain("Builds/Backups"));
            Assert.That(Exists(Branded) && !Exists(Original), Is.True);
        }

        [Test]
        public void AFailedAppendBuildGetsItsNameBack()
        {
            Directory.CreateDirectory(Path.Combine(root, Branded));
            Assert.Throws<IOException>(() =>
            {
                using var scope = new IosExportScope(root, Rename, () => CanAppendBuild.Yes);
                Assert.That(scope.Appending, Is.True);
                Assert.That(Exists(Original) && !Exists(Branded), Is.True);
                throw new IOException("Expected test failure");
            });
            Assert.That(Exists(Branded) && !Exists(Original), Is.True);
            Assert.That(renames, Is.EqualTo(new[] { "OurTaikoPlay>Unity-iPhone", "Unity-iPhone>OurTaikoPlay" }));
        }

        [Test]
        public void ASuccessfulAppendBuildIsLeftToThePostProcess()
        {
            Directory.CreateDirectory(Path.Combine(root, Branded));
            using (var scope = new IosExportScope(root, Rename, () => CanAppendBuild.Yes))
                Rename(IosExportScope.UnityName, PlayerBranding.ProductName); // What the post-process does.
            Assert.That(renames, Has.Count.EqualTo(2));
            Assert.That(Exists(Branded) && !Exists(Original), Is.True);
        }
    }
}
