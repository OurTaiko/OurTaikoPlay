using System.Linq;
using NUnit.Framework;
using OurTaiko.World;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The hall uses its parts in its own Awake, and in a built game theirs come after it: they must do without. No
    /// Awake runs at all here, where nothing plays.
    /// </summary>
    public sealed class WorldHallPartsTests
    {
        [Test]
        public void PartsWorkBeforeTheirOwnAwake()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/World/World.Lobby.unity");
            var materials = new Material[0];
            try
            {
                var hall = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<WorldLobbyScene>(true)).Single();
                hall.walker.Place(HallPlan.Entrance, 0);
                Assert.That(hall.walker.Position.x, Is.EqualTo(HallPlan.Entrance.x).Within(0.001f));
                Assert.That(hall.eye.Eye, Is.Not.Null);
                var shared = hall.cabinets[0].body.sharedMaterial;
                foreach (var cabinet in hall.cabinets) cabinet.ShowSpareSticks(true);
                materials = hall.cabinets.Select(cabinet => cabinet.body.sharedMaterial).ToArray();
                Assert.That(materials, Is.Unique.And.No.Member(shared));
            }
            finally
            {
                foreach (var material in materials) Object.DestroyImmediate(material);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
