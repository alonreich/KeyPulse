using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Expected-failure marker (MSTest has no built-in xfail). Use it instead of [TestMethod] on a
    /// regression test that asserts the CORRECT behaviour for a defect that is not fixed yet.
    ///
    /// The test still runs every time:
    ///   - it fails (defect still there)   -> reported as Skipped/Inconclusive "XFAIL QA #n: ..."
    ///                                        with the real assertion message, so the suite stays green
    ///                                        and the failure stays visible in logs\&lt;file&gt;.log.
    ///   - it passes (defect fixed)        -> reported as FAILED "XPASS QA #n", so the marker gets
    ///                                        removed and the test becomes a normal guard.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class KnownDefectAttribute : TestMethodAttribute
    {
        public KnownDefectAttribute(string reason)
        {
            Reason = reason;
        }

        /// <summary>Rank and short description, e.g. "QA #3: rollback drops preferences".</summary>
        public string Reason { get; }

        public override TestResult[] Execute(ITestMethod testMethod)
        {
            var results = base.Execute(testMethod);
            foreach (var result in results)
            {
                if (result.Outcome == UnitTestOutcome.Failed || result.Outcome == UnitTestOutcome.Error)
                {
                    var original = result.TestFailureException?.InnerException?.Message
                                   ?? result.TestFailureException?.Message
                                   ?? "(no message)";
                    result.Outcome = UnitTestOutcome.Inconclusive;
                    result.TestFailureException = new AssertInconclusiveException(
                        $"XFAIL {Reason} - known defect reproduced: {original}");
                }
                else if (result.Outcome == UnitTestOutcome.Passed)
                {
                    result.Outcome = UnitTestOutcome.Failed;
                    result.TestFailureException = new AssertFailedException(
                        $"XPASS {Reason} - the defect no longer reproduces. Replace [KnownDefect] with [TestMethod] so this test guards the fix.");
                }
            }
            return results;
        }
    }
}
