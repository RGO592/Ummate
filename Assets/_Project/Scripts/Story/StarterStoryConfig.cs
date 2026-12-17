using System;
using System.Collections.Generic;
using UnityEngine;

// Data for the opening life tutorial after the forest (V01~F20): gift amounts, item lists, spots and timings.
// Loaded from Resources/StarterStoryConfig. Values marked 임시 still need a design decision.
[CreateAssetMenu(menuName = "Susupjung/Starter Story Config", fileName = "StarterStoryConfig")]
public sealed class StarterStoryConfig : ScriptableObject
{
    [Serializable]
    public sealed class QuestInsert
    {
        public QuestDefinition quest;
        [Tooltip("Shown before this quest id in the log. Empty or unknown = at the end.")]
        public string insertBeforeId;
    }

    [Serializable]
    public sealed class Recipe
    {
        public ItemDefinition output;
        public ItemDefinition[] inputs = new ItemDefinition[0];
        [Tooltip("Unlocked once this quest objective is done (or the quest is Completed).")]
        public string unlockQuestId;
        public string unlockObjectiveId;
    }

    [Header("Quests registered without editing the scene's QuestLog list")]
    [SerializeField] private QuestInsert[] quests = new QuestInsert[0];

    [Header("Items saved without editing the scene's GameSaveSystem list (optional in older saves; id = asset name)")]
    [SerializeField] private ItemDefinition[] saveItems = new ItemDefinition[0];
    [SerializeField, Tooltip("Added to the store's buy list (TradingPostUI catalog).")]
    private ItemDefinition[] extraBuyCatalog = new ItemDefinition[0];

    [Header("Names (임시)")]
    [SerializeField] private string guideName = "[이름]";
    [SerializeField] private string playerName = "주인공";
    [SerializeField] private string shopkeeperName = "상점 주인";
    [SerializeField] private string neighborName = "주민";

    [Header("V05 상점 첫 인사 / V06 협회 도구 (임시 수량)")]
    [SerializeField] private QuestDefinition.ItemGrant[] shopGifts = new QuestDefinition.ItemGrant[0];
    [SerializeField, Min(0)] private int shopGiftGold;
    [SerializeField] private QuestDefinition.ItemGrant[] guildTools = new QuestDefinition.ItemGrant[0];

    [Header("F09 첫 작물")]
    [SerializeField, Min(1f)] private float firstGrowthSeconds = 30f;
    [SerializeField] private ItemDefinition firstCrop;
    [SerializeField, Tooltip("다음 씨앗 구매 목표가 세는 씨앗.")]
    private ItemDefinition basicSeeds;

    [Header("F12~F20 풀 / 물 / 물약")]
    [SerializeField] private ItemDefinition[] herbs = new ItemDefinition[0];
    [SerializeField] private ItemDefinition water;
    [SerializeField] private ItemDefinition orangePotion;
    [SerializeField] private ItemDefinition purplePotion;
    [SerializeField] private Recipe[] recipes = new Recipe[0];
    [SerializeField, Min(1f), Tooltip("임시: a dug weed grows back after this many seconds.")]
    private float weedRegrowSeconds = 60f;

    [Header("V04 field hint (weeds, well, cauldron and villager are StoryInteractables placed in the scene)")]
    [SerializeField, Tooltip("V04: walking this close to the field spot (or any FarmPlot) before the supplies are in.")]
    private Vector3 fieldHintPosition;
    [SerializeField, Min(1f)] private float fieldHintRadius = 5f;

    [Header("Timing")]
    [SerializeField, Min(0.5f), Tooltip("A new game standing in the village without a forest arrival (tutorial absent) starts V01 after this.")]
    private float arrivalFallbackSeconds = 5f;

    private static StarterStoryConfig instance;
    private static bool loaded;

    public static StarterStoryConfig Instance
    {
        get
        {
            if (!loaded)
            {
                loaded = true;
                instance = Resources.Load<StarterStoryConfig>("StarterStoryConfig");
            }
            return instance;
        }
    }

    public IReadOnlyList<QuestInsert> Quests => quests ?? new QuestInsert[0];
    public IReadOnlyList<ItemDefinition> SaveItems => saveItems ?? new ItemDefinition[0];
    public IReadOnlyList<ItemDefinition> ExtraBuyCatalog => extraBuyCatalog ?? new ItemDefinition[0];
    public string GuideName => guideName;
    public string PlayerName => playerName;
    public string ShopkeeperName => shopkeeperName;
    public string NeighborName => neighborName;
    public IReadOnlyList<QuestDefinition.ItemGrant> ShopGifts => shopGifts ?? new QuestDefinition.ItemGrant[0];
    public int ShopGiftGold => shopGiftGold;
    public IReadOnlyList<QuestDefinition.ItemGrant> GuildTools => guildTools ?? new QuestDefinition.ItemGrant[0];
    public float FirstGrowthSeconds => firstGrowthSeconds;
    public ItemDefinition FirstCrop => firstCrop;
    public ItemDefinition BasicSeeds => basicSeeds;
    public IReadOnlyList<ItemDefinition> Herbs => herbs ?? new ItemDefinition[0];
    public ItemDefinition Water => water;
    public ItemDefinition OrangePotion => orangePotion;
    public ItemDefinition PurplePotion => purplePotion;
    public IReadOnlyList<Recipe> Recipes => recipes ?? new Recipe[0];
    public float WeedRegrowSeconds => weedRegrowSeconds;
    public Vector3 FieldHintPosition => fieldHintPosition;
    public float FieldHintRadius => fieldHintRadius;
    public float ArrivalFallbackSeconds => arrivalFallbackSeconds;

    // Store catalog plus the story's additions, without duplicates.
    public static IReadOnlyList<ItemDefinition> MergeBuyCatalog(ItemDefinition[] authored)
    {
        StarterStoryConfig story = Instance;
        if (story == null || story.ExtraBuyCatalog.Count == 0) return authored ?? new ItemDefinition[0];
        var merged = new List<ItemDefinition>(authored ?? new ItemDefinition[0]);
        foreach (ItemDefinition item in story.ExtraBuyCatalog)
            if (item != null && !merged.Contains(item)) merged.Add(item);
        return merged;
    }
}
