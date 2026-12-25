using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class SoundSettingsTests
    {
        [Test]
        public void VolumesSurviveJsonAndOldFilesPreserveTheMix()
        {
            var old = GameSettings.FromJson("{\"audio\":{\"backend\":1,\"volume\":null}}");
            Assert.That(old.audio.volume.Gain(AudioGroup.Voice), Is.EqualTo(1));
            var s = new GameSettings();
            s.audio.volume.master = .5f; s.audio.volume.drum = .3f; s.audio.volume.voice = 2;
            var roundtrip = GameSettings.FromJson(s.ToJson());
            Assert.That(roundtrip.audio.volume.Gain(AudioGroup.Drum), Is.EqualTo(.15f).Within(.0001));
            Assert.That(roundtrip.audio.volume.Gain(AudioGroup.Voice), Is.EqualTo(1));
            Assert.That(roundtrip.audio.volume.Gain(AudioGroup.Bgm), Is.EqualTo(.5f));
        }
        [Test]
        public void ASavedCardThatIsNotConnectedStaysSelectedAndSaved()
        {
            const string saved = "sysfs:/sys/devices/absent|hardware:|pcm:0";
            var row = SettingsCatalog.Sound(SoundPlatform.Linux, AudioBackend.Automatic, saved).SelectMany(g => g.Rows).Single(r => r.Id == "linux-alsa-device");
            var settings = new GameSettings();
            settings.audio.linuxAlsaDevice = saved;
            Assert.That(row.Get(settings), Is.EqualTo(1));
            row.Set(settings, 1);
            Assert.That(settings.audio.linuxAlsaDevice, Is.EqualTo(saved));
            row.Set(settings, 0);
            Assert.That(settings.audio.linuxAlsaDevice, Is.Empty);
        }

        [TestCase(SoundPlatform.Linux, AudioBackend.Automatic, "card", true)]
        [TestCase(SoundPlatform.Windows, AudioBackend.Automatic, "card", false)]
        public void OnlyLinuxBassSimpleReadsTheSavedCard(SoundPlatform platform, AudioBackend backend, string card, bool expected)
            => Assert.That(new AudioOptions { backend = backend, linuxAlsaDevice = card }.UsesLinuxAlsa(platform), Is.EqualTo(expected));

        [TestCase(1, AudioBackend.BassSimple)]
        [TestCase(2, AudioBackend.BassWASAPI)]
        [TestCase(3, AudioBackend.BassASIO)]
        public void PersistedBackendValuesRemainCompatible(int value, AudioBackend expected)
        {
            Assert.That(GameSettings.FromJson("{\"audio\":{\"backend\":" + value + "}}").audio.backend, Is.EqualTo(expected));
        }

        [Test]
        public void StableDeviceMatchingDoesNotDependOnEnumerationOrderNamesOrCardNumbers()
        {
            string id = LinuxAudioDevices.StableId("/sys/devices/example-port", 0);
            var selected = new LinuxAudioDevice(id, "Renamed", "hw:7,0", 10, 7, 0);
            var other = new LinuxAudioDevice(LinuxAudioDevices.StableId("/sys/devices/other-port", 0), "Renamed", "hw:2,0", 3, 2, 0);
            Assert.That(LinuxAudioDevices.Resolve(new[] { other, selected }, id), Is.SameAs(selected));
            Assert.That(LinuxAudioDevices.Resolve(new[] { selected, other }, id), Is.SameAs(selected));
            Assert.That(LinuxAudioDevices.Resolve(new[] { other }, id), Is.Null);
            Assert.That(LinuxAudioDevices.Resolve(new[] { selected }, ""), Is.Null);
            Assert.That(LinuxAudioDevices.Resolve(new[] { selected, selected }, id), Is.Null);
            Assert.That(LinuxAudioDevices.StableId("/sys/devices/example-port", 0, "serial-one"),
                Is.Not.EqualTo(LinuxAudioDevices.StableId("/sys/devices/example-port", 0, "serial-two")));
        }
    }
}
