using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class FlowTracerWalkthroughRenderer : MonoBehaviour
{
    private const int TracerCount = 6;
    private const int SamplesPerTracer = 120;
    private const int GradientKeyLimit = 8;
    private const float InspectionPlumeDisplayLength = 18f;
    private const float RadialDisplayScale = 2.8f;
    private const float InspectionPlumePhysicalFraction = 0.28f;
    private const float ImportedNozzleInteriorRadiusScale = 0.78f;

    private readonly List<LineRenderer> tracers = new List<LineRenderer>();
    private readonly List<TracerPath> paths = new List<TracerPath>();
    private readonly List<TMP_Text> stageLabels = new List<TMP_Text>();
    private readonly List<LineRenderer> stageMarkers = new List<LineRenderer>();

    private Transform sceneRoot;
    private RectTransform overlayParent;
    private Camera renderCamera;
    private Gradient colorMap;
    private Material tracerMaterial;
    private GameObject overlayRoot;
    private TMP_Text stageText;
    private TMP_Text valuesText;
    private TMP_Text explanationText;
    private NozzleGeometryData geometry;
    private ThreeDCFDSampler nozzleSampler;
    private PlumeSampler plumeSampler = new PlumeSampler();
    private CFDScalarFieldRenderer.ScalarField selectedScalar = CFDScalarFieldRenderer.ScalarField.Mach;
    private Bounds nozzleBounds;
    private Vector3 nozzleAxisWorld = Vector3.down;
    private Vector3 nozzleRadialAWorld = Vector3.right;
    private Vector3 nozzleRadialBWorld = Vector3.forward;
    private float nozzleAxisExtent = 1f;
    private float nozzleRadialExtent = 0.5f;
    private Vector3 exhaustOriginLocal = Vector3.zero;
    private Vector3 exhaustDirectionLocal = Vector3.down;
    private float exhaustBaseRadius = 0.75f;
    private float externalPlumeVisualAxialScale = 0.28f;
    private float plumeLengthScale = 1f;
    private float plumeWidthScale = 1f;
    private float scalarMin;
    private float scalarMax = 1f;
    private float nozzlePhysicalMinX = -10f;
    private float nozzlePhysicalMaxX = 50f;
    private float nozzlePhysicalMaxRadius = 1f;
    private float plumePhysicalMinX;
    private float plumePhysicalMaxX;
    private float plumeDisplayPhysicalMaxX;
    private float nozzleMeshMinX;
    private float nozzleMeshMaxX;
    private float horizontalPlumeScale;
    private float progress;
    private bool hasData;
    private bool visible;
    private bool loggedVisibilityDiagnostics;

    private sealed class TracerPath
    {
        public Vector3[] points;
        public float[] scalars;
        public ThreeDCFDSample[] samples;
        public float[] revealT;
    }

    private sealed class PlumeStation
    {
        public float x;
        public float maxRadius;
        public readonly List<SolverPoint> points = new List<SolverPoint>();
        public float[] radii;
        public ThreeDCFDSample[] samples;
    }

    private sealed class PlumeSampler
    {
        private const float StationTolerance = 0.0001f;
        private readonly List<PlumeStation> stations = new List<PlumeStation>();

        public bool HasData { get; private set; }
        public float MinX { get; private set; }
        public float MaxX { get; private set; }
        public float MaxRadius { get; private set; }

        public bool Build(SolverPoint[] points)
        {
            stations.Clear();
            HasData = false;
            MinX = 0f;
            MaxX = 0f;
            MaxRadius = 0f;

            if (points == null || points.Length == 0)
                return false;

            List<SolverPoint> sorted = new List<SolverPoint>(points.Length);
            for (int i = 0; i < points.Length; i++)
            {
                SolverPoint point = points[i];
                if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                    continue;
                sorted.Add(point);
            }

            if (sorted.Count == 0)
                return false;

            sorted.Sort(CompareByXThenRadius);
            for (int i = 0; i < sorted.Count; i++)
            {
                SolverPoint point = sorted[i];
                if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
                {
                    PlumeStation station = new PlumeStation { x = point.x };
                    station.points.Add(point);
                    stations.Add(station);
                }
                else
                {
                    stations[stations.Count - 1].points.Add(point);
                }
            }

            MinX = stations[0].x;
            MaxX = stations[stations.Count - 1].x;
            for (int i = 0; i < stations.Count; i++)
                CacheStation(stations[i]);

            HasData = stations.Count > 0 && MaxX > MinX && MaxRadius > 0f;
            return HasData;
        }

        public bool TrySample(float x, float radius, out ThreeDCFDSample sample)
        {
            sample = default;
            if (!HasData)
                return false;

            float clampedX = Mathf.Clamp(x, MinX, MaxX);
            if (stations.Count == 1 || clampedX <= stations[0].x)
                return TrySampleStation(stations[0], radius, out sample);

            int last = stations.Count - 1;
            if (clampedX >= stations[last].x)
                return TrySampleStation(stations[last], radius, out sample);

            for (int i = 0; i < last; i++)
            {
                PlumeStation left = stations[i];
                PlumeStation right = stations[i + 1];
                if (clampedX < left.x || clampedX > right.x)
                    continue;

                ThreeDCFDSample leftSample;
                ThreeDCFDSample rightSample;
                if (!TrySampleStation(left, radius, out leftSample) ||
                    !TrySampleStation(right, radius, out rightSample))
                    return false;

                sample = FlowTracerWalkthroughRenderer.LerpSample(leftSample, rightSample, Mathf.InverseLerp(left.x, right.x, clampedX));
                return true;
            }

            return TrySampleStation(stations[last], radius, out sample);
        }

        public float GetRadiusAtX(float x)
        {
            if (!HasData)
                return 0f;

            float clampedX = Mathf.Clamp(x, MinX, MaxX);
            if (stations.Count == 1 || clampedX <= stations[0].x)
                return stations[0].maxRadius;

            int last = stations.Count - 1;
            if (clampedX >= stations[last].x)
                return stations[last].maxRadius;

            for (int i = 0; i < last; i++)
            {
                PlumeStation left = stations[i];
                PlumeStation right = stations[i + 1];
                if (clampedX < left.x || clampedX > right.x)
                    continue;

                return Mathf.Lerp(left.maxRadius, right.maxRadius, Mathf.InverseLerp(left.x, right.x, clampedX));
            }

            return stations[last].maxRadius;
        }

        private void CacheStation(PlumeStation station)
        {
            station.points.Sort(CompareByRadius);
            station.radii = new float[station.points.Count];
            station.samples = new ThreeDCFDSample[station.points.Count];

            for (int i = 0; i < station.points.Count; i++)
            {
                SolverPoint point = station.points[i];
                float radius = Mathf.Abs(point.y);
                station.radii[i] = radius;
                station.samples[i] = FlowTracerWalkthroughRenderer.ToSample(point);
                station.maxRadius = Mathf.Max(station.maxRadius, radius);
                MaxRadius = Mathf.Max(MaxRadius, radius);
            }
        }

        private static bool TrySampleStation(PlumeStation station, float radius, out ThreeDCFDSample sample)
        {
            sample = default;
            if (station == null || station.samples == null || station.samples.Length == 0)
                return false;

            float clampedRadius = Mathf.Clamp(radius, 0f, station.maxRadius);
            if (station.samples.Length == 1 || clampedRadius <= station.radii[0])
            {
                sample = station.samples[0];
                return true;
            }

            int last = station.samples.Length - 1;
            if (clampedRadius >= station.radii[last])
            {
                sample = station.samples[last];
                return true;
            }

            for (int i = 0; i < last; i++)
            {
                if (clampedRadius < station.radii[i] || clampedRadius > station.radii[i + 1])
                    continue;

                sample = FlowTracerWalkthroughRenderer.LerpSample(
                    station.samples[i],
                    station.samples[i + 1],
                    Mathf.InverseLerp(station.radii[i], station.radii[i + 1], clampedRadius));
                return true;
            }

            sample = station.samples[last];
            return true;
        }

        private static int CompareByXThenRadius(SolverPoint a, SolverPoint b)
        {
            int xCompare = a.x.CompareTo(b.x);
            return xCompare != 0 ? xCompare : Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
        }

        private static int CompareByRadius(SolverPoint a, SolverPoint b)
        {
            return Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
        }
    }

    public void Initialize(Transform root, RectTransform uiParent, Camera camera, Gradient gradient)
    {
        sceneRoot = root;
        overlayParent = uiParent;
        renderCamera = camera;
        colorMap = gradient ?? CFDColorMap.CreateDefault();
        EnsureMaterial();
        EnsureTracers();
        EnsureStageMarkers();
        EnsureOverlay();
        SetVisible(false);
    }

    public void SetData(
        NozzleGeometryData currentGeometry,
        SolverResponse solverResponse,
        ThreeDCFDSampler sampler,
        Bounds importedNozzleBounds,
        Vector3 importedNozzleAxisWorld,
        Vector3 importedNozzleRadialAWorld,
        Vector3 importedNozzleRadialBWorld,
        float importedNozzleAxisExtent,
        float importedNozzleRadialExtent,
        Vector3 currentExhaustOriginLocal,
        Vector3 currentExhaustDirectionLocal,
        float currentExhaustBaseRadius,
        float plumeVisualAxialScale,
        float currentPlumeLengthScale,
        float currentPlumeWidthScale,
        CFDScalarFieldRenderer.ScalarField scalar,
        float minScalar,
        float maxScalar)
    {
        geometry = currentGeometry;
        nozzleSampler = sampler;
        nozzleBounds = importedNozzleBounds;
        nozzleAxisWorld = importedNozzleAxisWorld.sqrMagnitude < 0.0001f ? Vector3.down : importedNozzleAxisWorld.normalized;
        nozzleRadialAWorld = importedNozzleRadialAWorld.sqrMagnitude < 0.0001f ? Vector3.right : importedNozzleRadialAWorld.normalized;
        nozzleRadialBWorld = importedNozzleRadialBWorld.sqrMagnitude < 0.0001f ? Vector3.forward : importedNozzleRadialBWorld.normalized;
        nozzleAxisExtent = Mathf.Max(0.001f, importedNozzleAxisExtent);
        nozzleRadialExtent = Mathf.Max(0.001f, importedNozzleRadialExtent);
        exhaustOriginLocal = currentExhaustOriginLocal;
        exhaustDirectionLocal = currentExhaustDirectionLocal.sqrMagnitude < 0.0001f ? Vector3.down : currentExhaustDirectionLocal.normalized;
        exhaustBaseRadius = Mathf.Max(0.001f, currentExhaustBaseRadius);
        externalPlumeVisualAxialScale = Mathf.Max(0.01f, plumeVisualAxialScale);
        plumeLengthScale = Mathf.Max(0.01f, currentPlumeLengthScale);
        plumeWidthScale = Mathf.Max(0.01f, currentPlumeWidthScale);
        selectedScalar = scalar;
        scalarMin = minScalar;
        scalarMax = Mathf.Approximately(minScalar, maxScalar) ? minScalar + 0.0001f : maxScalar;
        hasData = solverResponse != null &&
            solverResponse.success &&
            solverResponse.points != null &&
            solverResponse.points.Length > 0 &&
            nozzleSampler != null &&
            nozzleSampler.HasData;

        nozzlePhysicalMinX = hasData ? nozzleSampler.MinX : -NozzleMeshUtility.ConvergingLength;
        nozzlePhysicalMaxX = hasData ? nozzleSampler.MaxX : geometry.diffuserLength;
        nozzlePhysicalMaxRadius = CalculateNozzlePhysicalMaxRadius();
        plumeSampler.Build(solverResponse == null ? null : solverResponse.plumePoints);
        plumePhysicalMinX = plumeSampler.HasData ? plumeSampler.MinX : nozzlePhysicalMaxX;
        plumePhysicalMaxX = plumeSampler.HasData ? plumeSampler.MaxX : nozzlePhysicalMaxX;
        plumeDisplayPhysicalMaxX = plumeSampler.HasData
            ? Mathf.Lerp(plumePhysicalMinX, plumePhysicalMaxX, InspectionPlumePhysicalFraction)
            : plumePhysicalMaxX;
        nozzleMeshMinX = NozzleMeshUtility.PhysicalToMeshX(nozzlePhysicalMinX, geometry);
        nozzleMeshMaxX = NozzleMeshUtility.PhysicalToMeshX(nozzlePhysicalMaxX, geometry);
        horizontalPlumeScale = plumeSampler.HasData
            ? InspectionPlumeDisplayLength / Mathf.Max(0.001f, plumeDisplayPhysicalMaxX - plumePhysicalMinX)
            : externalPlumeVisualAxialScale * plumeLengthScale;

        BuildPaths();
        UpdateStageMarkerLayout();
        ApplyReveal();
        UpdateOverlay();
    }

    public void SetScalar(CFDScalarFieldRenderer.ScalarField scalar, float minScalar, float maxScalar)
    {
        selectedScalar = scalar;
        scalarMin = minScalar;
        scalarMax = Mathf.Approximately(minScalar, maxScalar) ? minScalar + 0.0001f : maxScalar;
        RecolorTracers();
        UpdateOverlay();
    }

    public void SetVisible(bool isVisible)
    {
        visible = isVisible;
        gameObject.SetActive(isVisible);
        for (int i = 0; i < tracers.Count; i++)
            tracers[i].enabled = isVisible && hasData;
        for (int i = 0; i < stageLabels.Count; i++)
            stageLabels[i].gameObject.SetActive(false);
        for (int i = 0; i < stageMarkers.Count; i++)
            stageMarkers[i].enabled = false;
        if (overlayRoot != null)
            overlayRoot.SetActive(false);
        if (isVisible)
        {
            ApplyReveal();
            LogVisibilityDiagnosticsOnce();
        }
    }

    public void ResetWalkthrough()
    {
        progress = 0f;
        ApplyReveal();
        UpdateOverlay();
    }

    public void Tick(float deltaTime)
    {
        if (!visible || !hasData)
            return;

        progress = Mathf.Clamp01(progress + deltaTime * 0.09f);
        FaceStageLabelsToCamera();
        ApplyReveal();
        UpdateOverlay();
    }

    public void Clear()
    {
        for (int i = 0; i < tracers.Count; i++)
        {
            if (tracers[i] != null)
                Destroy(tracers[i].gameObject);
        }

        tracers.Clear();
        for (int i = 0; i < stageLabels.Count; i++)
        {
            if (stageLabels[i] != null)
                Destroy(stageLabels[i].gameObject);
        }
        stageLabels.Clear();
        for (int i = 0; i < stageMarkers.Count; i++)
        {
            if (stageMarkers[i] != null)
                Destroy(stageMarkers[i].gameObject);
        }
        stageMarkers.Clear();
        paths.Clear();
        if (overlayRoot != null)
            Destroy(overlayRoot);
        overlayRoot = null;
        if (tracerMaterial != null)
            Destroy(tracerMaterial);
        tracerMaterial = null;
        loggedVisibilityDiagnostics = false;
    }

    private void LogVisibilityDiagnosticsOnce()
    {
        if (loggedVisibilityDiagnostics)
            return;

        loggedVisibilityDiagnostics = true;
        int enabledCount = 0;
        int visiblePointCount = 0;
        LineRenderer firstLine = null;
        for (int i = 0; i < tracers.Count; i++)
        {
            LineRenderer line = tracers[i];
            if (line == null)
                continue;

            if (firstLine == null)
                firstLine = line;
            if (line.enabled && line.gameObject.activeInHierarchy)
                enabledCount++;
            visiblePointCount += line.positionCount;
        }

        string materialName = firstLine == null || firstLine.sharedMaterial == null ? "-" : firstLine.sharedMaterial.name;
        string shaderName = firstLine == null || firstLine.sharedMaterial == null || firstLine.sharedMaterial.shader == null
            ? "-"
            : firstLine.sharedMaterial.shader.name;
        Vector3 firstLocal = Vector3.zero;
        Vector3 firstWorld = Vector3.zero;
        Vector3 lastLocal = Vector3.zero;
        Vector3 lastWorld = Vector3.zero;
        if (firstLine != null && firstLine.positionCount > 0)
        {
            firstLocal = firstLine.GetPosition(0);
            firstWorld = firstLine.useWorldSpace ? firstLocal : firstLine.transform.TransformPoint(firstLocal);
            lastLocal = firstLine.GetPosition(firstLine.positionCount - 1);
            lastWorld = firstLine.useWorldSpace ? lastLocal : firstLine.transform.TransformPoint(lastLocal);
        }

        Debug.Log("[Flow Walkthrough Trace] tracers=" + tracers.Count +
            " | enabled=" + enabledCount +
            " | totalVisiblePoints=" + visiblePointCount +
            " | hasData=" + hasData +
            " | rootLayer=" + gameObject.layer +
            " | firstTracerLayer=" + (firstLine == null ? -1 : firstLine.gameObject.layer) +
            " | parentScale=" + transform.lossyScale +
            " | material=" + materialName +
            " | shader=" + shaderName +
            " | width=" + (firstLine == null ? 0f : firstLine.widthMultiplier).ToString("0.###") +
            " | firstLocal=" + firstLocal +
            " | firstWorld=" + firstWorld +
            " | lastLocal=" + lastLocal +
            " | lastWorld=" + lastWorld);
    }

    private void EnsureTracers()
    {
        while (tracers.Count < TracerCount)
        {
            GameObject tracerObject = new GameObject("FlowWalkthroughTracer_" + (tracers.Count + 1).ToString("00"));
            tracerObject.transform.SetParent(transform, false);
            VisualizationLayerUtility.ApplyLayerRecursively(tracerObject, VisualizationLayerUtility.FlowLayer);
            LineRenderer line = tracerObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = tracerMaterial;
            line.textureMode = LineTextureMode.Stretch;
            line.alignment = LineAlignment.View;
            line.numCornerVertices = 4;
            line.numCapVertices = 5;
            line.widthMultiplier = 0.035f;
            line.enabled = false;
            tracers.Add(line);
        }
    }

    private void EnsureStageMarkers()
    {
        string[] names = { "INLET", "THROAT", "EXPANSION", "EXIT", "PLUME" };
        while (stageLabels.Count < names.Length)
        {
            int index = stageLabels.Count;
            GameObject markerObject = new GameObject("FlowStageMarker_" + names[index]);
            markerObject.transform.SetParent(transform, false);
            VisualizationLayerUtility.ApplyLayerRecursively(markerObject, VisualizationLayerUtility.FlowLayer);
            LineRenderer marker = markerObject.AddComponent<LineRenderer>();
            marker.useWorldSpace = false;
            marker.sharedMaterial = tracerMaterial;
            marker.positionCount = 2;
            marker.widthMultiplier = 0.02f;
            marker.numCapVertices = 3;
            marker.enabled = false;
            stageMarkers.Add(marker);

            GameObject labelObject = new GameObject("FlowStageLabel_" + names[index], typeof(TextMeshPro));
            labelObject.transform.SetParent(transform, false);
            VisualizationLayerUtility.ApplyLayerRecursively(labelObject, VisualizationLayerUtility.FlowLayer);
            TMP_Text label = labelObject.GetComponent<TMP_Text>();
            label.text = names[index];
            label.fontSize = 0.32f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = new Color(0.56f, 0.88f, 1f, 0.55f);
            label.raycastTarget = false;
            stageLabels.Add(label);
        }
    }

    private void EnsureMaterial()
    {
        if (tracerMaterial != null)
            return;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Unlit/Color");
        tracerMaterial = new Material(shader) { name = "FlowTracerWalkthroughMaterial" };
        tracerMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 80;
    }

    private void EnsureOverlay()
    {
        if (overlayRoot != null || overlayParent == null)
            return;

        overlayRoot = new GameObject("NozzleInspectionWalkthroughOverlay", typeof(RectTransform), typeof(Image));
        overlayRoot.transform.SetParent(overlayParent, false);
        RectTransform rect = overlayRoot.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(16f, -16f);
        rect.sizeDelta = new Vector2(330f, 158f);
        Image image = overlayRoot.GetComponent<Image>();
        image.color = new Color(0.01f, 0.03f, 0.05f, 0.78f);
        image.raycastTarget = false;
        LayoutElement overlayLayout = overlayRoot.AddComponent<LayoutElement>();
        overlayLayout.ignoreLayout = true;

        VerticalLayoutGroup layout = overlayRoot.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 10, 10);
        layout.spacing = 4;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        stageText = CreateOverlayText("Current Stage: INLET", 13, FontStyles.Bold, new Color(0.36f, 0.9f, 1f, 1f), 24f);
        valuesText = CreateOverlayText("Mach - | Pressure - | Temperature - | Velocity -", 11, FontStyles.Normal, Color.white, 62f);
        explanationText = CreateOverlayText("Flow enters the converging section.", 11, FontStyles.Normal, new Color(0.78f, 0.9f, 1f, 1f), 44f);
        overlayRoot.SetActive(false);
    }

    private TMP_Text CreateOverlayText(string value, int size, FontStyles style, Color color, float height)
    {
        GameObject textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(overlayRoot.transform, false);
        TMP_Text text = textObject.GetComponent<TMP_Text>();
        text.text = value;
        text.fontSize = size;
        text.fontStyle = style;
        text.color = color;
        text.alignment = TextAlignmentOptions.Left;
        text.raycastTarget = false;
        LayoutElement layout = textObject.AddComponent<LayoutElement>();
        layout.preferredHeight = height;
        return text;
    }

    private void BuildPaths()
    {
        paths.Clear();
        if (!hasData)
        {
            for (int i = 0; i < tracers.Count; i++)
                tracers[i].enabled = false;
            return;
        }

        float[] radiusFractions =
        {
            0.06f, 0.18f, 0.30f,
            0.42f, 0.54f, 0.66f
        };

        for (int i = 0; i < TracerCount; i++)
        {
            float angle = Mathf.PI * 2f * i / TracerCount;
            float radiusFraction = radiusFractions[i % radiusFractions.Length];
            TracerPath path = BuildPath(radiusFraction, angle);
            paths.Add(path);
            LineRenderer line = tracers[i];
            line.positionCount = 0;
            line.widthMultiplier = Mathf.Lerp(0.026f, 0.045f, 1f - Mathf.Clamp01(radiusFraction));
            line.colorGradient = BuildLineGradient(path);
            line.enabled = visible && hasData;
        }
    }

    private TracerPath BuildPath(float startRadiusFraction, float angle)
    {
        TracerPath path = new TracerPath
        {
            points = new Vector3[SamplesPerTracer],
            scalars = new float[SamplesPerTracer],
            samples = new ThreeDCFDSample[SamplesPerTracer],
            revealT = new float[SamplesPerTracer]
        };

        float radiusFraction = Mathf.Clamp01(startRadiusFraction);
        int nozzleSamples = SamplesPerTracer;

        for (int i = 0; i < nozzleSamples; i++)
        {
            float t = nozzleSamples <= 1 ? 0f : (float)i / (nozzleSamples - 1);
            float physicalX = Mathf.Lerp(nozzlePhysicalMinX, nozzlePhysicalMaxX, t);
            float wallRadius = Mathf.Max(0.001f, NozzleMeshUtility.GetPhysicalRadius(physicalX, geometry));
            ThreeDCFDSample sample;
            if (nozzleSampler.TrySample(physicalX, wallRadius * radiusFraction, out sample))
            {
                float drift = Mathf.Clamp(sample.velocityY / Mathf.Max(1f, Mathf.Abs(sample.velocityX)), -0.018f, 0.018f);
                radiusFraction = Mathf.Clamp(radiusFraction + drift, 0.01f, 0.88f);
            }
            else
            {
                sample = default;
            }

            path.points[i] = MapNozzlePoint(physicalX, radiusFraction, angle);
            path.samples[i] = sample;
            path.scalars[i] = sample.GetScalar(selectedScalar);
        }

        CacheRevealTimes(path);
        return path;
    }

    private void CacheRevealTimes(TracerPath path)
    {
        if (path == null || path.revealT == null || path.samples == null || path.revealT.Length == 0)
            return;

        path.revealT[0] = 0f;
        float cumulative = 0f;
        for (int i = 1; i < path.revealT.Length; i++)
        {
            float segmentLength = Vector3.Distance(path.points[i - 1], path.points[i]);
            float axialVelocity = Mathf.Abs(path.samples[i].velocityX);
            if (axialVelocity <= 0.001f)
                axialVelocity = Mathf.Max(1f, path.samples[i].speed);
            cumulative += segmentLength / Mathf.Max(1f, axialVelocity);
            path.revealT[i] = cumulative;
        }

        if (cumulative <= 0.0001f)
        {
            for (int i = 0; i < path.revealT.Length; i++)
                path.revealT[i] = path.revealT.Length <= 1 ? 1f : (float)i / (path.revealT.Length - 1);
            return;
        }

        for (int i = 0; i < path.revealT.Length; i++)
            path.revealT[i] = Mathf.Clamp01(path.revealT[i] / cumulative);
    }

    private Vector3 MapNozzlePoint(float physicalX, float radiusFraction, float angle)
    {
        float wallRadius = Mathf.Max(0.001f, NozzleMeshUtility.GetPhysicalRadius(physicalX, geometry));
        float axialT = Mathf.InverseLerp(nozzlePhysicalMinX, nozzlePhysicalMaxX, physicalX);
        float axialOffset = Mathf.Lerp(-nozzleAxisExtent, nozzleAxisExtent, axialT);
        float normalizedWallRadius = Mathf.Clamp01(wallRadius / Mathf.Max(0.001f, nozzlePhysicalMaxRadius));
        float displayRadius = nozzleRadialExtent *
            normalizedWallRadius *
            Mathf.Clamp01(radiusFraction) *
            ImportedNozzleInteriorRadiusScale;
        Vector3 radialDirection =
            Mathf.Cos(angle) * nozzleRadialAWorld +
            Mathf.Sin(angle) * nozzleRadialBWorld;
        if (radialDirection.sqrMagnitude < 0.0001f)
            radialDirection = Vector3.right;

        return nozzleBounds.center +
            nozzleAxisWorld * axialOffset +
            radialDirection.normalized * displayRadius;
    }

    private float CalculateNozzlePhysicalMaxRadius()
    {
        float maxRadius = 0.001f;
        const int sampleCount = 48;
        for (int i = 0; i < sampleCount; i++)
        {
            float t = sampleCount <= 1 ? 0f : (float)i / (sampleCount - 1);
            float physicalX = Mathf.Lerp(nozzlePhysicalMinX, nozzlePhysicalMaxX, t);
            maxRadius = Mathf.Max(maxRadius, NozzleMeshUtility.GetPhysicalRadius(physicalX, geometry));
        }

        return maxRadius;
    }

    private Vector3 MapPlumePoint(float physicalX, float radiusFraction, float angle)
    {
        float displayDownstream = Mathf.Max(0f, physicalX - plumePhysicalMinX) * horizontalPlumeScale;
        float physicalRadius = plumeSampler.GetRadiusAtX(physicalX) * Mathf.Clamp01(radiusFraction);
        float displayRadius = GetDisplayPlumeRadius(physicalRadius);
        return new Vector3(
            Mathf.Cos(angle) * displayRadius * RadialDisplayScale,
            -(nozzleMeshMaxX + displayDownstream),
            Mathf.Sin(angle) * displayRadius * RadialDisplayScale);
    }

    private float GetDisplayPlumeRadius(float physicalRadius)
    {
        if (!plumeSampler.HasData || plumeSampler.MaxRadius <= 0f)
            return physicalRadius;

        float visualLength = Mathf.Max(0.001f, (plumeDisplayPhysicalMaxX - plumePhysicalMinX) * horizontalPlumeScale);
        float maxDisplayRadius = Mathf.Max(exhaustBaseRadius * 1.45f, visualLength * 0.24f);
        float radiusT = Mathf.Clamp01(physicalRadius / plumeSampler.MaxRadius);
        return Mathf.Max(exhaustBaseRadius * 0.18f, maxDisplayRadius * Mathf.Sqrt(radiusT) * plumeWidthScale);
    }

    private Gradient BuildLineGradient(TracerPath path)
    {
        Gradient gradient = new Gradient();
        int keyCount = Mathf.Min(GradientKeyLimit, path.scalars.Length);
        GradientColorKey[] colorKeys = new GradientColorKey[keyCount];
        GradientAlphaKey[] alphaKeys = new GradientAlphaKey[keyCount];
        for (int i = 0; i < keyCount; i++)
        {
            float t = keyCount <= 1 ? 0f : (float)i / (keyCount - 1);
            int sampleIndex = Mathf.Clamp(Mathf.RoundToInt(t * (path.scalars.Length - 1)), 0, path.scalars.Length - 1);
            Color color = CFDColorMap.Evaluate(path.scalars[sampleIndex], scalarMin, scalarMax, colorMap);
            colorKeys[i] = new GradientColorKey(color, t);
            alphaKeys[i] = new GradientAlphaKey(Mathf.Lerp(0.78f, 1f, 1f - t * 0.35f), t);
        }

        gradient.SetKeys(colorKeys, alphaKeys);
        return gradient;
    }

    private void RecolorTracers()
    {
        for (int i = 0; i < paths.Count && i < tracers.Count; i++)
        {
            TracerPath path = paths[i];
            if (path == null || path.samples == null)
                continue;

            for (int sampleIndex = 0; sampleIndex < path.samples.Length; sampleIndex++)
                path.scalars[sampleIndex] = path.samples[sampleIndex].GetScalar(selectedScalar);

            tracers[i].colorGradient = BuildLineGradient(path);
        }
    }

    private void ApplyReveal()
    {
        if (!hasData || !visible)
            return;

        UpdateStageMarkerVisuals();
        for (int i = 0; i < tracers.Count && i < paths.Count; i++)
        {
            LineRenderer line = tracers[i];
            TracerPath path = paths[i];
            int visibleSamples = GetVisibleSampleCount(path);
            line.positionCount = visibleSamples;
            for (int pointIndex = 0; pointIndex < visibleSamples; pointIndex++)
                line.SetPosition(pointIndex, path.points[pointIndex]);
        }
    }

    private void UpdateStageMarkerLayout()
    {
        HideStageVisuals();
    }

    private void UpdateStageMarkerVisuals()
    {
        HideStageVisuals();
    }

    private void HideStageVisuals()
    {
        for (int i = 0; i < stageLabels.Count; i++)
        {
            if (stageLabels[i] != null)
                stageLabels[i].gameObject.SetActive(false);
        }

        for (int i = 0; i < stageMarkers.Count; i++)
        {
            if (stageMarkers[i] != null)
                stageMarkers[i].enabled = false;
        }
    }

    private static Gradient CreateSolidGradient(Color color)
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(color.a, 1f) });
        return gradient;
    }

    private void FaceStageLabelsToCamera()
    {
        if (renderCamera == null)
            return;

        for (int i = 0; i < stageLabels.Count; i++)
        {
            if (stageLabels[i] == null)
                continue;

            stageLabels[i].transform.rotation = renderCamera.transform.rotation;
        }
    }

    private int GetVisibleSampleCount(TracerPath path)
    {
        if (path == null || path.revealT == null || path.revealT.Length == 0)
            return 0;

        int count = 0;
        for (int i = 0; i < path.revealT.Length; i++)
        {
            if (path.revealT[i] > progress)
                break;
            count++;
        }

        return Mathf.Clamp(count, 2, path.revealT.Length);
    }

    private void UpdateOverlay()
    {
        if (overlayRoot != null)
            overlayRoot.SetActive(false);
    }

    private string GetCurrentStage()
    {
        if (progress < 0.25f)
            return "INLET";
        if (progress < 0.42f)
            return "THROAT";
        if (progress < 0.76f)
            return "EXPANSION";
        if (progress < 0.88f)
            return "EXIT";
        return "PLUME";
    }

    private string GetStageExplanation(string stage)
    {
        switch (stage)
        {
            case "THROAT":
                return "Flow approaches sonic conditions near the minimum area.";
            case "EXPANSION":
                return "Gas expands and accelerates through the divergent section.";
            case "EXIT":
                return "The high-speed jet leaves the nozzle and interacts with the ambient flow.";
            case "PLUME":
                return "The high-speed jet leaves the nozzle and interacts with the ambient flow.";
            case "INLET":
            default:
                return "Flow enters the converging section.";
        }
    }

    private ThreeDCFDSample SampleCurrentWalkthroughValues()
    {
        float physicalX;
        float radiusFraction = 0.08f;
        bool samplePlume = false;
        if (progress < 0.25f)
            physicalX = Mathf.Lerp(nozzlePhysicalMinX, 0f, Mathf.InverseLerp(0f, 0.25f, progress));
        else if (progress < 0.42f)
            physicalX = 0f;
        else if (progress < 0.76f)
            physicalX = Mathf.Lerp(0f, nozzlePhysicalMaxX, Mathf.InverseLerp(0.42f, 0.76f, progress));
        else if (progress < 0.88f)
        {
            physicalX = nozzlePhysicalMaxX;
            radiusFraction = 0f;
        }
        else if (plumeSampler.HasData)
        {
            physicalX = Mathf.Lerp(plumePhysicalMinX, plumeDisplayPhysicalMaxX, Mathf.InverseLerp(0.88f, 1f, progress) * 0.35f);
            radiusFraction = 0.05f;
            samplePlume = true;
        }
        else
        {
            physicalX = nozzlePhysicalMaxX;
            radiusFraction = 0f;
        }

        ThreeDCFDSample sample;
        if (samplePlume && plumeSampler.HasData)
        {
            float plumeRadius = plumeSampler.GetRadiusAtX(physicalX) * radiusFraction;
            if (plumeSampler.TrySample(physicalX, plumeRadius, out sample))
                return sample;
        }

        float wallRadius = Mathf.Max(0.001f, NozzleMeshUtility.GetPhysicalRadius(physicalX, geometry));
        if (nozzleSampler != null && nozzleSampler.TrySample(physicalX, wallRadius * radiusFraction, out sample))
            return sample;

        return default;
    }

    private static ThreeDCFDSample ToSample(SolverPoint point)
    {
        return new ThreeDCFDSample
        {
            mach = point.mach,
            pressure = point.pressure,
            temperature = point.temperature,
            density = point.density,
            velocityX = point.velocityX,
            velocityY = point.velocityY,
            speed = CFDColorMap.ResolveSpeed(point)
        };
    }

    private static ThreeDCFDSample LerpSample(ThreeDCFDSample a, ThreeDCFDSample b, float t)
    {
        return new ThreeDCFDSample
        {
            mach = Mathf.Lerp(a.mach, b.mach, t),
            pressure = Mathf.Lerp(a.pressure, b.pressure, t),
            temperature = Mathf.Lerp(a.temperature, b.temperature, t),
            density = Mathf.Lerp(a.density, b.density, t),
            velocityX = Mathf.Lerp(a.velocityX, b.velocityX, t),
            velocityY = Mathf.Lerp(a.velocityY, b.velocityY, t),
            speed = Mathf.Lerp(a.speed, b.speed, t)
        };
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
