using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MessagePipe;
using MToolKit.Knowledge.Unity;
using MToolKit.Knowledge.Unity.Presentation;
using MToolKit.Runtime.AssetLoader;
using MToolKit.Runtime.AssetLoader.Interfaces;
using MToolKit.Runtime.Localization;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Services;
using MToolKit.Runtime.Persistence;
using MToolKit.Runtime.Persistence.ES3Integration;
using MToolKit.Runtime.Persistence.Interfaces;
using MToolKit.Runtime.Persistence.Migration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VContainer;
using VContainer.Unity;

namespace MToolKit.Knowledge.Demo
{
    public sealed class KnowledgeBrowserDemo : MonoBehaviour
    {
        private const string DemoProfile = "Knowledge Workshop";
        private const string Journal = "lore.workshop-journal";
        private const string Recording = "lore.foundry-recording";
        private const string Instructions = "lore.workshop-instructions";
        private const string Library = "collections.workshop-library";

        [SerializeField] private TextAsset catalog;
        private readonly DemoKnowledgeProvider workshop = new DemoKnowledgeProvider();
        private LifetimeScope scope;
        private KnowledgePlugin plugin;
        private KnowledgeRuntime knowledge;
        private IKnowledgeNavigationService routes;
        private IKnowledgeReaderService readers;
        private ILocalizationService localization;
        private SaveSystemCoordinator coordinator;
        private ES3SaveConfig saveConfig;
        private ES3SaveService baseStore;
        private ProfileManager profiles;
        private ProfileAwareES3Service store;
        private TextMeshProUGUI status;
        private GameObject pauseMenu;
        private GameObject workshopMenu;
        private GameObject inspector;
        private GameObject archive;
        private GameObject instructionDesk;
        private bool paused;
        private float previousTimeScale;

        public void SetCatalog(TextAsset bundle) => catalog = bundle;

        private void Start() => InitializeAsync().Forget(Debug.LogException);

        private async UniTask InitializeAsync()
        {
            if (catalog == null)
                catalog = Resources.Load<TextAsset>("FoundryKnowledgeCatalog");
            if (catalog == null)
                throw new InvalidOperationException("Configure a compiled Knowledge Workshop catalog.");

            ConfigurePersistence();
            var backdrop = new GameObject("Workshop backdrop", typeof(Camera), typeof(AudioListener));
            backdrop.transform.SetParent(transform, false);
            var camera = backdrop.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(18, 25, 33, 255);
            camera.cullingMask = 0;
            var origin = MakeCanvas("Workshop", 10);
            var overlay = MakeCanvas("Knowledge overlay", 20);
            if (EventSystem.current == null)
                new GameObject("Workshop event system", typeof(EventSystem), typeof(InputSystemUIInputModule))
                    .transform.SetParent(transform);

            var template = new GameObject("Knowledge Browser", typeof(RectTransform));
            template.SetActive(false);
            template.transform.SetParent(transform);
            var browser = template.AddComponent<KnowledgeBrowserView>();
            plugin = gameObject.AddComponent<KnowledgePlugin>();
            plugin.Configure(catalog, KnowledgeSaveScope.Save, "workshop");

            scope = LifetimeScope.Create(builder =>
            {
                builder.RegisterMessagePipe();
                builder.RegisterInstance<IES3Service>(store);
                builder.RegisterInstance<IProfileManager>(profiles);
                builder.RegisterInstance<ITruncationReporter>(new TruncationReporter());
                builder.RegisterInstance(coordinator);
                builder.RegisterInstance<IKnowledgeProvider>(workshop);
                builder.RegisterInstance<IKnowledgeDynamicResolver>(new DemoEquipmentComparisonResolver(workshop));
                builder.RegisterInstance<IEnumerable<KnowledgeCollection>>(new[]
                {
                    DemoKnowledgeProvider.CreateNotesCollection(),
                    new KnowledgeCollection(Id(Library), "Workshop Library",
                        new[] { Id(Journal), Id(Recording) }, showUndiscoveredCount: true)
                });
                builder.Register<ILocalizationService, LocalizationServiceAdapter>(Lifetime.Singleton);
                builder.RegisterInstance<IRuntimeAssetService>(new RuntimeAssetService(new ResourcesAssetLoader()));
                builder.RegisterInstance(new Dictionary<ECanvasType, Transform>
                {
                    [ECanvasType.Overlay] = overlay
                });
                builder.Register<INavigationService, NavigationService>(Lifetime.Singleton);
                builder.Register(
                    resolver => new KnowledgeNavigationService(resolver.Resolve<INavigationService>(), browser, ECanvasType.Overlay),
                    Lifetime.Singleton)
                    .As<IKnowledgeNavigationService, IKnowledgeReaderService>();
                plugin.Register(builder);
            }, "Workshop services");

            if (scope.Container == null)
                throw new InvalidOperationException("Workshop failed to configure the Knowledge lifetime.");
            var cancellation = this.GetCancellationTokenOnDestroy();
            if (!profiles.ProfileExists(DemoProfile))
                profiles.CreateProfile(DemoProfile, cancellation);
            if (!await profiles.LoadProfileAsync(DemoProfile, cancellation))
                throw new InvalidOperationException("Could not open the Workshop profile.");

            await plugin.PerformRuntimeInitializationAsync(scope.Container, cancellation);
            coordinator.Start();
            coordinator.SwitchToLocalSystem();
            await coordinator.LoadAsync(cancellation);

            knowledge = scope.Container.Resolve<KnowledgeRuntime>();
            routes = scope.Container.Resolve<IKnowledgeNavigationService>();
            readers = scope.Container.Resolve<IKnowledgeReaderService>();
            localization = scope.Container.Resolve<ILocalizationService>();
            BuildWorkshop(origin);
        }

