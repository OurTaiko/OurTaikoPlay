using System;
using System.Collections.Generic;
using System.Linq;

namespace OurTaiko
{
    /// <summary>
    /// One page of the 段位道場 select: ローカル (every local course), Fanmade and Database (the
    /// official courses each server lists, then the 外伝 entry that takes a course code).
    /// </summary>
    public sealed class DanSelectPage
    {
        public string Title;
        /// <summary>Null for the local page; otherwise the base URL whose courses it shows.</summary>
        public string Server;
        public readonly List<DanCourseEntry> Courses = new List<DanCourseEntry>();

        public bool IsLocal => Server == null;
        public int GaidenIndex => Courses.FindIndex(c => c.IsGaiden);
    }

    /// <summary>Builds the pages of the 段位道場 select and places the 外伝 entry and the courses its codes fetch.</summary>
    public static class DanSelectPages
    {
        public const string OnlineTitle = "Fanmade", DatabaseTitle = "Database";
        public const string GaidenId = "gaiden";
        /// <summary>box/folder 6: the green plaque.</summary>
        public const int GaidenColor = 6;

        /// <summary>
        /// The three pages: local, Fanmade and Database, the two servers' sorted by rank and ending
        /// with their 外伝 entry.
        /// </summary>
        /// <param name="local">The courses of the song library roots.</param>
        /// <param name="servers">Every connected server's courses (their Course.Server names the server).</param>
        /// <param name="standIns">
        /// The DanServerTest stand-in courses, listed unfiltered on the page of their server (Fanmade
        /// when it is none of the two).
        /// </param>
        /// <param name="localTitle">The local page's title in the player's language (DanText.LocalPageTitle).</param>
        /// <param name="gaidenTitle">The 外伝 entry's title in the player's language (DanText.GaidenTitle).</param>
        public static List<DanSelectPage> Build(IEnumerable<DanCourseEntry> local, IEnumerable<DanCourseEntry> servers,
            IEnumerable<DanCourseEntry> standIns, string fanmadeUrl, string databaseUrl, string localTitle, string gaidenTitle)
        {
            var pages = new List<DanSelectPage>
            {
                new DanSelectPage { Title = localTitle },
                new DanSelectPage { Title = OnlineTitle, Server = Trim(fanmadeUrl) },
                new DanSelectPage { Title = DatabaseTitle, Server = Trim(databaseUrl) },
            };
            pages[0].Courses.AddRange(local);
            // Only official courses are listed; the rest are reached by code. A course that did
            // not parse cannot say whether it is official and is left out.
            foreach (var entry in servers)
                if (entry.IsPlayable ? entry.Course.Official : false) PageOf(pages, entry.Course.Server).Courses.Add(entry);
            foreach (var entry in standIns) PageOf(pages, entry.Course.Server).Courses.Add(entry);
            for (int i = 1; i < pages.Count; i++)
            {
                SortByRank(pages[i].Courses);
                pages[i].Courses.Add(Gaiden(pages[i].Server, gaidenTitle));
            }
            return pages;
        }

        /// <summary>
        /// Orders a server's page. A server lists its courses newest first; the page shows them by the rank they stand for
        /// (五級 .. 達人), then those that name none, in the server's order.
        /// </summary>
        static void SortByRank(List<DanCourseEntry> courses)
        {
            var sorted = courses.OrderBy(c => c.Course.DanIndex < 0 ? int.MaxValue : c.Course.DanIndex).ToList();
            courses.Clear();
            courses.AddRange(sorted);
        }

        /// <summary>The page of a server's courses: Database's for its URL, Fanmade's for any other.</summary>
        static DanSelectPage PageOf(List<DanSelectPage> pages, string server)
        {
            string url = Trim(server);
            return string.Equals(url, pages[2].Server, StringComparison.OrdinalIgnoreCase) ? pages[2] : pages[1];
        }

        static string Trim(string url) => (url ?? "").Trim().TrimEnd('/');

        /// <summary>
        /// The 外伝 entry of a server's page: a course in name only, its Path the address a code's
        /// course is fetched from.
        /// </summary>
        public static DanCourseEntry Gaiden(string server, string title)
        {
            var course = new DanCourse { Id = GaidenId, Server = Trim(server), Color = GaidenColor };
            course.Titles[""] = title;
            return new DanCourseEntry { Course = course, Path = Trim(server) + "/api/v2/game/dans/{code}", IsGaiden = true };
        }

        /// <summary>
        /// A course a code fetched joins its page before the 外伝 entry, or replaces the listed one
        /// with its id. Returns its index.
        /// </summary>
        public static int Insert(DanSelectPage page, DanCourseEntry entry)
        {
            int existing = page.Courses.FindIndex(c => !c.IsGaiden && c.Course.Id == entry.Course.Id);
            if (existing >= 0) { page.Courses[existing] = entry; return existing; }
            int at = page.GaidenIndex;
            if (at < 0) at = page.Courses.Count;
            page.Courses.Insert(at, entry);
            return at;
        }

        /// <summary>A code as typed: six capital letters or digits, or null.</summary>
        public static string CleanCode(string typed)
        {
            string code = new string((typed ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            return code.Length == 6 && code.All(c => c < 128) ? code : null;
        }
    }
}
