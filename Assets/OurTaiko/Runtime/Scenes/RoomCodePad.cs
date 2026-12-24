using System;
using System.Linq;
using OurTaiko.Multi;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OurTaiko
{
    /// <summary>
    /// The entry of a room's 5-digit number, of マルチ演奏 and of remote two-player play: typed on a keyboard, pasted,
    /// or put together on the keypad drawn here, whose keys are controls like any other of a PlateUi.
    /// </summary>
    public sealed class RoomCodePad
    {
        public const int Length = 5;

        /// <summary>The digits so far.</summary>
        public string Code { get; private set; } = "";
        public bool IsComplete => Code.Length == Length;
        /// <summary>The system clipboard; tests put their own in its place.</summary>
        public Func<string> ReadClipboard = () => GUIUtility.systemCopyBuffer;

        readonly Action changed, nothingToPaste;

        /// <param name="changed">The digits are not what they were: the screen is to be drawn again.</param>
        /// <param name="nothingToPaste">The clipboard held no digit.</param>
        public RoomCodePad(Action changed, Action nothingToPaste) { this.changed = changed; this.nothingToPaste = nothingToPaste; }

        public void Clear() { Code = ""; changed(); }

        public void Type(int digit)
        {
            if (IsComplete) return;
            Code += (char)('0' + digit);
            changed();
        }

        public void Delete()
        {
            if (Code.Length == 0) return;
            Code = Code.Substring(0, Code.Length - 1);
            changed();
        }

        /// <summary>The number a friend sent: the clipboard's digits, the first five of them.</summary>
        public void Paste()
        {
            string digits = new string((ReadClipboard() ?? "").Where(c => c >= '0' && c <= '9').Take(Length).ToArray());
            if (digits.Length == 0) { nothingToPaste(); return; }
            Code = digits;
            changed();
        }

        /// <summary>Digits, Backspace and the paste shortcut typed on a keyboard, beside the keypad.</summary>
        public void ReadKeyboard()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool command = keyboard.ctrlKey.isPressed || keyboard.leftCommandKey.isPressed || keyboard.rightCommandKey.isPressed;
            if (command) { if (keyboard.vKey.wasPressedThisFrame) Paste(); return; }
            for (int digit = 0; digit <= 9; digit++)
                if (keyboard[digit == 0 ? Key.Digit0 : Key.Digit1 + (digit - 1)].wasPressedThisFrame || keyboard[Key.Numpad0 + digit].wasPressedThisFrame) Type(digit);
            if (keyboard.backspaceKey.wasPressedThisFrame) Delete();
        }

        /// <summary>Draws the number so far, the keypad (key:0 to key:9, key:delete, key:ok) and paste.</summary>
        public void Draw(PlateUi ui, string heading, string pasteLabel, Action submit, bool enabled)
        {
            var content = ui.Content;
            ui.Picture(content, ui.Art.panel, 760, 780, 960, 530);
            ui.Label(content, heading, 44, 960, 196, 700);
            for (int i = 0; i < Length; i++)
            {
                float x = 960 + (i - 2) * 120;
                ui.Picture(content, ui.Art.plate, 108, 128, x, 306, PlateUi.Paper);
                ui.Label(content, i < Code.Length ? Code[i].ToString() : "", 72, x, 300, 0, true);
            }
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "<", "0", "ok" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                float x = 960 + (i % 3 - 1) * 186, y = 452 + i / 3 * 110;
                if (key == "<") ui.TextButton("key:delete", content, 170, 96, x, y, PlateUi.Slate, "<", 48, Delete, enabled);
                else if (key == "ok") ui.TextButton("key:ok", content, 170, 96, x, y, PlateUi.Orange, L10n.Get("Common", "ok"), 40, submit, enabled);
                else
                {
                    int digit = key[0] - '0';
                    ui.TextButton("key:" + key, content, 170, 96, x, y, PlateUi.Paper, key, 52, () => Type(digit), enabled);
                }
            }
            ui.TextButton("paste", content, 356, 76, 960, 874, PlateUi.Teal, pasteLabel, 34, Paste, enabled);
        }
    }
}
