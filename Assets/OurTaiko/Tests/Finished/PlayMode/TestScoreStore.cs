using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>Every PlayMode test in this assembly uses temporary scores, options and player info.</summary>
    [SetUpFixture]
    public sealed class TestScoreStore
    {
        [OneTimeSetUp] public void UseTemporaryData() => TestData.Use();
        [OneTimeTearDown] public void RemoveTemporaryData() => TestData.Restore();
    }
}
