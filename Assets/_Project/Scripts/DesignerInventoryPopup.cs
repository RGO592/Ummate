using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Lives on the active HUD root so I can reopen the closed designer canvas.
[DisallowMultipleComponent]
public sealed class DesignerInventoryPopup : MonoBehaviour
{
    private sealed class Cell
    {
        public Image background;
        public Color normalColor;
        public Image icon;
        public TMP_Text quantity;
        public TMP_Text nameFallback;
        public Button button;
        public ItemDefinition item;
    }

    private readonly List<Cell> grid = new List<Cell>();
    private readonly Cell[] slots = new Cell[PlayerQuickbar.SlotCount];
    private readonly List<ItemDefinition> owned = new List<ItemDefinition>();
    private Transform view;
    private Func<ItemDefinition, Sprite> getIcon;
    private Func<bool> canOpen;
    private Func<IDisposable> lockInput;
    private IDisposable inputLock;
    private PlayerInventory inventory;
    private PlayerQuickbar quickbar;
    private PlayerEnergy energy;
    private ItemDefinition selected;
    private ItemDefinition nextFocus;

    internal void FocusOnNextOpen(ItemDefinition item) => nextFocus = item;
    private bool inspectingSlot;
    private int page;
    private TMP_Text itemName, description, quantityValue, tabText;
    private Image detailIcon;
    private Button use, tab;

    public bool IsOpen { get; private set; }

