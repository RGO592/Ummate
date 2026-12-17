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
        SetBox(description, new Vector2(213, 116), new Vector2(565, 103));
        SetBox(objectives, new Vector2(212, 3), new Vector2(557, 86));
        SetBox(rewards, new Vector2(212, -216), new Vector2(557, 95));
        // Keep the authored headings above their respective text blocks.
        ((RectTransform)paper.Find("category")).anchoredPosition = new Vector2(-20, 59);
        ((RectTransform)paper.Find("category (1)")).anchoredPosition = new Vector2(-20, -136);
        if (tutorial)
        {
            // The title of the record is printed in the sprite. Leave its upper half clear.
            SetBox(description, new Vector2(224, 77), new Vector2(490, 32));
            description.alignment = TextAlignmentOptions.Center;
            ((RectTransform)paper.Find("category")).anchoredPosition = new Vector2(-20, 6);
            objectives.rectTransform.anchoredPosition = new Vector2(212, -50);
        }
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
        row.Find("Text (TMP)").GetComponent<TMP_Text>().text = name;
        row.Find("GameObject/Text (TMP)").GetComponent<TMP_Text>().text = state;
        row.gameObject.SetActive(true);
        return row;
    }

    private void ShowDetails()
    {
        title.text = selected?.Definition.Title ?? "";
        status.text = selected == null ? "" : tab == QuestStatus.Active ? "[진행 중]" : "[완료]";
        description.text = selected?.Definition.Description ?? "";
        objectives.text = selected == null ? "" : QuestWindow.DescribeObjectives(selected);
        rewards.text = selected == null ? "" : QuestWindow.DescribeRewards(selected.Definition);
    }
}
