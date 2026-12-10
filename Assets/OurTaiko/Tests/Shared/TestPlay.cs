using System.Collections;
using UnityEngine.SceneManagement;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Opens the play scene for a song the way a scene opened directly does: no rainbow curtain and
    /// no SongLoadingScene, which take about 2.5 s each time. SongLoadingCurtainTests and the flows
    /// that start from the song select cover that route; a test about the play scene itself opens it
    /// here, with the same request as SceneSwitcher.Play.
    /// </summary>
    public static class TestPlay
    {
        public static IEnumerator Open(SongDefinition song, bool autoPlay = false) => Open(new PlayRequest(song, autoPlay: autoPlay));

        public static IEnumerator Open(SongDefinition song, string course, bool autoPlay) => Open(new PlayRequest(song, course, autoPlay));

        /// <summary>Both seats' course and オート, 1P's first.</summary>
        public static IEnumerator Open(SongDefinition song, SeatPlay first, SeatPlay second) => Open(new PlayRequest(song, new[] { first, second }));

        public static IEnumerator Open(PlayRequest request)
        {
            var switcher = SceneSwitcher.EnsureInstance();
            switcher.Select(request);
            yield return SceneManager.LoadSceneAsync(switcher.SelectedPlayScene);
            yield return null;
        }

        /// <summary>
        /// Practice: starts the next attempt from where the paused lane was moved to, as the menu's
        /// Start Practice does. Moving the lane (PracticeMode.MoveMeasure) only previews; the attempt,
        /// and the score and effects of the last one, are reset once the drawer has slid away, which
        /// this waits for: the attempt is a new session.
        /// </summary>
        public static IEnumerator StartPracticeAttempt(PlayScene play)
        {
            var last = play.Session;
            play.Practice.StartAttempt();
            yield return Waits.Until(() => play.Session != last, "Practice did not start the attempt.");
        }
    }
}
