using System;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Chara;
using OurTaiko.Online;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>
    /// How one partner of one room looks: the nameplate and the 3D Don their account has on the site, which anybody
    /// may read. Until each has come whole, and when it cannot be had, it is the plain one: the seat's Don, the
    /// room's nickname. Nothing waits for it. It is made for one member and dropped with them, so an answer that
    /// comes late is told to nobody, and it goes into no account, seat or file of this machine's players (only the
    /// pictures and models themselves are cached, by their hash).
    /// </summary>
    public sealed class RemotePartner : IDisposable
    {
        readonly CancellationTokenSource gone = new CancellationTokenSource();
        CancellationTokenSource running;
        bool hasPlate, hasDon;
        Phase tried = Phase.Unspecified;

        public RemotePartner(Member member, int seat)
        {
            UserId = member.UserId;
            Nickname = member.Nickname;
            Seat = seat;
            Player = Named();
            Don = DonLook.Default(seat);
        }

        public string UserId { get; }
        public string Nickname { get; }
        public int Seat { get; }
        /// <summary>The nameplate; another object once more of it is known.</summary>
        public PlayerInfo Player { get; private set; }
        public DonLook Don { get; private set; }
        /// <summary>Goes up when the plate or the Don is another.</summary>
        public int Version { get; private set; }

        PlayerInfo Named() => new PlayerInfo { name = RemoteText.Name(Nickname) };

        public bool Is(Member member, int seat) => member != null && member.UserId == UserId && member.Nickname == Nickname && seat == Seat;

        /// <summary>
        /// Asks the site for what is not here yet, once in each phase of the room: what failed is tried again as the
        /// room moves on. Called every frame the game is not playing.
        /// </summary>
        public void Fetch(Phase phase)
        {
            if (running != null || tried == phase || hasPlate && hasDon || gone.IsCancellationRequested) return;
            tried = phase;
            _ = FetchAsync(running = CancellationTokenSource.CreateLinkedTokenSource(gone.Token));
        }

        /// <summary>Stops asking: a play has begun, which shows what there was.</summary>
        public void Pause() => running?.Cancel();

        public void Dispose() => gone.Cancel();

        async Task FetchAsync(CancellationTokenSource cancel)
        {
            var online = OnlineManager.EnsureInstance();
            await Task.WhenAll(
                hasPlate ? Task.CompletedTask : Have("nameplate", cancel.Token, online.NameplateOfAsync(UserId, cancel.Token), plate =>
                {
                    var player = Named();
                    plate.WearOn(player);
                    Player = player;
                    hasPlate = true;
                }),
                hasDon ? Task.CompletedTask : Have("Don", cancel.Token, online.DonOfAsync(UserId, Seat, cancel.Token), look =>
                {
                    Don = look;
                    hasDon = true;
                }));
            running = null;
            cancel.Dispose();
        }

        async Task Have<T>(string what, CancellationToken cancel, Task<T> asked, Action<T> take)
        {
            try
            {
                var had = await asked;
                if (cancel.IsCancellationRequested) return;
                take(had);
                Version++;
            }
            catch (Exception) when (cancel.IsCancellationRequested) { }
            catch (Exception error) { Log.Warn("Remote", "The partner's " + what + " cannot be shown: " + error.Message); }
        }
    }
}
