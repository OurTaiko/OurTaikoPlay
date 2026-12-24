using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace OurTaiko.Tests
{
    /// <summary>
    /// Plays the song of a remote room or a cabinet on a keyboard, well: every note struck as it comes to the circle,
    /// and drumrolls and balloons ten times a second. As a player's have to, those strikes stop before the note after:
    /// it is judged ahead of the roll, so one that comes within its window is a 不可 of that note, not of the roll.
    /// </summary>
    static class KeyboardDrummer
    {
        /// <param name="scene">The play scene, already there; it ends with the song, or once that scene is left.</param>
        /// <param name="watch">Sees every frame.</param>
        public static IEnumerator Play(Keyboard keyboard, string scene, float seconds, Action<PlayScene> watch = null)
        {
            var play = Object.FindAnyObjectByType<PlayScene>();
            var own = play.Remote.Own;
            var notes = own.Session.Chart.Notes;
            // A press is judged where the chart was when it was made, a moment after the frame that decides on it.
            double clear = own.Session.BadWindowMs / 1000 + 0.02;
            yield return Waits.Until(() => own.RenderedTime < 0);
            int next = 0;
            double struckAt = double.NegativeInfinity, pressedAt = 0;
            bool down = false;
            var limit = Stopwatch.StartNew();
            while (SceneSwitcher.CurrentScene == scene && !play.IsFinished)
            {
                Assert.That(limit.Elapsed.TotalSeconds, Is.LessThan(seconds), "The song does not end.");
                double time = own.RenderedTime, now = GameTimeline.InputNow;
                while (next < notes.Count && notes[next].IsLong && time >= notes[next].EndTime) next++;
                var note = next < notes.Count ? notes[next] : null;
                if (down) { InputSystem.QueueStateEvent(keyboard, new KeyboardState(), pressedAt += 0.001); down = false; }
                else if (note != null && time >= note.Time && (!note.IsLong || time - struckAt >= 0.1 && (next + 1 >= notes.Count || time < notes[next + 1].Time - clear)))
                {
                    // Struck when the note was there, not when a slow frame (a picture is taken) comes to it.
                    pressedAt = Math.Max(pressedAt + 0.001, now - (note.IsLong ? 0 : time - note.Time));
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(note.IsLong || note.Kind is NoteKind.Don or NoteKind.BigDon ? Key.F : Key.D), pressedAt);
                    struckAt = time;
                    down = true;
                    if (!note.IsLong) next++;
                }
                watch?.Invoke(play);
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(), GameTimeline.InputNow);
        }
    }
}
