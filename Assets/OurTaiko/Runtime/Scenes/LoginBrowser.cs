using OurTaiko.Online;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace OurTaiko
{
    /// <summary>
    /// The account center's authorization page, shown to the player on the device the game runs
    /// on, and with it the way back to the game once they have answered there.
    /// <code>
    ///   iOS      the system's sign-in window (ASWebAuthenticationSession, OurTaikoLoginBrowser.mm):
    ///            it comes up over the game, is signed in to the account center wherever Safari
    ///            is, and closes by itself when the page goes to the game's return address.
    ///   Android  a Custom Tab over the game (LoginBrowser.java); the return address is the game's
    ///            activity's (AndroidLoginReturn.cs), so going to it closes the tab.
    ///   Windows  the player's browser; the return address is a URL protocol that brings the
    ///            game's window to the front (WindowsLoginReturn.cs), opened by the page that shows
    ///            the answer.
    ///   others   the player's browser, which has no way back: they return by themselves.
    /// </code>
    /// Only iOS says that its window closed (TakeReturn); everywhere else LoginPanel hears the
    /// player's return from the application's focus.
    /// </summary>
    public static class LoginBrowser
    {
        /// <summary>Shows the page the way this platform has (see the class), else in the player's browser.</summary>
        public static void Open(string page)
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (OurTaikoLoginBrowser_Open(AccountCenter.Returning(page), AccountCenter.ReturnScheme) != 0) return;
#endif
            if (OpenTab(AccountCenter.Returning(page))) return;
#if UNITY_STANDALONE && !UNITY_EDITOR
            if (WindowsLoginReturn.Prepare()) { Application.OpenURL(AccountCenter.ReturningFromBrowser(page)); return; }
#endif
            Application.OpenURL(page);
        }

        /// <summary>Whether the sign-in window is over the game.</summary>
        public static bool IsUp
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return OurTaikoLoginBrowser_IsUp() != 0;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// Whether the sign-in window has closed since this was last asked: the page sent the
        /// player back, or they closed it. Which of the two, and what they answered, is the
        /// account center's to say.
        /// </summary>
        public static bool TakeReturn()
        {
#if UNITY_IOS && !UNITY_EDITOR
            return OurTaikoLoginBrowser_TakeClosed() != 0;
#else
            return false;
#endif
        }

        /// <summary>
        /// Nobody waits for an answer any more: the sign-in window comes down, and the return
        /// address no longer brings the game's window up.
        /// </summary>
        public static void Close()
        {
#if UNITY_IOS && !UNITY_EDITOR
            OurTaikoLoginBrowser_Close();
#endif
#if UNITY_STANDALONE && !UNITY_EDITOR
            WindowsLoginReturn.Done();
#endif
        }

        /// <summary>
        /// Opens the page in a Custom Tab on Android; false elsewhere, or when the tab did not open.
        /// A platform check at run time, not #if, so that the Editor compiles this on every target.
        /// </summary>
        static bool OpenTab(string page)
        {
            if (Application.platform != RuntimePlatform.Android) return false;
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var browser = new AndroidJavaClass("org.ourtaiko.play.LoginBrowser");
            return browser.CallStatic<bool>("open", activity, page);
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int OurTaikoLoginBrowser_Open(string page, string scheme);
        [DllImport("__Internal")] static extern int OurTaikoLoginBrowser_IsUp();
        [DllImport("__Internal")] static extern int OurTaikoLoginBrowser_TakeClosed();
        [DllImport("__Internal")] static extern void OurTaikoLoginBrowser_Close();
#endif
    }
}
