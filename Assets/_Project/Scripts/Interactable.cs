using UnityEngine;

public abstract class Interactable : MonoBehaviour
{
    public abstract void Interact(GameObject interactor);

    // Short action label for the shared "[F] ..." prompt, e.g. "나무 베기". Reads current state only and
    // never changes it. Null or empty hides the prompt.
    public virtual string GetInteractionPrompt(GameObject interactor) => null;

    // False takes this target out of the single target rule (PlayerInteractor.FindTarget): no prompt and F skips it,
    // e.g. an empty plot when the player owns nothing to plant there. Reads current state only.
    public virtual bool IsAvailableTo(GameObject interactor) => true;
}
