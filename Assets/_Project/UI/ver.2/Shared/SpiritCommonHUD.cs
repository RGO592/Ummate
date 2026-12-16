using UnityEngine;

// The shared HUD owns date, wallet and energy. This scene presenter owns ecosystem guidance.
[DisallowMultipleComponent]
public sealed class SpiritCommonHUD : MonoBehaviour
{
    [SerializeField] private SpiritBuildModeController buildMode;
    [SerializeField] private EcoPlacementController placement;
    [SerializeField, TextArea] private string exploreTip = "건설모드에서는 환경 칸을 설치할 수 있습니다.";
    [SerializeField, TextArea] private string buildTip = "아래 환경 슬롯을 드래그해 원하는 칸에 배치하세요.";
    [SerializeField, TextArea] private string moveTip = "배치된 환경물을 드래그해 다른 빈 칸으로 옮길 수 있습니다.";
    [SerializeField, TextArea] private string removeTip = "제거할 환경물을 선택하세요.";
    [SerializeField, Min(1)] private float charactersPerSecond = 35f;

    private DesignerGuideView view;
    private QuestLog quests;
    private string questTip, displayedTip;
    private float visibleCharacters;
    private bool expanded = true;

    internal void Bind(DesignerGuideView designerView)
    {
        UnwireButtons();
        view = designerView;
        view.FitMessage(displayedTip);
        if (isActiveAndEnabled) WireButtons();
        SetExpanded(expanded);
        view.MainText.text = displayedTip ?? "";
        view.MainText.maxVisibleCharacters = Mathf.FloorToInt(visibleCharacters);
        RefreshTip();
    }

    internal void BindQuests(QuestLog log)
    {
        if (quests) quests.Changed -= RefreshQuest;
        quests = log;
        if (isActiveAndEnabled && quests) quests.Changed += RefreshQuest;
        RefreshQuest();
    }

    private void OnEnable()
    {
        WireButtons();
        BindQuests(quests);
    }

    private void OnDisable()
    {
        UnwireButtons();
        if (quests) quests.Changed -= RefreshQuest;
    }

    private void WireButtons()
    {
        if (view == null) return;
        UnwireButtons();
        view.Close.onClick.AddListener(Close);
        view.Reopen.onClick.AddListener(Open);
    }

    private void UnwireButtons()
    {
        if (view?.Close) view.Close.onClick.RemoveListener(Close);
        if (view?.Reopen) view.Reopen.onClick.RemoveListener(Open);
    }

    private void Close() => SetExpanded(false);
    private void Open() => SetExpanded(true);

    private void SetExpanded(bool value)
    {
        expanded = value;
        view?.SetExpanded(value);
    }

    private void RefreshQuest()
    {
        QuestLog.Entry main = quests ? quests.CurrentMain : null;
        int index = main != null ? main.CurrentObjective : -1;
        questTip = index >= 0 && main.Definition.Objectives[index].eventType != QuestEventType.None
            ? quests.CurrentTip : null;
        RefreshTip();
    }

    private void LateUpdate()
    {
        RefreshTip();
        if (!view?.MainText || displayedTip == null) return;
        visibleCharacters = Mathf.Min(displayedTip.Length, visibleCharacters + Time.unscaledDeltaTime * charactersPerSecond);
        view.MainText.maxVisibleCharacters = Mathf.FloorToInt(visibleCharacters);
    }

    private string CurrentTip()
    {
        bool building = buildMode != null && buildMode.IsBuildMode;
        if (building && placement != null && placement.RemoveMode) return removeTip;
        if (building && placement != null && placement.HasPicked) return moveTip;
        return questTip ?? (building ? buildTip : exploreTip);
    }

    private void RefreshTip()
    {
        if (!view?.MainText) return;
        string message = CurrentTip();
        if (displayedTip == message) return;
        displayedTip = message;
        view.FitMessage(message);
        view.MainText.text = message;
        visibleCharacters = 0;
        view.MainText.maxVisibleCharacters = 0;
    }
}
