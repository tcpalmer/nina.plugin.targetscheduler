using FluentAssertions;
using NINA.Plugin.TargetScheduler.Planning;
using NUnit.Framework;

namespace NINA.Plugin.TargetScheduler.Test.Planning {

    [TestFixture]
    [NonParallelizable]
    public class TargetEditGuardTest {

        [SetUp]
        public void SetUp() {
            TargetEditGuard.Instance.Clear();
        }

        [TearDown]
        public void TearDown() {
            TargetEditGuard.Instance.Clear();
        }

        [Test]
        public void testNotEditedByDefault() {
            TargetEditGuard.Instance.IsEdited(1).Should().BeFalse();
        }

        [Test]
        public void testEditOfAnotherTargetDoesNotMaskEdit() {
            TargetEditGuard.Instance.MarkEdited(1);
            TargetEditGuard.Instance.MarkEdited(2);

            TargetEditGuard.Instance.IsEdited(1).Should().BeTrue();
            TargetEditGuard.Instance.IsEdited(2).Should().BeTrue();
            TargetEditGuard.Instance.IsEdited(3).Should().BeFalse();
        }

        [Test]
        public void testClear() {
            TargetEditGuard.Instance.MarkEdited(1);
            TargetEditGuard.Instance.MarkEdited(2);
            TargetEditGuard.Instance.Clear();

            TargetEditGuard.Instance.IsEdited(1).Should().BeFalse();
            TargetEditGuard.Instance.IsEdited(2).Should().BeFalse();
        }
    }
}
