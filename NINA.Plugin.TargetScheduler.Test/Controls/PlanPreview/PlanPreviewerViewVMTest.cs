using Moq;
using NINA.Core.Utility;
using NINA.Plugin.TargetScheduler.Controls.PlanPreview;
using NINA.Profile;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System;
using System.Threading;

namespace NINA.Plugin.TargetScheduler.Test.Controls.PlanPreview {

    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class PlanPreviewerViewVMTest {

        [Test]
        public void Dispose_RemovesProfileHandlers() {
            Mock<IProfileService> profileServiceMock = new Mock<IProfileService>();
            profileServiceMock.SetupGet(m => m.ActiveProfile.Id).Returns(Guid.NewGuid());
            profileServiceMock.SetupGet(m => m.Profiles).Returns(new AsyncObservableCollection<ProfileMeta>());

            PlanPreviewerViewVM sut = new PlanPreviewerViewVM(profileServiceMock.Object);
            profileServiceMock.VerifyAdd(m => m.ProfileChanged += It.IsAny<EventHandler>(), Times.Once);

            sut.Dispose();
            profileServiceMock.VerifyRemove(m => m.ProfileChanged -= It.IsAny<EventHandler>(), Times.Once);
        }
    }
}
