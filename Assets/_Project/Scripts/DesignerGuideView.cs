using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The designer's guide controls are shared by the village and ecosystem presenters.
internal sealed class DesignerGuideView
{
    public readonly RectTransform Panel, MainArea, SubArea;
    public readonly TMP_Text MainText, SubText, DeveloperLabel;
    public readonly Button Close, Reopen, Developer;
    public readonly Vector2 MainPosition;

    private DesignerGuideView(Transform root, Button developer)
    {
        Panel = root.Find("TooltipPanel") as RectTransform;
        MainArea = Panel?.Find("MainTextArea") as RectTransform;
        SubArea = Panel?.Find("SubTextArea") as RectTransform;
        MainText = MainArea?.Find("MainText")?.GetComponent<TMP_Text>();
        SubText = SubArea?.Find("SubText")?.GetComponent<TMP_Text>();
        Close = Panel?.Find("CloseButton")?.GetComponent<Button>();
        Reopen = root.Find("TooltipOpenButton")?.GetComponent<Button>();
        if (Panel && Close && Reopen)
        {
            var title = Panel.Find("TipTitle").GetComponent<TMP_Text>();
            var header = new GameObject("TipHeader", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            header.SetParent(root, false);
            header.anchorMin = Panel.anchorMin;
            header.anchorMax = Panel.anchorMax;
            header.pivot = Panel.pivot;
            header.anchoredPosition = Panel.anchoredPosition;
            header.sizeDelta = new Vector2(Panel.sizeDelta.x, 34f);
            var background = header.GetComponent<Image>();
            var source = Panel.GetComponent<Image>();
            background.sprite = source.sprite;
            background.type = source.type;
            background.color = source.color;
            background.raycastTarget = false;
            title.transform.SetParent(header, false);
            Panel.Find("TipIcon")?.SetParent(header, false);
            CollapsibleMissionUI.PlaceHeaderButton(Close, header, true, title.color, .4f);
            CollapsibleMissionUI.PlaceHeaderButton(Reopen, header, false, title.color, .4f);
        }
        Developer = developer;
        DeveloperLabel = developer.GetComponentInChildren<TMP_Text>(true);
        MainPosition = MainArea ? MainArea.anchoredPosition : Vector2.zero;
    }

    public static DesignerGuideView Find(Transform root, Button developer)
    {
        if (!root || !developer) return null;
        var view = new DesignerGuideView(root, developer);
        return view.MainText && view.SubText && view.Close && view.Reopen && view.DeveloperLabel ? view : null;
    }
}
