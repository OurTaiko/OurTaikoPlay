using TMPro;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The FPS label: real frames over wall time, refreshed every SampleSeconds. Its panel (the box
    /// it sits in) is shown while Display settings' fpsCounter is on; a hidden counter stops counting.
    /// The label is drawn in the scene's face (Resource Han Rounded) in every language (UiFonts.Pin).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public sealed class FpsCounter : MonoBehaviour
    {
        const double SampleSeconds = 0.5;
        [Tooltip("The panel the label sits in, shown and hidden with the FPS Counter setting.")]
        [SerializeField] GameObject panel;
        public float FramesPerSecond { get; private set; }
        public GameObject Panel => panel;
        TMP_Text label;
        SettingManager settings;
        double sampleStarted;
        int frames;

        void Awake()
        {
            label = GetComponent<TMP_Text>();
            UiFonts.Pin(label);
            // Subscribed for the counter's whole life: hiding the panel disables this object too.
            settings = SettingManager.EnsureInstance();
            settings.Changed += Show;
            Show(settings.Settings);
        }

        void OnDestroy()
        {
            if (settings != null) settings.Changed -= Show;
        }

        void Show(GameSettings value)
        {
            if (this != null) panel.SetActive(value.display.fpsCounter);
        }

        void OnEnable()
        {
            sampleStarted = GameTimeline.Realtime;
            frames = 0;
            FramesPerSecond = 0;
            label.SetText("FPS --");
        }

        void Update()
        {
            frames++;
            double now = GameTimeline.Realtime;
            double elapsed = now - sampleStarted;
            if (elapsed < SampleSeconds) return;
            // Measure real frames over wall time, independently of song time or pause.
            FramesPerSecond = (float)(frames / elapsed);
            label.SetText("FPS {0:0}", FramesPerSecond);
            sampleStarted = now;
            frames = 0;
        }
    }
}
