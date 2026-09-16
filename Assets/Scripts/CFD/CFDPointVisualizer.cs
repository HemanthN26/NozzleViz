using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(1000)]
public class CFDPointVisualizer : MonoBehaviour
{
    private class XStation
    {
        public float x;
        public readonly List<CFDPoint> points = new List<CFDPoint>();
    }

    [Header("Data Source")]
    public CFDDataLoader dataLoader;
    public CFDGeometryMatcher geometryMatcher;

    [Header("Point Rendering")]
    public GameObject pointPrefab;
    public Transform visualizationParent;
    public float positionScale = 50f;
    public float pointSize = 4f;
    public int pointStep = 10;
    public float livePointSize = 0.07f;
    public float csvPointSize = 0.12f;

    [Header("Live Sampling")]
    public int xStationStep = 2;
    public int yPointStep = 2;

    [Header("Live Viewport Fit")]
    public bool fitLiveDataToViewport = true;
    public float targetWidth = 90f;
    public float targetHeight = 36f;
    public Vector2 centerOffset = Vector2.zero;
    [Range(0f, 0.45f)] public float viewportPadding = 0.05f;

    [Header("Mach Color")]
    public bool useSmoothGradient = true;
    public bool autoMachRange = true;
    public float manualMachMin = 0f;
    public float manualMachMax = 3f;
    public Gradient machGradient = CreateDefaultMachGradient();

    private const float StationTolerance = 0.0001f;

    private readonly List<GameObject> renderedPoints = new List<GameObject>();
    private bool legacyPointCloudDisabled;
    private bool legacyPointRootLogged;

    private void Awake()
    {
        DisableLegacyPointCloudIfLiveWorkflow();
    }

    private void OnEnable()
    {
        DisableLegacyPointCloudIfLiveWorkflow();
    }

    private void Start()
    {
        if (DisableLegacyPointCloudIfLiveWorkflow())
            return;

        StartCoroutine(RenderPointCloudAfterDataLoad());
    }

    private IEnumerator RenderPointCloudAfterDataLoad()
    {
        yield return null;

        if (dataLoader != null && dataLoader.IsUsingLiveSolverData)
            yield break;

        if (dataLoader != null && !dataLoader.IsCsvStartupLoadEnabled)
        {
            DisableLegacyPointCloudIfLiveWorkflow();
            Debug.Log("CFDPointVisualizer: Startup CSV point cloud skipped for live solver workflow.");
            yield break;
        }

        Debug.Log("CFD point cloud rendering started after CFD data load.");
        RenderPointCloud();
    }

    public void RenderPointCloud()
    {
        if (dataLoader == null)
        {
            Debug.LogError("CFDPointVisualizer: Missing CFDDataLoader reference.");
            return;
        }

        if (pointPrefab == null)
        {
            Debug.LogError("CFDPointVisualizer: Missing pointPrefab reference.");
            return;
        }

        if (pointPrefab.GetComponent<SpriteRenderer>() == null)
        {
            Debug.LogError("CFDPointVisualizer: pointPrefab is missing a SpriteRenderer component.");
            return;
        }

        if (dataLoader.cfdPoints == null || dataLoader.cfdPoints.Count == 0)
        {
            Debug.LogWarning("CFDPointVisualizer: No CFD points available to render.");
            return;
        }

        if (!dataLoader.IsUsingLiveSolverData && geometryMatcher != null && !geometryMatcher.IsGeometryMatched())
        {
            Debug.Log("CFD visualization skipped: geometry does not match dataset.");
            return;
        }

        if (dataLoader.IsUsingLiveSolverData)
        {
            RenderLivePointCloud();
            return;
        }

        RenderCsvPointCloud();
    }

    private void RenderCsvPointCloud()
    {
        int renderStep = Mathf.Max(1, pointStep);
        float size = csvPointSize > 0f ? csvPointSize : pointSize;

        // CSV fallback stores one nozzle half, so preserve the legacy mirrored rendering.
        for (int i = 0; i < dataLoader.cfdPoints.Count; i += renderStep)
        {
            CreateCsvPointMarker(dataLoader.cfdPoints[i], size);
            CreateCsvPointMarker(dataLoader.cfdPoints[i], size, true);
        }

        Debug.Log("Mirrored CFD visualization enabled.");
        Debug.Log("Rendered CFD point cloud successfully.");
    }

