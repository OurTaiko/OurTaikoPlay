using System.Collections.Generic;
using UnityEngine;

namespace OurTaiko
{
    // How the desktop game shows: in a window, borderless over the whole display, or (Windows only)
    // in exclusive fullscreen, which takes the display for the game alone.
    public enum WindowMode { Windowed, Fullscreen, ExclusiveFullscreen }

    // Puts the desktop player's window in the mode and size of the Display settings. The window can
    // also be dragged to any size (Player Settings' resizable window); that size lasts until the
    // settings choose another mode or size, or the game restarts. Does nothing on phones and in the
    // Editor, whose Game view has its own size.
    public static class DisplayWindow
    {
        const string Tag = "Display";

        // The window sizes offered, smallest first; all 16:9 like the game's 1920 × 1080 layout.
        public static readonly Vector2Int[] Sizes =
        {
            new(1280, 720), new(1600, 900), new(1920, 1080), new(2560, 1440), new(3840, 2160),
        };

#if UNITY_STANDALONE && !UNITY_EDITOR
        static bool applied;
        static WindowMode appliedMode;
        static Vector2Int appliedSize;
#endif

        // The sizes whose window fits in a work area (the display less its taskbar, or menu bar and
        // Dock); every size when the work area is unknown, and the smallest when none fits.
        public static IReadOnlyList<Vector2Int> SizesFitting(Vector2Int workArea)
        {
            if (workArea.x <= 0 || workArea.y <= 0) return Sizes;
            var fitting = new List<Vector2Int>();
            foreach (var size in Sizes)
                if (size.x <= workArea.x && size.y <= workArea.y) fitting.Add(size);
            if (fitting.Count == 0) fitting.Add(Sizes[0]);
            return fitting;
        }

        // The sizes that fit the display the window is on.
        public static IReadOnlyList<Vector2Int> Available
        {
            get
            {
                var area = Screen.mainWindowDisplayInfo.workArea;
                return SizesFitting(new Vector2Int(area.width, area.height));
            }
        }

        // The largest of the available sizes (smallest first) that is no larger than size; the
        // smallest when each is larger. A saved size that no longer fits (another display) shrinks.
        public static Vector2Int Fit(Vector2Int size, IReadOnlyList<Vector2Int> available)
        {
            var best = available[0];
            foreach (var candidate in available)
                if (candidate.x <= size.x && candidate.y <= size.y) best = candidate;
            return best;
        }

        // Exclusive fullscreen exists only on Windows; elsewhere it is the borderless fullscreen.
        public static WindowMode Supported(WindowMode mode, bool windows)
            => mode == WindowMode.ExclusiveFullscreen && !windows ? WindowMode.Fullscreen : mode;

        // Settings are applied on every change of any row, so the window changes only when its own
        // mode or size does; a window the player dragged keeps its size meanwhile.
        public static void Apply(WindowMode mode, Vector2Int size)
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            mode = Supported(mode, Application.platform == RuntimePlatform.WindowsPlayer);
            if (applied && mode == appliedMode && size == appliedSize) return;
            applied = true;
            appliedMode = mode;
            appliedSize = size;
            if (mode == WindowMode.Windowed)
            {
                var fit = Fit(size, Available);
                Screen.SetResolution(fit.x, fit.y, FullScreenMode.Windowed);
                Log.Info(Tag, $"Window: {fit.x}x{fit.y}");
                return;
            }
            // Fullscreen draws at the display's own resolution.
            var display = Screen.mainWindowDisplayInfo;
            var screenMode = mode == WindowMode.ExclusiveFullscreen ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow;
            Screen.SetResolution(display.width, display.height, screenMode);
            Log.Info(Tag, $"Window: {screenMode} {display.width}x{display.height}");
#endif
        }
    }
}
