package org.ourtaiko.play;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;

// Shows the account center's authorization page over the game; LoginBrowser.cs calls it. The page
// is asked for as a Custom Tab (the session extra, here without a session, is all a browser needs
// to open one): it runs in the game's own task, on top of the game. When the page goes to the
// game's return address, which the game's activity is registered for (AndroidLoginReturn.cs adds
// the intent filter), Android brings that activity back and, as it is its task's single instance
// (launchMode singleTask), closes the tab above it. A browser without Custom Tabs opens the page
// as its own and brings the game back the same way.
public final class LoginBrowser {
    private LoginBrowser() {
    }

    // Returns whether anything took the page.
    public static boolean open(Activity activity, String page) {
        Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(page));
        Bundle extras = new Bundle();
        extras.putBinder("android.support.customtabs.extra.SESSION", null);
        intent.putExtras(extras);
        try {
            activity.startActivity(intent);
            return true;
        } catch (ActivityNotFoundException nobody) {
            return false;
        }
    }
}
