using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// QuestWindow owns the modal input lease and refreshes this view on quest changes.
internal sealed class DesignerQuestPopup
{
    private readonly Transform paper;
    private readonly RectTransform list;
    private readonly Transform template;
    private readonly TMP_Text title, status, description, objectives, rewards, empty;
    private readonly bool tutorial;
    private QuestStatus tab;
    private QuestLog source;
    private QuestLog.Entry selected;

    internal static DesignerQuestPopup Bind(GameObject canvas, UnityAction close)
    {
        Transform paper = canvas.transform.Find("Popup_Background");
        if (!paper) return null;
        Connect(canvas.transform.Find("CloseButton"), close);
        var blocker = Rect("ModalInputBlocker", canvas.transform);
        blocker.anchorMin = Vector2.zero;
        blocker.anchorMax = Vector2.one;
        blocker.offsetMin = blocker.offsetMax = Vector2.zero;
        blocker.gameObject.AddComponent<Image>().color = Color.clear;
        blocker.SetAsFirstSibling();
        return new DesignerQuestPopup(paper);
    }

    private DesignerQuestPopup(Transform paper)
    {
        this.paper = paper;
        tutorial = GameplayUI.Local<TutorialHud>(paper.gameObject.scene);
        template = paper.Find("Category_2");
        empty = Label("Text (TMP)");
        title = Label("Quest Name");
        status = Label("Progress");
        description = Label("Qeust Tip");
        objectives = Label("Qeust Tip (1)");
        rewards = Object.Instantiate(objectives, paper);
        SetBox(title, new Vector2(263, 262), new Vector2(504, 49));
        SetBox(status, new Vector2(263, 212), new Vector2(504, 32));
        title.alignment = status.alignment = TextAlignmentOptions.MidlineLeft;
        // The scroll artwork includes the book and heading in its upper half.
        // Only the lower half is available for description text.
        DetailList(description, "Description", new Vector2(224, 78), new Vector2(476, 55));
        description.alignment = TextAlignmentOptions.Top;
        description.fontSize = 19;
        ((RectTransform)paper.Find("category")).anchoredPosition = new Vector2(-20, 8);
        ((RectTransform)paper.Find("category (1)")).anchoredPosition = new Vector2(-20, -144);
        DetailList(objectives, "Objectives", new Vector2(214, -66), new Vector2(560, 96));
        DetailList(rewards, "Rewards", new Vector2(164, -224), new Vector2(460, 105));
        Transform active = paper.Find("category (2)"), completed = paper.Find("category (3)");
        ((RectTransform)completed).anchoredPosition = ((RectTransform)active).anchoredPosition + Vector2.right * 195;
        Connect(active, () => Switch(QuestStatus.Active));
        Connect(completed, () => Switch(QuestStatus.Completed));
        var view = Rect("QuestList", paper);
        view.anchoredPosition = new Vector2(-365, -24);
        view.sizeDelta = new Vector2(395, 465);
        view.gameObject.AddComponent<RectMask2D>();
        view.gameObject.AddComponent<Image>().color = Color.clear;
        var scroll = view.gameObject.AddComponent<ScrollRect>();
        list = Rect("Entries", view);
        list.anchorMin = new Vector2(0, 1);
        list.anchorMax = Vector2.one;
        list.pivot = new Vector2(.5f, 1);
        scroll.viewport = view;
        scroll.content = list;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40;
        template.gameObject.SetActive(false);
        SetBox(empty, new Vector2(-365, 105), new Vector2(350, 80));
    }

    private static RectTransform Rect(string name, Transform parent)
    {
        var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        return r;
    }

    private static void Connect(Transform target, UnityAction action)
    {
        var button = target.GetComponent<Button>() ?? target.gameObject.AddComponent<Button>();
        button.targetGraphic = target.GetComponentInChildren<Image>(true);
        button.targetGraphic.raycastTarget = true;
        button.onClick.AddListener(action);
    }

    private TMP_Text Label(string path) => paper.Find(path).GetComponent<TMP_Text>();

