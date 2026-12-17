using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Lives on the always-active MissionUI parent, not on the panel it hides.
[DisallowMultipleComponent]
public sealed class CollapsibleMissionUI : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button reopenButton;
    [SerializeField] private bool startExpanded = true;

    private QuestLog quests;
    private Transform header;
    private TMP_Text title, tip, guideText;
    private TMP_Text[] rows;
    private Transform[] checkboxes;
    private Image[] completionFlowers;
    private Vector2[] rowPositions, checkPositions;
    private Vector3[] checkScales;
    private string questTip;
    private int visibleGoals, tipLayout = -1;
    private bool expanded;
    private bool showPreparation, supplyReceived, toolReceived;

    // StarterStoryDirector provides the receipts by objective ID, independent of acquisition order.
    public void SetPreparation(bool visible, bool supplies, bool tools)
    {
        showPreparation = visible;
        supplyReceived = supplies;
        toolReceived = tools;
        Refresh();
    }

    private void Awake() => SetExpanded(startExpanded);

    private void OnEnable()
    {
        if (closeButton != null) closeButton.onClick.AddListener(Close);
        if (reopenButton != null) reopenButton.onClick.AddListener(Open);
        if (quests != null) quests.Changed += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(Close);
        if (reopenButton != null) reopenButton.onClick.RemoveListener(Open);
        if (quests != null) quests.Changed -= Refresh;
    }

    public void BindQuestLog(QuestLog log)
    {
        if (quests != null) quests.Changed -= Refresh;
        quests = log;
        if (isActiveAndEnabled && quests != null) quests.Changed += Refresh;
        if (rows == null) BindDesignerRows();
        Refresh();
    }

    private void BindDesignerRows()
    {
        header = transform.Find("MissionTitle");
        if (header == null || panel == null) return;
        title = header.Find("TitleText").GetComponent<TMP_Text>();
        Transform list = panel.transform.Find("Mission List");
        Transform checks = panel.transform.Find("Checkbox");
        if (list == null || checks == null) return;
        DesignerGameplayHud.ReinforcePanel(header);
        DesignerGameplayHud.ReinforcePanel(panel.transform);
        rows = new TMP_Text[list.childCount];
        checkboxes = new Transform[rows.Length];
        completionFlowers = new Image[rows.Length];
        rowPositions = new Vector2[rows.Length];
        checkPositions = new Vector2[rows.Length];
        checkScales = new Vector3[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = list.GetChild(i).GetComponent<TMP_Text>();
            checkboxes[i] = checks.GetChild(i);
            completionFlowers[i] = checkboxes[i].Find("icon").GetComponent<Image>();
            RectTransform rect = rows[i].rectTransform;
            float y = rect.anchoredPosition.y;
            rect.anchorMin = new Vector2(0, .5f);
            rect.anchorMax = new Vector2(1, .5f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2(0, y);
            rect.sizeDelta = new Vector2(-8, 58);
            rowPositions[i] = rect.anchoredPosition;
            checkPositions[i] = ((RectTransform)checkboxes[i]).anchoredPosition;
            checkScales[i] = checkboxes[i].localScale;
            Fit(rows[i], 30f, 40f);
        }
        Fit(title, 30f, title.fontSize);
        PlaceHeaderButton(closeButton, header, true, title.color, 1f);
        PlaceHeaderButton(reopenButton, header, false, title.color, 1f);

        guideText = transform.parent.Find("GuideTooltip/TooltipPanel/MainTextArea/MainText")?.GetComponent<TMP_Text>();
        tip = Instantiate(rows[0], list, false);
        tip.name = "QuestTip";
        Fit(tip, 22f, 30f);
        tip.gameObject.SetActive(false);
        SetExpanded(expanded);
    }

    internal static void PlaceHeaderButton(Button button, Transform header, bool pointsUp, Color color, float scale)
    {
        if (button == null) return;
        RectTransform rect = (RectTransform)button.transform;
        rect.SetParent(header, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, .5f);
        rect.localScale = Vector3.one * scale;
        rect.anchoredPosition = new Vector2(-18f * scale, 0f);
        rect.sizeDelta = new Vector2(70f, 80f);
        foreach (Transform decoration in rect) decoration.gameObject.SetActive(false);
        // Keep the full button as a hit target. Draw the chevron independently of font glyph coverage.
        button.image.color = Color.clear;
        for (int side = -1; side <= 1; side += 2)
        {
            var stroke = new GameObject("Chevron", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            stroke.rectTransform.SetParent(rect, false);
            stroke.rectTransform.sizeDelta = new Vector2(24f, 7f);
            stroke.rectTransform.anchoredPosition = new Vector2(side * 8f, 0f);
            stroke.rectTransform.localRotation = Quaternion.Euler(0f, 0f, side * (pointsUp ? -40f : 40f));
            stroke.color = color;
            stroke.raycastTarget = false;
        }
    }

    private static void Fit(TMP_Text label, float minSize, float maxSize)
    {
        label.raycastTarget = false;
        label.enableAutoSizing = true;
        label.fontSizeMax = maxSize;
        label.fontSizeMin = Mathf.Min(minSize, maxSize);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Ellipsis;
    }

    private void Refresh()
    {
        if (rows == null) return;
        QuestLog.Entry main = quests != null ? quests.CurrentMain : null;
        if (showPreparation)
        {
            title.text = "첫 실습을 위한 준비";
            questTip = null;
            visibleGoals = 2;
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i].gameObject.SetActive(i < 2);
                checkboxes[i].gameObject.SetActive(i < 2);
                if (i >= 2) continue;
                rows[i].text = i == 0 ? "상점에서 물품 받기" : "협회에서 도구 받기";
                completionFlowers[i].enabled = i == 0 ? supplyReceived : toolReceived;
            }
            RefreshTip();
            return;
        }
        title.text = main != null ? main.Definition.Title : "진행 중인 퀘스트 없음";
        questTip = main != null ? quests.CurrentTip : null;
        visibleGoals = 0;
        // Four authored rows. Keep the current goal visible on longer lists.
        int first = main != null ? Mathf.Max(0, main.CurrentObjective - rows.Length + 1) : 0;
        int index = first;
        for (int row = 0; row < rows.Length; row++)
        {
            while (main != null && index < main.ObjectiveCount && !main.IsObjectiveVisible(index)) index++;
            bool visible = main != null && index < main.ObjectiveCount;
            rows[row].gameObject.SetActive(visible);
            checkboxes[row].gameObject.SetActive(visible);
            // The prefab keeps each icon object active and disables the Image on unchecked rows.
            completionFlowers[row].enabled = visible && main.IsObjectiveDone(index);
            if (!visible) continue;
            visibleGoals++;
            rows[row].text = $"{main.Definition.Objectives[index].description}  ({main.GetProgress(index)}/{main.GetRequired(index)})";
            index++;
        }
        RefreshTip();
    }

    // Contextual guidance (e.g. Spirit build/remove mode) can change without a quest event.
    // Compare the whole TMP text, regardless of the guide's typewriter reveal or collapsed state.
    private void LateUpdate()
    {
        if (expanded && tip != null) RefreshTip();
    }

    private void RefreshTip()
    {
        bool distinct = !string.IsNullOrWhiteSpace(questTip) && (guideText == null || guideText.text != questTip);
        if (distinct && tip.text != questTip) tip.text = questTip;
        int layout = distinct ? visibleGoals : -1;
        if (layout == tipLayout) return;
        tipLayout = layout;
        tip.gameObject.SetActive(distinct);
        // A full checklist shares its existing four-row area with the footnote.
        // Both checkbox and text return to their exact authored positions when the guide resumes.
        bool compact = distinct && visibleGoals == rows.Length;
        float scale = compact ? .76f : 1f;
        float firstY = rowPositions[0].y;
        for (int i = 0; i < rows.Length; i++)
        {
            float offset = (rowPositions[i].y - firstY) * (scale - 1f);
            rows[i].rectTransform.anchoredPosition = rowPositions[i] + Vector2.up * offset;
            rows[i].rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 58f * scale);
            ((RectTransform)checkboxes[i]).anchoredPosition = checkPositions[i] + Vector2.up * offset;
            checkboxes[i].localScale = checkScales[i] * scale;
        }
        if (!distinct) return;
        float bottom = rowPositions[rows.Length - 1].y - 29f;
        float top = visibleGoals == 0 ? firstY + 29f : rows[visibleGoals - 1].rectTransform.anchoredPosition.y - 29f * scale;
        tip.rectTransform.anchoredPosition = new Vector2(0f, (top + bottom) * .5f);
        tip.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, top - bottom);
    }

    public void Close() => SetExpanded(false);
    public void Open() => SetExpanded(true);

    private void SetExpanded(bool value)
    {
        expanded = value;
        if (panel != null) panel.SetActive(value);
        if (closeButton != null) closeButton.gameObject.SetActive(value);
        if (reopenButton != null) reopenButton.gameObject.SetActive(!value);
    }
}
