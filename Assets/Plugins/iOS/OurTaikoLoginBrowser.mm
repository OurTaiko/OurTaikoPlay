// The account center's authorization page in the system's sign-in window, for iOS
// (ASWebAuthenticationSession; LoginBrowser.cs). The window comes up over the game and shares
// Safari's cookies, so a player signed in to the account center there is signed in here. It closes
// when the page goes to an address of the given scheme, or when the player closes it; either way
// the game only learns that it closed (TakeClosed) and asks the account center what was answered.
// All of it runs on the main thread, where Unity calls from.

#import <AuthenticationServices/AuthenticationServices.h>
#import <UIKit/UIKit.h>

@interface OurTaikoLoginWindow : NSObject <ASWebAuthenticationPresentationContextProviding>
@end

@implementation OurTaikoLoginWindow
- (ASPresentationAnchor)presentationAnchorForWebAuthenticationSession:(ASWebAuthenticationSession *)session
{
    (void)session;
    // The game's window: the key one, else whichever there is.
    UIWindow *any = nil;
    for (UIScene *scene in UIApplication.sharedApplication.connectedScenes)
    {
        if (![scene isKindOfClass:UIWindowScene.class]) continue;
        for (UIWindow *window in ((UIWindowScene *)scene).windows)
        {
            if (window.isKeyWindow) return window;
            if (any == nil) any = window;
        }
    }
    return any;
}
@end

namespace
{
    ASWebAuthenticationSession *shown = nil;
    OurTaikoLoginWindow *anchor = nil;
    // Which opening is the one up: an earlier one's end must not count as this one's.
    int32_t opening = 0;
    bool closed = false;
}

extern "C"
{
    // Takes the window down. The game asked for it, so it is not reported as closed.
    void OurTaikoLoginBrowser_Close(void)
    {
        opening++;
        ASWebAuthenticationSession *session = shown;
        shown = nil;
        [session cancel];
    }

    // Shows the page; returns whether the window came up. scheme: the addresses that end it.
    int32_t OurTaikoLoginBrowser_Open(const char *page, const char *scheme)
    {
        NSURL *address = page != NULL ? [NSURL URLWithString:[NSString stringWithUTF8String:page]] : nil;
        if (address == nil || scheme == NULL) return 0;
        OurTaikoLoginBrowser_Close();
        closed = false;
        if (anchor == nil) anchor = [[OurTaikoLoginWindow alloc] init];
        int32_t mine = opening;
        ASWebAuthenticationSession *session = [[ASWebAuthenticationSession alloc]
            initWithURL:address
            callbackURLScheme:[NSString stringWithUTF8String:scheme]
            completionHandler:^(NSURL *callback, NSError *error)
            {
                (void)callback; (void)error;
                dispatch_async(dispatch_get_main_queue(), ^
                {
                    if (opening != mine) return;
                    shown = nil;
                    closed = true;
                });
            }];
        session.presentationContextProvider = anchor;
        if (![session start]) return 0;
        shown = session;
        return 1;
    }

    int32_t OurTaikoLoginBrowser_IsUp(void)
    {
        return shown != nil ? 1 : 0;
    }

    // Whether the window closed since this was last asked, by the page or by the player.
    int32_t OurTaikoLoginBrowser_TakeClosed(void)
    {
        bool was = closed;
        closed = false;
        return was ? 1 : 0;
    }
}
