using System;

namespace OurTaiko
{
    /// <summary>
    /// The bytes of an encoded audio file that may still be on their way (Online.RangedDownload), for AudioFeed
    /// to decode as they come. Dispose lets a Read that waits go at once.
    /// </summary>
    public interface IEncodedAudio : IDisposable
    {
        long Size { get; }
        /// <summary>The bytes asked for will not come; Read gives none from there on.</summary>
        bool HasFailed { get; }
        /// <summary>
        /// Copies up to `count` bytes from `at` on, waiting for those that are not here. Fewer only at the
        /// file's end, and once it is disposed or has failed.
        /// </summary>
        int Read(long at, IntPtr buffer, int count);
    }
}
