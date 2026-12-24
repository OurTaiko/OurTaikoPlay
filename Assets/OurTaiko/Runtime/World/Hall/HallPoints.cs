using System;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>The hall scene's places as empty objects, put where HallPlan says by WorldSceneAssets.</summary>
    public sealed class HallPoints : MonoBehaviour
    {
        [Serializable]
        public sealed class AtCabinet
        {
            /// <summary>1P's and 2P's places at the drums, and where one is after leaving them.</summary>
            public Transform stand1, stand2, off;
            /// <summary>The three views of watching this cabinet: from behind the players, from the side, from between them.</summary>
            public Transform[] views;
            /// <summary>Where the ones who look on stand.</summary>
            public Transform audience;
            public Transform Stand(int seat) => seat == 1 ? stand1 : stand2;
        }

        public Transform entrance;
        /// <summary>By cabinet, the first being 1.</summary>
        public AtCabinet[] cabinets;
        public AtCabinet Of(int cabinet) => cabinets[cabinet - 1];
    }
}
