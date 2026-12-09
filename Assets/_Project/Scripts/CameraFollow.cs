using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

// Exploration uses a player-centred orbit. Build modes disable this component and own the camera.
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class CameraFollow : MonoBehaviour
{
    // Keep the original exploration framing and wheel steps from this distance outward.
    private const float ExplorationNearDistance = 6f;
    private const float CloseUpWheelSteps = 6f;
    [SerializeField] private Transform target;
    [SerializeField] private Vector3 viewAngles = new Vector3(45f, 45f, 0f);
    [SerializeField, Min(0.1f), Tooltip("Starting distance; the wheel changes it within the limits below.")]
    private float distance = 12f;
    [SerializeField, Min(0.01f)] private float smoothTime = 0.15f;
    [Header("Wheel zoom")]
    [SerializeField, Min(0.1f)] private float minDistance = 3.85f;
    [SerializeField, Min(0.1f)] private float maxDistance = 30f;
    [SerializeField, Min(0.01f), Tooltip("Distance change per wheel notch.")]
    private float zoomStep = 1.5f;
    [SerializeField, Min(0.01f)] private float zoomSmoothTime = 0.08f;
    [SerializeField, Range(10f, 90f), Tooltip("Vertical field of view at full zoom.")]
    private float closeFieldOfView = 30f;
    [SerializeField, Tooltip("Vertical framing offset at full zoom, in metres relative to the player pivot.")]
    private float closeFocusOffset = -0.06f;
    [Header("Right-drag pitch")]
    [SerializeField, Range(1f, 85f)] private float minPitch = 3f;
    [SerializeField, Range(1f, 85f), Tooltip("Upper limit in degrees, capped at this scene's authored View Angles X.")]
    private float maxPitch = 50f;
    [SerializeField, Min(0.01f), Tooltip("Degrees of pitch per vertical pixel of mouse movement.")]
    private float pitchDragSpeed = 0.15f;
    [Header("Close-up look offset (same right-drag, near full zoom only)")]
    [SerializeField, Min(0f), Tooltip("좌우 최대 이동량(m). 우클릭 드래그 좌우로 움직입니다. 최대 확대에서 전부, 줌아웃할수록 줄어 멀리서는 0.")]
    private float horizontalOffsetLimit = 0.8f;
    [SerializeField, Min(0f), Tooltip("위아래 최대 이동량(m). 우클릭 위아래 드래그로 Pitch가 한계에 닿은 뒤 같은 방향으로 더 끌면 움직입니다.")]
    private float verticalOffsetLimit = 0.5f;
    [SerializeField, Min(0f), Tooltip("Metres of look offset per pixel of right-drag.")]
    private float offsetDragSpeed = 0.004f;

    private Vector3 followPosition;
    private Vector3 followVelocity;
    private float currentPitch;
    private bool draggingPitch;
    private bool initialized;
    private float targetDistance = -1f, currentDistance, zoomVelocity;
    private PlayerMovement targetMovement;
    private Camera viewCamera;
    private float explorationFieldOfView;
    // Camera-space offset of the pivot (x right, y up), metres. Only near full zoom; never moves the player.
    private Vector2 lookOffset;
    private float closeWeight;
    private readonly List<RaycastResult> pointerHits = new List<RaycastResult>();
    private EventSystem pointerOwner;
    private PointerEventData pointerData;

    private void Awake()
    {
        viewCamera = GetComponent<Camera>();
        explorationFieldOfView = viewCamera.fieldOfView;
    }

    private void OnDisable()
    {
        // Build mode takes over this same camera and uses its authored lens to frame the map.
        if (viewCamera != null) viewCamera.fieldOfView = explorationFieldOfView;
    }

    private void OnEnable()
    {
        initialized = false;
        followVelocity = Vector3.zero;
        draggingPitch = false;
        lookOffset = Vector2.zero;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) draggingPitch = false;
    }

    private void ReadCameraInput()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.rightButton.isPressed) draggingPitch = false;
        if (mouse == null) return;
        float scroll = mouse.scroll.ReadValue().y;
        bool wheelMoved = Mathf.Abs(scroll) >= 0.01f;
        bool pressed = mouse.rightButton.wasPressedThisFrame && mouse.rightButton.isPressed;
        if (!wheelMoved && !pressed && !draggingPitch) return;
        if (!CameraInputAllowed(mouse))
        {
            // A drag that started on UI or reached a modal must begin again in the world.
            draggingPitch = false;
            return;
        }
        if (wheelMoved) StepZoom(Mathf.Sign(scroll));

        if (pressed) draggingPitch = true;
        if (draggingPitch)
        {
            Vector2 delta = mouse.delta.ReadValue();
            DragVertical(delta.y);
            // Left/right: the drag's horizontal part looks to that side, near full zoom only.
            if (closeWeight > 0.001f) lookOffset.x += delta.x * offsetDragSpeed;
        }
    }

    // Up/down keeps the original right-drag pitch. Near full zoom, dragging on past a pitch limit moves the view
    // up/down instead; dragging back first returns that offset, then tilts again. Far away it is pitch only.
    private void DragVertical(float pixels)
    {
        float degrees = pixels * pitchDragSpeed;
        float metresPerDegree = offsetDragSpeed / Mathf.Max(0.0001f, pitchDragSpeed);
        if (lookOffset.y * degrees < 0f)
        {
            float back = lookOffset.y + degrees * metresPerDegree;
            if (back * lookOffset.y > 0f) { lookOffset.y = back; return; }
            degrees = back / Mathf.Max(0.0001f, metresPerDegree);
            lookOffset.y = 0f;
        }
        float pitchLimit = Mathf.Min(maxPitch, viewAngles.x);
        float next = currentPitch + degrees;
        currentPitch = Mathf.Clamp(next, Mathf.Min(minPitch, pitchLimit), pitchLimit);
        if (closeWeight > 0.001f) lookOffset.y += (next - currentPitch) * metresPerDegree;
    }

    private void StepZoom(float direction)
    {
        // Express distance as notches from the previous zoom limit so crossing it is reversible.
        // The additional six notches let the player choose the size of the close-up.
        float notches = targetDistance >= ExplorationNearDistance
            ? (targetDistance - ExplorationNearDistance) / zoomStep
            : -CloseUpWheelSteps * Mathf.InverseLerp(ExplorationNearDistance, minDistance, targetDistance);
        notches -= direction;
        float next = notches >= 0f
            ? ExplorationNearDistance + notches * zoomStep
            : Mathf.Lerp(ExplorationNearDistance, minDistance, -notches / CloseUpWheelSteps);
        targetDistance = Mathf.Clamp(next, minDistance, Mathf.Max(minDistance, maxDistance));
    }

    private bool CameraInputAllowed(Mouse mouse)
    {
        if (!Application.isFocused || Time.timeScale <= 0f || SceneTransitionService.IsTraveling) return false;
        if (targetMovement == null) targetMovement = target.GetComponentInParent<PlayerMovement>();
        if (targetMovement != null && !targetMovement.isActiveAndEnabled) return false;

        // Query the current pointer position, including UI opened in this frame's Update.
        EventSystem events = EventSystem.current;
        if (events == null) return true;
        if (pointerOwner != events)
        {
            pointerOwner = events;
            pointerData = new PointerEventData(events);
        }
        pointerData.position = mouse.position.ReadValue();
        events.RaycastAll(pointerData, pointerHits);
        // HUD elements and modal popups (their full-screen input blockers) still take the wheel. The transparent
        // until-click story-line blocker does not: it exists only to keep left clicks off the world, and while it
        // was up the wheel and right-drag were silently ignored.
        foreach (RaycastResult hit in pointerHits)
            if (!PlayerFeedbackUI.IsUntilClickBlocker(hit.gameObject)) return false;
        return true;
    }

    private void LateUpdate()
    {
        if (target == null)
            return;

        float pitchLimit = Mathf.Min(maxPitch, viewAngles.x);
        // New scenes begin at their own quarter view. A resumed scene keeps its pitch and wheel distance.
        if (targetDistance < 0f)
        {
            currentPitch = pitchLimit;
            targetDistance = currentDistance = Mathf.Clamp(distance, minDistance, Mathf.Max(minDistance, maxDistance));
        }
        if (!initialized)
        {
            followPosition = target.position;
            initialized = true;
        }

        ReadCameraInput();
        currentPitch = Mathf.Clamp(currentPitch, Mathf.Min(minPitch, pitchLimit), pitchLimit);
        Quaternion rotation = Quaternion.Euler(currentPitch, viewAngles.y, viewAngles.z);
        followPosition = Vector3.SmoothDamp(
            followPosition, target.position, ref followVelocity,
            smoothTime, Mathf.Infinity, Time.deltaTime);
        currentDistance = Mathf.SmoothDamp(currentDistance, targetDistance, ref zoomVelocity, zoomSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
        // At portrait distance use the interpolated player's position directly so running or turning
        // cannot carry the body out of frame while the ordinary exploration pivot catches up.
        float nearLimit = Mathf.Min(minDistance, ExplorationNearDistance);
        closeWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ExplorationNearDistance, nearLimit, currentDistance));
        // The look offset shrinks with the close-up weight: zooming out brings the view back to the player.
        lookOffset.x = Mathf.Clamp(lookOffset.x, -horizontalOffsetLimit * closeWeight, horizontalOffsetLimit * closeWeight);
        lookOffset.y = Mathf.Clamp(lookOffset.y, -verticalOffsetLimit * closeWeight, verticalOffsetLimit * closeWeight);
        Vector3 pivot = Vector3.Lerp(followPosition, target.position, closeWeight) + Vector3.up * (closeFocusOffset * closeWeight)
                        + rotation * new Vector3(lookOffset.x, lookOffset.y, 0f);
        float fieldOfView = Mathf.Lerp(explorationFieldOfView, Mathf.Min(closeFieldOfView, explorationFieldOfView), closeWeight);
        if (viewCamera.fieldOfView != fieldOfView) viewCamera.fieldOfView = fieldOfView;
        transform.SetPositionAndRotation(pivot + rotation * Vector3.back * currentDistance, rotation);
    }
}
