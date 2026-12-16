using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class PlayerInventory : MonoBehaviour
{
    [Serializable]
    private struct StartingItem
    {
        public ItemDefinition item;
        [Min(1)] public int quantity;
    }

    [SerializeField] private StartingItem[] startingItems = Array.Empty<StartingItem>();
    private readonly Dictionary<ItemDefinition, int> quantities = new Dictionary<ItemDefinition, int>();
    // Items the player has ever held in this save: "never had" (hidden) vs "known, now 0" (kept in its quickbar slot).
    private readonly HashSet<ItemDefinition> unlocked = new HashSet<ItemDefinition>();
    private bool initialized;
    public event Action Changed;
    // Raised by AddItem the first time an item is ever held (never by a load). PlayerQuickbar gives it a slot.
    public event Action<ItemDefinition> FirstAcquired;

    public bool IsUnlocked(ItemDefinition item)
    {
        Initialize();
        return item != null && unlocked.Contains(item);
    }

    public IReadOnlyCollection<ItemDefinition> UnlockedItems
    {
        get { Initialize(); return unlocked; }
    }

    private void Awake() => Initialize();

    public Dictionary<ItemDefinition, int> CaptureQuantities()
    {
        Initialize();
        return new Dictionary<ItemDefinition, int>(quantities);
    }

    // Load / new game. Unlocked = the saved set plus anything held (older saves have no set: what they hold counts).
    public void RestoreQuantities(IDictionary<ItemDefinition, int> saved, IEnumerable<ItemDefinition> savedUnlocked = null)
    {
        initialized = true;
        quantities.Clear();
        unlocked.Clear();
        foreach (var entry in saved)
            if (entry.Key != null && entry.Value > 0) { quantities.Add(entry.Key, entry.Value); unlocked.Add(entry.Key); }
        if (savedUnlocked != null)
            foreach (ItemDefinition item in savedUnlocked) if (item != null) unlocked.Add(item);
        Changed?.Invoke();
    }

    private void Initialize()
    {
        if (initialized) return;
        initialized = true;
        foreach (StartingItem entry in startingItems)
        {
            if (entry.item == null || entry.quantity <= 0) continue;
            quantities.TryGetValue(entry.item, out int current);
            quantities[entry.item] = (int)Math.Min(int.MaxValue, (long)current + entry.quantity);
            unlocked.Add(entry.item);
        }
    }

    public int GetQuantity(ItemDefinition item)
    {
        Initialize();
        return item != null && quantities.TryGetValue(item, out int count) ? count : 0;
    }

    public bool AddItem(ItemDefinition item, int amount = 1)
    {
        if (item == null || amount <= 0) return false;
        int current = GetQuantity(item);
        if (amount > int.MaxValue - current) return false;
        quantities[item] = current + amount;
        bool first = unlocked.Add(item);
        // First, so the quickbar slot exists before listeners of Changed redraw.
        if (first) FirstAcquired?.Invoke(item);
        Changed?.Invoke();
        return true;
    }

    // Atomic: insufficient quantity leaves the inventory unchanged.
    public bool TryConsume(ItemDefinition item, int amount = 1)
    {
        if (item == null || amount <= 0) return false;
        int current = GetQuantity(item);
        if (current < amount) return false;
        if (current == amount) quantities.Remove(item);
        else quantities[item] = current - amount;
        Changed?.Invoke();
        return true;
    }
}
