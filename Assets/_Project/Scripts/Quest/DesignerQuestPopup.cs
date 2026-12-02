using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Binds the artist's quest canvas. QuestWindow owns J/Esc, mutual exclusion, input locks and the quest subscription.
internal sealed class DesignerQuestPopup
{
    private readonly RectTransform viewport;
    private readonly RectTransform content;
    private readonly ScrollRect scroll;
    private readonly Image activeTab, completedTab;
    private readonly Sprite selectedSprite, unselectedSprite;
    private readonly TMP_Text emptyMessage;
    private readonly List<Card> cards = new List<Card>();
    private readonly RectTransform detail;
    private readonly TMP_Text detailBody;
    private QuestLog source;
    private QuestStatus tab = QuestStatus.Active;
    private QuestLog.Entry selected;

    internal static DesignerQuestPopup Bind(GameObject canvas, UnityAction close)
    {
        Transform panel = canvas.transform.Find("PopupPanel");
        if (panel == null) return null;
        var list = (RectTransform)panel.Find("Image/QuestList");
        var active = panel.Find("Tap(선택)");
        var completed = panel.Find("Tap(미선택)");
        var closeIcon = panel.Find("CloseButton");
        if (list == null || list.childCount == 0 || active == null || completed == null || closeIcon == null)
        {
            Debug.LogWarning("Quest popup is missing its list, tabs or close button.", canvas);
            return null;
        }
        foreach (Transform row in list)
            if (!row.Find("TitleText ") || !row.Find("D_Text ") || !row.Find("Q_Text"))
            {
                Debug.LogWarning("Quest popup card is missing a designer text field.", row);
                return null;
            }
        // The art and its X use fixed offsets from a 1920×1080 canvas centre.
        // Keep the full paper within smaller Game views instead of cropping the top corners.
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var frame = (RectTransform)panel;
        Vector2 designSize = Vector2.Scale(scaler.referenceResolution, frame.anchorMax - frame.anchorMin) + frame.sizeDelta;
        frame.anchorMin = frame.anchorMax = new Vector2(.5f, .5f);
        frame.sizeDelta = designSize;
        ButtonFor(closeIcon.gameObject).onClick.AddListener(close);
        RectTransform backdrop = MakeRect("ModalInputBlocker", canvas.transform);
        Fill(backdrop);
        backdrop.SetAsFirstSibling();
        backdrop.gameObject.AddComponent<Image>().color = Color.clear;
        return new DesignerQuestPopup(list, active.GetComponent<Image>(), completed.GetComponent<Image>());
    }

    private DesignerQuestPopup(RectTransform list, Image active, Image completed)
    {
        viewport = list;
        activeTab = active;
        completedTab = completed;
        selectedSprite = active.sprite;
        unselectedSprite = completed.sprite;
        ButtonFor(active.gameObject).onClick.AddListener(() => ShowTab(QuestStatus.Active));
        ButtonFor(completed.gameObject).onClick.AddListener(() => ShowTab(QuestStatus.Completed));

        var authoredRows = new List<Transform>();
        foreach (Transform child in viewport) authoredRows.Add(child);
        scroll = viewport.gameObject.AddComponent<ScrollRect>();
        viewport.gameObject.AddComponent<RectMask2D>();
        var scrollHit = viewport.gameObject.AddComponent<Image>();
        scrollHit.color = Color.clear;
        content = MakeRect("QuestCards", viewport);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1);
        content.sizeDelta = Vector2.zero;
        var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 16f;
        layout.childControlHeight = layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 48f;
        foreach (Transform row in authoredRows)
        {
            row.SetParent(content, false);
            cards.Add(new Card(row, Select));
        }

        var artistText = cards[0].title;
        emptyMessage = TextLike(artistText, "Empty", viewport);
        Fill(emptyMessage.rectTransform);
        emptyMessage.alignment = TextAlignmentOptions.Center;

        detail = MakeRect("QuestDetail", viewport);
        Fill(detail);
        var detailScroll = detail.gameObject.AddComponent<ScrollRect>();
        var detailContent = MakeRect("Content", detail);
        detailContent.anchorMin = new Vector2(0, 1);
        detailContent.anchorMax = Vector2.one;
        detailContent.pivot = new Vector2(.5f, 1);
        detailContent.sizeDelta = Vector2.zero;
        var detailLayout = detailContent.gameObject.AddComponent<VerticalLayoutGroup>();
        detailLayout.padding = new RectOffset(20, 20, 12, 12);
        detailLayout.spacing = 14f;
        detailLayout.childControlHeight = detailLayout.childControlWidth = true;
        detailLayout.childForceExpandHeight = false;
        detailContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        detailScroll.content = detailContent;
        detailScroll.viewport = detail;
        detailScroll.horizontal = false;
        detailScroll.scrollSensitivity = 48f;
        detailScroll.movementType = ScrollRect.MovementType.Clamped;
        var detailHit = detail.gameObject.AddComponent<Image>();
        detailHit.color = Color.clear;

