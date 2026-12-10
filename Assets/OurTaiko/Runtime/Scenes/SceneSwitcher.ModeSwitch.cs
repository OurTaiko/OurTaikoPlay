using UnityEngine;

namespace OurTaiko
{
    /// <remarks>
    /// The play scenes' switch between normal play and practice (PlayScene.ModeSwitch.cs): a new
    /// single-player scene for the same song, with where normal play left off handed to practice once.
    /// </remarks>
    public sealed partial class SceneSwitcher
    {
        /// <summary>
        /// The selected request's hand-over (PlayRequest.PracticeEntry), until practice takes it: a
        /// restart and any other request start normally.
        /// </summary>
        (double Position, BranchRoute Branch)? practiceEntry;

        /// <summary>
        /// Switches normal play to practice of the same song.
        /// Practice opens at the measure normal play left off, on the route the lane showed there.
        /// </summary>
        public bool SwitchToPractice(double position, BranchRoute branch) => SwitchPlayMode(true, position, branch);
        /// <summary>Switches practice to normal play of the same song. Normal play always starts over.</summary>
        public bool SwitchToNormalPlay() => SwitchPlayMode(false, null, BranchRoute.Normal);

        /// <summary>
        /// Reloads the selected song in the other single-player scene; false when it cannot switch.
        /// Loaded like Play() (SongLoadingScene parses and decodes under the curtain), for the same song
        /// and course. Only from Play.Single or Play.Practice: Play.Double (two players, or a ghost
        /// battle) never switches, as a single-player scene would drop its second lane.
        /// </summary>
        bool SwitchPlayMode(bool practice, double? entryPosition, BranchRoute entryBranch)
        {
            if (IsInputBlocked || Request?.Song == null || PracticeMode == practice
                || (CurrentScene != GameScene && CurrentScene != PracticeScene)
                || !Application.CanStreamedLevelBeLoaded(practice ? PracticeScene : GameScene)) return false;
            PracticeMode = practice;
            Select(Request.ForModeSwitch(entryPosition, entryBranch));
            ResetPendingPlay();
            InputManager.DropDelayed();
            LoadSelectedPlay();
            return true;
        }

        /// <summary>
        /// Takes the hand-over from normal play, once: where practice opens and on which route.
        /// Only the incoming practice scene consumes this; another song must start normally.
        /// </summary>
        /// <returns>False when there is none: practice starts normally.</returns>
        public bool TakePracticeEntry(out double position, out BranchRoute branch)
        {
            position = practiceEntry?.Position ?? 0;
            branch = practiceEntry?.Branch ?? BranchRoute.Normal;
            bool pending = PracticeMode && practiceEntry.HasValue;
            practiceEntry = null;
            return pending;
        }
    }
}