    public void Bind(Transform inventoryCanvas, Func<ItemDefinition, Sprite> icon,
        Func<bool> canOpen, Func<IDisposable> lockInput)
    {
        this.canOpen = canOpen;
        this.lockInput = lockInput;
        getIcon = icon;
        if (view == inventoryCanvas || inventoryCanvas == null) return;
        view = inventoryCanvas;
        var panel = (RectTransform)view.Find("PopupPanel");
        FitCanvas(panel);
        var detail = panel.Find("item_Description");
        itemName = detail.Find("ItemName").GetComponent<TMP_Text>();
        quantityValue = detail.Find("StockQuantity_Value").GetComponent<TMP_Text>();
        description = detail.Find("ItemDescription").GetComponent<TMP_Text>();
        detailIcon = detail.Find("item/icon").GetComponent<Image>();
        detailIcon.rectTransform.localScale = Vector3.one;
        detailIcon.rectTransform.anchoredPosition = Vector2.zero;
        detail.Find("Rating").gameObject.SetActive(false); // The inventory has no item-quality field.
        FitText(itemName, 268f, 70f);
        itemName.rectTransform.anchoredPosition = new Vector2(75f, itemName.rectTransform.anchoredPosition.y);
        // Expand the sample's single-line description within the existing description panel.
        FitText(description, 520f, 220f);
        description.rectTransform.anchoredPosition = new Vector2(-5f, 35f);
        description.alignment = TextAlignmentOptions.MidlineLeft;
        foreach (Graphic graphic in view.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        AddBackdrop();
        use = BindButton(detail.Find("UseButton"), UseSelected);
        BindButton(panel.Find("closebutton"), Close);
        tab = BindButton(panel.Find("tab"), NextPage);
        tabText = panel.Find("tab/InventoryText").GetComponent<TMP_Text>();
        FitText(tabText, 315f, 70f);
        foreach (Transform row in panel.Find("ItemWindowSlot/ItemSlot"))
        {
            foreach (Transform slot in row)
            {
                int index = grid.Count;
                var cell = MakeCell(slot, () => SelectItem(index));
                cell.quantity = slot.Find("QuantityText").GetComponent<TMP_Text>();
                var rect = cell.quantity.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(5f, 4f);
                rect.offsetMax = new Vector2(-5f, -4f);
                cell.quantity.alignment = TextAlignmentOptions.BottomRight;
                grid.Add(cell);
            }
        }
        var quickSlots = panel.Find("QuickSlot");
        for (int i = 0; i < slots.Length; i++)
        {
            int index = i;
            slots[i] = MakeCell(quickSlots.Find("QuickSlot_" + (i + 1)), () => SelectQuickSlot(index));
        }
        view.gameObject.SetActive(false);
    }

    private static void FitCanvas(RectTransform panel)
    {
        // The art and controls use coordinates from a 1920 × 1080 composition.
        // Keep the frame at that authored size within the canvas on wider/taller displays.
        var reference = new Vector2(1920f, 1080f);
        var scaler = panel.GetComponentInParent<CanvasScaler>(true);
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = reference;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        Vector2 size = panel.sizeDelta + Vector2.Scale(reference, panel.anchorMax - panel.anchorMin);
        Vector2 position = panel.anchoredPosition;
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = size;
        panel.anchoredPosition = position;
    }

    private static void FitText(TMP_Text text, float width, float height)
    {
        text.rectTransform.sizeDelta = new Vector2(width, height);
        text.fontSizeMax = text.fontSize;
        text.fontSizeMin = text.fontSize * 0.6f;
        text.enableAutoSizing = true;
    }

    private void AddBackdrop()
    {
        var backdrop = new GameObject("InventoryInputBlocker", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)backdrop.transform;
        rect.SetParent(view, false);
        rect.SetAsFirstSibling();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        backdrop.GetComponent<Image>().color = Color.clear;
    }

    private static Button BindButton(Transform target, UnityAction action)
    {
        var graphic = target.GetComponent<Image>();
        graphic.raycastTarget = true;
        if (!target.TryGetComponent(out Button button)) button = target.gameObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
        return button;
    }

    private static Cell MakeCell(Transform target, UnityAction action)
    {
        var cell = new Cell
        {
            background = target.GetComponent<Image>(),
            icon = target.Find("icon").GetComponent<Image>(),
            button = BindButton(target, action)
        };
        cell.icon.preserveAspect = true;
        cell.normalColor = cell.background.color;
        cell.button.transition = Selectable.Transition.None;
        return cell;
    }

    private void Update()
    {
        if (view == null || !Application.isFocused) return;
        if (IsOpen && UIEscape.WasPressed)
        {
            UIEscape.Consume();
            Close();
        }
        else if (Keyboard.current != null && Keyboard.current.iKey.wasPressedThisFrame) Toggle();
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (IsOpen || view == null || !isActiveAndEnabled || SceneTransitionService.IsTraveling ||
            (canOpen != null && !canOpen())) return;
        inventory = GameplayUI.PlayerData<PlayerInventory>(gameObject.scene);
        quickbar = inventory != null ? inventory.GetComponent<PlayerQuickbar>() : null;
        energy = inventory != null ? PlayerEnergy.For(inventory.gameObject) : null;
        inputLock = lockInput?.Invoke();
        IsOpen = true;
        page = 0;
        selected = null;
        inspectingSlot = false;
        if (inventory != null) inventory.Changed += Refresh;
        if (quickbar != null) quickbar.Changed += Refresh;
        if (energy != null) energy.Changed += RefreshUseButton;
        Refresh();
        view.gameObject.SetActive(true);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (inventory != null) inventory.Changed -= Refresh;
        if (quickbar != null) quickbar.Changed -= Refresh;
        if (energy != null) energy.Changed -= RefreshUseButton;
        if (view != null) view.gameObject.SetActive(false);
        inputLock?.Dispose();
        inputLock = null;
        inventory = null;
        quickbar = null;
        energy = null;
    }

    private void OnDisable() => Close();

    private void NextPage()
    {
        int pages = Mathf.CeilToInt((float)owned.Count / grid.Count);
        if (pages < 2) return;
        page = (page + 1) % pages;
        inspectingSlot = false;
        selected = owned[page * grid.Count];
        Refresh();
    }

    private void SelectItem(int index)
    {
        inspectingSlot = false;
        selected = grid[index].item;
        // Keep owned tools outside the nine preset slots accessible in the spare 0 slot.
        if (selected && quickbar)
        {
            int spare = PlayerQuickbar.SlotCount - 1;
            bool preset = false;
            for (int i = 0; i < spare; i++)
                if (quickbar.GetSlotItem(i) == selected) { preset = true; break; }
            if (!preset)
            {
                quickbar.AssignSlot(spare, selected);
                quickbar.SelectSlot(spare);
            }
        }
        Refresh();
    }

    private void SelectQuickSlot(int index)
    {
        if (quickbar == null) return;
        inspectingSlot = true;
        quickbar.SelectSlot(index); // Changed refreshes both the popup and the gameplay bar.
    }

    private void UseSelected()
    {
        if (IsOpen && use.interactable) ItemUseService.TryUse(inventory, energy, selected);
    }

    private void Refresh()
    {
        owned.Clear();
        if (inventory != null)
            foreach (var entry in inventory.CaptureQuantities())
                if (entry.Key != null && entry.Value > 0) owned.Add(entry.Key);
        owned.Sort((a, b) => string.CompareOrdinal(a.DisplayName, b.DisplayName));
        if (nextFocus && grid.Count > 0)
        {
            int index = owned.IndexOf(nextFocus);
            if (index >= 0)
            {
                selected = nextFocus;
                page = index / grid.Count;
            }
            nextFocus = null;
        }
        int pages = Mathf.Max(1, Mathf.CeilToInt((float)owned.Count / grid.Count));
        page = Mathf.Clamp(page, 0, pages - 1);
        if (inspectingSlot) selected = quickbar != null ? quickbar.SelectedItem : null;
        else if (selected == null || !owned.Contains(selected)) selected = owned.Count > 0 ? owned[page * grid.Count] : null;
        tabText.text = pages > 1 ? $"인벤토리 {page + 1}/{pages}" : "인벤토리";
        tab.transition = Selectable.Transition.None;
        tab.interactable = pages > 1;
        for (int i = 0; i < grid.Count; i++)
        {
            int index = page * grid.Count + i;
            ItemDefinition item = index < owned.Count ? owned[index] : null;
            DrawCell(grid[i], item, item != null && item == selected, item != null);
        }
        for (int i = 0; i < slots.Length; i++)
            DrawCell(slots[i], quickbar != null ? quickbar.GetSlotItem(i) : null,
                quickbar != null && i == quickbar.SelectedSlotIndex, quickbar != null);

        int quantity = inventory != null ? inventory.GetQuantity(selected) : 0;
        itemName.text = selected != null ? selected.DisplayName : "";
        quantityValue.text = quantity.ToString();
        description.text = selected != null ? Describe(selected) :
            inspectingSlot ? "빈 퀵슬롯입니다." : "보유한 아이템이 없습니다.";
        detailIcon.sprite = selected != null ? getIcon?.Invoke(selected) : null;
        detailIcon.enabled = detailIcon.sprite != null;
        detailIcon.preserveAspect = true;
        RefreshUseButton();
    }

    private void RefreshUseButton() =>
        use.interactable = selected != null && selected.IsUsable && energy != null && !energy.IsFull &&
            inventory != null && inventory.GetQuantity(selected) > 0;

    private string Describe(ItemDefinition item)
    {
        var lines = new List<string>(3);
        if (item.IsUsable) lines.Add($"사용하면 기운을 {item.EnergyRestore} 회복합니다.");
        if (quickbar != null)
            for (int i = 0; i < PlayerQuickbar.SlotCount; i++)
                if (quickbar.GetSlotItem(i) == item)
                {
                    lines.Add($"퀵슬롯 {(i + 1) % 10}번에서 선택할 수 있습니다.");
                    break;
                }
        if (item.CanSell) lines.Add($"기본 판매가 {item.BaseSellPrice} G");
        return string.Join("\n", lines);
    }

    private void DrawCell(Cell cell, ItemDefinition item, bool highlight, bool enabled)
    {
        cell.item = item;
        cell.icon.sprite = item != null ? getIcon?.Invoke(item) : null;
        cell.icon.enabled = cell.icon.sprite != null;
        cell.button.interactable = enabled;
        cell.background.color = highlight ? new Color(1f, 0.84f, 0.57f, cell.normalColor.a) : cell.normalColor;
        if (cell.quantity != null) cell.quantity.text = item != null ? inventory.GetQuantity(item).ToString() : "";
        bool needsName = item != null && cell.icon.sprite == null;
        if (needsName && cell.nameFallback == null)
        {
            cell.nameFallback = Instantiate(itemName, cell.background.transform, false);
            cell.nameFallback.name = "ItemNameFallback";
            var rect = cell.nameFallback.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(6, 18);
            rect.offsetMax = new Vector2(-6, -8);
            cell.nameFallback.fontSizeMin = 13f;
            cell.nameFallback.fontSizeMax = 25f;
            cell.nameFallback.alignment = TextAlignmentOptions.Center;
            cell.nameFallback.raycastTarget = false;
        }
        if (cell.nameFallback != null) cell.nameFallback.text = needsName ? item.DisplayName : "";
    }
}
