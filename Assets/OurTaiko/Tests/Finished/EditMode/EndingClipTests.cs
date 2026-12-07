using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    public sealed class EndingClipTests
    {
        [Test]
        public void FailedGaugeCannotShowAComboEndingAndVariantsResetLayers()
        {
            var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/OurTaiko/Generated/Ending.prefab"));
            try
            {
                var view = root.GetComponent<EndingView>(); view.audioSource = null;
                view.Begin(new PlayResult { IsClear = true }); view.ShowTime(2);
                view.Begin(new PlayResult { IsClear = false, Bad = 0, Ok = 0 });
                Assert.That(root.GetComponent<ClipSampler>().clip, Is.SameAs(view.fail));
                Assert.That(root.GetComponentsInChildren<Image>().All(i => !i.enabled), Is.True);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
