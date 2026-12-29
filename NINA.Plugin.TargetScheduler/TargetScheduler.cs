using NINA.Core.Enum;
using NINA.Core.Model;
using NINA.Core.Utility;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Image.Interfaces;
using NINA.Plugin.Interfaces;
using NINA.Plugin.TargetScheduler.API;
using NINA.Plugin.TargetScheduler.Controls.AcquiredImages;
using NINA.Plugin.TargetScheduler.Controls.DatabaseManager;
using NINA.Plugin.TargetScheduler.Controls.PlanPreview;
using NINA.Plugin.TargetScheduler.Controls.Planning;
using NINA.Plugin.TargetScheduler.Controls.Reporting;
using NINA.Plugin.TargetScheduler.Database;
using NINA.Plugin.TargetScheduler.Database.Schema;
using NINA.Plugin.TargetScheduler.Grading;
using NINA.Plugin.TargetScheduler.Sequencer;
using NINA.Plugin.TargetScheduler.Shared.Utility;
using NINA.Plugin.TargetScheduler.Symbol;
using NINA.Plugin.TargetScheduler.SyncService.Sync;
using NINA.Profile.Interfaces;
using NINA.Sequencer.Logic;
using NINA.WPF.Base.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.ViewModel;
using System;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace NINA.Plugin.TargetScheduler {

    [Export(typeof(IPluginManifest))]
    public class TargetScheduler : PluginBase, INotifyPropertyChanged {

        // Singleton event mediator for TS events (intra-plugin communication)
        private static readonly Lazy<TargetSchedulerEventMediator> lazy = new Lazy<TargetSchedulerEventMediator>(() => new TargetSchedulerEventMediator());

        public static TargetSchedulerEventMediator EventMediator { get => lazy.Value; }

        public static IImageDataFactory ImageDataFactory { get; private set; }

        // Plugin specific image file patterns
        public static readonly ImagePattern FlatSessionIdImagePattern = new ImagePattern("$$TSSESSIONID$$", "Session identifier for working with TS lights and flats", "Target Scheduler");

        public static readonly ImagePattern ProjectNameImagePattern = new ImagePattern("$$TSPROJECTNAME$$", "TS project name (if available)", "Target Scheduler");

        private static APIServer APIServer;

        private IProfileService profileService;
        private IApplicationMediator applicationMediator;
        private ISymbolBroker symbolBroker;
        private IFramingAssistantVM framingAssistantVM;
        private IDeepSkyObjectSearchVM deepSkyObjectSearchVM;
        private IPlanetariumFactory planetariumFactory;
        private IFocuserMediator focuserMediator;
        private IFilterWheelMediator filterWheelMediator;

        [ImportingConstructor]
        public TargetScheduler(IProfileService profileService,
            IOptionsVM options,
            IApplicationMediator applicationMediator,
            ISymbolBroker symbolBroker,
            IFramingAssistantVM framingAssistantVM,
            IDeepSkyObjectSearchVM deepSkyObjectSearchVM,
            IPlanetariumFactory planetariumFactory,
            IFocuserMediator focuserMediator,
            IFilterWheelMediator filterWheelMediator,
            IImageDataFactory imageDataFactory) {
            if (Properties.Settings.Default.UpdateSettings) {
                Properties.Settings.Default.Upgrade();
                Properties.Settings.Default.UpdateSettings = false;
                CoreUtil.SaveSettings(Properties.Settings.Default);
            }

            this.profileService = profileService;
            this.applicationMediator = applicationMediator;
            this.symbolBroker = symbolBroker;
            this.framingAssistantVM = framingAssistantVM;
            this.deepSkyObjectSearchVM = deepSkyObjectSearchVM;
            this.focuserMediator = focuserMediator;
            this.filterWheelMediator = filterWheelMediator;
            this.planetariumFactory = planetariumFactory;
            ImageDataFactory = imageDataFactory;

            profileService.ProfileChanged += ProfileService_ProfileChanged;

            options.AddImagePattern(FlatSessionIdImagePattern);
            options.AddImagePattern(ProjectNameImagePattern);
        }

        public override Task Initialize() {
            InitPluginHome();
            TSLogger.SetLogLevel(ProfileLogLevel(profileService));

            if (SyncEnabled(profileService)) {
                SyncManager.Instance.Start(profileService);
            }

            (bool apiEnabled, int apiPort, bool prettyPrint) = APIPrefs(profileService);
            if (apiEnabled) {
                APIServer = new APIServer(apiPort, prettyPrint, profileService, new SchedulerDatabaseInteraction());
                APIServer.Start();
            }

            SymbolPublisher.Instance.Init(symbolBroker);

            TSLogger.Info("plugin initialized");
            return Task.CompletedTask;
        }

        private void InitPluginHome() {
            if (!Directory.Exists(Common.PLUGIN_HOME)) {
                Directory.CreateDirectory(Common.PLUGIN_HOME);
            }

            SchedulerDatabaseInteraction.BackupDatabase();
        }

        public static bool SyncEnabled(IProfileService profileService) {
            ProfilePreference profilePreference = new SchedulerPlanLoader(profileService.ActiveProfile).GetProfilePreferences();
            return profilePreference.EnableSynchronization;
        }

        public static (bool enabled, int port, bool prettyPrint) APIPrefs(IProfileService profileService) {
            ProfilePreference profilePreference = new SchedulerPlanLoader(profileService.ActiveProfile).GetProfilePreferences();
            return (profilePreference.EnableAPI, profilePreference.APIPort, profilePreference.APIPrettyPrint);
        }

        public static void StartAPIServer(IProfileService profileService) {
            APIServer?.Stop();

            (bool apiEnabled, int apiPort, bool prettyPrint) = APIPrefs(profileService);
            APIServer = new APIServer(apiPort, prettyPrint, profileService, new SchedulerDatabaseInteraction());
            APIServer.Start();
        }

        public static void StopAPIServer() {
            APIServer?.Stop();
            APIServer = null;
        }

        private LogLevelEnum ProfileLogLevel(IProfileService profileService) {
            ProfilePreference profilePreference = new SchedulerPlanLoader(profileService.ActiveProfile).GetProfilePreferences();
            return profilePreference.LogLevel;
        }

        private DatabaseManagerVM databaseManagerVM;

        public DatabaseManagerVM DatabaseManagerVM {
            get => databaseManagerVM;
            set {
                databaseManagerVM = value;
                RaisePropertyChanged(nameof(DatabaseManagerVM));
            }
        }

        private PlanPreviewerViewVM planPreviewerViewVM;

        public PlanPreviewerViewVM PlanPreviewerViewVM {
            get => planPreviewerViewVM;
            set {
                planPreviewerViewVM = value;
                RaisePropertyChanged(nameof(PlanPreviewerViewVM));
            }
        }

        private TargetPlanningViewVM targetPlanningViewVM;

        public TargetPlanningViewVM TargetPlanningViewVM {
            get => targetPlanningViewVM;
            set {
                targetPlanningViewVM = value;
                RaisePropertyChanged(nameof(TargetPlanningViewVM));
            }
        }

        private ReportingManagerViewVM reportingManagerViewVM;

        public ReportingManagerViewVM ReportingManagerViewVM {
            get => reportingManagerViewVM;
            set {
                reportingManagerViewVM = value;
                RaisePropertyChanged(nameof(ReportingManagerViewVM));
            }
        }

        private AcquiredImagesManagerViewVM acquiredImagesManagerViewVM;

        public AcquiredImagesManagerViewVM AcquiredImagesManagerViewVM {
            get => acquiredImagesManagerViewVM;
            set {
                acquiredImagesManagerViewVM = value;
                RaisePropertyChanged(nameof(AcquiredImagesManagerViewVM));
            }
        }

        private bool databaseManagerIsExpanded = false;

        public bool DatabaseManagerIsExpanded {
            get { return databaseManagerIsExpanded; }
            set {
                databaseManagerIsExpanded = value;
                if (value && DatabaseManagerVM == null) {
                    DatabaseManagerVM = new DatabaseManagerVM(profileService, applicationMediator, framingAssistantVM, deepSkyObjectSearchVM, planetariumFactory);
                    DatabaseManagerVM.NavigateToReportingAction = NavigateToReporting;
                    DatabaseManagerVM.NavigateToTargetPlanningAction = NavigateToTargetPlanning;
                    DatabaseManagerVM.NavigateToProfileSummaryAction = NavigateToProfileSummary;
                }
            }
        }

        private bool planPreviewIsExpanded = false;

        public bool PlanPreviewIsExpanded {
            get { return planPreviewIsExpanded; }
            set {
                planPreviewIsExpanded = value;
                if (value && PlanPreviewerViewVM == null) {
                    PlanPreviewerViewVM = new PlanPreviewerViewVM(profileService);
                }
            }
        }

        private bool targetPlanningIsExpanded = false;

        public bool TargetPlanningIsExpanded {
            get { return targetPlanningIsExpanded; }
            set {
                targetPlanningIsExpanded = value;
                if (value && TargetPlanningViewVM == null) {
                    TargetPlanningViewVM = new TargetPlanningViewVM(profileService, deepSkyObjectSearchVM);
                }
                RaisePropertyChanged(nameof(TargetPlanningIsExpanded));
            }
        }

        private bool reportingManagerIsExpanded = false;

        public bool ReportingManagerIsExpanded {
            get { return reportingManagerIsExpanded; }
            set {
                reportingManagerIsExpanded = value;
                if (value && ReportingManagerViewVM == null) {
                    ReportingManagerViewVM = new ReportingManagerViewVM(profileService);
                }
                RaisePropertyChanged(nameof(ReportingManagerIsExpanded));
            }
        }

        private bool acquiredImagesManagerIsExpanded = false;

        public bool AcquiredImagesManagerIsExpanded {
            get { return acquiredImagesManagerIsExpanded; }
            set {
                acquiredImagesManagerIsExpanded = value;
                if (value && AcquiredImagesManagerViewVM == null) {
                    AcquiredImagesManagerViewVM = new AcquiredImagesManagerViewVM(profileService);
                }
            }
        }

        private void NavigateToReporting(string profileId, int projectId, int targetId) {
            ReportingManagerIsExpanded = true;
            ReportingManagerViewVM.SelectedProfileId = profileId;
            ReportingManagerViewVM.SelectedProjectId = projectId;
            ReportingManagerViewVM.SelectedTargetId = targetId;
        }

        private void NavigateToTargetPlanning(string profileId, int projectId, int targetId) {
            TargetPlanningIsExpanded = true;
            TargetPlanningViewVM.SelectExistingTarget(profileId, projectId, targetId);
        }

        private void NavigateToProfileSummary(string profileId) {
            ReportingManagerIsExpanded = true;
            ReportingManagerViewVM.SelectedProfileId = profileId;
            ReportingManagerViewVM.ShowProfileSummary();
        }

        private void ProcessExited(object sender, EventArgs e) {
            TSLogger.Warning($"process exited");
        }

        public override Task Teardown() {
            ImageGradingController.Instance.Shutdown();
            APIServer?.Stop();

            if (SyncManager.Instance.IsRunning) {
                SyncManager.Instance.Shutdown();
            }

            profileService.ProfileChanged -= ProfileService_ProfileChanged;
            TSLogger.Info("closing log");
            TSLogger.CloseAndFlush();
            return Task.CompletedTask;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void ProfileService_ProfileChanged(object? sender, EventArgs e) {
            TSLogger.SetLogLevel(ProfileLogLevel(profileService));

            DatabaseManagerVM?.Dispose();
            PlanPreviewerViewVM?.Dispose();

            DatabaseManagerVM = new DatabaseManagerVM(profileService, applicationMediator, framingAssistantVM, deepSkyObjectSearchVM, planetariumFactory);
            DatabaseManagerVM.NavigateToReportingAction = NavigateToReporting;
            DatabaseManagerVM.NavigateToTargetPlanningAction = NavigateToTargetPlanning;
            DatabaseManagerVM.NavigateToProfileSummaryAction = NavigateToProfileSummary;
            PlanPreviewerViewVM = new PlanPreviewerViewVM(profileService);
            TargetPlanningViewVM = new TargetPlanningViewVM(profileService, deepSkyObjectSearchVM);
            AcquiredImagesManagerViewVM = new AcquiredImagesManagerViewVM(profileService);

            RaisePropertyChanged(nameof(DatabaseManagerVM));
            RaisePropertyChanged(nameof(PlanPreviewerViewVM));
            RaisePropertyChanged(nameof(TargetPlanningViewVM));
            RaisePropertyChanged(nameof(AcquiredImagesManagerViewVM));

            if (profileService.ActiveProfile != null) {
                profileService.ActiveProfile.AstrometrySettings.PropertyChanged -= ProfileService_ProfileChanged;
                profileService.ActiveProfile.AstrometrySettings.PropertyChanged += ProfileService_ProfileChanged;

                if (SyncManager.Instance.IsRunning) {
                    SyncManager.Instance.Shutdown();
                    if (SyncEnabled(profileService)) {
                        SyncManager.Instance.Start(profileService);
                    }
                }

                APIServer?.Stop();
                APIServer = null;
                (bool apiEnabled, int apiPort, bool prettyPrint) = APIPrefs(profileService);
                if (apiEnabled) {
                    APIServer = new APIServer(apiPort, prettyPrint, profileService, new SchedulerDatabaseInteraction());
                    APIServer.Start();
                }
            }
        }
    }
}