using System;
using System.Collections.Generic;

namespace OurTaiko
{
    // The login panel a player gets when they join (Scenes/LoginPanel), as a drum works it: the
    // ka steps through one ring of choices and the don takes the one it is on. The ring is the
    // accounts saved on this device, then playing as a guest (the left of the panel), then the
    // two ways to sign in to another account, in the browser and by QR code (the right). A new
    // account waits for the player to authorize it, asks whether to keep it on this device, and
    // then signs in; a saved one signs in at once. The panel does the work and reports back.
    public sealed class LoginPanelFlow
    {
        public enum Phase { Choose, Waiting, AskSave, Working }
        public enum Kind { Account, Guest, Browser, Qr }
        // What a key did, for the panel to act on: nothing; the cursor or the answer moved; play as
        // the saved account under the cursor; play as a guest; start the sign-in Method names;
        // open the browser page again; sign the new account in (Save says whether to keep it);
        // the wait for the player's authorization was given up; the panel closes with nobody joined.
        public enum Act { None, Moved, UseAccount, UseGuest, Authorize, Reopen, SignIn, Cancel, Close }

        public readonly struct Item
        {
            public readonly Kind Kind;
            // The saved account's place in the list; -1 for the others.
            public readonly int Account;
            // False for an account the other seat's player is playing as.
            public readonly bool Enabled;
            public Item(Kind kind, int account, bool enabled) { Kind = kind; Account = account; Enabled = enabled; }
        }

        // What preferred is for a seat that last played as a guest, and for one with no last.
        public const int PreferGuest = -1, PreferNone = -2;

        readonly List<Item> items = new List<Item>();

        public IReadOnlyList<Item> Items => items;
        public Phase State { get; private set; } = Phase.Choose;
        public int Cursor { get; private set; }
        public Item Current => items[Cursor];
        // Browser or Qr, from Waiting on.
        public Kind Method { get; private set; } = Kind.Browser;
        // AskSave's answer under the cursor: keeping it is the first.
        public bool Save { get; private set; } = true;

        // accounts: how many are saved; taken: whether the other seat plays as one; preferred:
        // the saved account the seat last played as (its index), PreferGuest or PreferNone. The
        // cursor starts on it, else on the first free account, else on signing in in the browser.
        public LoginPanelFlow(int accounts, Func<int, bool> taken, int preferred)
        {
            for (int i = 0; i < accounts; i++) items.Add(new Item(Kind.Account, i, taken == null || !taken(i)));
            items.Add(new Item(Kind.Guest, -1, true));
            items.Add(new Item(Kind.Browser, -1, true));
            items.Add(new Item(Kind.Qr, -1, true));
            int first = items.FindIndex(item => item.Kind == Kind.Account && item.Enabled);
            if (preferred >= 0 && preferred < accounts && items[preferred].Enabled) Cursor = preferred;
            else if (preferred == PreferGuest) Cursor = accounts;
            else Cursor = first >= 0 ? first : accounts + 1;
        }

        // A ka: -1 the left one, 1 the right one.
        public Act Move(int delta)
        {
            if (delta == 0) return Act.None;
            if (State == Phase.AskSave) { Save = !Save; return Act.Moved; }
            // A drum has no back key: its ka gives the wait up.
            if (State == Phase.Waiting) return Back();
            if (State != Phase.Choose) return Act.None;
            int step = delta < 0 ? -1 : 1, next = Cursor;
            do next = (next + step + items.Count) % items.Count;
            while (!items[next].Enabled);
            if (next == Cursor) return Act.None;
            Cursor = next;
            return Act.Moved;
        }

        // A tap on a choice: the cursor goes there and it is taken.
        public Act Pick(int index)
        {
            if (State != Phase.Choose || index < 0 || index >= items.Count || !items[index].Enabled) return Act.None;
            Cursor = index;
            return Confirm();
        }

        // A tap on one of AskSave's answers.
        public Act Answer(bool save)
        {
            if (State != Phase.AskSave) return Act.None;
            Save = save;
            return Confirm();
        }

        // A don.
        public Act Confirm()
        {
            switch (State)
            {
                case Phase.Choose:
                    switch (Current.Kind)
                    {
                        case Kind.Account: State = Phase.Working; return Act.UseAccount;
                        case Kind.Guest: return Act.UseGuest;
                        default: Method = Current.Kind; State = Phase.Waiting; return Act.Authorize;
                    }
                case Phase.Waiting:
                    return Method == Kind.Browser ? Act.Reopen : Act.None;
                case Phase.AskSave:
                    State = Phase.Working;
                    return Act.SignIn;
                default:
                    return Act.None;
            }
        }

        // The back key: gives up the wait for an authorization, or closes the panel. A sign-in
        // that is under way, and the question after one, are not left this way.
        public Act Back()
        {
            if (State == Phase.Waiting) { State = Phase.Choose; return Act.Cancel; }
            return State == Phase.Choose ? Act.Close : Act.None;
        }

        // The player authorized the new account: ask whether to keep it here.
        public void Authorized()
        {
            if (State != Phase.Waiting) return;
            Save = true;
            State = Phase.AskSave;
        }

        // The authorization or the sign-in did not come about: back to the choices.
        public void Failed()
        {
            if (State == Phase.Waiting || State == Phase.Working) State = Phase.Choose;
        }
    }
}
