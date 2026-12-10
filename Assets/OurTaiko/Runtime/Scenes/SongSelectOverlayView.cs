using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The CourseSelect.Enso scene owns the global chrome: the 2P invite. The arcade's timer is not
    /// shown (user decision: the simulator does not limit the player's time), nor its QR chip.
    /// </summary>
    public sealed class SongSelectOverlayView : MonoBehaviour
    {
        public Image inviteBubble;
        public TextMeshProUGUI invitePlayer;
        public TextMeshProUGUI inviteMessage;
    }
}
