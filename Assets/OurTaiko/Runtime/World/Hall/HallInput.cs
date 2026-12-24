using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OurTaiko.World
{
    /// <summary>
    /// The hall's own actions, for keyboard, mouse and gamepad; fingers come from HallPad, and the drum and the menu
    /// keys from InputManager as everywhere. W, A, S and D are walking here though D is a ka by default: what is
    /// struck counts only once a don has opened a panel (WorldLobbyScene), and walking keys then do not.
    /// </summary>
    public sealed class HallInput : IDisposable
    {
        readonly InputActionMap map = new InputActionMap("Hall");
        readonly InputAction walk, arrows, look, run, use, back, list, emote, next, previous, up, down;

        public HallInput()
        {
            walk = map.AddAction("Walk", InputActionType.Value);
            walk.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            walk.AddBinding("<Gamepad>/leftStick").WithProcessor("stickDeadzone");
            arrows = map.AddAction("Walk With Arrows", InputActionType.Value);
            arrows.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow").With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            look = map.AddAction("Look", InputActionType.Value, "<Gamepad>/rightStick", processors: "stickDeadzone");
            run = Button("Run", "<Keyboard>/leftShift", "<Keyboard>/rightShift", "<Gamepad>/rightTrigger", "<Gamepad>/leftStickPress");
            use = Button("Use", "<Keyboard>/e", "<Gamepad>/buttonSouth");
            back = Button("Back", "<Gamepad>/buttonEast", "<Gamepad>/start");
            list = Button("Cabinets", "<Keyboard>/tab", "<Gamepad>/buttonNorth");
            emote = Button("Emotes", "<Keyboard>/q", "<Gamepad>/buttonWest");
            next = Button("Next", "<Gamepad>/dpad/right"); previous = Button("Previous", "<Gamepad>/dpad/left");
            up = Button("Up", "<Gamepad>/dpad/up"); down = Button("Down", "<Gamepad>/dpad/down");
            map.Enable();
        }

        InputAction Button(string name, params string[] paths)
        {
            var action = map.AddAction(name, InputActionType.Button);
            foreach (string path in paths) action.AddBinding(path);
            return action;
        }

        /// <summary>Walking, x right and y ahead, up to 1 long.</summary>
        public Vector2 Walk => Vector2.ClampMagnitude(walk.ReadValue<Vector2>(), 1);
        /// <summary>The arrow keys, which walk only while no panel wants them.</summary>
        public Vector2 Arrows => arrows.ReadValue<Vector2>();
        /// <summary>The right stick.</summary>
        public Vector2 Look => look.ReadValue<Vector2>();
        public bool Run => run.IsPressed();
        /// <summary>E or A: what is offered here, or in a panel the control under the focus.</summary>
        public bool Use => use.WasPressedThisFrame();
        /// <summary>B; Esc is InputKey.Back.</summary>
        public bool Back => back.WasPressedThisFrame();
        public bool Cabinets => list.WasPressedThisFrame();
        public bool Emotes => emote.WasPressedThisFrame();
        /// <summary>The cross of the gamepad, over a panel's controls: along them and by rows.</summary>
        public int Along => next.WasPressedThisFrame() ? 1 : previous.WasPressedThisFrame() ? -1 : 0;
        public int Rows => down.WasPressedThisFrame() ? 1 : up.WasPressedThisFrame() ? -1 : 0;

        public void Dispose() { map.Disable(); map.Dispose(); }
    }
}