    private void RenderLivePointCloud()
    {
        float minX;
        float maxX;
        float minY;
        float maxY;
        float minMach;
        float maxMach;

        if (!TryGetLiveRanges(out minX, out maxX, out minY, out maxY, out minMach, out maxMach))
        {
            Debug.LogWarning("CFDPointVisualizer: Could not calculate live CFD bounds.");
            return;
        }

        float displayScale = CalculateLiveDisplayScale(minX, maxX, minY, maxY);
        float sourceCenterX = (minX + maxX) * 0.5f;
        float sourceCenterY = (minY + maxY) * 0.5f;

        if (!autoMachRange)
        {
            minMach = manualMachMin;
            maxMach = manualMachMax;
        }

        if (Mathf.Approximately(minMach, maxMach))
            maxMach = minMach + 0.0001f;

        List<XStation> stations = BuildXStations();
        int sampledCount = 0;
        int stationStep = Mathf.Max(1, xStationStep);
        int pointStepInStation = Mathf.Max(1, yPointStep);
        float size = livePointSize > 0f ? livePointSize : pointSize;

        Debug.Log("Live bounds: x=[" + minX.ToString("0.###") + ", " + maxX.ToString("0.###") +
            "], y=[" + minY.ToString("0.###") + ", " + maxY.ToString("0.###") + "].");
        Debug.Log("Live display scale: " + displayScale.ToString("0.###") + ".");
        Debug.Log("Mach color range: " + minMach.ToString("0.###") + " to " + maxMach.ToString("0.###") + ".");

        for (int stationIndex = 0; stationIndex < stations.Count; stationIndex += stationStep)
        {
            List<CFDPoint> stationPoints = stations[stationIndex].points;

            for (int pointIndex = 0; pointIndex < stationPoints.Count; pointIndex += pointStepInStation)
            {
                CFDPoint point = stationPoints[pointIndex];
                Vector3 position = GetLiveDisplayPosition(point, sourceCenterX, sourceCenterY, displayScale);
                Color color = GetMachColor(point.mach, minMach, maxMach);

                CreatePointMarker(position, size, color);
                sampledCount++;
            }
        }

        Debug.Log("Rendering " + sampledCount + " sampled live points from " +
            dataLoader.cfdPoints.Count + " solver points.");
        Debug.Log("Live CFD visualization fit completed.");
        Debug.Log("Rendered CFD point cloud successfully.");
    }

    public void RefreshVisualization()
    {
        ClearRenderedPoints();
        RenderPointCloud();
    }

    public void ClearVisualization()
    {
        ClearRenderedPoints();
    }

    public void DisableLegacyRenderersForLiveWorkflow()
    {
        DisableLegacyPointCloud();
    }

    private void CreateCsvPointMarker(CFDPoint point, float size, bool mirrorVertically = false)
    {
        if (point == null)
            return;

        float yPosition = mirrorVertically ? -point.y : point.y;
        Vector3 position = new Vector3(
            point.x * positionScale,
            yPosition * positionScale,
            0f);

        CreatePointMarker(position, size, GetLegacyMachColor(point.mach));
    }

    private void CreatePointMarker(Vector3 position, float size, Color color)
    {
        Transform parent = visualizationParent != null ? visualizationParent : transform;
        if (!parent.gameObject.activeSelf)
            parent.gameObject.SetActive(true);

        GameObject pointObject = Instantiate(pointPrefab, parent);
        pointObject.transform.localPosition = position;
        pointObject.transform.localScale = Vector3.one * size;
        renderedPoints.Add(pointObject);

        SpriteRenderer spriteRenderer = pointObject.GetComponent<SpriteRenderer>();
        spriteRenderer.color = color;
    }

