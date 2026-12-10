using System;
using System.Collections.Generic;
using System.IO;

namespace OurTaiko
{
    /// <summary>The folders the song library is read from: the default one and those the player configured.</summary>
    public static class SongLibraryPaths
    {
        /// <summary>How library paths compare: without case where the separator is a backslash (Windows).</summary>
        public static StringComparer Comparer => Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        /// <summary>
        /// A fully qualified path in its full form, without a trailing separator. False for any other:
        /// blank, relative or drive-relative, or with characters a path cannot have.
        /// </summary>
        public static bool TryNormalize(string path, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
            try
            {
                // IsPathRooted alone also accepts Windows drive-relative paths (C:Songs).
                if (!Path.IsPathFullyQualified(path)) return false;
                normalized = Path.GetFullPath(path);
                string root = Path.GetPathRoot(normalized);
                if (normalized.Length > root.Length)
                    normalized = normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return true;
            }
            catch (Exception error) when (error is ArgumentException || error is NotSupportedException ||
                error is IOException || error is System.Security.SecurityException) { return false; }
        }

        /// <summary>
        /// The library's folders: the default root first, then the configured ones, each once; a
        /// configured path that is not absolute is skipped with a warning. Throws ArgumentException
        /// when the default root is not absolute.
        /// </summary>
        public static string[] Resolve(string[] configured, string defaultRoot)
        {
            if (!TryNormalize(defaultRoot, out string normalizedDefault))
                throw new ArgumentException("The default song library path must be absolute.", nameof(defaultRoot));
            var paths = new List<string> { normalizedDefault };
            var seen = new HashSet<string>(Comparer) { normalizedDefault };
            foreach (string path in configured ?? Array.Empty<string>())
            {
                if (!TryNormalize(path, out string normalized))
                {
                    Log.Warn("Songs", "Skipping song library path: an absolute folder path is required.");
                    continue;
                }
                if (seen.Add(normalized)) paths.Add(normalized);
            }
            return paths.ToArray();
        }
    }
}
