using UnityEngine;

public class ThreeDStationMarkers : MonoBehaviour
{
    private const int RingSegments = 96;

    private StationMarker inletMarker;
    private StationMarker throatMarker;
    private StationMarker outletMarker;
    private Material ringMaterial;
    private Material labelMaterial;
    private bool markersEnabled;
    private bool disabledLogEmitted;

    public void SetVisible(bool visible)
    {
        markersEnabled = visible;
        if (!visible)
        {
            ClearMarkers();
            return;
        }

        disabledLogEmitted = false;
        SetMarkerVisible(inletMarker, visible);
        SetMarkerVisible(throatMarker, visible);
        SetMarkerVisible(outletMarker, visible);
    }

    public void Refresh(Mesh mesh, NozzleGeometryData geometry, Camera labelCamera)
    {
        if (!markersEnabled)
        {
            ClearMarkers();
            return;
        }

        if (mesh == null)
            return;

        EnsureMaterials();
        EnsureMarker("InletMarker", "INLET", ref inletMarker, new Color(0.35f, 0.95f, 1f, 0.88f), labelCamera);
        EnsureMarker("ThroatMarker", "THROAT", ref throatMarker, new Color(0.72f, 0.86f, 0.9f, 0.68f), labelCamera);
        EnsureMarker("OutletMarker", "OUTLET", ref outletMarker, new Color(0.35f, 0.95f, 1f, 0.88f), labelCamera);

        UpdateMarker(inletMarker, -NozzleMeshUtility.ConvergingLength, NozzleMeshUtility.InletDiameter * 0.5f, geometry);
        UpdateMarker(throatMarker, 0f, NozzleMeshUtility.ThroatDiameter * 0.5f, geometry);
        UpdateMarker(outletMarker, geometry.diffuserLength, geometry.outletDiameter * 0.5f, geometry);
        SetVisible(markersEnabled);
    }

    public void ClearMarkers()
    {
        DestroyMarker(ref inletMarker);
        DestroyMarker(ref throatMarker);
        DestroyMarker(ref outletMarker);
        DestroyStaleMarkerRoots();
        LogDisabledState();
    }

    private void SetMarkerVisible(StationMarker marker, bool visible)
    {
        if (marker.root != null)
            marker.root.gameObject.SetActive(visible);
        if (marker.ring != null)
            marker.ring.enabled = visible;
        if (marker.label != null)
            marker.label.gameObject.SetActive(visible);
    }

    private void EnsureMaterials()
    {
        if (ringMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("Sprites/Default");
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("Unlit/Color");
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("Hidden/Internal-Colored");
            ringMaterial = new Material(shader);
            ringMaterial.name = "ThreeDStationRingMaterial";
        }

        if (labelMaterial == null)
        {
            Shader shader = Shader.Find("GUI/Text Shader");
            labelMaterial = new Material(shader != null ? shader : Shader.Find("Unlit/Color"));
            labelMaterial.name = "ThreeDStationLabelMaterial";
        }
    }

    private void EnsureMarker(string objectName, string label, ref StationMarker marker, Color color, Camera labelCamera)
    {
        if (marker.root == null)
        {
            GameObject root = new GameObject(objectName);
            root.transform.SetParent(transform, false);
            root.layer = gameObject.layer;

            GameObject ringObject = new GameObject("Ring", typeof(LineRenderer));
            ringObject.transform.SetParent(root.transform, false);
            ringObject.layer = gameObject.layer;
            LineRenderer ring = ringObject.GetComponent<LineRenderer>();
            ring.useWorldSpace = false;
            ring.positionCount = RingSegments + 1;
            ring.widthMultiplier = 0.014f;
            ring.numCornerVertices = 2;
            ring.numCapVertices = 2;
            ring.sharedMaterial = ringMaterial;
            Debug.Log("[3D Station] Marker ring created: " + objectName + "/Ring | component=LineRenderer");

            GameObject labelObject = new GameObject("Label", typeof(TextMesh), typeof(StationLabelBillboard));
            labelObject.transform.SetParent(root.transform, false);
            labelObject.layer = gameObject.layer;
            TextMesh text = labelObject.GetComponent<TextMesh>();
            text.text = label;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = 32;
            text.characterSize = 0.075f;
            text.color = color;
            MeshRenderer textRenderer = labelObject.GetComponent<MeshRenderer>();
            if (textRenderer != null)
                textRenderer.sharedMaterial = labelMaterial;

            StationLabelBillboard billboard = labelObject.GetComponent<StationLabelBillboard>();
            billboard.SetCamera(labelCamera);

            marker.root = root.transform;
            marker.ring = ring;
            marker.label = labelObject.transform;
        }

        if (marker.ring != null)
        {
            marker.ring.startColor = color;
            marker.ring.endColor = color;
        }
    }

