using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class GuideTooltip : MonoBehaviour
{
    public enum GuideStep { PlantWheat, HarvestWheat, Water, Sleep, CollectEggs, FeedChicken,
        PlantCorn, HarvestCorn, CollectMilk, FeedCow, Complete }

    [Header("Read-only game references")]
    [SerializeField, Tooltip("When set, the Tip follows the current main quest objective (the legacy mission guide is skipped).")]
    private QuestLog quests;
    [SerializeField] private MissionProgress mission;
    [SerializeField] private PlayerInventory inventory;
    [SerializeField] private FarmPlot[] plots;
    [SerializeField] private ChickenFeeding[] chickens;
    [SerializeField] private EggPickup[] eggs;
    [SerializeField] private CowFeeding[] cows;
    [SerializeField] private ItemDefinition wheatSeeds, wheat, cornSeeds, corn;
    [Header("View")]
    [SerializeField] private GameObject tooltipPanel;
    [SerializeField] private TMP_Text mainText, subText;
    [SerializeField] private RectTransform mainTextArea, subTextArea;
    [SerializeField] private UnityEngine.UI.Button closeButton, openButton, developerButton;
    [SerializeField] private TMP_Text developerLabel;
    [SerializeField, Min(1)] private float charactersPerSecond = 35f;
    [SerializeField, Min(0.05f)] private float refreshInterval = 0.18f;
    [SerializeField] private float mainTextOffset = 0f;
    [SerializeField] private float developerMainTextOffset = 18f;
    private float nextRefresh, visibleCharacters;
    private string displayedMessage;
    private bool expanded = true;
    private DesignerGuideView designerView;
    public GuideStep CurrentStep { get; private set; }
    // The shared DEV state (EcoDevMode, Ctrl+D). Energy and the trading post read it through here.
    public bool DeveloperMode => EcoDevMode.FreePlacement;

    private void Awake()
    {
        SetExpanded(expanded);
        UpdateDeveloperView();
    }

    private void OnEnable()
    {
        EcoDevMode.Changed += UpdateDeveloperView;
        UpdateDeveloperView();
        WireButtons();
        nextRefresh = 0;
    }

    private void OnDisable()
    {
        EcoDevMode.Changed -= UpdateDeveloperView;
        UnwireButtons();
    }

    internal void Bind(DesignerGuideView view)
    {
        UnwireButtons();
        designerView = view;
        tooltipPanel = view.Panel.gameObject;
        mainText = view.MainText;
        subText = view.SubText;
        mainTextArea = view.MainArea;
        subTextArea = view.SubArea;
        closeButton = view.Close;
        openButton = view.Reopen;
        developerButton = view.Developer;
        developerLabel = view.DeveloperLabel;
        if (isActiveAndEnabled) WireButtons();
        SetExpanded(expanded);
        UpdateDeveloperView();
        mainText.text = displayedMessage ?? "";
        mainText.maxVisibleCharacters = Mathf.FloorToInt(visibleCharacters);
        RefreshGuide();
    }

    private void WireButtons()
    {
        // Binding can precede OnEnable during additive scene initialization.
        UnwireButtons();
        if (closeButton != null) closeButton.onClick.AddListener(Close);
        if (openButton != null) openButton.onClick.AddListener(Open);
    }

    private void UnwireButtons()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(Close);
        if (openButton != null) openButton.onClick.RemoveListener(Open);
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + refreshInterval;
            RefreshGuide();
        }
        if (mainText == null || displayedMessage == null) return;
        visibleCharacters = Mathf.Min(displayedMessage.Length, visibleCharacters + Time.unscaledDeltaTime * charactersPerSecond);
        mainText.maxVisibleCharacters = Mathf.FloorToInt(visibleCharacters);
    }

    private void RefreshGuide()
    {
        if (mainText == null) return;
        string message;
        if (quests != null) message = quests.CurrentTip;
        else
        {
            if (mission == null || inventory == null) return;
            CurrentStep = Evaluate();
            message = Message(CurrentStep);
        }
        // Polling, toggling DEV, and reopening must not restart the same sentence.
        if (message == displayedMessage) return;
        displayedMessage = message;
        mainText.text = message;
        visibleCharacters = 0;
        mainText.maxVisibleCharacters = 0;
    }

    private GuideStep Evaluate()
    {
        if (mission.PrologueCompleted) return GuideStep.Complete;
        if (!mission.M01Completed) return FarmGuide(FarmPlot.CropKind.Wheat, wheatSeeds);
        if (!mission.M02Completed)
        {
            foreach (var egg in eggs) if (egg != null && egg.isActiveAndEnabled && egg.IsAvailable) return GuideStep.CollectEggs;
            foreach (var chicken in chickens)
                if (chicken != null && chicken.isActiveAndEnabled && !chicken.FedToday)
                    return inventory.GetQuantity(wheat) > 0 ? GuideStep.FeedChicken : FarmGuide(FarmPlot.CropKind.Wheat, wheatSeeds);
            return GuideStep.Sleep;
        }
        if (!mission.M03Completed) return FarmGuide(FarmPlot.CropKind.Corn, cornSeeds);
        foreach (var cow in cows) if (cow != null && cow.isActiveAndEnabled && cow.MilkReady) return GuideStep.CollectMilk;
        foreach (var cow in cows)
            if (cow != null && cow.isActiveAndEnabled && !cow.FedToday)
                return inventory.GetQuantity(corn) >= 2 ? GuideStep.FeedCow : FarmGuide(FarmPlot.CropKind.Corn, cornSeeds);
        return GuideStep.Sleep;
    }

    private GuideStep FarmGuide(FarmPlot.CropKind crop, ItemDefinition seed)
    {
        bool empty = false, dry = false;
        foreach (var plot in plots)
        {
            if (plot == null || !plot.isActiveAndEnabled) continue;
            if (plot.CurrentCrop == crop && plot.State == FarmPlot.CropState.ReadyToHarvest)
                return crop == FarmPlot.CropKind.Wheat ? GuideStep.HarvestWheat : GuideStep.HarvestCorn;
            empty |= plot.State == FarmPlot.CropState.Empty;
            dry |= plot.CurrentCrop == crop && plot.State == FarmPlot.CropState.Growing && !plot.WateredToday;
        }
        if (empty && inventory.GetQuantity(seed) > 0)
            return crop == FarmPlot.CropKind.Wheat ? GuideStep.PlantWheat : GuideStep.PlantCorn;
        return dry ? GuideStep.Water : GuideStep.Sleep;
    }

    private static string Message(GuideStep step)
    {
        switch (step)
        {
            case GuideStep.PlantWheat: return "밀 씨앗을 심어보세요!";
            case GuideStep.HarvestWheat: return "밀을 수확하세요!";
            case GuideStep.Water: return "밭에 물을 주세요!";
            case GuideStep.CollectEggs: return "달걀을 모아보세요!";
            case GuideStep.FeedChicken: return "닭에게 먹이를 주세요!";
            case GuideStep.PlantCorn: return "옥수수 씨앗을 심어보세요!";
            case GuideStep.HarvestCorn: return "옥수수를 수확하세요!";
            case GuideStep.CollectMilk: return "우유를 모아보세요!";
            case GuideStep.FeedCow: return "소에게 먹이를 주세요!";
            case GuideStep.Complete: return "프롤로그 완료! 자유롭게 목장을 둘러보세요.";
            default: return "집에서 잠을 자세요.";
        }
    }

    public void Close() => SetExpanded(false);
    public void Open() { RefreshGuide(); SetExpanded(true); }
    private void SetExpanded(bool value)
    {
        expanded = value;
        if (tooltipPanel != null) tooltipPanel.SetActive(expanded);
        if (openButton != null) openButton.gameObject.SetActive(!expanded);
    }
    public void ToggleDeveloper() => EcoDevMode.ToggleFreePlacement();
    private void UpdateDeveloperView()
    {
        if (mainTextArea != null)
        {
            Vector2 origin = designerView != null ? designerView.MainPosition : new Vector2(0f, mainTextOffset);
            if (DeveloperMode && designerView == null) origin.y += developerMainTextOffset - mainTextOffset;
            mainTextArea.anchoredPosition = origin;
        }
        if (subTextArea != null) subTextArea.gameObject.SetActive(DeveloperMode);
        if (subText != null)
        {
            subText.text = "개발용 (Ctrl+D 끄기): T/Y 수량 · Ctrl+] 퀘스트 진행\n기운 소비 없음";
            subText.gameObject.SetActive(DeveloperMode);
        }
        // The DEV button is no longer an input: a small non-clickable "DEV" badge, shown only while DEV is on.
        if (developerButton != null) EcoDevToggleButton.ShowBadge(developerButton, developerLabel, DeveloperMode, developerButton.targetGraphic ? developerButton.targetGraphic.color : Color.white);
        else if (developerLabel != null) developerLabel.text = DeveloperMode ? "DEV" : "";
    }
}
