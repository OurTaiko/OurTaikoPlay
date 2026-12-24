using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OurTaiko
{
    /// <summary>
    /// The first scene: a "Presented by OurTaiko" title card on black, in the manner of a publisher
    /// card, then the project's contributors with their GitHub avatars, then the open-source license
    /// and an invitation to join. Meanwhile OnlineManager loads the built-in servers' song lists and
    /// what every screen shows of any player (the nameplate set, the backdrops' catalog), and the line
    /// at the bottom follows it. Nobody is signed in here: a player picks an account when they join
    /// (LoginPanel). The 3D Don's motions are read meanwhile too (DonLibrary.ReadMotionsAhead); nothing
    /// here waits for them. Each page fades in over the one before and stays for its `seconds`; the last
    /// stays until that work ends too. Nothing skips it. Entry follows. As the card fades in, a voice
    /// calls the name: `announce` ("OurTaiko"), once.
    ///
    /// Every text of the scene is drawn in the Han Rounded face whatever its script or the interface
    /// language (UiFonts.Pin).
    /// </summary>
    public sealed class PresentedScene : MonoBehaviour
    {
        /// <summary>One page of the sequence and how long it stays before the next fades in over it.</summary>
        [Serializable]
        public struct Page
        {
            public CanvasGroup group;
            [Min(0)] public float seconds;
        }

        /// <summary>One person in `contributors`: what Tools/fetch_contributors.py writes.</summary>
        [Serializable]
        public sealed class Contributor
        {
            public string login, name;
            /// <summary>The GitHub avatar, PNG or JPEG, in base64.</summary>
            public string avatar;
        }

        [Serializable]
        sealed class ContributorList
        {
            public Contributor[] contributors;
        }

        /// <summary>The title card, the contributors, the license, in order.</summary>
        public Page[] pages;
        public TMP_Text progress;
        /// <summary>
        /// Assets/OurTaiko/Branding/Contributors.json: written at build time from GitHub
        /// (Tools/fetch_contributors.py), so the scene never goes online for it.
        /// </summary>
        public TextAsset contributors;
        /// <summary>Where the contributors are laid out, rows centered on its middle.</summary>
        public RectTransform people;
        /// <summary>An inactive avatar (RawImage) with the name (TMP_Text) under it, copied once per contributor.</summary>
        public RectTransform personTemplate;
        /// <summary>From one person's middle to the next one's, across and down.</summary>
        public Vector2 personStep = new Vector2(360, 300);
        [Min(1)] public int perRow = 5;
        [Min(0)] public float fadeSeconds = 1.2f;
        public AudioSource voice;
        public AudioClip announce;
        /// <summary>When the call starts, from the scene's start.</summary>
        [Min(0)] public float announceSeconds = 0.4f;

        public bool HasLeft { get; private set; }

        SceneSwitcher switcher;
        OnlineManager online;
        CancellationTokenSource cancel;
        Task work;
        double startedAt;
        bool announced;
        readonly List<Texture2D> avatars = new List<Texture2D>();

        /// <summary>The people in a contributors file; none for a missing or empty one.</summary>
        public static IReadOnlyList<Contributor> ReadContributors(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return Array.Empty<Contributor>();
            return JsonUtility.FromJson<ContributorList>(json)?.contributors ?? Array.Empty<Contributor>();
        }

        /// <summary>
        /// Where person `index` of `count` stands, from the middle of the block: rows of `perRow`, each
        /// row centered, the rows centered top to bottom.
        /// </summary>
        public static Vector2 PersonPosition(int index, int count, int perRow, Vector2 step)
        {
            int row = index / perRow, rows = (count + perRow - 1) / perRow;
            int inRow = Mathf.Min(perRow, count - row * perRow);
            return new Vector2((index % perRow - (inRow - 1) / 2f) * step.x, ((rows - 1) / 2f - row) * step.y);
        }

        /// <summary>
        /// An avatar as a round texture: the image decoded, everything outside the inscribed circle
        /// made transparent with a one-pixel soft edge. The caller destroys it.
        /// </summary>
        public static Texture2D RoundAvatar(string base64)
        {
            if (string.IsNullOrEmpty(base64)) return null;
            // LoadImage picks the format itself, one without alpha for a JPEG: the round picture is a texture of its own.
            var decoded = new Texture2D(2, 2);
            try
            {
                if (!decoded.LoadImage(Convert.FromBase64String(base64), false)) return null;
                var pixels = decoded.GetPixels32();
                ClearOutsideCircle(pixels, decoded.width, decoded.height);
                var round = new Texture2D(decoded.width, decoded.height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                round.SetPixels32(pixels);
                round.Apply(false, true);
                return round;
            }
            finally { Object.DestroyImmediate(decoded); }
        }

        /// <summary>
        /// Makes the pixels (rows bottom to top) outside the circle inscribed in the picture
        /// transparent, with a one-pixel soft edge.
        /// </summary>
        public static void ClearOutsideCircle(Color32[] pixels, int width, int height)
        {
            float radius = Mathf.Min(width, height) / 2f, cx = width / 2f, cy = height / 2f;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float inside = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy));
                    ref var pixel = ref pixels[y * width + x];
                    pixel.a = (byte)(pixel.a * inside);
                }
        }

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            online = OnlineManager.EnsureInstance();
            foreach (var page in pages) page.group.alpha = 0;
            progress.text = "";
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
                    UiFonts.Pin(text);
            ShowContributors(ReadContributors(contributors != null ? contributors.text : null));
            // Only stops the startup requests when the scene goes away some other way (quitting).
            cancel = new CancellationTokenSource();
        }

        void ShowContributors(IReadOnlyList<Contributor> list)
        {
            personTemplate.gameObject.SetActive(false);
            for (int i = 0; i < list.Count; i++)
            {
                var person = Instantiate(personTemplate, people);
                person.name = list[i].login;
                person.anchoredPosition = PersonPosition(i, list.Count, perRow, personStep);
                var label = person.GetComponentInChildren<TMP_Text>(true);
                UiFonts.Pin(label);
                label.text = list[i].name;
                var avatar = RoundAvatar(list[i].avatar);
                if (avatar != null) avatars.Add(avatar);
                var image = person.GetComponentInChildren<RawImage>(true);
                image.texture = avatar;
                image.enabled = avatar != null;
                person.gameObject.SetActive(true);
            }
        }

        void Start()
        {
            startedAt = GameTimeline.FrameTime;
            voice.SetAudioGroup(AudioGroup.Voice);
            voice.PrepareAudioTracks(announce);
            work = online.StartUpAsync(cancel.Token);
            // The first Don is the login panel's, in the moment a player strikes the drum on Entry.
            if (Chara.DonStage.Enabled) Chara.DonLibrary.ReadMotionsAhead();
        }

        void OnDestroy()
        {
            cancel?.Cancel();
            cancel?.Dispose();
            foreach (var avatar in avatars) Destroy(avatar);
            avatars.Clear();
        }

        void Update()
        {
            if (HasLeft || work == null) return;
            double elapsed = GameTimeline.FrameTime - startedAt, start = 0;
            for (int i = 0; i < pages.Length; i++)
            {
                double next = start + pages[i].seconds;
                pages[i].group.alpha = Fade(elapsed - start) * (i == pages.Length - 1 ? 1 : 1 - Fade(elapsed - next));
                start = next;
            }
            if (!announced && elapsed >= announceSeconds)
            {
                announced = true;
                voice.clip = announce;
                voice.PlayAudio();
            }
            if (!work.IsCompleted)
            {
                progress.text = online.Activity;
                return;
            }
            progress.text = "";
            if (elapsed < start) return;
            HasLeft = true;
            switcher.SwitchScene(SceneSwitcher.EntryScene);
        }

        /// <summary>0 before the fade starts, rising to 1 over fadeSeconds.</summary>
        float Fade(double sinceStart) =>
            sinceStart <= 0 ? 0 : fadeSeconds <= 0 ? 1 : Mathf.Clamp01((float)(sinceStart / fadeSeconds));
    }
}
