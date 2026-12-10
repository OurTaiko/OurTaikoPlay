#if UNITY_STANDALONE || UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// Brings the player back to the game from the account center's authorization page in their
    /// browser, on Windows, where a program in the background may not come to the front by itself.
    ///
    /// Every time it starts, the game makes the return address (AccountCenter.ReturnScheme) a URL
    /// protocol of the player's own account (HKEY_CURRENT_USER, no administrator needed) that
    /// starts the game's own program, from where it is now, with the address as its last argument
    /// and without a window. When the player has answered, the page opens the address and the
    /// browser, after asking, starts that program. Started by the program at the front, it may
    /// choose the window at the front: it brings up the window of the game that waits for the
    /// answer (marked with a window property while it waits) and ends before anything of the game
    /// has started. The game, at the front again, asks the account center at once (LoginPanel
    /// hears the focus).
    ///
    /// The address opened with no sign-in waiting (a link on the website) brings up a game that is
    /// running, and starts the game when none is.
    ///
    /// Compiled for every desktop target and the Editor so that it is compiled where it is
    /// written; only a Windows player ever calls into Windows.
    /// </summary>
    public static class WindowsLoginReturn
    {
        /// <summary>Window properties: on every window of the game, and on the one waiting for an answer.</summary>
        const string Game = "OurTaikoPlay.Game", Waiting = "OurTaikoPlay.LoginWaiting";
        const string UnityWindow = "UnityWndClass";
        const string Classes = @"Software\Classes\";

        /// <summary>
        /// The command Windows runs for the return address. No window, no graphics and no log: the
        /// program started by it only brings a game up, and the game's own log is not its to
        /// rotate. The address is quoted and comes last; nothing reads what it says.
        /// </summary>
        public static string Command(string program) => "\"" + program + "\" -batchmode -nographics -nolog \"%1\"";

        /// <summary>Whether the program was started for the return address rather than to play.</summary>
        public static bool StartedForReturn(string[] arguments)
            => arguments.Any(argument => argument.StartsWith(AccountCenter.ReturnScheme + ":", StringComparison.OrdinalIgnoreCase));

        static bool IsWindows => Application.platform == RuntimePlatform.WindowsPlayer;

        /// <summary>
        /// The program started for the return address: brings up the game's window that waits for
        /// the answer, else any window of the game, else starts the game; then ends itself.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Deliver()
        {
            if (!IsWindows || !StartedForReturn(Environment.GetCommandLineArgs())) return;
            var window = Marked(Waiting);
            if (window == IntPtr.Zero) window = Marked(Game);
            if (window != IntPtr.Zero)
            {
                if (IsIconic(window)) ShowWindow(window, Restore);
                SetForegroundWindow(window);
            }
            else Start();
            // Not a game: nothing of one may start (its sound device, its files, its sign-in).
            Process.GetCurrentProcess().Kill();
        }

        /// <summary>
        /// The game itself, started to play: the return address is its program's from now on,
        /// wherever the game was moved or installed anew, and its window is known as a game's.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Announce()
        {
            if (!IsWindows || Application.isBatchMode) return;
            if (!Register()) Log.Warn("Online", "The login return address could not be registered; the sign-in page will not come back to the game.");
            var window = Own();
            if (window != IntPtr.Zero) SetPropW(window, Game, new IntPtr(1));
        }

        /// <summary>
        /// Marks the game's window as the one waiting for an answer. False when the return address
        /// is not this game's or the window was not found (or this is not Windows): the page is
        /// then opened as one that does not come back.
        /// </summary>
        public static bool Prepare()
        {
            if (!IsWindows || !Register()) return false;
            var window = Own();
            return window != IntPtr.Zero && SetPropW(window, Waiting, new IntPtr(1));
        }

        /// <summary>Nobody waits for an answer any more.</summary>
        public static void Done()
        {
            if (!IsWindows) return;
            var window = Own();
            if (window != IntPtr.Zero) RemovePropW(window, Waiting);
        }

        /// <summary>
        /// Makes the return address a URL protocol that runs this program. Only what differs is
        /// written. "URL Protocol" is what makes a class a protocol; the command is what it runs.
        /// </summary>
        static bool Register()
        {
            string program = Program();
            if (program == null) return false;
            string scheme = Classes + AccountCenter.ReturnScheme;
            return Keep(scheme, null, "URL:OurTaikoPlay") && Keep(scheme, "URL Protocol", "")
                && Keep(scheme + @"\shell\open\command", null, Command(program));
        }

        /// <summary>
        /// Starts the game as the player would, and lets its window take the front, which only
        /// this program, started from the front, may give.
        /// </summary>
        static void Start()
        {
            string program = Program();
            if (program == null) return;
            using var game = Process.Start(new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program) });
            if (game != null) AllowSetForegroundWindow((uint)game.Id);
        }

        /// <summary>This program's full path; null when Windows does not give it.</summary>
        static string Program()
        {
            var path = new StringBuilder(32768);
            uint length = GetModuleFileNameW(IntPtr.Zero, path, (uint)path.Capacity);
            return length == 0 || length >= path.Capacity ? null : path.ToString();
        }

        static IntPtr Next(IntPtr after) => FindWindowExW(IntPtr.Zero, after, UnityWindow, null);

        /// <summary>The first Unity window that carries a window property, of any process; zero when none does.</summary>
        static IntPtr Marked(string property)
        {
            for (var window = Next(IntPtr.Zero); window != IntPtr.Zero; window = Next(window))
                if (GetPropW(window, property) != IntPtr.Zero) return window;
            return IntPtr.Zero;
        }

        /// <summary>This process's Unity window; zero when it has none.</summary>
        static IntPtr Own()
        {
            uint me = GetCurrentProcessId();
            for (var window = Next(IntPtr.Zero); window != IntPtr.Zero; window = Next(window))
            {
                GetWindowThreadProcessId(window, out uint owner);
                if (owner == me) return window;
            }
            return IntPtr.Zero;
        }

        /// <summary>Writes a text value of the player's registry unless it already says so. False when it could not be written.</summary>
        static bool Keep(string key, string name, string value)
        {
            var kept = new StringBuilder(32768);
            int bytes = kept.Capacity * 2;
            if (RegGetValueW(CurrentUser, key, name, TextOnly, IntPtr.Zero, kept, ref bytes) == 0 && kept.ToString() == value) return true;
            return Write(key, name, value);
        }

        static bool Write(string key, string name, string value)
        {
            if (RegCreateKeyExW(CurrentUser, key, 0, null, 0, KeyWrite, IntPtr.Zero, out var opened, out _) != 0) return false;
            try { return RegSetValueExW(opened, name, 0, Text, value, (value.Length + 1) * 2) == 0; }
            finally { RegCloseKey(opened); }
        }

        /// <summary>HKEY_CURRENT_USER; the constants below are KEY_WRITE, REG_SZ, RRF_RT_REG_SZ, SW_RESTORE.</summary>
        static readonly IntPtr CurrentUser = new IntPtr(unchecked((int)0x80000001));
        const int KeyWrite = 0x20006, Text = 1, TextOnly = 2, Restore = 9;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetPropW(IntPtr window, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetPropW(IntPtr window, string name, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemovePropW(IntPtr window, string name);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool AllowSetForegroundWindow(uint process);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetModuleFileNameW(IntPtr module, StringBuilder path, uint size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegCreateKeyExW(IntPtr key, string subKey, int reserved, string type, int options, int access, IntPtr security, out IntPtr opened, out int disposition);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegSetValueExW(IntPtr key, string name, int reserved, int type, string data, int bytes);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegGetValueW(IntPtr key, string subKey, string name, int flags, IntPtr type, StringBuilder data, ref int bytes);
        [DllImport("advapi32.dll")] static extern int RegCloseKey(IntPtr key);
    }
}
#endif
