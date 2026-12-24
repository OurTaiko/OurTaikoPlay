using OurTaiko.Chara;
using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>
    /// How the two players look on this mode's screens: 1P faces right from the left and 2P the other way, each in
    /// their account's look (the partner's as RemotePartner has it).
    /// </summary>
    public static class RemotePlayers
    {
        const float PlateWidth = 408;

        /// <summary>A seat's Don with its feet at x, y of a 1920x1080 parent; null with the 3D Don turned off.</summary>
        /// <param name="partner">What the partner wears, null for the plain Don; the own one wears the account's look.</param>
        public static DonView Don(RectTransform parent, int seat, bool own, DonLook? partner, float x, float y, float scale = 1)
        {
            if (!DonStage.Enabled) return null;
            var view = DonView.Create(parent, seat == 0 ? "Don1P" : "Don2P", x, y);
            view.drawScale = scale;
            int lead = SceneSwitcher.EnsureInstance().Lead.Index();
            view.Show(own ? DonLooks.For(lead, seat) : partner ?? DonLook.Default(seat), seat == 1).SetAnim(DonAnim.EntryLoop);
            if (!own) return view;
            view.Side = seat;
            view.Seat = lead;
            return view;
        }

        /// <summary>A seat's nameplate, its top at y and centred on x.</summary>
        public static NameplateView Plate(Transform parent, int seat, PlayerInfo info, float x, float y)
        {
            var plate = Object.Instantiate(Resources.Load<NameplateView>(NameplateView.Resource), parent, false);
            plate.name = seat == 0 ? "Nameplate1P" : "Nameplate2P";
            plate.Pin(info, seat);
            plate.Place(x - PlateWidth / 2, y);
            return plate;
        }
    }
}
