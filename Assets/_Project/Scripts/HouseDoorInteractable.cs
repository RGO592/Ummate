using UnityEngine;

[DisallowMultipleComponent]
public sealed class HouseDoorInteractable : Interactable
{
    [SerializeField] private GameDay gameDay;
    [SerializeField] private SleepTransition sleepTransition;

    // Story hook (V03 first visit): returns true when it handled this F press instead of sleeping.
    public static System.Func<GameObject, bool> BeforeSleep;

    public override void Interact(GameObject interactor)
    {
        if (BeforeSleep != null && BeforeSleep(interactor)) return;
        if (sleepTransition != null) sleepTransition.TrySleep();
        else if (gameDay != null) gameDay.Sleep();
    }

    public override string GetInteractionPrompt(GameObject interactor) =>
        sleepTransition != null || gameDay != null ? "잠자기" : null;
}
