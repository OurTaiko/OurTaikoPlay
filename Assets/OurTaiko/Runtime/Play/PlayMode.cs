using System.Collections;

namespace OurTaiko
{
    /// <summary>
    /// How one kind of play changes PlayScene's flow. PlayScene runs the normal play and asks its mode at
    /// each hook below; a hook that returns true has taken the action over. PlayMode.Normal changes
    /// nothing. A mode is chosen once per scene (PlayScene.ChooseMode) and drives the scene through
    /// PlayScene's internal operations (HaltPlayback, ResumePlayback, OpenPauseMenu, LeavePlay, ...).
    /// The modes: PracticeMode, ReplayMode (a practice that watches a record), GhostMode, MultiMode,
    /// BattleMode, RemoteMode (RemotePairMode with a partner).
    /// </summary>
    public class PlayMode
    {
        public static readonly PlayMode Normal = new PlayMode();

        /// <summary>
        /// No オート and only the standard judge windows: a record (a replay, a ghost) or a room's round is
        /// set beside other plays, and only those windows are ever recorded.
        /// </summary>
        internal virtual bool StandardRules => false;
        /// <summary>Only the standard judge windows, whether or not オート is allowed.</summary>
        internal virtual bool StandardWindows => StandardRules;
        /// <summary>Whether the play has the usual backdrop: the stage its SCENEPRESET asks for and its BGMOVIE.</summary>
        internal virtual bool Backdrop => true;
        /// <summary>Whether the player's judgment offset applies; a replay's times are already corrected.</summary>
        internal virtual bool KeepsJudgeOffset => true;
        /// <summary>Whether the touch drum is offered (the single-player setting still decides).</summary>
        internal virtual bool TouchDrum => true;
        /// <summary>Whether the pause menu offers switching between normal play and practice.</summary>
        internal virtual bool OffersModeSwitch => true;
        /// <summary>Whether the play can be paused at all (the pause and back keys, the button, losing focus).</summary>
        internal virtual bool Pauses => true;
        /// <summary>The route every seat's session takes on every branch; null evaluates branches.</summary>
        internal virtual BranchRoute? ForcedBranch => null;
        /// <summary>Whether the restart key does anything: it restarts the play, unless RestartByKey takes it.</summary>
        internal virtual bool RestartKey => true;
        /// <summary>The restart key was pressed, playing or on the pause menu; true has taken it.</summary>
        internal virtual bool RestartByKey() => false;
        /// <summary>The notes to draw: preview the paused lane's routes, or hide what the attempt skipped.</summary>
        internal virtual (bool preview, bool hideSkipped) Notes(bool paused) => (false, false);

        /// <summary>
        /// Each seat's lane, as PlayScene.AddLane makes it, over this hook and the three below:
        /// the views it is drawn on (the scene's own
        /// for that seat), its options (side: the seat's side's), its chart (what the loading scene
        /// prepared, or null to parse the seat's own block) and the record striking its drum instead of
        /// the seat's input (null: the player or オート). A lane struck by a record is judged as it was
        /// played, without オート or the player's judgment offset.
        /// </summary>
        internal virtual LaneViews Views(int seat, LaneViews own) => own;
        internal virtual PlayOptions Options(int seat, int side) => PlayOptions.ForSeat(side);
        internal virtual TaikoChart Chart(SongDefinition song, string course, string side, TaikoChart prepared) => prepared;
        internal virtual ReplayFeed ReplayOf(int seat) => null;
        /// <summary>The remote partner's drum striking a seat's lane as it arrives; like a record, judged as they played it.</summary>
        internal virtual RemotePlayout RemoteOf(int seat) => null;
        /// <summary>
        /// Whether two seats hit one kusudama together (Kusudama.Share) and hold hands on partner notes;
        /// otherwise each pops its own as a balloon (Kusudama.Separate).
        /// </summary>
        internal virtual bool JoinsSeats => true;

        /// <summary>The lanes exist but are not prepared yet, so add-ons warm up behind the loading cover.</summary>
        internal virtual void Attach() { }
        /// <summary>Every lane is prepared with its session.</summary>
        internal virtual void Prepared() { }
        /// <summary>The chart could not be read; the scene shows the error unless the mode leaves instead.</summary>
        internal virtual void LoadFailed() { }
        /// <summary>
        /// The play is loaded and the cover has opened; the countdown waits for this to end (null: it
        /// does not wait). Abandoned: the play left meanwhile and never starts.
        /// </summary>
        internal virtual IEnumerator Ready() => null;
        internal virtual bool Abandoned => false;
        /// <summary>Seconds from now until song time 0; `needed` is what the chart and the offsets need at least.</summary>
        internal virtual double Countdown(double needed) => needed;
        /// <summary>The countdown has started; false lets the music start as usual.</summary>
        internal virtual bool Begin() => false;
        /// <summary>Every frame, before the scene's own checks (the play may not have started yet).</summary>
        internal virtual void Update() { }
        /// <summary>A played frame, once the lanes have advanced to `time`. The mode may stop the play in it.</summary>
        internal virtual void Played(double time) { }
        /// <summary>A paused frame's input; false hands it to the pause menu.</summary>
        internal virtual bool UpdatePaused() => false;
        /// <summary>
        /// The pause, resume, restart and back actions, this hook and the three below. The scene's own
        /// guards have passed for each of these.
        /// </summary>
        internal virtual bool TogglePause() => false;
        internal virtual bool Resume() => false;
        internal virtual bool Restart() => false;
        internal virtual bool Back() => false;
        /// <summary>The song reached its end.</summary>
        internal virtual bool Finish() => false;
        /// <summary>The play has finished: each lane's result is captured and input has stopped.</summary>
        internal virtual void Finished() { }
        /// <summary>
        /// The mode plays the ending and shows the result itself (from Update), in place of the lanes'
        /// endings and ShowResult.
        /// </summary>
        internal virtual bool OwnEnding => false;
        /// <summary>Whether a lane plays an ending over itself as the play ends.</summary>
        internal virtual bool PlaysEnding(PlayerLane lane) => true;
        /// <summary>A frame of the ending, before it is drawn at `time`.</summary>
        internal virtual void Ending(double time) { }
        /// <summary>The ending is over; true has shown the results its own way.</summary>
        internal virtual bool ShowResult() => false;
        /// <summary>
        /// The window lost the focus, or a phone put the game away; true: the mode sees to it. Otherwise a
        /// running play is paused.
        /// </summary>
        internal virtual bool LostFocus() => false;
        /// <summary>The system stopped the app for a while (a phone's home screen): no frame ran and no press came meanwhile.</summary>
        internal virtual void Suspended() { }
        /// <summary>The scene is going away.</summary>
        internal virtual void Release() { }
    }
}