    private void DetailList(TMP_Text label, string name, Vector2 position, Vector2 size)
    {
        var area = Rect(name, paper);
        area.anchoredPosition = position;
        area.sizeDelta = size;
        area.gameObject.AddComponent<RectMask2D>();
        area.gameObject.AddComponent<Image>().color = Color.clear;
        var scroll = area.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = area;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 35;
        var content = label.rectTransform;
        content.SetParent(area, false);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1);
        content.sizeDelta = content.anchoredPosition = Vector2.zero;
        label.margin = Vector4.zero;
        label.enableAutoSizing = false;
        label.fontSize = 21;
        label.alignment = TextAlignmentOptions.TopLeft;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.content = content;
    }

    private static void SetBox(TMP_Text label, Vector2 position, Vector2 size)
    {
        label.rectTransform.anchoredPosition = position;
        label.rectTransform.sizeDelta = size;
        label.margin = Vector4.zero;
        label.enableAutoSizing = true;
        label.fontSizeMax = label.fontSize;
        label.fontSizeMin = 16;
        label.textWrappingMode = TextWrappingModes.Normal;
    }

    internal void ShowActiveTab() => Switch(QuestStatus.Active);

    private void Switch(QuestStatus value)
    {
        tab = value;
        selected = null;
        list.anchoredPosition = Vector2.zero;
        Refresh(source);
    }

    internal void Refresh(QuestLog log)
    {
        source = log;
        for (int i = list.childCount - 1; i >= 0; --i)
        {
            var row = list.GetChild(i).gameObject;
            row.SetActive(false);
            Object.Destroy(row);
        }
        // An introductory card uses the same list row; it never writes a quest into the village log.
        if (tutorial && (log == null || log.gameObject.scene != paper.gameObject.scene))
        {
            ShowTutorialCard();
            return;
        }
        var entries = log == null ? Enumerable.Empty<QuestLog.Entry>() : log.Entries.Where(e => e.Status == tab);
        if (tab == QuestStatus.Completed) entries = entries.Reverse();
        if (selected == null || !entries.Contains(selected)) selected = entries.FirstOrDefault();
        int count = 0;
        foreach (var entry in entries)
        {
            var row = AddRow(count++, entry.Definition.Title, entry.Status == QuestStatus.Active ? "진행" : "완료");
            Connect(row, () => { selected = entry; ShowDetails(); });
        }
        list.sizeDelta = new Vector2(0, count * 67);
        empty.gameObject.SetActive(count == 0);
        empty.text = tab == QuestStatus.Active ? "진행 중인 퀘스트가 없습니다." : "완료한 퀘스트가 없습니다.";
        ShowDetails();
    }

    private void ShowTutorialCard()
    {
        ResetDetails();
        bool active = tab == QuestStatus.Active;
        empty.gameObject.SetActive(!active);
        empty.text = "완료한 퀘스트가 없습니다.";
        list.sizeDelta = new Vector2(0, active ? 67 : 0);
        title.text = active ? "실습장으로 가는 길" : "";
        status.text = active ? "[진행 중]" : "";
        description.text = active ? "고양이의 안내를 따라 숲길을 지나가세요." : "";
        objectives.text = active ? "지도를 확인하고 다리를 건너 실습장에 도착하기" : "";
        rewards.text = "";
        if (active) AddRow(0, title.text, "진행");
    }

    private RectTransform AddRow(int index, string name, string state)
    {
        var row = (RectTransform)Object.Instantiate(template, list, false);
        row.anchorMin = row.anchorMax = new Vector2(.5f, 1);
        row.anchoredPosition = new Vector2(364, -226 - index * 67);
        var rowTitle = row.Find("Text (TMP)").GetComponent<TMP_Text>();
        var badge = row.Find("GameObject/Text (TMP)").GetComponent<TMP_Text>();
        SetBox(rowTitle, new Vector2(-383, 192), new Vector2(235, 48));
        SetBox(badge, new Vector2(-218, 192), new Vector2(62, 38));
        rowTitle.alignment = TextAlignmentOptions.MidlineLeft;
        badge.alignment = TextAlignmentOptions.Center;
        rowTitle.text = name;
        badge.text = state;
        row.gameObject.SetActive(true);
        return row;
    }

    private void ResetDetails()
    {
        foreach (var label in new[] { description, objectives, rewards })
        {
            label.rectTransform.parent.GetComponent<ScrollRect>().StopMovement();
            label.rectTransform.anchoredPosition = Vector2.zero;
        }
    }

    private void ShowDetails()
    {
        ResetDetails();
        title.text = selected?.Definition.Title ?? "";
        status.text = selected == null ? "" : tab == QuestStatus.Active ? "[진행 중]" : "[완료]";
        description.text = selected?.Definition.Description ?? "";
        objectives.text = selected == null ? "" : QuestWindow.DescribeObjectives(selected);
        rewards.text = selected == null ? "" : QuestWindow.DescribeRewards(selected.Definition);
    }
}
