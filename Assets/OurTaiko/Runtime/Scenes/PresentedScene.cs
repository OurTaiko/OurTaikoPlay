using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The first scene: a "Presented by OurTaiko" title card on black, in the manner of a publisher
    /// card, then the project's contributors. Meanwhile OnlineManager loads the built-in servers' song
    /// lists and what every screen shows of any player (the nameplate set, the backdrops' catalog), and
    /// the line at the bottom follows it. Nobody is signed in here: a player picks an account when they
    /// join (LoginPanel). The title card fades in and stays for `cardSeconds`, then crossfades to the
    /// contributors, which stay for at least `creditsSeconds` and until that work ends. Nothing skips
    /// it. Entry follows. As the card fades in, a voice calls the name: `announce` ("OurTaiko"), once.
    /// </summary>
    public sealed class PresentedScene : MonoBehaviour
    {
        public CanvasGroup card, credits;
        public TMP_Text progress, names;
        /// <summary>One contributor per line; blank lines and lines starting with '#' are left out.</summary>
        public TextAsset contributors;
        [Min(0)] public float fadeSeconds = 1.2f, cardSeconds = 3.5f, creditsSeconds = 4f;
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

        /// <summary>The names in a contributors text, as the `contributors` field says it is read.</summary>
        public static IReadOnlyList<string> ReadContributors(string text) =>
            (text ?? "").Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith("#"))
                .ToList();

        void Awake()
        {
            switcher = SceneSwitcher.EnsureInstance();
            online = OnlineManager.EnsureInstance();
            card.alpha = 0;
            credits.alpha = 0;
            progress.text = "";
            names.text = string.Join("\n", ReadContributors(contributors != null ? contributors.text : null));
            // Only stops the startup requests when the scene goes away some other way (quitting).
            cancel = new CancellationTokenSource();
        }

        void Start()
        {
            startedAt = GameTimeline.FrameTime;
            voice.SetAudioGroup(AudioGroup.Voice);
            voice.PrepareAudioTracks(announce);
            work = online.StartUpAsync(cancel.Token);
        }

        void OnDestroy()
        {
            cancel?.Cancel();
            cancel?.Dispose();
        }

        void Update()
        {
            if (HasLeft || work == null) return;
            double elapsed = GameTimeline.FrameTime - startedAt;
            card.alpha = elapsed < cardSeconds ? Fade(elapsed) : 1 - Fade(elapsed - cardSeconds);
            credits.alpha = Fade(elapsed - cardSeconds);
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
            if (elapsed < cardSeconds + creditsSeconds) return;
            HasLeft = true;
            switcher.SwitchScene(SceneSwitcher.EntryScene);
        }

        /// <summary>0 before the fade starts, rising to 1 over fadeSeconds.</summary>
        float Fade(double sinceStart) =>
            sinceStart <= 0 ? 0 : fadeSeconds <= 0 ? 1 : Mathf.Clamp01((float)(sinceStart / fadeSeconds));
    }
}
