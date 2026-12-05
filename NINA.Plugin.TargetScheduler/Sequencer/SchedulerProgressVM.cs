using NINA.Core.Utility;
using NINA.Plugin.TargetScheduler.Util;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace NINA.Plugin.TargetScheduler.Sequencer {

    public class SchedulerProgressVM : BaseINPC {
        public const string SlewLabel = "Slew";
        public const string BeforeTargetLabel = "BeforeTarget";
        public const string SwitchFilterLabel = "SwitchFilter";
        public const string TakeExposureLabel = "TakeExposure";
        public const string PausedLabel = "Paused";
        public const string DitherLabel = "Dither";

        // All state changes (the collection, CurrentRow, CurrentGroup) happen on the dispatcher (UI) thread so the
        // collection view stays dispatcher-affine (issue #7).  Callers on sequencer threads must never *wait* for
        // the dispatcher though: NINA may be holding a sequence container lock that the UI thread also needs (e.g.
        // ResetAll -> ResetProgress -> Reset while the 3.3 mini sequencer calls GetItemsSnapshot), which deadlocks
        // (issue #21).  So every change is queued with BeginInvoke.  The dispatcher runs queued operations of the
        // same priority in FIFO order, so updates are applied in call order.
        private readonly Dispatcher dispatcher;

        public SchedulerProgressVM() : this(Application.Current?.Dispatcher) {
        }

        public SchedulerProgressVM(Dispatcher dispatcher) {
            this.dispatcher = dispatcher;

            // Create the collection and its default view on the UI thread.  Queued first, so it precedes any update.
            Post(() => {
                progressItemList = new ProgressCollection();
                itemsView = CollectionViewSource.GetDefaultView(progressItemList);
                itemsView.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
                RaisePropertyChanged(nameof(ItemsView));
            });
        }

        private ProgressCollection progressItemList;

        /// <summary>
        /// The progress rows.  Only read this on the UI thread (or after the dispatcher has drained):
        /// updates are applied asynchronously on the dispatcher.
        /// </summary>
        public ProgressCollection ProgressItemList {
            get => progressItemList;
        }

        /// <summary>
        /// Run the action on the dispatcher (UI) thread without waiting for it.  Runs inline when already on
        /// the dispatcher thread or when there is no dispatcher (e.g. headless test runs).
        /// </summary>
        private void Post(Action action) {
            if (dispatcher == null || dispatcher.CheckAccess()) {
                action();
            } else {
                dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
            }
        }

        private ICollectionView itemsView;

        public ICollectionView ItemsView {
            get => itemsView;
        }

        // Only touched on the dispatcher thread (inside Post)
        public SchedulerProgressRow CurrentRow = null;
        public string CurrentGroup = null;

        private void EndCurrent() {
            if (CurrentRow != null) {
                CurrentRow.Finish();
            }
        }

        public void WaitStart(DateTime? waitUntil) {
            string group = $"Waiting : {DateTime.Now.ToString(Utils.DateFMT)} -> {waitUntil?.ToString(Utils.DateFMT)}";
            Post(() => {
                EndCurrent();
                CurrentGroup = group;
            });
        }

        public void TargetStart(string projectName, string targetName) {
            string group = $"{projectName} / {targetName} : {DateTime.Now.ToString(Utils.DateFMT)}";
            Post(() => {
                EndCurrent();
                CurrentGroup = group;
            });
        }

        public void Add(string name, string filter = "") {
            Post(() => {
                // Checked here (in queue order, on the UI thread) rather than on the caller's thread
                if (SameSwitchFilter(name, filter)) { return; }

                EndCurrent();
                CurrentRow = new SchedulerProgressRow(CurrentGroup, name, filter);
                progressItemList.Add(CurrentRow);

                RaisePropertyChanged(nameof(ItemsView));
            });
        }

        private bool SameSwitchFilter(string name, string filter) {
            if (name != SwitchFilterLabel) { return false; }

            foreach (var item in progressItemList.Reverse()) {
                if (!item.Group.Equals(CurrentGroup)) return false;
                if (item.ItemName == SwitchFilterLabel) {
                    return item.FilterName == filter;
                }
            }

            return false;
        }

        public void End() {
            Post(() => {
                EndCurrent();
                CurrentRow = null;
                CurrentGroup = null;
                RaisePropertyChanged(nameof(ItemsView));
            });
        }

        public void Reset() {
            Post(() => {
                progressItemList.Clear();
                RaisePropertyChanged(nameof(ItemsView));
            });
        }
    }

    // A plain ObservableCollection: SchedulerProgressVM only mutates it on the dispatcher thread (see Post).
    // AsyncObservableCollection is deliberately not used since it marshals with a synchronous Send, which would
    // reintroduce a blocking wait on the UI thread (issue #21).
    public class ProgressCollection : ObservableCollection<SchedulerProgressRow> { }

    public class SchedulerProgressRow : BaseINPC {

        public SchedulerProgressRow(string group, string itemName, string filterName) {
            this.Group = group;
            this.ItemName = itemName;
            this.FilterName = filterName;

            StartTime = DateTime.Now;
            IsComplete = false;
        }

        public void Finish() {
            EndTime = DateTime.Now;
            IsComplete = true;
            RaiseAllPropertiesChanged();
        }

        public string Group { get; private set; }
        public string ItemName { get; private set; }
        public string FilterName { get; private set; }
        public DateTime StartTime { get; private set; }
        public DateTime EndTime { get; set; }
        public bool IsComplete { get; set; }
        public GeometryGroup Complete { get => Application.Current?.TryFindResource("CheckedSVG") as GeometryGroup; }
    }
}