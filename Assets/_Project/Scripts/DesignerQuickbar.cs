using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Binds the ten authored cells, retaining their frame and key badge with consistent bounds for assigned items.
internal sealed class DesignerQuickbar
{
    private sealed class Cell
    {
        public Image frame, icon;
        public TMP_Text quantity, key, itemName;
        public RectTransform visual;
        public Vector2 startPosition, endPosition;
        public Vector3 startScale, endScale;
    }

    private readonly Cell[] cells = new Cell[PlayerQuickbar.SlotCount];
    private Sprite normal, selected;
    private Vector2 selectedOffset;
    private Vector3 selectedScale;
    private float neighborShift, progress = 1f;
    private int displayedSlot = -1;
    private readonly DesignerGameplayHud hud;
    private readonly TMP_Text koreanStyle;
    public GameObject Panel { get; private set; }

    public DesignerQuickbar(DesignerGameplayHud hud, TMP_Text koreanStyle)
    {
        this.hud = hud;
        this.koreanStyle = koreanStyle;
    }

    public bool Bind(Transform panel)
    {
        if (!panel) return false;
        Panel = panel.gameObject;
        for (int i = 0; i < cells.Length; i++)
        {
            RectTransform visual = panel.Find($"SlotRow/QuickSlotCell_{i + 1:00}/Visual") as RectTransform;
            if (!visual) return false;
            var cell = new Cell
            {
                visual = visual,
                frame = visual.Find("Background")?.GetComponent<Image>(),
                icon = visual.Find("Icon")?.GetComponent<Image>(),
                key = visual.Find("KeyBackground/KeyText")?.GetComponent<TMP_Text>()
            };
            foreach (Transform child in visual)
                if (child.name.Trim() == "QuantityText") cell.quantity = child.GetComponent<TMP_Text>();
            if (!cell.frame || !cell.icon || !cell.key || !cell.quantity) return false;
            cells[i] = cell;
        }
        selected = cells[0].frame.sprite;
        normal = cells[1].frame.sprite;
        selectedOffset = cells[0].visual.anchoredPosition;
        selectedScale = cells[0].visual.localScale;
        neighborShift = cells[1].visual.anchoredPosition.x;
        for (int i = 0; i < cells.Length; i++)
        {
            Cell cell = cells[i];
            int index = i;
            var button = cell.frame.GetComponent<Button>() ?? cell.frame.gameObject.AddComponent<Button>();
            button.targetGraphic = cell.frame;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => hud.SelectSlot(index));
            // Any inventory item can occupy any slot, even one authored with a small sample icon.
            RectTransform iconRect = cell.icon.rectTransform;
            iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = Vector2.one * 0.5f;
            iconRect.sizeDelta = new Vector2(53f, 53f);
            iconRect.anchoredPosition = new Vector2(0f, 2f);
            iconRect.localScale = Vector3.one;
            cell.key.text = ((i + 1) % 10).ToString();
        }
        return true;
    }

    public void Draw(PlayerQuickbar quickbar, PlayerInventory inventory)
    {
        if (quickbar && displayedSlot != quickbar.SelectedSlotIndex) MoveHighlight(quickbar.SelectedSlotIndex);
        for (int i = 0; i < cells.Length; i++)
        {
            Cell cell = cells[i];
            ItemDefinition item = quickbar ? quickbar.GetSlotItem(i) : null;
            // Only items the player has held at least once: a never-acquired item shows no icon, name or quantity
            // (an empty frame with its key number). Acquired items stay, even at 0.
            if (item && (!inventory || !inventory.IsUnlocked(item))) item = null;
            cell.frame.sprite = quickbar && quickbar.SelectedSlotIndex == i ? selected : normal;
            Sprite sprite = hud.GetItemIcon(item);
            cell.icon.sprite = sprite;
            cell.icon.preserveAspect = true;
            cell.icon.enabled = sprite != null;
            cell.icon.gameObject.SetActive(sprite != null);
            cell.quantity.gameObject.SetActive(item != null);
            cell.quantity.text = item && inventory ? inventory.GetQuantity(item).ToString() : "";
            if (item && !sprite && !cell.itemName)
            {
                cell.itemName = Object.Instantiate(cell.quantity, cell.frame.transform.parent);
                cell.itemName.name = "ItemName";
                // Quantity is a numeric Liberation Sans label. The guide style includes Korean item names.
                cell.itemName.font = koreanStyle.font;
                cell.itemName.fontSharedMaterial = koreanStyle.fontSharedMaterial;
                var rect = cell.itemName.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(3f, 14f);
                rect.offsetMax = new Vector2(-3f, -9f);
                rect.localScale = Vector3.one;
                cell.itemName.alignment = TextAlignmentOptions.Center;
                cell.itemName.enableAutoSizing = true;
                cell.itemName.fontSizeMin = 9f;
                cell.itemName.fontSizeMax = 16f;
                cell.itemName.raycastTarget = false;
            }
            if (cell.itemName)
            {
                cell.itemName.gameObject.SetActive(item && !sprite);
                cell.itemName.text = item && !sprite ? item.DisplayName.Replace(' ', '\n') : "";
            }
        }
    }

    private void MoveHighlight(int index)
    {
        // Slot 1 and its neighbor carry the designer's selected and adjacent poses in the source prefab.
        bool first = displayedSlot < 0;
        displayedSlot = index;
        for (int i = 0; i < cells.Length; i++)
        {
            Cell cell = cells[i];
            float x = i == index - 1 ? -neighborShift : i == index + 1 ? neighborShift : 0f;
            if (i == index) x = i == 0 ? selectedOffset.x : i == cells.Length - 1 ? -selectedOffset.x : 0f;
            cell.endPosition = new Vector2(x, i == index ? selectedOffset.y : 0f);
            cell.endScale = i == index ? selectedScale : Vector3.one;
            cell.startPosition = cell.visual.anchoredPosition;
            cell.startScale = cell.visual.localScale;
            if (first) { cell.visual.anchoredPosition = cell.endPosition; cell.visual.localScale = cell.endScale; }
        }
        progress = first ? 1f : 0f;
    }

    public void AnimateSelection()
    {
        if (progress >= 1f) return;
        progress = Mathf.Min(1f, progress + Time.unscaledDeltaTime / 0.12f);
        float t = Mathf.SmoothStep(0f, 1f, progress);
        foreach (Cell cell in cells)
        {
            cell.visual.anchoredPosition = Vector2.LerpUnclamped(cell.startPosition, cell.endPosition, t);
            cell.visual.localScale = Vector3.LerpUnclamped(cell.startScale, cell.endScale, t);
        }
    }
}
