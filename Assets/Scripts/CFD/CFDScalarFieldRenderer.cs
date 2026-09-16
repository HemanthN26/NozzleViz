using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CFDScalarFieldRenderer : MonoBehaviour
{
    public enum ScalarField
    {
        Mach,
        Pressure,
        Temperature,
        Velocity,
        Density
    }

    private class XStation
    {
        public float x;
        public float minY;
        public float maxY;
        public float[] normalizedY;
        public float[] scalarValues;
        public readonly List<CFDPoint> points = new List<CFDPoint>();
    }

    private class PlumeStation
    {
        public float x;
        public float physicalX;
        public float maxRadius;
        public float[] radii;
        public float[] scalarValues;
        public readonly List<SolverPoint> points = new List<SolverPoint>();
    }

    [Header("Data Source")]
    [SerializeField] private CFDDataLoader dataLoader;
    [SerializeField] private CFDPointVisualizer pointCloudDebug;
    [SerializeField] private Transform visualizationParent;

    [Header("Rendering")]
    [SerializeField] private bool showPointCloudDebug;
    [SerializeField] private int textureWidth = 1024;
    [SerializeField] private int textureHeight = 384;
    [SerializeField, Range(0f, 0.4f)] private float padding = 0.06f;
    [SerializeField] private Vector2 centerOffset = Vector2.zero;
    [SerializeField] private bool preserveAspectRatio = true;
    [SerializeField] private float displayWidth = 90f;
    [SerializeField] private float displayHeight = 36f;
    [SerializeField] private BoxCollider2D viewportBounds;
    [SerializeField] private SpriteRenderer viewportSprite;
    [SerializeField] private RectTransform viewportRect;
    [SerializeField] private Transform viewportCenter;
    [SerializeField] private int texturePixelsPerUnit = 100;
    [SerializeField] private Color outsideColor = new Color(0f, 0f, 0f, 0f);
    [SerializeField] private Color wallColor = new Color(0.9f, 1f, 1f, 1f);
    [SerializeField] private Color centerlineColor = new Color(1f, 1f, 1f, 0.32f);
    [SerializeField] private Color throatMarkerColor = new Color(1f, 1f, 1f, 0.7f);
    [SerializeField] private bool disableViewportMaskForDebug;
    [SerializeField] private bool showDiagnosticTexture;
    [SerializeField] private bool solverFidelityRendering = true;

    [Header("Mach Color")]
    [SerializeField] private ScalarField scalarField = ScalarField.Mach;
    [SerializeField] private bool autoMachRange = true;
    [SerializeField] private float manualMachMin;
    [SerializeField] private float manualMachMax = 3f;
    [SerializeField] private Gradient machGradient = CreateDefaultMachGradient();

    [Header("Legend")]
    [SerializeField] private TMP_Text legendTitleText;
    [SerializeField] private TMP_Text legendMinText;
    [SerializeField] private TMP_Text legendMaxText;

    [Header("Summary Labels")]
    [SerializeField] private TMP_Text minMachText;
    [SerializeField] private TMP_Text maxMachText;
    [SerializeField] private TMP_Text profileText;
    [SerializeField] private TMP_Text outletDiameterText;
    [SerializeField] private TMP_Text diffuserLengthText;
    [SerializeField] private TMP_Text inletPressureText;
    [SerializeField] private TMP_Text inletTemperatureText;

    private const float StationTolerance = 0.0001f;
    private const int WallSortingOrder = 2;
    private const int FieldSortingOrder = 1;
    private const int MaxExactCEEQuadsPerUiChunk = 15000;
    public const float OverviewPlumeAxialDisplayScale = 0.36f;
    public const float OverviewPlumeRadialDisplayScale = 0.55f;
    public const float SolverFidelityPlumeAxialDisplayScale = 1f;
    public const float SolverFidelityPlumeRadialDisplayScale = 1f;
    private const float PlumeExitPixelOverlap = 1.5f;

    private readonly List<XStation> stations = new List<XStation>();
    private readonly List<PlumeStation> plumeStations = new List<PlumeStation>();
    private GameObject fieldObject;
    private SpriteRenderer fieldRenderer;
    private GameObject solverMeshObject;
    private MeshFilter solverMeshFilter;
    private MeshRenderer solverMeshRenderer;
    private Mesh solverFieldMesh;
    private Material solverFieldMaterial;
    private GameObject solverMeshUiObject;
    private CFDSolverMeshGraphic solverMeshGraphic;
    private readonly List<CFDSolverMeshGraphic> solverMeshChunkGraphics = new List<CFDSolverMeshGraphic>();
    private Texture2D scalarTexture;
    private Sprite scalarSprite;
    private LineRenderer upperWallLine;
    private LineRenderer lowerWallLine;
    private LineRenderer centerline;
    private LineRenderer throatMarker;
    private GameObject legendObject;
    private SpriteRenderer legendRenderer;
    private Texture2D legendTexture;
    private Sprite legendSprite;
    private TextMeshPro runtimeLegendTitle;
    private TextMeshPro runtimeLegendMin;
    private TextMeshPro runtimeLegendMax;
    private TextMeshPro runtimeSummaryText;
    private RawImage fieldRawImage;
    private GameObject fieldUiObject;
    private float sourceMinX;
    private float sourceMaxX;
    private float sourceMinY;
    private float sourceMaxY;
    private float sourceDisplayScale = 1f;
    private float fittedWidth;
    private float fittedHeight;
    private Vector3 fittedLocalCenter;
    private Bounds lastCameraBounds;
    private SolverResponse latestResponse;
    private bool useAxisymmetricRadialMirror;
    private float solverUiXScale = 1f;
    private float solverUiYScale = 1f;
    private bool hasPlumeField;
    private float plumeMinX;
    private float plumeMaxX;
    private float plumePhysicalMinX;
    private float plumePhysicalMaxX;
    private float plumeMaxRadius;
    private int plumePointCount;
    private bool usingExactCEEScalarMesh;

    public ScalarField CurrentScalarField => scalarField;
    public bool SolverFidelityRendering => solverFidelityRendering;
    public float CurrentPlumeAxialDisplayScale => GetPlumeAxialDisplayScale();
    public float CurrentPlumeRadialDisplayScale => GetPlumeRadialDisplayScale();

    public bool ShowPointCloudDebug => showPointCloudDebug;

    public bool TryGetCurrentSourceBounds(out float minX, out float maxX, out float minY, out float maxY)
    {
        minX = sourceMinX;
        maxX = sourceMaxX;
        minY = sourceMinY;
        maxY = sourceMaxY;
        return sourceMaxX > sourceMinX && sourceMaxY > sourceMinY;
    }

    public bool TrySourceToViewportLocal(float sourceX, float sourceY, out Vector2 localPoint)
    {
        localPoint = Vector2.zero;
        if (!TryGetCurrentSourceBounds(out float minX, out float maxX, out float minY, out float maxY))
            return false;

        float centerX = (minX + maxX) * 0.5f;
        float centerY = (minY + maxY) * 0.5f;
        float xScale = solverFidelityRendering ? solverUiXScale : sourceDisplayScale;
        float yScale = solverFidelityRendering ? solverUiYScale : sourceDisplayScale;
        localPoint = new Vector2(
            (sourceX - centerX) * xScale + centerOffset.x,
            (sourceY - centerY) * yScale + centerOffset.y);
        return true;
    }

    public void SetViewportRect(RectTransform rectTransform)
    {
        viewportRect = rectTransform;
        EnsureUiTarget();
        ApplyViewportMaskDebugState();
        LogViewportChildren();
    }

    public void SetScalarField(ScalarField field)
    {
        if (scalarField == field)
            return;

        scalarField = field;
    }

    public void RefreshScalarField(SolverResponse response)
    {
        Debug.Log("[Renderer] Refresh called");
        latestResponse = response;
        usingExactCEEScalarMesh = IsExactCEEScalarMeshAvailable(response);
        Debug.Log("[Renderer] Active scalar: " + GetScalarDisplayName(scalarField));
        Debug.Log("[Renderer] Solver points: " + (response == null || response.points == null ? 0 : response.points.Length));
        Debug.Log("[Renderer] Solver plume points: " + (response == null || response.plumePoints == null ? 0 : response.plumePoints.Length));

        if (!IsScalarSupported())
        {
            Debug.LogError("[Renderer] Refresh skipped: unsupported scalar");
            return;
        }

        Vector2 viewportSize = GetViewportRectSize();
        Debug.Log("[Renderer] Viewport size: " + viewportSize.x.ToString("0.0") + " x " + viewportSize.y.ToString("0.0"));
        if (viewportRect != null && (viewportSize.x < 50f || viewportSize.y < 50f))
        {
            Debug.LogError("[Renderer] Refresh skipped: invalid viewport");
            return;
        }

        SetPointCloudDebugVisible(showPointCloudDebug);

        if (showPointCloudDebug)
        {
            Debug.Log("[Renderer] Refresh skipped: point cloud debug enabled");
            return;
        }

        if (usingExactCEEScalarMesh)
        {
            GenerateExactCEEScalarMeshField();
            UpdateWallOutlines();
            UpdateLegendAndSummary(response);
            Debug.Log("[Renderer] Refresh completed");
            Debug.Log("Main Overview scalar field refreshed from exact CEE finite-volume mesh.");
            return;
        }

        if (dataLoader == null)
        {
            Debug.LogError("CFDScalarFieldRenderer: Missing CFDDataLoader reference.");
            Debug.Log("[Renderer] Refresh skipped: missing data loader");
            return;
        }

        Debug.Log("[Renderer] DataLoader points: " + (dataLoader.cfdPoints == null ? 0 : dataLoader.cfdPoints.Count));
        if (dataLoader.cfdPoints == null || dataLoader.cfdPoints.Count == 0)
        {
            Debug.LogWarning("CFDScalarFieldRenderer: No CFD points available for scalar rendering.");
            Debug.Log("[Renderer] Refresh skipped: no solver data");
            return;
        }

        BuildStructuredGrid(response);
        if (stations.Count == 0)
        {
            Debug.LogWarning("CFDScalarFieldRenderer: Could not infer structured CFD grid.");
            Debug.Log("[Renderer] Refresh skipped: insufficient grid data");
            return;
        }

        if (solverFidelityRendering)
            GenerateSolverMeshField();
        else
            GenerateScalarTexture();
        UpdateWallOutlines();
        UpdateLegendAndSummary(response);

        Debug.Log("[Renderer] Refresh completed");
        Debug.Log("Main Overview scalar field refreshed.");
    }

    public void ClearScalarField()
    {
        if (fieldObject != null)
            fieldObject.SetActive(false);

        SetSolverMeshVisible(false);

        SetLineActive(upperWallLine, false);
        SetLineActive(lowerWallLine, false);
        SetLineActive(centerline, false);
        SetLineActive(throatMarker, false);

        if (legendObject != null)
            legendObject.SetActive(false);

        SetTextObjectActive(runtimeLegendTitle, false);
        SetTextObjectActive(runtimeLegendMin, false);
        SetTextObjectActive(runtimeLegendMax, false);

        if (runtimeSummaryText != null)
            runtimeSummaryText.gameObject.SetActive(false);
    }

    private void SetPointCloudDebugVisible(bool isVisible)
    {
        if (pointCloudDebug == null)
            return;

        if (isVisible)
        {
            pointCloudDebug.RefreshVisualization();
            ClearScalarField();
            return;
        }

        pointCloudDebug.ClearVisualization();
    }

    private void BuildStructuredGrid(SolverResponse response)
    {
        stations.Clear();
        useAxisymmetricRadialMirror = IsAxisymmetricV2Response(response);

        List<CFDPoint> sortedPoints = new List<CFDPoint>(dataLoader.cfdPoints);
        sortedPoints.Sort(CompareByXThenY);

        for (int i = 0; i < sortedPoints.Count; i++)
        {
            CFDPoint point = sortedPoints[i];

            if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
            {
                XStation station = new XStation
                {
                    x = point.x,
                    minY = point.y,
                    maxY = point.y
                };
                station.points.Add(point);
                stations.Add(station);
                continue;
            }

            XStation currentStation = stations[stations.Count - 1];
            currentStation.points.Add(point);
            currentStation.minY = Mathf.Min(currentStation.minY, point.y);
            currentStation.maxY = Mathf.Max(currentStation.maxY, point.y);
        }

        int inferredNx = stations.Count;
        int inferredNy = 0;
        for (int i = 0; i < stations.Count; i++)
        {
            CacheStationSamples(stations[i]);
            inferredNy = Mathf.Max(inferredNy, stations[i].points.Count);
        }

        int metadataNx = response != null && response.metadata != null ? response.metadata.nx : 0;
        int metadataNy = response != null && response.metadata != null ? response.metadata.ny : 0;

        if (metadataNx > 0 && metadataNy > 0)
            Debug.Log("Structured grid inferred: nx=" + metadataNx + ", ny=" + metadataNy + ".");
        else
            Debug.Log("Structured grid inferred: nx=" + inferredNx + ", ny=" + inferredNy + ".");

        Debug.Log("[Renderer] Grid: " + inferredNx + " x " + inferredNy + ", points " + sortedPoints.Count);
        Debug.Log("Scalar renderer using full solver " + GetScalarDisplayName(scalarField) +
            (solverFidelityRendering ? " field with direct solver-mesh vertices." : " field with bilinear grid interpolation."));
        if (useAxisymmetricRadialMirror)
            Debug.Log("[Renderer] Axisymmetric radial data mirrored about centerline for 2D Overview.");

        BuildPlumeGrid(response);
    }

    private void BuildPlumeGrid(SolverResponse response)
    {
        plumeStations.Clear();
        hasPlumeField = false;
        plumeMinX = 0f;
        plumeMaxX = 0f;
        plumePhysicalMinX = 0f;
        plumePhysicalMaxX = 0f;
        plumeMaxRadius = 0f;
        plumePointCount = 0;

        if (response == null || response.plumePoints == null || response.plumePoints.Length == 0 || stations.Count == 0)
            return;

        List<SolverPoint> sortedPoints = new List<SolverPoint>(response.plumePoints.Length);
        for (int i = 0; i < response.plumePoints.Length; i++)
        {
            SolverPoint point = response.plumePoints[i];
            if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                continue;

            float scalar = GetScalarValue(point, scalarField);
            if (!IsFinite(scalar))
                continue;

            sortedPoints.Add(point);
        }

        if (sortedPoints.Count == 0)
            return;

        sortedPoints.Sort(CompareByXThenRadius);
        plumePhysicalMinX = sortedPoints[0].x;
        plumePhysicalMaxX = sortedPoints[sortedPoints.Count - 1].x;

        float nozzleExitX = stations[stations.Count - 1].x;
        for (int i = 0; i < sortedPoints.Count; i++)
        {
            SolverPoint point = sortedPoints[i];
            float displayX = solverFidelityRendering
                ? point.x
                : nozzleExitX + (point.x - plumePhysicalMinX) * GetPlumeAxialDisplayScale();
            float displayRadius = Mathf.Abs(point.y) * GetPlumeRadialDisplayScale();

            if (plumeStations.Count == 0 || Mathf.Abs(displayX - plumeStations[plumeStations.Count - 1].x) > StationTolerance)
            {
                PlumeStation station = new PlumeStation
                {
                    x = displayX,
                    physicalX = point.x,
                    maxRadius = displayRadius
                };
                station.points.Add(point);
                plumeStations.Add(station);
                continue;
            }

            PlumeStation currentStation = plumeStations[plumeStations.Count - 1];
            currentStation.points.Add(point);
            currentStation.maxRadius = Mathf.Max(currentStation.maxRadius, displayRadius);
        }

        int inferredNy = 0;
        for (int i = 0; i < plumeStations.Count; i++)
        {
            CachePlumeStationSamples(plumeStations[i]);
            inferredNy = Mathf.Max(inferredNy, plumeStations[i].points.Count);
            plumeMaxRadius = Mathf.Max(plumeMaxRadius, plumeStations[i].maxRadius);
        }

        plumeMinX = plumeStations[0].x;
        plumeMaxX = plumeStations[plumeStations.Count - 1].x;
        plumePointCount = sortedPoints.Count;
        hasPlumeField = plumeStations.Count > 0;

        Debug.Log("[Renderer] Overview plume grid inferred: nx=" + plumeStations.Count +
            ", ny=" + inferredNy + ", points=" + plumePointCount +
            ", physicalX=[" + plumePhysicalMinX.ToString("0.###") + "," + plumePhysicalMaxX.ToString("0.###") +
            "], displayX=[" + plumeMinX.ToString("0.###") + "," + plumeMaxX.ToString("0.###") +
            "], visualScale axial=" + GetPlumeAxialDisplayScale().ToString("0.###") +
            ", radial=" + GetPlumeRadialDisplayScale().ToString("0.###") +
            ", fidelity=" + solverFidelityRendering);
    }

    private void GenerateScalarTexture()
    {
        EnsureFieldObjects();
        EnsureUiTarget();
        SetSolverMeshVisible(false);
        if (fieldRenderer != null)
            fieldRenderer.enabled = true;
        CalculateSourceBounds();
        LogPhysicalDiagnostics();
        Debug.Log("[Renderer] Data bounds: x=[" + sourceMinX.ToString("0.###") + "," + sourceMaxX.ToString("0.###") +
            "], y=[" + sourceMinY.ToString("0.###") + "," + sourceMaxY.ToString("0.###") + "]");

        int width = Mathf.Max(16, textureWidth);
        int height = Mathf.Max(16, textureHeight);
        Debug.Log("[Renderer] Texture size: " + width + " x " + height);

        if (scalarTexture == null || scalarTexture.width != width || scalarTexture.height != height)
        {
            scalarTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            scalarTexture.wrapMode = TextureWrapMode.Clamp;
            scalarTexture.filterMode = FilterMode.Bilinear;
        }

        Color[] pixels = new Color[width * height];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = outsideColor;

        float minScalar;
        float maxScalar;
        int finiteCount;
        if (!TryGetDisplayScalarRange(out minScalar, out maxScalar, out finiteCount))
        {
            Debug.LogError("[Renderer] Refresh skipped: unsupported scalar");
            return;
        }

        Debug.Log("[Renderer] Finite scalar values: " + finiteCount);
        Debug.Log("[Renderer] Display scalar range: " + minScalar.ToString("0.###") + " to " + maxScalar.ToString("0.###"));

        if (!autoMachRange)
        {
            minScalar = manualMachMin;
            maxScalar = manualMachMax;
        }

        if (Mathf.Approximately(minScalar, maxScalar))
            maxScalar = minScalar + 0.0001f;

        for (int xPixel = 0; xPixel < width; xPixel++)
        {
            float xT = width == 1 ? 0f : xPixel / (float)(width - 1);
            float sourceX = Mathf.Lerp(sourceMinX, sourceMaxX, xT);
            float sourcePixelWidth = width <= 1 ? 0f : (sourceMaxX - sourceMinX) / (width - 1);
            float plumeRenderStartX = hasPlumeField
                ? stations[stations.Count - 1].x - sourcePixelWidth * PlumeExitPixelOverlap
                : 0f;
            bool isNozzleColumn = IsWithinNozzleRange(sourceX);
            bool isPlumeColumn = hasPlumeField && sourceX >= plumeRenderStartX && sourceX <= plumeMaxX + StationTolerance;
            float lowerY = isNozzleColumn ? GetWallYAtX(sourceX, false) : 0f;
            float upperY = isNozzleColumn ? GetWallYAtX(sourceX, true) : 0f;

            for (int yPixel = 0; yPixel < height; yPixel++)
            {
                float yT = height == 1 ? 0f : yPixel / (float)(height - 1);
                float sourceY = Mathf.Lerp(sourceMinY, sourceMaxY, yT);

                float scalar;
                float plumeRadiusLimit;
                float alpha = 1f;

                if (isNozzleColumn && sourceY >= lowerY && sourceY <= upperY)
                {
                    float eta = useAxisymmetricRadialMirror
                        ? Mathf.Clamp01(Mathf.Abs(sourceY) / Mathf.Max(Mathf.Abs(upperY), 0.0001f))
                        : Mathf.InverseLerp(lowerY, upperY, sourceY);
                    scalar = SampleScalar(sourceX, eta);
                }
                else if (isPlumeColumn && TrySamplePlumeScalar(sourceX, Mathf.Abs(sourceY), out scalar, out plumeRadiusLimit))
                {
                    float radialT = plumeRadiusLimit <= 0.0001f ? 0f : Mathf.Clamp01(Mathf.Abs(sourceY) / plumeRadiusLimit);
                    float edgeFade = radialT <= 0.78f ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.78f, 1f, radialT));
                    alpha = Mathf.Lerp(0.9f, 0.08f, edgeFade);
                }
                else
                {
                    continue;
                }

                float normalizedMach = Mathf.InverseLerp(minScalar, maxScalar, scalar);
                Color color = GetScalarGradient().Evaluate(normalizedMach);
                color.a *= alpha;
                pixels[yPixel * width + xPixel] = color;
            }
        }

        DrawNozzleGuides(pixels, width, height);

        if (showDiagnosticTexture)
            FillDiagnosticTexture(pixels, width, height);

        scalarTexture.SetPixels(pixels);
        Debug.Log("[Renderer] Texture generated");
        scalarTexture.Apply(false);
        Debug.Log("[Renderer] Texture applied");

        if (scalarSprite != null)
            Destroy(scalarSprite);

        scalarSprite = Sprite.Create(
            scalarTexture,
            new Rect(0f, 0f, width, height),
            new Vector2(0.5f, 0.5f),
            texturePixelsPerUnit);

        fieldRenderer.sprite = scalarSprite;
        fieldRenderer.sortingOrder = FieldSortingOrder;
        FitFieldObject();
        fieldObject.SetActive(true);
        ApplyTextureToUiTarget();
        UpdateRuntimeLegend(minScalar, maxScalar);

        Debug.Log("Scalar texture generated: " + width + " x " + height + ".");
        if (hasPlumeField)
            Debug.Log("[Renderer] Overview plume scalar field rendered from " + plumePointCount + " plume points.");
    }

    private void GenerateSolverMeshField()
    {
        EnsureFieldObjects();
        EnsureUiTarget();
        SetSolverMeshVisible(false);
        if (fieldRenderer != null)
            fieldRenderer.enabled = false;
        if (fieldObject != null)
            fieldObject.SetActive(false);
        if (fieldRawImage != null)
            fieldRawImage.enabled = false;
        CalculateSourceBounds();
        LogPhysicalDiagnostics();

        float minScalar;
        float maxScalar;
        int finiteCount;
        if (!TryGetDisplayScalarRange(out minScalar, out maxScalar, out finiteCount))
        {
            Debug.LogError("[Renderer] Solver mesh skipped: unsupported scalar");
            return;
        }

        if (Mathf.Approximately(minScalar, maxScalar))
            maxScalar = minScalar + 0.0001f;

        List<Vector3> vertices = new List<Vector3>();
        List<Color> colors = new List<Color>();
        List<int> triangles = new List<int>();

        BuildNozzleSolverMesh(vertices, colors, triangles, minScalar, maxScalar);
        BuildNozzlePlumeBridgeSolverMesh(vertices, colors, triangles, minScalar, maxScalar);
        BuildPlumeSolverMesh(vertices, colors, triangles, minScalar, maxScalar);

        if (vertices.Count == 0 || triangles.Count == 0)
        {
            Debug.LogWarning("[Renderer] Solver mesh skipped: no structured quads could be built.");
            return;
        }

        if (solverFieldMesh == null)
        {
            solverFieldMesh = new Mesh { name = "OverviewSolverFidelityFieldMesh" };
            solverFieldMesh.MarkDynamic();
        }
        else
        {
            solverFieldMesh.Clear();
        }

        solverFieldMesh.indexFormat = vertices.Count > 65535
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        solverFieldMesh.SetVertices(vertices);
        solverFieldMesh.SetColors(colors);
        solverFieldMesh.SetTriangles(triangles, 0);
        solverFieldMesh.RecalculateBounds();

        solverMeshFilter.sharedMesh = solverFieldMesh;
        FitSolverMeshObject();
        ClearExactCEESolverUiChunks();
        if (solverMeshGraphic != null)
            solverMeshGraphic.SetMeshData(BuildSolverUiVertices(vertices), colors, triangles);
        SetSolverMeshVisible(true);

        if (fieldRenderer != null)
            fieldRenderer.enabled = false;
        if (fieldObject != null)
            fieldObject.SetActive(false);
        if (fieldRawImage != null)
            fieldRawImage.enabled = false;

        Debug.Log("[Renderer] Solver-fidelity mesh generated: vertices=" + vertices.Count +
            ", triangles=" + (triangles.Count / 3) +
            ", scalarRange=[" + minScalar.ToString("0.###") + "," + maxScalar.ToString("0.###") +
            "], plumePhysical=" + hasPlumeField);
    }

    private void GenerateExactCEEScalarMeshField()
    {
        EnsureFieldObjects();
        EnsureUiTarget();
        SetSolverMeshVisible(false);
        if (fieldRenderer != null)
            fieldRenderer.enabled = false;
        if (fieldObject != null)
            fieldObject.SetActive(false);
        if (fieldRawImage != null)
            fieldRawImage.enabled = false;
        CalculateExactCEEMeshSourceBounds();
        LogPhysicalDiagnostics();

        float minScalar;
        float maxScalar;
        int finiteCount;
        if (!TryGetDisplayScalarRange(out minScalar, out maxScalar, out finiteCount))
        {
            Debug.LogError("[Renderer] Exact CEE scalar mesh skipped: unsupported scalar range.");
            return;
        }

        if (Mathf.Approximately(minScalar, maxScalar))
            maxScalar = minScalar + 0.0001f;

        CEEMeshBlock ceeMesh = latestResponse.ceeMesh;
        int visualCellMultiplier = ceeMesh.axisymmetric ? 2 : 1;
        List<Vector3> vertices = new List<Vector3>(ceeMesh.cells.Length * 4 * visualCellMultiplier);
        List<Color> colors = new List<Color>(ceeMesh.cells.Length * 4 * visualCellMultiplier);
        List<int> triangles = new List<int>(ceeMesh.cells.Length * 12 * visualCellMultiplier);

        for (int cellIndex = 0; cellIndex < ceeMesh.cells.Length; cellIndex++)
        {
            CEEMeshCell cell = ceeMesh.cells[cellIndex];
            if (cell == null || cell.cellId != cell.j * ceeMesh.nx + cell.i)
                continue;
            if (cell.i < 0 || cell.i >= ceeMesh.nx || cell.j < 0 || cell.j >= ceeMesh.ny)
                continue;
            float scalar = GetCEEMeshCellScalar(cell, scalarField);
            if (!IsFinite(scalar))
                continue;

            int n00 = GetCEENodeIndex(ceeMesh, cell.j, cell.i);
            int n10 = GetCEENodeIndex(ceeMesh, cell.j, cell.i + 1);
            int n11 = GetCEENodeIndex(ceeMesh, cell.j + 1, cell.i + 1);
            int n01 = GetCEENodeIndex(ceeMesh, cell.j + 1, cell.i);
            AddSolverQuad(
                vertices,
                colors,
                triangles,
                ceeMesh.nodeX[n00],
                ceeMesh.nodeY[n00],
                scalar,
                ceeMesh.nodeX[n10],
                ceeMesh.nodeY[n10],
                scalar,
                ceeMesh.nodeX[n11],
                ceeMesh.nodeY[n11],
                scalar,
                ceeMesh.nodeX[n01],
                ceeMesh.nodeY[n01],
                scalar,
                minScalar,
                maxScalar);

            if (ceeMesh.axisymmetric)
            {
                AddSolverQuad(
                    vertices,
                    colors,
                    triangles,
                    ceeMesh.nodeX[n00],
                    -ceeMesh.nodeY[n00],
                    scalar,
                    ceeMesh.nodeX[n10],
                    -ceeMesh.nodeY[n10],
                    scalar,
                    ceeMesh.nodeX[n11],
                    -ceeMesh.nodeY[n11],
                    scalar,
                    ceeMesh.nodeX[n01],
                    -ceeMesh.nodeY[n01],
                    scalar,
                    minScalar,
                    maxScalar);
            }
        }

        if (vertices.Count == 0 || triangles.Count == 0)
        {
            Debug.LogWarning("[Renderer] Exact CEE scalar mesh skipped: no valid cells could be built.");
            return;
        }

        if (solverFieldMesh == null)
        {
            solverFieldMesh = new Mesh { name = "OverviewExactCEEFVScalarMesh" };
            solverFieldMesh.MarkDynamic();
        }
        else
        {
            solverFieldMesh.Clear();
        }

        solverFieldMesh.indexFormat = vertices.Count > 65535
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        solverFieldMesh.SetVertices(vertices);
        solverFieldMesh.SetColors(colors);
        solverFieldMesh.SetTriangles(triangles, 0);
        solverFieldMesh.RecalculateBounds();

        solverMeshFilter.sharedMesh = solverFieldMesh;
        FitSolverMeshObject();
        if (solverMeshGraphic != null)
            solverMeshGraphic.SetMeshData(null, null, null);
        SetExactCEESolverUiChunks(BuildSolverUiVertices(vertices), colors, triangles);
        SetSolverMeshVisible(true);

        Debug.Log("[Renderer] Exact CEE finite-volume scalar mesh generated: logicalCells=" + ceeMesh.cells.Length +
            ", renderedCells=" + (vertices.Count / 4) +
            ", vertices=" + vertices.Count +
            ", triangles=" + (triangles.Count / 3) +
            ", uiChunks=" + Mathf.CeilToInt((vertices.Count / 4f) / MaxExactCEEQuadsPerUiChunk) +
            ", scalarRange=[" + minScalar.ToString("0.###") + "," + maxScalar.ToString("0.###") + "]");
    }

    private void BuildNozzleSolverMesh(List<Vector3> vertices, List<Color> colors, List<int> triangles, float minScalar, float maxScalar)
    {
        if (stations.Count < 2)
            return;

        for (int stationIndex = 0; stationIndex < stations.Count - 1; stationIndex++)
        {
            XStation leftStation = stations[stationIndex];
            XStation rightStation = stations[stationIndex + 1];
            int radialCount = Mathf.Min(leftStation.points.Count, rightStation.points.Count);
            if (radialCount < 2)
                continue;

            if (!useAxisymmetricRadialMirror)
            {
                for (int radialIndex = 0; radialIndex < radialCount - 1; radialIndex++)
                {
                    CFDPoint leftInner = leftStation.points[radialIndex];
                    CFDPoint rightInner = rightStation.points[radialIndex];
                    CFDPoint rightOuter = rightStation.points[radialIndex + 1];
                    CFDPoint leftOuter = leftStation.points[radialIndex + 1];

                    AddSolverQuad(
                        vertices,
                        colors,
                        triangles,
                        leftInner.x,
                        leftInner.y,
                        GetScalarValue(leftInner, scalarField),
                        rightInner.x,
                        rightInner.y,
                        GetScalarValue(rightInner, scalarField),
                        rightOuter.x,
                        rightOuter.y,
                        GetScalarValue(rightOuter, scalarField),
                        leftOuter.x,
                        leftOuter.y,
                        GetScalarValue(leftOuter, scalarField),
                        minScalar,
                        maxScalar);
                }

                continue;
            }

            BuildMirroredNozzleSampleStrip(vertices, colors, triangles, leftStation, rightStation, radialCount, minScalar, maxScalar);
        }
    }

    private void BuildPlumeSolverMesh(List<Vector3> vertices, List<Color> colors, List<int> triangles, float minScalar, float maxScalar)
    {
        if (!hasPlumeField || plumeStations.Count < 2)
            return;

        for (int stationIndex = 0; stationIndex < plumeStations.Count - 1; stationIndex++)
        {
            PlumeStation leftStation = plumeStations[stationIndex];
            PlumeStation rightStation = plumeStations[stationIndex + 1];
            int radialCount = Mathf.Min(leftStation.points.Count, rightStation.points.Count);
            if (radialCount < 2)
                continue;

            BuildMirroredPlumeSampleStrip(vertices, colors, triangles, leftStation, rightStation, radialCount, minScalar, maxScalar);
        }
    }

    private void BuildNozzlePlumeBridgeSolverMesh(List<Vector3> vertices, List<Color> colors, List<int> triangles, float minScalar, float maxScalar)
    {
        if (!hasPlumeField || stations.Count == 0 || plumeStations.Count == 0 || !useAxisymmetricRadialMirror)
            return;

        XStation nozzleExitStation = stations[stations.Count - 1];
        PlumeStation firstPlumeStation = plumeStations[0];
        int radialCount = Mathf.Min(nozzleExitStation.points.Count, firstPlumeStation.points.Count);
        if (radialCount < 2)
            return;

        for (int signedRow = 0; signedRow < radialCount * 2 - 1; signedRow++)
        {
            int radialIndex0 = GetMirroredRadialIndex(signedRow, radialCount);
            int radialIndex1 = GetMirroredRadialIndex(signedRow + 1, radialCount);
            int sign0 = GetMirroredSign(signedRow, radialCount);
            int sign1 = GetMirroredSign(signedRow + 1, radialCount);

            CFDPoint nozzle0 = nozzleExitStation.points[radialIndex0];
            SolverPoint plume0 = firstPlumeStation.points[radialIndex0];
            SolverPoint plume1 = firstPlumeStation.points[radialIndex1];
            CFDPoint nozzle1 = nozzleExitStation.points[radialIndex1];

            AddSolverQuad(
                vertices,
                colors,
                triangles,
                nozzle0.x,
                sign0 * Mathf.Abs(nozzle0.y),
                GetScalarValue(nozzle0, scalarField),
                plume0.x,
                sign0 * Mathf.Abs(plume0.y) * GetPlumeRadialDisplayScale(),
                GetScalarValue(plume0, scalarField),
                plume1.x,
                sign1 * Mathf.Abs(plume1.y) * GetPlumeRadialDisplayScale(),
                GetScalarValue(plume1, scalarField),
                nozzle1.x,
                sign1 * Mathf.Abs(nozzle1.y),
                GetScalarValue(nozzle1, scalarField),
                minScalar,
                maxScalar);
        }
    }

    private void BuildMirroredNozzleSampleStrip(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        XStation leftStation,
        XStation rightStation,
        int radialCount,
        float minScalar,
        float maxScalar)
    {
        for (int signedRow = 0; signedRow < radialCount * 2 - 1; signedRow++)
        {
            int leftRadialIndex0 = GetMirroredRadialIndex(signedRow, radialCount);
            int leftRadialIndex1 = GetMirroredRadialIndex(signedRow + 1, radialCount);
            int sign0 = GetMirroredSign(signedRow, radialCount);
            int sign1 = GetMirroredSign(signedRow + 1, radialCount);

            CFDPoint left0 = leftStation.points[leftRadialIndex0];
            CFDPoint right0 = rightStation.points[leftRadialIndex0];
            CFDPoint right1 = rightStation.points[leftRadialIndex1];
            CFDPoint left1 = leftStation.points[leftRadialIndex1];

            AddSolverQuad(
                vertices,
                colors,
                triangles,
                left0.x,
                sign0 * Mathf.Abs(left0.y),
                GetScalarValue(left0, scalarField),
                right0.x,
                sign0 * Mathf.Abs(right0.y),
                GetScalarValue(right0, scalarField),
                right1.x,
                sign1 * Mathf.Abs(right1.y),
                GetScalarValue(right1, scalarField),
                left1.x,
                sign1 * Mathf.Abs(left1.y),
                GetScalarValue(left1, scalarField),
                minScalar,
                maxScalar);
        }
    }

    private void BuildMirroredPlumeSampleStrip(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        PlumeStation leftStation,
        PlumeStation rightStation,
        int radialCount,
        float minScalar,
        float maxScalar)
    {
        for (int signedRow = 0; signedRow < radialCount * 2 - 1; signedRow++)
        {
            int leftRadialIndex0 = GetMirroredRadialIndex(signedRow, radialCount);
            int leftRadialIndex1 = GetMirroredRadialIndex(signedRow + 1, radialCount);
            int sign0 = GetMirroredSign(signedRow, radialCount);
            int sign1 = GetMirroredSign(signedRow + 1, radialCount);

            SolverPoint left0 = leftStation.points[leftRadialIndex0];
            SolverPoint right0 = rightStation.points[leftRadialIndex0];
            SolverPoint right1 = rightStation.points[leftRadialIndex1];
            SolverPoint left1 = leftStation.points[leftRadialIndex1];

            AddSolverQuad(
                vertices,
                colors,
                triangles,
                left0.x,
                sign0 * Mathf.Abs(left0.y) * GetPlumeRadialDisplayScale(),
                GetScalarValue(left0, scalarField),
                right0.x,
                sign0 * Mathf.Abs(right0.y) * GetPlumeRadialDisplayScale(),
                GetScalarValue(right0, scalarField),
                right1.x,
                sign1 * Mathf.Abs(right1.y) * GetPlumeRadialDisplayScale(),
                GetScalarValue(right1, scalarField),
                left1.x,
                sign1 * Mathf.Abs(left1.y) * GetPlumeRadialDisplayScale(),
                GetScalarValue(left1, scalarField),
                minScalar,
                maxScalar);
        }
    }

    private int GetMirroredRadialIndex(int signedRow, int radialCount)
    {
        return signedRow < radialCount ? radialCount - 1 - signedRow : signedRow - radialCount;
    }

    private int GetMirroredSign(int signedRow, int radialCount)
    {
        return signedRow < radialCount ? -1 : 1;
    }

    private void AddSolverCell(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        float xMin,
        float yMin,
        float xMax,
        float yMax,
        float scalar,
        float minScalar,
        float maxScalar)
    {
        AddSolverQuad(
            vertices,
            colors,
            triangles,
            xMin,
            yMin,
            scalar,
            xMax,
            yMin,
            scalar,
            xMax,
            yMax,
            scalar,
            xMin,
            yMax,
            scalar,
            minScalar,
            maxScalar);
    }

    private float GetNozzleCellMinX(int stationIndex)
    {
        if (stationIndex <= 0)
            return stations[0].x - (stations[1].x - stations[0].x) * 0.5f;

        return (stations[stationIndex - 1].x + stations[stationIndex].x) * 0.5f;
    }

    private float GetNozzleCellMaxX(int stationIndex)
    {
        int lastIndex = stations.Count - 1;
        if (stationIndex >= lastIndex)
            return stations[lastIndex].x + (stations[lastIndex].x - stations[lastIndex - 1].x) * 0.5f;

        return (stations[stationIndex].x + stations[stationIndex + 1].x) * 0.5f;
    }

    private float GetNozzleCellMinY(XStation station, int radialIndex)
    {
        if (radialIndex <= 0)
        {
            float nextY = station.points.Count > 1 ? station.points[1].y : station.points[0].y;
            return station.points[0].y - (nextY - station.points[0].y) * 0.5f;
        }

        return (station.points[radialIndex - 1].y + station.points[radialIndex].y) * 0.5f;
    }

    private float GetNozzleCellMaxY(XStation station, int radialIndex)
    {
        int lastIndex = station.points.Count - 1;
        if (radialIndex >= lastIndex)
        {
            float previousY = station.points.Count > 1 ? station.points[lastIndex - 1].y : station.points[lastIndex].y;
            return station.points[lastIndex].y + (station.points[lastIndex].y - previousY) * 0.5f;
        }

        return (station.points[radialIndex].y + station.points[radialIndex + 1].y) * 0.5f;
    }

    private float GetNozzleCellInnerRadius(XStation station, int radialIndex)
    {
        if (radialIndex <= 0)
            return 0f;

        return (Mathf.Abs(station.points[radialIndex - 1].y) + Mathf.Abs(station.points[radialIndex].y)) * 0.5f;
    }

    private float GetNozzleCellOuterRadius(XStation station, int radialIndex)
    {
        int lastIndex = station.points.Count - 1;
        float radius = Mathf.Abs(station.points[radialIndex].y);

        if (radialIndex >= lastIndex)
        {
            if (station.points.Count <= 1)
                return radius;

            float previousRadius = Mathf.Abs(station.points[lastIndex - 1].y);
            return radius + (radius - previousRadius) * 0.5f;
        }

        return (radius + Mathf.Abs(station.points[radialIndex + 1].y)) * 0.5f;
    }

    private float GetPlumeCellMinX(int stationIndex)
    {
        if (stationIndex <= 0)
        {
            if (plumeStations.Count == 1)
                return plumeStations[0].x;

            return plumeStations[0].x - (plumeStations[1].x - plumeStations[0].x) * 0.5f;
        }

        return (plumeStations[stationIndex - 1].x + plumeStations[stationIndex].x) * 0.5f;
    }

    private float GetPlumeCellMaxX(int stationIndex)
    {
        int lastIndex = plumeStations.Count - 1;
        if (stationIndex >= lastIndex)
        {
            if (plumeStations.Count == 1)
                return plumeStations[lastIndex].x;

            return plumeStations[lastIndex].x + (plumeStations[lastIndex].x - plumeStations[lastIndex - 1].x) * 0.5f;
        }

        return (plumeStations[stationIndex].x + plumeStations[stationIndex + 1].x) * 0.5f;
    }

    private float GetPlumeCellInnerRadius(PlumeStation station, int radialIndex)
    {
        if (radialIndex <= 0)
            return 0f;

        return (Mathf.Abs(station.points[radialIndex - 1].y) + Mathf.Abs(station.points[radialIndex].y)) *
            0.5f * GetPlumeRadialDisplayScale();
    }

    private float GetPlumeCellOuterRadius(PlumeStation station, int radialIndex)
    {
        int lastIndex = station.points.Count - 1;
        float radius = Mathf.Abs(station.points[radialIndex].y);

        if (radialIndex >= lastIndex)
        {
            if (station.points.Count <= 1)
                return radius * GetPlumeRadialDisplayScale();

            float previousRadius = Mathf.Abs(station.points[lastIndex - 1].y);
            return (radius + (radius - previousRadius) * 0.5f) * GetPlumeRadialDisplayScale();
        }

        return (radius + Mathf.Abs(station.points[radialIndex + 1].y)) * 0.5f * GetPlumeRadialDisplayScale();
    }

    private void AddSolverQuad(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        float x0,
        float y0,
        float scalar0,
        float x1,
        float y1,
        float scalar1,
        float x2,
        float y2,
        float scalar2,
        float x3,
        float y3,
        float scalar3,
        float minScalar,
        float maxScalar)
    {
        int startIndex = vertices.Count;
        vertices.Add(new Vector3(x0, y0, 0f));
        vertices.Add(new Vector3(x1, y1, 0f));
        vertices.Add(new Vector3(x2, y2, 0f));
        vertices.Add(new Vector3(x3, y3, 0f));

        colors.Add(GetSolverMeshColor(scalar0, minScalar, maxScalar));
        colors.Add(GetSolverMeshColor(scalar1, minScalar, maxScalar));
        colors.Add(GetSolverMeshColor(scalar2, minScalar, maxScalar));
        colors.Add(GetSolverMeshColor(scalar3, minScalar, maxScalar));

        triangles.Add(startIndex);
        triangles.Add(startIndex + 1);
        triangles.Add(startIndex + 2);
        triangles.Add(startIndex);
        triangles.Add(startIndex + 2);
        triangles.Add(startIndex + 3);

        triangles.Add(startIndex);
        triangles.Add(startIndex + 2);
        triangles.Add(startIndex + 1);
        triangles.Add(startIndex);
        triangles.Add(startIndex + 3);
        triangles.Add(startIndex + 2);
    }

    private Color GetSolverMeshColor(float scalar, float minScalar, float maxScalar)
    {
        float normalizedScalar = Mathf.InverseLerp(minScalar, maxScalar, scalar);
        Color color = GetScalarGradient().Evaluate(normalizedScalar);
        color.a = 1f;
        return color;
    }

    private void UpdateWallOutlines()
    {
        EnsureFieldObjects();

        if (usingExactCEEScalarMesh && latestResponse != null && latestResponse.ceeMesh != null)
        {
            UpdateExactCEEMeshOutlines(latestResponse.ceeMesh);
            return;
        }

        Vector3[] upperPoints = new Vector3[stations.Count];
        Vector3[] lowerPoints = new Vector3[stations.Count];
        Vector3[] centerPoints = new Vector3[stations.Count];

        for (int i = 0; i < stations.Count; i++)
        {
            upperPoints[i] = SourceToDisplay(stations[i].x, stations[i].maxY, -0.02f);
            lowerPoints[i] = SourceToDisplay(stations[i].x, GetStationLowerWallY(stations[i]), -0.02f);
            centerPoints[i] = SourceToDisplay(stations[i].x, 0f, -0.02f);
        }

        ConfigureLine(upperWallLine, upperPoints, wallColor, 0.18f);
        ConfigureLine(lowerWallLine, lowerPoints, wallColor, 0.18f);
        ConfigureLine(centerline, centerPoints, centerlineColor, 0.06f);

        int throatIndex = FindThroatStationIndex();
        XStation throatStation = stations[throatIndex];
        ConfigureLine(
            throatMarker,
            new[]
            {
                SourceToDisplay(throatStation.x, GetStationLowerWallY(throatStation), -0.03f),
                SourceToDisplay(throatStation.x, throatStation.maxY, -0.03f)
            },
            throatMarkerColor,
            0.08f);

        Debug.Log("Nozzle wall bounds generated.");
    }

    private void UpdateExactCEEMeshOutlines(CEEMeshBlock ceeMesh)
    {
        int nodeColumns = ceeMesh.nx + 1;
        Vector3[] upperPoints = new Vector3[nodeColumns];
        Vector3[] lowerPoints = new Vector3[nodeColumns];
        Vector3[] centerPoints = new Vector3[nodeColumns];

        for (int i = 0; i < nodeColumns; i++)
        {
            int lowerIndex = GetCEENodeIndex(ceeMesh, 0, i);
            int upperIndex = GetCEENodeIndex(ceeMesh, ceeMesh.ny, i);
            float x = ceeMesh.nodeX[lowerIndex];
            float lowerY = ceeMesh.nodeY[lowerIndex];
            float upperY = ceeMesh.nodeY[upperIndex];
            float displayLowerY = ceeMesh.axisymmetric ? -Mathf.Abs(upperY) : lowerY;
            float displayUpperY = ceeMesh.axisymmetric ? Mathf.Abs(upperY) : upperY;
            float centerY = ceeMesh.axisymmetric ? 0f : (lowerY + upperY) * 0.5f;
            lowerPoints[i] = SourceToDisplay(x, displayLowerY, -0.02f);
            upperPoints[i] = SourceToDisplay(ceeMesh.nodeX[upperIndex], displayUpperY, -0.02f);
            centerPoints[i] = SourceToDisplay(x, centerY, -0.02f);
        }

        ConfigureLine(upperWallLine, upperPoints, wallColor, 0.18f);
        ConfigureLine(lowerWallLine, lowerPoints, wallColor, 0.18f);
        ConfigureLine(centerline, centerPoints, centerlineColor, 0.06f);

        int throatColumn = FindExactCEEMeshThroatColumn(ceeMesh);
        int throatLowerIndex = GetCEENodeIndex(ceeMesh, 0, throatColumn);
        int throatUpperIndex = GetCEENodeIndex(ceeMesh, ceeMesh.ny, throatColumn);
        float throatUpperY = ceeMesh.nodeY[throatUpperIndex];
        float throatLowerY = ceeMesh.axisymmetric ? -Mathf.Abs(throatUpperY) : ceeMesh.nodeY[throatLowerIndex];
        float throatDisplayUpperY = ceeMesh.axisymmetric ? Mathf.Abs(throatUpperY) : throatUpperY;
        ConfigureLine(
            throatMarker,
            new[]
            {
                SourceToDisplay(ceeMesh.nodeX[throatLowerIndex], throatLowerY, -0.03f),
                SourceToDisplay(ceeMesh.nodeX[throatUpperIndex], throatDisplayUpperY, -0.03f)
            },
            throatMarkerColor,
            0.08f);

        Debug.Log("Exact CEE mesh wall bounds generated.");
    }

    private void DrawNozzleGuides(Color[] pixels, int width, int height)
    {
        if (stations.Count == 0)
            return;

        Vector2Int previousUpper = SourceToPixel(stations[0].x, stations[0].maxY, width, height);
        Vector2Int previousLower = SourceToPixel(stations[0].x, GetStationLowerWallY(stations[0]), width, height);
        Vector2Int previousCenter = SourceToPixel(stations[0].x, 0f, width, height);

        for (int i = 1; i < stations.Count; i++)
        {
            Vector2Int upper = SourceToPixel(stations[i].x, stations[i].maxY, width, height);
            Vector2Int lower = SourceToPixel(stations[i].x, GetStationLowerWallY(stations[i]), width, height);
            Vector2Int center = SourceToPixel(stations[i].x, 0f, width, height);
            DrawLine(pixels, width, height, previousUpper, upper, wallColor, 2);
            DrawLine(pixels, width, height, previousLower, lower, wallColor, 2);
            DrawLine(pixels, width, height, previousCenter, center, centerlineColor, 1);
            previousUpper = upper;
            previousLower = lower;
            previousCenter = center;
        }

        XStation throatStation = stations[FindThroatStationIndex()];
        DrawLine(
            pixels,
            width,
            height,
            SourceToPixel(throatStation.x, GetStationLowerWallY(throatStation), width, height),
            SourceToPixel(throatStation.x, throatStation.maxY, width, height),
            throatMarkerColor,
            2);
    }

    private Vector2Int SourceToPixel(float sourceX, float sourceY, int width, int height)
    {
        int x = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(sourceMinX, sourceMaxX, sourceX) * (width - 1)), 0, width - 1);
        int y = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(sourceMinY, sourceMaxY, sourceY) * (height - 1)), 0, height - 1);
        return new Vector2Int(x, y);
    }

    private void DrawLine(Color[] pixels, int width, int height, Vector2Int start, Vector2Int end, Color color, int radius)
    {
        int dx = Mathf.Abs(end.x - start.x);
        int sx = start.x < end.x ? 1 : -1;
        int dy = -Mathf.Abs(end.y - start.y);
        int sy = start.y < end.y ? 1 : -1;
        int error = dx + dy;
        int x = start.x;
        int y = start.y;

        while (true)
        {
            DrawDisc(pixels, width, height, x, y, radius, color);
            if (x == end.x && y == end.y)
                break;

            int doubledError = 2 * error;
            if (doubledError >= dy)
            {
                error += dy;
                x += sx;
            }

            if (doubledError <= dx)
            {
                error += dx;
                y += sy;
            }
        }
    }

    private void DrawDisc(Color[] pixels, int width, int height, int centerX, int centerY, int radius, Color color)
    {
        for (int y = centerY - radius; y <= centerY + radius; y++)
        {
            if (y < 0 || y >= height)
                continue;

            for (int x = centerX - radius; x <= centerX + radius; x++)
            {
                if (x < 0 || x >= width)
                    continue;

                int index = y * width + x;
                pixels[index] = Color.Lerp(pixels[index], color, color.a);
            }
        }
    }

    private void FillDiagnosticTexture(Color[] pixels, int width, int height)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool magenta = ((x / 32) + (y / 32)) % 2 == 0;
                pixels[y * width + x] = magenta ? Color.magenta : Color.black;
            }
        }
    }

    private void EnsureFieldObjects()
    {
        Transform parent = visualizationParent != null ? visualizationParent : transform;

        if (fieldObject == null)
        {
            fieldObject = new GameObject("LiveCFDScalarField");
            fieldObject.transform.SetParent(parent, false);
            fieldRenderer = fieldObject.AddComponent<SpriteRenderer>();
        }

        if (fieldRenderer == null)
            fieldRenderer = fieldObject.GetComponent<SpriteRenderer>();

        if (solverMeshObject == null)
        {
            solverMeshObject = new GameObject("OverviewSolverFidelityMesh");
            solverMeshObject.transform.SetParent(parent, false);
            solverMeshFilter = solverMeshObject.AddComponent<MeshFilter>();
            solverMeshRenderer = solverMeshObject.AddComponent<MeshRenderer>();
            solverMeshObject.SetActive(false);
        }

        if (solverMeshFilter == null)
            solverMeshFilter = solverMeshObject.GetComponent<MeshFilter>();
        if (solverMeshRenderer == null)
            solverMeshRenderer = solverMeshObject.GetComponent<MeshRenderer>();

        if (solverFieldMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            solverFieldMaterial = new Material(shader)
            {
                name = "OverviewSolverFidelityVertexColorMaterial"
            };
        }

        if (solverMeshRenderer != null)
        {
            solverMeshRenderer.sharedMaterial = solverFieldMaterial;
            solverMeshRenderer.sortingOrder = FieldSortingOrder;
        }

        upperWallLine = EnsureLine("UpperNozzleWall", upperWallLine, parent);
        lowerWallLine = EnsureLine("LowerNozzleWall", lowerWallLine, parent);
        centerline = EnsureLine("NozzleCenterline", centerline, parent);
        throatMarker = EnsureLine("NozzleThroatMarker", throatMarker, parent);
    }

    private void EnsureUiTarget()
    {
        if (viewportRect == null)
            return;

        if (fieldUiObject == null)
        {
            Transform existing = viewportRect.Find("CFDScalarFieldRenderer");
            fieldUiObject = existing == null
                ? new GameObject("CFDScalarFieldRenderer", typeof(RectTransform), typeof(RawImage))
                : existing.gameObject;
            fieldUiObject.transform.SetParent(viewportRect, false);
        }

        RectTransform rect = fieldUiObject.GetComponent<RectTransform>();
        if (rect == null)
            rect = fieldUiObject.AddComponent<RectTransform>();

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;
        rect.SetAsLastSibling();

        fieldRawImage = fieldUiObject.GetComponent<RawImage>();
        if (fieldRawImage == null)
            fieldRawImage = fieldUiObject.AddComponent<RawImage>();

        fieldRawImage.enabled = true;
        fieldRawImage.color = Color.white;
        fieldRawImage.uvRect = new Rect(0f, 0f, 1f, 1f);
        fieldRawImage.raycastTarget = false;
        fieldUiObject.SetActive(true);

        EnsureSolverMeshUiTarget();
    }

    private void EnsureSolverMeshUiTarget()
    {
        if (viewportRect == null)
            return;

        if (solverMeshUiObject == null)
        {
            Transform existing = viewportRect.Find("OverviewSolverFidelityMesh");
            solverMeshUiObject = existing == null
                ? new GameObject("OverviewSolverFidelityMesh", typeof(RectTransform), typeof(CanvasRenderer), typeof(CFDSolverMeshGraphic))
                : existing.gameObject;
            solverMeshUiObject.transform.SetParent(viewportRect, false);
        }

        RectTransform rect = solverMeshUiObject.GetComponent<RectTransform>();
        if (rect == null)
            rect = solverMeshUiObject.AddComponent<RectTransform>();

        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = Vector3.one;

        solverMeshGraphic = solverMeshUiObject.GetComponent<CFDSolverMeshGraphic>();
        if (solverMeshGraphic == null)
            solverMeshGraphic = solverMeshUiObject.AddComponent<CFDSolverMeshGraphic>();

        solverMeshGraphic.raycastTarget = false;
        solverMeshGraphic.color = Color.white;
        solverMeshUiObject.SetActive(false);
    }

    private CFDSolverMeshGraphic EnsureSolverMeshUiChunk(int chunkIndex)
    {
        EnsureSolverMeshUiTarget();

        while (solverMeshChunkGraphics.Count <= chunkIndex)
        {
            string chunkName = "OverviewSolverFidelityMeshChunk" + solverMeshChunkGraphics.Count.ToString("00");
            Transform existing = solverMeshUiObject.transform.Find(chunkName);
            GameObject chunkObject;
            if (existing != null)
            {
                chunkObject = existing.gameObject;
                if (chunkObject.GetComponent<CanvasRenderer>() == null)
                    chunkObject.AddComponent<CanvasRenderer>();
                if (chunkObject.GetComponent<CFDSolverMeshGraphic>() == null)
                    chunkObject.AddComponent<CFDSolverMeshGraphic>();
            }
            else
            {
                chunkObject = new GameObject(
                    chunkName,
                    typeof(RectTransform),
                    typeof(CanvasRenderer),
                    typeof(CFDSolverMeshGraphic));
                chunkObject.transform.SetParent(solverMeshUiObject.transform, false);
            }

            RectTransform rect = chunkObject.GetComponent<RectTransform>();
            if (rect == null)
                rect = chunkObject.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = Vector3.one;

            CFDSolverMeshGraphic graphic = chunkObject.GetComponent<CFDSolverMeshGraphic>();
            graphic.raycastTarget = false;
            graphic.color = Color.white;
            solverMeshChunkGraphics.Add(graphic);
        }

        return solverMeshChunkGraphics[chunkIndex];
    }

    private void SetExactCEESolverUiChunks(List<Vector3> vertices, List<Color> colors, List<int> triangles)
    {
        if (viewportRect == null || solverMeshUiObject == null)
            return;

        int quadCount = vertices == null ? 0 : vertices.Count / 4;
        int chunkCount = Mathf.CeilToInt(quadCount / (float)MaxExactCEEQuadsPerUiChunk);

        for (int chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
        {
            int firstQuad = chunkIndex * MaxExactCEEQuadsPerUiChunk;
            int chunkQuads = Mathf.Min(MaxExactCEEQuadsPerUiChunk, quadCount - firstQuad);
            int firstVertex = firstQuad * 4;
            int vertexCount = chunkQuads * 4;
            int triangleIndexCount = chunkQuads * 12;
            int firstTriangleIndex = firstQuad * 12;

            List<Vector3> chunkVertices = new List<Vector3>(vertexCount);
            List<Color> chunkColors = new List<Color>(vertexCount);
            List<int> chunkTriangles = new List<int>(triangleIndexCount);

            for (int i = 0; i < vertexCount; i++)
            {
                chunkVertices.Add(vertices[firstVertex + i]);
                chunkColors.Add(colors[firstVertex + i]);
            }

            for (int i = 0; i < triangleIndexCount && firstTriangleIndex + i < triangles.Count; i++)
            {
                chunkTriangles.Add(triangles[firstTriangleIndex + i] - firstVertex);
            }

            CFDSolverMeshGraphic chunkGraphic = EnsureSolverMeshUiChunk(chunkIndex);
            chunkGraphic.SetMeshData(chunkVertices, chunkColors, chunkTriangles);
            chunkGraphic.gameObject.SetActive(true);
            chunkGraphic.enabled = true;
        }

        for (int chunkIndex = chunkCount; chunkIndex < solverMeshChunkGraphics.Count; chunkIndex++)
        {
            solverMeshChunkGraphics[chunkIndex].SetMeshData(null, null, null);
            solverMeshChunkGraphics[chunkIndex].gameObject.SetActive(false);
        }
    }

    private void ClearExactCEESolverUiChunks()
    {
        for (int i = 0; i < solverMeshChunkGraphics.Count; i++)
        {
            if (solverMeshChunkGraphics[i] == null)
                continue;

            solverMeshChunkGraphics[i].SetMeshData(null, null, null);
            solverMeshChunkGraphics[i].gameObject.SetActive(false);
        }
    }

    private void ApplyTextureToUiTarget()
    {
        EnsureUiTarget();
        if (fieldRawImage == null)
        {
            Debug.Log("[Renderer] Refresh skipped: missing target image");
            return;
        }

        fieldRawImage.texture = scalarTexture;
        fieldRawImage.enabled = true;
        fieldRawImage.color = Color.white;
        fieldRawImage.transform.SetAsLastSibling();
    }

    private LineRenderer EnsureLine(string objectName, LineRenderer lineRenderer, Transform parent)
    {
        if (lineRenderer != null)
            return lineRenderer;

        GameObject lineObject = new GameObject(objectName);
        lineObject.transform.SetParent(parent, false);
        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.material = new Material(Shader.Find("Sprites/Default"));
        line.textureMode = LineTextureMode.Stretch;
        line.sortingOrder = WallSortingOrder;
        return line;
    }

    private void ApplyViewportMaskDebugState()
    {
        if (viewportRect == null)
            return;

        RectMask2D mask = viewportRect.GetComponent<RectMask2D>();
        if (mask != null)
            mask.enabled = !disableViewportMaskForDebug;
    }

    private void LogViewportChildren()
    {
        if (viewportRect == null)
            return;

        for (int i = 0; i < viewportRect.childCount; i++)
        {
            Transform child = viewportRect.GetChild(i);
            string components = string.Empty;
            Component[] childComponents = child.GetComponents<Component>();
            for (int j = 0; j < childComponents.Length; j++)
            {
                if (j > 0)
                    components += ", ";
                components += childComponents[j].GetType().Name;
            }

            Debug.Log("[Renderer Debug] Child " + i + ": " + child.name + " | " + components);
        }
    }

    private Vector2 GetViewportRectSize()
    {
        if (viewportRect == null)
            return Vector2.zero;

        return new Vector2(viewportRect.rect.width, viewportRect.rect.height);
    }

    private bool IsScalarSupported()
    {
        return scalarField == ScalarField.Mach ||
            scalarField == ScalarField.Pressure ||
            scalarField == ScalarField.Temperature ||
            scalarField == ScalarField.Velocity ||
            scalarField == ScalarField.Density;
    }

    private void FitFieldObject()
    {
        float spriteWidth = Mathf.Max(0.0001f, scalarTexture.width / (float)texturePixelsPerUnit);
        float spriteHeight = Mathf.Max(0.0001f, scalarTexture.height / (float)texturePixelsPerUnit);
        float sourceWidth = Mathf.Max(0.0001f, sourceMaxX - sourceMinX);
        float sourceHeight = Mathf.Max(0.0001f, sourceMaxY - sourceMinY);
        Vector2 availableSize = viewportRect != null
            ? new Vector2(Mathf.Max(1f, viewportRect.rect.width), Mathf.Max(1f, viewportRect.rect.height))
            : GetAvailableViewportSize();
        float fitPadding = Mathf.Clamp(padding, 0.08f, 0.1f);
        float usableWidth = availableSize.x * Mathf.Clamp01(1f - fitPadding * 2f);
        float usableHeight = availableSize.y * Mathf.Clamp01(1f - fitPadding * 2f);

        if (preserveAspectRatio)
        {
            sourceDisplayScale = Mathf.Min(usableWidth / sourceWidth, usableHeight / sourceHeight);
            fittedWidth = sourceWidth * sourceDisplayScale;
            fittedHeight = sourceHeight * sourceDisplayScale;
        }
        else
        {
            float xDisplayScale = usableWidth / sourceWidth;
            float yDisplayScale = usableHeight / sourceHeight;
            sourceDisplayScale = xDisplayScale;
            fittedWidth = usableWidth;
            fittedHeight = sourceHeight * yDisplayScale;
        }

        float xScale = fittedWidth / spriteWidth;
        float yScale = fittedHeight / spriteHeight;

        fittedLocalCenter = GetViewportCenterLocal() + new Vector3(centerOffset.x, centerOffset.y, 0f);
        fieldObject.transform.localPosition = fittedLocalCenter;
        fieldObject.transform.localScale = new Vector3(xScale, yScale, 1f);

        LogFittingDiagnostics(spriteWidth, spriteHeight);
    }

    private void FitSolverMeshObject()
    {
        if (solverMeshObject == null)
            return;

        float sourceWidth = Mathf.Max(0.0001f, sourceMaxX - sourceMinX);
        float sourceHeight = Mathf.Max(0.0001f, sourceMaxY - sourceMinY);
        Vector2 availableSize = GetAvailableViewportSize();
        float fitPadding = Mathf.Clamp(padding, 0.08f, 0.1f);
        float usableWidth = availableSize.x * Mathf.Clamp01(1f - fitPadding * 2f);
        float usableHeight = availableSize.y * Mathf.Clamp01(1f - fitPadding * 2f);

        float xDisplayScale;
        float yDisplayScale;
        if (preserveAspectRatio)
        {
            sourceDisplayScale = Mathf.Min(usableWidth / sourceWidth, usableHeight / sourceHeight);
            xDisplayScale = sourceDisplayScale;
            yDisplayScale = sourceDisplayScale;
            fittedWidth = sourceWidth * sourceDisplayScale;
            fittedHeight = sourceHeight * sourceDisplayScale;
        }
        else
        {
            xDisplayScale = usableWidth / sourceWidth;
            yDisplayScale = usableHeight / sourceHeight;
            sourceDisplayScale = xDisplayScale;
            fittedWidth = usableWidth;
            fittedHeight = usableHeight;
        }

        fittedLocalCenter = GetViewportCenterLocal() + new Vector3(centerOffset.x, centerOffset.y, 0f);
        solverUiXScale = xDisplayScale;
        solverUiYScale = yDisplayScale;
        float centerX = (sourceMinX + sourceMaxX) * 0.5f;
        float centerY = (sourceMinY + sourceMaxY) * 0.5f;

        solverMeshObject.transform.localPosition = fittedLocalCenter - new Vector3(centerX * xDisplayScale, centerY * yDisplayScale, 0f);
        solverMeshObject.transform.localScale = new Vector3(xDisplayScale, yDisplayScale, 1f);

        Debug.Log("Solver-fidelity mesh bounds fitted: source=[" + sourceWidth.ToString("0.###") + " x " +
            sourceHeight.ToString("0.###") + "], scale=" + solverMeshObject.transform.localScale +
            ", localPosition=" + solverMeshObject.transform.localPosition);
    }

    private List<Vector3> BuildSolverUiVertices(List<Vector3> sourceVertices)
    {
        List<Vector3> uiVertices = new List<Vector3>(sourceVertices.Count);
        float centerX = (sourceMinX + sourceMaxX) * 0.5f;
        float centerY = (sourceMinY + sourceMaxY) * 0.5f;

        for (int i = 0; i < sourceVertices.Count; i++)
        {
            Vector3 source = sourceVertices[i];
            uiVertices.Add(new Vector3(
                (source.x - centerX) * solverUiXScale + centerOffset.x,
                (source.y - centerY) * solverUiYScale + centerOffset.y,
                source.z));
        }

        return uiVertices;
    }

    private void SetSolverMeshVisible(bool isVisible)
    {
        if (solverMeshObject != null)
            solverMeshObject.SetActive(isVisible);

        if (solverMeshRenderer != null)
            solverMeshRenderer.enabled = isVisible && viewportRect == null;

        if (solverMeshUiObject != null)
        {
            solverMeshUiObject.SetActive(isVisible && viewportRect != null);
            if (solverMeshGraphic != null)
                solverMeshGraphic.enabled = isVisible && viewportRect != null;

            for (int i = 0; i < solverMeshChunkGraphics.Count; i++)
            {
                if (solverMeshChunkGraphics[i] == null)
                    continue;

                bool hasChunkData = solverMeshChunkGraphics[i].HasMeshData;
                solverMeshChunkGraphics[i].gameObject.SetActive(isVisible && viewportRect != null && hasChunkData);
                solverMeshChunkGraphics[i].enabled = isVisible && viewportRect != null && hasChunkData;
            }
        }
    }

    private void ConfigureLine(LineRenderer line, Vector3[] points, Color color, float width)
    {
        if (line == null)
            return;

        line.gameObject.SetActive(true);
        line.positionCount = points.Length;
        line.SetPositions(points);
        line.startColor = color;
        line.endColor = color;
        line.startWidth = width;
        line.endWidth = width;
    }

    private Vector2 GetAvailableViewportSize()
    {
        if (viewportBounds != null)
        {
            Vector3 localSize = visualizationParent != null
                ? visualizationParent.InverseTransformVector(viewportBounds.bounds.size)
                : viewportBounds.bounds.size;
            return new Vector2(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y));
        }

        if (viewportSprite != null)
        {
            Vector3 localSize = visualizationParent != null
                ? visualizationParent.InverseTransformVector(viewportSprite.bounds.size)
                : viewportSprite.bounds.size;
            return new Vector2(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y));
        }

        if (viewportRect != null)
        {
            Vector3[] corners = new Vector3[4];
            viewportRect.GetWorldCorners(corners);
            Vector3 bottomLeft = visualizationParent != null ? visualizationParent.InverseTransformPoint(corners[0]) : corners[0];
            Vector3 topRight = visualizationParent != null ? visualizationParent.InverseTransformPoint(corners[2]) : corners[2];
            return new Vector2(Mathf.Abs(topRight.x - bottomLeft.x), Mathf.Abs(topRight.y - bottomLeft.y));
        }

        Bounds cameraBounds = GetCameraVisibleBounds();
        Vector3 localCameraSize = visualizationParent != null
            ? visualizationParent.InverseTransformVector(cameraBounds.size)
            : cameraBounds.size;
        return new Vector2(Mathf.Abs(localCameraSize.x), Mathf.Abs(localCameraSize.y));
    }

    private Vector3 GetViewportCenterLocal()
    {
        if (viewportCenter != null)
            return visualizationParent != null
                ? visualizationParent.InverseTransformPoint(viewportCenter.position)
                : viewportCenter.position;

        if (viewportBounds != null)
            return visualizationParent != null
                ? visualizationParent.InverseTransformPoint(viewportBounds.bounds.center)
                : viewportBounds.bounds.center;

        if (viewportSprite != null)
            return visualizationParent != null
                ? visualizationParent.InverseTransformPoint(viewportSprite.bounds.center)
                : viewportSprite.bounds.center;

        if (viewportRect != null)
        {
            Vector3[] corners = new Vector3[4];
            viewportRect.GetWorldCorners(corners);
            Vector3 center = (corners[0] + corners[2]) * 0.5f;
            return visualizationParent != null
                ? visualizationParent.InverseTransformPoint(center)
                : center;
        }

        Bounds cameraBounds = GetCameraVisibleBounds();
        return visualizationParent != null
            ? visualizationParent.InverseTransformPoint(cameraBounds.center)
            : cameraBounds.center;
    }

    private Bounds GetCameraVisibleBounds()
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            lastCameraBounds = new Bounds(Vector3.zero, new Vector3(16f, 9f, 0f));
            return lastCameraBounds;
        }

        if (camera.orthographic)
        {
            float height = camera.orthographicSize * 2f;
            float width = height * camera.aspect;
            Vector3 center = new Vector3(camera.transform.position.x, camera.transform.position.y, 0f);
            lastCameraBounds = new Bounds(center, new Vector3(width, height, 0f));
            return lastCameraBounds;
        }

        Vector3 bottomLeft = camera.ViewportToWorldPoint(new Vector3(0f, 0f, Mathf.Abs(camera.transform.position.z)));
        Vector3 topRight = camera.ViewportToWorldPoint(new Vector3(1f, 1f, Mathf.Abs(camera.transform.position.z)));
        Vector3 boundsCenter = (bottomLeft + topRight) * 0.5f;
        Vector3 boundsSize = new Vector3(Mathf.Abs(topRight.x - bottomLeft.x), Mathf.Abs(topRight.y - bottomLeft.y), 0f);
        lastCameraBounds = new Bounds(boundsCenter, boundsSize);
        return lastCameraBounds;
    }

    private void SetLineActive(LineRenderer line, bool isActive)
    {
        if (line != null)
            line.gameObject.SetActive(isActive);
    }

    private XStation GetNearestStation(float sourceX)
    {
        if (stations.Count == 1)
            return stations[0];

        int nearestIndex = 0;
        float nearestDistance = Mathf.Abs(stations[0].x - sourceX);

        for (int i = 1; i < stations.Count; i++)
        {
            float distance = Mathf.Abs(stations[i].x - sourceX);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestIndex = i;
            }
        }

        return stations[nearestIndex];
    }

    private float SampleScalar(float sourceX, float eta)
    {
        if (stations.Count == 1 || sourceX <= stations[0].x)
            return SampleStationScalar(stations[0], eta);

        int lastIndex = stations.Count - 1;
        if (sourceX >= stations[lastIndex].x)
            return SampleStationScalar(stations[lastIndex], eta);

        for (int i = 0; i < lastIndex; i++)
        {
            XStation left = stations[i];
            XStation right = stations[i + 1];

            if (sourceX < left.x || sourceX > right.x)
                continue;

            float t = Mathf.InverseLerp(left.x, right.x, sourceX);
            float leftMach = SampleStationScalar(left, eta);
            float rightMach = SampleStationScalar(right, eta);
            return Mathf.Lerp(leftMach, rightMach, t);
        }

        return SampleStationScalar(GetNearestStation(sourceX), eta);
    }

    private float SampleStationScalar(XStation station, float eta)
    {
        if (station.scalarValues == null || station.scalarValues.Length == 0)
            return 0f;

        if (station.scalarValues.Length == 1)
            return station.scalarValues[0];

        float normalizedEta = Mathf.Clamp01(eta);
        float[] ySamples = station.normalizedY;
        float[] machSamples = station.scalarValues;

        if (normalizedEta <= ySamples[0])
            return machSamples[0];

        int lastIndex = machSamples.Length - 1;
        if (normalizedEta >= ySamples[lastIndex])
            return machSamples[lastIndex];

        for (int i = 0; i < lastIndex; i++)
        {
            float lowerY = ySamples[i];
            float upperY = ySamples[i + 1];

            if (normalizedEta < lowerY || normalizedEta > upperY)
                continue;

            float t = Mathf.InverseLerp(lowerY, upperY, normalizedEta);
            return Mathf.Lerp(machSamples[i], machSamples[i + 1], t);
        }

        return machSamples[lastIndex];
    }

    private void CacheStationSamples(XStation station)
    {
        int count = station.points.Count;
        station.normalizedY = new float[count];
        station.scalarValues = new float[count];

        float height = useAxisymmetricRadialMirror
            ? Mathf.Max(0.0001f, station.maxY)
            : Mathf.Max(0.0001f, station.maxY - station.minY);

        for (int i = 0; i < count; i++)
        {
            CFDPoint point = station.points[i];
            station.normalizedY[i] = useAxisymmetricRadialMirror
                ? Mathf.Clamp01(Mathf.Abs(point.y) / height)
                : Mathf.Clamp01((point.y - station.minY) / height);
            station.scalarValues[i] = GetScalarValue(point, scalarField);
        }
    }

    private void CalculateSourceBounds()
    {
        if (solverFidelityRendering && stations.Count > 1)
        {
            CalculateSolverMeshSourceBounds();
            return;
        }

        sourceMinX = stations[0].x;
        sourceMaxX = stations[0].x;
        sourceMinY = GetStationLowerWallY(stations[0]);
        sourceMaxY = stations[0].maxY;

        for (int i = 1; i < stations.Count; i++)
        {
            sourceMinX = Mathf.Min(sourceMinX, stations[i].x);
            sourceMaxX = Mathf.Max(sourceMaxX, stations[i].x);
            sourceMinY = Mathf.Min(sourceMinY, GetStationLowerWallY(stations[i]));
            sourceMaxY = Mathf.Max(sourceMaxY, stations[i].maxY);
        }

        if (hasPlumeField)
        {
            sourceMaxX = Mathf.Max(sourceMaxX, plumeMaxX);
            sourceMinY = Mathf.Min(sourceMinY, -plumeMaxRadius);
            sourceMaxY = Mathf.Max(sourceMaxY, plumeMaxRadius);
        }
    }

    private void CalculateSolverMeshSourceBounds()
    {
        sourceMinX = GetNozzleCellMinX(0);
        sourceMaxX = GetNozzleCellMaxX(stations.Count - 1);
        sourceMinY = useAxisymmetricRadialMirror ? 0f : GetNozzleCellMinY(stations[0], 0);
        sourceMaxY = useAxisymmetricRadialMirror ? 0f : GetNozzleCellMaxY(stations[0], stations[0].points.Count - 1);

        for (int stationIndex = 0; stationIndex < stations.Count; stationIndex++)
        {
            XStation station = stations[stationIndex];
            sourceMinX = Mathf.Min(sourceMinX, GetNozzleCellMinX(stationIndex));
            sourceMaxX = Mathf.Max(sourceMaxX, GetNozzleCellMaxX(stationIndex));

            if (useAxisymmetricRadialMirror)
            {
                float outerRadius = GetNozzleCellOuterRadius(station, station.points.Count - 1);
                sourceMinY = Mathf.Min(sourceMinY, -outerRadius);
                sourceMaxY = Mathf.Max(sourceMaxY, outerRadius);
            }
            else
            {
                sourceMinY = Mathf.Min(sourceMinY, GetNozzleCellMinY(station, 0));
                sourceMaxY = Mathf.Max(sourceMaxY, GetNozzleCellMaxY(station, station.points.Count - 1));
            }
        }

        if (!hasPlumeField)
            return;

        for (int stationIndex = 0; stationIndex < plumeStations.Count; stationIndex++)
        {
            PlumeStation station = plumeStations[stationIndex];
            float outerRadius = GetPlumeCellOuterRadius(station, station.points.Count - 1);
            sourceMinX = Mathf.Min(sourceMinX, GetPlumeCellMinX(stationIndex));
            sourceMaxX = Mathf.Max(sourceMaxX, GetPlumeCellMaxX(stationIndex));
            sourceMinY = Mathf.Min(sourceMinY, -outerRadius);
            sourceMaxY = Mathf.Max(sourceMaxY, outerRadius);
        }
    }

    private void CalculateExactCEEMeshSourceBounds()
    {
        CEEMeshBlock ceeMesh = latestResponse.ceeMesh;
        sourceMinX = float.PositiveInfinity;
        sourceMaxX = float.NegativeInfinity;
        sourceMinY = float.PositiveInfinity;
        sourceMaxY = float.NegativeInfinity;

        int nodeCount = ceeMesh.nodeX.Length;
        for (int i = 0; i < nodeCount; i++)
        {
            float x = ceeMesh.nodeX[i];
            float y = ceeMesh.nodeY[i];
            if (!IsFinite(x) || !IsFinite(y))
                continue;

            sourceMinX = Mathf.Min(sourceMinX, x);
            sourceMaxX = Mathf.Max(sourceMaxX, x);
            sourceMinY = Mathf.Min(sourceMinY, y);
            sourceMaxY = Mathf.Max(sourceMaxY, y);

            if (ceeMesh.axisymmetric)
                sourceMinY = Mathf.Min(sourceMinY, -y);
        }

        if (!IsFinite(sourceMinX) || !IsFinite(sourceMaxX) || !IsFinite(sourceMinY) || !IsFinite(sourceMaxY))
        {
            sourceMinX = sourceMinY = 0f;
            sourceMaxX = sourceMaxY = 1f;
        }
    }

    private void LogPhysicalDiagnostics()
    {
        if (usingExactCEEScalarMesh && latestResponse != null && latestResponse.ceeMesh != null)
        {
            CEEMeshBlock ceeMesh = latestResponse.ceeMesh;
            Debug.Log("Exact CEE mesh bounds: x=[" + sourceMinX.ToString("0.###") + "," +
                sourceMaxX.ToString("0.###") + "], y=[" + sourceMinY.ToString("0.###") + "," +
                sourceMaxY.ToString("0.###") + "], cells=" + (ceeMesh.nx * ceeMesh.ny) +
                ", nodes=" + ((ceeMesh.nx + 1) * (ceeMesh.ny + 1)));
            return;
        }

        int throatIndex = FindThroatStationIndex();
        float throatX = stations[throatIndex].x;
        float normalizedThroat = Mathf.InverseLerp(sourceMinX, sourceMaxX, throatX);

        Debug.Log("Solver physical bounds: x=[" + sourceMinX.ToString("0.###") + "," +
            sourceMaxX.ToString("0.###") + "], y=[" + sourceMinY.ToString("0.###") + "," +
            sourceMaxY.ToString("0.###") + "]");
        Debug.Log("Throat physical x: " + throatX.ToString("0.###"));
        Debug.Log("Converging length represented: " + sourceMinX.ToString("0.###") +
            " to " + throatX.ToString("0.###"));
        Debug.Log("Diverging length represented: " + throatX.ToString("0.###") +
            " to " + sourceMaxX.ToString("0.###"));
        Debug.Log("Normalized throat position: " + normalizedThroat.ToString("0.###"));

        if (!(sourceMinX < throatX && throatX < sourceMaxX))
            Debug.LogWarning("Detected throat is not between minX and maxX. Backend response may be missing the converging section.");
    }

    private void LogFittingDiagnostics(float spriteWidth, float spriteHeight)
    {
        Bounds cameraBounds = GetCameraVisibleBounds();
        Bounds spriteWorldBounds = fieldRenderer != null ? fieldRenderer.bounds : new Bounds();

        Debug.Log("Generated sprite bounds in local space: width=" + spriteWidth.ToString("0.###") +
            ", height=" + spriteHeight.ToString("0.###"));
        Debug.Log("SpriteRenderer world bounds: center=" + spriteWorldBounds.center +
            ", size=" + spriteWorldBounds.size);
        Debug.Log("Camera visible bounds: center=" + cameraBounds.center +
            ", size=" + cameraBounds.size);
        Debug.Log("Final renderer localPosition and localScale: " + fieldObject.transform.localPosition +
            " / " + fieldObject.transform.localScale);
    }

    private float GetWallYAtX(float sourceX, bool upperWall)
    {
        if (stations.Count == 1 || sourceX <= stations[0].x)
            return upperWall ? stations[0].maxY : GetStationLowerWallY(stations[0]);

        int lastIndex = stations.Count - 1;
        if (sourceX >= stations[lastIndex].x)
            return upperWall ? stations[lastIndex].maxY : GetStationLowerWallY(stations[lastIndex]);

        for (int i = 0; i < lastIndex; i++)
        {
            XStation left = stations[i];
            XStation right = stations[i + 1];

            if (sourceX < left.x || sourceX > right.x)
                continue;

            float t = Mathf.InverseLerp(left.x, right.x, sourceX);
            float leftY = upperWall ? left.maxY : GetStationLowerWallY(left);
            float rightY = upperWall ? right.maxY : GetStationLowerWallY(right);
            return Mathf.Lerp(leftY, rightY, t);
        }

        XStation station = GetNearestStation(sourceX);
        return upperWall ? station.maxY : GetStationLowerWallY(station);
    }

    private float GetStationLowerWallY(XStation station)
    {
        if (station == null)
            return 0f;

        return useAxisymmetricRadialMirror ? -station.maxY : station.minY;
    }

    private bool IsExactCEEScalarMeshAvailable(SolverResponse response)
    {
        if (!solverFidelityRendering)
            return false;
        if (response == null || response.ceeMesh == null)
            return false;

        CEEMeshBlock ceeMesh = response.ceeMesh;
        if (ceeMesh.nx <= 0 || ceeMesh.ny <= 0)
            return false;
        if (ceeMesh.nodeX == null || ceeMesh.nodeY == null || ceeMesh.cells == null)
            return false;

        int expectedNodeCount = (ceeMesh.ny + 1) * (ceeMesh.nx + 1);
        int expectedCellCount = ceeMesh.ny * ceeMesh.nx;
        if (ceeMesh.nodeX.Length != expectedNodeCount || ceeMesh.nodeY.Length != expectedNodeCount)
        {
            Debug.LogWarning("[Renderer] Exact CEE scalar mesh unavailable: node array dimensions do not match (ny+1) x (nx+1).");
            return false;
        }

        if (ceeMesh.cells.Length != expectedCellCount)
        {
            Debug.LogWarning("[Renderer] Exact CEE scalar mesh unavailable: cell count does not match ny x nx.");
            return false;
        }

        if (scalarField != ScalarField.Mach && !ceeMesh.hasFullScalars)
            return false;

        return true;
    }

    private int GetCEENodeIndex(CEEMeshBlock ceeMesh, int j, int i)
    {
        return j * (ceeMesh.nx + 1) + i;
    }

    private int FindExactCEEMeshThroatColumn(CEEMeshBlock ceeMesh)
    {
        int lastNozzleNodeColumn = Mathf.Clamp(ceeMesh.nxNozzle, 1, ceeMesh.nx);
        int throatColumn = 0;
        float smallestHeight = float.PositiveInfinity;

        for (int i = 0; i <= lastNozzleNodeColumn; i++)
        {
            int lowerIndex = GetCEENodeIndex(ceeMesh, 0, i);
            int upperIndex = GetCEENodeIndex(ceeMesh, ceeMesh.ny, i);
            float height = Mathf.Abs(ceeMesh.nodeY[upperIndex] - ceeMesh.nodeY[lowerIndex]);
            if (height < smallestHeight)
            {
                smallestHeight = height;
                throatColumn = i;
            }
        }

        return throatColumn;
    }

    private bool IsAxisymmetricV2Response(SolverResponse response)
    {
        return response != null &&
            response.metadata != null &&
            response.metadata.solver == "v2";
    }

    private bool IsWithinNozzleRange(float sourceX)
    {
        return stations.Count > 0 &&
            sourceX >= stations[0].x - StationTolerance &&
            sourceX <= stations[stations.Count - 1].x + StationTolerance;
    }

    private Vector3 SourceToDisplay(float sourceX, float sourceY, float z)
    {
        float centerX = (sourceMinX + sourceMaxX) * 0.5f;
        float centerY = (sourceMinY + sourceMaxY) * 0.5f;

        return new Vector3(
            (sourceX - centerX) * sourceDisplayScale + fittedLocalCenter.x,
            (sourceY - centerY) * sourceDisplayScale + fittedLocalCenter.y,
            z);
    }

    private int FindThroatStationIndex()
    {
        int throatIndex = 0;
        float smallestHeight = float.MaxValue;

        for (int i = 0; i < stations.Count; i++)
        {
            float height = useAxisymmetricRadialMirror
                ? stations[i].maxY * 2f
                : stations[i].maxY - stations[i].minY;
            if (height < smallestHeight)
            {
                smallestHeight = height;
                throatIndex = i;
            }
        }

        return throatIndex;
    }

    private void GetScalarRange(out float minMach, out float maxMach)
    {
        int finiteCount;
        if (TryGetDisplayScalarRange(out minMach, out maxMach, out finiteCount))
            return;

        minMach = 0f;
        maxMach = 1f;
    }

    private bool TryGetDisplayScalarRange(out float minScalar, out float maxScalar, out int finiteCount)
    {
        minScalar = 0f;
        maxScalar = 0f;
        finiteCount = 0;

        List<float> values = new List<float>();
        CollectFiniteScalarValues(values);
        finiteCount = values.Count;
        if (values.Count == 0)
            return false;

        values.Sort();
        float rawMin = values[0];
        float rawMax = values[values.Count - 1];

        if (solverFidelityRendering)
        {
            minScalar = rawMin;
            maxScalar = rawMax;
            Debug.Log("[Renderer] Raw scalar range: " + rawMin.ToString("0.###") + " to " + rawMax.ToString("0.###") +
                " | solver-fidelity display range uses raw min/max");
        }
        else
        {
            GetRobustDisplayRange(values, scalarField, out minScalar, out maxScalar);
            Debug.Log("[Renderer] Raw scalar range: " + rawMin.ToString("0.###") + " to " + rawMax.ToString("0.###") +
                " | robust display range: " + minScalar.ToString("0.###") + " to " + maxScalar.ToString("0.###"));
        }

        return true;
    }

    private void CollectFiniteScalarValues(List<float> values)
    {
        if (values == null)
            return;

        if (usingExactCEEScalarMesh && latestResponse != null && latestResponse.ceeMesh != null)
        {
            CEEMeshCell[] cells = latestResponse.ceeMesh.cells;
            if (cells == null)
                return;

            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] == null)
                    continue;

                float scalar = GetCEEMeshCellScalar(cells[i], scalarField);
                if (IsFinite(scalar))
                    values.Add(scalar);
            }

            return;
        }

        if (dataLoader != null && dataLoader.cfdPoints != null)
        {
            for (int i = 0; i < dataLoader.cfdPoints.Count; i++)
            {
                float scalar = GetScalarValue(dataLoader.cfdPoints[i], scalarField);
                if (IsFinite(scalar))
                    values.Add(scalar);
            }
        }

        if (latestResponse == null || latestResponse.plumePoints == null)
            return;

        for (int i = 0; i < latestResponse.plumePoints.Length; i++)
        {
            float scalar = GetScalarValue(latestResponse.plumePoints[i], scalarField);
            if (IsFinite(scalar))
                values.Add(scalar);
        }
    }

    public static void GetRobustDisplayRange(List<float> sortedValues, ScalarField field, out float minScalar, out float maxScalar)
    {
        if (sortedValues == null || sortedValues.Count == 0)
        {
            minScalar = 0f;
            maxScalar = 1f;
            return;
        }

        switch (field)
        {
            case ScalarField.Mach:
            case ScalarField.Velocity:
                minScalar = sortedValues[0];
                maxScalar = GetPercentile(sortedValues, 0.985f);
                break;
            case ScalarField.Pressure:
            case ScalarField.Temperature:
            case ScalarField.Density:
                minScalar = GetPercentile(sortedValues, 0.01f);
                maxScalar = GetPercentile(sortedValues, 0.99f);
                break;
            default:
                minScalar = sortedValues[0];
                maxScalar = sortedValues[sortedValues.Count - 1];
                break;
        }

        if (Mathf.Approximately(minScalar, maxScalar))
            maxScalar = minScalar + 0.0001f;
    }

    private static float GetPercentile(List<float> sortedValues, float percentile)
    {
        if (sortedValues == null || sortedValues.Count == 0)
            return 0f;

        if (sortedValues.Count == 1)
            return sortedValues[0];

        float clampedPercentile = Mathf.Clamp01(percentile);
        float scaledIndex = clampedPercentile * (sortedValues.Count - 1);
        int lowerIndex = Mathf.Clamp(Mathf.FloorToInt(scaledIndex), 0, sortedValues.Count - 1);
        int upperIndex = Mathf.Clamp(lowerIndex + 1, 0, sortedValues.Count - 1);
        float t = scaledIndex - lowerIndex;
        return Mathf.Lerp(sortedValues[lowerIndex], sortedValues[upperIndex], t);
    }

    private bool TryGetScalarRange(out float minScalar, out float maxScalar, out int finiteCount)
    {
        minScalar = 0f;
        maxScalar = 0f;
        finiteCount = 0;

        if (dataLoader == null || dataLoader.cfdPoints == null)
            return false;

        for (int i = 0; i < dataLoader.cfdPoints.Count; i++)
        {
            float scalar = GetScalarValue(dataLoader.cfdPoints[i], scalarField);
            if (float.IsNaN(scalar) || float.IsInfinity(scalar))
                continue;

            if (finiteCount == 0)
            {
                minScalar = scalar;
                maxScalar = scalar;
            }
            else
            {
                minScalar = Mathf.Min(minScalar, scalar);
                maxScalar = Mathf.Max(maxScalar, scalar);
            }

            finiteCount++;
        }

        if (latestResponse != null && latestResponse.plumePoints != null)
        {
            for (int i = 0; i < latestResponse.plumePoints.Length; i++)
            {
                float scalar = GetScalarValue(latestResponse.plumePoints[i], scalarField);
                if (float.IsNaN(scalar) || float.IsInfinity(scalar))
                    continue;

                if (finiteCount == 0)
                {
                    minScalar = scalar;
                    maxScalar = scalar;
                }
                else
                {
                    minScalar = Mathf.Min(minScalar, scalar);
                    maxScalar = Mathf.Max(maxScalar, scalar);
                }

                finiteCount++;
            }
        }

        return finiteCount > 0;
    }

    private void UpdateLegendAndSummary(SolverResponse response)
    {
        float minMach;
        float maxMach;
        GetScalarRange(out minMach, out maxMach);

        SetText(legendTitleText, GetScalarDisplayName(scalarField));
        SetText(legendMinText, FormatScalarValue(minMach, scalarField));
        SetText(legendMaxText, FormatScalarValue(maxMach, scalarField));
        SetText(minMachText, "Min " + GetScalarDisplayName(scalarField) + ": " + FormatScalarValue(minMach, scalarField));
        SetText(maxMachText, "Max " + GetScalarDisplayName(scalarField) + ": " + FormatScalarValue(maxMach, scalarField));
        if (runtimeSummaryText != null)
            runtimeSummaryText.gameObject.SetActive(false);

        SolverRequest input = response == null ? null : response.input;
        if (input == null)
        {
            return;
        }

        SetText(profileText, "Profile: " + input.diffuserProfile);
        SetText(outletDiameterText, "Outlet Diameter: " + input.outletDiameter.ToString("0.0"));
        SetText(diffuserLengthText, "Diffuser Length: " + input.diffuserLength.ToString("0.0"));
        SetText(inletPressureText, "Inlet Pressure: " + input.inletPressureBar.ToString("0.0") + " bar");
        SetText(inletTemperatureText, "Inlet Temperature: " + input.inletTemperatureK.ToString("0") + " K");

    }

    private void EnsureRuntimeSummary()
    {
        if (runtimeSummaryText != null)
            runtimeSummaryText.gameObject.SetActive(false);
    }

    private void UpdateRuntimeLegend(float minMach, float maxMach)
    {
        if (legendObject != null)
            legendObject.SetActive(false);

        SetTextObjectActive(runtimeLegendTitle, false);
        SetTextObjectActive(runtimeLegendMin, false);
        SetTextObjectActive(runtimeLegendMax, false);
    }

    private void EnsureRuntimeLegend()
    {
        if (legendObject != null)
            legendObject.SetActive(false);

        SetTextObjectActive(runtimeLegendTitle, false);
        SetTextObjectActive(runtimeLegendMin, false);
        SetTextObjectActive(runtimeLegendMax, false);
    }

    private TextMeshPro CreateLegendLabel(string objectName, Vector3 localPosition, TextAlignmentOptions alignment)
    {
        Transform parent = visualizationParent != null ? visualizationParent : transform;
        GameObject labelObject = new GameObject(objectName);
        labelObject.transform.SetParent(parent, false);
        labelObject.transform.localPosition = localPosition;

        TextMeshPro label = labelObject.AddComponent<TextMeshPro>();
        label.fontSize = 3.2f;
        label.alignment = alignment;
        label.color = new Color(0.84f, 0.93f, 1f, 1f);
        label.enableWordWrapping = false;

        MeshRenderer meshRenderer = label.GetComponent<MeshRenderer>();
        if (meshRenderer != null)
            meshRenderer.sortingOrder = FieldSortingOrder + 2;

        return label;
    }

    private void SetTextObjectActive(TextMeshPro textObject, bool isActive)
    {
        if (textObject != null)
            textObject.gameObject.SetActive(isActive);
    }

    private void SetText(TMP_Text target, string value)
    {
        if (target != null)
            target.text = value;
    }

    private Gradient GetMachGradient()
    {
        if (machGradient == null || machGradient.colorKeys == null || machGradient.colorKeys.Length < 2)
            machGradient = CreateDefaultMachGradient();

        return machGradient;
    }

    private Gradient GetScalarGradient()
    {
        return solverFidelityRendering ? CreateScientificGradient(scalarField) : GetMachGradient();
    }

    private float GetPlumeAxialDisplayScale()
    {
        return solverFidelityRendering ? SolverFidelityPlumeAxialDisplayScale : OverviewPlumeAxialDisplayScale;
    }

    private float GetPlumeRadialDisplayScale()
    {
        return solverFidelityRendering ? SolverFidelityPlumeRadialDisplayScale : OverviewPlumeRadialDisplayScale;
    }

    private float GetScalarValue(CFDPoint point, ScalarField field)
    {
        if (point == null)
            return 0f;

        switch (field)
        {
            case ScalarField.Pressure:
                return point.pressure;
            case ScalarField.Temperature:
                return point.temperature;
            case ScalarField.Velocity:
                return ResolveSpeed(point);
            case ScalarField.Density:
                return point.density;
            case ScalarField.Mach:
            default:
                return point.mach;
        }
    }

    private float GetScalarValue(SolverPoint point, ScalarField field)
    {
        if (point == null)
            return 0f;

        switch (field)
        {
            case ScalarField.Pressure:
                return point.pressure;
            case ScalarField.Temperature:
                return point.temperature;
            case ScalarField.Velocity:
                return ResolveSpeed(point);
            case ScalarField.Density:
                return point.density;
            case ScalarField.Mach:
            default:
                return point.mach;
        }
    }

    private float GetCEEMeshCellScalar(CEEMeshCell cell, ScalarField field)
    {
        if (cell == null)
            return 0f;

        switch (field)
        {
            case ScalarField.Pressure:
                return cell.pressure;
            case ScalarField.Temperature:
                return cell.temperature;
            case ScalarField.Velocity:
                return cell.velocity;
            case ScalarField.Density:
                return cell.density;
            case ScalarField.Mach:
            default:
                return cell.mach;
        }
    }

    private void CachePlumeStationSamples(PlumeStation station)
    {
        station.points.Sort(CompareByRadius);
        int count = station.points.Count;
        station.radii = new float[count];
        station.scalarValues = new float[count];

        for (int i = 0; i < count; i++)
        {
            SolverPoint point = station.points[i];
            station.radii[i] = Mathf.Abs(point.y) * GetPlumeRadialDisplayScale();
            station.scalarValues[i] = GetScalarValue(point, scalarField);
        }
    }

    private bool TrySamplePlumeScalar(float sourceX, float radius, out float scalar, out float radiusLimit)
    {
        scalar = 0f;
        radiusLimit = 0f;

        if (!hasPlumeField || plumeStations.Count == 0)
            return false;

        if (plumeStations.Count == 1 || sourceX <= plumeStations[0].x)
        {
            radiusLimit = plumeStations[0].maxRadius;
            if (radius > radiusLimit)
                return false;

            scalar = SamplePlumeStationScalar(plumeStations[0], radius);
            return true;
        }

        int lastIndex = plumeStations.Count - 1;
        if (sourceX >= plumeStations[lastIndex].x)
        {
            radiusLimit = plumeStations[lastIndex].maxRadius;
            if (radius > radiusLimit)
                return false;

            scalar = SamplePlumeStationScalar(plumeStations[lastIndex], radius);
            return true;
        }

        for (int i = 0; i < lastIndex; i++)
        {
            PlumeStation left = plumeStations[i];
            PlumeStation right = plumeStations[i + 1];

            if (sourceX < left.x || sourceX > right.x)
                continue;

            float t = Mathf.InverseLerp(left.x, right.x, sourceX);
            radiusLimit = Mathf.Lerp(left.maxRadius, right.maxRadius, t);
            if (radius > radiusLimit)
                return false;

            float leftScalar = SamplePlumeStationScalar(left, radius);
            float rightScalar = SamplePlumeStationScalar(right, radius);
            scalar = Mathf.Lerp(leftScalar, rightScalar, t);
            return true;
        }

        PlumeStation nearest = GetNearestPlumeStation(sourceX);
        radiusLimit = nearest.maxRadius;
        if (radius > radiusLimit)
            return false;

        scalar = SamplePlumeStationScalar(nearest, radius);
        return true;
    }

    private float SamplePlumeStationScalar(PlumeStation station, float radius)
    {
        if (station.scalarValues == null || station.scalarValues.Length == 0)
            return 0f;

        if (station.scalarValues.Length == 1)
            return station.scalarValues[0];

        float[] radii = station.radii;
        float[] values = station.scalarValues;
        float clampedRadius = Mathf.Clamp(radius, radii[0], radii[radii.Length - 1]);

        if (clampedRadius <= radii[0])
            return values[0];

        int lastIndex = values.Length - 1;
        if (clampedRadius >= radii[lastIndex])
            return values[lastIndex];

        for (int i = 0; i < lastIndex; i++)
        {
            if (clampedRadius < radii[i] || clampedRadius > radii[i + 1])
                continue;

            float t = Mathf.InverseLerp(radii[i], radii[i + 1], clampedRadius);
            return Mathf.Lerp(values[i], values[i + 1], t);
        }

        return values[lastIndex];
    }

    private PlumeStation GetNearestPlumeStation(float sourceX)
    {
        int nearestIndex = 0;
        float nearestDistance = Mathf.Abs(plumeStations[0].x - sourceX);

        for (int i = 1; i < plumeStations.Count; i++)
        {
            float distance = Mathf.Abs(plumeStations[i].x - sourceX);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestIndex = i;
            }
        }

        return plumeStations[nearestIndex];
    }

    public static string GetScalarDisplayName(ScalarField field)
    {
        switch (field)
        {
            case ScalarField.Pressure:
                return "Pressure";
            case ScalarField.Temperature:
                return "Temperature";
            case ScalarField.Velocity:
                return "Velocity";
            case ScalarField.Density:
                return "Density";
            case ScalarField.Mach:
            default:
                return "Mach";
        }
    }

    public static string GetScalarUnit(CFDScalarFieldRenderer.ScalarField field)
    {
        switch (field)
        {
            case ScalarField.Pressure:
                return "kPa";
            case ScalarField.Temperature:
                return "K";
            case ScalarField.Velocity:
                return "m/s";
            case ScalarField.Density:
                return "kg/m3";
            case ScalarField.Mach:
            default:
                return "-";
        }
    }

    public static string FormatScalarValue(float value, ScalarField field)
    {
        switch (field)
        {
            case ScalarField.Pressure:
                float absPressure = Mathf.Abs(value);
                if (absPressure >= 1000000f)
                    return (value / 1000000f).ToString("0.00") + " MPa";
                if (absPressure >= 1000f)
                    return (value / 1000f).ToString("0.0") + " kPa";
                return value.ToString("0") + " Pa";
            case ScalarField.Temperature:
                return value.ToString("0") + " K";
            case ScalarField.Velocity:
                return value.ToString("0") + " m/s";
            case ScalarField.Density:
                return value.ToString("0.###") + " kg/m3";
            case ScalarField.Mach:
            default:
                return value.ToString("0.000");
        }
    }

    private float ResolveSpeed(CFDPoint point)
    {
        if (point == null)
            return 0f;

        if (IsFinite(point.speed) && point.speed > 0f)
            return point.speed;

        if (IsFinite(point.velocity) && point.velocity > 0f)
            return point.velocity;

        if (IsFinite(point.velocityX) && IsFinite(point.velocityY))
            return Mathf.Sqrt(point.velocityX * point.velocityX + point.velocityY * point.velocityY);

        return 0f;
    }

    private float ResolveSpeed(SolverPoint point)
    {
        if (point == null)
            return 0f;

        if (IsFinite(point.speed) && point.speed > 0f)
            return point.speed;

        if (IsFinite(point.velocity) && point.velocity > 0f)
            return point.velocity;

        if (IsFinite(point.velocityX) && IsFinite(point.velocityY))
            return Mathf.Sqrt(point.velocityX * point.velocityX + point.velocityY * point.velocityY);

        return 0f;
    }

    private bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private int CompareByXThenY(CFDPoint a, CFDPoint b)
    {
        int xComparison = a.x.CompareTo(b.x);
        return xComparison != 0 ? xComparison : a.y.CompareTo(b.y);
    }

    private int CompareByXThenRadius(SolverPoint a, SolverPoint b)
    {
        int xComparison = a.x.CompareTo(b.x);
        return xComparison != 0 ? xComparison : Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
    }

    private int CompareByRadius(SolverPoint a, SolverPoint b)
    {
        return Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
    }

    private static Gradient CreateDefaultMachGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.blue, 0f),
                new GradientColorKey(Color.cyan, 0.25f),
                new GradientColorKey(Color.green, 0.5f),
                new GradientColorKey(new Color(1f, 0.72f, 0f), 0.75f),
                new GradientColorKey(Color.red, 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });

        return gradient;
    }

    public static Gradient CreateTurboGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.18995f, 0.07176f, 0.23217f), 0f),
                new GradientColorKey(new Color(0.25107f, 0.25237f, 0.63374f), 0.13f),
                new GradientColorKey(new Color(0.27628f, 0.42118f, 0.89123f), 0.25f),
                new GradientColorKey(new Color(0.15844f, 0.68403f, 0.50183f), 0.42f),
                new GradientColorKey(new Color(0.64362f, 0.98999f, 0.23356f), 0.6f),
                new GradientColorKey(new Color(0.98360f, 0.49291f, 0.12849f), 0.8f),
                new GradientColorKey(new Color(0.47960f, 0.01583f, 0.01055f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });

        return gradient;
    }

    public static Gradient CreateScientificGradient(ScalarField field)
    {
        switch (field)
        {
            case ScalarField.Pressure:
                return CreateViridisGradient();
            case ScalarField.Temperature:
                return CreateInfernoGradient();
            case ScalarField.Density:
                return CreateCividisGradient();
            case ScalarField.Velocity:
            case ScalarField.Mach:
            default:
                return CreateTurboGradient();
        }
    }

    public static Gradient CreateViridisGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.267f, 0.005f, 0.329f), 0f),
                new GradientColorKey(new Color(0.283f, 0.141f, 0.458f), 0.2f),
                new GradientColorKey(new Color(0.254f, 0.265f, 0.530f), 0.4f),
                new GradientColorKey(new Color(0.164f, 0.471f, 0.558f), 0.6f),
                new GradientColorKey(new Color(0.477f, 0.821f, 0.318f), 0.8f),
                new GradientColorKey(new Color(0.993f, 0.906f, 0.144f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }

    public static Gradient CreateInfernoGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.001f, 0f, 0.014f), 0f),
                new GradientColorKey(new Color(0.258f, 0.039f, 0.408f), 0.22f),
                new GradientColorKey(new Color(0.578f, 0.149f, 0.404f), 0.44f),
                new GradientColorKey(new Color(0.865f, 0.316f, 0.226f), 0.66f),
                new GradientColorKey(new Color(0.988f, 0.645f, 0.040f), 0.84f),
                new GradientColorKey(new Color(0.988f, 0.998f, 0.645f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }

    public static Gradient CreateCividisGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0f, 0.126f, 0.302f), 0f),
                new GradientColorKey(new Color(0.173f, 0.223f, 0.345f), 0.25f),
                new GradientColorKey(new Color(0.340f, 0.369f, 0.431f), 0.5f),
                new GradientColorKey(new Color(0.591f, 0.574f, 0.456f), 0.75f),
                new GradientColorKey(new Color(0.996f, 0.909f, 0.218f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }
}

