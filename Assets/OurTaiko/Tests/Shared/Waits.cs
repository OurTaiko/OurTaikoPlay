using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The flow tests' wait for a scene transition or a state: frames pass until the condition holds,
    /// and the test fails with the message once the real-time deadline is over.
    /// </summary>
    public static class Waits
    {
        public const float DefaultSeconds = 25;

        public static IEnumerator Until(Func<bool> condition, string message = "Timed out waiting.", float seconds = DefaultSeconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition())
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), message);
                yield return null;
            }
        }

        /// <summary>The message is read when the wait times out.</summary>
        public static IEnumerator Until(Func<bool> condition, Func<string> message, float seconds = DefaultSeconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartupAsDouble >= deadline) Assert.Fail(message());
                yield return null;
            }
        }
    }
}
