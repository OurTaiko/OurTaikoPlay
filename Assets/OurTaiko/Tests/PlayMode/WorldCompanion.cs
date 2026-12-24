using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OurTaiko.Online;
using OurTaiko.Remote;
using OurTaiko.Remote.Proto;
using OurTaiko.World;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Another player of world mode beside the game under test: a game without a picture. It signs in with an account
    /// of its own, downloads the songs from the site, judges its own play and sends its own scores there, all by the
    /// game's code. Its owner has to Update it.
    /// </summary>
    sealed class WorldCompanion : IDisposable
    {
        /// <summary>Seconds of a play before song time 0, as this player's game needs them.</summary>
        const double LeadSeconds = 3;

        public OnlineClient Client { get; private set; }
        public WorldSession Hall { get; private set; }
        public RemoteSession Seat { get; private set; }
        public LocalWire Wire { get; private set; }
        public readonly List<string> Events = new List<string>();

        /// <summary>The chart this player picks when it is their turn to; null: they let the time pass.</summary>
        public string Pick;
        public string Course = "Oni";
        public RandomMode Random = RandomMode.Off;
        /// <summary>Asks for another song after each.</summary>
        public bool PlaysOn;

        /// <summary>The song being played, or played last: its chart time 0 (GameTimeline.AudioNow), the strikes, and what it came to.</summary>
        public double ZeroAt { get; private set; } = double.NaN;
        public string MatchId { get; private set; }
        public PlayRecord Record { get; private set; }
        public PlayResult Result { get; private set; }
        public int SongsDone { get; private set; }

        string userId;
        RemoteMatch match;
        PlaySession session;
        List<(double Ms, int Type)> plan;
        int struck;
        bool answered, submitted, saidAgain, picked;
        Task loading;

        OnlineEndpoint Site => Client.Endpoints[0];
        OnlineChart Chart(string id) => Client.Charts.First(chart => chart.Id == id);

        /// <summary>Signs in at the account center and goes into the hall.</summary>
        public static async Task<WorldCompanion> ComeAsync(string site, string center, string username, string password)
        {
            var player = new WorldCompanion { Client = new OnlineClient(Path.Combine(Application.temporaryCachePath, "companion-" + username)) };
            var client = player.Client;
            client.Add(new ServerConfig { name = "Fanmade", baseUrl = "https://fanmade.example", api = site + "/api/v2/sources/fanmade", site = site });
            foreach (var failure in await client.LoadSiteAsync(client.Endpoints)) if (failure != null) throw failure;
            var accounts = new AccountCenter(center);
            var account = await accounts.LoginAsync(username, password, "World companion");
            string service = player.Site.SsoService, token = await accounts.TradeAsync(account.Token, service);
            await client.UseAccountAsync(player.Site, 0, token, account.UserId, account.Nickname, cancel => accounts.TradeAsync(account.Token, service, cancel));
            player.userId = account.UserId;
            player.Hall = new WorldSession(new WorldServices
            {
                Find = async cancel =>
                {
                    string url = (string)Newtonsoft.Json.Linq.JObject.Parse(await player.Site.SiteRequestAsync("/api/v2/game/world", cancel))["url"];
                    player.Wire = new LocalWire(url);
                    return new WorldPlace { Url = player.Wire.Url };
                },
                GameSession = (_, _) => Task.FromResult(token),
                Blocked = _ => Task.FromResult(Enumerable.Empty<string>()),
            });
            player.Hall.Noticed += notice => player.Events.Add(notice.Code);
            player.Hall.SeatGiven += player.Sit;
            return player;
        }

        public string UserId => userId;
        public bool IsPlaying => match != null && !double.IsNaN(ZeroAt) && Result == null;

        void Sit(OurTaiko.World.Proto.SeatTicket ticket)
        {
            Seat?.Dispose();
            Seat = new RemoteSession(Hall.SeatServices, new Join { SeatTicket = ticket.Ticket });
            Seat.Noticed += notice => Events.Add("seat " + notice.Code);
            Seat.LoadBegan += begun =>
            {
                match = begun;
                (session, plan, Record, Result, MatchId, ZeroAt) = (null, null, null, null, null, double.NaN);
                (struck, answered, submitted) = (0, false, false);
                loading = LoadAsync(begun, Seat.Room.Song.ChartId);
            };
            picked = false;
        }

        async Task LoadAsync(RemoteMatch round, string chartId)
        {
            var chart = Chart(chartId);
            var (tja, _, prepared) = await Client.PrepareAsync(chart);
            var own = round.Seats[round.LocalSeat];
            var notes = TjaParser.Parse(tja, own.Course, own.Side);
            ChartModifiers.Apply(notes, RemoteMode.OptionsOf(own), new System.Random());
            round.Link.Prepared(prepared.AudioHash, ChartModifiers.FlippedIn(notes).ToList());
            var digests = new string[2];
            digests[round.LocalSeat] = ChartDigest.Of(notes);
            if (!round.IsAlone)
            {
                while (round.Link.PartnerFlipped == null) { if (round.Link.Abandoned) return; await Task.Yield(); }
                var theirs = round.Seats[round.PartnerSeat];
                var other = TjaParser.Parse(tja, theirs.Course, theirs.Side);
                ChartModifiers.Apply(other, theirs.Options);
                digests[round.PartnerSeat] = ChartDigest.Of(other);
            }
            if (round != match) return;
            session = new PlaySession(notes);
            Kusudama.Separate(session);
            Record = new PlayRecord();
            Record.SetOptions(RemoteMode.OptionsOf(own), notes);
            plan = Strikes(notes);
            round.Link.Loaded(digests[0], digests[1], LeadSeconds);
        }

        /// <summary>Not quite in time: most are 良, some 可, and every 23rd note is missed.</summary>
        static List<(double Ms, int Type)> Strikes(TaikoChart chart)
        {
            var strikes = new List<(double Ms, int Type)>();
            int number = 0;
            foreach (var note in chart.Notes)
            {
                number++;
                bool ka = note.Kind is NoteKind.Ka or NoteKind.BigKa, right = number % 2 == 0;
                if (note.IsLong) { for (double at = note.Time; at < note.EndTime; at += 0.07) strikes.Add((at * 1000, PlayRecord.TypeOf(false, right = !right))); }
                else if (number % 23 != 0) strikes.Add((note.Time * 1000 + (number % 9 == 0 ? 45 : number % 5 * 4 - 8), PlayRecord.TypeOf(ka, right)));
            }
            strikes.Sort((a, b) => a.Ms.CompareTo(b.Ms));
            return strikes;
        }

        /// <summary>A frame: the hall, the seat, and what this player does there.</summary>
        public void Update()
        {
            Hall.Update();
            Client.Update();
            if (Seat == null) return;
            Seat.Update();
            if (loading is { IsFaulted: true }) throw new InvalidOperationException("The companion could not load the song.", loading.Exception.GetBaseException());
            if (Seat.Status != RemoteStatus.Connected) { Play(); return; }
            switch (Seat.Phase)
            {
                case Phase.Select:
                    saidAgain = false;
                    if (Seat.IsChooser && Pick != null && !picked) { picked = true; Seat.PickSong("fanmade", Pick); }
                    break;
                case Phase.Setup:
                    picked = false;
                    if (Seat.Me is { Ready: false })
                    {
                        var setup = Seat.SetupFor(Chart(Seat.Room.Song.ChartId), (int)SongInfo.DifficultyOf(Course).Value, new PlayOptions { random = Random });
                        Seat.SetSetup(setup, true);
                    }
                    break;
                case Phase.Result:
                    if (PlaysOn && Result != null && !saidAgain) { saidAgain = true; Seat.Again(true); }
                    break;
            }
            Play();
        }

        void Play()
        {
            if (plan == null || match.Link.Abandoned || Result != null) return;
            if (match.Link.SongZeroAt is not double zero) return;
            if (!answered) { answered = true; ZeroAt = zero; match.Link.AnswerStart(zero - Hall.Now >= 1); }
            double now = Hall.Now - zero, end = SongEnd.Of(session.Chart);
            if (now < -1) return;
            double until = Math.Min(now, end);
            for (; struck < plan.Count && plan[struck].Ms / 1000 <= until; struck++)
            {
                Record.Inputs.Add(plan[struck]);
                session.Hit(PlayRecord.IsKa(plan[struck].Type), plan[struck].Ms / 1000);
            }
            session.Advance(until, false);
            match.Link.Report(Record.Inputs, until * 1000);
            if (now < end) return;
            Result = PlayResult.From(session, "", false);
            MatchId = match.Link.MatchId;
            match.Link.Finish(Result, end * 1000);
            Submit();
            SongsDone++;
        }

        /// <summary>As the result screen does (ResultScene.SaveScore).</summary>
        void Submit()
        {
            if (submitted) return;
            submitted = true;
            var score = new OnlineScore
            {
                Good = Result.Good, Ok = Result.Ok, Bad = Result.Bad, Score = Result.Score, Drumroll = Result.Rolls, MaxCombo = Result.MaxCombo,
                ClearStatus = (int)Result.StoredCrown, AdLibGood = Result.AdLibGood, AdLibOk = Result.AdLibOk, Mines = Result.Mines,
            };
            var own = match.Seats[match.LocalSeat];
            if (!Client.Submit(Chart(Seat.Room.Song.ChartId), (int)Result.Difficulty, score, Record, 0, own.Side,
                match: match.IsAlone ? null : new ScoreMatch(MatchId, match.LocalSeat + 1, remote: true)))
                throw new InvalidOperationException("The companion's score was not taken: " + Client.Status);
        }

        public bool HasUploaded => Result != null && Client.PendingCount(Site) == 0;

        public override string ToString() => userId + ": hall " + Hall.Status + " " + Hall.ClosedCode + ", seat " + Seat?.Status + " " + Seat?.Phase + " " + Seat?.ClosedCode + ", " + SongsDone + " songs, "
            + Client.Status + ", " + string.Join(",", Events);

        public void Dispose()
        {
            Seat?.Dispose();
            Hall?.Dispose();
            Wire?.Dispose();
            Client?.Dispose();
        }
    }
}