        private void ConfigurePersistence()
        {
            saveConfig = ScriptableObject.CreateInstance<ES3SaveConfig>();
            JsonUtility.FromJsonOverwrite(
                "{\"saveDirectory\":\"KnowledgeWorkshop\",\"enablePlatformCloudBackup\":false,\"autoSaveOnSceneChange\":false}",
                saveConfig);
            baseStore = new ES3SaveService(saveConfig.GetSaveFilePath(), saveConfig);
            profiles = new ProfileManager(baseStore, saveConfig);
            store = new ProfileAwareES3Service(saveConfig, profiles);
            coordinator = new SaveSystemCoordinator(store, new SaveDomainControllerRegistry(),
                new SaveDomainControllerRegistry(), saveConfig, profiles, new TruncationReporter());
        }

        private void BuildWorkshop(RectTransform origin)
        {
            workshopMenu = MakePanel(origin, "Workshop controls");
            Label(workshopMenu.transform, "Foundry workshop", 38);
            status = Label(workshopMenu.transform, "Explore the workshop and collect its research notes.", 20);
            AddButton(workshopMenu.transform, "Pause menu", () => SetPause(true));
            AddButton(workshopMenu.transform, "Entity inspector", () => SwitchPanel(inspector));
            AddButton(workshopMenu.transform, "Workshop archive", () => SwitchPanel(archive));
            AddButton(workshopMenu.transform, "Instruction desk", () => SwitchPanel(instructionDesk));
            AddButton(workshopMenu.transform, "Foundry notes collection",
                () => Run(routes.OpenCollectionAsync(Id(DemoKnowledgeProvider.CollectionId))));
            AddButton(workshopMenu.transform, "Collect foundry log", () => Discover(DemoKnowledgeProvider.NoteOneId));
            AddButton(workshopMenu.transform, "Collect annealing note", () => Discover(DemoKnowledgeProvider.NoteTwoId));
            AddButton(workshopMenu.transform, "Collect forge diary", () => Discover(DemoKnowledgeProvider.NoteThreeId));
            AddButton(workshopMenu.transform, "Study furnace temperature", RevealTemperature);
            AddButton(workshopMenu.transform, "Save progress", () => Run(SaveAsync()));
            AddButton(workshopMenu.transform, "Restore saved progress", () => Run(LoadAsync()));
            AddButton(workshopMenu.transform, "Reset current progress", () =>
            {
                knowledge.State.Reset();
                status.text = "Current workshop progress reset.";
            });

            pauseMenu = MakePanel(origin, "Pause menu");
            Label(pauseMenu.transform, "Workshop paused", 36);
            AddButton(pauseMenu.transform, "Knowledge", () => Run(routes.OpenIndexAsync()));
            AddButton(pauseMenu.transform, "Resume", () => SetPause(false));

            inspector = MakePanel(origin, "Entity inspector");
            Label(inspector.transform, "Workshop inspector", 36);
            AddLink(inspector.transform, "Iron encyclopedia entry", DemoKnowledgeProvider.IronId);
            AddLink(inspector.transform, "Workshop shears", DemoKnowledgeProvider.ShearsId);
            AddLink(inspector.transform, "Shears manufacturing recipe", DemoKnowledgeProvider.ShearsRecipeId);
            AddButton(inspector.transform, "Update mechanical density", () => Run(UpdateDensityAsync()));
            AddButton(inspector.transform, "Switch article locale", SwitchArticleLocale);
            AddButton(inspector.transform, "Return to workshop", () => SwitchPanel(workshopMenu));

            BuildArchive(origin);
            BuildInstructionDesk(origin);
            SwitchPanel(workshopMenu);
        }

