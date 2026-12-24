using System;
using System.Collections.Generic;

namespace OurTaiko
{
    /// <summary>
    /// The partner's drum in remote two-player play as it arrives: numbered batches, in any order and more than
    /// once. Only what has no gap before it can be taken. The inputs are PlayRecord's (judged chart time in ms with
    /// the judge offset taken off, and the type), and their order is kept: a resync can leave an earlier time after
    /// a later one.
    /// </summary>
    public sealed class RemoteInputs
    {
        /// <summary>A batch far beyond the last whole one is dropped; the sender sends it again.</summary>
        const int MaxWaiting = 4096;

        readonly List<(double Ms, int Type)> inputs = new List<(double, int)>();
        readonly Dictionary<uint, (IReadOnlyList<(double, int)> Inputs, double ProgressMs)> waiting
            = new Dictionary<uint, (IReadOnlyList<(double, int)>, double)>();

        /// <summary>The last batch with none missing before it; 0 before the first.</summary>
        public uint LastBatch { get; private set; }
        /// <summary>The chart time in ms up to which every input has arrived.</summary>
        public double CompleteMs { get; private set; } = double.NegativeInfinity;
        /// <summary>Every input that has arrived with none missing before it, in the order they were judged.</summary>
        public IReadOnlyList<(double Ms, int Type)> Inputs => inputs;
        /// <summary>Whether the partner's play is over and all of it is here.</summary>
        public bool IsWhole => finalBatch.HasValue && LastBatch >= finalBatch.Value;
        /// <summary>The chart time the partner's play ended at; meaningful once IsWhole.</summary>
        public double FinalMs { get; private set; }
        uint? finalBatch;

        /// <summary>Takes a batch (numbered from 1); one that is already here changes nothing.</summary>
        public void Add(uint batch, IReadOnlyList<(double Ms, int Type)> items, double progressMs)
        {
            if (batch <= LastBatch || batch - LastBatch > MaxWaiting || waiting.ContainsKey(batch)) return;
            waiting.Add(batch, (items, progressMs));
            while (waiting.Remove(LastBatch + 1, out var next))
            {
                LastBatch++;
                inputs.AddRange(next.Inputs);
                CompleteMs = Math.Max(CompleteMs, next.ProgressMs);
            }
            Close();
        }

        /// <summary>The partner's play ended with this batch, at this chart time.</summary>
        public void End(uint lastBatch, double finalMs)
        {
            if (finalBatch.HasValue) return;
            finalBatch = lastBatch;
            FinalMs = finalMs;
            Close();
        }

        void Close() { if (IsWhole) CompleteMs = Math.Max(CompleteMs, FinalMs); }
    }
}
