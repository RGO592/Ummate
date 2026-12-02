using System.Collections.Generic;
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
    private DesignerGuideView guide;
    private PlayerQuickbar quickbar;
    private PlayerInventory inventory;
    private PlayerEnergy energy;
    private GameDay day;
    private PlayerWallet wallet;
    private PlayerMovement movement;
    private SpiritBuildModeController spiritBuild;
    private EnergyHUD legacyEnergy;
    private readonly List<GameObject> hidden = new List<GameObject>();
    private readonly List<(CanvasGroup group, float alpha, bool raycasts)> masks =
        new List<(CanvasGroup, float, bool)>();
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
        var farmHud = FindOriginal<InventoryTestUI>();
        var spiritHud = FindOriginal<SpiritCommonHUD>();
        Transform original = spiritHud ? spiritHud.transform : farmHud ? farmHud.transform : null;
        date = Find<TMP_Text>("DayPanel_2/DayText(예시)");
        gold = Find<TMP_Text>("CurrencyPanel/QuantityText");
        gauge = Find<Image>("ProfilePanel/Image/Stamina_bar");
        energyText = Find<TMP_Text>("ProfilePanel/Image/Stamina_bar/PercentageText");
        var emptyGauge = Find<Image>("ProfilePanel/Image/Stamina_bar_blank");
        var menu = Find<Button>("MenuButton");
        var dev = Find<Button>("DeveloperButton");
        var oldDev = original ? original.Find(spiritHud ? "DevButton" : "DeveloperButton")?.GetComponent<Button>() : null;
        var tip = transform.Find("GuideTooltip");
        var oldTip = original ? original.Find("GuideTooltip") : null;
        if (!original || !date || !gold || !gauge || !energyText || !emptyGauge || !menu ||
            !DesignerGuideView.CanBind(tip, oldTip, dev, oldDev)) return false;
        cells = new DesignerQuickbar(this, tip.Find("TooltipPanel/MainTextArea/MainText").GetComponent<TMP_Text>());
        if (!cells.Bind(transform.Find("Panel"))) return false;

        fallbackIcons = icons;
        designerIcons = Resources.Load<QuickbarIconSet>("DesignerItemIcons");
        movement = GameplayUI.Local<PlayerMovement>(scene);
        spiritBuild = GameplayUI.Local<SpiritBuildModeController>(scene);
        legacyEnergy = GameplayUI.Local<EnergyHUD>(scene);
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
        // A dark outline keeps the white digits readable across both the light fill and dark empty track.
        energyText.outlineColor = new Color32(60, 45, 45, 255);
        energyText.outlineWidth = 0.18f;
        PinCorner(transform.Find("ProfilePanel") as RectTransform, Vector2.up);
        PinCorner(transform.Find("CurrencyPanel") as RectTransform, Vector2.one);
        // The game has no character-level system. Keep the illustrated profile without its sample badge.
        transform.Find("ProfilePanel/Image (1)")?.gameObject.SetActive(false);
        // The authored sample overlay has no sleep controller. SleepTransition owns the original.
        transform.Find("SleepOverlay")?.gameObject.SetActive(false);
        menu.onClick.AddListener(openMenu);
        guide = new DesignerGuideView(tip, oldTip, dev, oldDev);
        // Empty space and display-only art must pass through to camera and construction input.
        foreach (Graphic graphic in GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        foreach (Button button in GetComponentsInChildren<Button>(true))
            if (button.targetGraphic) button.targetGraphic.raycastTarget = true;
        Hide(original.Find("DayPanel"));
        Hide(original.Find("GoldPanel"));
        Hide(original.Find("Panel"));
        Hide(original.Find("SettingsButton"));
        // Keep the real guide/developer controllers alive for gameplay and modal locks.
        Mask(oldTip);
        Mask(oldDev.transform);
        ready = true;
        if (legacyEnergy) legacyEnergy.SetDesignerPresentation(true);
        if (isActiveAndEnabled) Subscribe();
        return true;
    }

    private T Find<T>(string path) where T : Component => transform.Find(path)?.GetComponent<T>();

    private T FindOriginal<T>() where T : Component
    {
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            foreach (T component in root.GetComponentsInChildren<T>(true))
                if (!component.transform.IsChildOf(transform)) return component;
        return null;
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

    private void Hide(Transform node)
    {
        if (!node || !node.gameObject.activeSelf) return;
        hidden.Add(node.gameObject);
        node.gameObject.SetActive(false);
    }

    private void Mask(Transform node)
    {
        if (!node.TryGetComponent(out CanvasGroup group)) group = node.gameObject.AddComponent<CanvasGroup>();
        masks.Add((group, group.alpha, group.blocksRaycasts));
        group.alpha = 0f;
        group.blocksRaycasts = false;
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

    private void LateUpdate()
    {
        if (!ready) return;
        guide.Refresh();
        ShowQuickbar();
        cells.AnimateSelection();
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

    private void OnDestroy()
    {
        foreach (var state in masks)
            if (state.group) { state.group.alpha = state.alpha; state.group.blocksRaycasts = state.raycasts; }
        foreach (var obj in hidden) if (obj) obj.SetActive(true);
        if (legacyEnergy) legacyEnergy.SetDesignerPresentation(false);
    }
}