public class CFDSolverMeshGraphic : MaskableGraphic
{
    private readonly List<Vector3> meshVertices = new List<Vector3>();
    private readonly List<Color> meshColors = new List<Color>();
    private readonly List<int> meshTriangles = new List<int>();

    public bool HasMeshData => meshVertices.Count > 0 && meshTriangles.Count > 0;

    public void SetMeshData(List<Vector3> vertices, List<Color> colors, List<int> triangles)
    {
        meshVertices.Clear();
        meshColors.Clear();
        meshTriangles.Clear();

        if (vertices != null)
            meshVertices.AddRange(vertices);
        if (colors != null)
            meshColors.AddRange(colors);
        if (triangles != null)
            meshTriangles.AddRange(triangles);

        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    {
        vertexHelper.Clear();

        if (meshVertices.Count == 0 || meshTriangles.Count == 0)
            return;

        UIVertex vertex = UIVertex.simpleVert;
        for (int i = 0; i < meshVertices.Count; i++)
        {
            vertex.position = meshVertices[i];
            vertex.color = i < meshColors.Count ? meshColors[i] * color : color;
            vertex.uv0 = Vector2.zero;
            vertexHelper.AddVert(vertex);
        }

        for (int i = 0; i < meshTriangles.Count - 2; i += 3)
        {
            int a = meshTriangles[i];
            int b = meshTriangles[i + 1];
            int c = meshTriangles[i + 2];

            if (a < 0 || b < 0 || c < 0 ||
                a >= meshVertices.Count || b >= meshVertices.Count || c >= meshVertices.Count)
                continue;

            vertexHelper.AddTriangle(a, b, c);
        }
    }
}
