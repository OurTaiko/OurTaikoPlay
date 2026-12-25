using System.Linq;
using System.IO;
using NUnit.Framework;
using OurTaiko.Editor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>The layers a nameplate wears (band, effect, icon .otanim files).</summary>
    public sealed class NameplateLayerTests
    {
        string folder;

        [SetUp]
        public void UseOwnFolder()
        {
            folder = Path.Combine(Path.GetTempPath(), "OurTaikoNameplateTests", System.Guid.NewGuid().ToString("N"));
            NameplateItems.UseFolder(folder);
        }

        [TearDown]
        public void Clean()
        {
            NameplateItems.UseFolder(null);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [TestCase("band/sakura", true, NameplateSlot.Band, "sakura")]
        [TestCase("band/..", false, NameplateSlot.Band, null)]
        public void AnItemsIdNamesAFileOfItsSlotsFolderAndNothingElse(string id, bool valid, NameplateSlot slot, string name)
        {
            Assert.That(NameplateSlots.TryParse(id, out var s, out string n), Is.EqualTo(valid));
            if (valid) Assert.That((s, n), Is.EqualTo((slot, name)));
        }

        [Test]
        public void PlayerJsonKeepsTheWornLayersAndOldFilesWearNone()
        {
            var info = new PlayerInfo { name = "a" };
            info.Wear(NameplateSlot.Band, "band/x");
            info.Wear(NameplateSlot.Effect, "effect/y");
            info.Wear(NameplateSlot.Icon, "icon/z");
            var back = PlayerInfo.FromJson(info.ToJson());
            Assert.That((back.ItemIn(NameplateSlot.Band), back.ItemIn(NameplateSlot.Effect), back.ItemIn(NameplateSlot.Icon)), Is.EqualTo(("band/x", "effect/y", "icon/z")));
            var old = PlayerInfo.FromJson("{\"name\":\"b\",\"title\":\"t\",\"titleBackground\":2}");
            Assert.That((old.bandItem, old.effectItem, old.iconItem), Is.EqualTo(("", "", "")));
            var nulls = PlayerInfo.FromJson("{\"bandItem\":null}");
            Assert.That(nulls.bandItem, Is.EqualTo(""));
        }

        /// <summary>
        /// Before a set is here (a first launch that could not download it) a plate is its name and
        /// title and nothing else.
        /// </summary>
        [Test]
        public void WithoutASetAPlateIsItsTextAlone()
        {
            var canvas = new GameObject("Canvas", typeof(Canvas));
            try
            {
                NameplateItems.Use(null);
                var plate = Object.Instantiate(Resources.Load<NameplateView>(NameplateView.Resource), canvas.transform);
                var info = new PlayerInfo { name = "Player", title = "Taiko Master", plateTitle = "gold", dan = 10 };
                plate.Pin(info, 0);
                Assert.That(plate.GetComponentsInChildren<OurTaiko.Chara.OtanimView>().Where(v => v.RunCount > 0), Is.Empty, "No pictures without a set.");
                Assert.That(plate.playerName.text, Is.EqualTo("Player"));
                Assert.That(plate.title.text, Is.EqualTo("Taiko Master"));
            }
            finally
            {
                Object.DestroyImmediate(canvas);
                TestData.UseBakedNameplates();
            }
        }

        /// <summary>
        /// The rank-up effect is the plate's own, played on a 段位 promotion: the game carries it and
        /// needs no set for it. It is the one the set was baked with.
        /// </summary>
        [Test]
        public void TheRankUpEffectComesWithTheGame()
        {
            var set = NameplateItems.Set;
            NameplateItems.Use(null);
            try
            {
                var carried = NameplateItems.Load(NameplateSlot.Icon, PlateComposition.RankUpItem);
                Assert.That(carried, Is.Not.Null);
                Assert.That(NameplateItems.Fits(carried.File));
            }
            finally { NameplateItems.Use(set); }

            string baked = Path.Combine(NameplateSet.BakedFolder, PlateComposition.RankUpItem + NameplateItems.Extension);
            if (!File.Exists(baked)) Assert.Ignore("No baked set to compare it with.");
            string own = Path.Combine(Application.dataPath, "OurTaiko/Resources", NameplateItems.ResourceFolder + PlateComposition.RankUpItem + NameplateItems.Extension);
            Assert.That(File.ReadAllBytes(own), Is.EqualTo(File.ReadAllBytes(baked)), "Baked anew, the game's copy is to be replaced.");
        }

        [Test]
        public void APlateFollowingTheSiteWearsItsTitlesOwnLayers()
        {
            TestData.RequireBakedNameplates();
            using var preview = new NameplatePreview();
            var info = new PlayerInfo { name = "Player", title = "Title", profileBand = "wood" };
            info.SetProfileLayers(new TitleParts("band/lumen-title-toho_y22", "effect/lumen-title-ai_3", "icon/lumen-title-crown_gold"));
            preview.Show(info, 0);
            var (band, effect, icon) = Wearing(preview.Plate.Layers);
            Assert.That((band, effect, icon), Is.EqualTo((
                NameplateItems.Load(NameplateSlot.Band, "band/lumen-title-toho_y22"),
                NameplateItems.Load(NameplateSlot.Effect, "effect/lumen-title-ai_3"),
                NameplateItems.Load(NameplateSlot.Icon, "icon/lumen-title-crown_gold"))));
            var back = PlayerInfo.FromJson(info.ToJson());
            Assert.That(back.ProfileLayers, Is.EqualTo(info.ProfileLayers), "player.json keeps them.");

            // A title picked on the plate itself is the catalog's.
            info.plateTitle = "gold";
            preview.Show(info, 0);
            Assert.That(Wearing(preview.Plate.Layers).band, Is.SameAs(NameplateItems.Load(NameplateSlot.Band, "band/lumen-title-gold")));
            // A site without layers: the title's style.
            info.plateTitle = "auto";
            info.SetProfileLayers(null);
            info.profileBand = "purple";
            preview.Show(info, 0);
            Assert.That(Wearing(preview.Plate.Layers).effect, Is.SameAs(NameplateItems.Load(NameplateSlot.Effect, "effect/lumen-title-purple")));
        }

        /// <summary>The layers a plate on show wears (the title's own, as long as the player picks none).</summary>
        static (OurTaiko.Chara.OtanimAsset band, OurTaiko.Chara.OtanimAsset effect, OurTaiko.Chara.OtanimAsset icon) Wearing(NameplateLayers layers) => (
            layers.BandView.gameObject.activeSelf ? layers.BandView.asset : null,
            layers.EffectView.gameObject.activeSelf ? layers.EffectView.asset : null,
            layers.IconView.gameObject.activeSelf ? layers.IconView.asset : null);
    }
}
