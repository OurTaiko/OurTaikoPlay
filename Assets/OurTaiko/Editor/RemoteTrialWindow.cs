using OurTaiko.Remote;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OurTaiko.Editor
{
    /// <summary>
    /// OurTaiko > Remote Trial: remote two-player play against a made-up partner over a made-up connection, to
    /// try the partner's lane by hand. The options stay for the next time on this computer.
    /// </summary>
    public sealed class RemoteTrialWindow : EditorWindow
    {
        const string OptionsKey = "OurTaiko.RemoteTrial", StartKey = "OurTaiko.RemoteTrial.Start";
        static readonly int[] Delays = { 100, 200, 250, 300 }, Fades = { 100, 140, 180 };
        RemoteTrialOptions options;
        Vector2 scroll;

        [MenuItem("OurTaiko/Remote Trial…")]
        static void Open() => GetWindow<RemoteTrialWindow>("Remote Trial").minSize = new Vector2(380, 460);

        void OnEnable() => options = JsonUtility.FromJson<RemoteTrialOptions>(EditorPrefs.GetString(OptionsKey, "{}")) ?? new RemoteTrialOptions();

        static int Pick(string label, int value, int[] choices)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                value = EditorGUILayout.IntField(label, value);
                foreach (int choice in choices)
                    if (GUILayout.Toggle(value == choice, choice.ToString(), EditorStyles.miniButton, GUILayout.Width(40))) value = choice;
            }
            return Mathf.Max(0, value);
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            var o = options;
            EditorGUILayout.LabelField("Song", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                o.song = EditorGUILayout.TextField("TJA (empty: the trial's)", o.song);
                if (GUILayout.Button("…", GUILayout.Width(28)))
                {
                    string picked = EditorUtility.OpenFilePanel("A chart to try", "", "tja");
                    if (!string.IsNullOrEmpty(picked)) o.song = picked;
                }
            }
            o.course = EditorGUILayout.TextField("Course", o.course);
            o.seat = EditorGUILayout.Popup("You play", o.seat, new[] { "1P (above)", "2P (below)" });
            o.partnerSpeed = EditorGUILayout.IntSlider("Partner's speed (×0.1)", o.partnerSpeed, PlayOptions.MinSpeed, PlayOptions.MaxSpeed);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("The partner's lane", EditorStyles.boldLabel);
            o.delayMs = Pick("D: strikes shown after (ms)", o.delayMs, Delays);
            o.fadeDistance = Mathf.Max(1, Pick("F: notes fade over (px)", o.fadeDistance, Fades));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("The connection", EditorStyles.boldLabel);
            o.batchMs = EditorGUILayout.IntSlider("Sent every (ms)", o.batchMs, 10, 100);
            o.latencyMs = EditorGUILayout.IntSlider("Latency (ms)", o.latencyMs, 0, 400);
            o.jitterMs = EditorGUILayout.IntSlider("Jitter (ms)", o.jitterMs, 0, 300);
            o.lossPercent = EditorGUILayout.IntSlider("Lost and resent (%)", o.lossPercent, 0, 50);
            o.duplicatePercent = EditorGUILayout.IntSlider("Come twice (%)", o.duplicatePercent, 0, 50);
            o.stallAt = EditorGUILayout.FloatField("Stall at (s)", o.stallAt);
            o.stallSeconds = EditorGUILayout.FloatField("Stall for (s, 0: none)", o.stallSeconds);
            o.dropAt = EditorGUILayout.FloatField("Disconnect at (s)", o.dropAt);
            o.dropSeconds = EditorGUILayout.FloatField("Disconnect for (s, ≥15: gone)", o.dropSeconds);
            o.seed = EditorGUILayout.IntField("Seed", o.seed);
            o.overlay = EditorGUILayout.Toggle("Times and note numbers", o.overlay);
            EditorGUILayout.EndScrollView();
            if (GUI.changed) EditorPrefs.SetString(OptionsKey, JsonUtility.ToJson(o));
            if (!GUILayout.Button("Play", GUILayout.Height(32))) return;
            if (EditorApplication.isPlaying) { RemoteTrial.Begin(o); return; }
            SessionState.SetBool(StartKey, true);
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(EditorBuildSettings.scenes[0].path);
            EditorApplication.isPlaying = true;
        }

        /// <summary>Play mode was entered by the window's button: the trial starts, and the next Play is an ordinary one.</summary>
        [InitializeOnLoadMethod]
        static void Listen() => EditorApplication.playModeStateChanged += change =>
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(StartKey, false)) return;
            SessionState.EraseBool(StartKey);
            EditorSceneManager.playModeStartScene = null;
            RemoteTrial.Begin(JsonUtility.FromJson<RemoteTrialOptions>(EditorPrefs.GetString(OptionsKey, "{}")));
        };
    }
}
