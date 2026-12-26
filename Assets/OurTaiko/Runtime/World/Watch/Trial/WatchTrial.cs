#if UNITY_EDITOR || DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World.Proto;
using UnityEngine;

namespace OurTaiko.World.Trial
{
    /// <summary>
    /// Cabinets to watch without a server or a hall: one played alone, one by two of whom one is cut off for a
    /// while, an empty one and one that shows a result, side by side. A click on a picture watches that one closely (its
    /// music alone, 1920x1080, 60 frames), another click goes back to hearing them all. OurTaiko > World > Watch Trial in the Editor.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class WatchTrial : MonoBehaviour, IWatchSource
    {
        static readonly Vector2Int Near = new Vector2Int(1280, 720), Close = new Vector2Int(1920, 1080);

        /// <summary>One cabinet: its screen, and the play that is fed to it.</summary>
        public sealed class Table
        {
            public CabinetScreen Screen;
            public Cabinet Cabinet;
            public WatchTrialFeed Feed;
        }

        public IReadOnlyList<Table> Tables => tables;
        readonly List<Table> tables = new List<Table>();
        IWatchSource before;
        SongDefinition song;
        Table close;

        static double NowMs => GameTimeline.FrameTime * 1000;

        /// <summary>The trial with no cabinets yet, on a song of this computer (RemoteTrial.Song).</summary>
        public static WatchTrial Open(SongDefinition song)
        {
            var trial = new GameObject(nameof(WatchTrial)).AddComponent<WatchTrial>();
            trial.song = song;
            trial.before = CabinetScreen.Source;
            CabinetScreen.Source = trial;
            return trial;
        }

        /// <summary>The four cabinets of the class comment.</summary>
        public static void Begin(RemoteTrialOptions options)
        {
            var trial = Open(RemoteTrial.Song(options));
            trial.Play(1, new RemoteTrialOptions { seed = 3 }, null);
            trial.Play(2, new RemoteTrialOptions { seed = 1 }, new RemoteTrialOptions { seed = 4, stallAt = 8, stallSeconds = 6 });
            trial.Card(3, CabinetState.Idle, 0);
            trial.Card(4, CabinetState.Result, 2);
        }

        /// <summary>A cabinet with a play that begins in a few seconds, watched from near.</summary>
        /// <param name="first">1P's connection and strikes; `second` null: 1P plays alone.</param>
        /// <param name="joinSeconds">When the watcher comes, from now.</param>
        public Table Play(uint id, RemoteTrialOptions first, RemoteTrialOptions second, double leadSeconds = 3, double joinSeconds = 0)
        {
            var lines = new[] { first, second };
            var room = RoomOf(id, lines.Count(line => line != null));
            var charts = lines.Select((line, seat) => line == null ? null : ChartOf(room.Members[seat])).ToArray();
            double start = NowMs + leadSeconds * 1000;
            var table = Add(new Cabinet { Id = id, State = CabinetState.Playing, Room = room });
            table.Feed = new WatchTrialFeed(room, charts, lines, start, joinMs: NowMs + joinSeconds * 1000);
            table.Screen.Watch(table.Feed.Play, Near, 30);
            return table;
        }

        /// <summary>A cabinet nobody is near: only its card.</summary>
        public Table Card(uint id, CabinetState state, int players)
        {
            var cabinet = new Cabinet { Id = id, State = state };
            if (players > 0) cabinet.Room = RoomOf(id, players);
            if (state == CabinetState.Result)
                foreach (var member in cabinet.Room.Members)
                    cabinet.Stats.Add(new SeatStats
                    {
                        Seat = member.Seat,
                        Stats = new PlayStats { Score = member.Seat == Seat._1P ? 987650 : 612340, Good = 321, Ok = 12, Bad = member.Seat == Seat._1P ? 0 : 58, MaxCombo = 333, Rolls = 71,
                            Cleared = member.Seat == Seat._1P, Crown = member.Seat == Seat._1P ? 2 : 0 },
                    });
            return Add(cabinet);
        }

        Table Add(Cabinet cabinet)
        {
            var table = new Table { Screen = CabinetScreen.Create(null), Cabinet = cabinet };
            table.Screen.transform.SetParent(transform, false);
            table.Screen.ShowCard(cabinet);
            tables.Add(table);
            return table;
        }

        Room RoomOf(uint id, int players)
        {
            var info = song.ReadDisplayInfo();
            var room = new Room { MatchId = "trial-" + id, StageSeed = id, Phase = Phase.Playing, Song = new Song { Source = "trial", ChartId = "trial", Title = info.Title, Subtitle = info.Subtitle } };
            for (int seat = 0; seat < players; seat++)
                room.Members.Add(new Member
                {
                    Seat = seat == 0 ? Seat._1P : Seat._2P, UserId = "trial-" + seat, Nickname = seat == 0 ? "どんちゃん" : "Katsu", Connected = true,
                    Setup = new Setup { Course = "Oni", Side = "single", DifficultyId = 1, Level = info.Courses().Select(course => course.Level).DefaultIfEmpty(0).Last(), Speed = PlayOptions.DefaultSpeed },
                });
            return room;
        }

        TaikoChart ChartOf(Member member)
        {
            var agreed = RemoteSeat.Of(member);
            var chart = song.ParseBlock(agreed.Course, agreed.Side);
            ChartModifiers.Apply(chart, agreed.Options);
            return chart;
        }

        SongDefinition IWatchSource.Find(Song named) => song;
        Task<string> IWatchSource.LoadAsync(Song named, CancellationToken cancel) => Task.FromResult(song.chart.text);
        Task<SongAudio> IWatchSource.OpenMusicAsync(Song named, double from, CancellationToken cancel)
            => Task.FromResult(string.IsNullOrEmpty(song.audioPath) ? null : new SongAudio { Path = song.audioPath });
        void IWatchSource.Dress(RemotePartner partner, Phase phase) { }

        /// <summary>Watches a cabinet closely, or with null all of them from near again.</summary>
        public void Watch(Table table)
        {
            close = table;
            foreach (var one in tables)
            {
                one.Screen.Hearing = one == table ? WatchHearing.Focus : table == null ? WatchHearing.Nearby : WatchHearing.Nothing;
                if (one.Feed != null) one.Screen.Watch(one.Feed.Play, one == table ? Close : Near, one == table ? 60 : 30);
            }
        }

        void Update()
        {
            foreach (var table in tables) table.Feed?.Run(NowMs);
        }

        void OnGUI()
        {
            if (close != null)
            {
                Picture(close, new Rect(0, 0, Screen.width, Screen.height), null);
                return;
            }
            for (int i = 0; i < tables.Count; i++)
                Picture(tables[i], new Rect(i % 2 * Screen.width / 2f, i / 2 * Screen.height / 2f, Screen.width / 2f, Screen.height / 2f), tables[i]);
        }

        void Picture(Table table, Rect at, Table next)
        {
            if (table.Screen.Texture != null) GUI.DrawTexture(at, table.Screen.Texture, ScaleMode.ScaleToFit, false);
            if (GUI.Button(at, GUIContent.none, GUIStyle.none)) Watch(next);
        }

        void OnDestroy() => CabinetScreen.Source = before;
    }
}
#endif
