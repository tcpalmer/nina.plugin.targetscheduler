using NINA.Plugin.TargetScheduler.Database.Schema;
using NINA.Plugin.TargetScheduler.Planning.Entities;
using NINA.Plugin.TargetScheduler.Planning.Interfaces;
using NINA.Plugin.TargetScheduler.Shared.Utility;
using System;
using System.Collections.Generic;

namespace NINA.Plugin.TargetScheduler.Planning {

    public class FilterCadenceFactory {

        public FilterCadenceFactory() {
        }

        public FilterCadence Generate(IProject project, ITarget target, Target databaseTarget) {
            List<IFilterCadenceItem> filterCadences = new List<IFilterCadenceItem>();

            int exposurePlanCount = target.AllExposurePlans?.Count ?? 0;
            bool haveOverrideExposureOrder = Common.IsNotEmpty(databaseTarget.OverrideExposureOrders);

            // Restore from database records if available
            if (Common.IsNotEmpty(databaseTarget.FilterCadences)) {
                try {
                    ValidatePersistedCadence(project, databaseTarget, exposurePlanCount, haveOverrideExposureOrder);
                    databaseTarget.FilterCadences.ForEach(fc => { filterCadences.Add(new PlanningFilterCadence(fc)); });
                    return new FilterCadence(filterCadences);
                } catch (ArgumentException ex) {
                    // Persisted cadence is corrupt (e.g. duplicated rows from a prior write race, or stale reference
                    // indexes after exposure plans were changed).  Discard it and regenerate below; the next persisted
                    // update will overwrite the bad rows with a clean set.
                    TSLogger.Warning($"invalid persisted filter cadence for target {databaseTarget.Id}, regenerating: {ex.Message}");
                    filterCadences.Clear();
                }
            }

            // Generate from override list
            int order = 1;
            if (haveOverrideExposureOrder && !OverrideExposureOrderValid(databaseTarget, exposurePlanCount)) {
                TSLogger.Warning($"invalid override exposure order for target {databaseTarget.Id} (reference index out of range for {exposurePlanCount} exposure plans), ignoring it");
                haveOverrideExposureOrder = false;
            }

            if (haveOverrideExposureOrder) {
                databaseTarget.OverrideExposureOrders.ForEach((oeo) => {
                    bool next = order == 1;
                    FilterCadenceAction action = oeo.Action == OverrideExposureOrderAction.Exposure ? FilterCadenceAction.Exposure : FilterCadenceAction.Dither;
                    filterCadences.Add(new PlanningFilterCadence(order++, next, action, oeo.ReferenceIdx));
                });

                return new FilterCadence(filterCadences);
            }

            // In these two cases, we don't have a fixed cadence known beforehand.  Instead,
            // we start empty and will add exposures and dithers later as needed.
            int filterSwitchFrequency = project.FilterSwitchFrequency;
            if (filterSwitchFrequency == 0 || project.SmartExposureOrder) {
                return new FilterCadence(filterCadences);
            }

            // Otherwise, generate from (non-zero) filter switch frequency
            int idx = 0;
            order = 1;
            target.AllExposurePlans.ForEach((ep) => {
                for (int i = 0; i < filterSwitchFrequency; i++) {
                    bool next = order == 1;
                    filterCadences.Add(new PlanningFilterCadence(order++, next, FilterCadenceAction.Exposure, idx));
                }
                idx++;
            });

            return new FilterCadence(filterCadences);
        }

        /// <summary>
        /// Throw ArgumentException if the persisted cadence doesn't fit the target's current exposure plans:
        /// any exposure item referencing a nonexistent plan, or (for a fixed filter switch frequency cadence)
        /// any plan missing from the cadence.
        /// </summary>
        private void ValidatePersistedCadence(IProject project, Target databaseTarget, int exposurePlanCount, bool haveOverrideExposureOrder) {
            HashSet<int> referenced = new HashSet<int>();
            foreach (FilterCadenceItem fc in databaseTarget.FilterCadences) {
                if (fc.Action != FilterCadenceAction.Exposure) { continue; }
                if (fc.ReferenceIdx < 0 || fc.ReferenceIdx >= exposurePlanCount) {
                    throw new ArgumentException($"reference index {fc.ReferenceIdx} out of range for {exposurePlanCount} exposure plans");
                }

                referenced.Add(fc.ReferenceIdx);
            }

            // A cadence generated from a non-zero filter switch frequency always covers every exposure plan
            if (!haveOverrideExposureOrder && project.FilterSwitchFrequency > 0 && !project.SmartExposureOrder
                && referenced.Count != exposurePlanCount) {
                throw new ArgumentException($"cadence covers {referenced.Count} of {exposurePlanCount} exposure plans");
            }
        }

        private bool OverrideExposureOrderValid(Target databaseTarget, int exposurePlanCount) {
            foreach (OverrideExposureOrderItem oeo in databaseTarget.OverrideExposureOrders) {
                if (oeo.Action != OverrideExposureOrderAction.Exposure) { continue; }
                if (oeo.ReferenceIdx < 0 || oeo.ReferenceIdx >= exposurePlanCount) { return false; }
            }

            return true;
        }
    }
}