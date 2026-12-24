using System;
using OurTaiko.Remote;
using OurTaiko.World.Proto;

namespace OurTaiko.World
{
    /// <summary>
    /// The player's turn at a cabinet, as the hall last described that cabinet: its times go on while the hall's
    /// connection is lost, and what else it says stays.
    /// </summary>
    sealed class CabinetTurn : ICabinetTurn
    {
        readonly WorldSession session;
        Cabinet last;

        public CabinetTurn(WorldSession session, uint cabinetId) { this.session = session; CabinetId = cabinetId; }

        public uint CabinetId { get; }
        /// <summary>The cabinet; what is not known of one is as of an idle one.</summary>
        Cabinet Cabinet => last = session.Cabinet(CabinetId) ?? last ?? new Cabinet { Id = CabinetId };

        public double RemainingMs => session.RemainingMs(Cabinet);
        public int SongsThisTurn => (int)Cabinet.SongsThisTurn;
        public int SongsPerTurn => (int)Cabinet.SongsPerTurn;
        public bool MayPlayAgain => !session.IsDraining && (SongsPerTurn == 0 || SongsThisTurn < SongsPerTurn);
    }
}
