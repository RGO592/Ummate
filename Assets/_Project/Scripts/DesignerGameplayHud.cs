using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class DesignerGameplayHud : MonoBehaviour
{
    private TMP_Text date, gold, energyText;
    private Image gauge;
    private QuickbarIconSet designerIcons, fallbackIcons;
    private DesignerQuickbar cells;
    private SpiritCommonHUD spiritGuide;
    private SleepTransition sleep;
    private PlayerQuickbar quickbar;
    private PlayerInventory inventory;
    private PlayerEnergy energy;
    private GameDay day;
    private PlayerWallet wallet;
    private PlayerMovement movement;
    private SpiritBuildModeController spiritBuild;
    private bool ready;

    public static DesignerGameplayHud TryBind(Transform hud, QuickbarIconSet icons, UnityAction openMenu)
    {
        if (!hud || openMenu == null) return null;
        var view = hud.GetComponent<DesignerGameplayHud>();
        if (view && view.ready) return view;
        if (!view) view = hud.gameObject.AddComponent<DesignerGameplayHud>();
        return view.Configure(icons, openMenu) ? view : null;
    }

    private bool Configure(QuickbarIconSet icons, UnityAction openMenu)
    {
        var scene = gameObject.scene;
        date = Find<TMP_Text>("DayPanel_2/DayText(예시)");
        gold = Find<TMP_Text>("CurrencyPanel/QuantityText");
        gauge = Find<Image>("ProfilePanel/Image/Stamina_bar");
        energyText = Find<TMP_Text>("ProfilePanel/Image/Stamina_bar/PercentageText");
        var emptyGauge = Find<Image>("ProfilePanel/Image/Stamina_bar_blank");
        var menu = Find<Button>("MenuButton");
        var dev = Find<Button>("DeveloperButton");
        var tip = transform.Find("GuideTooltip");
        var guide = DesignerGuideView.Find(tip, dev);
        if (!date || !gold || !gauge || !energyText || !emptyGauge || !menu || guide == null) return false;
        cells = new DesignerQuickbar(this, guide.MainText);
        if (!cells.Bind(transform.Find("Panel"))) return false;

        ReinforcePanel(guide.Panel);
        fallbackIcons = icons;
        designerIcons = Resources.Load<QuickbarIconSet>("DesignerItemIcons");
        movement = GameplayUI.Local<PlayerMovement>(scene);
        spiritBuild = GameplayUI.Local<SpiritBuildModeController>(scene);
        sleep = GameplayUI.Local<SleepTransition>(scene);
        // The supplied fill is sized to its 85/100 example. Use the empty track as the 100% frame.
        gauge.rectTransform.anchoredPosition = emptyGauge.rectTransform.anchoredPosition;
        gauge.rectTransform.sizeDelta = emptyGauge.rectTransform.sizeDelta;
        gauge.type = Image.Type.Filled;
        gauge.fillMethod = Image.FillMethod.Horizontal;
        gauge.fillOrigin = (int)Image.OriginHorizontal.Left;
        gauge.preserveAspect = false;
        // The example number was right-aligned in a 200x50 box outside this 143x20 track.
        RectTransform number = energyText.rectTransform;
        number.anchorMin = Vector2.zero;
        number.anchorMax = Vector2.one;
        number.offsetMin = new Vector2(8f, 0);
        number.offsetMax = new Vector2(-8f, 0);
        energyText.margin = Vector4.zero;
        energyText.alignment = TextAlignmentOptions.Center;
        // Give the digits the same dark surface over both filled and empty sections.
        var plate = new GameObject("EnergyNumberBackground", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        plate.rectTransform.SetParent(number.parent, false);
        plate.rectTransform.SetSiblingIndex(number.GetSiblingIndex());
        plate.rectTransform.sizeDelta = new Vector2(73f, 19f);
        plate.sprite = emptyGauge.sprite;
        plate.color = new Color32(25, 18, 22, 255);
        plate.raycastTarget = false;
        energyText.color = Color.white;
        energyText.fontSize = 18f;
        energyText.fontStyle |= FontStyles.Bold;
        PinCorner(transform.Find("ProfilePanel") as RectTransform, Vector2.up);
        PinCorner(transform.Find("CurrencyPanel") as RectTransform, Vector2.one);
        // The game has no character-level system. Keep the illustrated profile without its sample badge.
        transform.Find("ProfilePanel/Image (1)")?.gameObject.SetActive(false);
        // Sleep and plot status are shown by their scene controllers.
        transform.Find("SleepOverlay")?.gameObject.SetActive(false);
        transform.Find("FarmPlotStatusPanel")?.gameObject.SetActive(false);
        menu.onClick.AddListener(openMenu);
        var farmGuide = GameplayUI.Local<GuideTooltip>(scene);
        spiritGuide = GameplayUI.Local<SpiritCommonHUD>(scene);
        var forestDev = GameplayUI.Local<EcoDevToggleButton>(scene);
        if (farmGuide) farmGuide.Bind(guide);
        if (spiritGuide) spiritGuide.Bind(guide);
        if (forestDev) forestDev.Bind(guide);
        tip.gameObject.SetActive(farmGuide || spiritGuide);
        // The DEV button is only a badge now (Ctrl+D toggles): shown while DEV is on, hidden while it is off.
        dev.gameObject.SetActive((farmGuide || forestDev) && EcoDevMode.FreePlacement);
        // Empty space and display-only art must pass through to camera and construction input.
        foreach (Graphic graphic in GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        foreach (Button button in GetComponentsInChildren<Button>(true))
            if (button.targetGraphic) button.targetGraphic.raycastTarget = true;
        ready = true;
        if (isActiveAndEnabled) Subscribe();
        return true;
    }

    private T Find<T>(string path) where T : Component => transform.Find(path)?.GetComponent<T>();

    // Keep the authored silhouette, including its rounded transparent corners.
    // A second shaded pass under the panel keeps bright terrain from washing out the labels.
    internal static void ReinforcePanel(Transform panel)
    {
        var shadow = panel.gameObject.AddComponent<Shadow>();
        shadow.effectDistance = Vector2.zero;
        shadow.effectColor = new Color32(32, 23, 18, 230);
    }

    private static void PinCorner(RectTransform panel, Vector2 anchor)
    {
        if (!panel || panel.anchorMin != Vector2.zero || panel.anchorMax != Vector2.one) return;
        // Preserve the designer's 1280×720 rectangle and its inset on other aspect ratios.
        var reference = new Vector2(1280f, 720f);
        Vector2 size = panel.sizeDelta + reference;
        Vector2 position = panel.anchoredPosition + Vector2.Scale(panel.pivot - anchor, reference);
        panel.anchorMin = panel.anchorMax = anchor;
        panel.sizeDelta = size;
        panel.anchoredPosition = position;
    }

    public Sprite GetItemIcon(ItemDefinition item)
    {
        Sprite sprite = designerIcons ? designerIcons.GetIcon(item) : null;
        return sprite ? sprite : fallbackIcons ? fallbackIcons.GetIcon(item) : null;
    }

    private void OnEnable() { if (ready) Subscribe(); }

    private void Subscribe()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        PlayerEnergy.Registered += BindData;
        BindData();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => BindData();
    private void OnSceneUnloaded(Scene scene) => BindData();
    private void OnActiveSceneChanged(Scene previous, Scene current) => BindData();

    private void BindData()
    {
        UnbindData();
        var scene = gameObject.scene;
        inventory = GameplayUI.PlayerData<PlayerInventory>(scene);
        quickbar = GameplayUI.PlayerData<PlayerQuickbar>(scene);
        energy = GameplayUI.PlayerData<PlayerEnergy>(scene);
        wallet = GameplayUI.PlayerData<PlayerWallet>(scene);
        day = GameplayUI.PlayerData<GameDay>(scene);
        if (spiritGuide) spiritGuide.BindQuests(GameplayUI.PlayerData<QuestLog>(scene));
        if (inventory) inventory.Changed += DrawSlots;
        if (quickbar) quickbar.Changed += DrawSlots;
        if (energy) energy.Changed += DrawEnergy;
        if (wallet) wallet.Changed += DrawGold;
        if (day) { day.DayChanged += OnDayChanged; day.StateRestored += DrawDay; }
        DrawSlots(); DrawEnergy(); DrawDay(); DrawGold();
    }

    private void UnbindData()
    {
        if (inventory) inventory.Changed -= DrawSlots;
        if (quickbar) quickbar.Changed -= DrawSlots;
        if (energy) energy.Changed -= DrawEnergy;
        if (wallet) wallet.Changed -= DrawGold;
        if (day) { day.DayChanged -= OnDayChanged; day.StateRestored -= DrawDay; }
    }

    private void OnDayChanged(int previous, int current) => DrawDay();
    private void DrawDay() => date.text = $"{(day ? day.CurrentDay : 1)}일차";
    private void DrawGold() => gold.text = wallet ? wallet.Gold.ToString("N0") : "–";

    private void DrawEnergy()
    {
        gauge.fillAmount = energy ? (float)energy.CurrentEnergy / energy.MaxEnergy : 0f;
        energyText.text = energy ? $"{energy.CurrentEnergy}/{energy.MaxEnergy}" : "–";
    }

    private void DrawSlots()
    {
        cells.Draw(quickbar, inventory);
        ShowQuickbar();
    }

    private void ShowQuickbar()
    {
        bool show = quickbar && inventory && (!spiritBuild || !spiritBuild.IsBuildMode);
        if (cells.Panel.activeSelf != show) cells.Panel.SetActive(show);
    }

    private bool CanSelect => quickbar && quickbar.enabled && movement && movement.isActiveAndEnabled &&
        (!spiritBuild || !spiritBuild.IsBuildMode) &&
        (quickbar.isActiveAndEnabled || (spiritBuild && quickbar.gameObject.scene != gameObject.scene)) &&
        SceneManager.GetActiveScene() == gameObject.scene && Application.isFocused && Time.timeScale > 0f &&
        !SceneTransitionService.IsTraveling;

    public void SelectSlot(int index) { if (CanSelect) quickbar.SelectSlot(index); }

    // DEV Ctrl+]: one debug step of the current quest (QuestLog.DebugAdvanceCurrentMain). DEV off: nothing.
    // Village and forest alike (no quickbar needed): only in plain gameplay, never while typing. StoreScene has no
    // player movement, so it never fires there.
    private bool CanAdvanceQuest => movement && movement.isActiveAndEnabled && (!spiritBuild || !spiritBuild.IsBuildMode) &&
        SceneManager.GetActiveScene() == gameObject.scene && Application.isFocused && Time.timeScale > 0f &&
        !SceneTransitionService.IsTraveling && !EcoDevMode.TextInputFocused;
    private QuestLog questLog;
    private void ReadQuestAdvanceShortcut()
    {
        Keyboard keyboard = Keyboard.current;
        if (!EcoDevMode.FreePlacement || keyboard == null || !keyboard.rightBracketKey.wasPressedThisFrame ||
            !EcoDevMode.CtrlHeld(keyboard) || !CanAdvanceQuest) return;
        if (!questLog) questLog = FindAnyObjectByType<QuestLog>(FindObjectsInactive.Include);
        if (questLog) questLog.DebugAdvanceCurrentMain();
    }

    private void LateUpdate()
    {
        // Ctrl+D: DEV on/off. Also while paused (LateUpdate runs at time scale 0); never while typing.
        if (SceneManager.GetActiveScene() == gameObject.scene) EcoDevMode.ReadToggleShortcut();
        if (!ready) return;
        ShowQuickbar();
        cells.AnimateSelection();
        ReadQuestAdvanceShortcut();
        if (SceneManager.GetActiveScene() == gameObject.scene && (!sleep || !sleep.IsSleeping))
            PlayerEnergy.ReadDebugKeys(energy);
        if (!spiritBuild && CanSelect) quickbar.ReadInventoryTestKeys(inventory);
        // The village's quickbar reads its own keys. When suspended, only the active forest HUD may relay selection.
        if (!spiritBuild || !CanSelect || quickbar.isActiveAndEnabled || Keyboard.current == null) return;
        var keyboard = Keyboard.current;
        for (int i = 0; i < PlayerQuickbar.SlotCount; i++)
        {
            Key key = i == 9 ? Key.Digit0 : (Key)((int)Key.Digit1 + i);
            if (keyboard[key].wasPressedThisFrame) { quickbar.SelectSlot(i); break; }
        }
    }

    private void OnDisable()
    {
        if (!ready) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        PlayerEnergy.Registered -= BindData;
        UnbindData();
    }
}
