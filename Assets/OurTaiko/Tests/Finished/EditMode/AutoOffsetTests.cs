using System.Linq;
using NUnit.Framework;
using OurTaiko.Offset;

namespace OurTaiko.Tests
{
    public sealed class AutoOffsetTests
    {
        static OffsetResult Measure(float[] audio, double chartOffset)
            => AutoOffset.Measure(OnsetEnvelope.Build(audio), ClickTrack.Tja(chartOffset));

        [Test]
        public void AChartLateOnItsAudioIsMovedEarlierByAsMuch()
        {
            // The audio follows OFFSET:-1.2; the chart says -1.215, its notes 15 ms after the music.
            var result = Measure(ClickTrack.Hits(OnsetEnvelope.SampleRate, ClickTrack.Notes(-1.2)), -1.215);
            Assert.That(result.Confidence, Is.EqualTo(OffsetConfidence.High), result.ToString());
            Assert.That(AutoOffset.Correction(result), Is.EqualTo(-15).Within(2), result.ToString());
        }

        [Test]
        public void OnlyASureMeasurementMovesTheChart()
        {
            // Hits at no note's time: there is nothing in the music to line the chart up with.
            var random = new System.Random(5);
            var elsewhere = Enumerable.Range(0, 200).Select(_ => 1 + random.NextDouble() * 27).ToList();
            var result = Measure(ClickTrack.Hits(OnsetEnvelope.SampleRate, elsewhere), -1.2);
            Assert.That(result.Confidence, Is.Not.EqualTo(OffsetConfidence.High), result.ToString());
            Assert.That(AutoOffset.Correction(result), Is.Zero);
            Assert.That(AutoOffset.Correction(null), Is.Zero, "Nothing measured moves nothing.");
            Assert.That(AutoOffset.Measure(null, ClickTrack.Tja(-1.2)), Is.Null, "A decode without onsets measures nothing.");
        }

        [Test]
        public void TheSettingIsOffByDefaultAndSitsUnderOffsetA()
        {
            Assert.That(new GameSettings().play.autoOffset, Is.False);
            Assert.That(GameSettings.FromJson("{\"play\":{\"audioOffsetMs\":3}}").play.autoOffset, Is.False, "Older files get the default.");
            var nav = new SettingsNavigator(SettingsCatalog.Pages(SoundPlatform.Desktop), new GameSettings());
            nav.Move(nav.Pages.ToList().FindIndex(p => p.Id == "play"));
            nav.Confirm();
            nav.Move(1);
            Assert.That(nav.Row.Id, Is.EqualTo("auto-offset"));
            nav.Confirm();
            Assert.That(nav.Settings.play.autoOffset, Is.True);
            Assert.That(GameSettings.FromJson(nav.Settings.ToJson()).play.autoOffset, Is.True);
        }
    }
}
