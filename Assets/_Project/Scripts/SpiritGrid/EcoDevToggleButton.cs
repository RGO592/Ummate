using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The designer button drives the same free-placement state used by the ecosystem.
[DisallowMultipleComponent]
public sealed class EcoDevToggleButton : MonoBehaviour
{
    [SerializeField] private Color offColor = Color.white;
    [SerializeField] private Color onColor = Color.white;
    private Button button;
    private TMP_Text label;

    private void Awake() => EcoDevMode.SetFreePlacement(false);

    internal void Bind(DesignerGuideView view)
    {
        UnwireButton();
        button = view.Developer;
        label = view.DeveloperLabel;
        if (isActiveAndEnabled) WireButton();
        Refresh();
    }

    private void OnEnable()
    {
        EcoDevMode.Changed += Refresh;
        WireButton();
        Refresh();
    }

    private void OnDisable()
    {
        UnwireButton();
        EcoDevMode.Changed -= Refresh;
    }

    private void WireButton()
    {
        if (!button) return;
        UnwireButton();
        button.onClick.AddListener(EcoDevMode.ToggleFreePlacement);
    }

    private void UnwireButton()
    {
        if (button) button.onClick.RemoveListener(EcoDevMode.ToggleFreePlacement);
    }

    private void Refresh()
    {
        bool on = EcoDevMode.FreePlacement;
        if (button && button.targetGraphic) button.targetGraphic.color = on ? onColor : offColor;
        if (label) label.text = on ? "DEV\nON" : "DEV";
    }
}