    private Color GetMachColor(float mach, float minMach, float maxMach)
    {
        if (!useSmoothGradient)
            return GetLegacyMachColor(mach);

        Gradient gradient = GetUsableMachGradient();
        float normalized = Mathf.InverseLerp(minMach, maxMach, mach);
        return gradient.Evaluate(normalized);
    }

    private Color GetLegacyMachColor(float mach)
    {
        if (mach <= 0.5f)
            return Color.blue;

        if (mach <= 1.0f)
            return Color.cyan;

        if (mach <= 3.0f)
            return Color.yellow;

        return Color.red;
    }

    private bool TryGetLiveRanges(
        out float minX,
        out float maxX,
        out float minY,
        out float maxY,
        out float minMach,
        out float maxMach)
    {
        minX = maxX = minY = maxY = minMach = maxMach = 0f;

        if (dataLoader.cfdPoints == null || dataLoader.cfdPoints.Count == 0)
            return false;

        CFDPoint firstPoint = dataLoader.cfdPoints[0];
        minX = maxX = firstPoint.x;
        minY = maxY = firstPoint.y;
        minMach = maxMach = firstPoint.mach;

        for (int i = 1; i < dataLoader.cfdPoints.Count; i++)
        {
            CFDPoint point = dataLoader.cfdPoints[i];
            minX = Mathf.Min(minX, point.x);
            maxX = Mathf.Max(maxX, point.x);
            minY = Mathf.Min(minY, point.y);
            maxY = Mathf.Max(maxY, point.y);
            minMach = Mathf.Min(minMach, point.mach);
            maxMach = Mathf.Max(maxMach, point.mach);
        }

        return true;
    }

    private float CalculateLiveDisplayScale(float minX, float maxX, float minY, float maxY)
    {
        if (!fitLiveDataToViewport)
            return positionScale;

        float sourceWidth = Mathf.Max(0.0001f, maxX - minX);
        float sourceHeight = Mathf.Max(0.0001f, maxY - minY);
        float paddingMultiplier = Mathf.Clamp01(1f - viewportPadding * 2f);
        float usableWidth = Mathf.Max(0.0001f, targetWidth * paddingMultiplier);
        float usableHeight = Mathf.Max(0.0001f, targetHeight * paddingMultiplier);

        return Mathf.Min(usableWidth / sourceWidth, usableHeight / sourceHeight);
    }

    private Vector3 GetLiveDisplayPosition(CFDPoint point, float sourceCenterX, float sourceCenterY, float displayScale)
    {
        return new Vector3(
            (point.x - sourceCenterX) * displayScale + centerOffset.x,
            (point.y - sourceCenterY) * displayScale + centerOffset.y,
            0f);
    }

    private List<XStation> BuildXStations()
    {
        List<CFDPoint> sortedPoints = new List<CFDPoint>(dataLoader.cfdPoints);
        sortedPoints.Sort(CompareByXThenY);

        List<XStation> stations = new List<XStation>();

        for (int i = 0; i < sortedPoints.Count; i++)
        {
            CFDPoint point = sortedPoints[i];

            if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
            {
                XStation station = new XStation { x = point.x };
                station.points.Add(point);
                stations.Add(station);
                continue;
            }

            stations[stations.Count - 1].points.Add(point);
        }

        return stations;
    }

    private int CompareByXThenY(CFDPoint a, CFDPoint b)
    {
        int xComparison = a.x.CompareTo(b.x);
        return xComparison != 0 ? xComparison : a.y.CompareTo(b.y);
    }

    private Gradient GetUsableMachGradient()
    {
        if (machGradient == null || machGradient.colorKeys == null || machGradient.colorKeys.Length < 2)
            machGradient = CreateDefaultMachGradient();

        return machGradient;
    }

