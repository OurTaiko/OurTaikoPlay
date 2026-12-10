using System;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OurTaiko.Online
{
    /// <summary>
    /// The game's home on GitHub: where its pages are, and how many stars the repository has now.
    ///
    /// The count is GitHub's public API's (no sign-in; it allows 60 questions an hour from one
    /// address), so it is asked at most once every FreshFor however often a screen wants it, and one
    /// question serves everyone who asks meanwhile. A question that fails (offline, refused, an
    /// answer without a count) leaves the last known count as it is: none before the first answer.
    /// </summary>
    public static class GitHubProject
    {
        public const string Repository = "OurTaiko/OurTaikoPlay";
        public const string Url = "https://github.com/" + Repository;
        public const string IssuesUrl = Url + "/issues";
        public const string ApiUrl = "https://api.github.com/repos/" + Repository;

        public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);
        static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        /// <summary>The last count GitHub gave; null until it has given one.</summary>
        public static int? Stars { get; private set; }

        /// <summary>
        /// Asks GitHub for the repository's description (JSON), null when it does not give one.
        /// Tests answer in its place.
        /// </summary>
        public static Func<Task<string>> Ask = AskGitHub;

        static Task<int?> asking;
        static double askedAt;

        /// <summary>The count now: asks GitHub unless it was asked within FreshFor. Main thread only.</summary>
        public static Task<int?> RefreshStars()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (asking != null && (!asking.IsCompleted || now - askedAt < FreshFor.TotalSeconds)) return asking;
            askedAt = now;
            return asking = Read();
        }

        /// <summary>Forgets the count and that it was asked for (tests).</summary>
        public static void Forget()
        {
            Stars = null;
            asking = null;
        }

        static async Task<int?> Read()
        {
            try
            {
                int? stars = ParseStars(await Ask());
                if (stars.HasValue) Stars = stars;
            }
            catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException)
            {
                Log.Info("GitHub", $"The star count could not be read: {error.Message}");
            }
            return Stars;
        }

        static async Task<string> AskGitHub()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var response = await OurTaikoHttpClient.SendAsync(request, Timeout).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        /// <summary>"stargazers_count" of a repository's description; null when the text is not one.</summary>
        public static int? ParseStars(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            JToken answer;
            try { answer = JToken.Parse(json); }
            catch (JsonException) { return null; }
            if (!(answer is JObject repository) || !(repository["stargazers_count"] is JValue count) || count.Type != JTokenType.Integer) return null;
            long stars = (long)count;
            return stars >= 0 && stars <= int.MaxValue ? (int)stars : (int?)null;
        }

        /// <summary>A count as it is shown: 19, 1.2k, 34.5k, 1.2M (rounded down, so it never shows more than there are).</summary>
        public static string Abbreviate(int count)
        {
            if (count < 1000) return Math.Max(0, count).ToString(System.Globalization.CultureInfo.InvariantCulture);
            bool millions = count >= 1000000;
            double tenths = Math.Floor(count / (millions ? 100000.0 : 100.0)) / 10;
            return tenths.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + (millions ? "M" : "k");
        }
    }
}
