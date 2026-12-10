using System.IO;
using System.Linq;
using System.Xml.Linq;
using OurTaiko.Online;
using UnityEditor.Build;

namespace OurTaiko.Editor
{
    /// <summary>
    /// Registers the game's activity for the address the account center's authorization page goes
    /// to once the player has answered (AccountCenter.ReturnScheme), so that the page, open in a
    /// Custom Tab over the game (LoginBrowser.java), brings the player back by itself. The filter is
    /// added to the manifest Unity generates, on whichever activity is the game's entry, rather
    /// than kept as a copy of that manifest which every Unity version would have to be matched to.
    /// That activity has to be its task's single instance (singleTask): only then does Android
    /// bring the running game back and close the tab above it; any other launch mode starts a
    /// second game on top of the tab.
    /// Only an Editor building for Android has the hook's interface (the Android module's).
    /// </summary>
    public sealed class AndroidLoginReturn
#if UNITY_ANDROID
        : UnityEditor.Android.IPostGenerateGradleAndroidProject
#endif
    {
        static readonly XNamespace Android = "http://schemas.android.com/apk/res/android";

        public int callbackOrder => 0;

        /// <summary>Registers the return address in the generated project's manifest.</summary>
        /// <param name="path">The unityLibrary module, whose manifest declares the game's activity.</param>
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            var manifest = XDocument.Load(file);
            Register(manifest);
            manifest.Save(file);
        }

        /// <summary>
        /// Makes the manifest's one launcher activity singleTask and gives it the return address's
        /// intent filter, unless it already has one. Fails the build when there is not exactly one
        /// launcher activity or it declares another launch mode.
        /// </summary>
        public static void Register(XDocument manifest)
        {
            var entries = manifest.Descendants("activity").Where(activity => activity.Elements("intent-filter")
                .Any(filter => Named(filter, "category", "android.intent.category.LAUNCHER"))).ToList();
            if (entries.Count != 1)
                throw new BuildFailedException("The Android manifest has " + entries.Count + " launcher activities; the login return address needs exactly one.");
            string mode = (string)entries[0].Attribute(Android + "launchMode");
            if (mode == null) entries[0].SetAttributeValue(Android + "launchMode", "singleTask");
            else if (mode != "singleTask")
                throw new BuildFailedException("The game's activity is launched as " + mode + "; the login return address needs singleTask.");
            if (entries[0].Elements("intent-filter").Any(filter => filter.Elements("data")
                .Any(data => (string)data.Attribute(Android + "scheme") == AccountCenter.ReturnScheme))) return;
            entries[0].Add(new XElement("intent-filter",
                Name("action", "android.intent.action.VIEW"),
                Name("category", "android.intent.category.DEFAULT"),
                Name("category", "android.intent.category.BROWSABLE"),
                new XElement("data", new XAttribute(Android + "scheme", AccountCenter.ReturnScheme))));
        }

        static XElement Name(string element, string name) => new XElement(element, new XAttribute(Android + "name", name));

        static bool Named(XElement parent, string element, string name)
            => parent.Elements(element).Any(child => (string)child.Attribute(Android + "name") == name);
    }
}