        TMP_Text back = TextLike(artistText, "BackToList", detailContent);
        back.text = "‹  목록으로";
        back.raycastTarget = true;
        back.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
        var backButton = back.gameObject.AddComponent<Button>();
        backButton.targetGraphic = back;
        backButton.navigation = new Navigation { mode = Navigation.Mode.None };
        backButton.onClick.AddListener(() => ShowTab(tab));
        detailBody = TextLike(artistText, "QuestText", detailContent);
        detailBody.textWrappingMode = TextWrappingModes.Normal;
        detailBody.overflowMode = TextOverflowModes.Overflow;
    }

    internal void ShowActiveTab()
    {
        tab = QuestStatus.Active;
        selected = null;
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = 1f;
    }

    private void ShowTab(QuestStatus next)
    {
        tab = next;
        selected = null;
        Refresh(source);
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = 1f;
    }

    private void Select(QuestLog.Entry entry)
    {
        selected = entry;
        Refresh(source);
        var s = detail.GetComponent<ScrollRect>();
        s.StopMovement();
        s.verticalNormalizedPosition = 1f;
    }

    internal void Refresh(QuestLog log)
    {
        source = log;
        if (log == null || (selected != null && selected.Status != tab)) selected = null;
        bool showDetails = selected != null;
        activeTab.sprite = tab == QuestStatus.Active ? selectedSprite : unselectedSprite;
        completedTab.sprite = tab == QuestStatus.Completed ? selectedSprite : unselectedSprite;
        content.gameObject.SetActive(!showDetails);
        detail.gameObject.SetActive(showDetails);
        // The detail page handles its own scroll events.
        scroll.enabled = !showDetails;
        if (showDetails)
        {
            emptyMessage.gameObject.SetActive(false);
            string status = selected.Status == QuestStatus.Completed ? "완료" : "진행 중";
            var q = selected.Definition;
            detailBody.text = $"<b>{q.Title}</b>   <size=75%>{status}</size>\n\n{q.Description}\n\n<b>목표</b>\n{QuestWindow.DescribeObjectives(selected)}\n\n<b>보상</b>\n{QuestWindow.DescribeRewards(q)}";
            return;
        }

        var entries = log != null ? log.Entries : Array.Empty<QuestLog.Entry>();
        int shown = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            // The shipped Q01–Q10 prerequisite chain completes in data order, including restored games.
            var entry = entries[tab == QuestStatus.Completed ? entries.Count - 1 - i : i];
            if (entry.Status != tab) continue;
            if (shown == cards.Count)
            {
                var clone = UnityEngine.Object.Instantiate(cards[0].root, content, false);
                cards.Add(new Card(clone, Select));
            }
            cards[shown++].Show(entry);
        }
        for (int i = shown; i < cards.Count; i++) cards[i].root.gameObject.SetActive(false);
        emptyMessage.gameObject.SetActive(shown == 0);
        if (shown == 0) emptyMessage.text = tab == QuestStatus.Active ? "진행 중인 퀘스트가 없습니다." : "완료한 퀘스트가 없습니다.";
    }

    private sealed class Card
    {
        internal readonly Transform root;
        internal readonly TMP_Text title;
        private readonly TMP_Text goal, count;
        private QuestLog.Entry entry;

        internal Card(Transform row, Action<QuestLog.Entry> select)
        {
            root = row;
            title = row.Find("TitleText ").GetComponent<TMP_Text>();
            goal = row.Find("D_Text ").GetComponent<TMP_Text>();
            count = row.Find("Q_Text").GetComponent<TMP_Text>();
            var size = row.GetComponent<LayoutElement>() ?? row.gameObject.AddComponent<LayoutElement>();
            size.preferredHeight = 179f;
            FitLabel(title, new Vector2(.08f, .55f), new Vector2(.92f, .96f));
            FitLabel(goal, new Vector2(.08f, .08f), new Vector2(.75f, .55f));
            FitLabel(count, new Vector2(.76f, .08f), new Vector2(.94f, .5f));
            count.alignment = TextAlignmentOptions.MidlineRight;
            ButtonFor(row.gameObject).onClick.AddListener(() => { if (entry != null) select(entry); });
        }

        internal void Show(QuestLog.Entry value)
        {
            entry = value;
            root.gameObject.SetActive(true);
            title.text = entry.Definition.Title;
            int index = entry.CurrentObjective;
            if (index >= 0)
            {
                goal.text = entry.Definition.Objectives[index].description;
                count.text = $"{entry.GetProgress(index)}/{entry.GetRequired(index)}";
            }
            else
            {
                goal.text = entry.Definition.Description;
                count.text = entry.Status == QuestStatus.Completed ? "완료" : "";
            }
        }

        private static void FitLabel(TMP_Text label, Vector2 min, Vector2 max)
        {
            label.raycastTarget = false;
            RectTransform rect = label.rectTransform;
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            label.enableAutoSizing = true;
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = Mathf.Min(20f, label.fontSizeMax);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    private static Button ButtonFor(GameObject obj)
    {
        var button = obj.GetComponent<Button>() ?? obj.AddComponent<Button>();
        var image = obj.GetComponent<Image>();
        image.raycastTarget = true;
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        return button;
    }

    private static TMP_Text TextLike(TMP_Text sample, string name, RectTransform parent)
    {
        var text = MakeRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = sample.font;
        text.color = sample.color;
        text.fontSize = 32f;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform MakeRect(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Fill(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