        private void BuildArchive(RectTransform origin)
        {
            archive = MakePanel(origin, "Workshop archive");
            Label(archive.transform, "Workshop archive", 36);
            AddButton(archive.transform, "Workshop Library collection", () => Run(routes.OpenCollectionAsync(Id(Library))));
            AddButton(archive.transform, "Collect and read journal", () =>
            {
                knowledge.State.Discover(Id(Journal));
                OpenDocument(Journal, KnowledgeReadingMode.Paginated);
            });
            AddButton(archive.transform, "Reopen journal", () => OpenDocument(Journal, KnowledgeReadingMode.Paginated));
            AddLink(archive.transform, "Review journal in Knowledge", Journal);
            AddButton(archive.transform, "Collect foundry recording", () =>
            {
                knowledge.State.Discover(Id(Recording));
                Run(routes.OpenEntryAsync(Id(Recording)));
            });
            AddLink(archive.transform, "Reopen foundry recording", Recording);
            AddButton(archive.transform, "Return to workshop", () => SwitchPanel(workshopMenu));
        }

        private void BuildInstructionDesk(RectTransform origin)
        {
            instructionDesk = MakePanel(origin, "Instruction desk");
            Label(instructionDesk.transform, "Instruction desk", 36);
            AddButton(instructionDesk.transform, "Complete a practice cut",
                () => OpenDocument(Instructions, KnowledgeReadingMode.InformationSequence));
            AddButton(instructionDesk.transform, "Replay instructions",
                () => OpenDocument(Instructions, KnowledgeReadingMode.InformationSequence));
            AddButton(instructionDesk.transform, "Show safety reminder",
                () => OpenDocument(Instructions, KnowledgeReadingMode.InformationPopup));
            AddLink(instructionDesk.transform, "Review instructions in Knowledge", Instructions);
            AddButton(instructionDesk.transform, "Return to workshop", () => SwitchPanel(workshopMenu));
        }

        private void OpenDocument(string entry, KnowledgeReadingMode mode) =>
            Run(readers.OpenReaderAsync(Id(entry), mode, cancellationToken: this.GetCancellationTokenOnDestroy()));

        private void SwitchArticleLocale()
        {
            string current = localization.GetCurrentLocaleCode();
            string next = current != null && current.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
            if (!localization.SetNewLocale(next))
                Debug.LogWarning($"Enable the {next} locale in Unity Localization to demonstrate translated Workshop articles.");
        }

        private void Discover(string entry)
        {
            var id = Id(entry);
            if (knowledge.State.Discover(id))
                status.text = "Collected. Open Foundry notes to read it.";
            else
                status.text = "Already collected.";
        }