    private void DestroyMarker(ref StationMarker marker)
    {
        if (marker.root != null)
            DestroyMarkerRoot(marker.root.gameObject);

        marker.root = null;
        marker.ring = null;
        marker.label = null;
    }

    private void DestroyStaleMarkerRoots()
    {
        Transform cleanupRoot = GetCleanupRoot();
        if (cleanupRoot == null)
            return;

        DestroyExactMarkerRoot(cleanupRoot, "InletMarker");
        DestroyExactMarkerRoot(cleanupRoot, "ThroatMarker");
        DestroyExactMarkerRoot(cleanupRoot, "OutletMarker");
    }

    private Transform GetCleanupRoot()
    {
        return transform.parent != null ? transform.parent : transform;
    }

    private void DestroyExactMarkerRoot(Transform cleanupRoot, string markerName)
    {
        Transform[] children = cleanupRoot.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null || child.name != markerName)
                continue;

            DestroyMarkerRoot(child.gameObject);
        }
    }

    private void DestroyMarkerRoot(GameObject markerRoot)
    {
        if (markerRoot == null)
            return;

        markerRoot.SetActive(false);
        if (Application.isPlaying)
            Destroy(markerRoot);
        else
            DestroyImmediate(markerRoot);
    }

    private void LogDisabledState()
    {
        if (disabledLogEmitted)
            return;

        Transform cleanupRoot = GetCleanupRoot();
        int remainingRoots = 0;
        int remainingLineRenderers = 0;
        if (cleanupRoot != null)
        {
            Transform[] children = cleanupRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                Transform child = children[i];
                if (child == null || !IsStationMarkerRootName(child.name))
                    continue;
                if (!child.gameObject.activeInHierarchy)
                    continue;

                remainingRoots++;
                LineRenderer[] lines = child.GetComponentsInChildren<LineRenderer>(true);
                for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
                {
                    LineRenderer line = lines[lineIndex];
                    if (line == null || !line.enabled || !line.gameObject.activeInHierarchy)
                        continue;

                    remainingLineRenderers++;
                    Debug.LogWarning("[3D Markers] Remaining LineRenderer: " +
                        VisualizationLayerUtility.GetHierarchyPath(line.transform));
                }
            }
        }

        Debug.Log("[3D Markers] Disabled | remaining marker roots=" + remainingRoots +
            " | remaining LineRenderers=" + remainingLineRenderers);
        disabledLogEmitted = true;
    }

    private bool IsStationMarkerRootName(string objectName)
    {
        return objectName == "InletMarker" ||
            objectName == "ThroatMarker" ||
            objectName == "OutletMarker";
    }

    private void UpdateMarker(StationMarker marker, float physicalX, float radius, NozzleGeometryData geometry)
    {
        if (marker.root == null || marker.ring == null)
            return;

        float meshX = NozzleMeshUtility.PhysicalToMeshX(physicalX, geometry);
        marker.root.localPosition = new Vector3(meshX, 0f, 0f);
        float ringRadius = radius * 1.018f;

        for (int i = 0; i <= RingSegments; i++)
        {
            float angle = i / (float)RingSegments * Mathf.PI * 2f;
            marker.ring.SetPosition(i, new Vector3(0f, Mathf.Cos(angle) * ringRadius, Mathf.Sin(angle) * ringRadius));
        }

        if (marker.label != null)
            marker.label.localPosition = new Vector3(0f, ringRadius + 0.32f, 0f);
    }

    private struct StationMarker
    {
        public Transform root;
        public LineRenderer ring;
        public Transform label;
    }

    private void OnDestroy()
    {
        ClearMarkers();
        if (ringMaterial != null)
        {
            Destroy(ringMaterial);
            ringMaterial = null;
        }
        if (labelMaterial != null)
        {
            Destroy(labelMaterial);
            labelMaterial = null;
        }
    }
}

public class StationLabelBillboard : MonoBehaviour
{
    private Camera targetCamera;

    public void SetCamera(Camera camera)
    {
        targetCamera = camera;
    }

    private void LateUpdate()
    {
        if (targetCamera == null)
            return;

        transform.rotation = targetCamera.transform.rotation;
    }
}