    private static Gradient CreateDefaultMachGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.blue, 0f),
                new GradientColorKey(Color.cyan, 0.33f),
                new GradientColorKey(Color.yellow, 0.66f),
                new GradientColorKey(Color.red, 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });

        return gradient;
    }

    private void ClearRenderedPoints()
    {
        int clearedCount = renderedPoints.Count;

        for (int i = renderedPoints.Count - 1; i >= 0; i--)
        {
            if (renderedPoints[i] != null)
            {
                renderedPoints[i].SetActive(false);
                Destroy(renderedPoints[i]);
            }
        }

        renderedPoints.Clear();
        Debug.Log("Cleared " + clearedCount + " previously rendered CFD markers.");
    }

    private void DisableRenderersInRoot(Transform root)
    {
        if (root == null)
            return;

        SpriteRenderer[] spriteRenderers = root.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < spriteRenderers.Length; i++)
            spriteRenderers[i].enabled = false;

        MeshRenderer[] meshRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < meshRenderers.Length; i++)
            meshRenderers[i].enabled = false;

        ParticleSystem[] particleSystems = root.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < particleSystems.Length; i++)
        {
            ParticleSystem.MainModule main = particleSystems[i].main;
            main.playOnAwake = false;
            particleSystems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        ParticleSystemRenderer[] particleRenderers = root.GetComponentsInChildren<ParticleSystemRenderer>(true);
        for (int i = 0; i < particleRenderers.Length; i++)
            particleRenderers[i].enabled = false;
    }

    private bool DisableLegacyPointCloudIfLiveWorkflow()
    {
        if (dataLoader == null || dataLoader.IsCsvStartupLoadEnabled || dataLoader.IsUsingLiveSolverData)
            return false;

        DisableLegacyPointCloud();
        return true;
    }

    private void DisableLegacyPointCloud()
    {
        if (legacyPointCloudDisabled)
            return;

        StopAllCoroutines();
        ClearRenderedPoints();

        Transform root = FindLegacyPointCloudRoot();
        LogLegacyPointRoot(root);

        DisableRenderersInRoot(root);
        DisableRuntimeGeneratedPointChildren(root);

        if (root != null)
            root.gameObject.SetActive(false);

        legacyPointCloudDisabled = true;
        Debug.Log("[CFDPointVisualizer] Legacy point cloud disabled for live workflow.");
    }

    private Transform FindLegacyPointCloudRoot()
    {
        if (visualizationParent != null)
            return visualizationParent;

        GameObject namedRoot = GameObject.Find("CFDPointCloud");
        if (namedRoot != null)
            return namedRoot.transform;

        return transform;
    }

    private void LogLegacyPointRoot(Transform root)
    {
        if (legacyPointRootLogged)
            return;

        legacyPointRootLogged = true;

        if (root == null)
        {
            Debug.Log("[CFDPointVisualizer] Legacy point root: <missing>, active=false, renderers=0");
            return;
        }

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        int enabledRendererCount = 0;
        List<string> rendererSummaries = new List<string>();

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled)
                continue;

            enabledRendererCount++;
            Material material = renderer.sharedMaterial;
            Shader shader = material == null ? null : material.shader;
            string summary = renderer.GetType().Name +
                " material=" + (material == null ? "null" : material.name) +
                " shader=" + (shader == null ? "null" : shader.name) +
                " supported=" + (shader != null && shader.isSupported);

            if (!rendererSummaries.Contains(summary))
                rendererSummaries.Add(summary);
        }

        Debug.Log("[CFDPointVisualizer] Legacy point root: " + GetHierarchyPath(root) +
            ", active=" + root.gameObject.activeSelf + "/" + root.gameObject.activeInHierarchy +
            ", renderers=" + enabledRendererCount +
            ", rendererTypes=" + (rendererSummaries.Count == 0 ? "none" : string.Join("; ", rendererSummaries.ToArray())));
    }

    private void DisableRuntimeGeneratedPointChildren(Transform root)
    {
        if (root == null)
            return;

        for (int i = renderedPoints.Count - 1; i >= 0; i--)
        {
            if (renderedPoints[i] == null)
                continue;

            renderedPoints[i].SetActive(false);
            Destroy(renderedPoints[i]);
        }

        renderedPoints.Clear();
    }

    private string GetHierarchyPath(Transform target)
    {
        if (target == null)
            return "<missing>";

        string path = target.name;
        Transform current = target.parent;
        while (current != null)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }
}
