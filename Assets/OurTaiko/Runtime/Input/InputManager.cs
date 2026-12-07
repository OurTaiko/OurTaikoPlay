using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace OurTaiko
{
    // Logical inputs. Scenes ask for these instead of reading physical keys. The 2P drum is
    // keyboard only and appended, so saved bindings keep their values.
    public enum InputKey
    {
        LeftDon, RightDon, LeftKa, RightKa,
        Confirm, Back, Pause, Restart, MenuLeft, MenuRight, MenuUp, MenuDown,
        P2LeftDon, P2RightDon, P2LeftKa, P2RightKa,
    }

    public readonly struct InputPress
    {
        public readonly InputKey Key;
        // When it happened, on the Input System's clock (seconds; GameTimeline.InputNow).
        public readonly double Time;
        public InputPress(InputKey key, double time) { Key = key; Time = time; }
    }

    public static class InputKeyExtensions
    {
        public const int Seats = 2;
        public static bool IsDrum(this InputKey key) => key <= InputKey.RightKa || key >= InputKey.P2LeftDon;
        public static bool IsKa(this InputKey key) => key.Face() == InputKey.LeftKa || key.Face() == InputKey.RightKa;
        public static bool IsRight(this InputKey key) => key.Face() == InputKey.RightDon || key.Face() == InputKey.RightKa;
        // 0 for 1P, 1 for the 2P drum; menu keys belong to 1P.
        public static int Seat(this InputKey key) => key >= InputKey.P2LeftDon ? 1 : 0;
        // The drum face as 1P names it (LeftDon..RightKa), whichever seat struck it.
        public static InputKey Face(this InputKey key) => key >= InputKey.P2LeftDon ? (InputKey)(key - InputKey.P2LeftDon) : key;
        // A seat's key for a drum face.
        public static InputKey OfSeat(this InputKey face, int seat) => seat == 1 && face <= InputKey.RightKa ? face + (int)InputKey.P2LeftDon : face;
    }

    // One seat's drum: its presses of the frame (keys named as 1P's faces) and its input lock.
    // Each seat judges its own earliest press per frame; the seats never block each other.
    public sealed class PlayerInput
    {
        public int Seat { get; }
        internal readonly List<InputPress> frame = new List<InputPress>();
        internal PlayerInput(int seat) => Seat = seat;

        // This seat's drum presses of this frame in the order they happened.
        public IReadOnlyList<InputPress> PressesThisFrame => frame;
        public bool GetKeyDown(InputKey face) => InputManager.GetKeyDown(face.OfSeat(Seat));
        public bool GetKey(InputKey face) => InputManager.GetKey(face.OfSeat(Seat));
        public bool DonDown => GetKeyDown(InputKey.LeftDon) || GetKeyDown(InputKey.RightDon);
    }

    // Single entry point for game input, after MajdataPlay's IO/InputManager:
    // raw keyboard events are collected as they arrive; once per frame (before any scene Update)
    // they are merged with the touch/mouse presses on registered DrumPad zones and published
    // as one time-ordered list of presses plus per-key flags. Players[seat] splits the drum
    // presses by seat; touch and mouse drum zones strike the leading side (Lead:
    // 1P, or a lone 2P's 2P). Single-player screens read the drum of that side (Player, PlayerKeyDown,
    // PlayerPresses), so a lone 2P plays on 2P's drum and 1P's drum does nothing for them.
    public static class InputManager
    {
        static readonly int KeyCount = Enum.GetValues(typeof(InputKey)).Length;
        static readonly Key[][] bindings = new Key[KeyCount][];
        static readonly Dictionary<Key, InputKey> reverse = new Dictionary<Key, InputKey>();
        static readonly List<InputPress> pending = new List<InputPress>();
        static readonly List<InputPress> frame = new List<InputPress>();
        static readonly bool[] pressedThisFrame = new bool[KeyCount];
        // Keys whose press arrived as an event since the last frame, so the poll does not add it again.
        static readonly bool[] recorded = new bool[KeyCount];
        static readonly bool[] held = new bool[KeyCount];
        static readonly List<DrumPad> pads = new List<DrumPad>();
        static readonly PlayerInput[] players = { new PlayerInput(0), new PlayerInput(1) };
        static bool installed;
        static readonly List<KeyChange> changes = new List<KeyChange>();
        static readonly HashSet<Key> sourceHeld = new HashSet<Key>();

        // A keyboard read outside Unity's Keyboard: on iOS the GameController one, which sees the
        // presses iOS debounces away (GameControllerKeyboard). While it is Active, Unity's Keyboard
        // is not read, so no key counts twice; without one (or with no keyboard connected) it is.
        public static IKeyboardSource KeyboardSource { get; set; }
        static bool SourceActive => KeyboardSource != null && KeyboardSource.Active;
        // A hardware keyboard on a device that has such a source (iOS). The system then shows no
        // on-screen keyboard for a text field, whatever the keyboard is: a drum on keyboard keys too.
        public static bool HardwareKeyboardConnected => SourceActive;

        public static IReadOnlyList<PlayerInput> Players => players;
        public static PlayerInput P1 => players[0];
        public static PlayerInput P2 => players[1];
        // The side that leads the single-player screens, as SceneSwitcher.Lead sets it: a lone
        // player's own side, 1P with two players.
        public static Side Lead { get; set; }
        // The drum of the leading side.
        public static PlayerInput Player => players[Lead.Index()];
        // A single-player screen's key: a drum face (LeftDon..RightKa) of the player's own drum, or
        // a shared key (Confirm, Back, the menu keys).
        public static bool PlayerKeyDown(InputKey key) => key <= InputKey.RightKa ? Player.GetKeyDown(key) : GetKeyDown(key);
        // This frame's presses a single-player screen reads, in order: the shared keys and the
        // player's own drum, named by face. Filled once a frame with the seats' presses (the side a
        // lone player sits on changes only as Entry is left).
        public static IReadOnlyList<InputPress> PlayerPresses => playerFrame;
        static readonly List<InputPress> playerFrame = new List<InputPress>();

        // Presses of this frame in the order they happened.
        public static IReadOnlyList<InputPress> PressesThisFrame => frame;
        public static bool GetKeyDown(InputKey key) => pressedThisFrame[(int)key];
        public static bool GetKey(InputKey key) => held[(int)key];
        // Seconds a drum press waits before it is published, like the arcade's input delay.
        // The play scene sets it for its lifetime; other keys and GetKey are never delayed.
        public static double DrumDelay { get; set; }

        static InputManager() => ResetBindings();

        public static void ResetBindings()
        {
            foreach (InputKey key in Enum.GetValues(typeof(InputKey)))
                SetBinding(key, KeyboardBindings.DefaultKeys(key));
        }

        // A physical key drives at most one logical key; rebinding takes it from the old owner.
        public static void SetBinding(InputKey key, params Key[] keys)
        {
            keys = KeyboardBindings.Clean(keys);
            foreach (var old in bindings[(int)key] ?? Array.Empty<Key>()) reverse.Remove(old);
            foreach (var physical in keys)
            {
                if (reverse.TryGetValue(physical, out var owner))
                    bindings[(int)owner] = Array.FindAll(bindings[(int)owner], k => k != physical);
                reverse[physical] = key;
            }
            bindings[(int)key] = (Key[])keys.Clone();
        }
        public static IReadOnlyList<Key> GetBinding(InputKey key) => bindings[(int)key];
        // The logical key a physical key drives, if any.
        public static bool TryGetAction(Key physical, out InputKey key) => reverse.TryGetValue(physical, out key);

        // On-screen drum zones, hit-tested against touches and the mouse in OnPreUpdate.
        internal static void RegisterPad(DrumPad pad) { if (!pads.Contains(pad)) pads.Add(pad); }
        internal static void UnregisterPad(DrumPad pad) => pads.Remove(pad);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            unheard = 0;
            pending.Clear(); frame.Clear(); playerFrame.Clear(); pads.Clear();
            foreach (var player in players) player.frame.Clear();
            Array.Clear(pressedThisFrame, 0, KeyCount); Array.Clear(held, 0, KeyCount);
            Array.Clear(recorded, 0, KeyCount);
            DrumDelay = 0;
            Lead = Side.P1;
        }

        internal static void Initialize()
        {
            if (!installed)
            {
                InputSystem.onEvent += OnInputEvent;
                installed = true;
                KeyboardSource ??= GameControllerKeyboard.Create();
            }
            InputLog.Install();
        }

        // Runs while the Input System processes events, before the key state is written,
        // so `isPressed` still holds the previous state and the call order is the press order.
        static void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            InputLog.OnEvent(eventPtr, device);
            if (!(device is Keyboard keyboard)) return;
            if (SourceActive) { CountUnheard(eventPtr, keyboard); return; }
            if (InputState.currentUpdateType == InputUpdateType.Editor) return;
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return;
            foreach (var pair in reverse)
            {
                KeyControl control = keyboard[pair.Key];
                if (control == null || control.isPressed) continue;
                if (control.ReadValueFromEvent(eventPtr, out float value) && control.IsValueConsideredPressed(value))
                {
                    pending.Add(new InputPress(pair.Value, eventPtr.time));
                    recorded[(int)pair.Value] = true;
                }
            }
        }

        // Called once per frame by GameLoop, ahead of every scene script.
        internal static void OnPreUpdate()
        {
            frame.Clear();
            Array.Clear(pressedThisFrame, 0, KeyCount);
            Array.Clear(held, 0, KeyCount);
            StallWatch.Doing("input: asking the keyboard source");
            bool source = SourceActive;
            StallWatch.Doing("input: reading keys");
            if (source) PollSource(KeyboardSource);
            else
            {
                DiscardSource();
                PollKeyboard();
            }
            StallWatch.Doing("input");
            PollPads();
            Array.Clear(recorded, 0, KeyCount);
            PublishDue(InputState.currentTime);
            SortFrame();
            SplitBySeat();
        }

        static void SplitBySeat()
        {
            foreach (var player in players) player.frame.Clear();
            playerFrame.Clear();
            foreach (var press in frame)
            {
                if (!press.Key.IsDrum()) { playerFrame.Add(press); continue; }
                var face = new InputPress(press.Key.Face(), press.Time);
                players[press.Key.Seat()].frame.Add(face);
                if (press.Key.Seat() == Lead.Index()) playerFrame.Add(face);
            }
        }

        // Forgets the drum presses still waiting out DrumDelay.
        public static void DropDelayed() => pending.RemoveAll(press => press.Key.IsDrum());

        // Moves the presses whose delay has passed from pending to this frame; the rest wait.
        static void PublishDue(double now)
        {
            int kept = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                var press = pending[i];
                if (press.Key.IsDrum() && now - press.Time < DrumDelay) { pending[kept++] = press; continue; }
                pressedThisFrame[(int)press.Key] = true;
                frame.Add(press);
                InputLog.Publish(press, now);
            }
            pending.RemoveRange(kept, pending.Count - kept);
        }

        static void PollKeyboard()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            for (int i = 0; i < KeyCount; i++)
            {
                bool pressed = false;
                foreach (var physical in bindings[i])
                {
                    var control = keyboard[physical];
                    held[i] |= control.isPressed;
                    pressed |= control.wasPressedThisFrame;
                }
                // Fallback if an event was missed: keep the press, ordered after the recorded ones.
                if (pressed && !recorded[i])
                {
                    pending.Add(new InputPress((InputKey)i, InputState.currentTime));
                    InputLog.Poll((InputKey)i);
                }
            }
        }

        // The source says a keyboard is connected, Unity's Keyboard reports keys going down, and the
        // source gives none of them: every key is dead while this lasts (Unity's are not read then).
        // Said once per spell, so a log shows it; issue #129 was this, found only by asking the player.
        const int UnheardBeforeWarning = 8;
        static int unheard;

        static void CountUnheard(InputEventPtr eventPtr, Keyboard keyboard)
        {
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return;
            foreach (var key in keyboard.allKeys)
            {
                if (key.isPressed || !key.ReadValueFromEvent(eventPtr, out float value) || !key.IsValueConsideredPressed(value)) continue;
                if (++unheard == UnheardBeforeWarning)
                    Log.Warn(InputLog.Tag, $"The keyboard source gave no key change while Unity's keyboard reported {unheard} keys going down: keys are not reaching the game");
                return;
            }
        }

        // Every key-down the source reports is a press, stamped on the Input System clock.
        static void PollSource(IKeyboardSource source)
        {
            changes.Clear();
            source.Drain(changes);
            if (changes.Count > 0) unheard = 0;
            // Both clocks read now: the Input System's own current time is the last update's.
            double offset = GameTimeline.InputNow - source.Now;
            foreach (var change in changes)
            {
                bool bound = reverse.TryGetValue(change.Key, out var key);
                InputLog.Source(change, bound ? key : (InputKey?)null, change.Time + offset);
                if (!change.Down) { sourceHeld.Remove(change.Key); continue; }
                sourceHeld.Add(change.Key);
                if (bound) pending.Add(new InputPress(key, change.Time + offset));
            }
            foreach (var physical in sourceHeld)
                if (reverse.TryGetValue(physical, out var key)) held[(int)key] = true;
        }

        // Changes that arrived while the source was not read (no keyboard connected) are stale.
        static void DiscardSource()
        {
            sourceHeld.Clear();
            if (KeyboardSource == null) return;
            changes.Clear();
            KeyboardSource.Drain(changes);
            changes.Clear();
        }

        static void PollPads()
        {
            if (pads.Count == 0) return;
            var touchscreen = Touchscreen.current;
            if (touchscreen != null)
                foreach (var touch in touchscreen.touches)
                    PollPointer(touch.press, touch.position.ReadValue(), touch.startTime.ReadValue(), touchscreen);
            var mouse = Mouse.current;
            if (mouse != null) PollPointer(mouse.leftButton, mouse.position.ReadValue(), mouse.lastUpdateTime, mouse);
        }

        static void PollPointer(ButtonControl button, Vector2 position, double time, InputDevice device)
        {
            bool pressed = button.wasPressedThisFrame;
            if (!pressed && !button.isPressed) return;
            foreach (var pad in pads)
            {
                if (!pad.TryHit(position, out var key)) continue;
                key = key.OfSeat(Lead.Index());
                held[(int)key] = true;
                if (pressed) { pending.Add(new InputPress(key, time)); pad.Press(key); InputLog.Pad(key, device, time); }
                return;
            }
        }

        // Stable insertion sort: keyboard and pointer presses interleave by the time they happened.
        static void SortFrame()
        {
            for (int i = 1; i < frame.Count; i++)
            {
                var press = frame[i];
                int j = i - 1;
                for (; j >= 0 && frame[j].Time > press.Time; j--) frame[j + 1] = frame[j];
                frame[j + 1] = press;
            }
        }
    }

}
