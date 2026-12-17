using System;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInventory))]
public sealed class PlayerQuickbar : MonoBehaviour
{
    public const int SlotCount = 10;
    [SerializeField] private ItemDefinition[] slots = new ItemDefinition[SlotCount];
    [SerializeField, Range(0, SlotCount - 1)] private int selectedSlotIndex;
    private PlayerInventory inventory;
    public event Action Changed;

    // Code uses zero-based indices; key 0 selects the tenth slot.
    public int SelectedSlotIndex => selectedSlotIndex;
    public int SelectedSlotNumber => selectedSlotIndex + 1;
    public ItemDefinition SelectedItem => GetSlotItem(selectedSlotIndex);
    public int SelectedQuantity => Inventory.GetQuantity(SelectedItem);
    public bool HasAxeEquipped => SelectedItem != null && SelectedItem.IsAxe && SelectedQuantity > 0;
    private PlayerInventory Inventory => inventory != null ? inventory : (inventory = GetComponent<PlayerInventory>());
    // The scene's authored slots. New games start empty; saves from before slots were saved load this layout.
    private ItemDefinition[] authoredSlots;

    private void Awake()
    {
        SnapshotAuthored();
        Inventory.FirstAcquired += PlaceNewItem;
    }

    private void SnapshotAuthored()
    {
        if (authoredSlots != null) return;
        if (slots == null || slots.Length != SlotCount) Array.Resize(ref slots, SlotCount);
        authoredSlots = (ItemDefinition[])slots.Clone();
    }

    // Direct scene Play (no save applied): the authored sample slots are not acquired items. Drop every slot item
    // never held so the bar starts empty and first acquisitions fill it from the front, as in a new game. Legacy
    // saves still restore the authored layout from the snapshot taken in Awake; loads that ran first are untouched
    // (their slot items are all unlocked).
    private void Start()
    {
        bool cleared = false;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null && !Inventory.IsUnlocked(slots[i])) { slots[i] = null; cleared = true; }
        if (cleared) Changed?.Invoke();
    }

    private void OnDestroy()
    {
        if (inventory != null) inventory.FirstAcquired -= PlaceNewItem;
    }

    // An item held for the first time takes the first empty slot. Assigned slots are never replaced; with all ten
    // full it stays in the inventory only.
    private void PlaceNewItem(ItemDefinition item)
    {
        if (item == null || Array.IndexOf(slots, item) >= 0) return;
        int empty = Array.IndexOf(slots, null);
        if (empty >= 0) AssignSlot(empty, item);
    }

    public ItemDefinition[] CaptureSlots() => (ItemDefinition[])slots.Clone();

    // Load / new game. null = a save from before slots were saved: the scene's authored layout.
    public void RestoreSlots(ItemDefinition[] saved)
    {
        SnapshotAuthored();
        ItemDefinition[] source = saved ?? authoredSlots ?? new ItemDefinition[SlotCount];
        for (int i = 0; i < SlotCount; i++) slots[i] = i < source.Length ? source[i] : null;
        Changed?.Invoke();
    }

    public System.Collections.Generic.IEnumerable<ItemDefinition> AuthoredSlotItems()
    {
        SnapshotAuthored();
        if (authoredSlots == null) yield break;
        foreach (ItemDefinition item in authoredSlots) if (item != null) yield return item;
    }

    private void OnValidate()
    {
        if (slots == null || slots.Length != SlotCount) Array.Resize(ref slots, SlotCount);
        selectedSlotIndex = Mathf.Clamp(selectedSlotIndex, 0, SlotCount - 1);
    }

    private void Update()
    {
        if (!Application.isFocused || SceneTransitionService.IsTraveling) return;
        Keyboard keyboard = Keyboard.current;
        int numberSlot = -1;
        if (keyboard != null)
        {
            if (keyboard.digit1Key.wasPressedThisFrame) numberSlot = 0;
            else if (keyboard.digit2Key.wasPressedThisFrame) numberSlot = 1;
            else if (keyboard.digit3Key.wasPressedThisFrame) numberSlot = 2;
            else if (keyboard.digit4Key.wasPressedThisFrame) numberSlot = 3;
            else if (keyboard.digit5Key.wasPressedThisFrame) numberSlot = 4;
            else if (keyboard.digit6Key.wasPressedThisFrame) numberSlot = 5;
            else if (keyboard.digit7Key.wasPressedThisFrame) numberSlot = 6;
            else if (keyboard.digit8Key.wasPressedThisFrame) numberSlot = 7;
            else if (keyboard.digit9Key.wasPressedThisFrame) numberSlot = 8;
            else if (keyboard.digit0Key.wasPressedThisFrame) numberSlot = 9;
        }
        // Slots: number keys here, or a left click on the quickbar. The mouse wheel zooms the
        // camera instead (CameraFollow; the build modes zoom their own cameras).
        if (numberSlot >= 0) SelectSlot(numberSlot);
        // E uses the selected item (recovery potion). This component is in the modal / build-mode input lock lists,
        // so E does nothing while the trading post, build mode or sleep has input paused.
        if (keyboard != null && keyboard.eKey.wasPressedThisFrame) TryUseSelected(notifyIfNotUsable: true);
    }

    private static bool DevTestKeysEnabled => EcoDevMode.FreePlacement;

    // The village HUD invokes these test inputs while the quickbar is unlocked.
    internal string ReadInventoryTestKeys(PlayerInventory targetInventory)
    {
        Keyboard keyboard = Keyboard.current;
        // Test grants only with DEV on (the forest DEV toggle), never in an ordinary game.
        if (!DevTestKeysEnabled || !Application.isFocused || keyboard == null || targetInventory == null) return null;
        if (keyboard.tKey.wasPressedThisFrame)
            return TryConsumeSelected() ? "1개 차감 (테스트용)" : "차감 불가: 빈 슬롯 또는 재고 없음";
        if (keyboard.yKey.wasPressedThisFrame)
            return targetInventory.AddItem(SelectedItem) ? "1개 추가 (테스트용)" : "추가 불가: 빈 슬롯 또는 수량 한도";
        return null;
    }

    // Uses the selected item through ItemUseService. Non-usable items (seeds, tools) do nothing.
    public ItemUseService.UseResult TryUseSelected(bool notifyIfNotUsable)
    {
        ItemDefinition item = SelectedItem;
        if (item == null || !item.IsUsable)
        {
            if (notifyIfNotUsable) PlayerFeedback.Notify("사용할 수 있는 아이템이 아니야.");
            return ItemUseService.UseResult.NotUsable;
        }
        return ItemUseService.TryUse(Inventory, PlayerEnergy.For(gameObject), item);
    }

    public ItemDefinition GetSlotItem(int index)
    {
        return index >= 0 && index < SlotCount && slots != null && index < slots.Length ? slots[index] : null;
    }

    public bool AssignSlot(int index, ItemDefinition item)
    {
        if (index < 0 || index >= SlotCount) return false;
        if (slots == null || slots.Length != SlotCount) Array.Resize(ref slots, SlotCount);
        slots[index] = item;
        Changed?.Invoke();
        return true;
    }

    public bool SelectSlot(int index)
    {
        if (index < 0 || index >= SlotCount) return false;
        selectedSlotIndex = index;
        Changed?.Invoke();
        return true;
    }

    public bool TryConsumeSelected(int amount = 1) => Inventory.TryConsume(SelectedItem, amount);
}

