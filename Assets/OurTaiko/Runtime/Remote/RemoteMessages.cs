using System;
using OurTaiko.Remote.Proto;

namespace OurTaiko.Remote
{
    /// <summary>The messages of duo.proto, on a line that is asked the time every second.</summary>
    sealed class RemoteMessages : LiveMessages<ClientMessage, ServerMessage>
    {
        public static readonly RemoteMessages Shared = new RemoteMessages();

        public override string Tag => "Remote";
        public override double PingSeconds => 1;
        public override int FastPings => 8;
        /// <summary>
        /// With a ping every second a line that is silent this long is dead. HTTP/2's own keep-alive would
        /// take up to 30 s to say so, twice as long as the server keeps a place.
        /// </summary>
        public override double SilenceSeconds => 6;

        public override ClientMessage Ping(uint id) => new ClientMessage { Clock = new ClockPing { Id = id } };
        public override bool IsPing(ClientMessage message, out uint id)
        {
            id = message.Clock?.Id ?? 0;
            return message.KindCase == ClientMessage.KindOneofCase.Clock;
        }
        public override bool IsPong(ServerMessage message, out uint id, out double serverMs)
        {
            (id, serverMs) = (message.Clock?.Id ?? 0, message.Clock?.ServerMs ?? 0);
            return message.KindCase == ServerMessage.KindOneofCase.Clock;
        }
        public override Exception Lost(Exception inner) => new RemoteException("CONNECTION_LOST", inner);
    }
}
