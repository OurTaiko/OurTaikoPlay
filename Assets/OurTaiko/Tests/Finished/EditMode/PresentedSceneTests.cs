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

        [Test]
        public void ContributorsAreReadFromTheFetchedJson()
        {
            var people = PresentedScene.ReadContributors("{\"contributors\":[{\"login\":\"don\",\"name\":\"Don\",\"avatar\":\"\"},{\"login\":\"katsu\",\"name\":\"Katsu\",\"avatar\":\"\"}]}");
            Assert.That(people.Select(p => p.name), Is.EqualTo(new[] { "Don", "Katsu" }));
            Assert.That(PresentedScene.ReadContributors(null), Is.Empty);
            Assert.That(PresentedScene.ReadContributors("{}"), Is.Empty);
        }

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

        /// <summary>GitHub serves some avatars as JPEG, which has no alpha of its own.</summary>
        [Test]
        public void AJpegAvatarIsRoundToo()
        {
            var square = new Texture2D(8, 8, TextureFormat.RGB24, false);
            Texture2D avatar = null;
            try
            {
                avatar = PresentedScene.RoundAvatar(System.Convert.ToBase64String(square.EncodeToJPG()));
                Assert.That(avatar.width, Is.EqualTo(8));
                Assert.That(GraphicsFormatUtility.HasAlphaChannel(avatar.graphicsFormat), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(square);
                Object.DestroyImmediate(avatar);
            }
        }

        [Test]
        public void AnUnreadableAvatarIsNone()
        {
            Assert.That(PresentedScene.RoundAvatar(""), Is.Null);
            Assert.That(PresentedScene.RoundAvatar(System.Convert.ToBase64String(new byte[] { 1, 2, 3 })), Is.Null);
        }

        [Test]
        public void RoundAvatarsAreClearOutsideTheCircle()
        {
            var pixels = Enumerable.Repeat(new Color32(255, 0, 0, 255), 64).ToArray();
            PresentedScene.ClearOutsideCircle(pixels, 8, 8);
            Assert.That(pixels[0].a, Is.Zero, "corner");
            Assert.That(pixels[7 * 8 + 7].a, Is.Zero, "corner");
            Assert.That(pixels[4 * 8 + 4].a, Is.EqualTo(255), "middle");
            Assert.That(pixels[4 * 8].a, Is.InRange(1, 254), "the edge is soft");
            Assert.That(pixels[4 * 8 + 4].r, Is.EqualTo(255), "only the alpha changes");
        }

        [Test]
        public void PeopleStandInCentredRows()
        {
            var step = new Vector2(300, 300);
            Assert.That(Enumerable.Range(0, 4).Select(i => PresentedScene.PersonPosition(i, 4, 6, step)),
                Is.EqualTo(new[] { new Vector2(-450, 0), new Vector2(-150, 0), new Vector2(150, 0), new Vector2(450, 0) }));
            Assert.That(PresentedScene.PersonPosition(0, 7, 6, step), Is.EqualTo(new Vector2(-750, 150)));
            Assert.That(PresentedScene.PersonPosition(6, 7, 6, step), Is.EqualTo(new Vector2(0, -150)), "A last row of one is centred under the first.");
        }
    }
}
