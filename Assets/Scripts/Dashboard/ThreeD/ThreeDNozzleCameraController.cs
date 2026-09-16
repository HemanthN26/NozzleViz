using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class ThreeDNozzleCameraController : MonoBehaviour
{
    [SerializeField] private Camera targetCamera;
    [SerializeField] private Transform pivot;
    [SerializeField] private float distance = 8f;
    [SerializeField] private float minDistance = 2.5f;
    [SerializeField] private float maxDistance = 18f;
    [SerializeField] private Vector2 orbitAngles = new Vector2(26f, 35f);
    [SerializeField] private float framingMargin = 1.4f;
    [SerializeField] private float zoomSensitivity = 0.0026f;
    [SerializeField] private float zoomSmoothing = 14f;

    private RectTransform inputRect;
    private RectTransform[] blockedRects;
    private Canvas inputCanvas;
    private Vector2 previousMousePosition;
    private bool dragging;
    private bool panning;
    private Bounds framedBounds = new Bounds(Vector3.zero, Vector3.one);
    private bool hasBounds;
    private bool inspectEnabled;
    private bool hasLoggedInspectEnabled;
    private float targetDistance = 8f;

    public Camera Camera => targetCamera;
    public Vector3 CameraPosition => targetCamera == null ? Vector3.zero : targetCamera.transform.position;
    public Vector3 TargetPosition => pivot == null ? Vector3.zero : pivot.position;
    public float Distance => distance;
    public bool InspectEnabled => inspectEnabled;

    public void Initialize(Camera camera, Transform cameraPivot)
    {
        Initialize(camera, cameraPivot, null, null);
    }

    public void Initialize(Camera camera, Transform cameraPivot, RectTransform viewportRect, RectTransform[] interactionBlockers)
    {
        targetCamera = camera;
        pivot = cameraPivot;
        inputRect = viewportRect;
        blockedRects = interactionBlockers;
        inputCanvas = inputRect == null ? null : inputRect.GetComponentInParent<Canvas>();
        targetDistance = distance;
        ApplyCamera();
    }

    private void Update()
    {
        if (targetCamera == null || pivot == null || !inspectEnabled)
            return;

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        Vector2 position = mouse.position.ReadValue();
        bool pointerAllowed = IsPointerAllowed(position);
        bool shiftPressed = Keyboard.current != null &&
            (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

        if (mouse.leftButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)
        {
            previousMousePosition = position;
            dragging = pointerAllowed && mouse.leftButton.isPressed && !shiftPressed;
            panning = pointerAllowed && (mouse.middleButton.isPressed || mouse.rightButton.isPressed || (mouse.leftButton.isPressed && shiftPressed));
        }

        if (mouse.leftButton.wasReleasedThisFrame)
            dragging = false;
        if (mouse.middleButton.wasReleasedThisFrame)
            panning = false;
        if (mouse.rightButton.wasReleasedThisFrame)
            panning = false;

        Vector2 delta = position - previousMousePosition;
        previousMousePosition = position;

        if (dragging)
        {
            orbitAngles.x = Mathf.Clamp(orbitAngles.x - delta.y * 0.18f, -80f, 80f);
            orbitAngles.y += delta.x * 0.18f;
            ApplyCamera();
        }
        else if (panning)
        {
            Vector3 right = targetCamera.transform.right;
            Vector3 up = targetCamera.transform.up;
            pivot.position += (-right * delta.x - up * delta.y) * distance * 0.0008f;
            ApplyCamera();
        }

        float scroll = mouse.scroll.ReadValue().y;
        if (pointerAllowed && !Mathf.Approximately(scroll, 0f))
        {
            float zoomFactor = Mathf.Exp(-scroll * zoomSensitivity);
            targetDistance = Mathf.Clamp(targetDistance * zoomFactor, minDistance, maxDistance);
        }

        if (!Mathf.Approximately(distance, targetDistance))
        {
            float t = 1f - Mathf.Exp(-zoomSmoothing * Time.deltaTime);
            distance = Mathf.Lerp(distance, targetDistance, t);
            ApplyCamera();
        }
    }

    public void ResetView()
    {
        orbitAngles = new Vector2(26f, 35f);
        FrameCurrentBounds();
    }

    public void SetInspectEnabled(bool enabled)
    {
        inspectEnabled = enabled;
        dragging = false;
        panning = false;

        if (inspectEnabled && !hasLoggedInspectEnabled)
        {
            hasLoggedInspectEnabled = true;
            Debug.Log("[3D Inspect] Enabled=true | Orbit=true | Pan=true | Zoom=true");
        }
    }

    public void SetIsometric()
    {
        // The nozzle longitudinal axis is mesh local X; this yaw/pitch keeps X visible while revealing circular depth.
        orbitAngles = new Vector2(26f, 35f);
        FrameCurrentBounds();
    }

    public void SetSide()
    {
        // Side profile looks across the mesh Z axis so the X/Y nozzle silhouette is exact.
        orbitAngles = new Vector2(0f, 90f);
        FrameCurrentBounds();
    }

    public void SetFront()
    {
        // Front view looks along the nozzle X axis toward the inlet/outlet circular cross-section.
        orbitAngles = new Vector2(0f, 0f);
        FrameCurrentBounds();
    }

    public void SetTop()
    {
        orbitAngles = new Vector2(80f, 90f);
        FrameCurrentBounds();
    }

    public void FrameBounds(Bounds bounds)
    {
        framedBounds = bounds;
        hasBounds = true;
        FrameCurrentBounds();
    }

    public bool IsUsingCamera(Camera camera)
    {
        return targetCamera == camera;
    }

    public bool IsPointerAllowedForWorld(Vector2 screenPosition)
    {
        return IsPointerAllowed(screenPosition);
    }

    private void ApplyCamera()
    {
        if (targetCamera == null || pivot == null)
            return;

        Quaternion rotation = Quaternion.Euler(orbitAngles.x, orbitAngles.y, 0f);
        targetCamera.transform.position = pivot.position + rotation * new Vector3(0f, 0f, -distance);
        targetCamera.transform.rotation = rotation;
    }

    private void FrameCurrentBounds()
    {
        if (targetCamera == null || pivot == null)
            return;

        Bounds bounds = hasBounds ? framedBounds : new Bounds(Vector3.zero, Vector3.one);
        pivot.position = bounds.center;
        Quaternion rotation = Quaternion.Euler(orbitAngles.x, orbitAngles.y, 0f);
        Vector3 right = rotation * Vector3.right;
        Vector3 up = rotation * Vector3.up;
        Vector3 extents = bounds.extents;
        float projectedHalfWidth =
            Mathf.Abs(right.x) * extents.x +
            Mathf.Abs(right.y) * extents.y +
            Mathf.Abs(right.z) * extents.z;
        float projectedHalfHeight =
            Mathf.Abs(up.x) * extents.x +
            Mathf.Abs(up.y) * extents.y +
            Mathf.Abs(up.z) * extents.z;

        float fovRadians = Mathf.Max(1f, targetCamera.fieldOfView) * Mathf.Deg2Rad;
        float aspect = Mathf.Max(0.1f, targetCamera.aspect);
        float verticalDistance = projectedHalfHeight / Mathf.Tan(fovRadians * 0.5f);
        float horizontalFov = 2f * Mathf.Atan(Mathf.Tan(fovRadians * 0.5f) * aspect);
        float horizontalDistance = projectedHalfWidth / Mathf.Tan(horizontalFov * 0.5f);
        float radius = Mathf.Max(0.5f, bounds.extents.magnitude);
        distance = Mathf.Max(verticalDistance, horizontalDistance) * framingMargin;
        minDistance = Mathf.Max(0.15f, radius * 0.65f);
        maxDistance = Mathf.Max(minDistance + 0.5f, distance * 3.5f);
        targetDistance = distance;
        targetCamera.nearClipPlane = Mathf.Max(0.01f, distance - radius * 3f);
        targetCamera.farClipPlane = distance + radius * 4f;
        ApplyCamera();
    }

    private bool IsPointerAllowed(Vector2 screenPosition)
    {
        if (inputRect == null)
            return true;

        Camera uiCamera = inputCanvas != null && inputCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? inputCanvas.worldCamera
            : null;

        if (!RectTransformUtility.RectangleContainsScreenPoint(inputRect, screenPosition, uiCamera))
            return false;

        if (blockedRects != null)
        {
            for (int i = 0; i < blockedRects.Length; i++)
            {
                RectTransform blocked = blockedRects[i];
                if (blocked != null &&
                    blocked.gameObject.activeInHierarchy &&
                    RectTransformUtility.RectangleContainsScreenPoint(blocked, screenPosition, uiCamera))
                {
                    return false;
                }
            }
        }

        return EventSystem.current == null || EventSystem.current.enabled;
    }
}
