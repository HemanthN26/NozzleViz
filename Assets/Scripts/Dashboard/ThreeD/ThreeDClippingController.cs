using UnityEngine;

public class ThreeDClippingController : MonoBehaviour
{
    private static readonly int ClipEnabledId = Shader.PropertyToID("_ClipEnabled");
    private static readonly int ClipPlanePositionId = Shader.PropertyToID("_ClipPlanePosition");
    private static readonly int ClipPlaneNormalId = Shader.PropertyToID("_ClipPlaneNormal");
    private static readonly int ClipInvertId = Shader.PropertyToID("_ClipInvert");

    [SerializeField] private bool clippingEnabled;
    [SerializeField, Range(0f, 1f)] private float normalizedPosition = 0.5f;
    [SerializeField] private bool invert;

    private ThreeDNozzleRenderer nozzleRenderer;
    private Material nozzleMaterial;
    private bool hasLoggedEnable;
    private bool hasLoggedBounds;
    private bool hasLoggedWorking;
    private Vector3 lastPlanePosition;
    private Vector3 lastPlaneNormal = Vector3.right;
    private Bounds lastBounds;

    public bool ClippingEnabled => clippingEnabled;
    public float NormalizedPosition => normalizedPosition;
    public bool Invert => invert;
    public Vector3 LastPlanePosition => lastPlanePosition;
    public Vector3 LastPlaneNormal => lastPlaneNormal;
    public Bounds LastBounds => lastBounds;

    public void Initialize(ThreeDNozzleRenderer renderer)
    {
        nozzleRenderer = renderer;
        nozzleMaterial = renderer == null ? null : renderer.RuntimeMaterial;
        Apply();
    }

    public void RefreshMaterial()
    {
        nozzleMaterial = nozzleRenderer == null ? null : nozzleRenderer.RuntimeMaterial;
        Apply();
    }

    public void SetClippingEnabled(bool enabled)
    {
        clippingEnabled = enabled;
        Apply();
    }

    public void SetNormalizedPosition(float value)
    {
        normalizedPosition = Mathf.Clamp01(value);
        clippingEnabled = true;
        Apply();
        Debug.Log("[3D Clip Debug] Slider=" + normalizedPosition.ToString("0.000") +
            " | PlanePosition=" + lastPlanePosition.ToString("F3") +
            " | Enabled=" + clippingEnabled +
            " | Material=" + GetMaterialDebugLabel());
    }

    public void SetInvert(bool enabled)
    {
        invert = enabled;
        Apply();
    }

    public void ResetClip()
    {
        clippingEnabled = false;
        normalizedPosition = 0.5f;
        invert = false;
        hasLoggedEnable = false;
        hasLoggedWorking = false;
        Apply();
    }

    private void Apply()
    {
        if (nozzleRenderer != null)
        {
            nozzleRenderer.GetMaterialDebugLabel();
            nozzleMaterial = nozzleRenderer.RuntimeMaterial;
        }

        if (nozzleMaterial == null)
            return;

        Bounds bounds = nozzleRenderer == null
            ? new Bounds(Vector3.zero, Vector3.one)
            : nozzleRenderer.RendererBounds;
        lastBounds = bounds;
        if (!hasLoggedBounds)
        {
            hasLoggedBounds = true;
            Debug.Log("[3D Clip Bounds] Min=" + bounds.min.ToString("F3") +
                " | Max=" + bounds.max.ToString("F3") +
                " | Size=" + bounds.size.ToString("F3"));
        }

        Vector3 normal = Vector3.right;
        lastPlaneNormal = normal;

        Vector3 planePosition = new Vector3(
            Mathf.Lerp(bounds.min.x, bounds.max.x, normalizedPosition),
            bounds.center.y,
            bounds.center.z);
        lastPlanePosition = planePosition;

        nozzleMaterial.SetFloat(ClipEnabledId, clippingEnabled ? 1f : 0f);
        nozzleMaterial.SetVector(ClipPlanePositionId, planePosition);
        nozzleMaterial.SetVector(ClipPlaneNormalId, normal);
        nozzleMaterial.SetFloat(ClipInvertId, invert ? 1f : 0f);

        if (clippingEnabled && !hasLoggedEnable)
        {
            hasLoggedEnable = true;
            Debug.Log("[3D Clip] Enabled=true | Axis=X | Position=" + planePosition.ToString("F3") +
                " | Normal=" + normal.ToString("F3") +
                " | Bounds=" + bounds);
        }

        if (clippingEnabled && !hasLoggedWorking)
        {
            hasLoggedWorking = true;
            Debug.Log("[3D Clip Working]\n" +
                "Slider: " + normalizedPosition.ToString("0.000") + "\n" +
                "Plane position: " + planePosition.ToString("F3") + "\n" +
                "Material: " + GetMaterialDebugLabel() + "\n" +
                "Shader: " + (nozzleMaterial.shader == null ? "null" : nozzleMaterial.shader.name) + "\n" +
                "Bounds: " + bounds + "\n" +
                "Visible side: " + (invert ? "-X" : "+X"));
        }
    }

    private string GetMaterialDebugLabel()
    {
        if (nozzleRenderer != null)
        {
            string label = nozzleRenderer.GetMaterialDebugLabel();
            nozzleMaterial = nozzleRenderer.RuntimeMaterial;
            return label;
        }

        if (nozzleMaterial == null)
            return "null";

        return nozzleMaterial.name;
    }
}
