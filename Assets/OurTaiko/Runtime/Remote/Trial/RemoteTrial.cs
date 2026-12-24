#if UNITY_EDITOR || DEBUG
using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>
    /// Starts a trial of remote two-player play (RemoteTrialOptions). Only the Editor and development builds
    /// have it, and no screen leads to it: OurTaiko > Remote Trial in the Editor, or the environment
    /// variable OURTAIKO_REMOTE_TRIAL (the options as JSON, "{}" for the defaults) with the first scene.
    /// </summary>
    public sealed class RemoteTrial : MonoBehaviour
    {
        public const string Variable = "OURTAIKO_REMOTE_TRIAL";
        /// <summary>The trial's own chart, played to the tests' music; an Editor folder is in no build.</summary>
        public static string OwnSong => Path.Combine(Application.dataPath, "OurTaiko", "Editor", "RemoteTrial", "RemoteTrial.tja");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FromEnvironment()
        {
            string json = Environment.GetEnvironmentVariable(Variable);
            if (!string.IsNullOrWhiteSpace(json)) Begin(JsonUtility.FromJson<RemoteTrialOptions>(json));
        }

        /// <summary>Plays the trial as soon as the game takes a play; Back twice, or its result, returns to the scene it began on.</summary>
        public static void Begin(RemoteTrialOptions options)
        {
            var trial = new GameObject(nameof(RemoteTrial)).AddComponent<RemoteTrial>();
            DontDestroyOnLoad(trial.gameObject);
            trial.StartCoroutine(trial.Play(options));
        }

        IEnumerator Play(RemoteTrialOptions options)
        {
            var switcher = SceneSwitcher.EnsureInstance();
            // The title card goes on to Entry by itself.
            while (switcher.IsInputBlocked || SceneSwitcher.CurrentScene == SceneSwitcher.PresentedScene) yield return null;
            var song = Song(options);
            if (song != null) switcher.Play(PlayRequest.RemoteRound(song, Match(song, options)));
            Destroy(gameObject);
        }

        public static RemoteMatch Match(SongDefinition song, RemoteTrialOptions options)
        {
            var match = new RemoteMatch { LocalSeat = options.seat == 1 ? 1 : 0 };
            var own = PlayOptions.ForSeat(SceneSwitcher.EnsureInstance().Lead.Index());
            for (int i = 0; i < 2; i++)
            {
                match.Seats[i].Course = options.course;
                match.Seats[i].Side = options.side;
                bool local = i == match.LocalSeat;
                match.Seats[i].Options.Speed = local ? own.speed : options.partnerSpeed;
                if (!local) { match.Seats[i].Player = new PlayerInfo { name = "Trial" }; continue; }
                match.Seats[i].Options.Inverse = own.inverse;
                match.Seats[i].Options.Display = own.display;
                match.Seats[i].Options.Random = (int)own.random;
            }
            match.Link = new RemoteTrialLink(options, () =>
            {
                var chart = song.ParseBlock(options.course, options.side);
                ChartModifiers.Apply(chart, match.Seats[match.PartnerSeat].Options);
                return chart;
            });
            return match;
        }

        /// <summary>The trial's chart, read from disk as the song list reads one; null (and said in the log) when it is not there.</summary>
        public static SongDefinition Song(RemoteTrialOptions options)
        {
            string path = Path.GetFullPath(string.IsNullOrWhiteSpace(options.song) ? OwnSong : options.song);
            var chart = LocalSongScanner.Scan(Path.GetDirectoryName(path)).Songs.FirstOrDefault(c => c.FilePath == path);
            if (chart == null) { Log.Error("Remote", "No chart for the trial at " + path); return null; }
            var song = ScriptableObject.CreateInstance<SongDefinition>();
            song.name = chart.Key;
            song.chart = new TextAsset(chart.Text);
            song.audioPath = chart.AudioPath;
            song.course = options.course;
            return song;
        }
    }
}
#endif
