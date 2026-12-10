using System;

namespace OurTaiko.Battle
{
    /// <summary>
    /// What beating a boss for the first time gives, shown in a window on the result board
    /// (battle_result.lua's prize): a song, a costume or a title, by name.
    /// </summary>
    public sealed class BattlePrize
    {
        public const string Song = "song", Costume = "costume", Title = "title";
        public readonly string Kind, Name;

        public BattlePrize(string kind, string name)
        {
            if (kind != Song && kind != Costume && kind != Title) throw new ArgumentException("A song, a costume or a title", nameof(kind));
            Kind = kind;
            Name = name ?? "";
        }
    }

    /// <summary>
    /// A boss's first defeat waiting to hear what it gave. The game settles a battle by itself, but
    /// prizes are the site's to give (OurTaikoNet's reward rules, asked by Online.BossPrizes), and
    /// its word comes some time after the song: whoever asked gives the prize here when it comes
    /// (Give), and the result board, at the moment its window would open, either shows what is here
    /// (Shown) or goes on without one (Close). A prize that comes after that is not the board's any
    /// more: the one who asked hears of it (closed) and it is shown as any other reward.
    /// </summary>
    public sealed class BattlePrizeClaim
    {
        readonly Action shown, closed;
        bool done;
        /// <summary>What the boss gave, null while nothing has come.</summary>
        public BattlePrize Prize { get; private set; }

        public BattlePrizeClaim(Action shown = null, Action closed = null)
        {
            this.shown = shown;
            this.closed = closed;
        }

        /// <summary>Whether a prize may still be given: none has come, and the board has not gone on.</summary>
        public bool Waits => !done && Prize == null;

        /// <summary>The site's word came: the prize is kept while one may still be given (Waits).</summary>
        public void Give(BattlePrize prize)
        {
            if (Waits) Prize = prize;
        }

        /// <summary>The board showed the prize in its window.</summary>
        public void Shown()
        {
            if (done || Prize == null) return;
            done = true;
            shown?.Invoke();
        }

        /// <summary>The board goes on without showing a prize, or the player left it before the window.</summary>
        public void Close()
        {
            if (done) return;
            done = true;
            closed?.Invoke();
        }
    }
}
