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
