namespace OurTaiko.Chara
{
    /// <summary>
    /// Each seat's Don: the look its account chose on the website once DonDownloads has it, else
    /// the plain Don in the seat's colours (a guest's).
    /// </summary>
    public static class DonLooks
    {
        public static DonLook For(int seat) => For(seat, seat);
        /// <summary>
        /// The seat's Don standing at another side (0 1P, 1 2P) than its account's: the player of a remote room is
        /// 1P or 2P as the room has it. Colours the account has not chosen are the side's.
        /// </summary>
        public static DonLook For(int seat, int side) => DonDownloads.For(seat, side);
    }
}
