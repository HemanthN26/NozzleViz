using TMPro;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class FlowView : MonoBehaviour
{
    private static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
    private const string RocketAssetPath = "Assets/Prefabs/Flow/CEEFlowRocket.prefab";
    private const string RawRocketModelPath = "Assets/Models/Rocket/CEEFlowRocket.fbx";
    private const bool RocketVisibilityOnlyMode = false;
    private const bool VerboseFlowTrace = false;
    private const float FlowRocketFixedRollDegrees = 0f;
    private const float NozzleInspectionAxialDisplayScale = 0.33f;
    private static readonly Quaternion NozzleInspectionDisplayRotation = Quaternion.identity;
    private const float NozzleInspectionPresentationRotationDegrees = -90f;
    private const float NozzleInspectionRadialDisplayScale = 2.8f;
    private const float NozzleInspectionPlumeDisplayFraction = 0.28f;
    private const float NozzleInspectionPlumeDisplayLength = 18f;
    private static readonly Color NozzleInspectionShellColor = new Color(0.34f, 0.46f, 0.52f, 1f);
    private static readonly Color FlowNozzleOverviewColor = new Color(0.18f, 0.19f, 0.2f, 1f);
    private static readonly Color FlowNozzleInspectionColor = new Color(0.105f, 0.15f, 0.19f, 0.70f);
    private const float FlowNozzleOverviewMetallic = 0.55f;
    private const float FlowNozzleOverviewSmoothness = 0.28f;
    private const float FlowNozzleInspectionMetallic = 0.16f;
    private const float FlowNozzleInspectionSmoothness = 0.64f;
    private const int InternalInspectionParticleCount = 168;
    private const int InternalInspectionLaneCount = 7;
    private const int InternalScalarFieldAxialSections = 48;
    private const int InternalScalarFieldRadialSections = 11;
    private const int PlumeMeshAxialSections = 64;
    private const int PlumeMeshRadialSegments = 32;
    private const int PlumeEnvelopeRadialSamples = 28;
    private static readonly float[] FlowSpeedMultipliers = { 0.1f, 0.25f, 0.5f, 1f };

    [SerializeField] private GameObject rocketPrefab;
    [SerializeField] private int renderTextureWidth = 1280;
    [SerializeField] private int renderTextureHeight = 720;
    [SerializeField] private int particleCount = InternalInspectionParticleCount;
    [SerializeField] private int plumeParticleCount = 5200;
    [SerializeField] private int plumeCoreParticleCount = 3400;
    [SerializeField] private float animationSpeed = 1f;
    [SerializeField] private float visualizationSpeedMultiplier = 1f;
    [SerializeField] private float externalPlumeVisualAxialScale = 0.28f;
    [SerializeField] private Gradient colorMap = CFDColorMap.CreateDefault();

    private enum FlowViewState
    {
        EngineOverview,
        NozzleInspection
    }

    private RawImage renderImage;
    private RectTransform flowViewport;
    private TMP_Text statusText;
    private TMP_Text titleText;
    private TMP_Text hintText;
    private TMP_Text speedText;
    private RenderTexture renderTexture;
    private Camera renderCamera;
    private Transform sceneRoot;
    private Transform inspectionSceneRoot;
    private Transform inspectionDisplayRoot;
    private Transform cameraPivot;
    private ThreeDNozzleCameraController cameraController;
    private ThreeDNozzleRenderer nozzleRenderer;
    private ParticleSystem particleSystem;
    private ParticleSystemRenderer particleRenderer;
    private ParticleSystem plumeParticleSystem;
    private ParticleSystemRenderer plumeParticleRenderer;
    private ParticleSystem plumeCoreParticleSystem;
    private ParticleSystemRenderer plumeCoreParticleRenderer;
    private ParticleSystem.Particle[] particles;
    private ParticleSystem.Particle[] plumeParticles;
    private ParticleSystem.Particle[] plumeCoreParticles;
    private ParticleSeed[] seeds;
    private ParticleSeed[] plumeSeeds;
    private ParticleSeed[] plumeCoreSeeds;
    private SolverResponse latestResponse;
    private NozzleGeometryData latestGeometry;
    private CFDScalarFieldRenderer.ScalarField selectedScalar = CFDScalarFieldRenderer.ScalarField.Mach;
    private float cachedScalarMin;
    private float cachedScalarMax = 1f;
    private float cachedVelocityMin;
    private float cachedVelocityMax = 1f;
    private ThreeDCFDSampler cfdSampler;
    private FlowPlumeSampler plumeSampler;
    private FlowTracerWalkthroughRenderer tracerWalkthrough;
    private bool initialized;
    private bool isPlaying = true;
    private int flowSpeedIndex = 3;
    private Material particleMaterial;
    private Material plumeMaterial;
    private Material plumeCoreMaterial;
    private Material plumeMeshCoreMaterial;
    private Material plumeMeshMainMaterial;
    private Material plumeMeshHaloMaterial;
    private Texture2D plumeSoftTexture;
    private Transform plumeMeshRoot;
    private MeshFilter plumeMeshCoreFilter;
    private MeshRenderer plumeMeshCoreRenderer;
    private MeshFilter plumeMeshMainFilter;
    private MeshRenderer plumeMeshMainRenderer;
    private MeshFilter plumeMeshHaloFilter;
    private MeshRenderer plumeMeshHaloRenderer;
    private Transform internalScalarFieldRoot;
    private MeshFilter internalScalarFieldFilter;
    private MeshRenderer internalScalarFieldRenderer;
    private Material internalScalarFieldMaterial;
    private Material engineMaterial;
    private Material nozzleFlowMaterial;
    private Material rocketBodyMaterial;
    private Material rocketNoseMaterial;
    private Material rocketEngineMaterial;
    private Material rocketNozzleMaterial;
    private Material rocketFinMaterial;
    private GameObject rocketInstance;
    private Transform rocketNose;
    private Transform rocketNozzle;
    private Transform rocketExhaustPlaceholder;
    private Collider[] rocketNozzleColliders;
    private Light flowKeyLight;
    private Light flowFillLight;
    private Light inspectionKeyLight;
    private Light inspectionFillLight;
    private Light inspectionRimLight;
    private Bounds rocketBounds;
    private Bounds importedNozzleBounds;
    private Vector3 exhaustOriginLocal = Vector3.zero;
    private Vector3 exhaustDirectionLocal = Vector3.down;
    private Vector3 exhaustOutletWorld = Vector3.zero;
    private Vector3 firstPlumeParticleWorld = Vector3.zero;
    private float outletToFirstPlumeParticleDistance;
    private float firstPlumeSampleX;
    private int lastOutletVerticesInspected;
    private int lastOutletLipVerticesSelected;
    private float lastOutletMaxProjection;
    private Vector3 importedNozzleAxisWorld = Vector3.down;
    private Vector3 importedNozzleRadialAWorld = Vector3.right;
    private Vector3 importedNozzleRadialBWorld = Vector3.forward;
    private float importedNozzleAxisExtent = 1f;
    private float importedNozzleRadialExtent = 0.5f;
    private float exhaustBaseRadius = 0.75f;
    private float cachedExitSpeedT = 0.5f;
    private float cachedExitMach;
    private float cachedExitPressure;
    private float cachedExitTemperature;
    private float cachedExitVelocity;
    private float plumeLengthScale = 1f;
    private float plumeWidthScale = 1f;
    private float plumeSpeedScale = 1f;
    private float cachedPlumeScalarMin;
    private float cachedPlumeScalarMax = 1f;
    private float cachedPlumeVelocityMin;
    private float cachedPlumeVelocityMax = 1f;
    private float cachedPlumeRadialVelocityMax = 1f;
    private float cachedPlumeTemperatureMin;
    private float cachedPlumeTemperatureMax = 1f;
    private float cachedPlumeVisualAxialRange;
    private float cachedPlumeVisualRadialRange;
    private bool hasValidResponse;
    private bool isFlowPageActive;
    private bool particleShaderSupported;
    private bool ownsSceneRoot;
    private bool ownsInspectionSceneRoot;
    private bool useNaturalExhaustColors = true;
    private FlowViewState currentState = FlowViewState.EngineOverview;
    private Transform engineBodyRoot;
    private Button backButton;
    private Button machButton;
    private Button pressureButton;
    private Button temperatureButton;
    private Button velocityButton;
    private bool cameraTransitionActive;
    private float cameraTransitionT;
    private Vector3 cameraStartPosition;
    private Quaternion cameraStartRotation;
    private Vector3 cameraTargetPosition;
    private Quaternion cameraTargetRotation;
    private bool hoverInside;
    private bool loggedMissingNozzleOpacityProperty;
    private bool loggedRocketCfdInitialized;
    private bool loggedRocketDiagnostics;
    private bool loggedRocketCameraDiagnostics;
    private bool loggedRocketReadiness;
    private bool loggedFlowVisibilityCheck;
    private bool loggedFlowPlumeCheck;
    private bool loggedV2PlumeDiagnostics;
    private bool loggedV2PlumeRenderDiagnostics;
    private bool loggedFlowExhaustMap;
    private bool loggedFlowExhaustOrigin;
    private bool loggedFlowParticleLive;
    private bool loggedContinuousPlumeMeshDiagnostics;
    private bool loggedImportedNozzleInspection;
    private bool loggedInternalInspectionVisualization;
    private bool loggedRocketOrientation;
    private GameObject diagnosticCube;
    private bool rocketVisibleReady;
    private Vector3 detectedRocketAxis = Vector3.right;
    private Quaternion appliedRocketRotation = Quaternion.identity;
    private Vector3 lastRocketCameraPosition = Vector3.zero;
    private Bounds lastRocketFrameBounds = new Bounds(Vector3.zero, Vector3.zero);
    private float lastExhaustSideMargin;
    private bool loggedInspectionDiagnostics;
    private float inspectionStageProgress;
    private RectTransform inspectionOverlayRoot;
    private TMP_Text[] inspectionStageTexts;
    private TMP_Text inspectionValuesText;
    private TMP_Text inspectionExplanationText;
    private readonly System.Text.StringBuilder hoverBuilder = new System.Text.StringBuilder(192);

    private struct ParticleSeed
    {
        public float physicalX;
        public float radiusT;
        public float angle;
        public float swirl;
    }

    private struct FlowPlumeSample
    {
        public float mach;
        public float pressure;
        public float temperature;
        public float density;
        public float velocityX;
        public float velocityY;
        public float speed;

        public float GetScalar(CFDScalarFieldRenderer.ScalarField scalar)
        {
            switch (scalar)
            {
                case CFDScalarFieldRenderer.ScalarField.Pressure:
                    return pressure;
                case CFDScalarFieldRenderer.ScalarField.Temperature:
                    return temperature;
                case CFDScalarFieldRenderer.ScalarField.Velocity:
                    return speed;
                case CFDScalarFieldRenderer.ScalarField.Density:
                    return density;
                case CFDScalarFieldRenderer.ScalarField.Mach:
                default:
                    return mach;
            }
        }
    }

    private struct ContinuousPlumeLayerStats
    {
        public string name;
        public float firstX;
        public float lastX;
        public float radius0;
        public float radius25;
        public float radius50;
        public float radius75;
        public float radiusFinal;
        public float maxRadius;
        public Vector3 localPosition;
        public Vector3 worldPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
        public Vector3 parentLossyScale;
        public Bounds localBounds;
        public Bounds worldBounds;
    }

    private sealed class FlowPlumeSampler
    {
        private sealed class XStation
        {
            public float x;
            public float maxRadius;
            public readonly List<SolverPoint> points = new List<SolverPoint>();
            public float[] radii;
            public FlowPlumeSample[] samples;
        }

        private const float StationTolerance = 0.0001f;
        private readonly List<XStation> stations = new List<XStation>();

        public bool HasData { get; private set; }
        public int PointCount { get; private set; }
        public int AxialSampleCount => stations.Count;
        public float MinX { get; private set; }
        public float MaxX { get; private set; }
        public float MinRadius { get; private set; }
        public float MaxRadius { get; private set; }

        public bool Build(SolverPoint[] points)
        {
            stations.Clear();
            HasData = false;
            PointCount = 0;
            MinX = 0f;
            MaxX = 0f;
            MinRadius = 0f;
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
            PointCount = sorted.Count;

            for (int i = 0; i < sorted.Count; i++)
            {
                SolverPoint point = sorted[i];
                if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
                {
                    XStation station = new XStation { x = point.x };
                    station.points.Add(point);
                    stations.Add(station);
                    continue;
                }

                stations[stations.Count - 1].points.Add(point);
            }

            MinX = stations[0].x;
            MaxX = stations[stations.Count - 1].x;

            for (int i = 0; i < stations.Count; i++)
                CacheStation(stations[i]);

            HasData = stations.Count > 0 && MaxX > MinX && MaxRadius > 0f;
            return HasData;
        }

        public bool TrySample(float x, float radius, out FlowPlumeSample sample)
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
                XStation left = stations[i];
                XStation right = stations[i + 1];
                if (clampedX < left.x || clampedX > right.x)
                    continue;

                FlowPlumeSample leftSample;
                FlowPlumeSample rightSample;
                if (!TrySampleStation(left, radius, out leftSample) ||
                    !TrySampleStation(right, radius, out rightSample))
                {
                    return false;
                }

                sample = LerpSample(leftSample, rightSample, Mathf.InverseLerp(left.x, right.x, clampedX));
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
                XStation left = stations[i];
                XStation right = stations[i + 1];
                if (clampedX < left.x || clampedX > right.x)
                    continue;

                return Mathf.Lerp(left.maxRadius, right.maxRadius, Mathf.InverseLerp(left.x, right.x, clampedX));
            }

            return stations[last].maxRadius;
        }

        private static int CompareByXThenRadius(SolverPoint a, SolverPoint b)
        {
            int xCompare = a.x.CompareTo(b.x);
            return xCompare != 0 ? xCompare : Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
        }

        private void CacheStation(XStation station)
        {
            station.points.Sort((a, b) => Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y)));
            station.radii = new float[station.points.Count];
            station.samples = new FlowPlumeSample[station.points.Count];

            for (int i = 0; i < station.points.Count; i++)
            {
                SolverPoint point = station.points[i];
                float radius = Mathf.Abs(point.y);
                station.radii[i] = radius;
                station.samples[i] = ToSample(point);
                station.maxRadius = Mathf.Max(station.maxRadius, radius);
                if (PointCount == station.points.Count && i == 0)
                    MinRadius = radius;
                else
                    MinRadius = Mathf.Min(MinRadius, radius);
                MaxRadius = Mathf.Max(MaxRadius, radius);
            }
        }

        private static bool TrySampleStation(XStation station, float radius, out FlowPlumeSample sample)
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

                sample = LerpSample(
                    station.samples[i],
                    station.samples[i + 1],
                    Mathf.InverseLerp(station.radii[i], station.radii[i + 1], clampedRadius));
                return true;
            }

            sample = station.samples[last];
            return true;
        }

        private static FlowPlumeSample ToSample(SolverPoint point)
        {
            return new FlowPlumeSample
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

        private static FlowPlumeSample LerpSample(FlowPlumeSample a, FlowPlumeSample b, float t)
        {
            return new FlowPlumeSample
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

    private void Awake()
    {
        LogFlowTrace("Awake");
    }

    private void OnEnable()
    {
        LogFlowTrace("OnEnable");
    }

    private void Start()
    {
        LogFlowTrace("Start");
    }

    private void OnDisable()
    {
        LogFlowTrace("OnDisable");
    }

    public void Initialize(Transform unusedWorldParent)
    {
        LogFlowTrace("Initialize", true);
        EnsureInitialized();
        SetPageActive(false);
    }

    public void SetRocketPrefab(GameObject prefab)
    {
        if (prefab == null || rocketPrefab != null)
            return;

        rocketPrefab = prefab;
    }

    public void Refresh(NozzleGeometryData geometry, SolverResponse response)
    {
        LogFlowTrace("Refresh/SetSolverResponse equivalent", true);
        EnsureInitialized();
        latestGeometry = geometry;
        latestResponse = response;
        hasValidResponse = response != null && response.success && response.points != null && response.points.Length > 0;
        loggedFlowPlumeCheck = false;
        loggedV2PlumeDiagnostics = false;
        loggedV2PlumeRenderDiagnostics = false;
        loggedFlowExhaustMap = false;
        loggedFlowExhaustOrigin = false;
        loggedFlowParticleLive = false;
        loggedImportedNozzleInspection = false;
        loggedInternalInspectionVisualization = false;

        try
        {
            Debug.Log("[Flow] Camera activation requested from Refresh");
            if (nozzleRenderer != null)
                nozzleRenderer.gameObject.SetActive(false);
            if (cfdSampler == null)
                cfdSampler = new ThreeDCFDSampler();
            cfdSampler.Build(response);
        if (plumeSampler == null)
            plumeSampler = new FlowPlumeSampler();
        plumeSampler.Build(response == null ? null : response.plumePoints);
        firstPlumeSampleX = plumeSampler.HasData ? plumeSampler.MinX : latestGeometry.diffuserLength;
        CacheScalarRanges(response);
            CachePlumeScalarRanges();
            EnsureRocketVisibleRuntimeState();
            CacheRocketBoundsAndExhaustOrigin();
            CacheExhaustMapping();
            ConfigureTracerWalkthrough();
            BuildInternalScalarField();
            LogV2PlumeDiagnostics();
            StopInternalParticles();
            ResetPlumeParticles();
            BuildContinuousPlumeMeshes();
            if (!loggedRocketCfdInitialized)
            {
                Debug.Log("[Flow Rocket] CFD exhaust initialized");
                loggedRocketCfdInitialized = true;
            }
            if (RocketVisibilityOnlyMode)
                FrameRocketOnlyCamera();
            else
                UpdateFlowStateVisuals(false);
            if (isFlowPageActive)
                SetPageActive(true);
            else
                SetFlowCameraActive(false);
        }
        catch (System.Exception exception)
        {
            Debug.LogError("Flow visualization unavailable. " + exception.Message);
        }
    }

    public void SetVisible(bool isVisible)
    {
        LogFlowTrace("SetVisible(" + isVisible + ")", true);
        gameObject.SetActive(isVisible);
        SetPageActive(isVisible);
    }

    public void SetPageActive(bool active)
    {
        LogFlowTrace("SetPageActive(" + active + ")", true);
        EnsureInitialized();
        isFlowPageActive = active;
        if (gameObject.activeSelf != active)
            gameObject.SetActive(active);

        if (!active)
        {
            SetFlowCameraActive(false);
            StopAndClearParticles();
            if (tracerWalkthrough != null)
                tracerWalkthrough.SetVisible(false);
            if (particleRenderer != null)
                particleRenderer.enabled = false;
            if (sceneRoot != null)
                sceneRoot.gameObject.SetActive(false);
            if (inspectionSceneRoot != null)
                inspectionSceneRoot.gameObject.SetActive(false);
            return;
        }

        Debug.Log("[Flow] Camera activation requested from SetPageActive");
        EnsureRenderTexture();

        if (sceneRoot != null)
        {
            sceneRoot.gameObject.SetActive(true);
            RefreshRocketReadiness("SetPageActive");
            if (VerboseFlowTrace)
            {
                Debug.Log("[FLOW TRACE] FlowSceneRoot.SetActive(true)\n" + GetFlowState("SetPageActive") +
                    "\nFlowSceneRoot ID: " + sceneRoot.gameObject.GetInstanceID() +
                    "\nFlowSceneRoot active: " + sceneRoot.gameObject.activeSelf + "/" + sceneRoot.gameObject.activeInHierarchy +
                    "\n" + System.Environment.StackTrace);
            }
            Debug.Log("[Flow] FlowSceneRoot active");
        }

        EnsureRocketVisibleRuntimeState();
        if (inspectionSceneRoot != null)
            inspectionSceneRoot.gameObject.SetActive(currentState == FlowViewState.NozzleInspection && hasValidResponse);

        if (RocketVisibilityOnlyMode)
        {
            StopInternalParticles();
            FrameRocketOnlyCamera();
            SetFlowCameraActive(true);
            if (!hasValidResponse)
            {
                StopAndClearParticles();
                ShowStatus("No simulation result available.");
                LogFlowVisibilityCheck();
                return;
            }

            ShowStatus(string.Empty);
            if (plumeParticles == null)
                ResetPlumeParticles();
            EnsureExternalPlumeParticlesLive();
            if (isPlaying)
                PlayPlumeParticles();
            LogFlowVisibilityCheck();
            LogFlowPlumeCheck();
            return;
        }

        if (!hasValidResponse)
        {
            SetFlowCameraActive(false);
            StopAndClearParticles();
            if (tracerWalkthrough != null)
                tracerWalkthrough.SetVisible(false);
            ShowStatus("No simulation result available.");
            return;
        }

        ShowStatus(string.Empty);

        SetFlowCameraActive(true);

        if (particleRenderer != null)
        {
            particleRenderer.enabled = false;
        }

        if (isPlaying)
        {
            EnsureExternalPlumeParticlesLive();
            PlayPlumeParticles();
        }
        UpdateFlowStateVisuals(false);
        LogFlowFinalCheck();
    }

    private void Update()
    {
        if (!isFlowPageActive || !gameObject.activeSelf || !hasValidResponse)
            return;

        UpdateCameraTransition();
        UpdateClickToInspect();
        UpdateHoverInspection();

        if (!isPlaying)
            return;

        float dt = Time.deltaTime * animationSpeed * visualizationSpeedMultiplier;
        if (currentState == FlowViewState.NozzleInspection)
        {
            inspectionStageProgress = Mathf.Repeat(inspectionStageProgress + dt * 0.055f, 1f);
            if (particles != null)
            {
                for (int i = 0; i < particles.Length; i++)
                    UpdateInternalParticle(i, dt);

                if (particleSystem != null)
                    particleSystem.SetParticles(particles, particles.Length);
                if (particleSystem != null && particleRenderer != null && !particleSystem.isPlaying)
                    PlayParticles();
            }
            UpdateInspectionEducationOverlay();
        }

        if (currentState == FlowViewState.EngineOverview && plumeParticles != null)
        {
            for (int i = 0; i < plumeParticles.Length; i++)
                UpdatePlumeParticle(i, dt);

            if (plumeCoreParticles != null && plumeCoreParticleSystem != null)
            {
                for (int i = 0; i < plumeCoreParticles.Length; i++)
                    UpdatePlumeCoreParticle(i, dt);
            }

            EnsureExternalPlumeParticlesLive();
            if (!plumeParticleSystem.isPlaying ||
                (plumeCoreParticleSystem != null && !plumeCoreParticleSystem.isPlaying))
                PlayPlumeParticles();
        }
    }

    private void EnsureInitialized()
    {
        LogFlowTrace("EnsureInitialized", true);
        if (initialized)
            return;

        RectTransform root = EnsureRectTransform(gameObject);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        VerticalLayoutGroup layout = gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(172, 18, 18, 18);
        layout.spacing = 10;
        layout.childControlWidth = true;
        layout.childControlHeight = true;

        titleText = CreateText("CEE Nozzle Flow Visualization", 18, TextAlignmentOptions.Left);
        titleText.transform.SetParent(transform, false);
        LayoutElement labelLayout = titleText.gameObject.AddComponent<LayoutElement>();
        labelLayout.preferredHeight = 28f;

        RectTransform content = CreateFlowContent();
        RectTransform viewport = CreateVisualizationViewport(content);
        flowViewport = viewport;
        RectTransform controlPanel = CreateFlowControlPanel(content);

        renderImage = CreateRenderImage(viewport);
        EnsureInspectionOverlay(viewport);
        hintText = CreateText("Click nozzle to inspect internal flow. Exhaust plume is a CFD-driven visualization mapping.", 13, TextAlignmentOptions.Center);
        hintText.transform.SetParent(viewport, false);
        LayoutElement hintLayout = hintText.gameObject.AddComponent<LayoutElement>();
        hintLayout.preferredHeight = 20f;
        statusText = CreateText("", 14, TextAlignmentOptions.Center);
        statusText.transform.SetParent(viewport, false);
        LayoutElement statusLayout = statusText.gameObject.AddComponent<LayoutElement>();
        statusLayout.preferredHeight = 20f;
        statusText.gameObject.SetActive(false);

        CreateSectionHeader(controlPanel, "FLOW CONTROLS");
        CreateButton(controlPanel, "Play", PlayFlowAnimation);
        CreateButton(controlPanel, "Pause", PauseFlowAnimation);
        CreateButton(controlPanel, "Reset", ResetFlowAnimation);
        CreateSpacer(controlPanel, 8f);
        CreateButton(controlPanel, "Speed -", DecreaseFlowSpeed);
        CreateButton(controlPanel, "Speed +", IncreaseFlowSpeed);
        speedText = CreateText("Flow speed: 1.0x", 12, TextAlignmentOptions.Center);
        speedText.transform.SetParent(controlPanel, false);
        speedText.color = new Color(0.56f, 0.88f, 1f, 1f);
        LayoutElement speedLayout = speedText.gameObject.AddComponent<LayoutElement>();
        speedLayout.preferredHeight = 24f;
        UpdateFlowSpeedLabel();
        CreateSpacer(controlPanel, 12f);
        CreateSectionHeader(controlPanel, "SCALAR");
        machButton = CreateButton(controlPanel, "Mach", () => SetScalar(CFDScalarFieldRenderer.ScalarField.Mach));
        pressureButton = CreateButton(controlPanel, "Pressure", () => SetScalar(CFDScalarFieldRenderer.ScalarField.Pressure));
        temperatureButton = CreateButton(controlPanel, "Temperature", () => SetScalar(CFDScalarFieldRenderer.ScalarField.Temperature));
        velocityButton = CreateButton(controlPanel, "Velocity", () => SetScalar(CFDScalarFieldRenderer.ScalarField.Velocity));
        CreateSpacer(controlPanel, 12f);
        backButton = CreateButton(controlPanel, "Back", ReturnToEngineOverview);
        backButton.gameObject.SetActive(false);
        UpdateScalarButtonVisuals();
        EnsureScene();
        initialized = true;
        Debug.Log("[Flow] Camera activation requested from EnsureInitialized");
        SetPageActive(false);
        Debug.Log("[Flow] Initialized inactive.");
    }

    private void EnsureScene()
    {
        LogFlowTrace("EnsureScene", true);
        LogExistingFlowSceneRoots();

        Transform ownedRoot = transform.Find("FlowSceneRoot");
        if (ownedRoot != null)
        {
            sceneRoot = ownedRoot;
            ownsSceneRoot = true;
            ReacquireOwnedSceneReferences();
            return;
        }

        RemoveStaleUnownedFlowSceneRoots();
        EnsureInspectionSceneRoot();

        sceneRoot = new GameObject("FlowSceneRoot").transform;
        sceneRoot.SetParent(transform, false);
        sceneRoot.gameObject.hideFlags = HideFlags.DontSave;
        sceneRoot.gameObject.SetActive(false);
        ownsSceneRoot = true;
        VisualizationLayerUtility.ApplyLayerRecursively(sceneRoot.gameObject, VisualizationLayerUtility.FlowLayer);
        if (VerboseFlowTrace)
        {
            Debug.Log("[FLOW TRACE] FlowSceneRoot CREATED\n" +
                "FlowView ID: " + GetInstanceID() + "\n" +
                "FlowSceneRoot ID: " + sceneRoot.gameObject.GetInstanceID() + "\n" +
                "Path: " + GetHierarchyPath(sceneRoot) + "\n" +
                "Parent: " + GetHierarchyPath(sceneRoot.parent) + "\n" +
                "Active: " + sceneRoot.gameObject.activeSelf + "/" + sceneRoot.gameObject.activeInHierarchy + "\n" +
                "Frame: " + Time.frameCount + "\n" +
                System.Environment.StackTrace);
        }

        GameObject nozzleObject = new GameObject("FlowNozzleMesh");
        nozzleObject.transform.SetParent(inspectionDisplayRoot, false);
        nozzleObject.transform.localRotation = Quaternion.identity;
        nozzleObject.transform.localScale = Vector3.one;
        VisualizationLayerUtility.ApplyLayerRecursively(nozzleObject, VisualizationLayerUtility.FlowLayer);
        nozzleRenderer = nozzleObject.AddComponent<ThreeDNozzleRenderer>();
        nozzleObject.SetActive(false);

        InstantiateRocketAsset();

        GameObject particlesObject = new GameObject("FlowParticles", typeof(ParticleSystem));
        particlesObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(particlesObject, VisualizationLayerUtility.FlowLayer);
        particleSystem = particlesObject.GetComponent<ParticleSystem>();
        particleRenderer = particlesObject.GetComponent<ParticleSystemRenderer>();
        if (particleRenderer != null)
            particleRenderer.enabled = false;
        ParticleSystem.MainModule main = particleSystem.main;
        main.loop = false;
        main.playOnAwake = false;
        main.maxParticles = Mathf.Max(InternalInspectionParticleCount, particleCount);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startSize = 0.026f;
        ParticleSystem.EmissionModule emission = particleSystem.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particleSystem.shape;
        shape.enabled = false;
        ConfigureParticleMaterial(particlesObject);
        particleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        LogParticleSystemState("Flow ParticleSystem CREATED");
        EnsureInternalScalarField();

        GameObject tracerObject = new GameObject("FlowTracerWalkthrough", typeof(FlowTracerWalkthroughRenderer));
        tracerObject.transform.SetParent(inspectionDisplayRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(tracerObject, VisualizationLayerUtility.FlowLayer);
        tracerWalkthrough = tracerObject.GetComponent<FlowTracerWalkthroughRenderer>();

        GameObject plumeObject = new GameObject("FlowExhaustPlume", typeof(ParticleSystem));
        plumeObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(plumeObject, VisualizationLayerUtility.FlowLayer);
        plumeParticleSystem = plumeObject.GetComponent<ParticleSystem>();
        plumeParticleRenderer = plumeObject.GetComponent<ParticleSystemRenderer>();
        ConfigureParticleSystem(plumeParticleSystem, 0.08f, Mathf.Max(2200, plumeParticleCount));
        ConfigurePlumeMaterial(plumeObject, false);
        plumeParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        GameObject plumeCoreObject = new GameObject("FlowExhaustCore", typeof(ParticleSystem));
        plumeCoreObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(plumeCoreObject, VisualizationLayerUtility.FlowLayer);
        plumeCoreParticleSystem = plumeCoreObject.GetComponent<ParticleSystem>();
        plumeCoreParticleRenderer = plumeCoreObject.GetComponent<ParticleSystemRenderer>();
        ConfigureParticleSystem(plumeCoreParticleSystem, 0.055f, Mathf.Max(1200, plumeCoreParticleCount));
        ConfigurePlumeMaterial(plumeCoreObject, true);
        plumeCoreParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        EnsureContinuousPlumeMeshes();

        cameraPivot = new GameObject("FlowCameraPivot").transform;
        cameraPivot.SetParent(inspectionSceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(cameraPivot.gameObject, VisualizationLayerUtility.FlowLayer);
        GameObject cameraObject = new GameObject("FlowRenderCamera", typeof(Camera), typeof(ThreeDNozzleCameraController));
        cameraObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(cameraObject, VisualizationLayerUtility.FlowLayer);
        renderCamera = cameraObject.GetComponent<Camera>();
        renderCamera.enabled = false;
        LogFlowCameraState("FlowRenderCamera CREATED");
        SetFlowCameraActive(false);
        renderCamera.clearFlags = CameraClearFlags.SolidColor;
        renderCamera.backgroundColor = new Color(0.005f, 0.012f, 0.02f, 1f);
        renderCamera.targetDisplay = 0;
        renderCamera.cullingMask = VisualizationLayerUtility.FlowMask;
        Debug.Log("[Flow Rocket Runtime] Flow layer index = " + VisualizationLayerUtility.FlowLayer);
        Debug.Log("[Flow Rocket Runtime] camera culling mask = " + renderCamera.cullingMask);
        EnsureRenderTexture();
        LogFlowCameraState("FlowRenderCamera CONFIGURED");
        cameraController = cameraObject.GetComponent<ThreeDNozzleCameraController>();
        cameraController.Initialize(renderCamera, cameraPivot);
        if (tracerWalkthrough != null)
            tracerWalkthrough.Initialize(inspectionSceneRoot, flowViewport, renderCamera, colorMap);
        VisualizationLayerUtility.ExcludeVisualizationLayersFromMainCameras();
    }

    private void EnsureInspectionSceneRoot()
    {
        if (inspectionSceneRoot != null)
        {
            EnsureInspectionDisplayRoot();
            return;
        }

        GameObject rootObject = new GameObject("FlowNozzleInspectionSceneRoot");
        rootObject.hideFlags = HideFlags.DontSave;
        rootObject.SetActive(false);
        inspectionSceneRoot = rootObject.transform;
        inspectionSceneRoot.position = Vector3.zero;
        inspectionSceneRoot.rotation = Quaternion.identity;
        inspectionSceneRoot.localScale = Vector3.one;
        ownsInspectionSceneRoot = true;
        VisualizationLayerUtility.ApplyLayerRecursively(rootObject, VisualizationLayerUtility.FlowLayer);
        EnsureInspectionDisplayRoot();
        Debug.Log("[Flow Inspection] Created world-space root: " + GetHierarchyPath(inspectionSceneRoot));
    }

    private void EnsureInspectionDisplayRoot()
    {
        if (inspectionSceneRoot == null)
            return;

        if (inspectionDisplayRoot == null)
        {
            Transform existing = inspectionSceneRoot.Find("FlowNozzleInspectionDisplayRoot");
            if (existing == null)
            {
                GameObject rootObject = new GameObject("FlowNozzleInspectionDisplayRoot");
                rootObject.hideFlags = HideFlags.DontSave;
                existing = rootObject.transform;
                existing.SetParent(inspectionSceneRoot, false);
            }

            inspectionDisplayRoot = existing;
        }

        inspectionDisplayRoot.localPosition = Vector3.zero;
        inspectionDisplayRoot.localRotation = NozzleInspectionDisplayRotation;
        inspectionDisplayRoot.localScale = new Vector3(NozzleInspectionAxialDisplayScale, 1f, 1f);
        VisualizationLayerUtility.ApplyLayerRecursively(inspectionDisplayRoot.gameObject, VisualizationLayerUtility.FlowLayer);
    }

    private void ResetInspectionPresentationForHorizontalCapture()
    {
        if (inspectionDisplayRoot == null)
            return;

        inspectionDisplayRoot.localPosition = Vector3.zero;
        inspectionDisplayRoot.localRotation = NozzleInspectionDisplayRotation;
        inspectionDisplayRoot.localScale = new Vector3(NozzleInspectionAxialDisplayScale, 1f, 1f);
    }

    private void RotateInspectionPresentationAround(Vector3 pivot, Quaternion rotation)
    {
        if (inspectionDisplayRoot == null)
            return;

        inspectionDisplayRoot.position = pivot + rotation * (inspectionDisplayRoot.position - pivot);
        inspectionDisplayRoot.rotation = rotation * inspectionDisplayRoot.rotation;
    }

    private void CreateEngineContext()
    {
        engineBodyRoot = new GameObject("FlowEngineContext").transform;
        engineBodyRoot.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(engineBodyRoot.gameObject, VisualizationLayerUtility.FlowLayer);

        engineMaterial = CreateRuntimeMaterial("FlowEngineBodyMaterial", new Color(0.18f, 0.24f, 0.3f, 0.82f));

        GameObject chamber = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        chamber.name = "EngineChamber";
        chamber.transform.SetParent(engineBodyRoot, false);
        chamber.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        chamber.transform.localPosition = new Vector3(-10.5f, 0f, 0f);
        chamber.transform.localScale = new Vector3(2.6f, 4.0f, 4.0f);
        VisualizationLayerUtility.ApplyLayerRecursively(chamber, VisualizationLayerUtility.FlowLayer);
        MeshRenderer chamberRenderer = chamber.GetComponent<MeshRenderer>();
        if (chamberRenderer != null)
            chamberRenderer.sharedMaterial = engineMaterial;

        GameObject injector = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        injector.name = "InjectorPlate";
        injector.transform.SetParent(engineBodyRoot, false);
        injector.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        injector.transform.localPosition = new Vector3(-13.4f, 0f, 0f);
        injector.transform.localScale = new Vector3(0.35f, 4.25f, 4.25f);
        VisualizationLayerUtility.ApplyLayerRecursively(injector, VisualizationLayerUtility.FlowLayer);
        MeshRenderer injectorRenderer = injector.GetComponent<MeshRenderer>();
        if (injectorRenderer != null)
            injectorRenderer.sharedMaterial = engineMaterial;
    }

    private void InstantiateRocketAsset()
    {
        if (rocketInstance != null)
            return;

        GameObject prefab = rocketPrefab;
        bool usedAssetDatabaseFallback = false;
#if UNITY_EDITOR
        if (prefab == null)
        {
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(RocketAssetPath);
            usedAssetDatabaseFallback = true;
        }
#endif

        Debug.Log("[Flow Rocket Runtime] prefab assigned = " + (rocketPrefab != null));
        Debug.Log("[Flow Rocket Runtime] prefab name = " + (prefab == null ? "null" : prefab.name));
        Debug.Log("[Flow Rocket Runtime] Editor AssetDatabase fallback used = " + usedAssetDatabaseFallback);

        if (prefab == null)
        {
            Debug.LogError("[Flow Rocket] Could not load rocket asset at " + RocketAssetPath + ".");
            return;
        }

        if (prefab.GetType() != typeof(GameObject))
        {
            Debug.LogError("[Flow Rocket] Expected a GameObject prefab at " + RocketAssetPath +
                ", but resolved " + prefab.GetType().Name + ". Raw FBX path is " + RawRocketModelPath + ".");
            return;
        }

        rocketInstance = Instantiate(prefab, sceneRoot);
        rocketInstance.name = "FlowRocketInstance";
        rocketInstance.transform.localPosition = Vector3.zero;
        rocketInstance.transform.localRotation = Quaternion.identity;
        rocketInstance.transform.localScale = Vector3.one;
        VisualizationLayerUtility.ApplyLayerRecursively(rocketInstance, VisualizationLayerUtility.FlowLayer);
        rocketInstance.SetActive(true);

        rocketNose = FindChildByName(rocketInstance.transform, "NoseCone");
        rocketNozzle = FindChildByName(rocketInstance.transform, "Nozzle");
        rocketExhaustPlaceholder = FindChildByName(rocketInstance.transform, "ExhaustPlume");
        EnsureRocketVisibleRuntimeState();
        OrientRocketForOverview();
        if (rocketExhaustPlaceholder != null)
            SetRenderersEnabled(rocketExhaustPlaceholder, false);
        ApplyFlowRocketMaterials();
        EnsureFlowLights();
        Canvas.ForceUpdateCanvases();
        CacheRocketBoundsAndExhaustOrigin();
        RefreshRocketReadiness("InstantiateRocketAsset");
        Debug.Log("[Flow Rocket] Asset instantiated");
        Debug.Log("[Flow Rocket Runtime] instance created = " + (rocketInstance != null));
        Debug.Log("[Flow Rocket Runtime] instance activeSelf = " + (rocketInstance != null && rocketInstance.activeSelf));
        Debug.Log("[Flow Rocket Runtime] instance activeInHierarchy = " + (rocketInstance != null && rocketInstance.activeInHierarchy));
        Debug.Log("[Flow Rocket] Bounds = " + rocketBounds);
        Debug.Log("[Flow Rocket] Nozzle found = " + (rocketNozzle != null));
        Debug.Log("[Flow Rocket] Nose found = " + (rocketNose != null));
        Debug.Log("[Flow Rocket] Exhaust origin = " + exhaustOriginLocal);
        LogRocketDiagnostics();
    }

    private void EnsureRocketVisibleRuntimeState()
    {
        if (sceneRoot != null)
            sceneRoot.gameObject.SetActive(isFlowPageActive || gameObject.activeInHierarchy);

        if (rocketInstance == null)
            return;

        rocketInstance.SetActive(true);
        rocketInstance.transform.localScale = Vector3.one;
        VisualizationLayerUtility.ApplyLayerRecursively(rocketInstance, VisualizationLayerUtility.FlowLayer);
        if (rocketNose == null)
            rocketNose = FindChildByName(rocketInstance.transform, "NoseCone");
        if (rocketNozzle == null)
            rocketNozzle = FindChildByName(rocketInstance.transform, "Nozzle");
        if (rocketExhaustPlaceholder == null)
            rocketExhaustPlaceholder = FindChildByName(rocketInstance.transform, "ExhaustPlume");
        EnsureImportedNozzleColliders();
        EnableRocketRenderers();
        if (rocketExhaustPlaceholder != null)
            SetRenderersEnabled(rocketExhaustPlaceholder, false);

        if (particleRenderer != null)
            particleRenderer.enabled = false;
        if (plumeParticleRenderer != null && currentState != FlowViewState.EngineOverview)
            plumeParticleRenderer.enabled = false;
        if (nozzleRenderer != null)
            nozzleRenderer.gameObject.SetActive(false);
    }

    private void EnsureImportedNozzleColliders()
    {
        if (rocketNozzle == null)
        {
            rocketNozzleColliders = null;
            return;
        }

        System.Collections.Generic.List<Collider> colliders = new System.Collections.Generic.List<Collider>();
        MeshFilter[] filters = rocketNozzle.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter filter = filters[i];
            if (filter == null || filter.sharedMesh == null)
                continue;

            MeshCollider meshCollider = filter.GetComponent<MeshCollider>();
            if (meshCollider == null)
                meshCollider = filter.gameObject.AddComponent<MeshCollider>();

            meshCollider.sharedMesh = filter.sharedMesh;
            meshCollider.convex = false;
            meshCollider.enabled = true;
            colliders.Add(meshCollider);
        }

        rocketNozzleColliders = colliders.Count > 0 ? colliders.ToArray() : null;
    }

    private void OrientRocketForOverview()
    {
        if (rocketInstance == null)
            return;

        rocketInstance.transform.localPosition = Vector3.zero;
        rocketInstance.transform.localRotation = Quaternion.identity;
        Bounds noseBounds = CalculateRendererBounds(rocketNose, false);
        Bounds nozzleBounds = CalculateRendererBounds(rocketNozzle, false);
        Bounds fullBounds = CalculateRendererBounds(rocketInstance.transform, true);

        Vector3 noseCenter = noseBounds.size == Vector3.zero ? fullBounds.min : noseBounds.center;
        Vector3 nozzleCenter = nozzleBounds.size == Vector3.zero ? fullBounds.max : nozzleBounds.center;
        Vector3 importedAxis = nozzleCenter - noseCenter;
        if (importedAxis.sqrMagnitude < 0.0001f)
            importedAxis = GetLongestBoundsAxis(fullBounds);

        detectedRocketAxis = importedAxis.normalized;
        Quaternion alignToDown = Quaternion.FromToRotation(detectedRocketAxis, Vector3.down);
        rocketInstance.transform.localRotation = Quaternion.AngleAxis(FlowRocketFixedRollDegrees, Vector3.down) * alignToDown;
        appliedRocketRotation = rocketInstance.transform.localRotation;

        CacheRocketBoundsAndExhaustOrigin();
        if (!loggedRocketOrientation)
        {
            loggedRocketOrientation = true;
            Debug.Log("[Flow Rocket Orientation]\n" +
                "detected nose-to-nozzle axis = " + detectedRocketAxis + "\n" +
                "rotation applied = " + appliedRocketRotation.eulerAngles + "\n" +
                "fixed roll = " + FlowRocketFixedRollDegrees.ToString("0.###") + "\n" +
                "nose center before align = " + noseCenter + "\n" +
                "nozzle center before align = " + nozzleCenter);
        }
    }

    private static Vector3 GetLongestBoundsAxis(Bounds bounds)
    {
        Vector3 size = bounds.size;
        if (size.x >= size.y && size.x >= size.z)
            return Vector3.right;
        if (size.y >= size.x && size.y >= size.z)
            return Vector3.up;
        return Vector3.forward;
    }

    private void CacheRocketBoundsAndExhaustOrigin()
    {
        rocketBounds = CalculateRendererBounds(rocketInstance == null ? null : rocketInstance.transform, true);
        Bounds nozzleBounds = CalculateRendererBounds(rocketNozzle, false);
        Bounds nozzleOutletBounds = CalculateRendererBounds(rocketNozzle, true);
        if (nozzleOutletBounds.size == Vector3.zero)
            nozzleOutletBounds = nozzleBounds;
        importedNozzleBounds = nozzleBounds;
        if (nozzleOutletBounds.size != Vector3.zero)
        {
            Vector3 worldExhaustDirection = GetExhaustDirectionWorld();
            CacheImportedNozzleFrame(worldExhaustDirection, nozzleBounds);
            float nozzleAxisExtent =
                Mathf.Abs(worldExhaustDirection.x) * nozzleOutletBounds.extents.x +
                Mathf.Abs(worldExhaustDirection.y) * nozzleOutletBounds.extents.y +
                Mathf.Abs(worldExhaustDirection.z) * nozzleOutletBounds.extents.z;
            Vector3 outlet;
            if (!TryCalculateMeshOutletWorld(
                    worldExhaustDirection,
                    nozzleOutletBounds,
                    out outlet,
                    out lastOutletVerticesInspected,
                    out lastOutletMaxProjection,
                    out lastOutletLipVerticesSelected))
            {
                outlet = nozzleOutletBounds.center + worldExhaustDirection * nozzleAxisExtent;
            }
            exhaustDirectionLocal = sceneRoot.InverseTransformDirection(worldExhaustDirection).normalized;
            Vector3 radialExtents = new Vector3(
                Mathf.Abs(worldExhaustDirection.x) > 0.5f ? 0f : nozzleOutletBounds.extents.x,
                Mathf.Abs(worldExhaustDirection.y) > 0.5f ? 0f : nozzleOutletBounds.extents.y,
                Mathf.Abs(worldExhaustDirection.z) > 0.5f ? 0f : nozzleOutletBounds.extents.z);
            exhaustBaseRadius = Mathf.Max(0.2f, Mathf.Max(radialExtents.x, Mathf.Max(radialExtents.y, radialExtents.z)));
            exhaustOutletWorld = outlet;
            exhaustOriginLocal = sceneRoot.InverseTransformPoint(outlet);
            AlignPlumeSystemsToExhaustOrigin();
            LogExhaustOriginMapping(nozzleBounds, nozzleOutletBounds, outlet, worldExhaustDirection);
            return;
        }

        exhaustOriginLocal = rocketBounds.size == Vector3.zero
            ? Vector3.zero
            : sceneRoot.InverseTransformPoint(new Vector3(rocketBounds.center.x, rocketBounds.min.y, rocketBounds.center.z));
        exhaustDirectionLocal = GetExhaustDirectionLocal();
        exhaustBaseRadius = 0.75f;
        exhaustOutletWorld = sceneRoot == null ? exhaustOriginLocal : sceneRoot.TransformPoint(exhaustOriginLocal);
        CacheImportedNozzleFrame(sceneRoot == null ? Vector3.down : sceneRoot.TransformDirection(exhaustDirectionLocal), rocketBounds);
        AlignPlumeSystemsToExhaustOrigin();
    }

    private void AlignPlumeSystemsToExhaustOrigin()
    {
        if (plumeParticleSystem != null)
        {
            plumeParticleSystem.transform.localPosition = exhaustOriginLocal;
            plumeParticleSystem.transform.localRotation = Quaternion.identity;
            plumeParticleSystem.transform.localScale = Vector3.one;
        }
        if (plumeCoreParticleSystem != null)
        {
            plumeCoreParticleSystem.transform.localPosition = exhaustOriginLocal;
            plumeCoreParticleSystem.transform.localRotation = Quaternion.identity;
            plumeCoreParticleSystem.transform.localScale = Vector3.one;
        }
        if (plumeMeshRoot != null)
        {
            plumeMeshRoot.localPosition = exhaustOriginLocal;
            plumeMeshRoot.localRotation = Quaternion.identity;
            plumeMeshRoot.localScale = Vector3.one;
        }
    }

    private bool TryCalculateMeshOutletWorld(
        Vector3 exhaustDirectionWorld,
        Bounds fallbackBounds,
        out Vector3 outletWorld,
        out int verticesInspected,
        out float maxProjection,
        out int lipVerticesSelected)
    {
        outletWorld = Vector3.zero;
        verticesInspected = 0;
        maxProjection = float.NegativeInfinity;
        lipVerticesSelected = 0;

        if (rocketNozzle == null || exhaustDirectionWorld.sqrMagnitude < 0.0001f)
            return false;

        Vector3 direction = exhaustDirectionWorld.normalized;
        AccumulateOutletProjectionFromRenderers(direction, ref verticesInspected, ref maxProjection);
        if (verticesInspected == 0 || float.IsNegativeInfinity(maxProjection))
            return false;

        float axisExtent = Mathf.Max(
            0.001f,
            Mathf.Abs(direction.x) * fallbackBounds.extents.x +
            Mathf.Abs(direction.y) * fallbackBounds.extents.y +
            Mathf.Abs(direction.z) * fallbackBounds.extents.z);
        float lipTolerance = Mathf.Max(0.001f, axisExtent * 0.025f);
        Vector3 outletSum = Vector3.zero;
        AccumulateOutletLipCorners(direction, maxProjection, lipTolerance, ref outletSum, ref lipVerticesSelected);
        if (lipVerticesSelected == 0)
            return false;

        outletWorld = outletSum / lipVerticesSelected;
        return true;
    }

    private void AccumulateOutletProjectionFromRenderers(Vector3 direction, ref int cornersInspected, ref float maxProjection)
    {
        Renderer[] renderers = rocketNozzle.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!IsUsableNozzleOutletRenderer(renderer))
                continue;

            AccumulateRendererBoundsProjection(renderer, direction, ref cornersInspected, ref maxProjection);
        }
    }

    private void AccumulateOutletLipCorners(
        Vector3 direction,
        float maxProjection,
        float lipTolerance,
        ref Vector3 outletSum,
        ref int lipCornersSelected)
    {
        Renderer[] renderers = rocketNozzle.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!IsUsableNozzleOutletRenderer(renderer))
                continue;

            AccumulateRendererBoundsLipCorners(
                renderer,
                direction,
                maxProjection,
                lipTolerance,
                ref outletSum,
                ref lipCornersSelected);
        }
    }

    private static bool IsUsableNozzleOutletRenderer(Renderer renderer)
    {
        return renderer != null &&
            renderer.enabled &&
            !(renderer is ParticleSystemRenderer) &&
            !IsChildNamed(renderer.transform, "ExhaustPlume");
    }

    private static void AccumulateRendererBoundsProjection(
        Renderer renderer,
        Vector3 direction,
        ref int cornersInspected,
        ref float maxProjection)
    {
        AccumulateRendererBoundsCorners(renderer, direction, float.PositiveInfinity, ref maxProjection, null, ref cornersInspected);
    }

    private static void AccumulateRendererBoundsLipCorners(
        Renderer renderer,
        Vector3 direction,
        float maxProjection,
        float lipTolerance,
        ref Vector3 outletSum,
        ref int lipCornersSelected)
    {
        int ignoredCount = 0;
        Vector3 accumulatedOutletSum = outletSum;
        int accumulatedLipCornersSelected = lipCornersSelected;

        AccumulateRendererBoundsCorners(renderer, direction, lipTolerance, ref maxProjection, (corner) =>
        {
            accumulatedOutletSum += corner;
            accumulatedLipCornersSelected++;
        }, ref ignoredCount);

        outletSum = accumulatedOutletSum;
        lipCornersSelected = accumulatedLipCornersSelected;
    }

    private static void AccumulateRendererBoundsCorners(
        Renderer renderer,
        Vector3 direction,
        float lipTolerance,
        ref float maxProjection,
        System.Action<Vector3> selectedCorner,
        ref int cornersInspected)
    {
        Bounds localBounds = renderer.localBounds;
        Transform rendererTransform = renderer.transform;
        Vector3 center = localBounds.center;
        Vector3 extents = localBounds.extents;

        for (int x = -1; x <= 1; x += 2)
        {
            for (int y = -1; y <= 1; y += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 localCorner = center + new Vector3(extents.x * x, extents.y * y, extents.z * z);
                    Vector3 worldCorner = rendererTransform.TransformPoint(localCorner);
                    float projection = Vector3.Dot(worldCorner, direction);
                    cornersInspected++;

                    if (selectedCorner == null)
                    {
                        maxProjection = Mathf.Max(maxProjection, projection);
                    }
                    else if (maxProjection - projection <= lipTolerance)
                    {
                        selectedCorner(worldCorner);
                    }
                }
            }
        }
    }

    private void LogExhaustOriginMapping(Bounds nozzleBounds, Bounds nozzleOutletBounds, Vector3 outletWorld, Vector3 exhaustDirectionWorld)
    {
        if (loggedFlowExhaustOrigin)
            return;

        loggedFlowExhaustOrigin = true;
        Debug.Log("[FLOW EXHAUST ORIGIN] nozzleBoundsCenter=" + nozzleBounds.center +
            " | nozzleBoundsSize=" + nozzleBounds.size +
            " | outletBoundsCenter=" + nozzleOutletBounds.center +
            " | outletBoundsSize=" + nozzleOutletBounds.size +
            " | outletWorld=" + outletWorld +
            " | outletLocal=" + exhaustOriginLocal +
            " | directionWorld=" + exhaustDirectionWorld.normalized +
            " | directionLocal=" + exhaustDirectionLocal +
            " | rendererBoundsCornersInspected=" + lastOutletVerticesInspected +
            " | maxDownstreamProjection=" + lastOutletMaxProjection.ToString("0.####") +
            " | outletLipCornersSelected=" + lastOutletLipVerticesSelected);
    }

    private void CacheImportedNozzleFrame(Vector3 worldExhaustDirection, Bounds nozzleBounds)
    {
        if (worldExhaustDirection.sqrMagnitude < 0.0001f)
            worldExhaustDirection = Vector3.down;

        importedNozzleAxisWorld = worldExhaustDirection.normalized;
        importedNozzleAxisExtent = Mathf.Max(
            0.001f,
            Mathf.Abs(importedNozzleAxisWorld.x) * nozzleBounds.extents.x +
            Mathf.Abs(importedNozzleAxisWorld.y) * nozzleBounds.extents.y +
            Mathf.Abs(importedNozzleAxisWorld.z) * nozzleBounds.extents.z);

        Vector3 viewReference = Vector3.back;
        if (Mathf.Abs(Vector3.Dot(viewReference, importedNozzleAxisWorld)) > 0.92f)
            viewReference = Vector3.right;

        importedNozzleRadialAWorld = Vector3.Cross(importedNozzleAxisWorld, viewReference);
        if (importedNozzleRadialAWorld.sqrMagnitude < 0.0001f)
            importedNozzleRadialAWorld = Vector3.Cross(importedNozzleAxisWorld, Vector3.up);
        importedNozzleRadialAWorld.Normalize();
        importedNozzleRadialBWorld = Vector3.Cross(importedNozzleAxisWorld, importedNozzleRadialAWorld).normalized;

        importedNozzleRadialExtent = Mathf.Max(
            0.001f,
            Mathf.Abs(importedNozzleRadialAWorld.x) * nozzleBounds.extents.x +
            Mathf.Abs(importedNozzleRadialAWorld.y) * nozzleBounds.extents.y +
            Mathf.Abs(importedNozzleRadialAWorld.z) * nozzleBounds.extents.z,
            Mathf.Abs(importedNozzleRadialBWorld.x) * nozzleBounds.extents.x +
            Mathf.Abs(importedNozzleRadialBWorld.y) * nozzleBounds.extents.y +
            Mathf.Abs(importedNozzleRadialBWorld.z) * nozzleBounds.extents.z);
    }

    private Vector3 GetExhaustDirectionWorld()
    {
        if (rocketNose == null || rocketNozzle == null)
            return Vector3.down;

        Bounds noseBounds = CalculateRendererBounds(rocketNose, false);
        Bounds nozzleBounds = CalculateRendererBounds(rocketNozzle, false);
        if (noseBounds.size == Vector3.zero || nozzleBounds.size == Vector3.zero)
            return Vector3.down;

        Vector3 worldDirection = nozzleBounds.center - noseBounds.center;
        if (worldDirection.sqrMagnitude < 0.0001f)
            return Vector3.down;

        return worldDirection.normalized;
    }

    private Vector3 GetExhaustDirectionLocal()
    {
        if (sceneRoot == null || rocketNose == null || rocketNozzle == null)
            return Vector3.down;

        Bounds noseBounds = CalculateRendererBounds(rocketNose, false);
        Bounds nozzleBounds = CalculateRendererBounds(rocketNozzle, false);
        if (noseBounds.size == Vector3.zero || nozzleBounds.size == Vector3.zero)
            return Vector3.down;

        Vector3 worldDirection = nozzleBounds.center - noseBounds.center;
        if (worldDirection.sqrMagnitude < 0.0001f)
            return Vector3.down;

        return sceneRoot.InverseTransformDirection(worldDirection.normalized).normalized;
    }

    private static Transform FindChildByName(Transform root, string childName)
    {
        if (root == null)
            return null;

        if (root.name == childName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildByName(root.GetChild(i), childName);
            if (found != null)
                return found;
        }

        return null;
    }

    private static void SetRenderersEnabled(Transform root, bool enabled)
    {
        if (root == null)
            return;

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
            renderers[i].enabled = enabled;
    }

    private void EnableRocketRenderers()
    {
        if (rocketInstance == null)
            return;

        Renderer[] renderers = rocketInstance.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || IsChildNamed(renderer.transform, "ExhaustPlume"))
                continue;

            renderer.enabled = true;
        }
    }

    private void RefreshRocketReadiness(string context)
    {
        int rendererCount;
        int enabledRendererCount;
        int validBoundsRendererCount;
        Bounds visibleBounds;
        rocketVisibleReady = TryGetRocketRendererReadiness(
            out rendererCount,
            out enabledRendererCount,
            out validBoundsRendererCount,
            out visibleBounds);

        if (rocketVisibleReady)
        {
            rocketBounds = visibleBounds;
            CacheRocketBoundsAndExhaustOrigin();
        }

        if (!loggedRocketReadiness || rocketVisibleReady)
        {
            loggedRocketReadiness = rocketVisibleReady;
            Debug.Log("[Flow Rocket Runtime] context=" + context +
                " prefabResolved=" + (rocketPrefab != null || rocketInstance != null) +
                " instanceExists=" + (rocketInstance != null) +
                " instanceActive=" + (rocketInstance != null && rocketInstance.activeInHierarchy) +
                " rendererCount=" + rendererCount +
                " enabledRendererCount=" + enabledRendererCount +
                " validBoundsRendererCount=" + validBoundsRendererCount +
                " rocketRenderersReady=" + rocketVisibleReady);
        }
    }

    private bool TryGetRocketRendererReadiness(
        out int rendererCount,
        out int enabledRendererCount,
        out int validBoundsRendererCount,
        out Bounds visibleBounds)
    {
        rendererCount = 0;
        enabledRendererCount = 0;
        validBoundsRendererCount = 0;
        visibleBounds = new Bounds(Vector3.zero, Vector3.zero);
        bool hasBounds = false;

        if (rocketInstance == null)
            return false;

        Renderer[] renderers = rocketInstance.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || IsChildNamed(renderer.transform, "ExhaustPlume"))
                continue;

            rendererCount++;
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;

            enabledRendererCount++;
            if (renderer.bounds.size == Vector3.zero)
                continue;

            validBoundsRendererCount++;
            if (!hasBounds)
            {
                visibleBounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                visibleBounds.Encapsulate(renderer.bounds);
            }
        }

        return rocketInstance.activeInHierarchy && enabledRendererCount > 0 && validBoundsRendererCount > 0;
    }

    private void ApplyFlowRocketMaterials()
    {
        if (rocketInstance == null)
            return;

        EnsureFlowRocketMaterials();
        Renderer[] renderers = rocketInstance.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || IsChildNamed(renderer.transform, "ExhaustPlume"))
                continue;

            renderer.sharedMaterial = ResolveFlowRocketMaterial(renderer.transform);
        }
    }

    private void EnsureFlowRocketMaterials()
    {
        if (rocketBodyMaterial == null)
            rocketBodyMaterial = CreateFlowRocketMaterial("FlowRocketBodyMaterial", new Color(0.78f, 0.82f, 0.84f, 1f), 0.05f, 0.48f);
        if (rocketNoseMaterial == null)
            rocketNoseMaterial = CreateFlowRocketMaterial("FlowRocketNoseMaterial", new Color(0.84f, 0.87f, 0.88f, 1f), 0.04f, 0.42f);
        if (rocketEngineMaterial == null)
            rocketEngineMaterial = CreateFlowRocketMaterial("FlowRocketEngineMaterial", new Color(0.12f, 0.14f, 0.16f, 1f), 0.45f, 0.34f);
        if (rocketNozzleMaterial == null)
            rocketNozzleMaterial = CreateFlowRocketMaterial("FlowRocketNozzleMaterial", FlowNozzleOverviewColor, FlowNozzleOverviewMetallic, FlowNozzleOverviewSmoothness);
        if (rocketFinMaterial == null)
            rocketFinMaterial = CreateFlowRocketMaterial("FlowRocketFinMaterial", new Color(0.34f, 0.38f, 0.42f, 1f), 0.18f, 0.44f);
    }

    private Material ResolveFlowRocketMaterial(Transform rendererTransform)
    {
        string path = GetHierarchyPath(rendererTransform).ToLowerInvariant();
        if (path.Contains("nozzle"))
            return rocketNozzleMaterial;
        if (path.Contains("engine"))
            return rocketEngineMaterial;
        if (path.Contains("fin_"))
            return rocketFinMaterial;
        if (path.Contains("nose"))
            return rocketNoseMaterial;
        return rocketBodyMaterial;
    }

    private Material CreateFlowRocketMaterial(string materialName, Color color, float metallic, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || !shader.isSupported)
            shader = Shader.Find("Standard");
        if (shader == null || !shader.isSupported)
            shader = Shader.Find("Unlit/Color");

        Material material = new Material(shader) { name = materialName };
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);
        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", smoothness);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
        return material;
    }

    private void EnsureFlowLights()
    {
        if (sceneRoot == null)
            return;

        if (flowKeyLight == null)
        {
            GameObject keyObject = new GameObject("FlowKeyLight", typeof(Light));
            keyObject.transform.SetParent(sceneRoot, false);
            keyObject.transform.localRotation = Quaternion.Euler(38f, -42f, 0f);
            VisualizationLayerUtility.ApplyLayerRecursively(keyObject, VisualizationLayerUtility.FlowLayer);
            flowKeyLight = keyObject.GetComponent<Light>();
            flowKeyLight.type = LightType.Directional;
            flowKeyLight.intensity = 2.2f;
            flowKeyLight.color = new Color(0.94f, 0.98f, 1f, 1f);
        }

        if (flowFillLight == null)
        {
            GameObject fillObject = new GameObject("FlowFillLight", typeof(Light));
            fillObject.transform.SetParent(sceneRoot, false);
            fillObject.transform.localRotation = Quaternion.Euler(18f, 132f, 0f);
            VisualizationLayerUtility.ApplyLayerRecursively(fillObject, VisualizationLayerUtility.FlowLayer);
            flowFillLight = fillObject.GetComponent<Light>();
            flowFillLight.type = LightType.Directional;
            flowFillLight.intensity = 0.75f;
            flowFillLight.color = new Color(0.5f, 0.72f, 1f, 1f);
        }

        EnsureInspectionLights();
        SetInspectionLightsActive(false);
    }

    private void EnsureInspectionLights()
    {
        if (sceneRoot == null)
            return;

        if (inspectionKeyLight == null)
        {
            GameObject keyObject = new GameObject("FlowInspectionKeyLight", typeof(Light));
            keyObject.transform.SetParent(sceneRoot, false);
            keyObject.transform.localRotation = Quaternion.Euler(34f, -34f, 0f);
            VisualizationLayerUtility.ApplyLayerRecursively(keyObject, VisualizationLayerUtility.FlowLayer);
            inspectionKeyLight = keyObject.GetComponent<Light>();
            inspectionKeyLight.type = LightType.Directional;
            inspectionKeyLight.intensity = 1.85f;
            inspectionKeyLight.color = new Color(0.78f, 0.91f, 1f, 1f);
        }

        if (inspectionFillLight == null)
        {
            GameObject fillObject = new GameObject("FlowInspectionFillLight", typeof(Light));
            fillObject.transform.SetParent(sceneRoot, false);
            fillObject.transform.localRotation = Quaternion.Euler(8f, 142f, 0f);
            VisualizationLayerUtility.ApplyLayerRecursively(fillObject, VisualizationLayerUtility.FlowLayer);
            inspectionFillLight = fillObject.GetComponent<Light>();
            inspectionFillLight.type = LightType.Directional;
            inspectionFillLight.intensity = 0.52f;
            inspectionFillLight.color = new Color(0.42f, 0.58f, 0.75f, 1f);
        }

        if (inspectionRimLight == null)
        {
            GameObject rimObject = new GameObject("FlowInspectionRimLight", typeof(Light));
            rimObject.transform.SetParent(sceneRoot, false);
            rimObject.transform.localRotation = Quaternion.Euler(-18f, 202f, 0f);
            VisualizationLayerUtility.ApplyLayerRecursively(rimObject, VisualizationLayerUtility.FlowLayer);
            inspectionRimLight = rimObject.GetComponent<Light>();
            inspectionRimLight.type = LightType.Directional;
            inspectionRimLight.intensity = 1.15f;
            inspectionRimLight.color = new Color(0.5f, 0.78f, 1f, 1f);
        }
    }

    private void SetInspectionLightsActive(bool active)
    {
        if (inspectionKeyLight != null)
            inspectionKeyLight.gameObject.SetActive(active);
        if (inspectionFillLight != null)
            inspectionFillLight.gameObject.SetActive(active);
        if (inspectionRimLight != null)
            inspectionRimLight.gameObject.SetActive(active);
    }

    private static Bounds CalculateRendererBounds(Transform root, bool excludeExhaustPlaceholder)
    {
        Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);
        bool hasBounds = false;
        if (root == null)
            return bounds;

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
                continue;
            if (excludeExhaustPlaceholder && IsChildNamed(renderer.transform, "ExhaustPlume"))
                continue;
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return hasBounds ? bounds : new Bounds(Vector3.zero, Vector3.zero);
    }

    private static bool IsChildNamed(Transform transform, string parentName)
    {
        while (transform != null)
        {
            if (transform.name == parentName)
                return true;
            transform = transform.parent;
        }

        return false;
    }

    private void LogRocketDiagnostics()
    {
        if (loggedRocketDiagnostics || rocketInstance == null)
            return;

        loggedRocketDiagnostics = true;
        Renderer[] renderers = rocketInstance.GetComponentsInChildren<Renderer>(true);
        int enabledRenderers = 0;
        System.Text.StringBuilder layerBuilder = new System.Text.StringBuilder(192);
        System.Text.StringBuilder materialBuilder = new System.Text.StringBuilder(384);
        Debug.Log("[Flow Rocket Runtime] total renderer count = " + renderers.Length);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
                continue;

            if (renderer.enabled)
                enabledRenderers++;

            if (i > 0)
                layerBuilder.Append(", ");
            layerBuilder.Append(renderer.name);
            layerBuilder.Append(":");
            layerBuilder.Append(LayerMask.LayerToName(renderer.gameObject.layer));

            Material material = renderer.sharedMaterial;
            if (i > 0)
                materialBuilder.Append(" | ");
            materialBuilder.Append(renderer.name);
            materialBuilder.Append(": ");
            if (material == null)
            {
                materialBuilder.Append("material=null");
            }
            else
            {
                materialBuilder.Append(material.name);
                materialBuilder.Append(" / ");
                materialBuilder.Append(material.shader == null ? "shader=null" : material.shader.name);
                materialBuilder.Append(" supported=");
                materialBuilder.Append(material.shader != null && material.shader.isSupported);
            }

            Debug.Log("[Flow Rocket Runtime] renderer path = " + GetHierarchyPath(renderer.transform) +
                " | type=" + renderer.GetType().Name +
                " | enabled=" + renderer.enabled +
                " | activeInHierarchy=" + renderer.gameObject.activeInHierarchy +
                " | layer=" + LayerMask.LayerToName(renderer.gameObject.layer) + " (" + renderer.gameObject.layer + ")" +
                " | material=" + (material == null ? "null" : material.name) +
                " | shader=" + (material == null || material.shader == null ? "null" : material.shader.name) +
                " | shaderSupported=" + (material != null && material.shader != null && material.shader.isSupported) +
                " | bounds.size=" + renderer.bounds.size +
                " | bounds=" + renderer.bounds);
        }

        Debug.Log("[Flow Rocket] instance = " + GetHierarchyPath(rocketInstance.transform));
        Debug.Log("[Flow Rocket] active = " + rocketInstance.activeSelf + "/" + rocketInstance.activeInHierarchy);
        Debug.Log("[Flow Rocket] renderers = " + enabledRenderers + " enabled / " + renderers.Length + " total");
        Debug.Log("[Flow Rocket] bounds = " + rocketBounds);
        Debug.Log("[Flow Rocket] scale = " + rocketInstance.transform.localScale);
        Debug.Log("[Flow Rocket] position = " + rocketInstance.transform.localPosition);
        Debug.Log("[Flow Rocket] rotation = " + rocketInstance.transform.localEulerAngles);
        Debug.Log("[Flow Rocket] root layer = " + LayerMask.LayerToName(rocketInstance.layer) + " (" + rocketInstance.layer + ")");
        Debug.Log("[Flow Rocket] renderer layers = " + layerBuilder);
        Debug.Log("[Flow Rocket] materials = " + materialBuilder);
    }

    private void LogRocketCameraDiagnostics(Vector3 target)
    {
        if (loggedRocketCameraDiagnostics || renderCamera == null)
            return;

        loggedRocketCameraDiagnostics = true;
        Debug.Log("[Flow Rocket] camera mask = " + renderCamera.cullingMask);
        Debug.Log("[Flow Rocket] camera position = " + renderCamera.transform.position);
        Debug.Log("[Flow Rocket] camera rotation = " + renderCamera.transform.rotation.eulerAngles);
        Debug.Log("[Flow Rocket] camera target = " + target);
        Debug.Log("[Flow Rocket Runtime] camera enabled = " + renderCamera.enabled);
        Debug.Log("[Flow Rocket Runtime] near/far clip = " + renderCamera.nearClipPlane + " / " + renderCamera.farClipPlane);
        Debug.Log("[Flow Rocket Runtime] FOV = " + renderCamera.fieldOfView);
        Debug.Log("[Flow Rocket Runtime] targetTexture = " + (renderCamera.targetTexture == null ? "null" : renderCamera.targetTexture.name));
        if (renderTexture != null)
            Debug.Log("[Flow Rocket Runtime] RenderTexture dimensions = " + renderTexture.width + " x " + renderTexture.height);
        Debug.Log("[Flow Rocket Runtime] RawImage texture matches camera target = " +
            (renderImage != null && renderCamera.targetTexture != null && renderImage.texture == renderCamera.targetTexture));
    }

    private void LogFlowFinalCheck()
    {
        if (RocketVisibilityOnlyMode)
        {
            LogFlowVisibilityCheck();
            return;
        }

        int rendererCount;
        int enabledRendererCount;
        int validBoundsRendererCount;
        Bounds visibleBounds;
        bool ready = TryGetRocketRendererReadiness(
            out rendererCount,
            out enabledRendererCount,
            out validBoundsRendererCount,
            out visibleBounds);

        string message = "[FLOW FINAL CHECK]\n" +
            "FlowSceneRoot active=" + (sceneRoot != null && sceneRoot.gameObject.activeInHierarchy) + "\n" +
            "FlowRenderCamera enabled=" + (renderCamera != null && renderCamera.enabled) + "\n" +
            "targetTexture=" + (renderCamera == null || renderCamera.targetTexture == null ? "null" : renderCamera.targetTexture.name) + "\n" +
            "RawImage texture=" + (renderImage == null || renderImage.texture == null ? "null" : renderImage.texture.name) + "\n" +
            "rocket prefab=" + (rocketPrefab == null ? "null" : rocketPrefab.name) + "\n" +
            "rocket instance=" + (rocketInstance == null ? "null" : GetHierarchyPath(rocketInstance.transform)) + "\n" +
            "rocket active=" + (rocketInstance != null && rocketInstance.activeInHierarchy) + "\n" +
            "rocket renderer count=" + rendererCount + "\n" +
            "enabled renderer count=" + enabledRendererCount + "\n" +
            "valid bounds count=" + validBoundsRendererCount + "\n" +
            "rocket ready=" + ready + "\n" +
            "rocket combined bounds=" + visibleBounds + "\n" +
            "rocket position=" + (rocketInstance == null ? "null" : rocketInstance.transform.localPosition.ToString()) + "\n" +
            "rocket rotation=" + (rocketInstance == null ? "null" : rocketInstance.transform.localEulerAngles.ToString()) + "\n" +
            "rocket scale=" + (rocketInstance == null ? "null" : rocketInstance.transform.localScale.ToString()) + "\n" +
            "Flow layer=" + VisualizationLayerUtility.FlowLayer + "\n" +
            "camera culling mask=" + (renderCamera == null ? "null" : renderCamera.cullingMask.ToString()) + "\n" +
            "camera position=" + (renderCamera == null ? "null" : renderCamera.transform.position.ToString()) + "\n" +
            "camera rotation=" + (renderCamera == null ? "null" : renderCamera.transform.rotation.eulerAngles.ToString()) + "\n" +
            "camera FOV=" + (renderCamera == null ? "null" : renderCamera.fieldOfView.ToString("0.###")) + "\n" +
            "near/far=" + (renderCamera == null ? "null" : renderCamera.nearClipPlane.ToString("0.###") + "/" + renderCamera.farClipPlane.ToString("0.###")) + "\n" +
            "plume active=" + (plumeParticleRenderer != null && plumeParticleRenderer.enabled && plumeParticleRenderer.gameObject.activeInHierarchy);
        Debug.Log(message);
    }

    private void LogFlowVisibilityCheck()
    {
        if (loggedFlowVisibilityCheck)
            return;

        loggedFlowVisibilityCheck = true;
        int rendererCount;
        int enabledRendererCount;
        int validBoundsRendererCount;
        Bounds visibleBounds;
        TryGetRocketRendererReadiness(
            out rendererCount,
            out enabledRendererCount,
            out validBoundsRendererCount,
            out visibleBounds);

        Debug.Log("[FLOW VISIBILITY CHECK]\n" +
            "prefab = " + (rocketPrefab == null ? "null" : rocketPrefab.name) + "\n" +
            "instance = " + (rocketInstance == null ? "null" : GetHierarchyPath(rocketInstance.transform)) + "\n" +
            "root active = " + (sceneRoot != null && sceneRoot.gameObject.activeSelf) + "/" + (sceneRoot != null && sceneRoot.gameObject.activeInHierarchy) + "\n" +
            "instance active = " + (rocketInstance != null && rocketInstance.activeSelf) + "/" + (rocketInstance != null && rocketInstance.activeInHierarchy) + "\n" +
            "renderer count = " + rendererCount + "\n" +
            "enabled renderer count = " + enabledRendererCount + "\n" +
            "combined bounds center = " + visibleBounds.center + "\n" +
            "combined bounds size = " + visibleBounds.size + "\n" +
            "rocket position = " + (rocketInstance == null ? "null" : rocketInstance.transform.position.ToString()) + "\n" +
            "rocket rotation = " + (rocketInstance == null ? "null" : rocketInstance.transform.rotation.eulerAngles.ToString()) + "\n" +
            "rocket scale = " + (rocketInstance == null ? "null" : rocketInstance.transform.lossyScale.ToString()) + "\n" +
            "rocket layer = " + (rocketInstance == null ? "null" : LayerMask.LayerToName(rocketInstance.layer) + " (" + rocketInstance.layer + ")") + "\n" +
            "detected longitudinal axis = " + detectedRocketAxis + "\n" +
            "applied rocket rotation = " + appliedRocketRotation.eulerAngles + "\n" +
            "framing bounds center = " + lastRocketFrameBounds.center + "\n" +
            "framing bounds size = " + lastRocketFrameBounds.size + "\n" +
            "exhaust-side margin = " + lastExhaustSideMargin.ToString("0.###") + "\n" +
            "camera position = " + (renderCamera == null ? "null" : renderCamera.transform.position.ToString()) + "\n" +
            "camera rotation = " + (renderCamera == null ? "null" : renderCamera.transform.rotation.eulerAngles.ToString()) + "\n" +
            "camera culling mask = " + (renderCamera == null ? "null" : renderCamera.cullingMask.ToString()) + "\n" +
            "camera targetTexture = " + (renderCamera == null || renderCamera.targetTexture == null ? "null" : renderCamera.targetTexture.name) + "\n" +
            "RawImage texture = " + (renderImage == null || renderImage.texture == null ? "null" : renderImage.texture.name) + "\n" +
            "RenderTexture dimensions = " + (renderTexture == null ? "null" : renderTexture.width + " x " + renderTexture.height));

        LogUnsupportedRocketShaders();
    }

    private void LogFlowPlumeCheck()
    {
        if (loggedFlowPlumeCheck)
            return;

        loggedFlowPlumeCheck = true;
        Debug.Log("[FLOW PLUME CHECK] nozzleOrigin=" + exhaustOriginLocal +
            " | plumeActive=" + (plumeParticleRenderer != null && plumeParticleRenderer.enabled && plumeParticleRenderer.gameObject.activeInHierarchy) +
            " | coreActive=" + (plumeCoreParticleRenderer != null && plumeCoreParticleRenderer.enabled && plumeCoreParticleRenderer.gameObject.activeInHierarchy) +
            " | particleSystem=" + (plumeParticleSystem == null ? "null" : GetHierarchyPath(plumeParticleSystem.transform)) +
            " | playing=" + (plumeParticleSystem != null && plumeParticleSystem.isPlaying) +
            " | particleCount=" + ((plumeParticleSystem == null ? 0 : plumeParticleSystem.particleCount) +
                (plumeCoreParticleSystem == null ? 0 : plumeCoreParticleSystem.particleCount)) +
            " | exitMach=" + cachedExitMach.ToString("0.###") +
            " | exitVelocity=" + cachedExitVelocity.ToString("0.###") +
            " | scalar=" + selectedScalar);
    }

    private void LogV2PlumeDiagnostics()
    {
        if (loggedV2PlumeDiagnostics)
            return;

        loggedV2PlumeDiagnostics = true;
        SolverPoint[] plumePoints = latestResponse == null ? null : latestResponse.plumePoints;
        if (plumePoints == null || plumePoints.Length == 0)
        {
            Debug.Log("[FLOW V2 PLUME] points=0 | xRange=- | machRange=- | pressureRange=- | temperatureRange=- | velocityRange=-");
            return;
        }

        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minMach = float.PositiveInfinity;
        float maxMach = float.NegativeInfinity;
        float minPressure = float.PositiveInfinity;
        float maxPressure = float.NegativeInfinity;
        float minTemperature = float.PositiveInfinity;
        float maxTemperature = float.NegativeInfinity;
        float minVelocity = float.PositiveInfinity;
        float maxVelocity = float.NegativeInfinity;

        for (int i = 0; i < plumePoints.Length; i++)
        {
            SolverPoint point = plumePoints[i];
            if (point == null)
                continue;

            AccumulateRange(point.x, ref minX, ref maxX);
            AccumulateRange(point.mach, ref minMach, ref maxMach);
            AccumulateRange(point.pressure, ref minPressure, ref maxPressure);
            AccumulateRange(point.temperature, ref minTemperature, ref maxTemperature);
            AccumulateRange(CFDColorMap.ResolveSpeed(point), ref minVelocity, ref maxVelocity);
        }

        Debug.Log("[FLOW V2 PLUME] points=" + plumePoints.Length +
            " | xRange=" + FormatRange(minX, maxX) +
            " | machRange=" + FormatRange(minMach, maxMach) +
            " | pressureRange=" + FormatRange(minPressure, maxPressure) +
            " | temperatureRange=" + FormatRange(minTemperature, maxTemperature) +
            " | velocityRange=" + FormatRange(minVelocity, maxVelocity));
    }

    private void LogV2PlumeRenderDiagnostics()
    {
        if (loggedV2PlumeRenderDiagnostics)
            return;

        loggedV2PlumeRenderDiagnostics = true;
        int renderedParticles = (plumeParticles == null ? 0 : plumeParticles.Length) +
            (plumeCoreParticles == null ? 0 : plumeCoreParticles.Length);
        bool hasPlume = plumeSampler != null && plumeSampler.HasData;
        firstPlumeParticleWorld = plumeParticleSystem != null && plumeParticles != null && plumeParticles.Length > 0
            ? plumeParticleSystem.transform.TransformPoint(plumeParticles[0].position)
            : Vector3.zero;
        outletToFirstPlumeParticleDistance = plumeParticleSystem != null && plumeParticles != null && plumeParticles.Length > 0
            ? Vector3.Distance(exhaustOutletWorld, firstPlumeParticleWorld)
            : 0f;
        cachedPlumeVisualAxialRange = hasPlume
            ? GetPlumePhysicalRange() * Mathf.Max(0.01f, externalPlumeVisualAxialScale) * plumeLengthScale
            : 0f;
        cachedPlumeVisualRadialRange = hasPlume
            ? GetDisplayPlumeRadius(plumeSampler.MaxRadius)
            : 0f;
        Debug.Log("[FLOW V2 PLUME RENDER] samples=" + (hasPlume ? plumeSampler.PointCount : 0) +
            " | particles=" + renderedParticles +
            " | origin=" + exhaustOriginLocal +
            " | direction=" + (exhaustDirectionLocal.sqrMagnitude < 0.0001f ? Vector3.down : exhaustDirectionLocal.normalized) +
            " | axialRange=" + (hasPlume ? FormatRange(plumeSampler.MinX, plumeSampler.MaxX) : "-") +
            " | radialRange=" + (hasPlume ? FormatRange(plumeSampler.MinRadius, plumeSampler.MaxRadius) : "-") +
            " | visualAxialRange=" + cachedPlumeVisualAxialRange.ToString("0.###") +
            " | visualRadialRange=" + cachedPlumeVisualRadialRange.ToString("0.###") +
            " | physicalNozzleExitX=" + (hasValidResponse ? latestGeometry.diffuserLength : 0f).ToString("0.###") +
            " | firstPlumeSampleX=" + firstPlumeSampleX.ToString("0.###") +
            " | visualOriginShift=" + (firstPlumeSampleX - (hasValidResponse ? latestGeometry.diffuserLength : 0f)).ToString("0.###") +
            " | simulationSpace=" + (plumeParticleSystem == null ? "-" : plumeParticleSystem.main.simulationSpace.ToString()) +
            " | parentLossyScale=" + (plumeParticleSystem == null || plumeParticleSystem.transform.parent == null ? Vector3.one : plumeParticleSystem.transform.parent.lossyScale) +
            " | outletWorld=" + exhaustOutletWorld +
            " | plumeTransformWorld=" + (plumeParticleSystem == null ? Vector3.zero : plumeParticleSystem.transform.position) +
            " | firstParticleWorld=" + firstPlumeParticleWorld +
            " | outletToFirstParticle=" + outletToFirstPlumeParticleDistance.ToString("0.####"));
    }

    private static void AccumulateRange(float value, ref float minimum, ref float maximum)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            return;

        minimum = Mathf.Min(minimum, value);
        maximum = Mathf.Max(maximum, value);
    }

    private static string FormatRange(float minimum, float maximum)
    {
        if (float.IsInfinity(minimum) || float.IsInfinity(maximum))
            return "-";

        return "[" + minimum.ToString("0.###") + "," + maximum.ToString("0.###") + "]";
    }

    private void LogUnsupportedRocketShaders()
    {
        if (rocketInstance == null)
            return;

        Renderer[] renderers = rocketInstance.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || IsChildNamed(renderer.transform, "ExhaustPlume"))
                continue;

            Material[] materials = renderer.sharedMaterials;
            for (int materialIndex = 0; materialIndex < materials.Length; materialIndex++)
            {
                Material material = materials[materialIndex];
                Shader shader = material == null ? null : material.shader;
                if (material != null && shader != null && shader.isSupported)
                    continue;

                Debug.LogWarning("[FLOW VISIBILITY CHECK] Unsupported rocket material | renderer=" +
                    GetHierarchyPath(renderer.transform) +
                    " | materialSlot=" + materialIndex +
                    " | material=" + (material == null ? "null" : material.name) +
                    " | shader=" + (shader == null ? "null" : shader.name) +
                    " | shaderSupported=" + (shader != null && shader.isSupported));
            }
        }
    }

    private void EnsureDiagnosticCube(Vector3 position)
    {
        if (diagnosticCube != null)
            return;

        diagnosticCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        diagnosticCube.name = "FlowVisibilityDiagnosticCube";
        diagnosticCube.transform.SetParent(sceneRoot, false);
        diagnosticCube.transform.position = position;
        diagnosticCube.transform.localScale = Vector3.one * 2f;
        VisualizationLayerUtility.ApplyLayerRecursively(diagnosticCube, VisualizationLayerUtility.FlowLayer);
        Renderer renderer = diagnosticCube.GetComponent<Renderer>();
        if (renderer != null)
            renderer.sharedMaterial = CreateFlowRocketMaterial("FlowDiagnosticCubeMaterial", Color.magenta, 0f, 0.25f);
        Debug.LogWarning("[Flow] Diagnostic cube created because rocket renderer bounds were invalid.");
    }

    private void ResetParticles()
    {
        if (particleSystem == null)
            return;

        int internalCount = GetInternalInspectionParticleCount();
        particles = new ParticleSystem.Particle[internalCount];
        seeds = new ParticleSeed[internalCount];
        for (int i = 0; i < internalCount; i++)
        {
            ConfigureInternalSeed(ref seeds[i], i, GetStratifiedUnitSample(i / InternalInspectionLaneCount, Mathf.Max(1, internalCount / InternalInspectionLaneCount)));

            particles[i].position = GetParticlePosition(seeds[i]);
            particles[i].startSize = Mathf.Lerp(0.038f, 0.052f, Hash01(i, 3.1f));
            particles[i].remainingLifetime = 9999f;
            particles[i].startLifetime = 9999f;
            particles[i].velocity = GetInternalVelocityVector(seeds[i], 0.26f);
            particles[i].startColor = ResolveInternalParticleColor(
                SampleInternalScalar(seeds[i].physicalX, seeds[i].radiusT),
                seeds[i].physicalX,
                seeds[i].radiusT);
        }

        particleSystem.SetParticles(particles, particles.Length);
        if (!isFlowPageActive)
            StopAndClearParticles();
    }

    private void ResetPlumeParticles()
    {
        if (plumeParticleSystem == null)
            return;

        float coreExtentT = GetCoreExtentT();

        plumeParticles = new ParticleSystem.Particle[plumeParticleCount];
        plumeSeeds = new ParticleSeed[plumeParticleCount];
        int connectionParticleCount = Mathf.Min(96, plumeParticles.Length);
        for (int i = 0; i < plumeParticles.Length; i++)
        {
            bool connectionSample = i < connectionParticleCount;
            float downstreamT = connectionSample
                ? Mathf.Clamp01(Mathf.Lerp(0f, 0.035f, connectionParticleCount <= 1 ? 0f : (float)i / (connectionParticleCount - 1)) + Random.Range(-0.004f, 0.004f))
                : GetStratifiedUnitSample(i - connectionParticleCount, plumeParticles.Length - connectionParticleCount);
            float radiusT = connectionSample
                ? Mathf.Lerp(0f, 0.30f, Mathf.Sqrt(Hash01(i, 8.3f)))
                : Mathf.Sqrt(Random.value);
            plumeSeeds[i] = new ParticleSeed
            {
                physicalX = GetPlumePhysicalX(downstreamT),
                radiusT = radiusT,
                angle = Random.value * Mathf.PI * 2f,
                swirl = Random.Range(-0.14f, 0.14f)
            };

            plumeParticles[i].position = GetPlumeParticlePosition(plumeSeeds[i]);
            plumeParticles[i].startSize = Mathf.Lerp(0.028f, 0.074f, downstreamT) * Random.Range(0.82f, 1.14f);
            plumeParticles[i].remainingLifetime = 9999f;
            plumeParticles[i].startLifetime = 9999f;
            plumeParticles[i].velocity = GetPlumeVelocityVector(plumeSeeds[i].physicalX, plumeSeeds[i].radiusT, 0.85f);
            plumeParticles[i].startColor = ResolvePlumeColor(
                SamplePlumeScalar(plumeSeeds[i].physicalX, plumeSeeds[i].radiusT),
                downstreamT,
                plumeSeeds[i].radiusT);
        }

        plumeParticleSystem.SetParticles(plumeParticles, plumeParticles.Length);

        if (plumeCoreParticleSystem == null)
            return;

        plumeCoreParticles = new ParticleSystem.Particle[plumeCoreParticleCount];
        plumeCoreSeeds = new ParticleSeed[plumeCoreParticleCount];
        int coreConnectionParticleCount = Mathf.Min(128, plumeCoreParticles.Length);
        for (int i = 0; i < plumeCoreParticles.Length; i++)
        {
            bool connectionSample = i < coreConnectionParticleCount;
            float downstreamT = connectionSample
                ? Mathf.Clamp01(Mathf.Lerp(0f, 0.028f, coreConnectionParticleCount <= 1 ? 0f : (float)i / (coreConnectionParticleCount - 1)) + Random.Range(-0.003f, 0.003f))
                : GetStratifiedUnitSample(i - coreConnectionParticleCount, plumeCoreParticles.Length - coreConnectionParticleCount);
            float radiusT = connectionSample
                ? Mathf.Lerp(0f, 0.14f, Mathf.Pow(Hash01(i, 21.4f), 1.35f))
                : Mathf.Pow(Random.value, 1.35f) * 0.46f;
            plumeCoreSeeds[i] = new ParticleSeed
            {
                physicalX = GetPlumePhysicalX(downstreamT * coreExtentT),
                radiusT = radiusT,
                angle = Random.value * Mathf.PI * 2f,
                swirl = Random.Range(-0.08f, 0.08f)
            };

            plumeCoreParticles[i].position = GetPlumeParticlePosition(plumeCoreSeeds[i]);
            plumeCoreParticles[i].startSize = Mathf.Lerp(0.022f, 0.052f, downstreamT) * Random.Range(0.78f, 1.08f);
            plumeCoreParticles[i].remainingLifetime = 9999f;
            plumeCoreParticles[i].startLifetime = 9999f;
            plumeCoreParticles[i].velocity = GetPlumeVelocityVector(plumeCoreSeeds[i].physicalX, plumeCoreSeeds[i].radiusT, 1.45f);
            plumeCoreParticles[i].startColor = ResolvePlumeCoreColor(
                SamplePlumeScalar(plumeCoreSeeds[i].physicalX, plumeCoreSeeds[i].radiusT),
                downstreamT,
                plumeCoreSeeds[i].radiusT);
        }

        plumeCoreParticleSystem.SetParticles(plumeCoreParticles, plumeCoreParticles.Length);
        LogV2PlumeRenderDiagnostics();
    }

    private void EnsureContinuousPlumeMeshes()
    {
        if (sceneRoot == null || plumeMeshRoot != null)
            return;

        Transform existingRoot = sceneRoot.Find("FlowContinuousExhaustField");
        if (existingRoot != null)
        {
            plumeMeshRoot = existingRoot;
            ReacquireContinuousPlumeLayer("FlowExhaustContinuousHalo", ref plumeMeshHaloFilter, ref plumeMeshHaloRenderer);
            ReacquireContinuousPlumeLayer("FlowExhaustContinuousMain", ref plumeMeshMainFilter, ref plumeMeshMainRenderer);
            ReacquireContinuousPlumeLayer("FlowExhaustContinuousCore", ref plumeMeshCoreFilter, ref plumeMeshCoreRenderer);
            SetContinuousPlumeVisible(false);
            return;
        }

        plumeMeshRoot = new GameObject("FlowContinuousExhaustField").transform;
        plumeMeshRoot.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(plumeMeshRoot.gameObject, VisualizationLayerUtility.FlowLayer);

        plumeMeshHaloMaterial = CreatePlumeMeshMaterial("FlowExhaustHaloMeshMaterial");
        plumeMeshMainMaterial = CreatePlumeMeshMaterial("FlowExhaustMainMeshMaterial");
        plumeMeshCoreMaterial = CreatePlumeMeshMaterial("FlowExhaustCoreMeshMaterial");

        CreateContinuousPlumeLayer(
            "FlowExhaustContinuousHalo",
            plumeMeshHaloMaterial,
            out plumeMeshHaloFilter,
            out plumeMeshHaloRenderer);
        CreateContinuousPlumeLayer(
            "FlowExhaustContinuousMain",
            plumeMeshMainMaterial,
            out plumeMeshMainFilter,
            out plumeMeshMainRenderer);
        CreateContinuousPlumeLayer(
            "FlowExhaustContinuousCore",
            plumeMeshCoreMaterial,
            out plumeMeshCoreFilter,
            out plumeMeshCoreRenderer);

        SetContinuousPlumeVisible(false);
    }

    private void ReacquireContinuousPlumeLayer(
        string objectName,
        ref MeshFilter filter,
        ref MeshRenderer renderer)
    {
        if (plumeMeshRoot == null)
            return;

        Transform layer = plumeMeshRoot.Find(objectName);
        if (layer == null)
            return;

        filter = layer.GetComponent<MeshFilter>();
        renderer = layer.GetComponent<MeshRenderer>();
    }

    private void CreateContinuousPlumeLayer(
        string objectName,
        Material material,
        out MeshFilter filter,
        out MeshRenderer renderer)
    {
        GameObject layerObject = new GameObject(objectName, typeof(MeshFilter), typeof(MeshRenderer));
        layerObject.transform.SetParent(plumeMeshRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(layerObject, VisualizationLayerUtility.FlowLayer);
        filter = layerObject.GetComponent<MeshFilter>();
        renderer = layerObject.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.enabled = false;
    }

    private Material CreatePlumeMeshMaterial(string materialName)
    {
        Shader shader = Shader.Find("NozzleViz/FlowExhaustPlume");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        Material material = new Material(shader) { name = materialName };
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", Color.white);
        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 1f);
        if (material.HasProperty(SrcBlendId))
            material.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (material.HasProperty(DstBlendId))
            material.SetFloat(DstBlendId, (float)UnityEngine.Rendering.BlendMode.One);
        if (material.HasProperty(ZWriteId))
            material.SetFloat(ZWriteId, 0f);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 5;
        material.SetOverrideTag("RenderType", "Transparent");
        bool core = materialName.Contains("Core");
        bool halo = materialName.Contains("Halo");
        if (material.HasProperty("_Intensity"))
            material.SetFloat("_Intensity", core ? 3.6f : (halo ? 1.15f : 2.05f));
        if (material.HasProperty("_Alpha"))
            material.SetFloat("_Alpha", core ? 1f : (halo ? 0.72f : 0.88f));
        if (material.HasProperty("_AxialFadePower"))
            material.SetFloat("_AxialFadePower", core ? 2.6f : (halo ? 1.65f : 2.15f));
        if (material.HasProperty("_SilhouetteSoftness"))
            material.SetFloat("_SilhouetteSoftness", core ? 0.38f : (halo ? 0.88f : 0.68f));
        if (material.HasProperty("_NoiseStrength"))
            material.SetFloat("_NoiseStrength", core ? 0.16f : (halo ? 0.28f : 0.22f));
        if (material.HasProperty("_NoiseScale"))
            material.SetFloat("_NoiseScale", core ? 8.5f : (halo ? 4.2f : 6.2f));
        if (material.HasProperty("_FlickerSpeed"))
            material.SetFloat("_FlickerSpeed", core ? 5.5f : (halo ? 2.4f : 3.8f));
        return material;
    }

    private void BuildContinuousPlumeMeshes()
    {
        EnsureContinuousPlumeMeshes();
        if (plumeMeshRoot == null)
            return;

        bool hasPlume = plumeSampler != null && plumeSampler.HasData;
        if (!hasPlume)
        {
            SetContinuousPlumeVisible(false);
            return;
        }

        ContinuousPlumeLayerStats haloStats;
        ContinuousPlumeLayerStats mainStats;
        ContinuousPlumeLayerStats coreStats;
        BuildContinuousPlumeLayer(plumeMeshHaloFilter, plumeMeshHaloRenderer, "FlowContinuousExhaustHaloMesh", 1.65f, 1f, 0.18f, 0.12f, false, true, out haloStats);
        BuildContinuousPlumeLayer(plumeMeshMainFilter, plumeMeshMainRenderer, "FlowContinuousExhaustMainMesh", 1.05f, 0.92f, 0.34f, 0.26f, false, false, out mainStats);
        BuildContinuousPlumeLayer(plumeMeshCoreFilter, plumeMeshCoreRenderer, "FlowContinuousExhaustCoreMesh", 0.46f, GetCoreExtentT(), 0.68f, 0.55f, true, false, out coreStats);
        LogContinuousPlumeMeshDiagnostics(coreStats, mainStats, haloStats);
        SetContinuousPlumeVisible(currentState == FlowViewState.EngineOverview && isFlowPageActive && rocketVisibleReady);
    }

    private void BuildContinuousPlumeLayer(
        MeshFilter filter,
        MeshRenderer renderer,
        string meshName,
        float radiusScale,
        float lengthFraction,
        float alphaScale,
        float envelopeThreshold,
        bool coreLayer,
        bool haloLayer,
        out ContinuousPlumeLayerStats stats)
    {
        stats = new ContinuousPlumeLayerStats { name = meshName };
        if (filter == null)
            return;

        int rings = PlumeMeshAxialSections;
        int segments = PlumeMeshRadialSegments;
        int startCapIndex = rings * segments;
        Vector3[] vertices = new Vector3[rings * segments + 1];
        Vector2[] uvs = new Vector2[vertices.Length];
        Color[] colors = new Color[vertices.Length];
        int[] triangles = new int[(rings - 1) * segments * 6 + segments * 3];
        Vector3 axis = exhaustDirectionLocal.sqrMagnitude < 0.0001f ? Vector3.down : exhaustDirectionLocal.normalized;
        Vector3 radialA = Vector3.Cross(axis, Vector3.up);
        if (radialA.sqrMagnitude < 0.0001f)
            radialA = Vector3.Cross(axis, Vector3.forward);
        radialA.Normalize();
        Vector3 radialB = Vector3.Cross(axis, radialA).normalized;
        float clampedLengthFraction = Mathf.Clamp01(lengthFraction);
        Color startCapColor = Color.white;

        for (int ring = 0; ring < rings; ring++)
        {
            float t = rings <= 1 ? 0f : (float)ring / (rings - 1);
            float physicalX = GetPlumePhysicalX(t * clampedLengthFraction);
            float displayDownstream = Mathf.Max(0f, physicalX - firstPlumeSampleX) *
                Mathf.Max(0.01f, externalPlumeVisualAxialScale) *
                plumeLengthScale;
            float envelopeRadius = GetContinuousDisplayPlumeRadius(physicalX, t, radiusScale, envelopeThreshold);
            if (coreLayer)
                envelopeRadius = Mathf.Max(exhaustBaseRadius * 0.08f, Mathf.Min(envelopeRadius, exhaustBaseRadius * Mathf.Lerp(0.22f, 0.55f, t)));
            else if (haloLayer)
                envelopeRadius = Mathf.Max(envelopeRadius, exhaustBaseRadius * Mathf.Lerp(0.58f, 1.2f, Mathf.Sqrt(t)));
            else
                envelopeRadius = Mathf.Max(envelopeRadius, exhaustBaseRadius * Mathf.Lerp(0.28f, 0.92f, Mathf.Sqrt(t)));

            if (ring == 0)
                stats.firstX = physicalX;
            if (ring == rings - 1)
                stats.lastX = physicalX;
            if (ring == 0)
                stats.radius0 = envelopeRadius;
            if (ring == Mathf.RoundToInt((rings - 1) * 0.25f))
                stats.radius25 = envelopeRadius;
            if (ring == Mathf.RoundToInt((rings - 1) * 0.5f))
                stats.radius50 = envelopeRadius;
            if (ring == Mathf.RoundToInt((rings - 1) * 0.75f))
                stats.radius75 = envelopeRadius;
            if (ring == rings - 1)
                stats.radiusFinal = envelopeRadius;
            stats.maxRadius = Mathf.Max(stats.maxRadius, envelopeRadius);

            FlowPlumeSample sample;
            float sampleRadiusT = coreLayer ? 0.05f : (haloLayer ? 0.86f : 0.46f);
            float scalarValue = TrySamplePlume(physicalX, sampleRadiusT, out sample)
                ? sample.temperature
                : cachedExitTemperature;
            Color ringColor = coreLayer
                ? ResolveContinuousCoreColor(scalarValue, t, alphaScale)
                : ResolveContinuousPlumeColor(scalarValue, t, alphaScale, haloLayer);
            if (ring == 0)
                startCapColor = ringColor;

            for (int segment = 0; segment < segments; segment++)
            {
                float angle = Mathf.PI * 2f * segment / segments;
                int index = ring * segments + segment;
                Vector3 radial = Mathf.Cos(angle) * radialA + Mathf.Sin(angle) * radialB;
                vertices[index] = axis * displayDownstream + radial * envelopeRadius;
                uvs[index] = new Vector2(t, (float)segment / segments);
                colors[index] = ringColor;
            }
        }
        vertices[startCapIndex] = Vector3.zero;
        uvs[startCapIndex] = Vector2.zero;
        colors[startCapIndex] = startCapColor;

        int tri = 0;
        for (int ring = 0; ring < rings - 1; ring++)
        {
            for (int segment = 0; segment < segments; segment++)
            {
                int nextSegment = (segment + 1) % segments;
                int a = ring * segments + segment;
                int b = ring * segments + nextSegment;
                int c = (ring + 1) * segments + segment;
                int d = (ring + 1) * segments + nextSegment;
                triangles[tri++] = a;
                triangles[tri++] = c;
                triangles[tri++] = b;
                triangles[tri++] = b;
                triangles[tri++] = c;
                triangles[tri++] = d;
            }
        }
        for (int segment = 0; segment < segments; segment++)
        {
            int nextSegment = (segment + 1) % segments;
            triangles[tri++] = startCapIndex;
            triangles[tri++] = nextSegment;
            triangles[tri++] = segment;
        }

        Mesh mesh = filter.sharedMesh;
        if (mesh == null)
        {
            mesh = new Mesh { name = meshName };
            filter.sharedMesh = mesh;
        }

        mesh.Clear();
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        stats.localBounds = mesh.bounds;
        if (renderer != null)
        {
            Transform layerTransform = renderer.transform;
            stats.localPosition = layerTransform.localPosition;
            stats.worldPosition = layerTransform.position;
            stats.localRotation = layerTransform.localRotation;
            stats.localScale = layerTransform.localScale;
            stats.parentLossyScale = layerTransform.parent == null ? Vector3.one : layerTransform.parent.lossyScale;
            stats.worldBounds = renderer.bounds;
        }
    }

    private float GetContinuousDisplayPlumeRadius(
        float physicalX,
        float downstreamT,
        float layerRadiusScale,
        float envelopeThreshold)
    {
        float visibleRadiusT = GetVisiblePlumeEnvelopeRadiusT(physicalX, envelopeThreshold);
        float streamGrowth = Mathf.Lerp(0.18f, 1.05f, Mathf.Sqrt(Mathf.Clamp01(downstreamT)));
        float envelopeInfluence = Mathf.Lerp(0.72f, 1.16f, Mathf.Sqrt(visibleRadiusT));
        float maxLayerRadius = exhaustBaseRadius * Mathf.Lerp(0.95f, 1.75f, Mathf.Sqrt(Mathf.Clamp01(downstreamT)));
        return Mathf.Clamp(
            exhaustBaseRadius * streamGrowth * envelopeInfluence * layerRadiusScale,
            exhaustBaseRadius * 0.04f,
            maxLayerRadius * layerRadiusScale);
    }

    private float GetVisiblePlumeEnvelopeRadiusT(float physicalX, float threshold)
    {
        float domainRadius = GetPlumePhysicalRadius(physicalX);
        if (plumeSampler == null || !plumeSampler.HasData || domainRadius <= 0.0001f)
            return 0.4f;

        FlowPlumeSample center;
        FlowPlumeSample edge;
        if (!plumeSampler.TrySample(physicalX, 0f, out center) ||
            !plumeSampler.TrySample(physicalX, domainRadius, out edge))
        {
            return 0.4f;
        }

        float temperatureSpan = Mathf.Max(1f, Mathf.Abs(center.temperature - edge.temperature));
        float velocitySpan = Mathf.Max(1f, Mathf.Abs(center.speed - edge.speed));
        float selectedRadiusT = 0f;

        for (int i = 1; i <= PlumeEnvelopeRadialSamples; i++)
        {
            float radiusT = (float)i / PlumeEnvelopeRadialSamples;
            FlowPlumeSample sample;
            if (!plumeSampler.TrySample(physicalX, domainRadius * radiusT, out sample))
                continue;

            float temperatureStrength = Mathf.Clamp01((sample.temperature - edge.temperature) / temperatureSpan);
            float velocityStrength = Mathf.Clamp01((sample.speed - edge.speed) / velocitySpan);
            float jetStrength = Mathf.Max(temperatureStrength, velocityStrength * 0.85f);
            if (jetStrength >= threshold)
                selectedRadiusT = radiusT;
        }

        return Mathf.Clamp(selectedRadiusT, 0.08f, 0.82f);
    }

    private void LogContinuousPlumeMeshDiagnostics(
        ContinuousPlumeLayerStats coreStats,
        ContinuousPlumeLayerStats mainStats,
        ContinuousPlumeLayerStats haloStats)
    {
        if (loggedContinuousPlumeMeshDiagnostics)
            return;

        loggedContinuousPlumeMeshDiagnostics = true;
        Debug.Log("[FLOW CONTINUOUS PLUME CHECK]\n" +
            FormatContinuousPlumeLayerStats(coreStats) + "\n" +
            FormatContinuousPlumeLayerStats(mainStats) + "\n" +
            FormatContinuousPlumeLayerStats(haloStats) + "\n" +
            "v2PlumeRadiusRange=" + (plumeSampler != null && plumeSampler.HasData ? FormatRange(plumeSampler.MinRadius, plumeSampler.MaxRadius) : "-") +
            " | outletRadius=" + exhaustBaseRadius.ToString("0.###") +
            " | originLocal=" + exhaustOriginLocal +
            " | originWorld=" + exhaustOutletWorld +
            " | directionLocal=" + (exhaustDirectionLocal.sqrMagnitude < 0.0001f ? Vector3.down : exhaustDirectionLocal.normalized));
    }

    private static string FormatContinuousPlumeLayerStats(ContinuousPlumeLayerStats stats)
    {
        return stats.name +
            " | x=" + FormatRange(stats.firstX, stats.lastX) +
            " | r0=" + stats.radius0.ToString("0.###") +
            " | r25=" + stats.radius25.ToString("0.###") +
            " | r50=" + stats.radius50.ToString("0.###") +
            " | r75=" + stats.radius75.ToString("0.###") +
            " | rEnd=" + stats.radiusFinal.ToString("0.###") +
            " | rMax=" + stats.maxRadius.ToString("0.###") +
            " | localPosition=" + stats.localPosition +
            " | worldPosition=" + stats.worldPosition +
            " | localRotation=" + stats.localRotation.eulerAngles +
            " | localScale=" + stats.localScale +
            " | parentLossyScale=" + stats.parentLossyScale +
            " | localBounds=" + stats.localBounds +
            " | worldBounds=" + stats.worldBounds;
    }

    private Color ResolveContinuousCoreColor(float temperature, float downstreamT, float alphaScale)
    {
        float tempT = GetPlumeTemperatureT(temperature);
        Color color = Color.Lerp(new Color(1f, 0.8f, 0.08f, 1f), Color.white, Mathf.Lerp(0.75f, 0.18f, downstreamT) * tempT);
        color = Color.Lerp(color, new Color(1f, 0.45f, 0.04f, 1f), Mathf.SmoothStep(0.35f, 1f, downstreamT));
        color.a = Mathf.Lerp(alphaScale, 0.02f, Mathf.SmoothStep(0f, 1f, downstreamT));
        return color;
    }

    private Color ResolveContinuousPlumeColor(float temperature, float downstreamT, float alphaScale, bool haloLayer)
    {
        float tempT = GetPlumeTemperatureT(temperature);
        Color near = haloLayer
            ? new Color(1f, 0.38f, 0.04f, 1f)
            : new Color(1f, 0.68f, 0.05f, 1f);
        Color far = haloLayer
            ? new Color(0.9f, 0.08f, 0.02f, 1f)
            : new Color(1f, 0.18f, 0.02f, 1f);
        Color color = Color.Lerp(near, far, Mathf.SmoothStep(0f, 1f, downstreamT));
        color = Color.Lerp(color, Color.white, haloLayer ? 0f : Mathf.Lerp(0.18f, 0f, downstreamT) * tempT);
        color.a = Mathf.Lerp(alphaScale, 0.01f, Mathf.SmoothStep(0f, 1f, downstreamT));
        return color;
    }

    private void SetContinuousPlumeVisible(bool visible)
    {
        if (plumeMeshRoot != null)
            plumeMeshRoot.gameObject.SetActive(visible);
        if (plumeMeshCoreRenderer != null)
            plumeMeshCoreRenderer.enabled = visible;
        if (plumeMeshMainRenderer != null)
            plumeMeshMainRenderer.enabled = visible;
        if (plumeMeshHaloRenderer != null)
            plumeMeshHaloRenderer.enabled = visible;
    }

    private void DestroyContinuousPlumeMesh(MeshFilter filter)
    {
        if (filter == null || filter.sharedMesh == null)
            return;

        Mesh mesh = filter.sharedMesh;
        filter.sharedMesh = null;
        DestroyOwnedObject(mesh);
    }

    private void EnsureExternalPlumeParticlesLive()
    {
        if (currentState != FlowViewState.EngineOverview)
            return;

        if (plumeParticleSystem == null || plumeParticles == null)
            return;

        MaintainExternalPlumeOutletCoverage();
        plumeParticleSystem.SetParticles(plumeParticles, plumeParticles.Length);

        if (plumeCoreParticleSystem != null && plumeCoreParticles != null)
            plumeCoreParticleSystem.SetParticles(plumeCoreParticles, plumeCoreParticles.Length);
    }

    private void EnsureInternalParticlesLive()
    {
        if (currentState != FlowViewState.NozzleInspection)
            return;

        if (particleSystem == null || particleRenderer == null || !particleShaderSupported)
            return;

        int expectedCount = GetInternalInspectionParticleCount();
        if (particles == null || seeds == null || particles.Length != expectedCount || seeds.Length != expectedCount)
            ResetParticles();

        RecolorInternalParticles();
        particleSystem.SetParticles(particles, particles.Length);
        particleRenderer.enabled = true;
    }

    private void RecolorInternalParticles()
    {
        if (particles == null || seeds == null)
            return;

        int count = Mathf.Min(particles.Length, seeds.Length);
        for (int i = 0; i < count; i++)
        {
            float scalarValue = SampleInternalScalar(seeds[i].physicalX, seeds[i].radiusT);
            particles[i].startColor = ResolveInternalParticleColor(scalarValue, seeds[i].physicalX, seeds[i].radiusT);
        }
    }

    private int GetInternalInspectionParticleCount()
    {
        return Mathf.Clamp(InternalInspectionParticleCount, 120, 180);
    }

    private void MaintainExternalPlumeOutletCoverage()
    {
        int outerConnectionCount = plumeParticles == null || plumeSeeds == null
            ? 0
            : Mathf.Min(96, Mathf.Min(plumeParticles.Length, plumeSeeds.Length));
        for (int i = 0; i < outerConnectionCount; i++)
        {
            ParticleSeed seed = plumeSeeds[i];
            float downstreamT = Mathf.Clamp01(Mathf.Lerp(0f, 0.035f, outerConnectionCount <= 1 ? 0f : (float)i / (outerConnectionCount - 1)) +
                (Hash01(i, 4.7f) - 0.5f) * 0.012f);
            seed.physicalX = GetPlumePhysicalX(downstreamT);
            seed.radiusT = Mathf.Lerp(0f, 0.36f, Mathf.Sqrt(Hash01(i, 8.3f)));
            seed.angle = Mathf.PI * 2f * Hash01(i, 12.1f);
            plumeSeeds[i] = seed;
            plumeParticles[i].position = GetPlumeParticlePosition(seed);
            plumeParticles[i].velocity = GetPlumeVelocityVector(seed.physicalX, seed.radiusT, 0.85f);
            plumeParticles[i].startSize = Mathf.Lerp(0.032f, 0.08f, downstreamT) * Mathf.Lerp(0.85f, 1.08f, seed.radiusT);
            plumeParticles[i].startColor = ResolvePlumeColor(
                SamplePlumeScalar(seed.physicalX, seed.radiusT),
                downstreamT,
                seed.radiusT);
        }

        int coreConnectionCount = plumeCoreParticles == null || plumeCoreSeeds == null
            ? 0
            : Mathf.Min(128, Mathf.Min(plumeCoreParticles.Length, plumeCoreSeeds.Length));
        float coreExtentT = GetCoreExtentT();
        for (int i = 0; i < coreConnectionCount; i++)
        {
            ParticleSeed seed = plumeCoreSeeds[i];
            float downstreamT = Mathf.Clamp01(Mathf.Lerp(0f, 0.028f, coreConnectionCount <= 1 ? 0f : (float)i / (coreConnectionCount - 1)) +
                (Hash01(i, 16.9f) - 0.5f) * 0.009f);
            seed.physicalX = GetPlumePhysicalX(downstreamT * coreExtentT);
            seed.radiusT = Mathf.Lerp(0f, 0.18f, Mathf.Pow(Hash01(i, 21.4f), 1.35f));
            seed.angle = Mathf.PI * 2f * Hash01(i, 27.2f);
            plumeCoreSeeds[i] = seed;
            plumeCoreParticles[i].position = GetPlumeParticlePosition(seed);
            plumeCoreParticles[i].velocity = GetPlumeVelocityVector(seed.physicalX, seed.radiusT, 1.45f);
            plumeCoreParticles[i].startSize = Mathf.Lerp(0.024f, 0.052f, downstreamT) * Mathf.Lerp(0.85f, 1.02f, seed.radiusT);
            plumeCoreParticles[i].startColor = ResolvePlumeCoreColor(
                SamplePlumeScalar(seed.physicalX, seed.radiusT),
                downstreamT,
                seed.radiusT);
        }
    }

    private void LogFlowParticleLive()
    {
        if (loggedFlowParticleLive)
            return;

        loggedFlowParticleLive = true;
        Debug.Log("[FLOW PARTICLE LIVE] outerLive=" + (plumeParticleSystem == null ? 0 : plumeParticleSystem.particleCount) +
            " | coreLive=" + (plumeCoreParticleSystem == null ? 0 : plumeCoreParticleSystem.particleCount) +
            " | outerArray=" + (plumeParticles == null ? 0 : plumeParticles.Length) +
            " | coreArray=" + (plumeCoreParticles == null ? 0 : plumeCoreParticles.Length) +
            " | playingOuter=" + (plumeParticleSystem != null && plumeParticleSystem.isPlaying) +
            " | playingCore=" + (plumeCoreParticleSystem != null && plumeCoreParticleSystem.isPlaying));
    }

    private Vector3 GetParticlePosition(ParticleSeed seed)
    {
        float physicalX = seed.physicalX;
        if (importedNozzleBounds.size != Vector3.zero && sceneRoot != null)
        {
            float physicalMinX = -NozzleMeshUtility.ConvergingLength;
            float physicalMaxX = latestGeometry.diffuserLength;
            float axialT = Mathf.InverseLerp(physicalMinX, physicalMaxX, physicalX);
            float physicalRadius = NozzleMeshUtility.GetPhysicalRadius(physicalX, latestGeometry);
            float maxPhysicalRadius = Mathf.Max(
                0.001f,
                NozzleMeshUtility.GetPhysicalRadius(physicalMinX, latestGeometry),
                NozzleMeshUtility.GetPhysicalRadius(physicalMaxX, latestGeometry));
            float importedParticleRadius = importedNozzleRadialExtent *
                Mathf.Clamp01(physicalRadius / maxPhysicalRadius) *
                seed.radiusT *
                0.82f;
            float axialOffset = Mathf.Lerp(-importedNozzleAxisExtent, importedNozzleAxisExtent, axialT);
            Vector3 radialOffset = (Mathf.Cos(seed.angle) * importedNozzleRadialAWorld +
                Mathf.Sin(seed.angle) * importedNozzleRadialBWorld) * importedParticleRadius;
            Vector3 world = importedNozzleBounds.center +
                importedNozzleAxisWorld * axialOffset +
                radialOffset;
            return sceneRoot.InverseTransformPoint(world);
        }

        float x = NozzleMeshUtility.PhysicalToMeshX(physicalX, latestGeometry);
        float radius = NozzleMeshUtility.GetPhysicalRadius(physicalX, latestGeometry);
        return new Vector3(
            x,
            Mathf.Cos(seed.angle) * radius * seed.radiusT,
            Mathf.Sin(seed.angle) * radius * seed.radiusT);
    }

    private Vector3 GetPlumeParticlePosition(ParticleSeed seed)
    {
        float displayDownstream = Mathf.Max(0f, seed.physicalX - firstPlumeSampleX) *
            Mathf.Max(0.01f, externalPlumeVisualAxialScale) *
            plumeLengthScale;
        float plumePhysicalRadius = GetPlumePhysicalRadius(seed.physicalX);
        float plumeSpread = GetDisplayPlumeRadius(plumePhysicalRadius) * seed.radiusT;
        Vector3 axis = exhaustDirectionLocal.sqrMagnitude < 0.0001f ? Vector3.down : exhaustDirectionLocal.normalized;
        Vector3 radialA = Vector3.Cross(axis, Vector3.up);
        if (radialA.sqrMagnitude < 0.0001f)
            radialA = Vector3.Cross(axis, Vector3.forward);
        radialA.Normalize();
        Vector3 radialB = Vector3.Cross(axis, radialA).normalized;
        Vector3 radialOffset = (Mathf.Cos(seed.angle) * radialA + Mathf.Sin(seed.angle) * radialB) *
            plumeSpread;
        return axis * displayDownstream + radialOffset;
    }

    private void UpdateInternalParticle(int index, float dt)
    {
        ParticleSeed seed = seeds[index];
        float radius = NozzleMeshUtility.GetPhysicalRadius(seed.physicalX, latestGeometry) * seed.radiusT;
        ThreeDCFDSample sample;
        bool sampled = false;
        float speedT = 0.35f;
        float axialDirection = 1f;
        float scalarValue = 0f;
        float radialVelocityT = 0f;
        if (cfdSampler != null && cfdSampler.TrySample(seed.physicalX, radius, out sample))
        {
            sampled = true;
            speedT = Mathf.InverseLerp(cachedVelocityMin, cachedVelocityMax, sample.GetScalar(CFDScalarFieldRenderer.ScalarField.Velocity));
            axialDirection = Mathf.Sign(Mathf.Max(0.001f, sample.velocityX));
            scalarValue = sample.GetScalar(selectedScalar);
            radialVelocityT = Mathf.Clamp(sample.velocityY * 0.00035f, -0.5f, 0.5f);
        }

        float nextPhysicalX = seed.physicalX +
            axialDirection * Mathf.Lerp(2.4f, 17.5f, Mathf.Clamp01(speedT)) * dt;
        if (nextPhysicalX >= latestGeometry.diffuserLength)
        {
            ResetInternalSeed(ref seed, index);
            scalarValue = SampleInternalScalar(seed.physicalX, seed.radiusT);
        }
        else
        {
            seed.physicalX = nextPhysicalX;
            if (sampled)
                seed.radiusT = Mathf.Clamp01(seed.radiusT + radialVelocityT * dt);
            seed.angle += seed.swirl * dt;
        }

        seeds[index] = seed;
        particles[index].position = GetParticlePosition(seed);
        particles[index].velocity = GetInternalVelocityVector(seed, Mathf.Lerp(0.2f, 0.42f, Mathf.Clamp01(speedT)));
        particles[index].startSize = Mathf.Lerp(0.034f, 0.052f, Mathf.Clamp01(speedT));
        particles[index].startColor = ResolveInternalParticleColor(scalarValue, seed.physicalX, seed.radiusT);
    }

    private Vector3 GetInternalVelocityVector(ParticleSeed seed, float multiplier)
    {
        Vector3 axisWorld = importedNozzleAxisWorld.sqrMagnitude < 0.0001f
            ? Vector3.down
            : importedNozzleAxisWorld.normalized;
        Vector3 radialWorld = Mathf.Cos(seed.angle) * importedNozzleRadialAWorld +
            Mathf.Sin(seed.angle) * importedNozzleRadialBWorld;
        if (radialWorld.sqrMagnitude < 0.0001f)
            radialWorld = Vector3.right;
        radialWorld.Normalize();

        float wallRadius = Mathf.Max(0.001f, NozzleMeshUtility.GetPhysicalRadius(seed.physicalX, latestGeometry));
        ThreeDCFDSample sample;
        if (cfdSampler == null ||
            !cfdSampler.HasData ||
            !cfdSampler.TrySample(seed.physicalX, wallRadius * Mathf.Clamp01(seed.radiusT), out sample))
            return sceneRoot == null ? axisWorld * multiplier : sceneRoot.InverseTransformDirection(axisWorld * multiplier);

        float speedT = Mathf.InverseLerp(cachedVelocityMin, cachedVelocityMax, sample.speed);
        float axialMagnitude = Mathf.Max(0.12f, Mathf.Abs(sample.velocityX));
        float radialMagnitude = Mathf.Clamp(sample.velocityY / Mathf.Max(1f, axialMagnitude), -0.35f, 0.35f);
        Vector3 worldVelocity =
            axisWorld * Mathf.Sign(Mathf.Max(0.001f, sample.velocityX)) * Mathf.Lerp(2.2f, 10.5f, Mathf.Clamp01(speedT)) +
            radialWorld * radialMagnitude * 2.4f;
        worldVelocity *= Mathf.Max(0.05f, multiplier);
        return sceneRoot == null ? worldVelocity : sceneRoot.InverseTransformDirection(worldVelocity);
    }

    private Color ResolveInternalParticleColor(float scalarValue, float physicalX, float radiusT)
    {
        Color color = CFDColorMap.Evaluate(scalarValue, cachedScalarMin, cachedScalarMax, colorMap);
        float axialT = Mathf.InverseLerp(-NozzleMeshUtility.ConvergingLength, latestGeometry.diffuserLength, physicalX);
        float centerBoost = 1f - Mathf.Clamp01(radiusT);
        float brightness = selectedScalar == CFDScalarFieldRenderer.ScalarField.Mach
            ? Mathf.Lerp(1.75f, 2.9f, Mathf.SmoothStep(0f, 1f, axialT))
            : 2.15f;
        color.r = Mathf.Clamp01(color.r * brightness + 0.18f * centerBoost);
        color.g = Mathf.Clamp01(color.g * brightness + 0.22f * centerBoost);
        color.b = Mathf.Clamp01(color.b * brightness + 0.3f * centerBoost);
        color.a = Mathf.Lerp(0.84f, 1f, centerBoost);
        return color;
    }

    private float SampleInternalScalar(float physicalX, float radiusT)
    {
        if (cfdSampler == null || !cfdSampler.HasData)
            return 0f;

        float wallRadius = NozzleMeshUtility.GetPhysicalRadius(physicalX, latestGeometry);
        ThreeDCFDSample sample;
        if (!cfdSampler.TrySample(physicalX, wallRadius * Mathf.Clamp01(radiusT), out sample))
            return 0f;

        return sample.GetScalar(selectedScalar);
    }

    private void EnsureInternalScalarField()
    {
        if (sceneRoot == null || internalScalarFieldRoot != null)
            return;

        Transform existing = sceneRoot.Find("FlowInternalScalarField");
        if (existing != null)
        {
            internalScalarFieldRoot = existing;
            internalScalarFieldFilter = existing.GetComponent<MeshFilter>();
            internalScalarFieldRenderer = existing.GetComponent<MeshRenderer>();
            SetInternalScalarFieldVisible(false);
            return;
        }

        GameObject fieldObject = new GameObject("FlowInternalScalarField", typeof(MeshFilter), typeof(MeshRenderer));
        fieldObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(fieldObject, VisualizationLayerUtility.FlowLayer);
        internalScalarFieldRoot = fieldObject.transform;
        internalScalarFieldFilter = fieldObject.GetComponent<MeshFilter>();
        internalScalarFieldRenderer = fieldObject.GetComponent<MeshRenderer>();
        internalScalarFieldMaterial = CreateInternalScalarFieldMaterial();
        internalScalarFieldRenderer.sharedMaterial = internalScalarFieldMaterial;
        internalScalarFieldRenderer.enabled = false;
        fieldObject.SetActive(false);
    }

    private Material CreateInternalScalarFieldMaterial()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        Material material = new Material(shader) { name = "FlowInternalScalarFieldMaterial" };
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", Color.white);
        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 1f);
        if (material.HasProperty(SrcBlendId))
            material.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (material.HasProperty(DstBlendId))
            material.SetFloat(DstBlendId, (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty(ZWriteId))
            material.SetFloat(ZWriteId, 0f);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 20;
        material.SetOverrideTag("RenderType", "Transparent");
        return material;
    }

    private void BuildInternalScalarField()
    {
        EnsureInternalScalarField();
        if (internalScalarFieldFilter == null ||
            cfdSampler == null ||
            !cfdSampler.HasData ||
            importedNozzleBounds.size == Vector3.zero ||
            sceneRoot == null)
        {
            SetInternalScalarFieldVisible(false);
            return;
        }

        int axialCount = InternalScalarFieldAxialSections;
        int radialCount = InternalScalarFieldRadialSections;
        Vector3[] vertices = new Vector3[axialCount * radialCount];
        Vector2[] uvs = new Vector2[vertices.Length];
        Color[] colors = new Color[vertices.Length];
        int[] triangles = new int[(axialCount - 1) * (radialCount - 1) * 6];
        float minX = -NozzleMeshUtility.ConvergingLength;
        float maxX = latestGeometry.diffuserLength;

        for (int axial = 0; axial < axialCount; axial++)
        {
            float axialT = axialCount <= 1 ? 0f : (float)axial / (axialCount - 1);
            float physicalX = Mathf.Lerp(minX, maxX, axialT);
            float wallRadius = Mathf.Max(0.001f, NozzleMeshUtility.GetPhysicalRadius(physicalX, latestGeometry));
            for (int radial = 0; radial < radialCount; radial++)
            {
                float signedT = radialCount <= 1 ? 0f : Mathf.Lerp(-0.82f, 0.82f, (float)radial / (radialCount - 1));
                float radiusT = Mathf.Abs(signedT);
                int index = axial * radialCount + radial;
                vertices[index] = GetNozzleInteriorLocalPoint(physicalX, signedT, 0f);
                uvs[index] = new Vector2(axialT, radiusT);

                ThreeDCFDSample sample;
                float scalarValue = cfdSampler.TrySample(physicalX, wallRadius * radiusT, out sample)
                    ? sample.GetScalar(selectedScalar)
                    : 0f;
                Color color = CFDColorMap.Evaluate(scalarValue, cachedScalarMin, cachedScalarMax, colorMap);
                color.r = Mathf.Clamp01(color.r * 0.95f);
                color.g = Mathf.Clamp01(color.g * 0.95f);
                color.b = Mathf.Clamp01(color.b * 0.95f);
                color.a = Mathf.Lerp(0.08f, 0.18f, Mathf.Clamp01(1f - radiusT * 0.35f));
                colors[index] = color;
            }
        }

        int tri = 0;
        for (int axial = 0; axial < axialCount - 1; axial++)
        {
            for (int radial = 0; radial < radialCount - 1; radial++)
            {
                int a = axial * radialCount + radial;
                int b = axial * radialCount + radial + 1;
                int c = (axial + 1) * radialCount + radial;
                int d = (axial + 1) * radialCount + radial + 1;
                triangles[tri++] = a;
                triangles[tri++] = c;
                triangles[tri++] = b;
                triangles[tri++] = b;
                triangles[tri++] = c;
                triangles[tri++] = d;
            }
        }

        Mesh mesh = internalScalarFieldFilter.sharedMesh;
        if (mesh == null)
        {
            mesh = new Mesh { name = "FlowInternalScalarFieldMesh" };
            internalScalarFieldFilter.sharedMesh = mesh;
        }

        mesh.Clear();
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    private Vector3 GetNozzleInteriorLocalPoint(float physicalX, float signedRadiusT, float lateralRadiusT)
    {
        if (importedNozzleBounds.size == Vector3.zero || sceneRoot == null)
            return Vector3.zero;

        float physicalMinX = -NozzleMeshUtility.ConvergingLength;
        float physicalMaxX = latestGeometry.diffuserLength;
        float axialT = Mathf.InverseLerp(physicalMinX, physicalMaxX, physicalX);
        float physicalRadius = NozzleMeshUtility.GetPhysicalRadius(physicalX, latestGeometry);
        float maxPhysicalRadius = Mathf.Max(
            0.001f,
            NozzleMeshUtility.GetPhysicalRadius(physicalMinX, latestGeometry),
            NozzleMeshUtility.GetPhysicalRadius(physicalMaxX, latestGeometry));
        float importedRadius = importedNozzleRadialExtent *
            Mathf.Clamp01(physicalRadius / maxPhysicalRadius) *
            0.78f;
        float axialOffset = Mathf.Lerp(-importedNozzleAxisExtent, importedNozzleAxisExtent, axialT);
        Vector3 world = importedNozzleBounds.center +
            importedNozzleAxisWorld * axialOffset +
            importedNozzleRadialAWorld * (importedRadius * signedRadiusT) +
            importedNozzleRadialBWorld * (importedRadius * lateralRadiusT);
        return sceneRoot.InverseTransformPoint(world);
    }

    private void SetInternalScalarFieldVisible(bool visible)
    {
        if (internalScalarFieldRoot != null)
            internalScalarFieldRoot.gameObject.SetActive(visible);
        if (internalScalarFieldRenderer != null)
            internalScalarFieldRenderer.enabled = visible;
    }

    private void UpdateInspectionEducationOverlay()
    {
        bool visible = currentState == FlowViewState.NozzleInspection && isFlowPageActive && hasValidResponse;
        if (inspectionOverlayRoot != null)
            inspectionOverlayRoot.gameObject.SetActive(visible);
        if (!visible)
            return;

        int stageIndex = GetInspectionStageIndex();
        for (int i = 0; inspectionStageTexts != null && i < inspectionStageTexts.Length; i++)
        {
            bool active = i == stageIndex;
            inspectionStageTexts[i].color = active
                ? new Color(0.26f, 0.95f, 1f, 1f)
                : new Color(0.52f, 0.68f, 0.78f, 0.72f);
            inspectionStageTexts[i].fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
        }

        ThreeDCFDSample sample = SampleInspectionStage(stageIndex);
        if (inspectionValuesText != null)
        {
            inspectionValuesText.text =
                "Mach " + sample.mach.ToString("0.000") + "\n" +
                "Pressure " + (sample.pressure / 1000f).ToString("0.0") + " kPa\n" +
                "Temperature " + sample.temperature.ToString("0") + " K\n" +
                "Velocity " + sample.speed.ToString("0") + " m/s";
        }

        if (inspectionExplanationText != null)
            inspectionExplanationText.text = GetInspectionStageExplanation(stageIndex);

        if (!loggedInternalInspectionVisualization)
        {
            loggedInternalInspectionVisualization = true;
            Debug.Log("[Flow Inspection CFD] particles=" + GetInternalInspectionParticleCount() +
                " | lanes=" + InternalInspectionLaneCount +
                " | scalarField=" + InternalScalarFieldAxialSections + "x" + InternalScalarFieldRadialSections +
                " | stage=" + GetInspectionStageName(stageIndex));
        }
    }

    private int GetInspectionStageIndex()
    {
        return Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(inspectionStageProgress) * 4f), 0, 3);
    }

    private ThreeDCFDSample SampleInspectionStage(int stageIndex)
    {
        float minX = -NozzleMeshUtility.ConvergingLength;
        float maxX = latestGeometry.diffuserLength;
        float physicalX;
        switch (stageIndex)
        {
            case 1:
                physicalX = 0f;
                break;
            case 2:
                physicalX = Mathf.Lerp(0f, maxX, 0.52f);
                break;
            case 3:
                physicalX = maxX;
                break;
            case 0:
            default:
                physicalX = Mathf.Lerp(minX, 0f, 0.18f);
                break;
        }

        ThreeDCFDSample sample;
        if (cfdSampler != null && cfdSampler.HasData && cfdSampler.TrySample(physicalX, 0f, out sample))
            return sample;

        return default;
    }

    private static string GetInspectionStageName(int stageIndex)
    {
        switch (stageIndex)
        {
            case 1:
                return "THROAT";
            case 2:
                return "EXPANSION";
            case 3:
                return "EXIT";
            case 0:
            default:
                return "INLET";
        }
    }

    private static string GetInspectionStageExplanation(int stageIndex)
    {
        switch (stageIndex)
        {
            case 1:
                return "The flow accelerates near the minimum area.";
            case 2:
                return "The gas expands while velocity increases and pressure decreases.";
            case 3:
                return "The high-speed jet leaves the nozzle.";
            case 0:
            default:
                return "Flow enters the converging section.";
        }
    }

    private void UpdatePlumeParticle(int index, float dt)
    {
        ParticleSeed seed = plumeSeeds[index];
        FlowPlumeSample plumeSample;
        float speedT = 0.5f;
        float scalarValue = SamplePlumeScalar(seed.physicalX, seed.radiusT);
        float radialVelocityT = 0f;
        if (TrySamplePlume(seed.physicalX, seed.radiusT, out plumeSample))
        {
            speedT = Mathf.InverseLerp(cachedPlumeVelocityMin, cachedPlumeVelocityMax, plumeSample.speed);
            radialVelocityT = plumeSample.velocityY / Mathf.Max(1f, cachedPlumeRadialVelocityMax);
            scalarValue = useNaturalExhaustColors || selectedScalar == CFDScalarFieldRenderer.ScalarField.Temperature
                ? plumeSample.temperature
                : plumeSample.GetScalar(selectedScalar);
        }

        float plumeRange = GetPlumePhysicalRange();
        float axialDirection = TrySamplePlume(seed.physicalX, seed.radiusT, out plumeSample)
            ? Mathf.Sign(Mathf.Max(0.001f, plumeSample.velocityX))
            : 1f;
        seed.physicalX += axialDirection * plumeRange * Mathf.Lerp(0.012f, 0.055f, Mathf.Clamp01(speedT)) * plumeSpeedScale * dt;
        seed.radiusT = Mathf.Clamp01(seed.radiusT + radialVelocityT * 0.18f * plumeWidthScale * dt);
        seed.angle += seed.swirl * dt;
        if (seed.physicalX > GetPlumePhysicalMaxX())
            ResetPlumeSeed(ref seed);

        plumeSeeds[index] = seed;
        plumeParticles[index].position = GetPlumeParticlePosition(seed);
        float downstreamT = GetPlumeDownstreamT(seed.physicalX);
        plumeParticles[index].startSize = Mathf.Lerp(0.032f, 0.085f, downstreamT) * Mathf.Lerp(0.86f, 1.08f, seed.radiusT);
        plumeParticles[index].velocity = GetPlumeVelocityVector(seed.physicalX, seed.radiusT, 0.85f);
        plumeParticles[index].startColor = ResolvePlumeColor(scalarValue, downstreamT, seed.radiusT);
    }

    private void UpdatePlumeCoreParticle(int index, float dt)
    {
        ParticleSeed seed = plumeCoreSeeds[index];
        float speedT = cachedExitSpeedT;
        FlowPlumeSample plumeSample;
        if (TrySamplePlume(seed.physicalX, seed.radiusT, out plumeSample))
        {
            speedT = Mathf.InverseLerp(cachedPlumeVelocityMin, cachedPlumeVelocityMax, plumeSample.speed);
            seed.radiusT = Mathf.Clamp01(seed.radiusT + plumeSample.velocityY / Mathf.Max(1f, cachedPlumeRadialVelocityMax) * 0.08f * plumeWidthScale * dt);
        }

        seed.physicalX += GetPlumePhysicalRange() * Mathf.Lerp(0.016f, 0.07f, Mathf.Clamp01(speedT)) * plumeSpeedScale * dt;
        seed.angle += seed.swirl * dt;
        if (seed.physicalX > GetPlumePhysicalX(GetCoreExtentT()))
            ResetPlumeCoreSeed(ref seed);

        plumeCoreSeeds[index] = seed;
        plumeCoreParticles[index].position = GetPlumeParticlePosition(seed);
        float downstreamT = GetPlumeDownstreamT(seed.physicalX);
        plumeCoreParticles[index].startSize = Mathf.Lerp(0.024f, 0.058f, downstreamT) * Mathf.Lerp(0.78f, 1.02f, seed.radiusT);
        plumeCoreParticles[index].velocity = GetPlumeVelocityVector(seed.physicalX, seed.radiusT, 1.45f);
        plumeCoreParticles[index].startColor = ResolvePlumeCoreColor(SamplePlumeScalar(seed.physicalX, seed.radiusT), downstreamT, seed.radiusT);
    }

    private float GetPlumeLength()
    {
        if (plumeSampler != null && plumeSampler.HasData)
        {
            float visualLength = GetPlumePhysicalRange() * Mathf.Max(0.01f, externalPlumeVisualAxialScale);
            return Mathf.Clamp(visualLength * plumeLengthScale, 5.5f, 32f);
        }

        float baseLength = Mathf.Max(6f, latestGeometry.diffuserLength * 0.38f);
        return Mathf.Clamp(baseLength * plumeLengthScale, 5.5f, 32f);
    }

    private float GetPlumeCoreLength()
    {
        return GetPlumeLength() * Mathf.Lerp(0.42f, 0.65f, GetExitTemperatureT());
    }

    private float GetCoreExtentT()
    {
        return Mathf.Clamp01(GetPlumeCoreLength() / Mathf.Max(0.001f, GetPlumeLength()));
    }

    private float GetPlumePhysicalMinX()
    {
        if (plumeSampler != null && plumeSampler.HasData)
            return firstPlumeSampleX;

        return latestGeometry.diffuserLength;
    }

    private float GetPlumePhysicalMaxX()
    {
        return plumeSampler != null && plumeSampler.HasData
            ? plumeSampler.MaxX
            : latestGeometry.diffuserLength + GetPlumeLength();
    }

    private float GetPlumePhysicalRange()
    {
        return Mathf.Max(0.001f, GetPlumePhysicalMaxX() - GetPlumePhysicalMinX());
    }

    private float GetPlumePhysicalX(float normalizedDownstream)
    {
        return Mathf.Lerp(GetPlumePhysicalMinX(), GetPlumePhysicalMaxX(), Mathf.Clamp01(normalizedDownstream));
    }

    private float GetPlumeDownstreamT(float physicalX)
    {
        return Mathf.Clamp01(Mathf.InverseLerp(GetPlumePhysicalMinX(), GetPlumePhysicalMaxX(), physicalX));
    }

    private float GetPlumePhysicalRadius(float physicalX)
    {
        if (plumeSampler != null && plumeSampler.HasData)
            return Mathf.Max(0f, plumeSampler.GetRadiusAtX(physicalX));

        float downstreamT = GetPlumeDownstreamT(physicalX);
        return exhaustBaseRadius + downstreamT * exhaustBaseRadius * 2.2f * plumeWidthScale;
    }

    private float GetDisplayPlumeRadius(float physicalRadius)
    {
        if (plumeSampler != null && plumeSampler.HasData && plumeSampler.MaxRadius > 0f)
        {
            float maxDisplayRadius = Mathf.Max(exhaustBaseRadius * 1.45f, GetPlumeLength() * 0.24f);
            float radiusT = Mathf.Clamp01(physicalRadius / plumeSampler.MaxRadius);
            float expandedRadiusT = Mathf.Sqrt(radiusT);
            return Mathf.Max(exhaustBaseRadius * 0.35f, maxDisplayRadius * expandedRadiusT);
        }

        return Mathf.Max(exhaustBaseRadius * 0.2f, physicalRadius);
    }

    private static float GetStratifiedUnitSample(int index, int count)
    {
        if (count <= 1)
            return Random.value;

        return Mathf.Clamp01((index + Random.value) / count);
    }

    private static float Hash01(int index, float salt)
    {
        return Mathf.Repeat(Mathf.Sin(index * 12.9898f + salt * 78.233f) * 43758.5453f, 1f);
    }

    private bool TrySamplePlume(float physicalX, float radiusT, out FlowPlumeSample sample)
    {
        sample = default;
        if (plumeSampler == null || !plumeSampler.HasData)
            return false;

        float physicalRadius = GetPlumePhysicalRadius(physicalX) * Mathf.Clamp01(radiusT);
        return plumeSampler.TrySample(physicalX, physicalRadius, out sample);
    }

    private float SamplePlumeScalar(float physicalX, float radiusT)
    {
        FlowPlumeSample sample;
        if (TrySamplePlume(physicalX, radiusT, out sample))
            return useNaturalExhaustColors || selectedScalar == CFDScalarFieldRenderer.ScalarField.Temperature
                ? sample.temperature
                : sample.GetScalar(selectedScalar);

        return SampleExitScalar(radiusT);
    }

    private Vector3 GetPlumeVelocityVector(float multiplier)
    {
        return GetPlumeVelocityVector(GetPlumePhysicalMinX(), 0f, multiplier);
    }

    private Vector3 GetPlumeVelocityVector(float physicalX, float radiusT, float multiplier)
    {
        Vector3 axis = exhaustDirectionLocal.sqrMagnitude < 0.0001f ? Vector3.down : exhaustDirectionLocal.normalized;
        float speedT = cachedExitSpeedT;
        if (TrySamplePlume(physicalX, radiusT, out FlowPlumeSample sample))
            speedT = Mathf.InverseLerp(cachedPlumeVelocityMin, cachedPlumeVelocityMax, sample.speed);
        return axis * Mathf.Lerp(0.45f, 1.65f, Mathf.Clamp01(speedT)) * plumeSpeedScale * multiplier;
    }

    private Color ResolvePlumeColor(float scalarValue, float downstreamT, float radiusT)
    {
        float fade = Mathf.Lerp(0.28f, 0.01f, Mathf.SmoothStep(0f, 1f, downstreamT));
        float core = 1f - Mathf.Clamp01(radiusT);
        if (useNaturalExhaustColors || selectedScalar == CFDScalarFieldRenderer.ScalarField.Temperature)
        {
            float tempMin = cachedPlumeTemperatureMin;
            float tempMax = cachedPlumeTemperatureMax;
            float tempT = Mathf.InverseLerp(tempMin, Mathf.Approximately(tempMin, tempMax) ? tempMin + 0.0001f : tempMax, scalarValue);
            Color hot = Color.Lerp(new Color(1f, 0.2f, 0.02f, 1f), new Color(1f, 0.76f, 0.08f, 1f), tempT);
            hot = Color.Lerp(hot, Color.white, core * tempT * Mathf.Lerp(0.82f, 0.22f, downstreamT));
            hot.a = fade * Mathf.Lerp(0.22f, 0.52f, core);
            return hot;
        }

        Color mapped = CFDColorMap.Evaluate(scalarValue, cachedPlumeScalarMin, cachedPlumeScalarMax, colorMap);
        Color warmOuter = Color.Lerp(new Color(1f, 0.22f, 0.02f, 1f), new Color(1f, 0.72f, 0.08f, 1f), GetExitTemperatureT());
        if (selectedScalar == CFDScalarFieldRenderer.ScalarField.Mach ||
            selectedScalar == CFDScalarFieldRenderer.ScalarField.Pressure ||
            selectedScalar == CFDScalarFieldRenderer.ScalarField.Velocity)
            mapped = Color.Lerp(mapped, warmOuter, 0.18f * Mathf.Lerp(1f, 0.3f, downstreamT));
        else
            mapped = warmOuter;
        mapped = Color.Lerp(mapped, new Color(1f, 0.12f, 0.01f, 1f), Mathf.SmoothStep(0.35f, 1f, downstreamT));
        mapped.a = fade * Mathf.Lerp(0.18f, 0.4f, core);
        return mapped;
    }

    private Color ResolvePlumeCoreColor(float scalarValue, float downstreamT, float radiusT)
    {
        float temperatureT = useNaturalExhaustColors || selectedScalar == CFDScalarFieldRenderer.ScalarField.Temperature
            ? GetPlumeTemperatureT(scalarValue)
            : GetExitTemperatureT();
        if (!useNaturalExhaustColors && selectedScalar != CFDScalarFieldRenderer.ScalarField.Temperature)
        {
            Color mapped = CFDColorMap.Evaluate(scalarValue, cachedPlumeScalarMin, cachedPlumeScalarMax, colorMap);
            Color highlight = Color.Lerp(mapped, Color.white, Mathf.Lerp(0.42f, 0.18f, downstreamT));
            highlight.a = Mathf.Lerp(0.72f, 0.035f, Mathf.SmoothStep(0f, 1f, downstreamT)) *
                Mathf.Lerp(1f, 0.5f, Mathf.Clamp01(radiusT));
            return highlight;
        }

        Color nearNozzle = Color.Lerp(new Color(1f, 0.86f, 0.2f, 1f), Color.white, Mathf.Lerp(0.35f, 0.82f, temperatureT));
        Color farCore = Color.Lerp(new Color(1f, 0.72f, 0.06f, 1f), new Color(1f, 0.94f, 0.22f, 1f), temperatureT);
        Color color = Color.Lerp(nearNozzle, farCore, Mathf.SmoothStep(0f, 1f, downstreamT));
        color.a = Mathf.Lerp(0.44f, 0.012f, Mathf.SmoothStep(0f, 1f, downstreamT)) *
            Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(radiusT));
        return color;
    }

    private float GetExitTemperatureT()
    {
        float tempMin;
        float tempMax;
        if (!CFDColorMap.TryGetRange(latestResponse, CFDScalarFieldRenderer.ScalarField.Temperature, out tempMin, out tempMax))
            return 0.65f;
        if (Mathf.Approximately(tempMin, tempMax))
            return 0.65f;
        return Mathf.Clamp01(Mathf.InverseLerp(tempMin, tempMax, cachedExitTemperature));
    }

    private float GetPlumeTemperatureT(float temperature)
    {
        if (Mathf.Approximately(cachedPlumeTemperatureMin, cachedPlumeTemperatureMax))
            return GetExitTemperatureT();

        return Mathf.Clamp01(Mathf.InverseLerp(cachedPlumeTemperatureMin, cachedPlumeTemperatureMax, temperature));
    }

    private void ConfigureInternalSeed(ref ParticleSeed seed, int index, float axialT)
    {
        GetInternalLane(index, out float radiusT, out float angle);
        seed.physicalX = Mathf.Lerp(-NozzleMeshUtility.ConvergingLength, latestGeometry.diffuserLength, Mathf.Clamp01(axialT));
        seed.radiusT = radiusT;
        seed.angle = angle;
        seed.swirl = 0.025f * Mathf.Sin(index * 1.37f);
    }

    private void ResetInternalSeed(ref ParticleSeed seed, int index)
    {
        ConfigureInternalSeed(ref seed, index, 0f);
    }

    private static void GetInternalLane(int index, out float radiusT, out float angle)
    {
        int lane = Mathf.Abs(index) % InternalInspectionLaneCount;
        switch (lane)
        {
            case 0:
                radiusT = 0f;
                angle = 0f;
                break;
            case 1:
                radiusT = 0.24f;
                angle = 0f;
                break;
            case 2:
                radiusT = 0.24f;
                angle = Mathf.PI;
                break;
            case 3:
                radiusT = 0.48f;
                angle = 0f;
                break;
            case 4:
                radiusT = 0.48f;
                angle = Mathf.PI;
                break;
            case 5:
                radiusT = 0.72f;
                angle = 0f;
                break;
            default:
                radiusT = 0.72f;
                angle = Mathf.PI;
                break;
        }
    }

    private void PlayFlowAnimation()
    {
        isPlaying = true;
        if (currentState == FlowViewState.NozzleInspection)
            PlayParticles();
        else
            PlayPlumeParticles();
    }

    private void PauseFlowAnimation()
    {
        isPlaying = false;
        if (particleSystem != null)
            particleSystem.Pause();
        if (plumeParticleSystem != null)
            plumeParticleSystem.Pause();
        if (plumeCoreParticleSystem != null)
            plumeCoreParticleSystem.Pause();
    }

    private void DecreaseFlowSpeed()
    {
        flowSpeedIndex = Mathf.Max(0, flowSpeedIndex - 1);
        ApplyFlowSpeedMultiplier();
    }

    private void IncreaseFlowSpeed()
    {
        flowSpeedIndex = Mathf.Min(FlowSpeedMultipliers.Length - 1, flowSpeedIndex + 1);
        ApplyFlowSpeedMultiplier();
    }

    private void ApplyFlowSpeedMultiplier()
    {
        visualizationSpeedMultiplier = FlowSpeedMultipliers[Mathf.Clamp(flowSpeedIndex, 0, FlowSpeedMultipliers.Length - 1)];
        UpdateFlowSpeedLabel();
    }

    private void UpdateFlowSpeedLabel()
    {
        if (speedText != null)
            speedText.text = "Flow speed: " + visualizationSpeedMultiplier.ToString("0.##") + "x";
    }

    private void ResetPlumeSeed(ref ParticleSeed seed)
    {
        seed.physicalX = GetPlumePhysicalMinX();
        seed.radiusT = Mathf.Pow(Random.value, 0.72f) * 0.92f;
        seed.angle = Random.value * Mathf.PI * 2f;
        seed.swirl = Random.Range(-0.14f, 0.14f);
    }

    private void ResetPlumeCoreSeed(ref ParticleSeed seed)
    {
        seed.physicalX = GetPlumePhysicalMinX();
        seed.radiusT = Mathf.Pow(Random.value, 1.35f) * 0.46f;
        seed.angle = Random.value * Mathf.PI * 2f;
        seed.swirl = Random.Range(-0.08f, 0.08f);
    }

    private void SetScalar(CFDScalarFieldRenderer.ScalarField scalar)
    {
        selectedScalar = scalar;
        useNaturalExhaustColors = false;
        UpdateScalarButtonVisuals();
        Debug.Log("[Flow] Camera activation requested from SetScalar");
        if (nozzleRenderer != null && latestResponse != null && currentState != FlowViewState.NozzleInspection)
            nozzleRenderer.ApplyScalar(latestResponse, selectedScalar);
        else if (nozzleRenderer != null && currentState == FlowViewState.NozzleInspection)
            ApplyNozzleInspectionShellAppearance();
        CacheScalarRanges(latestResponse);
        CachePlumeScalarRanges();
        if (tracerWalkthrough != null)
            tracerWalkthrough.SetScalar(selectedScalar, cachedScalarMin, cachedScalarMax);
        RecolorInternalParticles();
        BuildInternalScalarField();
        UpdateInspectionEducationOverlay();
        RecolorPlumeParticles();
    }

    private void UpdateScalarButtonVisuals()
    {
        SetButtonSelected(machButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Mach);
        SetButtonSelected(pressureButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Pressure);
        SetButtonSelected(temperatureButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Temperature);
        SetButtonSelected(velocityButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Velocity);
    }

    private void SetButtonSelected(Button button, bool selected)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image == null)
            return;

        image.color = selected
            ? new Color(0.04f, 0.68f, 0.82f, 1f)
            : new Color(0.045f, 0.09f, 0.135f, 0.92f);
    }

    private void CacheScalarRanges(SolverResponse response)
    {
        float min;
        float max;
        CFDColorMap.TryGetRange(response, selectedScalar, out min, out max);
        cachedScalarMin = min;
        cachedScalarMax = max;

        if (!CFDColorMap.TryGetRange(response, CFDScalarFieldRenderer.ScalarField.Velocity, out min, out max))
        {
            min = 0f;
            max = 1f;
        }

        if (Mathf.Approximately(min, max))
            max = min + 0.0001f;

        cachedVelocityMin = min;
        cachedVelocityMax = max;
    }

    private void CachePlumeScalarRanges()
    {
        cachedPlumeScalarMin = cachedScalarMin;
        cachedPlumeScalarMax = cachedScalarMax;
        cachedPlumeVelocityMin = cachedVelocityMin;
        cachedPlumeVelocityMax = cachedVelocityMax;
        cachedPlumeRadialVelocityMax = 1f;
        cachedPlumeTemperatureMin = 0f;
        cachedPlumeTemperatureMax = 1f;

        SolverPoint[] plumePoints = latestResponse == null ? null : latestResponse.plumePoints;
        if (plumePoints == null || plumePoints.Length == 0)
            return;

        float scalarMin = float.PositiveInfinity;
        float scalarMax = float.NegativeInfinity;
        float velocityMin = float.PositiveInfinity;
        float velocityMax = float.NegativeInfinity;
        float radialVelocityMax = 0f;
        float temperatureMin = float.PositiveInfinity;
        float temperatureMax = float.NegativeInfinity;

        for (int i = 0; i < plumePoints.Length; i++)
        {
            SolverPoint point = plumePoints[i];
            if (point == null)
                continue;

            AccumulateRange(GetSolverPointScalar(point, selectedScalar), ref scalarMin, ref scalarMax);
            AccumulateRange(CFDColorMap.ResolveSpeed(point), ref velocityMin, ref velocityMax);
            AccumulateRange(point.temperature, ref temperatureMin, ref temperatureMax);
            if (!float.IsNaN(point.velocityY) && !float.IsInfinity(point.velocityY))
                radialVelocityMax = Mathf.Max(radialVelocityMax, Mathf.Abs(point.velocityY));
        }

        if (!float.IsInfinity(scalarMin) && !float.IsInfinity(scalarMax))
        {
            cachedPlumeScalarMin = scalarMin;
            cachedPlumeScalarMax = Mathf.Approximately(scalarMin, scalarMax) ? scalarMin + 0.0001f : scalarMax;
        }

        if (!float.IsInfinity(velocityMin) && !float.IsInfinity(velocityMax))
        {
            cachedPlumeVelocityMin = velocityMin;
            cachedPlumeVelocityMax = Mathf.Approximately(velocityMin, velocityMax) ? velocityMin + 0.0001f : velocityMax;
        }

        if (!float.IsInfinity(temperatureMin) && !float.IsInfinity(temperatureMax))
        {
            cachedPlumeTemperatureMin = temperatureMin;
            cachedPlumeTemperatureMax = Mathf.Approximately(temperatureMin, temperatureMax) ? temperatureMin + 0.0001f : temperatureMax;
        }

        cachedPlumeRadialVelocityMax = Mathf.Max(1f, radialVelocityMax);
    }

    private static float GetSolverPointScalar(SolverPoint point, CFDScalarFieldRenderer.ScalarField scalar)
    {
        if (point == null)
            return 0f;

        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return point.pressure;
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return point.temperature;
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return CFDColorMap.ResolveSpeed(point);
            case CFDScalarFieldRenderer.ScalarField.Density:
                return point.density;
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return point.mach;
        }
    }

    private void CacheExhaustMapping()
    {
        cachedExitMach = 0f;
        cachedExitPressure = 0f;
        cachedExitTemperature = 0f;
        cachedExitVelocity = 0f;
        cachedExitSpeedT = 0.5f;
        plumeLengthScale = 1f;
        plumeWidthScale = 1f;
        plumeSpeedScale = 1f;

        if (cfdSampler == null || !cfdSampler.HasData)
            return;

        float exitX = latestGeometry.diffuserLength;
        float exitRadius = NozzleMeshUtility.GetPhysicalRadius(exitX, latestGeometry);
        ThreeDCFDSample coreSample;
        ThreeDCFDSample outerSample;
        bool hasCore = cfdSampler.TrySample(exitX, 0f, out coreSample);
        bool hasOuter = cfdSampler.TrySample(exitX, exitRadius * 0.85f, out outerSample);
        ThreeDCFDSample sample = hasCore ? coreSample : outerSample;
        if (!hasCore && !hasOuter)
            return;

        cachedExitMach = sample.mach;
        cachedExitPressure = sample.pressure;
        cachedExitTemperature = sample.temperature;
        cachedExitVelocity = sample.GetScalar(CFDScalarFieldRenderer.ScalarField.Velocity);

        float machMin;
        float machMax;
        float tempMin;
        float tempMax;
        float pressureMin;
        float pressureMax;
        CFDColorMap.TryGetRange(latestResponse, CFDScalarFieldRenderer.ScalarField.Mach, out machMin, out machMax);
        CFDColorMap.TryGetRange(latestResponse, CFDScalarFieldRenderer.ScalarField.Temperature, out tempMin, out tempMax);
        CFDColorMap.TryGetRange(latestResponse, CFDScalarFieldRenderer.ScalarField.Pressure, out pressureMin, out pressureMax);

        float velocityT = Mathf.InverseLerp(cachedVelocityMin, cachedVelocityMax, cachedExitVelocity);
        float machT = Mathf.InverseLerp(machMin, Mathf.Approximately(machMin, machMax) ? machMin + 0.0001f : machMax, cachedExitMach);
        float pressureExpansionT = 1f - Mathf.InverseLerp(pressureMin, Mathf.Approximately(pressureMin, pressureMax) ? pressureMin + 0.0001f : pressureMax, cachedExitPressure);
        float radialVelocityT = 0f;
        if (hasOuter)
            radialVelocityT = Mathf.Clamp01(Mathf.Abs(outerSample.velocityY) / Mathf.Max(1f, Mathf.Abs(outerSample.velocityX)));

        cachedExitSpeedT = Mathf.Clamp01(velocityT);
        plumeLengthScale = Mathf.Clamp(0.75f + velocityT * 0.65f + machT * 0.25f, 0.7f, 1.75f);
        plumeWidthScale = Mathf.Clamp(0.75f + pressureExpansionT * 0.38f + radialVelocityT * 0.55f + velocityT * 0.18f, 0.65f, 1.65f);
        plumeSpeedScale = Mathf.Clamp(0.7f + velocityT * 1.15f + machT * 0.25f, 0.7f, 2.1f);

        if (!loggedFlowExhaustMap)
        {
            loggedFlowExhaustMap = true;
            SolverRequest input = latestResponse == null ? null : latestResponse.input;
            Debug.Log("[FLOW EXHAUST MAP] " +
                "inputP0=" + (input == null ? "-" : input.inletPressureBar.ToString("0.0")) +
                " | inputT0=" + (input == null ? "-" : input.inletTemperatureK.ToString("0")) +
                " | inlet=" + (latestResponse == null || latestResponse.metadata == null ? "-" : latestResponse.metadata.inletBoundaryCondition) +
                " | exitMach=" + cachedExitMach.ToString("0.###") +
                " | exitPressure=" + cachedExitPressure.ToString("0.###") +
                " | exitTemperature=" + cachedExitTemperature.ToString("0.###") +
                " | exitVelocity=" + cachedExitVelocity.ToString("0.###") +
                " | plumeLengthScale=" + plumeLengthScale.ToString("0.###") +
                " | plumeWidthScale=" + plumeWidthScale.ToString("0.###") +
                " | plumeSpeedScale=" + plumeSpeedScale.ToString("0.###"));
        }
    }

    private void ConfigureTracerWalkthrough()
    {
        if (tracerWalkthrough == null || cfdSampler == null)
            return;

        tracerWalkthrough.SetData(
            latestGeometry,
            latestResponse,
            cfdSampler,
            importedNozzleBounds,
            importedNozzleAxisWorld,
            importedNozzleRadialAWorld,
            importedNozzleRadialBWorld,
            importedNozzleAxisExtent,
            importedNozzleRadialExtent,
            exhaustOriginLocal,
            exhaustDirectionLocal,
            exhaustBaseRadius,
            externalPlumeVisualAxialScale,
            plumeLengthScale,
            plumeWidthScale,
            selectedScalar,
            cachedScalarMin,
            cachedScalarMax);
    }

    private void RecolorPlumeParticles()
    {
        if (plumeParticles == null || plumeSeeds == null || plumeParticleSystem == null)
            return;

        for (int i = 0; i < plumeParticles.Length && i < plumeSeeds.Length; i++)
        {
            ParticleSeed seed = plumeSeeds[i];
            float downstreamT = GetPlumeDownstreamT(seed.physicalX);
            plumeParticles[i].startColor = ResolvePlumeColor(
                SamplePlumeScalar(seed.physicalX, seed.radiusT),
                downstreamT,
                seed.radiusT);
        }

        plumeParticleSystem.SetParticles(plumeParticles, plumeParticles.Length);

        if (plumeCoreParticles == null || plumeCoreSeeds == null || plumeCoreParticleSystem == null)
            return;

        for (int i = 0; i < plumeCoreParticles.Length && i < plumeCoreSeeds.Length; i++)
        {
            ParticleSeed seed = plumeCoreSeeds[i];
            float downstreamT = GetPlumeDownstreamT(seed.physicalX);
            plumeCoreParticles[i].startColor = ResolvePlumeCoreColor(
                SamplePlumeScalar(seed.physicalX, seed.radiusT),
                downstreamT,
                seed.radiusT);
        }

        plumeCoreParticleSystem.SetParticles(plumeCoreParticles, plumeCoreParticles.Length);
    }

    private float SampleExitScalar(float radiusT)
    {
        float fallback;
        switch (selectedScalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                fallback = cachedExitPressure;
                break;
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                fallback = cachedExitTemperature;
                break;
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                fallback = cachedExitVelocity;
                break;
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                fallback = cachedExitMach;
                break;
        }
        if (cfdSampler == null || !cfdSampler.HasData)
            return fallback;

        float exitRadius = NozzleMeshUtility.GetPhysicalRadius(latestGeometry.diffuserLength, latestGeometry);
        ThreeDCFDSample sample;
        if (!cfdSampler.TrySample(latestGeometry.diffuserLength, exitRadius * Mathf.Clamp01(radiusT), out sample))
            return fallback;

        return sample.GetScalar(selectedScalar);
    }

    private void EnterNozzleInspection()
    {
        if (currentState == FlowViewState.NozzleInspection)
            return;

        currentState = FlowViewState.NozzleInspection;
        inspectionStageProgress = 0f;
        if (cameraController != null)
            cameraController.SetInspectEnabled(false);
        if (tracerWalkthrough != null)
            tracerWalkthrough.ResetWalkthrough();
        UpdateFlowStateVisuals(true);
    }

    private void ReturnToEngineOverview()
    {
        if (currentState == FlowViewState.EngineOverview)
            return;

        currentState = FlowViewState.EngineOverview;
        if (cameraController != null)
            cameraController.SetInspectEnabled(false);
        UpdateFlowStateVisuals(true);
    }

    private void UpdateFlowStateVisuals(bool animateCamera)
    {
        bool inspection = currentState == FlowViewState.NozzleInspection;
        EnsureRocketVisibleRuntimeState();
        SetImportedRocketInspectionVisuals(inspection);
        if (inspectionSceneRoot != null)
            inspectionSceneRoot.gameObject.SetActive(inspection && isFlowPageActive && hasValidResponse);
        if (nozzleRenderer != null)
        {
            SetNozzleOpacity(1f);
            nozzleRenderer.gameObject.SetActive(false);
        }

        if (particleRenderer != null)
            particleRenderer.enabled = false;
        if (plumeParticleRenderer != null)
            plumeParticleRenderer.enabled = !inspection && isFlowPageActive && rocketVisibleReady;
        if (plumeCoreParticleRenderer != null)
            plumeCoreParticleRenderer.enabled = !inspection && isFlowPageActive && rocketVisibleReady;
        SetContinuousPlumeVisible(!inspection && isFlowPageActive && rocketVisibleReady);
        if (tracerWalkthrough != null)
            tracerWalkthrough.SetVisible(false);

        if (inspection)
        {
            if (plumeParticleSystem != null)
                plumeParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (plumeCoreParticleSystem != null)
                plumeCoreParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            EnsureInternalParticlesLive();
            if (isPlaying)
                PlayParticles();
        }
        else
        {
            StopInternalParticles();
            if (tracerWalkthrough != null)
                tracerWalkthrough.SetVisible(false);
            RefreshRocketReadiness("UpdateFlowStateVisuals");
            if (plumeParticles == null)
                ResetPlumeParticles();
            EnsureExternalPlumeParticlesLive();
            if (isPlaying && isFlowPageActive)
                PlayPlumeParticles();
            if (isFlowPageActive)
                LogFlowPlumeCheck();
        }

        if (backButton != null)
            backButton.gameObject.SetActive(inspection);
        SetInternalScalarFieldVisible(inspection && isFlowPageActive && hasValidResponse);
        UpdateInspectionEducationOverlay();
        if (hintText != null)
            hintText.text = inspection
                ? "Internal nozzle flow inspection. Back returns to the engine overview."
                : "Click nozzle to inspect internal flow. Exhaust plume is a CFD-driven visualization mapping.";

        FrameFlowCamera(inspection, animateCamera);
    }

    private void SetImportedRocketInspectionVisuals(bool inspection)
    {
        if (rocketInstance == null)
            return;

        if (rocketExhaustPlaceholder != null)
            SetRenderersEnabled(rocketExhaustPlaceholder, false);

        if (!inspection)
        {
            SetInspectionLightsActive(false);
            EnableRocketRenderers();
            ApplyMaterialAlpha(rocketBodyMaterial, 1f);
            ApplyMaterialAlpha(rocketNoseMaterial, 1f);
            ApplyMaterialAlpha(rocketEngineMaterial, 1f);
            ApplyMaterialAlpha(rocketFinMaterial, 1f);
            ApplyImportedNozzleOverviewMaterial();
            return;
        }

        EnsureInspectionLights();
        SetInspectionLightsActive(true);
        Renderer[] renderers = rocketInstance.GetComponentsInChildren<Renderer>(true);
        int visibleNozzleRenderers = 0;
        int hiddenRocketRenderers = 0;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
                continue;

            if (IsChildNamed(renderer.transform, "ExhaustPlume"))
            {
                renderer.enabled = false;
                continue;
            }

            bool keepNozzleVisible = IsUnderTransform(renderer.transform, rocketNozzle);
            renderer.enabled = keepNozzleVisible;
            if (keepNozzleVisible)
                visibleNozzleRenderers++;
            else
                hiddenRocketRenderers++;
        }

        ApplyImportedNozzleInspectionMaterial();
        if (!loggedImportedNozzleInspection)
        {
            loggedImportedNozzleInspection = true;
            Debug.Log("[Flow Inspection] Using imported nozzle only | nozzlePath=" + GetHierarchyPath(rocketNozzle) +
                " | visibleNozzleRenderers=" + visibleNozzleRenderers +
                " | hiddenRocketRenderers=" + hiddenRocketRenderers +
                " | proceduralFlowNozzleActive=" + (nozzleRenderer != null && nozzleRenderer.gameObject.activeInHierarchy) +
                " | importedNozzleBounds=" + importedNozzleBounds);
        }
    }

    private static bool IsUnderTransform(Transform child, Transform possibleParent)
    {
        if (child == null || possibleParent == null)
            return false;

        while (child != null)
        {
            if (child == possibleParent)
                return true;
            child = child.parent;
        }

        return false;
    }

    private void FrameFlowCamera(bool inspection, bool animate)
    {
        if (renderCamera == null)
            return;

        if (inspection && cameraController != null)
        {
            renderCamera.fieldOfView = 34f;
            Bounds nozzleBounds = importedNozzleBounds.size == Vector3.zero
                ? CalculateRendererBounds(rocketNozzle, false)
                : importedNozzleBounds;
            if (nozzleBounds.size == Vector3.zero)
            {
                Debug.LogError("[Flow Rocket] Cannot frame Flow inspection camera: imported nozzle bounds are invalid/zero.");
                return;
            }

            Vector3 startPosition = renderCamera.transform.position;
            Quaternion startRotation = renderCamera.transform.rotation;
            Vector3 inspectionTarget = nozzleBounds.center;
            Quaternion framedRotation = Quaternion.Euler(18f, 32f, 0f);
            float aspect = GetFlowCameraAspect();
            float verticalFov = renderCamera.fieldOfView * Mathf.Deg2Rad;
            float horizontalFov = 2f * Mathf.Atan(Mathf.Tan(verticalFov * 0.5f) * Mathf.Max(0.01f, aspect));
            Vector2 projectedSize = GetProjectedBoundsSize(nozzleBounds, framedRotation * Vector3.right, framedRotation * Vector3.up);
            float distanceForWidth = (projectedSize.x * 0.5f) / (Mathf.Tan(horizontalFov * 0.5f) * 0.68f);
            float distanceForHeight = (projectedSize.y * 0.5f) / (Mathf.Tan(verticalFov * 0.5f) * 0.62f);
            float inspectionDistance = Mathf.Max(1.2f, Mathf.Max(distanceForWidth, distanceForHeight));
            Vector3 framedPosition = inspectionTarget + framedRotation * new Vector3(0f, 0f, -inspectionDistance);
            renderCamera.nearClipPlane = Mathf.Max(0.01f, inspectionDistance - nozzleBounds.extents.magnitude * 3f);
            renderCamera.farClipPlane = inspectionDistance + nozzleBounds.extents.magnitude * 4f;

            if (animate)
            {
                renderCamera.transform.position = startPosition;
                renderCamera.transform.rotation = startRotation;
                cameraStartPosition = startPosition;
                cameraStartRotation = startRotation;
                cameraTargetPosition = framedPosition;
                cameraTargetRotation = framedRotation;
                cameraTransitionT = 0f;
                cameraTransitionActive = true;
            }
            else
            {
                renderCamera.transform.position = framedPosition;
                renderCamera.transform.rotation = framedRotation;
            }

            if (cameraPivot != null)
                cameraPivot.position = inspectionTarget;

            if (!loggedInspectionDiagnostics)
            {
                loggedInspectionDiagnostics = true;
                Debug.Log("[Flow Inspection] Imported nozzle bounds=" + nozzleBounds +
                    " | nozzlePath=" + GetHierarchyPath(rocketNozzle) +
                    " | cameraTarget=" + inspectionTarget +
                    " | cameraDistance=" + inspectionDistance.ToString("0.###") +
                    " | fov=" + renderCamera.fieldOfView.ToString("0.###") +
                    " | cameraPosition=" + framedPosition +
                    " | cameraRotation=" + framedRotation.eulerAngles);
            }

            return;
        }

        Bounds bounds;
        if (!inspection && rocketInstance != null && rocketBounds.size != Vector3.zero)
        {
            if (!animate)
            {
                FrameRocketOnlyCamera();
                LogRocketCameraDiagnostics(lastRocketFrameBounds.center);
                return;
            }

            Vector3 startPosition = renderCamera.transform.position;
            Quaternion startRotation = renderCamera.transform.rotation;
            FrameRocketOnlyCamera();
            cameraTargetPosition = renderCamera.transform.position;
            cameraTargetRotation = renderCamera.transform.rotation;
            renderCamera.transform.position = startPosition;
            renderCamera.transform.rotation = startRotation;
            cameraStartPosition = startPosition;
            cameraStartRotation = startRotation;
            cameraTransitionT = 0f;
            cameraTransitionActive = true;
            LogRocketCameraDiagnostics(lastRocketFrameBounds.center);
            return;
        }

        if (inspection)
        {
            bounds = nozzleRenderer != null ? nozzleRenderer.RendererBounds : CalculateNozzleInspectionWalkthroughBounds();
        }
        else if (importedNozzleBounds.size != Vector3.zero)
        {
            bounds = importedNozzleBounds;
        }
        else if (nozzleRenderer != null)
        {
            bounds = nozzleRenderer.RendererBounds;
        }
        else
        {
            bounds = new Bounds(Vector3.zero, Vector3.one);
        }

        if (bounds.size == Vector3.zero)
        {
            Debug.LogError("[Flow Rocket] Cannot frame Flow camera: renderer bounds are invalid/zero.");
            return;
        }

        Vector3 target;
        Vector3 position;
        Quaternion rotation;
        if (inspection)
            CalculateNozzleInspectionCameraPose(bounds, out target, out position, out rotation);
        else
        {
            target = bounds.center;
            float radius = Mathf.Max(1f, bounds.extents.magnitude);
            rotation = Quaternion.Euler(18f, 38f, 0f);
            float distance = radius * 1.85f;
            position = target + rotation * new Vector3(0f, 0f, -distance);
        }

        if (!animate)
        {
            if (cameraPivot != null)
                cameraPivot.position = target;
            renderCamera.transform.position = position;
            renderCamera.transform.rotation = rotation;
            if (!inspection)
            {
                LogRocketCameraDiagnostics(target);
                Debug.Log("[Flow Rocket] Camera framed");
            }
            return;
        }

        cameraStartPosition = renderCamera.transform.position;
        cameraStartRotation = renderCamera.transform.rotation;
        cameraTargetPosition = position;
        cameraTargetRotation = rotation;
        cameraTransitionT = 0f;
        cameraTransitionActive = true;
        if (cameraPivot != null)
            cameraPivot.position = target;
        if (!inspection)
        {
            LogRocketCameraDiagnostics(target);
            Debug.Log("[Flow Rocket] Camera framed");
        }
    }

    private void CalculateNozzleInspectionCameraPose(Bounds bounds, out Vector3 target, out Vector3 position, out Quaternion rotation)
    {
        rotation = Quaternion.Euler(18f, 38f, 0f);
        target = bounds.center;

        float aspect = GetFlowCameraAspect();
        float verticalFov = renderCamera.fieldOfView * Mathf.Deg2Rad;
        float horizontalFov = 2f * Mathf.Atan(Mathf.Tan(verticalFov * 0.5f) * Mathf.Max(0.01f, aspect));
        Vector2 projectedSize = GetProjectedBoundsSize(bounds, rotation * Vector3.right, rotation * Vector3.up);
        float distanceForWidth = (projectedSize.x * 0.5f) / (Mathf.Tan(horizontalFov * 0.5f) * 0.72f);
        float distanceForHeight = (projectedSize.y * 0.5f) / (Mathf.Tan(verticalFov * 0.5f) * 0.72f);
        float distance = Mathf.Max(1.2f, Mathf.Max(distanceForWidth, distanceForHeight));
        position = target + rotation * new Vector3(0f, 0f, -distance);
        renderCamera.nearClipPlane = 0.01f;
        renderCamera.farClipPlane = Mathf.Max(30f, distance + bounds.extents.magnitude * 4f);

        if (!loggedInspectionDiagnostics)
        {
            loggedInspectionDiagnostics = true;
            Debug.Log("[Flow Inspection] Camera target=" + target +
                " | bounds center=" + bounds.center +
                " | bounds size=" + bounds.size +
                " | rotation=" + rotation.eulerAngles +
                " | projected=" + projectedSize +
                " | distance=" + distance.ToString("0.###"));
        }
    }

    private Bounds CalculateNozzleInspectionWalkthroughBounds()
    {
        float physicalMinX = cfdSampler != null && cfdSampler.HasData
            ? cfdSampler.MinX
            : -NozzleMeshUtility.ConvergingLength;
        float physicalMaxX = cfdSampler != null && cfdSampler.HasData
            ? cfdSampler.MaxX
            : latestGeometry.diffuserLength;
        float minX = NozzleMeshUtility.PhysicalToMeshX(physicalMinX, latestGeometry);
        float exitX = NozzleMeshUtility.PhysicalToMeshX(physicalMaxX, latestGeometry);
        float plumeDisplayLength = NozzleInspectionPlumeDisplayLength;
        if (latestResponse != null && latestResponse.metadata != null && latestResponse.metadata.plumeEnabled)
            plumeDisplayLength = Mathf.Clamp(latestResponse.metadata.plumeLength * externalPlumeVisualAxialScale * NozzleInspectionPlumeDisplayFraction, 10f, 24f);
        float maxX = exitX + plumeDisplayLength;
        float maxRadius = Mathf.Max(
            NozzleMeshUtility.GetPhysicalRadius(physicalMinX, latestGeometry),
            NozzleMeshUtility.GetPhysicalRadius(0f, latestGeometry),
            NozzleMeshUtility.GetPhysicalRadius(physicalMaxX, latestGeometry),
            1f);

        Bounds localBounds = new Bounds(
            new Vector3(0f, -(minX + maxX) * 0.5f, 0f),
            new Vector3(maxRadius * 3.2f * NozzleInspectionRadialDisplayScale, Mathf.Max(1f, maxX - minX), maxRadius * 2.2f * NozzleInspectionRadialDisplayScale));

        return sceneRoot == null
            ? localBounds
            : TransformBounds(localBounds, sceneRoot.localToWorldMatrix);
    }

    private void CalculateVerticalNozzleInspectionCameraPose(Bounds bounds, out Vector3 target, out Vector3 position, out Quaternion rotation)
    {
        Vector3 viewDirection = new Vector3(0.42f, -0.28f, -1f).normalized;
        rotation = Quaternion.LookRotation(viewDirection, Vector3.up);
        target = bounds.center;

        float aspect = GetFlowCameraAspect();
        float verticalFov = renderCamera.fieldOfView * Mathf.Deg2Rad;
        float horizontalFov = 2f * Mathf.Atan(Mathf.Tan(verticalFov * 0.5f) * Mathf.Max(0.01f, aspect));
        Vector2 projectedSize = GetProjectedBoundsSize(bounds, rotation * Vector3.right, rotation * Vector3.up);
        float distanceForWidth = (projectedSize.x * 0.5f) / (Mathf.Tan(horizontalFov * 0.5f) * 0.78f);
        float distanceForHeight = (projectedSize.y * 0.5f) / (Mathf.Tan(verticalFov * 0.5f) * 0.84f);
        float distance = Mathf.Max(3f, Mathf.Max(distanceForWidth, distanceForHeight));
        position = target - viewDirection * distance;
        renderCamera.nearClipPlane = 0.01f;
        renderCamera.farClipPlane = Mathf.Max(80f, distance + bounds.extents.magnitude * 4f);

        if (!loggedInspectionDiagnostics)
        {
            loggedInspectionDiagnostics = true;
            Debug.Log("[Flow Inspection] Vertical walkthrough camera target=" + target +
                " | bounds center=" + bounds.center +
                " | bounds size=" + bounds.size +
                " | projected=" + projectedSize +
                " | distance=" + distance.ToString("0.###"));
        }
    }

    private void ApplyNozzleInspectionShellAppearance()
    {
        if (nozzleRenderer == null || nozzleRenderer.SharedMesh == null)
            return;

        Mesh mesh = nozzleRenderer.SharedMesh;
        Color[] colors = mesh.colors;
        if (colors == null || colors.Length != mesh.vertexCount)
            colors = new Color[mesh.vertexCount];

        for (int i = 0; i < colors.Length; i++)
            colors[i] = NozzleInspectionShellColor;

        mesh.colors = colors;

        Material material = nozzleRenderer.RuntimeMaterial;
        if (material == null)
            return;

        if (material.HasProperty("_AmbientStrength"))
            material.SetFloat("_AmbientStrength", 0.72f);
        if (material.HasProperty("_DiffuseStrength"))
            material.SetFloat("_DiffuseStrength", 0.48f);
        if (material.HasProperty("_RimStrength"))
            material.SetFloat("_RimStrength", 0.34f);
    }

    private static Vector2 GetProjectedBoundsSize(Bounds bounds, Vector3 right, Vector3 up)
    {
        Vector3 center = bounds.center;
        Vector3 extents = bounds.extents;
        float minRight = float.PositiveInfinity;
        float maxRight = float.NegativeInfinity;
        float minUp = float.PositiveInfinity;
        float maxUp = float.NegativeInfinity;

        for (int x = -1; x <= 1; x += 2)
        {
            for (int y = -1; y <= 1; y += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = center + Vector3.Scale(extents, new Vector3(x, y, z));
                    float rightValue = Vector3.Dot(corner, right);
                    float upValue = Vector3.Dot(corner, up);
                    minRight = Mathf.Min(minRight, rightValue);
                    maxRight = Mathf.Max(maxRight, rightValue);
                    minUp = Mathf.Min(minUp, upValue);
                    maxUp = Mathf.Max(maxUp, upValue);
                }
            }
        }

        return new Vector2(Mathf.Max(0.001f, maxRight - minRight), Mathf.Max(0.001f, maxUp - minUp));
    }

    private static Bounds TransformBounds(Bounds bounds, Matrix4x4 matrix)
    {
        Vector3 center = bounds.center;
        Vector3 extents = bounds.extents;
        Bounds transformed = new Bounds(matrix.MultiplyPoint3x4(center), Vector3.zero);
        for (int x = -1; x <= 1; x += 2)
        {
            for (int y = -1; y <= 1; y += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = center + Vector3.Scale(extents, new Vector3(x, y, z));
                    transformed.Encapsulate(matrix.MultiplyPoint3x4(corner));
                }
            }
        }

        return transformed;
    }

    private void FrameRocketOnlyCamera()
    {
        if (renderCamera == null || sceneRoot == null)
            return;

        EnsureRenderTexture();
        renderCamera.cullingMask = VisualizationLayerUtility.FlowMask;
        renderCamera.nearClipPlane = 0.03f;
        renderCamera.fieldOfView = 32f;
        Canvas.ForceUpdateCanvases();

        CacheRocketBoundsAndExhaustOrigin();
        Bounds bounds = rocketBounds;
        if (bounds.size == Vector3.zero)
        {
            EnsureDiagnosticCube(Vector3.zero);
            bounds = CalculateRendererBounds(diagnosticCube == null ? null : diagnosticCube.transform, false);
        }

        if (bounds.size == Vector3.zero)
            bounds = new Bounds(Vector3.zero, Vector3.one);

        float aspect = GetFlowCameraAspect();
        lastExhaustSideMargin = Mathf.Max(0.01f, bounds.size.y * 0.28f);
        Bounds frameBounds = bounds;
        frameBounds.center += Vector3.down * (bounds.size.y * 0.16f);
        lastRocketFrameBounds = frameBounds;

        float verticalSize = bounds.size.y * 1.03f;
        float horizontalSize = Mathf.Max(bounds.size.x, bounds.size.z) * 1.18f;
        float verticalFov = renderCamera.fieldOfView * Mathf.Deg2Rad;
        float horizontalFov = 2f * Mathf.Atan(Mathf.Tan(verticalFov * 0.5f) * Mathf.Max(0.01f, aspect));
        float distanceForVertical = (verticalSize * 0.5f) / (Mathf.Tan(verticalFov * 0.5f) * 0.78f);
        float distanceForHorizontal = (horizontalSize * 0.5f) / Mathf.Tan(horizontalFov * 0.5f);
        float distance = Mathf.Max(4f, Mathf.Max(distanceForVertical, distanceForHorizontal));
        float depthPadding = Mathf.Max(bounds.size.z, bounds.size.y) * 0.75f;

        Vector3 target = frameBounds.center;
        renderCamera.transform.position = target + Vector3.back * distance;
        renderCamera.transform.rotation = Quaternion.LookRotation(target - renderCamera.transform.position, Vector3.up);
        renderCamera.nearClipPlane = 0.03f;
        renderCamera.farClipPlane = Mathf.Max(50f, distance + depthPadding + bounds.extents.z);
        lastRocketCameraPosition = renderCamera.transform.position;

        if (cameraPivot != null)
            cameraPivot.position = target;
    }

    private float GetFlowCameraAspect()
    {
        if (renderImage != null)
        {
            Rect rect = renderImage.rectTransform.rect;
            if (rect.width > 1f && rect.height > 1f)
                return rect.width / rect.height;
        }

        if (renderTexture != null && renderTexture.height > 0)
            return renderTexture.width / (float)renderTexture.height;

        if (renderCamera != null && renderCamera.aspect > 0f)
            return renderCamera.aspect;

        return 16f / 9f;
    }

    private void UpdateCameraTransition()
    {
        if (!cameraTransitionActive || renderCamera == null)
            return;

        cameraTransitionT += Time.deltaTime / 0.75f;
        float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cameraTransitionT));
        renderCamera.transform.position = Vector3.Lerp(cameraStartPosition, cameraTargetPosition, t);
        renderCamera.transform.rotation = Quaternion.Slerp(cameraStartRotation, cameraTargetRotation, t);
        if (cameraTransitionT >= 1f)
            cameraTransitionActive = false;
    }

    private void UpdateClickToInspect()
    {
        if (currentState != FlowViewState.EngineOverview || renderCamera == null)
            return;

        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
            return;

        Vector2 viewportPoint;
        if (!TryGetRenderViewportPoint(mouse.position.ReadValue(), out viewportPoint))
            return;

        Ray ray = renderCamera.ViewportPointToRay(new Vector3(viewportPoint.x, viewportPoint.y, 0f));
        RaycastHit hit;
        if (TryRaycastImportedNozzle(ray, out hit))
            EnterNozzleInspection();
    }

    private void UpdateHoverInspection()
    {
        if (currentState != FlowViewState.NozzleInspection || renderCamera == null || cfdSampler == null || !cfdSampler.HasData)
            return;

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        Vector2 viewportPoint;
        if (!TryGetRenderViewportPoint(mouse.position.ReadValue(), out viewportPoint))
        {
            HideHoverStatus();
            return;
        }

        Ray ray = renderCamera.ViewportPointToRay(new Vector3(viewportPoint.x, viewportPoint.y, 0f));
        RaycastHit hit;
        if (!TryRaycastImportedNozzle(ray, out hit))
        {
            HideHoverStatus();
            return;
        }

        float axialT = GetImportedNozzleAxialT(hit.point);
        float physicalX = Mathf.Lerp(cfdSampler.MinX, cfdSampler.MaxX, axialT);
        Vector3 centerAtAxial = importedNozzleBounds.center +
            importedNozzleAxisWorld *
            Mathf.Lerp(-importedNozzleAxisExtent, importedNozzleAxisExtent, axialT);
        float radialWorld = Vector3.ProjectOnPlane(hit.point - centerAtAxial, importedNozzleAxisWorld).magnitude;
        float physicalWallRadius = NozzleMeshUtility.GetPhysicalRadius(physicalX, latestGeometry);
        float radius = physicalWallRadius * Mathf.Clamp01(radialWorld / importedNozzleRadialExtent);
        ThreeDCFDSample sample;
        if (!cfdSampler.TrySample(physicalX, radius, out sample))
        {
            HideHoverStatus();
            return;
        }

        hoverInside = true;
        hoverBuilder.Length = 0;
        hoverBuilder.Append("Mach ");
        hoverBuilder.Append(sample.mach.ToString("0.000"));
        hoverBuilder.Append(" | Pressure ");
        hoverBuilder.Append(CFDScalarFieldRenderer.FormatScalarValue(sample.pressure, CFDScalarFieldRenderer.ScalarField.Pressure));
        hoverBuilder.Append(" | Temp ");
        hoverBuilder.Append(CFDScalarFieldRenderer.FormatScalarValue(sample.temperature, CFDScalarFieldRenderer.ScalarField.Temperature));
        hoverBuilder.Append(" | Velocity ");
        hoverBuilder.Append(CFDScalarFieldRenderer.FormatScalarValue(sample.speed, CFDScalarFieldRenderer.ScalarField.Velocity));
        hoverBuilder.Append(" | Axial ");
        hoverBuilder.Append(Mathf.RoundToInt(Mathf.InverseLerp(cfdSampler.MinX, cfdSampler.MaxX, physicalX) * 100f));
        hoverBuilder.Append("%");
        ShowStatus(hoverBuilder.ToString());
    }

    private float GetImportedNozzleAxialT(Vector3 worldPoint)
    {
        if (importedNozzleBounds.size == Vector3.zero || importedNozzleAxisExtent <= 0.0001f)
            return 0f;

        Vector3 inletWorld = importedNozzleBounds.center - importedNozzleAxisWorld * importedNozzleAxisExtent;
        float axialDistance = Vector3.Dot(worldPoint - inletWorld, importedNozzleAxisWorld);
        return Mathf.Clamp01(axialDistance / Mathf.Max(0.0001f, importedNozzleAxisExtent * 2f));
    }

    private bool TryRaycastImportedNozzle(Ray ray, out RaycastHit nearestHit)
    {
        nearestHit = new RaycastHit();
        if (rocketNozzleColliders == null || rocketNozzleColliders.Length == 0)
            EnsureImportedNozzleColliders();
        if (rocketNozzleColliders == null || rocketNozzleColliders.Length == 0 || renderCamera == null)
            return false;

        bool hasHit = false;
        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < rocketNozzleColliders.Length; i++)
        {
            Collider collider = rocketNozzleColliders[i];
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                continue;

            RaycastHit hit;
            if (!collider.Raycast(ray, out hit, renderCamera.farClipPlane))
                continue;

            if (hit.distance >= nearestDistance)
                continue;

            nearestHit = hit;
            nearestDistance = hit.distance;
            hasHit = true;
        }

        return hasHit;
    }

    private void HideHoverStatus()
    {
        if (!hoverInside)
            return;

        hoverInside = false;
        ShowStatus(string.Empty);
    }

    private bool TryGetRenderViewportPoint(Vector2 screenPosition, out Vector2 viewportPoint)
    {
        viewportPoint = Vector2.zero;
        if (renderImage == null)
            return false;

        RectTransform rectTransform = renderImage.rectTransform;
        Canvas canvas = rectTransform.GetComponentInParent<Canvas>();
        Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        Vector2 localPoint;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPosition, uiCamera, out localPoint))
            return false;

        Rect rect = rectTransform.rect;
        float x = Mathf.InverseLerp(rect.xMin, rect.xMax, localPoint.x);
        float y = Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y);
        if (x < 0f || x > 1f || y < 0f || y > 1f)
            return false;

        viewportPoint = new Vector2(x, y);
        return true;
    }

    private void ResetFlowAnimation()
    {
        if (currentState == FlowViewState.NozzleInspection)
        {
            inspectionStageProgress = 0f;
            ResetParticles();
            EnsureInternalParticlesLive();
            UpdateInspectionEducationOverlay();
            if (isPlaying)
                PlayParticles();
            return;
        }

        ResetPlumeParticles();
    }

    private RectTransform CreateFlowContent()
    {
        GameObject contentObject = new GameObject("FlowContent", typeof(RectTransform));
        contentObject.transform.SetParent(transform, false);
        HorizontalLayoutGroup layout = contentObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 12;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        LayoutElement element = contentObject.AddComponent<LayoutElement>();
        element.flexibleHeight = 1f;
        element.minHeight = 420f;
        return contentObject.GetComponent<RectTransform>();
    }

    private RectTransform CreateVisualizationViewport(Transform parent)
    {
        GameObject viewportObject = new GameObject("FlowVisualizationViewport", typeof(RectTransform));
        viewportObject.transform.SetParent(parent, false);
        VerticalLayoutGroup layout = viewportObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 4;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        LayoutElement element = viewportObject.AddComponent<LayoutElement>();
        element.flexibleWidth = 1f;
        element.flexibleHeight = 1f;
        element.minWidth = 640f;
        return viewportObject.GetComponent<RectTransform>();
    }

    private RectTransform CreateFlowControlPanel(Transform parent)
    {
        GameObject panelObject = new GameObject("FlowControlPanel", typeof(RectTransform), typeof(Image));
        panelObject.transform.SetParent(parent, false);
        Image image = panelObject.GetComponent<Image>();
        image.color = new Color(0.015f, 0.035f, 0.055f, 0.94f);
        image.raycastTarget = false;
        VerticalLayoutGroup layout = panelObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 12, 12);
        layout.spacing = 8;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        LayoutElement element = panelObject.AddComponent<LayoutElement>();
        element.minWidth = 200f;
        element.preferredWidth = 216f;
        element.flexibleWidth = 0f;
        return panelObject.GetComponent<RectTransform>();
    }

    private RawImage CreateRenderImage(Transform parent)
    {
        GameObject imageObject = new GameObject("FlowRenderTexture", typeof(RectTransform), typeof(RawImage));
        imageObject.transform.SetParent(parent, false);
        RawImage image = imageObject.GetComponent<RawImage>();
        image.raycastTarget = false;
        LayoutElement element = imageObject.AddComponent<LayoutElement>();
        element.flexibleHeight = 1f;
        element.flexibleWidth = 1f;
        element.minHeight = 360f;
        return image;
    }

    private void EnsureInspectionOverlay(Transform parent)
    {
        if (inspectionOverlayRoot != null || parent == null)
            return;

        GameObject overlayObject = new GameObject("NozzleInspectionEducationOverlay", typeof(RectTransform), typeof(Image));
        overlayObject.transform.SetParent(parent, false);
        inspectionOverlayRoot = overlayObject.GetComponent<RectTransform>();
        inspectionOverlayRoot.anchorMin = new Vector2(0.02f, 0.68f);
        inspectionOverlayRoot.anchorMax = new Vector2(0.34f, 0.98f);
        inspectionOverlayRoot.offsetMin = Vector2.zero;
        inspectionOverlayRoot.offsetMax = Vector2.zero;

        Image image = overlayObject.GetComponent<Image>();
        image.color = new Color(0.008f, 0.022f, 0.034f, 0.72f);
        image.raycastTarget = false;
        LayoutElement overlayLayout = overlayObject.AddComponent<LayoutElement>();
        overlayLayout.ignoreLayout = true;

        VerticalLayoutGroup layout = overlayObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 10, 10);
        layout.spacing = 7f;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        GameObject stageRow = new GameObject("StageRow", typeof(RectTransform));
        stageRow.transform.SetParent(overlayObject.transform, false);
        HorizontalLayoutGroup stageLayout = stageRow.AddComponent<HorizontalLayoutGroup>();
        stageLayout.spacing = 6f;
        stageLayout.childControlWidth = true;
        stageLayout.childControlHeight = true;
        stageLayout.childForceExpandWidth = true;
        stageLayout.childForceExpandHeight = true;
        LayoutElement stageRowLayout = stageRow.AddComponent<LayoutElement>();
        stageRowLayout.preferredHeight = 28f;

        string[] stages = { "INLET", "THROAT", "EXPANSION", "EXIT" };
        inspectionStageTexts = new TMP_Text[stages.Length];
        for (int i = 0; i < stages.Length; i++)
        {
            TMP_Text stageText = CreateText(stages[i], 10, TextAlignmentOptions.Center);
            stageText.transform.SetParent(stageRow.transform, false);
            stageText.fontStyle = FontStyles.Bold;
            stageText.enableAutoSizing = true;
            stageText.fontSizeMin = 8f;
            stageText.fontSizeMax = 10f;
            inspectionStageTexts[i] = stageText;
        }

        inspectionValuesText = CreateText("Mach - | Pressure - | Temperature - | Velocity -", 11, TextAlignmentOptions.Left);
        inspectionValuesText.transform.SetParent(overlayObject.transform, false);
        inspectionValuesText.enableWordWrapping = true;
        LayoutElement valuesLayout = inspectionValuesText.gameObject.AddComponent<LayoutElement>();
        valuesLayout.preferredHeight = 54f;

        inspectionExplanationText = CreateText("Flow enters the converging section.", 11, TextAlignmentOptions.Left);
        inspectionExplanationText.transform.SetParent(overlayObject.transform, false);
        inspectionExplanationText.color = new Color(0.78f, 0.9f, 1f, 1f);
        inspectionExplanationText.enableWordWrapping = true;
        LayoutElement explanationLayout = inspectionExplanationText.gameObject.AddComponent<LayoutElement>();
        explanationLayout.preferredHeight = 42f;

        inspectionOverlayRoot.gameObject.SetActive(false);
    }

    private void CreateSectionHeader(Transform parent, string label)
    {
        TMP_Text text = CreateText(label, 12, TextAlignmentOptions.Left);
        text.transform.SetParent(parent, false);
        text.color = new Color(0.36f, 0.9f, 1f, 1f);
        text.fontStyle = FontStyles.Bold;
        LayoutElement layout = text.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 24f;
    }

    private void CreateSpacer(Transform parent, float height)
    {
        GameObject spacer = new GameObject("Spacer", typeof(RectTransform));
        spacer.transform.SetParent(parent, false);
        LayoutElement layout = spacer.AddComponent<LayoutElement>();
        layout.preferredHeight = height;
    }

    private RectTransform CreateRow(string name, Transform parent, float height)
    {
        GameObject rowObject = new GameObject(name, typeof(RectTransform));
        rowObject.transform.SetParent(parent, false);
        HorizontalLayoutGroup layout = rowObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 8;
        LayoutElement element = rowObject.AddComponent<LayoutElement>();
        element.preferredHeight = height;
        return rowObject.GetComponent<RectTransform>();
    }

    private Button CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction action)
    {
        GameObject buttonObject = new GameObject(label + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(parent, false);
        buttonObject.GetComponent<Image>().color = new Color(0.045f, 0.09f, 0.135f, 0.92f);
        Button button = buttonObject.GetComponent<Button>();
        button.onClick.AddListener(action);
        LayoutElement layout = buttonObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 42f;
        layout.flexibleWidth = 1f;
        TMP_Text text = CreateText(label, 12, TextAlignmentOptions.Center);
        text.transform.SetParent(buttonObject.transform, false);
        Stretch(text.rectTransform);
        return button;
    }

    private TMP_Text CreateText(string value, int size, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        TMP_Text text = textObject.GetComponent<TMP_Text>();
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = new Color(0.84f, 0.93f, 1f, 1f);
        text.raycastTarget = false;
        return text;
    }

    private RectTransform EnsureRectTransform(GameObject target)
    {
        RectTransform rect = target.GetComponent<RectTransform>();
        if (rect == null)
            rect = target.AddComponent<RectTransform>();
        return rect;
    }

    private void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private void ConfigureParticleMaterial(GameObject particlesObject)
    {
        particleRenderer = particlesObject.GetComponent<ParticleSystemRenderer>();
        if (particleRenderer == null)
            return;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");

        if (shader == null)
        {
            Debug.LogError("[Flow] No compatible particle shader found.");
            particleRenderer.enabled = false;
            particleShaderSupported = false;
            return;
        }

        if (particleMaterial == null)
            particleMaterial = new Material(shader) { name = "FlowParticleMaterial" };

        if (plumeSoftTexture == null)
            plumeSoftTexture = CreateSoftParticleTexture();
        if (particleMaterial.HasProperty("_BaseMap"))
            particleMaterial.SetTexture("_BaseMap", plumeSoftTexture);
        if (particleMaterial.HasProperty("_MainTex"))
            particleMaterial.SetTexture("_MainTex", plumeSoftTexture);
        if (particleMaterial.HasProperty("_BaseColor"))
            particleMaterial.SetColor("_BaseColor", Color.white);
        if (particleMaterial.HasProperty("_Color"))
            particleMaterial.SetColor("_Color", Color.white);
        if (particleMaterial.HasProperty("_Surface"))
            particleMaterial.SetFloat("_Surface", 1f);
        if (particleMaterial.HasProperty("_Blend"))
            particleMaterial.SetFloat("_Blend", 1f);
        if (particleMaterial.HasProperty(SrcBlendId))
            particleMaterial.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (particleMaterial.HasProperty(DstBlendId))
            particleMaterial.SetFloat(DstBlendId, (float)UnityEngine.Rendering.BlendMode.One);
        if (particleMaterial.HasProperty(ZWriteId))
            particleMaterial.SetFloat(ZWriteId, 0f);
        particleMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        particleMaterial.SetOverrideTag("RenderType", "Transparent");

        particleRenderer.sharedMaterial = particleMaterial;
        particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        particleRenderer.alignment = ParticleSystemRenderSpace.View;
        particleRenderer.sortMode = ParticleSystemSortMode.Distance;
        particleRenderer.lengthScale = 0.055f;
        particleRenderer.velocityScale = 0.002f;
        particleRenderer.cameraVelocityScale = 0f;
        particleRenderer.minParticleSize = 0.001f;
        particleRenderer.maxParticleSize = 0.052f;
        particleRenderer.enabled = false;
        particleShaderSupported = shader.isSupported;
        Debug.Log("[Flow] Particle shader: " + shader.name + ", supported=" + particleShaderSupported);
        if (!particleShaderSupported)
            Debug.LogWarning("[Flow] Particle shader is unsupported; particles will remain disabled.");
    }

    private void ConfigurePlumeMaterial(GameObject particlesObject, bool coreLayer)
    {
        ParticleSystemRenderer renderer = particlesObject.GetComponent<ParticleSystemRenderer>();
        if (renderer == null)
            return;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");

        if (shader == null)
        {
            renderer.enabled = false;
            return;
        }

        Material material = new Material(shader)
        {
            name = coreLayer ? "FlowExhaustCoreMaterial" : "FlowExhaustOuterMaterial"
        };
        if (plumeSoftTexture == null)
            plumeSoftTexture = CreateSoftParticleTexture();
        if (material.HasProperty("_BaseMap"))
            material.SetTexture("_BaseMap", plumeSoftTexture);
        if (material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", plumeSoftTexture);
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", Color.white);
        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 1f);
        if (material.HasProperty(SrcBlendId))
            material.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (material.HasProperty(DstBlendId))
            material.SetFloat(DstBlendId, coreLayer
                ? (float)UnityEngine.Rendering.BlendMode.One
                : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty(ZWriteId))
            material.SetFloat(ZWriteId, 0f);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        material.SetOverrideTag("RenderType", "Transparent");

        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.lengthScale = coreLayer ? 0.42f : 0.28f;
        renderer.velocityScale = coreLayer ? 0.018f : 0.012f;
        renderer.cameraVelocityScale = 0f;
        renderer.minParticleSize = 0.001f;
        renderer.maxParticleSize = coreLayer ? 0.056f : 0.092f;
        renderer.enabled = false;

        if (coreLayer)
        {
            plumeCoreMaterial = material;
            plumeCoreParticleRenderer = renderer;
        }
        else
        {
            plumeMaterial = material;
            plumeParticleRenderer = renderer;
        }
    }

    private Texture2D CreateSoftParticleTexture()
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "FlowSoftExhaustParticle",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.48f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), center) / radius;
                float alpha = Mathf.Clamp01(1f - d);
                alpha = alpha * alpha * (3f - 2f * alpha);
                Color color = new Color(1f, 1f, 1f, alpha);
                texture.SetPixel(x, y, color);
            }
        }

        texture.Apply(false, true);
        return texture;
    }

    private void ConfigureParticleSystem(ParticleSystem system, float startSize, int maxParticles)
    {
        if (system == null)
            return;

        ParticleSystem.MainModule main = system.main;
        main.loop = false;
        main.playOnAwake = false;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startSize = startSize;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;
    }

    private Material CreateRuntimeMaterial(string materialName, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || !shader.isSupported)
            shader = Shader.Find("Standard");
        if (shader == null || !shader.isSupported)
            shader = Shader.Find("Unlit/Color");

        Material material = new Material(shader) { name = materialName };
        ApplyMaterialColor(material, color);
        return material;
    }

    private void ApplyMaterialColor(Material material, Color color)
    {
        if (material == null)
            return;

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color"))
        {
            material.SetColor("_Color", color);
            material.color = color;
        }
        bool transparent = color.a < 0.99f;
        if (transparent)
        {
            if (material.HasProperty("_Surface"))
                material.SetFloat("_Surface", 1f);
            if (material.HasProperty("_Blend"))
                material.SetFloat("_Blend", 0f);
            if (material.HasProperty(SrcBlendId))
                material.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (material.HasProperty(DstBlendId))
                material.SetFloat(DstBlendId, (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty(ZWriteId))
                material.SetFloat(ZWriteId, 0f);
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }
        else
        {
            if (material.HasProperty("_Surface"))
                material.SetFloat("_Surface", 0f);
            if (material.HasProperty(SrcBlendId))
                material.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.One);
            if (material.HasProperty(DstBlendId))
                material.SetFloat(DstBlendId, (float)UnityEngine.Rendering.BlendMode.Zero);
            if (material.HasProperty(ZWriteId))
                material.SetFloat(ZWriteId, 1f);
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            material.SetOverrideTag("RenderType", "Opaque");
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }
    }

    private void ApplyMaterialAlpha(Material material, float alpha)
    {
        if (material == null)
            return;

        Color color = Color.white;
        if (material.HasProperty("_BaseColor"))
            color = material.GetColor("_BaseColor");
        else if (material.HasProperty("_Color"))
            color = material.GetColor("_Color");

        color.a = Mathf.Clamp01(alpha);
        ApplyMaterialColor(material, color);
    }

    private void ApplyImportedNozzleOverviewMaterial()
    {
        ApplyImportedNozzleMaterial(
            FlowNozzleOverviewColor,
            FlowNozzleOverviewMetallic,
            FlowNozzleOverviewSmoothness);
    }

    private void ApplyImportedNozzleInspectionMaterial()
    {
        ApplyImportedNozzleMaterial(
            FlowNozzleInspectionColor,
            FlowNozzleInspectionMetallic,
            FlowNozzleInspectionSmoothness);
    }

    private void ApplyImportedNozzleMaterial(Color color, float metallic, float smoothness)
    {
        if (rocketNozzleMaterial == null)
            return;

        ApplyMaterialColor(rocketNozzleMaterial, color);
        if (rocketNozzleMaterial.HasProperty("_Metallic"))
            rocketNozzleMaterial.SetFloat("_Metallic", metallic);
        if (rocketNozzleMaterial.HasProperty("_Smoothness"))
            rocketNozzleMaterial.SetFloat("_Smoothness", smoothness);
    }

    private void SetRendererAlpha(Transform root, float alpha)
    {
        if (root == null)
            return;

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Material material = renderers[i].sharedMaterial;
            if (material == null)
                continue;

            Color color;
            if (material.HasProperty("_BaseColor"))
                color = material.GetColor("_BaseColor");
            else if (material.HasProperty("_Color"))
                color = material.GetColor("_Color");
            else
                continue;

            color.a = alpha;
            ApplyMaterialColor(material, color);
        }
    }

    private void SetNozzleOpacity(float alpha)
    {
        if (nozzleRenderer == null || nozzleRenderer.RuntimeMaterial == null)
            return;

        nozzleFlowMaterial = nozzleRenderer.RuntimeMaterial;
        if (!nozzleFlowMaterial.HasProperty(OpacityId))
        {
            if (!loggedMissingNozzleOpacityProperty)
            {
                Debug.LogWarning("[Flow] Nozzle shader has no _Opacity property; leaving nozzle opaque.");
                loggedMissingNozzleOpacityProperty = true;
            }
            return;
        }

        alpha = Mathf.Clamp01(alpha);
        nozzleFlowMaterial.SetFloat(OpacityId, alpha);

        if (nozzleFlowMaterial.HasProperty(SrcBlendId))
            nozzleFlowMaterial.SetFloat(SrcBlendId, alpha < 0.99f
                ? (float)UnityEngine.Rendering.BlendMode.SrcAlpha
                : (float)UnityEngine.Rendering.BlendMode.One);
        if (nozzleFlowMaterial.HasProperty(DstBlendId))
            nozzleFlowMaterial.SetFloat(DstBlendId, alpha < 0.99f
                ? (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha
                : (float)UnityEngine.Rendering.BlendMode.Zero);
        if (nozzleFlowMaterial.HasProperty(ZWriteId))
            nozzleFlowMaterial.SetFloat(ZWriteId, alpha < 0.99f ? 0f : 1f);

        nozzleFlowMaterial.renderQueue = alpha < 0.99f
            ? (int)UnityEngine.Rendering.RenderQueue.Transparent
            : (int)UnityEngine.Rendering.RenderQueue.Geometry;
        nozzleFlowMaterial.SetOverrideTag("RenderType", alpha < 0.99f ? "Transparent" : "Opaque");
    }

    private void EnsureRenderTexture()
    {
        if (renderTexture == null)
        {
            renderTexture = new RenderTexture(renderTextureWidth, renderTextureHeight, 24, RenderTextureFormat.ARGB32);
            renderTexture.name = "FlowRenderTexture";
            renderTexture.Create();
        }

        if (renderImage != null)
            renderImage.texture = renderTexture;

        if (renderCamera != null && renderCamera.targetTexture != renderTexture)
        {
            renderCamera.targetTexture = renderTexture;
            Debug.Log("[Flow] RenderTexture assigned: " + renderTexture.width + " x " + renderTexture.height);
            Debug.Log("[Flow Rocket Runtime] RenderTexture dimensions = " + renderTexture.width + " x " + renderTexture.height);
            Debug.Log("[Flow Rocket Runtime] targetTexture name = " + renderTexture.name);
            Debug.Log("[Flow Rocket Runtime] RawImage references RenderTexture = " + (renderImage != null && renderImage.texture == renderTexture));
        }
    }

    private void SetFlowCameraActive(bool active)
    {
        if (renderCamera == null)
            return;

        if (active)
            LogCameraEnableRequest("SetFlowCameraActive");

        if (!active)
        {
            renderCamera.enabled = false;
            return;
        }

        if (renderCamera.targetTexture == null)
        {
            Debug.LogError("[Flow] Refusing to enable FlowRenderCamera: targetTexture is null.");
            renderCamera.enabled = false;
            return;
        }

        if (!isFlowPageActive || (!RocketVisibilityOnlyMode && (latestResponse == null || !hasValidResponse)))
        {
            Debug.LogWarning("[Flow] Refusing to enable FlowRenderCamera: page inactive or no solver data.");
            renderCamera.enabled = false;
            return;
        }

        renderCamera.enabled = true;
        Debug.Log("[Flow] FlowRenderCamera enabled");
    }

    private void PlayParticles()
    {
        if (particleSystem == null || particleRenderer == null || !particleShaderSupported)
            return;

        if (currentState != FlowViewState.NozzleInspection)
            return;

        particleRenderer.enabled = true;
        LogParticleRendererEnabled("PlayParticles");
        if (!particleSystem.isPlaying)
        {
            Debug.Log("[FLOW TRACE] ParticleSystem.Play()\n" + GetFlowState("PlayParticles") + "\n" + System.Environment.StackTrace);
            particleSystem.Play();
        }
    }

    private void PlayPlumeParticles()
    {
        if (plumeParticleSystem == null || plumeParticleRenderer == null)
            return;

        if (currentState != FlowViewState.EngineOverview)
        {
            plumeParticleRenderer.enabled = false;
            if (plumeCoreParticleRenderer != null)
                plumeCoreParticleRenderer.enabled = false;
            SetContinuousPlumeVisible(false);
            return;
        }

        RefreshRocketReadiness("PlayPlumeParticles");
        if (!rocketVisibleReady)
        {
            plumeParticleRenderer.enabled = false;
            if (plumeCoreParticleRenderer != null)
                plumeCoreParticleRenderer.enabled = false;
            SetContinuousPlumeVisible(false);
            Debug.LogWarning("[Flow Rocket] Plume disabled because rocket renderers are not ready.");
            return;
        }

        plumeParticleRenderer.enabled = true;
        if (!plumeParticleSystem.isPlaying)
            plumeParticleSystem.Play();
        if (plumeCoreParticleRenderer != null)
            plumeCoreParticleRenderer.enabled = true;
        if (plumeCoreParticleSystem != null && !plumeCoreParticleSystem.isPlaying)
            plumeCoreParticleSystem.Play();
        SetContinuousPlumeVisible(true);
        LogFlowParticleLive();
    }

    private void StopInternalParticles()
    {
        if (particleSystem != null)
            particleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        if (particleRenderer != null)
            particleRenderer.enabled = false;
        SetInternalScalarFieldVisible(false);
        if (inspectionOverlayRoot != null && currentState != FlowViewState.NozzleInspection)
            inspectionOverlayRoot.gameObject.SetActive(false);
    }

    private void StopAndClearParticles()
    {
        StopInternalParticles();
        if (plumeParticleSystem != null)
            plumeParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (plumeParticleRenderer != null)
            plumeParticleRenderer.enabled = false;
        if (plumeCoreParticleSystem != null)
            plumeCoreParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (plumeCoreParticleRenderer != null)
            plumeCoreParticleRenderer.enabled = false;
        SetContinuousPlumeVisible(false);
    }

    private void ShowStatus(string message)
    {
        if (statusText == null)
            return;

        statusText.text = message;
        statusText.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    private void OnDestroy()
    {
        LogFlowTrace("OnDestroy", true);
        if (renderCamera != null)
        {
            renderCamera.enabled = false;
            renderCamera.targetTexture = null;
        }

        StopAndClearParticles();
        if (tracerWalkthrough != null)
        {
            tracerWalkthrough.Clear();
            tracerWalkthrough = null;
        }
        if (particleRenderer != null)
            particleRenderer.enabled = false;

        if (renderTexture != null)
        {
            DetachRenderTextureFromFlowCameras(renderTexture);
            if (renderImage != null && renderImage.texture == renderTexture)
                renderImage.texture = null;

            renderTexture.Release();
            DestroyOwnedObject(renderTexture);
            renderTexture = null;
        }

        if (particleMaterial != null)
        {
            DestroyOwnedObject(particleMaterial);
            particleMaterial = null;
        }

        if (plumeMaterial != null)
        {
            DestroyOwnedObject(plumeMaterial);
            plumeMaterial = null;
        }
        if (plumeCoreMaterial != null)
        {
            DestroyOwnedObject(plumeCoreMaterial);
            plumeCoreMaterial = null;
        }
        if (plumeSoftTexture != null)
        {
            DestroyOwnedObject(plumeSoftTexture);
            plumeSoftTexture = null;
        }

        DestroyContinuousPlumeMesh(plumeMeshCoreFilter);
        DestroyContinuousPlumeMesh(plumeMeshMainFilter);
        DestroyContinuousPlumeMesh(plumeMeshHaloFilter);
        DestroyContinuousPlumeMesh(internalScalarFieldFilter);

        if (plumeMeshCoreMaterial != null)
        {
            DestroyOwnedObject(plumeMeshCoreMaterial);
            plumeMeshCoreMaterial = null;
        }
        if (plumeMeshMainMaterial != null)
        {
            DestroyOwnedObject(plumeMeshMainMaterial);
            plumeMeshMainMaterial = null;
        }
        if (plumeMeshHaloMaterial != null)
        {
            DestroyOwnedObject(plumeMeshHaloMaterial);
            plumeMeshHaloMaterial = null;
        }
        if (internalScalarFieldMaterial != null)
        {
            DestroyOwnedObject(internalScalarFieldMaterial);
            internalScalarFieldMaterial = null;
        }

        if (engineMaterial != null)
        {
            DestroyOwnedObject(engineMaterial);
            engineMaterial = null;
        }

        if (ownsSceneRoot && sceneRoot != null)
        {
            DestroyOwnedObject(sceneRoot.gameObject);
            Debug.Log("[Flow] Destroyed owned FlowSceneRoot during FlowView cleanup.");
        }
        if (ownsInspectionSceneRoot && inspectionSceneRoot != null)
        {
            DestroyOwnedObject(inspectionSceneRoot.gameObject);
            Debug.Log("[Flow] Destroyed owned FlowNozzleInspectionSceneRoot during FlowView cleanup.");
        }

        renderCamera = null;
        sceneRoot = null;
        inspectionSceneRoot = null;
        inspectionDisplayRoot = null;
        cameraPivot = null;
        cameraController = null;
        nozzleRenderer = null;
        particleSystem = null;
        particleRenderer = null;
        plumeParticleSystem = null;
        plumeParticleRenderer = null;
        plumeCoreParticleSystem = null;
        plumeCoreParticleRenderer = null;
        plumeMeshRoot = null;
        plumeMeshCoreFilter = null;
        plumeMeshCoreRenderer = null;
        plumeMeshMainFilter = null;
        plumeMeshMainRenderer = null;
        plumeMeshHaloFilter = null;
        plumeMeshHaloRenderer = null;
        internalScalarFieldRoot = null;
        internalScalarFieldFilter = null;
        internalScalarFieldRenderer = null;
        tracerWalkthrough = null;
        particles = null;
        plumeParticles = null;
        plumeCoreParticles = null;
        seeds = null;
        plumeSeeds = null;
        plumeCoreSeeds = null;
        cfdSampler = null;
        ownsSceneRoot = false;
        ownsInspectionSceneRoot = false;
    }

    private void DetachRenderTextureFromFlowCameras(RenderTexture targetTexture)
    {
        if (targetTexture == null)
            return;

        if (renderCamera != null && renderCamera.targetTexture == targetTexture)
        {
            renderCamera.enabled = false;
            renderCamera.targetTexture = null;
        }

        if (sceneRoot == null)
            return;

        Camera[] cameras = sceneRoot.GetComponentsInChildren<Camera>(true);
        for (int i = 0; i < cameras.Length; i++)
        {
            if (cameras[i] == null || cameras[i].targetTexture != targetTexture)
                continue;

            cameras[i].enabled = false;
            cameras[i].targetTexture = null;
        }
    }

    private void RemoveStaleUnownedFlowSceneRoots()
    {
        GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < objects.Length; i++)
        {
            GameObject candidate = objects[i];
            if (candidate == null || candidate.name != "FlowSceneRoot")
                continue;

            if (candidate.transform.IsChildOf(transform))
                continue;

            if (!IsRuntimeStaleFlowRoot(candidate))
                continue;

            Debug.LogWarning("[Flow] Removing stale unowned FlowSceneRoot before initialization.");
            DisableFlowRoot(candidate);
            DestroyOwnedObject(candidate);
        }
    }

    private void ReacquireOwnedSceneReferences()
    {
        if (sceneRoot == null)
            return;

        EnsureInspectionSceneRoot();
        EnsureInspectionDisplayRoot();
        renderCamera = sceneRoot.GetComponentInChildren<Camera>(true);
        cameraController = sceneRoot.GetComponentInChildren<ThreeDNozzleCameraController>(true);
        nozzleRenderer = inspectionSceneRoot == null ? null : inspectionSceneRoot.GetComponentInChildren<ThreeDNozzleRenderer>(true);
        if (nozzleRenderer == null)
        {
            nozzleRenderer = sceneRoot.GetComponentInChildren<ThreeDNozzleRenderer>(true);
            if (nozzleRenderer != null && inspectionDisplayRoot != null)
                nozzleRenderer.transform.SetParent(inspectionDisplayRoot, false);
        }
        if (nozzleRenderer == null && inspectionDisplayRoot != null)
        {
            GameObject nozzleObject = new GameObject("FlowNozzleMesh");
            nozzleObject.transform.SetParent(inspectionDisplayRoot, false);
            nozzleObject.transform.localRotation = Quaternion.identity;
            nozzleObject.transform.localScale = Vector3.one;
            VisualizationLayerUtility.ApplyLayerRecursively(nozzleObject, VisualizationLayerUtility.FlowLayer);
            nozzleRenderer = nozzleObject.AddComponent<ThreeDNozzleRenderer>();
            nozzleObject.SetActive(false);
        }
        if (nozzleRenderer != null)
        {
            if (inspectionDisplayRoot != null && nozzleRenderer.transform.parent != inspectionDisplayRoot)
                nozzleRenderer.transform.SetParent(inspectionDisplayRoot, false);
            nozzleRenderer.transform.localRotation = Quaternion.identity;
            nozzleRenderer.transform.localScale = Vector3.one;
        }
        Transform rocket = sceneRoot.Find("FlowRocketInstance");
        rocketInstance = rocket == null ? null : rocket.gameObject;
        if (rocketInstance == null)
            InstantiateRocketAsset();
        else
        {
            rocketNose = FindChildByName(rocketInstance.transform, "NoseCone");
            rocketNozzle = FindChildByName(rocketInstance.transform, "Nozzle");
            rocketExhaustPlaceholder = FindChildByName(rocketInstance.transform, "ExhaustPlume");
            VisualizationLayerUtility.ApplyLayerRecursively(rocketInstance, VisualizationLayerUtility.FlowLayer);
            if (rocketExhaustPlaceholder != null)
                SetRenderersEnabled(rocketExhaustPlaceholder, false);
            ApplyFlowRocketMaterials();
            EnsureImportedNozzleColliders();
            OrientRocketForOverview();
            CacheRocketBoundsAndExhaustOrigin();
        }
        Transform internalParticles = sceneRoot.Find("FlowParticles");
        if (internalParticles != null)
        {
            particleSystem = internalParticles.GetComponent<ParticleSystem>();
            particleRenderer = internalParticles.GetComponent<ParticleSystemRenderer>();
        }
        EnsureInternalScalarField();
        Transform tracerRoot = inspectionDisplayRoot == null ? null : inspectionDisplayRoot.Find("FlowTracerWalkthrough");
        if (tracerRoot == null)
            tracerRoot = inspectionSceneRoot == null ? null : inspectionSceneRoot.Find("FlowTracerWalkthrough");
        if (tracerRoot == null)
        {
            tracerRoot = sceneRoot.Find("FlowTracerWalkthrough");
            if (tracerRoot != null && inspectionDisplayRoot != null)
                tracerRoot.SetParent(inspectionDisplayRoot, false);
        }
        else if (inspectionDisplayRoot != null && tracerRoot.parent != inspectionDisplayRoot)
        {
            tracerRoot.SetParent(inspectionDisplayRoot, false);
        }
        if (tracerRoot != null)
        {
            tracerWalkthrough = tracerRoot.GetComponent<FlowTracerWalkthroughRenderer>();
            if (tracerWalkthrough != null)
                tracerWalkthrough.Initialize(inspectionSceneRoot, flowViewport, renderCamera, colorMap);
        }
        else if (inspectionDisplayRoot != null)
        {
            GameObject tracerObject = new GameObject("FlowTracerWalkthrough", typeof(FlowTracerWalkthroughRenderer));
            tracerObject.transform.SetParent(inspectionDisplayRoot, false);
            VisualizationLayerUtility.ApplyLayerRecursively(tracerObject, VisualizationLayerUtility.FlowLayer);
            tracerWalkthrough = tracerObject.GetComponent<FlowTracerWalkthroughRenderer>();
            tracerWalkthrough.Initialize(inspectionSceneRoot, flowViewport, renderCamera, colorMap);
        }
        Transform plume = sceneRoot.Find("FlowExhaustPlume");
        if (plume != null)
        {
            plumeParticleSystem = plume.GetComponent<ParticleSystem>();
            plumeParticleRenderer = plume.GetComponent<ParticleSystemRenderer>();
        }
        Transform plumeCore = sceneRoot.Find("FlowExhaustCore");
        if (plumeCore != null)
        {
            plumeCoreParticleSystem = plumeCore.GetComponent<ParticleSystem>();
            plumeCoreParticleRenderer = plumeCore.GetComponent<ParticleSystemRenderer>();
        }
        else
        {
            GameObject plumeCoreObject = new GameObject("FlowExhaustCore", typeof(ParticleSystem));
            plumeCoreObject.transform.SetParent(sceneRoot, false);
            VisualizationLayerUtility.ApplyLayerRecursively(plumeCoreObject, VisualizationLayerUtility.FlowLayer);
            plumeCoreParticleSystem = plumeCoreObject.GetComponent<ParticleSystem>();
            plumeCoreParticleRenderer = plumeCoreObject.GetComponent<ParticleSystemRenderer>();
            ConfigureParticleSystem(plumeCoreParticleSystem, 0.055f, Mathf.Max(1200, plumeCoreParticleCount));
            ConfigurePlumeMaterial(plumeCoreObject, true);
            plumeCoreParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        EnsureContinuousPlumeMeshes();
        engineBodyRoot = sceneRoot.Find("FlowEngineContext");

        Transform existingPivot = inspectionSceneRoot == null ? null : inspectionSceneRoot.Find("FlowCameraPivot");
        if (existingPivot == null)
        {
            existingPivot = sceneRoot.Find("FlowCameraPivot");
            if (existingPivot != null && inspectionSceneRoot != null)
                existingPivot.SetParent(inspectionSceneRoot, false);
        }
        if (existingPivot == null && inspectionSceneRoot != null)
        {
            existingPivot = new GameObject("FlowCameraPivot").transform;
            existingPivot.SetParent(inspectionSceneRoot, false);
            VisualizationLayerUtility.ApplyLayerRecursively(existingPivot.gameObject, VisualizationLayerUtility.FlowLayer);
        }
        cameraPivot = existingPivot;
        if (cameraController != null)
            cameraController.Initialize(renderCamera, cameraPivot);

        if (renderCamera != null)
            renderCamera.enabled = false;

        StopAndClearParticles();
    }

    private static bool IsRuntimeStaleFlowRoot(GameObject candidate)
    {
        if (candidate == null || candidate.name != "FlowSceneRoot")
            return false;

        UnityEngine.SceneManagement.Scene scene = candidate.scene;
        bool runtimeOnly = (candidate.hideFlags & HideFlags.DontSave) != 0 ||
            !scene.IsValid() ||
            !scene.isLoaded;

        return runtimeOnly;
    }

    private static void DisableFlowRoot(GameObject root)
    {
        Camera[] cameras = root.GetComponentsInChildren<Camera>(true);
        for (int i = 0; i < cameras.Length; i++)
        {
            cameras[i].enabled = false;
            cameras[i].targetTexture = null;
        }

        ParticleSystem[] particleSystems = root.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < particleSystems.Length; i++)
            particleSystems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
            renderers[i].enabled = false;

        root.SetActive(false);
    }

    private static void DestroyOwnedObject(Object target)
    {
        if (target == null)
            return;

        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }

    private void LogFlowTrace(string methodName, bool includeStack = false)
    {
        if (!VerboseFlowTrace)
            return;

        string message = "[FLOW TRACE]\n" + GetFlowState(methodName);
        if (includeStack)
            message += "\n" + System.Environment.StackTrace;

        Debug.Log(message);
    }

    private string GetFlowState(string methodName)
    {
        UnityEngine.SceneManagement.Scene scene = gameObject.scene;
        return "Method: " + methodName + "\n" +
            "Frame: " + Time.frameCount + "\n" +
            "FlowView ID: " + GetInstanceID() + "\n" +
            "Path: " + GetHierarchyPath(transform) + "\n" +
            "Scene: " + scene.name + " loaded=" + scene.isLoaded + "\n" +
            "Active: " + gameObject.activeSelf + "/" + gameObject.activeInHierarchy;
    }

    private void LogExistingFlowSceneRoots()
    {
        if (!VerboseFlowTrace)
            return;

        GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < objects.Length; i++)
        {
            GameObject candidate = objects[i];
            if (candidate == null || candidate.name != "FlowSceneRoot")
                continue;

            UnityEngine.SceneManagement.Scene scene = candidate.scene;
            Debug.Log("[FLOW TRACE] Existing FlowSceneRoot before creation\n" +
                "Instance ID: " + candidate.GetInstanceID() + "\n" +
                "Path: " + GetHierarchyPath(candidate.transform) + "\n" +
                "Scene: " + scene.name + " loaded=" + scene.isLoaded + "\n" +
                "Active: " + candidate.activeSelf + "/" + candidate.activeInHierarchy + "\n" +
                "HideFlags: " + candidate.hideFlags + "\n" +
                "Parent: " + GetHierarchyPath(candidate.transform.parent));
        }
    }

    private void LogFlowCameraState(string label)
    {
        if (!VerboseFlowTrace)
            return;

        if (renderCamera == null)
            return;

        Debug.Log("[FLOW TRACE] " + label + "\n" +
            "Camera ID: " + renderCamera.GetInstanceID() + "\n" +
            "Parent FlowSceneRoot ID: " + (sceneRoot == null ? 0 : sceneRoot.gameObject.GetInstanceID()) + "\n" +
            "Path: " + GetHierarchyPath(renderCamera.transform) + "\n" +
            "Enabled: " + renderCamera.enabled + "\n" +
            "ActiveInHierarchy: " + renderCamera.gameObject.activeInHierarchy + "\n" +
            "TargetTexture: " + (renderCamera.targetTexture == null ? "null" : renderCamera.targetTexture.name) + "\n" +
            "TargetDisplay: " + renderCamera.targetDisplay + "\n" +
            "Depth: " + renderCamera.depth + "\n" +
            "ClearFlags: " + renderCamera.clearFlags + "\n" +
            "CullingMask: " + renderCamera.cullingMask + "\n" +
            "Frame: " + Time.frameCount);
    }

    private void LogCameraEnableRequest(string caller)
    {
        if (!VerboseFlowTrace)
            return;

        Debug.Log("[FLOW TRACE] CAMERA ENABLE REQUEST\n" +
            "Caller: " + caller + "\n" +
            "Camera ID: " + (renderCamera == null ? 0 : renderCamera.GetInstanceID()) + "\n" +
            "FlowView ID: " + GetInstanceID() + "\n" +
            "isFlowPageActive: " + isFlowPageActive + "\n" +
            "solverResponse null: " + (latestResponse == null) + "\n" +
            "targetTexture: " + (renderCamera == null || renderCamera.targetTexture == null ? "null" : renderCamera.targetTexture.name) + "\n" +
            "FlowSceneRoot active: " + (sceneRoot == null ? "missing" : sceneRoot.gameObject.activeSelf + "/" + sceneRoot.gameObject.activeInHierarchy) + "\n" +
            System.Environment.StackTrace);
    }

    private void LogParticleSystemState(string label)
    {
        if (!VerboseFlowTrace)
            return;

        if (particleSystem == null)
            return;

        ParticleSystem.MainModule main = particleSystem.main;
        Material material = particleRenderer == null ? null : particleRenderer.sharedMaterial;
        Shader shader = material == null ? null : material.shader;
        Debug.Log("[FLOW TRACE] " + label + "\n" +
            "Path: " + GetHierarchyPath(particleSystem.transform) + "\n" +
            "ParticleSystem ID: " + particleSystem.GetInstanceID() + "\n" +
            "Renderer type: " + (particleRenderer == null ? "null" : particleRenderer.GetType().Name) + "\n" +
            "Renderer enabled: " + (particleRenderer != null && particleRenderer.enabled) + "\n" +
            "Material: " + (material == null ? "null" : material.name) + "\n" +
            "Shader: " + (shader == null ? "null" : shader.name) + "\n" +
            "Shader supported: " + (shader != null && shader.isSupported) + "\n" +
            "playOnAwake: " + main.playOnAwake + "\n" +
            "isPlaying: " + particleSystem.isPlaying + "\n" +
            "particle count: " + particleSystem.particleCount + "\n" +
            "start colour: " + main.startColor.color + "\n" +
            "Frame: " + Time.frameCount);
    }

    private void LogParticleRendererEnabled(string caller)
    {
        if (!VerboseFlowTrace)
            return;

        Material material = particleRenderer == null ? null : particleRenderer.sharedMaterial;
        Shader shader = material == null ? null : material.shader;
        Debug.Log("[FLOW TRACE] particleRenderer.enabled = true\n" +
            "Caller: " + caller + "\n" +
            "Path: " + (particleRenderer == null ? "null" : GetHierarchyPath(particleRenderer.transform)) + "\n" +
            "Material: " + (material == null ? "null" : material.name) + "\n" +
            "Shader: " + (shader == null ? "null" : shader.name) + "\n" +
            "Shader supported: " + (shader != null && shader.isSupported) + "\n" +
            System.Environment.StackTrace);
    }

    private string GetHierarchyPath(Transform target)
    {
        if (target == null)
            return "<none>";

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
