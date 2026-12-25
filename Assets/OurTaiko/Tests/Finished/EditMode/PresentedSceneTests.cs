using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace OurTaiko.Tests
{
    public sealed class PresentedSceneTests
    {
        const string ContributorsPath = "Assets/OurTaiko/Branding/Contributors.json";

        /// <summary>
        /// The snapshot in the repository (what an offline build ships, Tools/fetch_contributors.py):
        /// people, no bots, each with a name and an avatar that decodes into a round picture.
        /// </summary>
        [Test]
        public void TheContributorSnapshotHasNamedPeopleWithRoundAvatars()
        {
            var people = PresentedScene.ReadContributors(AssetDatabase.LoadAssetAtPath<TextAsset>(ContributorsPath).text);
            Assert.That(people, Is.Not.Empty);
            Assert.That(people.Select(p => p.login), Is.Unique);
            foreach (var person in people)
            {
                Assert.That(person.login, Does.Not.EndWith("[bot]"));
                Assert.That(person.name, Is.Not.Empty, person.login);
                var avatar = PresentedScene.RoundAvatar(person.avatar);
                try
                {
                    Assert.That(avatar, Is.Not.Null, person.login);
                    Assert.That(avatar.isReadable, Is.False, "The pixels are uploaded and dropped from memory.");
                    Assert.That(GraphicsFormatUtility.HasAlphaChannel(avatar.graphicsFormat), Is.True, person.login + ": without alpha the avatar is square.");
                }
                finally { Object.DestroyImmediate(avatar); }
            }
        }
    }
}
