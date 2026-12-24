using System;
using OurTaiko.Remote;

namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        /// <summary>The hall of world mode, whose drum cabinets are played at.</summary>
        public const string WorldScene = "World.Lobby";

        (RemoteSession Session, ICabinetTurn Turn) cabinet;

        /// <summary>
        /// The turn at a cabinet the open remote session is; null for a room of remote two-player play and without a
        /// session. It stands until the session is forgotten, which is once the player is back in the hall.
        /// </summary>
        public ICabinetTurn CabinetTurn => cabinet.Session != null && cabinet.Session == RemoteSession.Current ? cabinet.Turn : null;

        /// <summary>
        /// Plays at a cabinet of the hall: song select, the setup, the play and its result, song after song, until the
        /// session closes, which leads back to the hall (RemoteDirector). Called in the hall once the session is
        /// open (RemoteSession.SeatAt) and the hall may be left; it is left as soon as the seat is taken. A seat that
        /// cannot be had leaves the player in the hall and says why.
        /// </summary>
        public void PlayAtCabinet(RemoteSession session, ICabinetTurn turn)
        {
            if (session == null || session != RemoteSession.Current) throw new ArgumentException("The seat's session is not the open one.", nameof(session));
            cabinet = (session, turn ?? throw new ArgumentNullException(nameof(turn)));
            var director = RemoteDirector.Ensure();
            director.Follow();
            director.BeginVisit();
            // It may have closed before there was a turn to speak of.
            if (session.Status == RemoteStatus.Closed) director.TurnEnded();
        }

        /// <summary>The turn is over: a play or a result still up leads to the hall.</summary>
        internal void EndCabinetTurn() => ReturnScene = WorldScene;

        /// <summary>From the cabinet back to the hall.</summary>
        internal void LeaveCabinet()
        {
            EndCabinetTurn();
            ReturnToMenu();
        }
    }
}
