using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;

namespace OurTaiko
{
    /// <summary>
    /// The physical keys bound to each InputKey. General settings: keyboard controls are shared by
    /// menus and gameplay.
    /// </summary>
    [Serializable]
    public sealed class KeyboardBindings
    {
        [Serializable]
        public sealed class Binding
        {
            public InputKey action;
            public Key[] keys;
            public Binding(InputKey action, params Key[] keys) { this.action = action; this.keys = keys; }
        }

        public Binding[] bindings = Defaults();

        static Binding[] Defaults() => new[]
        {
            new Binding(InputKey.LeftDon, Key.F), new Binding(InputKey.RightDon, Key.J),
            new Binding(InputKey.LeftKa, Key.D), new Binding(InputKey.RightKa, Key.K),
            new Binding(InputKey.Confirm, Key.Enter, Key.NumpadEnter), new Binding(InputKey.Back, Key.Escape),
            new Binding(InputKey.Pause), new Binding(InputKey.Restart, Key.F1),
            new Binding(InputKey.MenuLeft, Key.LeftArrow), new Binding(InputKey.MenuRight, Key.RightArrow),
            new Binding(InputKey.MenuUp, Key.UpArrow), new Binding(InputKey.MenuDown, Key.DownArrow),
            // YataiDON keys_2p.
            new Binding(InputKey.P2LeftDon, Key.X), new Binding(InputKey.P2RightDon, Key.C),
            new Binding(InputKey.P2LeftKa, Key.Z), new Binding(InputKey.P2RightKa, Key.V),
        };

        /// <summary>The settings list: 1P drum, then 2P drum, then the menu keys.</summary>
        public static IEnumerable<InputKey> SettingsOrder => Enum.GetValues(typeof(InputKey)).Cast<InputKey>()
            .OrderBy(k => k.IsDrum() ? k.Seat() : InputKeyExtensions.Seats).ThenBy(k => k);

        public static Key[] DefaultKeys(InputKey action) => Defaults().First(b => b.action == action).keys;
        /// <summary>The keys without None, undefined values and repeats.</summary>
        public static Key[] Clean(IEnumerable<Key> keys) => (keys ?? Array.Empty<Key>())
            .Where(k => k != Key.None && Enum.IsDefined(typeof(Key), k)).Distinct().ToArray();
        public IReadOnlyList<Key> Get(InputKey action) => bindings.First(b => b.action == action).keys;

        /// <summary>
        /// Repairs loaded bindings into one entry per action, in InputKey order.
        /// Explicit empty arrays stay empty. Missing entries inherit defaults; malformed and duplicate
        /// physical keys are removed. Explicit assignments take priority over missing-entry defaults.
        /// </summary>
        public void Normalize()
        {
            var source = bindings ?? Array.Empty<Binding>();
            var result = new List<Binding>();
            var used = new HashSet<Key>();
            foreach (var binding in source)
            {
                if (binding == null || !Enum.IsDefined(typeof(InputKey), binding.action) || result.Any(b => b.action == binding.action)) continue;
                result.Add(new Binding(binding.action, Clean(binding.keys).Where(used.Add).ToArray()));
            }
            foreach (var binding in Defaults())
                if (!result.Any(b => b.action == binding.action))
                    result.Add(new Binding(binding.action, binding.keys.Where(used.Add).ToArray()));
            bindings = result.OrderBy(b => b.action).ToArray();
        }

        /// <summary>Binds the keys to the action, taking them from whichever actions had them.</summary>
        public void Set(InputKey action, params Key[] keys)
        {
            var clean = Clean(keys);
            foreach (var binding in bindings)
                binding.keys = binding.action == action ? clean : binding.keys.Where(k => !clean.Contains(k)).ToArray();
        }

        /// <summary>Makes these the bindings InputManager reads.</summary>
        public void Apply()
        {
            foreach (InputKey action in Enum.GetValues(typeof(InputKey))) InputManager.SetBinding(action);
            foreach (var binding in bindings) InputManager.SetBinding(binding.action, binding.keys);
        }

        public string Format(InputKey action) => Get(action).Count == 0 ? L10n.Get(SettingsCatalog.Table, "value.unbound") : string.Join(" / ", Get(action));
        /// <summary>The action's name in Settings > Controls (Settings table, key.&lt;action in lowerCamel>).</summary>
        public static string Label(InputKey action) => L10n.Get(SettingsCatalog.Table, LabelKey(action));
        public static string LabelKey(InputKey action)
        {
            string name = action.ToString();
            return "key." + char.ToLowerInvariant(name[0]) + name.Substring(1);
        }
    }
}
