using System;
using UnityEngine;

// A story-driven F target placed in the village scene (weeds, the well, the cauldron, a villager).
// Scene setup: put it on an object with a collider (a trigger is fine) inside F reach, pick its Role, and keep the
// art under a child named "Visual" (a dug weed hides it until it grows back).
// StarterStoryDirector finds these by Role and supplies the prompt, availability and the F action.
[DisallowMultipleComponent]
public sealed class StoryInteractable : Interactable
{
    public enum StoryRole { Weed, Well, Cauldron, Neighbor }

    [SerializeField] private StoryRole role;

    public StoryRole Role => role;
    public Func<GameObject, bool> Available;
    public Func<GameObject, string> Prompt;
    public Action<GameObject> Interacted;

    // A dug weed until it grows back.
    public bool Depleted { get; private set; }

    public override bool IsAvailableTo(GameObject interactor) =>
        Interacted != null && !Depleted && !StoryDialogue.BlocksInteraction && (Available == null || Available(interactor));

    public override string GetInteractionPrompt(GameObject interactor) => Prompt?.Invoke(interactor);

    public override void Interact(GameObject interactor)
    {
        if (IsAvailableTo(interactor)) Interacted?.Invoke(interactor);
    }

    public void SetDepleted(bool depleted)
    {
        Depleted = depleted;
        Transform visual = transform.Find("Visual");
        if (visual != null) visual.gameObject.SetActive(!depleted);
    }
}
