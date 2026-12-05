using LinqKit;
using NINA.Plugin.TargetScheduler.Database;
using NINA.Plugin.TargetScheduler.Database.Schema;
using NINA.Plugin.TargetScheduler.Planning.Interfaces;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.TargetScheduler.Planning.Exposures {

    public abstract class BaseExposureSelector {
        protected ITarget Target;
        protected FilterCadence FilterCadence;
        protected DitherManager DitherManager;

        /// <summary>
        /// Database IDs of the target's exposure plans at the time this selector (and its filter cadence) was
        /// created.  Persisting the cadence is refused if the target's plans have since changed, since the
        /// cadence reference indexes would then be stale.
        /// </summary>
        public IList<int> ExposurePlanIdsAtCreation { get; private set; }

        public BaseExposureSelector(ITarget target) {
            Target = target;
            ExposurePlanIdsAtCreation = target?.AllExposurePlans?.Select(ep => ep.DatabaseId).ToList();
        }

        /// <summary>
        /// Some exposure selectors need to remember the previous dither state - typically those
        /// that don't rely on a persisted FilterCadence.
        /// </summary>
        /// <param name="project"></param>
        /// <param name="target"></param>
        /// <returns></returns>
        public DitherManager GetDitherManager(IProject project, ITarget target) {
            string cacheKey = DitherManagerCache.GetCacheKey(target);
            DitherManager dm = DitherManagerCache.Get(cacheKey);
            if (dm != null) {
                return dm;
            } else {
                dm = new DitherManager(project.DitherEvery);
                DitherManagerCache.Put(dm, cacheKey);
                return dm;
            }
        }

        /// <summary>
        /// Return true if all exposure plans were rejected, otherwise false.
        /// </summary>
        /// <param name="target"></param>
        /// <returns></returns>
        public bool AllExposurePlansRejected(ITarget target) {
            bool atLeastOneAccepted = false;
            target.ExposurePlans.ForEach(e => { if (!e.Rejected) atLeastOneAccepted = true; });
            return !atLeastOneAccepted;
        }

        /// <summary>
        /// Update the target's filter cadence list, typically after an exposure is taken
        /// and the cadence is advanced.
        /// </summary>
        /// <param name="filterCadence"></param>
        public void UpdateFilterCadences(FilterCadence filterCadence) {
            // Preview runs advance the in-memory FilterCadence (see the caller's ExposureTaken /
            // PreviewPlanner) but must never persist it to the live database.
            if (Target.IsPreview) { return; }

            List<FilterCadenceItem> items = new List<FilterCadenceItem>(filterCadence.Count);
            filterCadence.List.ForEach(fci => {
                items.Add(new FilterCadenceItem {
                    TargetId = Target.DatabaseId,
                    Order = fci.Order,
                    Next = fci.Next,
                    Action = fci.Action,
                    ReferenceIdx = fci.ReferenceIdx,
                });
            });

            using (var context = GetSchedulerDatabaseContext()) {
                context.ReplaceFilterCadences(Target.DatabaseId, items, false, ExposurePlanIdsAtCreation);
            }
        }

        public virtual ISchedulerDatabaseContext GetSchedulerDatabaseContext() {
            return new SchedulerDatabaseInteraction().GetContext();
        }
    }
}