        private void RevealTemperature()
        {
            if (!knowledge.State.IsDiscovered(Id(DemoKnowledgeProvider.NoteOneId)))
            {
                status.text = "Collect the foundry log before studying its temperature records.";
                return;
            }

            knowledge.State.Reveal(Id(DemoKnowledgeProvider.NoteOneId), DemoKnowledgeProvider.LockedSectionId);
            status.text = "Temperature observations revealed.";
        }

        private async UniTask SaveAsync()
        {
            await coordinator.SaveAsync(this.GetCancellationTokenOnDestroy());
            status.text = coordinator.IsSaveBlocked.Value ? "Workshop progress could not be saved." : "Workshop progress saved.";
        }

        private async UniTask LoadAsync()
        {
            await coordinator.LoadAsync(this.GetCancellationTokenOnDestroy());
            status.text = coordinator.IsSaveBlocked.Value ? "Workshop progress could not be restored." : "Workshop progress restored.";
        }

        private async UniTask UpdateDensityAsync()
        {
            workshop.IncreaseIronDensity();
            await knowledge.InvalidateAsync(this.GetCancellationTokenOnDestroy());
        }

        private void AddLink(Transform parent, string caption, string entry)
        {
            var button = AddButton(parent, caption, null);
            var link = button.gameObject.AddComponent<KnowledgeLink>();
            link.Construct(routes);
            link.Bind(Id(entry));
        }

        private void SetPause(bool value)
        {
            if (paused != value)
            {
                if (value)
                {
                    previousTimeScale = Time.timeScale;
                    Time.timeScale = 0;
                }
                else
                {
                    Time.timeScale = previousTimeScale;
                }
                paused = value;
            }
            SwitchPanel(value ? pauseMenu : workshopMenu);
        }

        private void SwitchPanel(GameObject panel)
        {
            workshopMenu.SetActive(panel == workshopMenu);
            pauseMenu.SetActive(panel == pauseMenu);
            inspector.SetActive(panel == inspector);
            archive.SetActive(panel == archive);
            instructionDesk.SetActive(panel == instructionDesk);
            var first = panel.GetComponentInChildren<Button>();
            if (first != null)
                first.Select();
        }

        private RectTransform MakeCanvas(string label, int order)
        {
            var canvasObject = new GameObject(label, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;
            return (RectTransform)canvasObject.transform;
        }

        private static GameObject MakePanel(RectTransform canvas, string name)
        {
            var panel = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            var rect = (RectTransform)panel.transform;
            rect.SetParent(canvas, false);
            rect.anchorMin = new Vector2(.22f, .06f);
            rect.anchorMax = new Vector2(.78f, .94f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            panel.GetComponent<Image>().color = new Color32(27, 37, 48, 255);
            var layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(24, 24, 20, 20);
            layout.spacing = 6;
            layout.childForceExpandHeight = false;
            return panel;
        }

        private static Button AddButton(Transform parent, string caption, Action action)
        {
            var go = new GameObject(caption, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color32(47, 67, 84, 255);
            go.GetComponent<LayoutElement>().preferredHeight = 40;
            var button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            var label = Label(go.transform, caption, 20);
            var rect = label.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(10, 0);
            rect.offsetMax = new Vector2(-10, 0);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            if (action != null)
                button.onClick.AddListener(() => action());
            return button;
        }

        private static TextMeshProUGUI Label(Transform parent, string text, float size)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var label = go.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.color = Color.white;
            label.raycastTarget = false;
            return label;
        }

        private static KnowledgeId Id(string value) => new KnowledgeId(value);
        private static void Run(UniTask task) => task.Forget(Debug.LogException);

        private void OnDestroy()
        {
            if (paused)
                Time.timeScale = previousTimeScale;
            plugin?.Shutdown();
            coordinator?.Shutdown();
            scope?.Dispose();
            store?.Dispose();
            profiles?.Dispose();
            baseStore?.Dispose();
            if (saveConfig != null)
                Destroy(saveConfig);
        }
    }
}
