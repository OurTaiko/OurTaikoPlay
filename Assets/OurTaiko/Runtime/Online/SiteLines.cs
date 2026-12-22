using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace OurTaiko.Online
{
    /// <summary>
    /// The two addresses the site answers at. It is one site, database and sign-in: the one in
    /// mainland China passes everything to the other (OurTaikoNet's deploy/mainland-proxy.conf).
    /// What the game keeps of the site is therefore kept under ServerConfig.Site whichever is
    /// used, and Address is the one place a request to the site gets the address it is sent to.
    /// Public files are not part of this: the site names their root by where the player is
    /// (Distribution). Nor is the account center, which has one address.
    /// </summary>
    public static class SiteLines
    {
        public const string MainlandSite = "https://otnet.sakura-bot.cn";

        /// <summary>
        /// How long the line the site's answer calls for may take to answer too, after the other
        /// one has. It is only waited for when the slower line is the wanted one.
        /// </summary>
        static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

        static volatile bool mainland;
        /// <summary>Counts the choices, so that one overtaken by a later one changes nothing.</summary>
        static int choice;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { mainland = false; choice = 0; Changed = null; }

        /// <summary>The line requests are sent on: Origin or MainlandChina, never Automatic.</summary>
        public static ServerLine Current => mainland ? ServerLine.MainlandChina : ServerLine.Origin;

        /// <summary>Requests are sent on another line than before. Raised where the choice was made.</summary>
        public static event Action Changed;

        /// <summary>
        /// Where a request for `url` is sent: on the current line when it is one of the site's
        /// (ServerConfig.Site), else as it is.
        /// </summary>
        public static string Address(string url)
        {
            const string site = ServerConfig.Site;
            if (!mainland || url == null || !url.StartsWith(site, StringComparison.Ordinal)) return url;
            return url.Length == site.Length || url[site.Length] == '/' ? MainlandSite + url.Substring(site.Length) : url;
        }

        /// <summary>
        /// Uses the line the player set; for Automatic, the one the site's answers call for
        /// (PickAsync), whose answer also says where public files come from. When neither line
        /// answers, the current one stays. Call it on the main thread.
        /// </summary>
        public static async Task ChooseAsync(ServerLine setting, CancellationToken cancel = default)
        {
            int mine = ++choice;
            if (setting != ServerLine.Automatic) { Use(setting); return; }
            var (line, root) = await PickAsync(ServerConfig.Site, MainlandSite, Patience, cancel);
            if (mine != choice || cancel.IsCancellationRequested) return;
            if (root == null) { Log.Warn("Online", "No server line answered; staying on " + Current); return; }
            Use(line);
            Distribution.Use(ServerConfig.Site, root);
        }

        static void Use(ServerLine line)
        {
            bool next = line == ServerLine.MainlandChina;
            if (mainland == next) return;
            mainland = next;
            // The root is asked again on the new line: the other may not have answered.
            Distribution.Forget(ServerConfig.Site);
            Log.Info("Online", "Server line: " + line);
            Changed?.Invoke();
        }

        /// <summary>
        /// Asks both addresses at once where the player is (Distribution.AnswerAsync): a player in
        /// mainland China ("mirror") gets the mainland line and any other the origin, or the other
        /// line when that one does not answer. Both are asked because the one that can be reached
        /// is not known before.
        /// </summary>
        /// <returns>The line and its answer; the answer is null when neither line gave one.</returns>
        public static async Task<(ServerLine Line, FileRoot Root)> PickAsync(string origin, string mainland, TimeSpan patience, CancellationToken cancel = default)
        {
            var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            try
            {
                var fromOrigin = TryAsync(origin, stop.Token);
                var fromMainland = TryAsync(mainland, stop.Token);
                var first = await Task.WhenAny(fromOrigin, fromMainland);
                if (await first == null) first = first == fromOrigin ? fromMainland : fromOrigin;
                var answer = await first;
                if (answer == null) return (ServerLine.Origin, null);
                var wanted = answer.Mirror ? fromMainland : fromOrigin;
                if (wanted != first)
                {
                    await Task.WhenAny(wanted, Task.Delay(patience, stop.Token));
                    if (wanted.IsCompleted && await wanted is FileRoot better) { first = wanted; answer = better; }
                }
                return (first == fromMainland ? ServerLine.MainlandChina : ServerLine.Origin, answer);
            }
            // The line not waited for need not go on.
            finally { stop.Cancel(); }
        }

        static async Task<FileRoot> TryAsync(string address, CancellationToken cancel)
        {
            try { return await Distribution.AnswerAsync(address, cancel); }
            catch (Exception error)
            {
                if (!cancel.IsCancellationRequested) Log.Info("Online", new Uri(address).Authority + " did not answer: " + error.Message);
                return null;
            }
        }
    }
}
