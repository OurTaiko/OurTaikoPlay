using NUnit.Framework;
using UnityEngine.InputSystem;

namespace OurTaiko.Tests
{
    /// <summary>GCKeyCode values are USB HID keyboard usages; GameControllerKeyboard names them as Input System keys.</summary>
    public sealed class HidUsageTests
    {
        [TestCase(0x04, Key.A)]
        [TestCase(0xE1, Key.LeftShift)]
        public void UsagesNameTheirKeys(int usage, Key key)
        {
            Assert.That(HidUsage.TryGetKey(usage, out var found), Is.True);
            Assert.That(found, Is.EqualTo(key));
        }
    }
}
