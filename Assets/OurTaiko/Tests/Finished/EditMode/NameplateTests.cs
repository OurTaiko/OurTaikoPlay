using NUnit.Framework;

namespace OurTaiko.Tests
{
    public sealed class NameplateTests
    {
        [Test]
        public void PlayerInfoJsonRoundTripsAndKeepsDefaults()
        {
            var info = new PlayerInfo { name = "どんちゃん", title = "Taiko Master", plateTitle = "purple", dan = 24, gold = true };
            var copy = PlayerInfo.FromJson(info.ToJson());
            Assert.That((copy.name, copy.title, copy.plateTitle, copy.dan, copy.gold),
                Is.EqualTo(("どんちゃん", "Taiko Master", "purple", 24, true)));
            var partial = PlayerInfo.FromJson("{\"name\":\"Katsu\"}");
            Assert.That((partial.name, partial.title, partial.dan), Is.EqualTo(("Katsu", "Donder Debut!", -1)));
            Assert.That(PlayerInfo.FromJson("").name, Is.EqualTo("Don-chan"));
        }

        [Test]
        public void UnversionedSavedPlateIsRecreatedOnce()
        {
            var info = PlayerInfo.ReadSaved("{\"name\":\"previous\",\"plateState\":\"\"}", out bool reset);
            Assert.That(reset && info.name == PlayerInfo.DefaultName && info.plateState == "auto");
            info.plateTitle = "aprilfool2025_01";
            Assert.That(PlayerInfo.ReadSaved(info.ToJson(), out reset).plateTitle, Is.EqualTo(info.plateTitle));
            Assert.That(reset, Is.False);
        }
    }
}
