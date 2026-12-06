using System;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using OurTaiko.Battle;

namespace OurTaiko.Tests
{
    // The game's own series, 演奏バトル, is in the game only with its content, a repository
    // mounted at Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle. Without it
    // (a fork, or anyone without access) the tests that play the series are reported as ignored,
    // with this message, and run as usual when it is there: [RequiresEnsoBattle] on a test or a
    // class, or Require() inside a test whose cases differ.
    public static class EnsoBattleContent
    {
        public const string Id = "enso_battle";
        public const string NotInstalled = "The 演奏バトル content is not installed (its submodule was not fetched)";

        public static bool Installed => BattleSeriesCatalog.Get(Id) != null;

        // The series; the calling test is ignored when its content is not installed.
        public static BattleSeries Require()
        {
            var series = BattleSeriesCatalog.Get(Id);
            if (series == null) Assert.Ignore(NotInstalled);
            return series;
        }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RequiresEnsoBattleAttribute : NUnitAttribute, IApplyToTest
    {
        public void ApplyToTest(Test test)
        {
            if (EnsoBattleContent.Installed || test.RunState == RunState.NotRunnable) return;
            test.RunState = RunState.Ignored;
            test.Properties.Set(PropertyNames.SkipReason, EnsoBattleContent.NotInstalled);
        }
    }
}
