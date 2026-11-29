using OurTaiko.Online;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace OurTaiko
{
    // The account center's authorization page, shown to the player on the device the game runs on.
    //
    // On iOS in the system's sign-in window (ASWebAuthenticationSession, OurTaikoLoginBrowser.mm):
    // it comes up over the game, is signed in to the account center wherever Safari is, and closes
    // by itself when the page goes to the game's return address once the player has answered
    // (AccountCenter.Returning), which leaves the player in the game. Everywhere else in the
    // player's browser, which has no way back: they return by themselves and LoginPanel hears it
    // from the application's focus.
    public static class LoginBrowser
    {
        public static void Open(string page)
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (OurTaikoLoginBrowser_Open(AccountCenter.Returning(page), AccountCenter.ReturnScheme) != 0) return;
#endif
            Application.OpenURL(page);
        }

        // Whether the sign-in window is over the game.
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

        // Whether the sign-in window has closed since this was last asked: the page sent the
        // player back, or they closed it. Which of the two, and what they answered, is the
        // account center's to say.
        public static bool TakeReturn()
        {
#if UNITY_IOS && !UNITY_EDITOR
            return OurTaikoLoginBrowser_TakeClosed() != 0;
#else
            return false;
#endif
        }

        // Takes the sign-in window down: nobody waits for an answer any more.
        public static void Close()
        {
#if UNITY_IOS && !UNITY_EDITOR
            OurTaikoLoginBrowser_Close();
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int OurTaikoLoginBrowser_Open(string page, string scheme);
        [DllImport("__Internal")] static extern int OurTaikoLoginBrowser_IsUp();
        [DllImport("__Internal")] static extern int OurTaikoLoginBrowser_TakeClosed();
        [DllImport("__Internal")] static extern void OurTaikoLoginBrowser_Close();
#endif
    }
}
