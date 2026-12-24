using System;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;

namespace OurTaiko.Remote
{
    /// <summary>
    /// What a RemoteSession reaches the outside with. The defaults ask the site and use the leading
    /// player's account; tests give a session others, and RemoteSession.Services replaces them for the
    /// sessions the game opens.
    /// </summary>
    public sealed class RemoteServices
    {
        /// <summary>Development override of the server, e.g. http://127.0.0.1:50062 (plain h2c).</summary>
        public const string ServerEnvironmentVariable = "OURTAIKO_DUO_URL";

        /// <summary>The server's address and the version of the protocol to join with. Called on the main thread.</summary>
        public Func<CancellationToken, Task<(string Url, int Protocol)>> FindServer = FindSiteServerAsync;
        /// <summary>The game session the stream signs in with (true: trade for a new one first). Called on the main thread.</summary>
        public Func<bool, CancellationToken, Task<string>> GameSession = (renew, cancel) => SiteRooms.SessionAsync(renew, RemoteException.Of, cancel);
        /// <summary>Opens a stream to an address with a session. Called on a worker.</summary>
        public Func<string, string, CancellationToken, IRemoteStream> OpenStream = RemoteTransport.OpenGrpc;
        /// <summary>The clock everything is timed with, in seconds; called on any thread.</summary>
        public Func<double> Now = () => GameTimeline.AudioNow;

        /// <summary>The environment override, else what the site says (GET /api/v2/game/duo; SiteRooms.FindAsync's codes).</summary>
        static Task<(string Url, int Protocol)> FindSiteServerAsync(CancellationToken cancel)
        {
            string fromEnvironment = Environment.GetEnvironmentVariable(ServerEnvironmentVariable);
            return string.IsNullOrWhiteSpace(fromEnvironment)
                ? SiteRooms.FindAsync("/api/v2/game/duo", RemoteSession.Protocol, RemoteException.Of, cancel)
                : Task.FromResult((fromEnvironment.Trim().TrimEnd('/'), RemoteSession.Protocol));
        }
    }
}
