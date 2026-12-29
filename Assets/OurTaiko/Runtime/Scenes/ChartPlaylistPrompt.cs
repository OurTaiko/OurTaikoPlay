using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OurTaiko.Multi;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The result screen's second question, after an upvote: "add it to a playlist?". The player's own
    /// playlists one under another, a few at a time, each saying whether the chart is in it already,
    /// and below them the way on, where the focus starts. Ka moves the focus round them, don adds the
    /// chart to the focused playlist, a tap or click presses a plate directly, a swipe or the wheel
    /// turns the list. The prompt stays until the way on is pressed, so the chart can go into several.
    /// </summary>
    public sealed class ChartPlaylistPrompt
    {
        /// <summary>The key of the way on.</summary>
        public const string Done = "done";
        /// <summary>The most playlists shown at once.</summary>
        public const int Rows = 4;
        const float RowPitch = 98;

        /// <summary>The key of a playlist's plate.</summary>
        public static string KeyOf(OwnPlaylist playlist) => "playlist:" + playlist.Id;

        public bool IsOpen { get; private set; }
        public string Focused => IsOpen ? ui.Focused?.Key : null;
        /// <summary>The texts shown, for tests.</summary>
        public string AllText => IsOpen ? ui.AllText : "";

        readonly PlateUi ui;
        readonly RectTransform root;
        readonly Func<OwnPlaylist, Task<bool>> add;
        readonly Action left;
        readonly HashSet<OwnPlaylist> sending = new HashSet<OwnPlaylist>(), failed = new HashSet<OwnPlaylist>();
        IReadOnlyList<OwnPlaylist> playlists;
        string songTitle;
        /// <summary>The focused playlist; playlists.Count is the way on. The first playlist shown.</summary>
        int focus, first;
        bool added;

        /// <param name="add">Adds the chart to a playlist; false when that failed.</param>
        /// <param name="left">The way on was pressed; the prompt has closed.</param>
        public ChartPlaylistPrompt(RectTransform stage, Func<OwnPlaylist, Task<bool>> add, Action left)
        {
            this.add = add; this.left = left;
            root = SkinUi.Rect("ChartPlaylists", stage, 1920, 1080);
            root.TopLeft(0, 0);
            // On the root, which stays while the plates are drawn anew under a finger.
            var swipe = root.gameObject.AddComponent<SwipeRelay>();
            swipe.step = RowPitch;
            swipe.Swiped = Turn;
            ui = new PlateUi(root, MultiArt.Load(), Tap);
        }

        public void Open(string songTitle, IReadOnlyList<OwnPlaylist> playlists)
        {
            if (IsOpen) return;
            IsOpen = true;
            this.songTitle = songTitle; this.playlists = playlists;
            focus = playlists.Count;
            root.SetAsLastSibling();
            Draw();
        }

        void Draw()
        {
            ui.Begin();
            var content = ui.Content;
            int rows = Math.Min(Rows, playlists.Count);
            float height = 302 + rows * RowPitch, top = 540 - height / 2;
            // The shade also keeps taps from what is under the prompt, on any screen shape.
            ui.Picture(content, null, 6000, 4000, 960, 540, new Color(0, 0, 0, 0.62f)).raycastTarget = true;
            ui.Picture(content, ui.Art.panel, 1120, height, 960, 540);
            ui.Label(content, L10n.Get("Result", "playlist.title"), 60, 960, top + 72, 1000);
            ui.Label(content, songTitle, 34, 960, top + 140, 1000).color = PlateUi.Gold;
            for (int i = first; i < first + rows; i++) Row(playlists[i], top + 220 + (i - first) * RowPitch);
            float end = top + 224 + rows * RowPitch;
            ui.TextButton(Done, content, 420, 92, 960, end, PlateUi.Slate, L10n.Get("Result", added ? "playlist.done" : "playlist.skip"), 40, Close);
            if (playlists.Count > Rows) ui.Label(content, $"{first + 1}–{first + rows} / {playlists.Count}", 28, 1450, end, 260, false, 1);
            ui.Settle("playlists", focus < playlists.Count ? KeyOf(playlists[focus]) : Done);
        }

        void Row(OwnPlaylist playlist, float y)
        {
            const float width = 980, height = 88;
            string state = playlist.HasChart ? "playlist.added" : sending.Contains(playlist) ? "playlist.adding"
                : failed.Contains(playlist) ? "playlist.failed" : playlist.IsFull ? "playlist.full" : null;
            var plate = ui.Button(KeyOf(playlist), ui.Content, width, height, 960, y,
                playlist.HasChart ? PlateUi.Teal : playlist.IsFull ? PlateUi.Dim : PlateUi.Paper, () => Add(playlist));
            ui.Label(plate, playlist.Name, 36, 40, height / 2 - 3, state != null ? 620 : width - 80, true, -1);
            if (state != null) ui.Label(plate, L10n.Get("Result", state), 30, width - 40, height / 2 - 3, 250, true, 1);
        }

        async void Add(OwnPlaylist playlist)
        {
            if (playlist.HasChart || playlist.IsFull || !sending.Add(playlist)) return;
            failed.Remove(playlist);
            Draw();
            bool done = await add(playlist);
            sending.Remove(playlist);
            if (done) playlist.HasChart = added = true;
            else failed.Add(playlist);
            // The player may have gone on meanwhile, and the scene with them.
            if (!IsOpen || root == null) return;
            // Added: the next don goes on, unless the player is already looking at another.
            if (done && focus < playlists.Count && playlists[focus] == playlist) focus = playlists.Count;
            Draw();
        }

        /// <summary>The focus along the playlists and the way on, round the ends; the list follows it.</summary>
        public void Move(int delta)
        {
            if (!IsOpen) return;
            int count = playlists.Count + 1;
            focus = ((focus + delta) % count + count) % count;
            if (focus < playlists.Count) first = Mathf.Clamp(first, focus - Rows + 1, focus);
            Draw();
        }

        /// <summary>Turns the list by rows; a focused playlist that leaves it hands the focus to the nearest shown.</summary>
        void Turn(int rows)
        {
            if (!IsOpen) return;
            int turned = Mathf.Clamp(first + rows, 0, Math.Max(0, playlists.Count - Rows));
            if (turned == first) return;
            first = turned;
            if (focus < playlists.Count) focus = Mathf.Clamp(focus, first, first + Rows - 1);
            Draw();
        }

        void Tap(string key)
        {
            if (!IsOpen) return;
            focus = playlists.Count;
            for (int i = 0; i < playlists.Count; i++) if (KeyOf(playlists[i]) == key) focus = i;
            Draw();
            Press();
        }

        /// <summary>Don: the focused plate.</summary>
        public void Press() { if (IsOpen) ui.Focused?.Press?.Invoke(); }

        /// <summary>Closes the prompt and goes on; an addition on its way still arrives.</summary>
        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            UnityEngine.Object.Destroy(ui.Content.gameObject);
            left?.Invoke();
        }
    }
}
