using System;
using UnityEngine;

// Report crossings even on a return visit. The sequence decides which ones count.
[RequireComponent(typeof(BoxCollider))]
public sealed class TutorialLandmark : MonoBehaviour
{
    [SerializeField] private int step;
    public int Step => step;
    public event Action<int> Reached;

    private void OnTriggerEnter(Collider other)
    {
        Rigidbody body = other.attachedRigidbody;
        if (body && body.gameObject.scene == gameObject.scene && body.GetComponent<PlayerMovement>())
            Reached?.Invoke(step);
    }
}
