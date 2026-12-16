using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>The result board's crown against YataiDONNijiiro's result_crown.lua and result_player.lua.</summary>
    public sealed class ResultCrownTests
    {
        /// <summary>RANK_STATE_MS: the crown follows the rank after 77.5 frames of the rank clip's 60 fps.</summary>
        [Test]
        public void CrownFollowsTheRankAfterTheRankState()
            => Assert.That(ResultSequence.RankDurationMs, Is.EqualTo(77.5 * 1000 / 60).Within(.001));

        /// <summary>
        /// result_crown.lua draws the crown, its fading ghost, the burst twice, the stars and the shine in
        /// that order, and only the two bursts with the add blend.
        /// </summary>
        [Test]
        public void BurstsAreAdditiveAndTheRestOfTheCrownBlendsNormally()
        {
            var additive = AssetDatabase.LoadAssetAtPath<Material>("Assets/OurTaiko/Generated/UI Additive.mat");
            Assert.That(additive, Is.Not.Null);
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Result/Result.Enso.unity");
            try
            {
                var boards = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ResultBoardView>(true)).ToArray();
                Assert.That(boards.Length, Is.EqualTo(2), "1P's board and 2P's.");
                foreach (var board in boards)
                {
                    foreach (var burst in new[] { board.burstA, board.burstB })
                        Assert.That(Saved(burst), Is.EqualTo(additive), board.name + "/" + burst.name);
                    foreach (var image in new[] { board.crown, board.crownFade, board.stars, board.shine })
                        Assert.That(Saved(image), Is.Null, board.name + "/" + image.name);
                    var layers = new[] { board.crown, board.crownFade, board.burstA, board.burstB, board.stars, board.shine };
                    Assert.That(layers.Select(image => image.transform.parent).Distinct().Count(), Is.EqualTo(1), board.name);
                    Assert.That(layers.Select(image => image.transform.GetSiblingIndex()), Is.Ordered.Ascending, board.name);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        /// <summary>The material saved on a graphic: none is the UI's own, which blends normally.</summary>
        static Object Saved(Object graphic) => new SerializedObject(graphic).FindProperty("m_Material").objectReferenceValue;

        /// <summary>
        /// Each crown sweeps with three frames of its own art crossed by the light band (shine_clear,
        /// shine_fc, shine_dfc). A skin without them keeps gleam's plain white frames of the same shapes.
        /// </summary>
        [Test]
        public void ShineSweepsWithTheCrownsOwnFramesWhereTheSkinHasThem()
        {
            var texture = new Texture2D(2, 2);
            Sprite[] Make(int count) => Enumerable.Range(0, count)
                .Select(_ => Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero)).ToArray();
            var gleam = Make(5);
            var own = Make(9);
            try
            {
                Assert.That(ResultScene.ShineFrame(own, gleam, Crown.Clear, 0), Is.SameAs(own[0]));
                Assert.That(ResultScene.ShineFrame(own, gleam, Crown.FullCombo, 2), Is.SameAs(own[5]));
                Assert.That(ResultScene.ShineFrame(own, gleam, Crown.DonderfulCombo, 1), Is.SameAs(own[7]));
                Assert.That(ResultScene.ShineFrame(null, gleam, Crown.FullCombo, 1), Is.SameAs(gleam[1]));
                Assert.That(ResultScene.ShineFrame(new Sprite[0], gleam, Crown.Clear, 0), Is.SameAs(gleam[0]));
                Assert.That(ResultScene.ShineFrame(own.Take(3).ToArray(), gleam, Crown.DonderfulCombo, 2), Is.SameAs(gleam[2]),
                    "A crown whose frames are missing falls back alone.");
            }
            finally
            {
                foreach (var sprite in gleam.Concat(own)) Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// The result scene carries the skin's nine sweep frames in the crowns' order: three 320x320 cells
        /// each of shine_clear, shine_fc and shine_dfc, left to right as texture.json cuts them.
        /// </summary>
        [Test]
        public void SceneCarriesTheSkinsNineSweepFrames()
        {
            var textures = new[] { "shine_clear", "shine_fc", "shine_dfc" };
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Result/Result.Enso.unity");
            try
            {
                var result = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ResultScene>(true)).Single();
                Assert.That(result.crownShine, Has.Length.EqualTo(9));
                for (int i = 0; i < result.crownShine.Length; i++)
                {
                    var sprite = result.crownShine[i];
                    string texture = textures[i / 3];
                    Assert.That(sprite, Is.Not.Null, texture + " frame " + i % 3);
                    Assert.That(AssetDatabase.GetAssetPath(sprite),
                        Is.EqualTo("Assets/OurTaiko/DefaultSkin/Graphics/result/crown/" + texture + ".png"));
                    Assert.That(sprite.rect, Is.EqualTo(new Rect(i % 3 * 320, 0, 320, 320)), sprite.name);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
