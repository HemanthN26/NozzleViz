using UnityEngine;
using UnityEngine.InputSystem;

public class ModelView : MonoBehaviour
{
    [SerializeField] private Transform modelRoot;
    [SerializeField] private int axialSegments = 96;
    [SerializeField] private int radialSegments = 48;
    [SerializeField] private float fitWidth = 9f;
    [SerializeField] private float fitHeight = 5f;
    [SerializeField] private Color modelColor = new Color(0.72f, 0.82f, 0.92f, 1f);

    private Transform worldParent;
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private Mesh sharedMesh;
    private Vector3 previousMousePosition;
    private bool isDragging;
    private float zoom = 1f;
    private float baseScale = 1f;

    public Mesh SharedMesh => sharedMesh;

    public void Initialize(Transform parent)
    {
        worldParent = parent;
        EnsureObjects();
        SetVisible(false);
    }

    public void Refresh(NozzleGeometryData geometry)
    {
        EnsureObjects();

        if (sharedMesh != null)
            Destroy(sharedMesh);

        sharedMesh = NozzleMeshUtility.CreateNozzleMesh(geometry, axialSegments, radialSegments);
        meshFilter.sharedMesh = sharedMesh;
        FitModel();
    }

    public void SetVisible(bool isVisible)
    {
        gameObject.SetActive(isVisible);

        if (modelRoot != null)
            modelRoot.gameObject.SetActive(isVisible);
    }

    private void Update()
    {
        if (!gameObject.activeSelf || modelRoot == null)
            return;

        HandleRotation();
        HandleZoom();
    }

    private void EnsureObjects()
    {
        if (modelRoot == null)
        {
            GameObject rootObject = new GameObject("InteractiveNozzleModel");
            rootObject.transform.SetParent(worldParent != null ? worldParent : transform, false);
            modelRoot = rootObject.transform;
        }

        meshFilter = modelRoot.GetComponent<MeshFilter>();
        if (meshFilter == null)
            meshFilter = modelRoot.gameObject.AddComponent<MeshFilter>();

        meshRenderer = modelRoot.GetComponent<MeshRenderer>();
        if (meshRenderer == null)
            meshRenderer = modelRoot.gameObject.AddComponent<MeshRenderer>();

        if (meshRenderer.sharedMaterial == null)
        {
            Material material = new Material(Shader.Find("Standard"));
            material.color = modelColor;
            meshRenderer.sharedMaterial = material;
        }
    }

    private void FitModel()
    {
        if (sharedMesh == null || modelRoot == null)
            return;

        Bounds bounds = sharedMesh.bounds;
        float scale = Mathf.Min(
            fitWidth / Mathf.Max(0.0001f, bounds.size.x),
            fitHeight / Mathf.Max(0.0001f, Mathf.Max(bounds.size.y, bounds.size.z)));

        baseScale = scale;
        zoom = 1f;
        modelRoot.localPosition = Vector3.zero;
        modelRoot.localRotation = Quaternion.Euler(18f, -35f, 0f);
        modelRoot.localScale = Vector3.one * baseScale;
    }

    private void HandleRotation()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        if (mouse.leftButton.wasPressedThisFrame)
        {
            isDragging = true;
            previousMousePosition = mouse.position.ReadValue();
        }

        if (mouse.leftButton.wasReleasedThisFrame)
            isDragging = false;

        if (!isDragging)
            return;

        Vector3 currentPosition = mouse.position.ReadValue();
        Vector3 delta = currentPosition - previousMousePosition;
        previousMousePosition = currentPosition;
        modelRoot.Rotate(Vector3.up, -delta.x * 0.35f, Space.World);
        modelRoot.Rotate(Vector3.right, delta.y * 0.35f, Space.World);
    }

    private void HandleZoom()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        float scroll = mouse.scroll.ReadValue().y;
        if (Mathf.Approximately(scroll, 0f))
            return;

        zoom = Mathf.Clamp(zoom + scroll * 0.08f, 0.45f, 2.4f);
        modelRoot.localScale = Vector3.one * baseScale * zoom;
    }
}
