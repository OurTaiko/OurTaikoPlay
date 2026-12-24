#if UNITY_EDITOR || DEBUG
using System;
using UnityEngine;

namespace OurTaiko.Remote
{
    /// <summary>
    /// A trial of remote two-player play without a server: the song, which seat is played here, the two numbers
    /// being tried (how late the partner's strikes are shown, how long their notes take to fade), and how badly the
    /// made-up connection behaves. As JSON it is what the Editor window and OURTAIKO_REMOTE_TRIAL hand over.
    /// </summary>
    [Serializable]
    public sealed class RemoteTrialOptions
    {
        [Tooltip("A .tja on this computer; empty plays the trial's own (Editor only).")]
        public string song = "";
        public string course = "Oni", side = "single";
        [Tooltip("0: 1P, above. 1: 2P, below.")]
        public int seat;
        [Tooltip("×0.1. The partner's own scroll speed.")]
        public int partnerSpeed = PlayOptions.DefaultSpeed;
        [Tooltip("D: 100, 200, 250 or 300 ms.")]
        public int delayMs = 250;
        [Tooltip("F: how far before the judge circle the notes begin to fade, at 1920 x 1080.")]
        public int fadeDistance = (int)RemotePairMode.DefaultFade;

        [Tooltip("The partner sends every this many ms.")]
        public int batchMs = 50;
        public int latencyMs = 80, jitterMs = 30;
        [Tooltip("Batches lost and sent again 250 ms later, and batches that come twice.")]
        public int lossPercent, duplicatePercent;
        [Tooltip("From this chart time nothing arrives for that long; 0 seconds: never.")]
        public float stallAt, stallSeconds;
        [Tooltip("The same with the connection reported lost; 15 seconds or more: the partner has left.")]
        public float dropAt, dropSeconds;
        public int seed = 1;
        [Tooltip("Chart time, arrival, delay and note numbers over the lanes.")]
        public bool overlay = true;
    }
}
#endif
