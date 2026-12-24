#if UNITY_EDITOR || DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>
    /// IRemoteLink without a server: the partner is RemoteTrialPartner's record, arriving through
    /// RemoteTrialNetwork on the song's own time. Nothing of a trial is saved or sent (RemoteMode).
    /// </summary>
    public sealed class RemoteTrialLink : IRemoteLink
    {
        readonly RemoteTrialOptions options;
        readonly RemoteTrialNetwork network;
        readonly RemoteStats stats;

        /// <summary>What the partner's play comes to, known from the start here.</summary>
        public RemoteStats Expected => stats;
        public List<(double Ms, int Type)> Strikes { get; }
        /// <summary>The last own report, and the finished own play.</summary>
        public double ReportedMs { get; private set; } = double.NegativeInfinity;
        public PlayResult FinishedWith { get; private set; }
        public bool HasLeft { get; private set; }

        public RemoteTrialLink(RemoteTrialOptions options, Func<TaikoChart> partnerChart)
        {
            this.options = options;
            Strikes = RemoteTrialPartner.Play(partnerChart(), options.seed);
            double finalMs = SongEnd.Of(partnerChart()) * 1000;
            stats = RemoteTrialPartner.Count(partnerChart(), Strikes, finalMs);
            network = new RemoteTrialNetwork(Strikes, -1000, finalMs, options);
        }

        void Run() { if (SongZeroAt.HasValue) network.Run((GameTimeline.AudioFrameTime - SongZeroAt.Value) * 1000); }

        public string MatchId => SongZeroAt.HasValue ? "trial" : null;
        public void Prepared(string audioHash, IReadOnlyList<int> flipped) => PartnerFlipped = Array.Empty<int>();
        public IReadOnlyList<int> PartnerFlipped { get; private set; }
        public void Loaded(string digest1P, string digest2P, double leadSeconds) => SongZeroAt = GameTimeline.AudioNow + leadSeconds + 0.3;
        public void LoadFailed(string error) => Abandoned = true;
        public double? SongZeroAt { get; private set; }
        public void AnswerStart(bool ok) { if (!ok) Abandoned = true; }
        public bool Abandoned { get; private set; }
        public bool Voided => false;
        public void Report(List<(double Ms, int Type)> inputs, double progressMs) => ReportedMs = progressMs;
        public void Finish(PlayResult result, double finalMs) => FinishedWith = result;
        public void Leave() => HasLeft = true;
        public RemoteInputs Partner { get { Run(); return network.Inputs; } }
        public RemotePartnerState PartnerState { get { Run(); return network.State; } }
        public RemoteLine Line => RemoteLine.Up;
        public RemoteStats PartnerStats => PartnerState == RemotePartnerState.Finished ? stats : null;
        public double FeedbackDelay => options.delayMs / 1000.0;

        /// <summary>The trial's fade, and its overlay: the notes' numbers and, along the bottom, the times.</summary>
        internal void Attach(PlayScene scene, RemotePairMode mode)
        {
            mode.Fade = options.fadeDistance;
            if (!options.overlay) return;
            foreach (var lane in scene.Lanes) lane.AddOverlay(new RemoteTrialNumbers());
            var viewport = PlayfieldMask.FindViewport(scene.gameObject.scene);
            var plate = SkinUi.Image("RemoteTrial", viewport, null, 1240, 36);
            plate.color = new Color(0, 0, 0, 0.7f);
            plate.rectTransform.Center(960, 1060);
            var text = SkinUi.Text("Text", plate.transform, 24);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.rectTransform.anchoredPosition = Vector2.zero;
            text.gameObject.AddComponent<RemoteTrialTimes>().Show = () => text.text = Times(scene, mode);
        }

        string Times(PlayScene scene, RemotePairMode mode)
        {
            static string Ms(double seconds) => double.IsInfinity(seconds) ? "—" : (seconds * 1000).ToString("0", CultureInfo.InvariantCulture);
            return $"T {Ms(scene.ChartTimeNow)}   W {Ms(Partner.CompleteMs / 1000)}   J {Ms(mode.Playout.JudgedTo)}   "
                + $"D {options.delayMs}   F {options.fadeDistance}   {options.latencyMs}+{options.jitterMs} ms   {PartnerState}"
                + (mode.Playout.IsStarved ? "   WAIT" : "") + (mode.Playout.Silent ? "   CATCH-UP" : "");
        }
    }

    /// <summary>Writes the trial's line of times after the scene's own update.</summary>
    [DefaultExecutionOrder(1000)]
    sealed class RemoteTrialTimes : MonoBehaviour
    {
        public Action Show;
        void LateUpdate() => Show?.Invoke();
    }

    /// <summary>Each note's index above it, kept opaque while the note fades.</summary>
    sealed class RemoteTrialNumbers : INoteLaneOverlay
    {
        readonly Stack<TextMeshPro> free = new Stack<TextMeshPro>();
        TextMeshPro[] shown = Array.Empty<TextMeshPro>();
        Transform parking;

        public void Prepare(PlaySession session, ScrollClockTimeline clocks, Transform layer)
        {
            shown = new TextMeshPro[session.Chart.Notes.Count];
            if (parking != null) return;
            parking = new GameObject("RemoteTrialNumbers", typeof(RectTransform)).transform;
            parking.SetParent(layer, false);
        }

        public bool BeginFrame(PlaySession session, double time, bool preview) => false;

        public void ShowNote(int index, ChartNote note, RectTransform root)
        {
            if (shown[index] != null) return;
            var text = shown[index] = free.Count > 0 ? free.Pop() : New();
            text.rectTransform.SetParent(root, false);
            text.gameObject.SetActive(true);
            text.text = index.ToString(CultureInfo.InvariantCulture);
        }

        public void HideNote(int index)
        {
            var text = shown[index];
            if (text == null) return;
            text.gameObject.SetActive(false);
            text.rectTransform.SetParent(parking, false);
            free.Push(text);
            shown[index] = null;
        }

        TextMeshPro New()
        {
            var rect = new GameObject("Number", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parking, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(100, 32);
            rect.anchoredPosition = new Vector2(0, 78);
            // Its font goes on before Awake, as PracticeTimingReview's labels'.
            rect.gameObject.SetActive(false);
            var text = rect.gameObject.AddComponent<TextMeshPro>();
            text.UseUiFont();
            rect.gameObject.SetActive(true);
            text.isOrthographic = true;
            text.fontSize = 24;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.GetComponent<MeshRenderer>().sortingOrder = 3;
            return text;
        }
    }
}
#endif
