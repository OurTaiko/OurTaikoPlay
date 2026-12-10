using System;
using System.Collections.Generic;

namespace OurTaiko
{
    /// <summary>
    /// The login panel a player gets when they join (Scenes/LoginPanel), as a drum works it. Its
    /// left is a ring the ka turns and the don takes from: playing as a guest, signing in to a new
    /// account, then the accounts of this device from the one used last to the one used longest
    /// ago, which closes the ring back to the guest. The cursor starts on the account used last,
    /// so the new account is one ka to its left and the guest two. Taking the new account moves
    /// the cursor to the panel's right, the two ways to sign in (in the browser, by QR code); a ka
    /// past either of them is back on the ring. A new account waits for the player to authorize
    /// it, asks whether to keep it on this device, and then signs in; one of the ring signs in at
    /// once. The panel does the work and reports back.
    /// </summary>
    public sealed class LoginPanelFlow
    {
        public enum Phase { Choose, Waiting, AskSave, Working }
        public enum Kind { Account, Guest, New, Browser, Qr }
        /// <summary>
        /// What a key did, for the panel to act on: nothing; the cursor or the answer moved; play as
        /// the account under the cursor; play as a guest; start the sign-in Method names; open the
        /// browser page again; sign the new account in (Save says whether to keep it); the wait
        /// for the player's authorization was given up; the panel closes with nobody joined.
        /// </summary>
        public enum Act { None, Moved, UseAccount, UseGuest, Authorize, Reopen, SignIn, Cancel, Close }

        public readonly struct Item
        {
            public readonly Kind Kind;
            /// <summary>The account's place in the panel's list (the one used last first); -1 for the others.</summary>
            public readonly int Account;
            /// <summary>False for an account the other seat's player is playing as.</summary>
            public readonly bool Enabled;
            public Item(Kind kind, int account, bool enabled) { Kind = kind; Account = account; Enabled = enabled; }
        }

        /// <summary>What preferred is for a seat that last played as a guest, and for one with no last.</summary>
        public const int PreferGuest = -1, PreferNone = -2;
        /// <summary>Where the ring's two fixed choices are; the accounts follow them.</summary>
        public const int GuestIndex = 0, NewIndex = 1, FirstAccount = 2;

        readonly List<Item> items = new List<Item>();

        /// <summary>The ring in its order, then the two ways to sign in.</summary>
        public IReadOnlyList<Item> Items => items;
        public int RingCount => items.Count - 2;
        public int BrowserIndex => RingCount;
        public int QrIndex => RingCount + 1;
        public Phase State { get; private set; } = Phase.Choose;
        public int Cursor { get; private set; }
        public Item Current => items[Cursor];
        public bool OnRing => Cursor < RingCount;
        /// <summary>
        /// The choice of the ring that faces the player: the one under the cursor, or the new
        /// account while the cursor is on a way to sign in to it.
        /// </summary>
        public int Front => OnRing ? Cursor : NewIndex;
        /// <summary>Browser or Qr, from Waiting on.</summary>
        public Kind Method { get; private set; } = Kind.Browser;
        /// <summary>AskSave's answer under the cursor: keeping it is the first.</summary>
        public bool Save { get; private set; } = true;

        /// <summary>
        /// The panel for one seat, its cursor on the preferred account. Without one it starts on the
        /// first free account, the one used last; with none free, on the guest for a seat that last
        /// played as one, else on the new account.
        /// </summary>
        /// <param name="accounts">How many accounts the panel lists, the one used last first.</param>
        /// <param name="taken">Whether the other seat plays as an account; null when none is taken.</param>
        /// <param name="preferred">
        /// The account the cursor starts on (whoever sits at the seat now), PreferGuest or PreferNone.
        /// </param>
        public LoginPanelFlow(int accounts, Func<int, bool> taken, int preferred)
        {
            items.Add(new Item(Kind.Guest, -1, true));
            items.Add(new Item(Kind.New, -1, true));
            for (int i = 0; i < accounts; i++) items.Add(new Item(Kind.Account, i, taken == null || !taken(i)));
            items.Add(new Item(Kind.Browser, -1, true));
            items.Add(new Item(Kind.Qr, -1, true));
            int first = items.FindIndex(item => item.Kind == Kind.Account && item.Enabled);
            if (preferred >= 0 && preferred < accounts && items[FirstAccount + preferred].Enabled) Cursor = FirstAccount + preferred;
            else if (first >= 0) Cursor = first;
            else Cursor = preferred == PreferGuest ? GuestIndex : NewIndex;
        }

        /// <summary>A ka: -1 the left one, 1 the right one.</summary>
        public Act Move(int delta)
        {
            if (delta == 0) return Act.None;
            if (State == Phase.AskSave) { Save = !Save; return Act.Moved; }
            // A drum has no back key: its ka gives the wait up.
            if (State == Phase.Waiting) return Back();
            if (State != Phase.Choose) return Act.None;
            int step = delta < 0 ? -1 : 1;
            if (!OnRing)
            {
                // Between the two ways to sign in, and past either back to the ring.
                int to = Cursor + step;
                Cursor = to == BrowserIndex || to == QrIndex ? to : NewIndex;
                return Act.Moved;
            }
            int next = Cursor;
            do next = (next + step + RingCount) % RingCount;
            while (!items[next].Enabled);
            if (next == Cursor) return Act.None;
            Cursor = next;
            return Act.Moved;
        }

        /// <summary>
        /// A tap on a choice. One of the ring that does not face the player turns to face them;
        /// the one that does, and a way to sign in, is taken.
        /// </summary>
        public Act Pick(int index)
        {
            if (State != Phase.Choose || index < 0 || index >= items.Count || !items[index].Enabled) return Act.None;
            if (index < RingCount && index != Cursor)
            {
                Cursor = index;
                return Act.Moved;
            }
            Cursor = index;
            return Confirm();
        }

        /// <summary>A tap on one of AskSave's answers.</summary>
        public Act Answer(bool save)
        {
            if (State != Phase.AskSave) return Act.None;
            Save = save;
            return Confirm();
        }

        /// <summary>A don.</summary>
        public Act Confirm()
        {
            switch (State)
            {
                case Phase.Choose:
                    switch (Current.Kind)
                    {
                        case Kind.Account: State = Phase.Working; return Act.UseAccount;
                        case Kind.Guest: return Act.UseGuest;
                        case Kind.New: Cursor = BrowserIndex; return Act.Moved;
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

        /// <summary>
        /// The back key: gives up the wait for an authorization, or closes the panel. A sign-in
        /// that is under way, and the question after one, are not left this way.
        /// </summary>
        public Act Back()
        {
            if (State == Phase.Waiting) { State = Phase.Choose; return Act.Cancel; }
            return State == Phase.Choose ? Act.Close : Act.None;
        }

        /// <summary>The player authorized the new account: ask whether to keep it here.</summary>
        public void Authorized()
        {
            if (State != Phase.Waiting) return;
            Save = true;
            State = Phase.AskSave;
        }

        /// <summary>The authorization or the sign-in did not come about: back to the choices.</summary>
        public void Failed()
        {
            if (State == Phase.Waiting || State == Phase.Working) State = Phase.Choose;
        }
    }
}
