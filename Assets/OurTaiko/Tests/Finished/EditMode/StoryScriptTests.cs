using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OurTaiko.Battle;
using OurTaiko.Story;

namespace OurTaiko.Tests
{
    public sealed class StoryScriptTests
    {
        /// <summary>
        /// Every series' stories can be played: each script reads, says its own id, and names only
        /// pictures and sounds the series keeps; and every picture and sound the series keeps for its
        /// stories is one a script names. The 54 are 演奏バトル's.
        /// </summary>
        [Test, RequiresEnsoBattle]
        public void EveryStoryOfEverySeriesNamesOnlyPicturesAndSoundsItsSeriesHas()
        {
            int stories = 0;
            foreach (var series in BattleSeriesCatalog.All)
            {
                var named = new HashSet<string>();
                foreach (var (id, title) in StoryService.Catalog(series))
                {
                    stories++;
                    Assert.That(StoryScript.Pick(title, "en"), Is.Not.Empty, series.Id + "/" + id + " has a title");
                    var pack = StoryPack.Open(series, id);
                    try
                    {
                        foreach (string picture in pack.Script.Pictures())
                        {
                            named.Add("art/" + picture);
                            Assert.That(pack.Picture(picture), Is.Not.Null, series.Id + "/" + id + ": picture " + picture);
                        }
                        foreach (string sound in pack.Script.Presentation?.Sounds ?? Enumerable.Empty<string>())
                        {
                            named.Add("sound/" + sound);
                            Assert.That(pack.Sound(sound), Is.Not.Null, series.Id + "/" + id + ": sound " + sound);
                        }
                    }
                    finally { pack.Unload(); }
                }
                var kept = series.LoadAll<UnityEngine.Texture2D>(StoryPack.Art).Select(picture => "art/" + picture.name)
                    .Concat(series.LoadAll<UnityEngine.TextAsset>(StoryPack.Sounds).Select(sound => "sound/" + sound.name));
                Assert.That(kept, Is.EquivalentTo(named), series.Id + " keeps what its stories show, each once");
            }
            Assert.That(stories, Is.EqualTo(54));
        }
    }
}
