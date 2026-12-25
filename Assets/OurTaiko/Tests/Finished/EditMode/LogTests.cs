using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace OurTaiko.Tests
{
    public sealed class LogTests
    {
        string folder;
        LogLevel previous;

        [SetUp]
        public void SetUp()
        {
            previous = Log.MinimumLevel;
            LogFile.Stop();
            folder = Path.Combine(Path.GetTempPath(), "ourtaiko-log-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            LogFile.Stop();
            Log.MinimumLevel = previous;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Test]
        public void TheFileHasEachLevelAndUnitysOwnMessagesOnce()
        {
            Log.MinimumLevel = LogLevel.Debug;
            LogFile.Start(folder);
            Assert.That(LogFile.IsRunning, Is.True);
            string path = LogFile.Path;
            LogAssert.Expect(LogType.Log, "[Test] a debug line");
            Log.Debug("Test", "a debug line");
            LogAssert.Expect(LogType.Warning, "[Test] a warning");
            Log.Warn("Test", "a warning");
            LogAssert.Expect(LogType.Warning, "a plugin's warning");
            Debug.LogWarning("a plugin's warning");
            LogFile.Stop();

            string[] lines = File.ReadAllLines(path);
            Assert.That(lines.Count(l => l.Contains(" DEBUG ") && l.EndsWith("Test: a debug line")), Is.EqualTo(1));
            Assert.That(lines.Count(l => l.Contains(" WARN  ") && l.EndsWith("Test: a warning")), Is.EqualTo(1), "Forwarded to Unity, not written twice.");
            Assert.That(lines.Count(l => l.Contains(" WARN  ") && l.EndsWith("Unity: a plugin's warning")), Is.EqualTo(1));
            Assert.That(lines.First(), Does.Contain("Log: OurTaiko"));
        }
    }
}
