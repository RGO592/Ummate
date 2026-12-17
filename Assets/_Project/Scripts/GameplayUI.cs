using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Each playable scene owns its views and input locks. The village owns the persistent
// player data even while its scene is suspended for a visit to the ecosystem.
[DisallowMultipleComponent]
public sealed class GameplayUI : MonoBehaviour
{
    private const string VillageScene = "FarmLayout_WorkScene";
    [SerializeField] private QuickbarIconSet iconSet;

    [Header("Habitat Journal")]
    [SerializeField] private Sprite journalCover, journalPages, journalBookmark, journalClose;
    [SerializeField] private GameObject journalPrefab;
    [SerializeField] private HabitatJournalUI.HintIcons journalIcons;
    [SerializeField] private TMPro.TMP_FontAsset journalTitleFont, journalBodyFont;

    [SerializeField] private Sprite mapMarker;
    [SerializeField] private Sprite villageMap;
    [SerializeField] private Sprite forestPathMap;
    private GameplayMinimap minimap;
    private QuestWindow quest;
    private PauseMenu pause;
    private HabitatJournalUI journal;
    private TradingPostUI trading;
    private SleepTransition sleep;
    private DesignerInventoryPopup inventory;
    private CollapsibleMissionUI[] missions;
    private bool initialized;

    public static T Local<T>(Scene scene) where T : Component
    {
        if (!scene.IsValid() || !scene.isLoaded) return null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T component = root.GetComponentInChildren<T>(true);
            if (component != null) return component;
        }
        return null;
    }

    public static T PlayerData<T>(Scene scene) where T : Component
    {
        T local = Local<T>(scene);
        if (local != null || scene.name == VillageScene) return local;
        return Local<T>(SceneManager.GetSceneByName(VillageScene));
    }

    // Scene-loaded callbacks run after the scene's Awake methods. QuestWindow has
    // created the journal by then, and the HUD can draw live data on its first frame.
    private void Start() => Initialize(); // Also supports an instance enabled after scene load.

    private void Initialize()
    {
        if (initialized) return;
        initialized = true;
        Scene scene = gameObject.scene;
        Transform hud = transform.Find("InventoryTestCanvas");
        Transform bag = transform.Find("Inventory_PopupCanvas");
        Transform book = transform.Find("Quest_PopupCanvas");
        Transform menu = transform.Find("Menu_PopupCanvas");
        quest = Local<QuestWindow>(scene);
        pause = Local<PauseMenu>(scene);
        journal = quest != null ? quest.GetComponent<HabitatJournalUI>() : null;
        trading = Local<TradingPostUI>(scene);
        sleep = Local<SleepTransition>(scene);
        if (hud == null || bag == null || book == null || menu == null ||
            quest == null || pause == null || journal == null)
        {
            Debug.LogError("GameplayUI requires its designer canvases and the scene's quest and pause controllers.", this);
            if (hud != null) hud.gameObject.SetActive(false);
            return;
        }

        var display = DesignerGameplayHud.TryBind(hud, iconSet, OpenMenu);
        if (display == null)
        {
            Debug.LogError("GameplayUI could not bind the shared HUD to the scene's existing controls.", this);
            hud.gameObject.SetActive(false);
            return;
        }
        inventory = gameObject.AddComponent<DesignerInventoryPopup>();
        inventory.Bind(bag, display.GetItemIcon, CanOpenInventory, LockInventoryInput);
        // Above the HUD and trading surface, below the scene transition curtain.
        Canvas bagCanvas = bag.GetComponent<Canvas>();
        bagCanvas.overrideSorting = true;
        bagCanvas.sortingOrder = 250;
        quest.BindDesignerPopup(book.gameObject);
        journal.BindBook(journalCover, journalPages, journalBookmark, journalClose, journalTitleFont, journalBodyFont, journalPrefab, journalIcons);
        pause.BindDesignerMenu(menu.gameObject, inventory.Open, journal.Open, quest.Open);

        display.InventoryButton.onClick.AddListener(inventory.Open);
        display.QuestButton.onClick.AddListener(() =>
        {
            if (CanOpenInventory() && !inventory.IsOpen) quest.Open();
        });
        var tutorial = Local<TutorialHud>(scene);
        Transform map = transform.Find("Map_PopupCanvas");
        if (map && quest.PlayerBody)
        {
            minimap = hud.gameObject.AddComponent<GameplayMinimap>();
            minimap.Bind(quest.PlayerBody, map, mapMarker, villageMap, forestPathMap, book.Find("CloseButton"),
                () => CanOpenInventory() && !inventory.IsOpen && (tutorial || quest.enabled), LockInventoryInput);
        }

        if (tutorial)
        {
            pause.enabled = false;
            tutorial.Bind(hud, inventory, quest, journal, minimap);
            return;
        }

        missions = hud.GetComponentsInChildren<CollapsibleMissionUI>(true);
        BindMissions();
    }

    private void OnEnable()
    {
        if (missions != null) BindMissions();
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene == gameObject.scene) Initialize();
        else OnVillageChanged(scene);
    }
    private void OnSceneUnloaded(Scene scene) => OnVillageChanged(scene);

    private void OnVillageChanged(Scene scene)
    {
        if (missions != null && scene != gameObject.scene && scene.name == VillageScene) BindMissions();
    }

    private void BindMissions()
    {
        QuestLog log = PlayerData<QuestLog>(gameObject.scene);
        foreach (CollapsibleMissionUI mission in missions) mission.BindQuestLog(log);
    }

    // V02 presentation only. Both sources of supplies may change independently.
    public void SetPreparation(bool visible, bool supplies, bool tools)
    {
        if (missions != null)
            foreach (var mission in missions) mission.SetPreparation(visible, supplies, tools);
        Local<PlayerFeedbackUI>(gameObject.scene)?.ShowPreparationHint(!visible || supplies, !visible || tools);
    }

    private bool CanOpenInventory() =>
        isActiveAndEnabled && Time.timeScale > 0f && !SceneTransitionService.IsTraveling &&
        (minimap == null || !minimap.IsOpen) && !quest.IsOpen && !journal.IsOpen && !pause.IsOpen &&
        (trading == null || !trading.IsOpen) && (sleep == null || !sleep.IsSleeping);

    private void OpenMenu()
    {
        if (CanOpenInventory() && (inventory == null || !inventory.IsOpen)) pause.Open();
    }

    private IDisposable LockInventoryInput()
    {
        var lease = new InventoryInputLock();
        if (quest.InputComponents != null)
            foreach (Behaviour input in quest.InputComponents) lease.Pause(input);
        lease.Pause(quest);
        lease.Pause(journal);
        lease.Pause(pause);
        lease.Pause(trading);
        Rigidbody body = quest.PlayerBody;
        if (body != null && !body.isKinematic)
            body.linearVelocity = new Vector3(0f, body.linearVelocity.y, 0f);
        return lease;
    }

    private sealed class InventoryInputLock : IDisposable
    {
        private readonly List<Behaviour> suspended = new List<Behaviour>();

        public void Pause(Behaviour input)
        {
            if (input == null || !input.enabled) return;
            suspended.Add(input);
            input.enabled = false;
        }

        public void Dispose()
        {
            foreach (Behaviour input in suspended)
                if (input != null) input.enabled = true;
            suspended.Clear();
        }
    }
}
