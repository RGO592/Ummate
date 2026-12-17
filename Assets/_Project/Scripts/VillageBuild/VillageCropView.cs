using UnityEngine;

// Presentation only. Growth and persistence stay with the existing plot components.
[DisallowMultipleComponent]
public sealed class VillageCropView : MonoBehaviour
{
    [SerializeField] private GameObject seeded;
    [SerializeField] private GameObject growing;
    [SerializeField] private GameObject harvestable;
    [SerializeField] private Renderer legacyCorn;
    [SerializeField] private GameObject soil;

    private FarmPlot field;
    private FlowerBed bed;
    private GameObject shown;
    private bool showingCorn;

    private void Awake()
    {
        field = GetComponent<FarmPlot>();
        bed = GetComponent<FlowerBed>();
    }

    private void LateUpdate()
    {
        bool corn = field && field.CurrentCrop == FarmPlot.CropKind.Corn &&
                    (field.State == FarmPlot.CropState.Growing || field.State == FarmPlot.CropState.ReadyToHarvest);
        if (corn != showingCorn)
        {
            showingCorn = corn;
            legacyCorn.gameObject.SetActive(corn);
            soil.SetActive(!corn);
        }

        GameObject next = null;
        if (field && !corn)
        {
            if (field.State == FarmPlot.CropState.ReadyToHarvest) next = harvestable;
            else if (field.State == FarmPlot.CropState.Growing)
                next = field.WateredToday || field.GrowthDays > 0 ? growing : seeded;
        }
        else if (bed)
        {
            next = bed.State switch
            {
                FlowerBed.BedState.Planted => seeded,
                FlowerBed.BedState.Watered => growing,
                FlowerBed.BedState.ReadyToHarvest => harvestable,
                _ => null
            };
        }
        if (shown == next) return;
        if (shown) shown.SetActive(false);
        shown = next;
        if (shown) shown.SetActive(true);
    }
}
