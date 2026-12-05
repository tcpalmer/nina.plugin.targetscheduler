using FluentAssertions;
using NINA.Plugin.TargetScheduler.Sequencer;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Threading;

namespace NINA.Plugin.TargetScheduler.Test.Sequencer {

    [TestFixture]
    public class SchedulerProgressVMTest {

        [Test]
        public void testProgressItemListLazyCreationAndGrouping() {
            SchedulerProgressVM sut = new SchedulerProgressVM();

            sut.ProgressItemList.Should().NotBeNull();
            sut.ItemsView.Should().NotBeNull();
            sut.ItemsView.GroupDescriptions.Should().HaveCount(1);
            sut.ItemsView.GroupDescriptions[0].Should().BeOfType<PropertyGroupDescription>();
            ((PropertyGroupDescription)sut.ItemsView.GroupDescriptions[0]).PropertyName.Should().Be("Group");
        }

        [Test]
        public void testAddAppendsRowUnderCurrentGroup() {
            SchedulerProgressVM sut = new SchedulerProgressVM();
            sut.TargetStart("P1", "T1");

            sut.Add(SchedulerProgressVM.SlewLabel);

            sut.ProgressItemList.Should().HaveCount(1);
            sut.CurrentRow.Should().NotBeNull();
            sut.ProgressItemList[0].ItemName.Should().Be(SchedulerProgressVM.SlewLabel);
            sut.ProgressItemList[0].Group.Should().Be(sut.CurrentGroup);
        }

        [Test]
        public void testWaitStartSetsCurrentGroup() {
            SchedulerProgressVM sut = new SchedulerProgressVM();

            sut.WaitStart(null);

            sut.CurrentGroup.Should().StartWith("Waiting :");
        }

        [Test]
        public void testSameSwitchFilterDedupesConsecutiveSameFilter() {
            SchedulerProgressVM sut = new SchedulerProgressVM();
            sut.TargetStart("P1", "T1");

            sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");
            sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");

            sut.ProgressItemList.Should().HaveCount(1);
        }

        [Test]
        public void testSameSwitchFilterAllowsDifferentFilter() {
            SchedulerProgressVM sut = new SchedulerProgressVM();
            sut.TargetStart("P1", "T1");

            sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");
            sut.Add(SchedulerProgressVM.SwitchFilterLabel, "OIII");

            sut.ProgressItemList.Should().HaveCount(2);
            sut.ProgressItemList.Last().FilterName.Should().Be("OIII");
        }

        [Test]
        public void testSameSwitchFilterAllowsSameFilterInNewGroup() {
            SchedulerProgressVM sut = new SchedulerProgressVM();

            sut.TargetStart("P1", "T1");
            sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");

            sut.TargetStart("P2", "T2");
            sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");

            sut.ProgressItemList.Should().HaveCount(2);
        }

        [Test]
        public void testResetClearsProgressItemList() {
            SchedulerProgressVM sut = new SchedulerProgressVM();
            sut.TargetStart("P1", "T1");
            sut.Add(SchedulerProgressVM.SlewLabel);
            sut.ProgressItemList.Should().HaveCount(1);

            sut.Reset();

            sut.ProgressItemList.Should().BeEmpty();
        }

        /// <summary>
        /// Issue #21: a sequencer thread holding a NINA container lock calls Reset/Add/End while the UI thread is
        /// blocked waiting for that same lock (NINA 3.3 mini sequencer).  The progress updates must not wait on the
        /// dispatcher, otherwise neither thread can proceed.
        /// </summary>
        [Test]
        [NonParallelizable]
        public void testUpdatesDoNotWaitOnBlockedUiThread() {
            using (UiThread ui = new UiThread()) {
                SchedulerProgressVM sut = new SchedulerProgressVM(ui.Dispatcher);
                ui.Flush();

                object containerLock = new object();
                ManualResetEventSlim uiBlocked = new ManualResetEventSlim();

                Task worker = Task.Run(() => {
                    lock (containerLock) {
                        // Simulate MiniSequencer.Refresh -> GetItemsSnapshot on the UI thread
                        ui.Dispatcher.BeginInvoke(new Action(() => {
                            uiBlocked.Set();
                            lock (containerLock) { }
                        }));
                        uiBlocked.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

                        // Simulate SequenceContainer.ResetAll -> TargetSchedulerContainer.ResetProgress etc.
                        sut.TargetStart("P1", "T1");
                        sut.Add(SchedulerProgressVM.SlewLabel);
                        sut.End();
                        sut.Reset();
                        sut.TargetStart("P2", "T2");
                        sut.Add(SchedulerProgressVM.SlewLabel);
                    }
                });

                worker.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue("progress updates must not block on the UI thread");

                // Once the lock is released the queued updates are applied, in order
                ui.Flush();
                sut.ProgressItemList.Should().HaveCount(1);
                sut.ProgressItemList[0].Group.Should().StartWith("P2 / T2");
            }
        }

        [Test]
        [NonParallelizable]
        public void testQueuedUpdatesApplyInCallOrder() {
            using (UiThread ui = new UiThread()) {
                SchedulerProgressVM sut = new SchedulerProgressVM(ui.Dispatcher);

                // All calls from a background (sequencer) thread
                Task.Run(() => {
                    sut.TargetStart("P1", "T1");
                    sut.Add(SchedulerProgressVM.SlewLabel);
                    sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");
                    sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha"); // deduped
                    sut.Add(SchedulerProgressVM.TakeExposureLabel, "Ha");
                }).Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

                ui.Flush();
                sut.ProgressItemList.Select(r => r.ItemName).Should().Equal(
                    SchedulerProgressVM.SlewLabel, SchedulerProgressVM.SwitchFilterLabel, SchedulerProgressVM.TakeExposureLabel);
                sut.ProgressItemList[0].IsComplete.Should().BeTrue();
                sut.ProgressItemList[2].IsComplete.Should().BeFalse();

                // A reset queued before a new target's updates must not clear them
                Task.Run(() => {
                    sut.Reset();
                    sut.TargetStart("P2", "T2");
                    sut.Add(SchedulerProgressVM.SwitchFilterLabel, "Ha");
                }).Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

                ui.Flush();
                sut.ProgressItemList.Should().HaveCount(1);
                sut.ProgressItemList[0].ItemName.Should().Be(SchedulerProgressVM.SwitchFilterLabel);
                sut.ProgressItemList[0].Group.Should().StartWith("P2 / T2");
                sut.ItemsView.Should().NotBeNull();
            }
        }

        /// <summary>
        /// A dispatcher running on its own STA thread, standing in for the WPF UI thread.
        /// </summary>
        private sealed class UiThread : IDisposable {
            private readonly Thread thread;
            public Dispatcher Dispatcher { get; private set; }

            public UiThread() {
                using (ManualResetEventSlim started = new ManualResetEventSlim()) {
                    thread = new Thread(() => {
                        Dispatcher = Dispatcher.CurrentDispatcher;
                        started.Set();
                        Dispatcher.Run();
                    });
                    thread.IsBackground = true; // never hang the test run if a deadlock regresses
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    started.Wait();
                }
            }

            /// <summary>
            /// Wait until everything queued at Normal priority (or higher) has run.
            /// </summary>
            public void Flush() {
                Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            }

            public void Dispose() {
                Dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                thread.Join(TimeSpan.FromSeconds(2));
            }
        }
    }
}
