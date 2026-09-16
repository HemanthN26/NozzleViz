using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class OverviewView : MonoBehaviour
{
    private class Station
    {
        public float x;
        public float minY;
        public float maxY;
        public readonly List<SolverPoint> points = new List<SolverPoint>();
    }

    private class StationValues
    {
        public float mach;
        public float pressure;
        public float temperature;
        public float speed;
    }

    private class StationCardView
    {
        public RectTransform root;
        public TMP_Text title;
        public TMP_Text primaryLabel;
        public TMP_Text machValue;
        public TMP_Text pressureValue;
        public TMP_Text temperatureValue;
    }

    [SerializeField] private CFDScalarFieldRenderer scalarFieldRenderer;

    private const float StationTolerance = 0.0001f;
    private const float DefaultScalarCardMinHeight = 450f;
    private const float DefaultScalarCardPreferredHeight = 470f;
    private const float DefaultScalarViewportMinHeight = 360f;
    private const float DefaultScalarViewportPreferredHeight = 390f;
    private const float DefaultLegendMinHeight = 56f;
    private const float DefaultLegendPreferredHeight = 58f;
    private const float MachScalarCardMinHeight = 560f;
    private const float MachScalarCardPreferredHeight = 590f;
    private const float MachScalarViewportMinHeight = 470f;
    private const float MachScalarViewportPreferredHeight = 515f;
    private const float MachLegendMinHeight = 48f;
    private const float MachLegendPreferredHeight = 52f;

    private readonly List<Station> stations = new List<Station>();
    private readonly Dictionary<CFDScalarFieldRenderer.ScalarField, Button> scalarButtons =
        new Dictionary<CFDScalarFieldRenderer.ScalarField, Button>();
    private readonly List<TMP_Text> summaryValueTexts = new List<TMP_Text>();

    private SolverResponse latestResponse;
    private SolverManager solverManager;
    private CFDScalarFieldRenderer.ScalarField selectedScalar = CFDScalarFieldRenderer.ScalarField.Mach;
    private bool initialized;

    private RectTransform root;
    private RectTransform leftNav;
    private RectTransform mainContent;
    private RectTransform rightPanel;
    private RectTransform scalarFieldCard;
    private RectTransform scalarFieldViewport;
    private RectTransform stationRow;
    private RectTransform legendRoot;
    private RectTransform summaryGrid;
    private RectTransform chartPanel;
    private RectTransform chartArea;
    private RectTransform residualPanel;
    private RectTransform residualArea;
    private RectTransform rightContent;
    private Image legendGradientImage;
    private TMP_Text velocityLegendNoteText;
    private Texture2D legendGradientTexture;
    private OverviewAxialChart axialChart;
    private OverviewResidualChart residualChart;
    private OverviewScientificPlotOverlay scientificPlotOverlay;
    private OverviewVelocityVectorOverlay velocityVectorOverlay;
    private TMP_Text legendMinText;
    private TMP_Text legendTitleText;
    private TMP_Text legendTicksText;
    private TMP_Text legendMaxText;
    private TMP_Text chartTitleText;
    private TMP_Text residualTitleText;
    private TMP_Text residualNoteText;
    private TMP_Text chartInletMarkerText;
    private TMP_Text chartThroatMarkerText;
    private TMP_Text chartOutletMarkerText;
    private StationCardView stationInletCard;
    private StationCardView stationThroatCard;
    private StationCardView stationOutletCard;
    private TMP_Text[] summaryLabels;
    private TMP_Text[] rightInfoLabels;
    private Button continueConvergenceButton;
    private Coroutine pendingRendererRefresh;

    public void Initialize(CFDScalarFieldRenderer renderer, SolverManager solver)
    {
        scalarFieldRenderer = renderer;
        solverManager = solver;
        EnsureInitialized();
        if (scalarFieldRenderer != null && scalarFieldViewport != null)
            scalarFieldRenderer.SetViewportRect(scalarFieldViewport);
    }

    public void Refresh(SolverResponse response)
    {
        latestResponse = response;
        EnsureInitialized();

        if (latestResponse == null || !latestResponse.success)
        {
            Debug.Log("[Overview] No solver data available");
            SetUnavailable();
            return;
        }

        BuildStations();
        UpdateScalarButtonAvailability();
        if (!IsScalarAvailable(selectedScalar))
            selectedScalar = CFDScalarFieldRenderer.ScalarField.Mach;

        ApplyScalarSelection(selectedScalar, false);
        UpdateStationCards();
        UpdateSummaryCards();
        UpdateRightPanel();
        UpdateChart();
        QueueScalarRendererRefresh();
        Debug.Log("[Overview] Solver data assigned");
        Debug.Log("[Overview] Refreshed");
    }

    public void SetVisible(bool isVisible)
    {
        gameObject.SetActive(isVisible);

        if (scalarFieldRenderer == null)
            return;

        if (isVisible)
        {
            EnsureInitialized();
            QueueScalarRendererRefresh();
        }
        else
        {
            scalarFieldRenderer.ClearScalarField();
        }
    }

    private void EnsureInitialized()
    {
        if (initialized)
            return;

        root = EnsureRectTransform(gameObject);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        HorizontalLayoutGroup layout = EnsureComponent<HorizontalLayoutGroup>(gameObject);
        layout.padding = new RectOffset(18, 18, 18, 18);
        layout.spacing = 14;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        leftNav = CreatePanel("LeftNavigation", root, new Color(0.025f, 0.055f, 0.09f, 0.92f));
        SetLayout(leftNav, 155f, -1f, 0f);
        BuildLeftNavigation();

        mainContent = CreatePanel("MainCFDContent", root, new Color(0.03f, 0.07f, 0.11f, 0.66f));
        SetLayout(mainContent, 0f, -1f, 1f);
        BuildMainContent();

        rightPanel = CreatePanel("SimulationInformationPanel", root, new Color(0.025f, 0.055f, 0.09f, 0.94f));
        SetLayout(rightPanel, 340f, -1f, 0f);
        BuildRightPanel();
        CleanupLegacyOverlayObjects();
        LogScalarFieldCardChildren();

        initialized = true;
        StartCoroutine(ValidateLayoutAfterRebuild());
        Debug.Log("[Overview] Initialized");
    }

    private void BuildLeftNavigation()
    {
        VerticalLayoutGroup layout = EnsureComponent<VerticalLayoutGroup>(leftNav.gameObject);
        layout.padding = new RectOffset(12, 12, 16, 14);
        layout.spacing = 9;
        layout.childControlWidth = true;
        layout.childControlHeight = false;

        AddHeader(leftNav, "CEE CFD");
        DashboardManager dashboard = GetComponentInParent<DashboardManager>();
        AddNavigationChip(leftNav, "Overview", true, dashboard == null ? null : dashboard.SwitchToOverview);
        AddNavigationChip(leftNav, "3D View", false, dashboard == null ? null : dashboard.SwitchToModel);
        AddNavigationChip(leftNav, "Flow", false, dashboard == null ? null : dashboard.SwitchToFlow);
    }

    private void BuildMainContent()
    {
        VerticalLayoutGroup layout = EnsureComponent<VerticalLayoutGroup>(mainContent.gameObject);
        layout.padding = new RectOffset(18, 18, 10, 10);
        layout.spacing = 10;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        RectTransform headerRow = CreateRow("OverviewHeader", mainContent, 56);
        SetHeightConstraints(headerRow, 56f, 56f, 0f);
        HorizontalLayoutGroup headerLayout = headerRow.GetComponent<HorizontalLayoutGroup>();
        headerLayout.childControlHeight = false;
        headerLayout.childForceExpandHeight = false;
        headerLayout.childAlignment = TextAnchor.UpperLeft;
        AddHeaderBlock(headerRow);
        RectTransform scalarRow = CreateRow("ScalarSelector", mainContent, 40);
        SetHeightConstraints(scalarRow, 42f, 44f, 0f);
        HorizontalLayoutGroup scalarLayout = scalarRow.GetComponent<HorizontalLayoutGroup>();
        scalarLayout.spacing = 5;
        scalarLayout.childAlignment = TextAnchor.MiddleCenter;
        CreateScalarButton(scalarRow, "Mach", CFDScalarFieldRenderer.ScalarField.Mach);
        CreateScalarButton(scalarRow, "Pressure", CFDScalarFieldRenderer.ScalarField.Pressure);
        CreateScalarButton(scalarRow, "Temperature", CFDScalarFieldRenderer.ScalarField.Temperature);
        CreateScalarButton(scalarRow, "Velocity", CFDScalarFieldRenderer.ScalarField.Velocity);
        CreateScalarButton(scalarRow, "Density", CFDScalarFieldRenderer.ScalarField.Density);

        scalarFieldCard = CreatePanel("ScalarFieldCard", mainContent, new Color(0.012f, 0.028f, 0.046f, 0.86f));
        SetLayout(scalarFieldCard, -1f, 470f, 0f);
        SetHeightConstraints(scalarFieldCard, DefaultScalarCardMinHeight, DefaultScalarCardPreferredHeight, 1f);
        VerticalLayoutGroup fieldCardLayout = EnsureComponent<VerticalLayoutGroup>(scalarFieldCard.gameObject);
        fieldCardLayout.padding = new RectOffset(10, 10, 10, 10);
        fieldCardLayout.spacing = 8;
        fieldCardLayout.childControlWidth = true;
        fieldCardLayout.childControlHeight = true;
        fieldCardLayout.childForceExpandWidth = true;
        fieldCardLayout.childForceExpandHeight = false;

        scalarFieldViewport = CreatePanel("ScalarFieldViewport", scalarFieldCard, new Color(0.005f, 0.014f, 0.024f, 0.78f));
        SetLayout(scalarFieldViewport, -1f, -1f, 0f);
        SetHeightConstraints(scalarFieldViewport, DefaultScalarViewportMinHeight, DefaultScalarViewportPreferredHeight, 1f);
        RectMask2D viewportMask = EnsureComponent<RectMask2D>(scalarFieldViewport.gameObject);
        viewportMask.enabled = true;
        if (scalarFieldRenderer != null)
            scalarFieldRenderer.SetViewportRect(scalarFieldViewport);

        scientificPlotOverlay = EnsureScientificPlotOverlay(scalarFieldViewport);
        velocityVectorOverlay = EnsureVelocityVectorOverlay(scalarFieldViewport);

        legendRoot = CreatePanel("ScalarLegendRow", scalarFieldCard, new Color(0.018f, 0.04f, 0.064f, 0.9f));
        SetLayout(legendRoot, -1f, 58f, 0f);
        SetHeightConstraints(legendRoot, DefaultLegendMinHeight, DefaultLegendPreferredHeight, 0f);
        VerticalLayoutGroup legendStack = EnsureComponent<VerticalLayoutGroup>(legendRoot.gameObject);
        legendStack.padding = new RectOffset(14, 14, 5, 4);
        legendStack.spacing = 1;
        legendStack.childControlWidth = true;
        legendStack.childControlHeight = false;
        RectTransform legendBarRow = CreateRow("LegendBarRow", legendRoot, 16);
        HorizontalLayoutGroup legendBarLayout = legendBarRow.GetComponent<HorizontalLayoutGroup>();
        legendBarLayout.spacing = 8;
        legendBarLayout.childForceExpandWidth = false;
        legendBarLayout.childAlignment = TextAnchor.MiddleCenter;
        legendMinText = AddText(legendBarRow, "-", 12, TextAlignmentOptions.Right);
        legendGradientImage = CreateLegendGradientImage(legendBarRow);
        legendMaxText = AddText(legendBarRow, "-", 12, TextAlignmentOptions.Left);
        SetLayout(legendMinText.rectTransform, 88f, -1f, 0f);
        SetLayout(legendGradientImage.rectTransform, 360f, 11f, 0f);
        SetLayout(legendMaxText.rectTransform, 88f, -1f, 0f);
        legendTicksText = AddText(legendRoot, string.Empty, 10, TextAlignmentOptions.Center);
        legendTicksText.color = new Color(0.7f, 0.86f, 0.95f, 0.82f);
        SetLayout(legendTicksText.rectTransform, -1f, 12f, 0f);
        legendTitleText = AddText(legendRoot, "Mach (-)", 12, TextAlignmentOptions.Center);
        SetLayout(legendTitleText.rectTransform, -1f, 15f, 0f);
        velocityLegendNoteText = AddText(legendRoot, string.Empty, 10, TextAlignmentOptions.Center);
        velocityLegendNoteText.color = new Color(0.62f, 0.82f, 0.92f, 0.78f);
        SetLayout(velocityLegendNoteText.rectTransform, -1f, 0f, 0f);

        stationRow = CreateRow("StationCardRow", mainContent, 132);
        SetHeightConstraints(stationRow, 126f, 132f, 0f);
        HorizontalLayoutGroup stationLayout = stationRow.GetComponent<HorizontalLayoutGroup>();
        stationLayout.spacing = 24;
        stationLayout.childControlWidth = false;
        stationLayout.childControlHeight = false;
        stationLayout.childForceExpandWidth = false;
        stationLayout.childForceExpandHeight = false;
        stationLayout.childAlignment = TextAnchor.MiddleCenter;
        stationInletCard = CreateStationCard(stationRow, "INLET");
        stationThroatCard = CreateStationCard(stationRow, "THROAT");
        stationOutletCard = CreateStationCard(stationRow, "OUTLET");

        summaryGrid = CreateRow("SummaryCardRow", mainContent, 78);
        SetHeightConstraints(summaryGrid, 76f, 80f, 0f);
        summaryLabels = new TMP_Text[8];
        string[] titles =
        {
            "Exit Mach", "Maximum Mach", "Minimum Pressure", "Maximum Nozzle Temperature",
            "Static Pressure Ratio", "Nozzle Axial Length", "Outlet Diameter", "Solver Status"
        };
        for (int i = 0; i < titles.Length; i++)
            summaryLabels[i] = CreateSummaryCard(summaryGrid, titles[i]);

        RectTransform chartsRow = CreateRow("ScientificChartsRow", mainContent, 156);
        SetHeightConstraints(chartsRow, 150f, 160f, 0f);
        HorizontalLayoutGroup chartsLayout = chartsRow.GetComponent<HorizontalLayoutGroup>();
        chartsLayout.spacing = 10;
        chartsLayout.childControlWidth = true;
        chartsLayout.childForceExpandWidth = true;

        chartPanel = CreatePanel("AxialDistributionPanel", chartsRow, new Color(0.018f, 0.04f, 0.064f, 0.88f));
        SetLayout(chartPanel, 0f, -1f, 1f);
        VerticalLayoutGroup chartPanelLayout = EnsureComponent<VerticalLayoutGroup>(chartPanel.gameObject);
        chartPanelLayout.padding = new RectOffset(10, 10, 10, 10);
        chartPanelLayout.spacing = 4;
        chartPanelLayout.childControlWidth = true;
        chartPanelLayout.childControlHeight = true;
        chartPanelLayout.childForceExpandWidth = true;
        chartPanelLayout.childForceExpandHeight = false;
        chartTitleText = AddText(chartPanel, "Axial Position vs Mach (-)", 16, TextAlignmentOptions.TopLeft);
        SetHeightConstraints(chartTitleText.rectTransform, 24f, 24f, 0f);

        chartArea = CreatePanel("AxialChartArea", chartPanel, new Color(0f, 0f, 0f, 0f));
        SetLayout(chartArea, -1f, -1f, 0f);
        SetHeightConstraints(chartArea, 60f, 82f, 1f);
        GameObject chartObject = new GameObject(
            "AxialDistributionChart",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(OverviewAxialChart));
        chartObject.transform.SetParent(chartArea, false);
        RectTransform chartRect = chartObject.GetComponent<RectTransform>();
        chartRect.anchorMin = new Vector2(0f, 0f);
        chartRect.anchorMax = new Vector2(1f, 1f);
        chartRect.offsetMin = new Vector2(10f, 6f);
        chartRect.offsetMax = new Vector2(-10f, -18f);
        axialChart = chartObject.GetComponent<OverviewAxialChart>();
        axialChart.raycastTarget = false;
        chartInletMarkerText = CreateChartMarkerLabel(chartArea, "Inlet");
        chartThroatMarkerText = CreateChartMarkerLabel(chartArea, "Throat");
        chartOutletMarkerText = CreateChartMarkerLabel(chartArea, "Outlet");

        residualPanel = CreatePanel("ResidualConvergencePanel", chartsRow, new Color(0.018f, 0.04f, 0.064f, 0.88f));
        SetLayout(residualPanel, 0f, -1f, 1f);
        VerticalLayoutGroup residualPanelLayout = EnsureComponent<VerticalLayoutGroup>(residualPanel.gameObject);
        residualPanelLayout.padding = new RectOffset(10, 10, 10, 10);
        residualPanelLayout.spacing = 4;
        residualPanelLayout.childControlWidth = true;
        residualPanelLayout.childControlHeight = true;
        residualPanelLayout.childForceExpandWidth = true;
        residualPanelLayout.childForceExpandHeight = false;
        residualTitleText = AddText(residualPanel, "Residual History", 16, TextAlignmentOptions.TopLeft);
        SetHeightConstraints(residualTitleText.rectTransform, 24f, 24f, 0f);
        residualArea = CreatePanel("ResidualChartArea", residualPanel, new Color(0f, 0f, 0f, 0f));
        SetLayout(residualArea, -1f, -1f, 0f);
        SetHeightConstraints(residualArea, 58f, 76f, 1f);
        GameObject residualObject = new GameObject(
            "ResidualConvergenceChart",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(OverviewResidualChart));
        residualObject.transform.SetParent(residualArea, false);
        RectTransform residualRect = residualObject.GetComponent<RectTransform>();
        residualRect.anchorMin = Vector2.zero;
        residualRect.anchorMax = Vector2.one;
        residualRect.offsetMin = new Vector2(10f, 6f);
        residualRect.offsetMax = new Vector2(-10f, -8f);
        residualChart = residualObject.GetComponent<OverviewResidualChart>();
        residualChart.raycastTarget = false;
        residualNoteText = AddText(residualPanel, "Target and visualization thresholds shown when available", 10, TextAlignmentOptions.Left);
        residualNoteText.color = new Color(0.64f, 0.79f, 0.88f, 0.86f);
        SetHeightConstraints(residualNoteText.rectTransform, 18f, 18f, 0f);
    }

    private void BuildRightPanel()
    {
        VerticalLayoutGroup layout = EnsureComponent<VerticalLayoutGroup>(rightPanel.gameObject);
        layout.padding = new RectOffset(18, 18, 16, 16);
        layout.spacing = 9;
        layout.childControlWidth = true;
        layout.childControlHeight = false;

        rightContent = rightPanel;
        rightInfoLabels = new TMP_Text[16];
        int index = 0;

        AddSectionHeader("FLOW CONDITIONS");
        rightInfoLabels[index++] = AddInfoRow("Inlet Boundary", 48f, true);
        rightInfoLabels[index++] = AddInfoRow("Stagnation Pressure");
        rightInfoLabels[index++] = AddInfoRow("Stagnation Temperature");

        AddSectionHeader("GEOMETRY");
        rightInfoLabels[index++] = AddInfoRow("Outlet Diameter");
        rightInfoLabels[index++] = AddInfoRow("Diffuser Length");
        rightInfoLabels[index++] = AddInfoRow("Profile");
        AddSectionHeader("FIXED SOLVER GEOMETRY");
        rightInfoLabels[index++] = AddInfoRow("Inlet Diameter");
        rightInfoLabels[index++] = AddInfoRow("Throat Diameter");
        rightInfoLabels[index++] = AddInfoRow("Converging Length");

        AddSectionHeader("SOLVER");
        rightInfoLabels[index++] = AddInfoRow("Status");
        rightInfoLabels[index++] = AddInfoRow("Iterations", 38f, true);
        rightInfoLabels[index++] = AddInfoRow("Final Residual", 38f, true);
        rightInfoLabels[index++] = AddInfoRow("Solve Time");

        AddSectionHeader("ACTIONS");
        RectTransform actionRow = CreatePanel("OverviewActions", rightPanel, new Color(0f, 0f, 0f, 0f));
        SetLayout(actionRow, -1f, 158f, 0f);
        VerticalLayoutGroup actionLayout = EnsureComponent<VerticalLayoutGroup>(actionRow.gameObject);
        actionLayout.spacing = 8;
        actionLayout.childControlHeight = false;
        continueConvergenceButton = CreateActionButton(actionRow, "CONTINUE TO CONVERGENCE", ContinueToConvergence);
        continueConvergenceButton.interactable = false;
        CreateActionButton(actionRow, "EDIT GEOMETRY", EditGeometry);
        CreateActionButton(actionRow, "NEW SIMULATION", NewSimulation);
        Button exportButton = CreateActionButton(actionRow, "EXPORT RESULTS - UNAVAILABLE", null);
        exportButton.interactable = false;
    }

    private void ApplyScalarSelection(CFDScalarFieldRenderer.ScalarField field, bool logSelection = true)
    {
        if (!IsScalarAvailable(field))
        {
            Debug.Log("[Overview] Scalar selected: " + CFDScalarFieldRenderer.GetScalarDisplayName(field) + " unavailable");
            UpdateLegend();
            return;
        }

        selectedScalar = field;
        foreach (KeyValuePair<CFDScalarFieldRenderer.ScalarField, Button> pair in scalarButtons)
            SetButtonSelected(pair.Value, pair.Key == selectedScalar);

        ApplyMachPresentationLayout();
        UpdateLegend();
        UpdateChart();
        UpdateStationCards();
        UpdateVelocityOverlay();
        QueueScalarRendererRefresh();

        if (logSelection)
            Debug.Log("[Overview] Scalar selected: " + CFDScalarFieldRenderer.GetScalarDisplayName(selectedScalar));
    }

    private void BuildStations()
    {
        stations.Clear();
        if (latestResponse == null || latestResponse.points == null)
            return;

        List<SolverPoint> points = new List<SolverPoint>(latestResponse.points);
        points.Sort(CompareByXThenY);

        for (int i = 0; i < points.Count; i++)
        {
            SolverPoint point = points[i];
            if (point == null)
                continue;

            if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
            {
                Station station = new Station { x = point.x, minY = point.y, maxY = point.y };
                station.points.Add(point);
                stations.Add(station);
                continue;
            }

            Station current = stations[stations.Count - 1];
            current.points.Add(point);
            current.minY = Mathf.Min(current.minY, point.y);
            current.maxY = Mathf.Max(current.maxY, point.y);
        }
    }

    private void UpdateStationCards()
    {
        if (stations.Count == 0)
        {
            SetStationCard(stationInletCard, null);
            SetStationCard(stationThroatCard, null);
            SetStationCard(stationOutletCard, null);
            return;
        }

        Station inlet = stations[0];
        Station throat = stations[FindThroatIndex()];
        Station outlet = stations[stations.Count - 1];
        SetStationCard(stationInletCard, GetStationValues(inlet));
        SetStationCard(stationThroatCard, GetStationValues(throat));
        SetStationCard(stationOutletCard, GetStationValues(outlet));
    }

    private void UpdateLegend()
    {
        float min;
        float max;
        RefreshLegendGradientTexture();
        if (!TryGetDisplayScalarRange(selectedScalar, out min, out max, true))
        {
            SetText(legendMinText, "-");
            SetText(legendTitleText, CFDScalarFieldRenderer.GetScalarDisplayName(selectedScalar) + " (" + CFDScalarFieldRenderer.GetScalarUnit(selectedScalar) + ")");
            SetText(legendTicksText, string.Empty);
            SetText(legendMaxText, "-");
            return;
        }

        SetText(legendMinText, CFDScalarFieldRenderer.FormatScalarValue(min, selectedScalar));
        SetText(legendTitleText, GetLegendTitle(selectedScalar, min, max));
        SetText(legendTicksText, BuildLegendTickText(min, max, selectedScalar));
        SetText(velocityLegendNoteText, selectedScalar == CFDScalarFieldRenderer.ScalarField.Velocity ? "Arrows indicate flow direction" : string.Empty);
        SetText(legendMaxText, CFDScalarFieldRenderer.FormatScalarValue(max, selectedScalar));
    }

    private void UpdateSummaryCards()
    {
        if (summaryLabels == null || summaryLabels.Length < 8)
            return;

        SolverResponseSummary summary = latestResponse == null ? null : latestResponse.summary;
        SolverRequest input = latestResponse == null ? null : latestResponse.input;

        summaryLabels[0].text = FormatSummaryValue("Exit Mach", GetExitMachText());
        summaryLabels[1].text = FormatSummaryValue("Maximum Mach", summary == null ? "-" : summary.maxMach.ToString("0.000"));
        summaryLabels[2].text = FormatSummaryValue("Minimum Pressure", summary == null ? "-" : CFDScalarFieldRenderer.FormatScalarValue(summary.minPressure, CFDScalarFieldRenderer.ScalarField.Pressure));
        summaryLabels[3].text = FormatSummaryValue("Maximum Nozzle Temperature", summary == null ? "-" : CFDScalarFieldRenderer.FormatScalarValue(summary.maxTemperature, CFDScalarFieldRenderer.ScalarField.Temperature));
        summaryLabels[4].text = FormatSummaryValue("Static Pressure Ratio", GetPressureRatioText());
        summaryLabels[5].text = FormatSummaryValue("Nozzle Axial Length", GetNozzleLengthText());
        summaryLabels[6].text = FormatSummaryValue("Outlet Diameter", input == null ? "-" : input.outletDiameter.ToString("0.0"));
        summaryLabels[7].text = FormatSummaryValue("Solver Status", GetSolverStatusText());
    }

    private void ApplyMachPresentationLayout()
    {
        bool isMachPresentation = selectedScalar == CFDScalarFieldRenderer.ScalarField.Mach;

        SetActiveIfChanged(stationRow, !isMachPresentation);
        SetActiveIfChanged(summaryGrid, !isMachPresentation);

        if (scalarFieldCard != null)
        {
            float minHeight = isMachPresentation ? MachScalarCardMinHeight : DefaultScalarCardMinHeight;
            float preferredHeight = isMachPresentation ? MachScalarCardPreferredHeight : DefaultScalarCardPreferredHeight;
            SetHeightConstraints(scalarFieldCard, minHeight, preferredHeight, 1f);
        }

        if (scalarFieldViewport != null)
        {
            float minHeight = isMachPresentation ? MachScalarViewportMinHeight : DefaultScalarViewportMinHeight;
            float preferredHeight = isMachPresentation ? MachScalarViewportPreferredHeight : DefaultScalarViewportPreferredHeight;
            SetHeightConstraints(scalarFieldViewport, minHeight, preferredHeight, 1f);
        }

        if (legendRoot != null)
        {
            float minHeight = isMachPresentation ? MachLegendMinHeight : DefaultLegendMinHeight;
            float preferredHeight = isMachPresentation ? MachLegendPreferredHeight : DefaultLegendPreferredHeight;
            SetHeightConstraints(legendRoot, minHeight, preferredHeight, 0f);
        }

        RebuildOverviewLayout();
    }

    private void SetActiveIfChanged(RectTransform target, bool isActive)
    {
        if (target != null && target.gameObject.activeSelf != isActive)
            target.gameObject.SetActive(isActive);
    }

    private void UpdateRightPanel()
    {
        if (rightInfoLabels == null || rightInfoLabels.Length < 13)
            return;

        SolverRequest input = latestResponse == null ? null : latestResponse.input;
        SolverResponseFixed fixedGeometry = latestResponse == null ? null : latestResponse.@fixed;
        SolverResponseMetadata metadata = latestResponse == null ? null : latestResponse.metadata;

        rightInfoLabels[0].text = metadata == null ? "-" : metadata.inletBoundaryCondition;
        rightInfoLabels[1].text = input == null ? "-" : input.inletPressureBar.ToString("0.0") + " bar";
        rightInfoLabels[2].text = input == null ? "-" : input.inletTemperatureK.ToString("0") + " K";
        rightInfoLabels[3].text = input == null ? "-" : input.outletDiameter.ToString("0.0");
        rightInfoLabels[4].text = input == null ? "-" : input.diffuserLength.ToString("0.0");
        rightInfoLabels[5].text = input == null ? "-" : input.diffuserProfile;
        rightInfoLabels[6].text = fixedGeometry == null ? "-" : fixedGeometry.inletDiameter.ToString("0.###");
        rightInfoLabels[7].text = fixedGeometry == null ? "-" : fixedGeometry.throatDiameter.ToString("0.###");
        rightInfoLabels[8].text = fixedGeometry == null ? "-" : fixedGeometry.convergingLength.ToString("0.###");
        rightInfoLabels[9].text = GetSolverStatusText();
        rightInfoLabels[10].text = metadata == null ? "-" : GetIterationStatusText(metadata);
        rightInfoLabels[11].text = metadata == null ? "-" : GetResidualStatusText(metadata);
        rightInfoLabels[12].text = "-";
        if (continueConvergenceButton != null)
            continueConvergenceButton.interactable = solverManager != null && solverManager.CanContinueLatestToConvergence();
    }

    private void UpdateChart()
    {
        if (axialChart == null || stations.Count == 0)
            return;

        if (!IsScalarAvailable(selectedScalar))
        {
            axialChart.SetData(null, null, 0f, 0f, 0f);
            SetChartMarkerLabelsActive(false);
            SetText(chartTitleText, "Axial Position vs " + CFDScalarFieldRenderer.GetScalarDisplayName(selectedScalar) + " unavailable");
            UpdateResidualChart();
            return;
        }

        List<SolverPoint> centerline = BuildFullCenterlineProfile();
        if (centerline.Count < 2)
        {
            axialChart.SetData(null, null, 0f, 0f, 0f);
            SetChartMarkerLabelsActive(false);
            SetText(chartTitleText, "Centerline " + CFDScalarFieldRenderer.GetScalarDisplayName(selectedScalar) + " unavailable");
            UpdateResidualChart();
            return;
        }

        float[] x = new float[centerline.Count];
        float[] y = new float[centerline.Count];

        for (int i = 0; i < centerline.Count; i++)
        {
            x[i] = centerline[i].x;
            y[i] = GetScalarValue(centerline[i], selectedScalar);
        }

        float inletX = stations[0].x;
        float throatX = stations[FindThroatIndex()].x;
        float outletX = stations[stations.Count - 1].x;
        float displayMin;
        float displayMax;
        if (TryGetDisplayScalarRange(selectedScalar, out displayMin, out displayMax, true))
        {
            axialChart.SetData(x, y, inletX, throatX, outletX, displayMin, displayMax);
            SetText(chartTitleText, "Nozzle + Plume Centerline " + GetLegendTitle(selectedScalar, displayMin, displayMax));
        }
        else
        {
            axialChart.SetData(x, y, inletX, throatX, outletX);
            SetText(chartTitleText, "Nozzle + Plume Centerline " + CFDScalarFieldRenderer.GetScalarDisplayName(selectedScalar));
        }
        UpdateChartMarkerLabel(chartInletMarkerText, inletX, x[0], x[x.Length - 1]);
        UpdateChartMarkerLabel(chartThroatMarkerText, throatX, x[0], x[x.Length - 1]);
        UpdateChartMarkerLabel(chartOutletMarkerText, outletX, x[0], x[x.Length - 1]);
        SetChartMarkerLabelsActive(true);
        UpdateResidualChart();
    }

    private StationValues GetStationValues(Station station)
    {
        SolverPoint representative = GetCenterlinePoint(station);
        return new StationValues
        {
            mach = representative == null ? 0f : representative.mach,
            pressure = representative == null ? 0f : representative.pressure,
            temperature = representative == null ? 0f : representative.temperature,
            speed = representative == null ? 0f : ResolveSpeed(representative)
        };
    }

    private List<SolverPoint> BuildFullCenterlineProfile()
    {
        List<SolverPoint> sorted = new List<SolverPoint>();
        if (latestResponse != null && latestResponse.points != null)
            sorted.AddRange(latestResponse.points);
        if (latestResponse != null && latestResponse.plumePoints != null)
            sorted.AddRange(latestResponse.plumePoints);

        sorted.Sort(CompareByXThenY);
        List<SolverPoint> centerlineSamples = new List<SolverPoint>();
        SolverPoint best = null;
        float currentX = 0f;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < sorted.Count; i++)
        {
            SolverPoint point = sorted[i];
            if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                continue;

            if (best == null || Mathf.Abs(point.x - currentX) > StationTolerance)
            {
                if (best != null)
                    centerlineSamples.Add(best);

                currentX = point.x;
                best = point;
                bestDistance = Mathf.Abs(point.y);
                continue;
            }

            float distance = Mathf.Abs(point.y);
            if (distance < bestDistance)
            {
                best = point;
                bestDistance = distance;
            }
        }

        if (best != null)
            centerlineSamples.Add(best);

        return centerlineSamples;
    }

    private SolverPoint GetCenterlinePoint(Station station)
    {
        if (station == null || station.points.Count == 0)
            return null;

        SolverPoint best = station.points[0];
        float bestDistance = Mathf.Abs(best.y);
        for (int i = 1; i < station.points.Count; i++)
        {
            float distance = Mathf.Abs(station.points[i].y);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = station.points[i];
            }
        }

        return best;
    }

    private float GetRepresentativeScalar(Station station, CFDScalarFieldRenderer.ScalarField field)
    {
        SolverPoint centerline = GetCenterlinePoint(station);
        if (centerline != null)
            return GetScalarValue(centerline, field);

        if (station == null || station.points.Count == 0)
            return 0f;

        float total = 0f;
        for (int i = 0; i < station.points.Count; i++)
            total += GetScalarValue(station.points[i], field);

        return total / station.points.Count;
    }

    private bool TryGetScalarRange(CFDScalarFieldRenderer.ScalarField field, out float min, out float max, bool includePlume = false)
    {
        min = max = 0f;
        if (latestResponse == null || latestResponse.points == null || latestResponse.points.Length == 0)
            return false;

        int finiteCount = 0;
        bool hasVelocityVector = false;
        AccumulateScalarRange(latestResponse.points, field, ref min, ref max, ref finiteCount, ref hasVelocityVector);

        if (includePlume && latestResponse.plumePoints != null)
            AccumulateScalarRange(latestResponse.plumePoints, field, ref min, ref max, ref finiteCount, ref hasVelocityVector);

        if (finiteCount == 0)
            return false;

        if (field == CFDScalarFieldRenderer.ScalarField.Velocity && !hasVelocityVector)
            return false;

        if (field == CFDScalarFieldRenderer.ScalarField.Density &&
            Mathf.Approximately(min, 0f) && Mathf.Approximately(max, 0f))
        {
            return false;
        }

        return true;
    }

    private bool TryGetDisplayScalarRange(CFDScalarFieldRenderer.ScalarField field, out float min, out float max, bool includePlume = false)
    {
        min = max = 0f;
        if (latestResponse == null || latestResponse.points == null || latestResponse.points.Length == 0)
            return false;

        List<float> values = new List<float>();
        CollectFiniteScalarValues(values, latestResponse.points, field);
        if (includePlume && latestResponse.plumePoints != null)
            CollectFiniteScalarValues(values, latestResponse.plumePoints, field);

        if (values.Count == 0)
            return false;

        values.Sort();
        if (IsSolverFidelityRendering())
        {
            min = values[0];
            max = values[values.Count - 1];
            if (Mathf.Approximately(min, max))
                max = min + 0.0001f;
        }
        else
        {
            CFDScalarFieldRenderer.GetRobustDisplayRange(values, field, out min, out max);
        }
        return true;
    }

    private void CollectFiniteScalarValues(List<float> values, SolverPoint[] points, CFDScalarFieldRenderer.ScalarField field)
    {
        if (values == null || points == null)
            return;

        for (int i = 0; i < points.Length; i++)
        {
            float value = GetScalarValue(points[i], field);
            if (float.IsNaN(value) || float.IsInfinity(value))
                continue;

            values.Add(value);
        }
    }

    private void AccumulateScalarRange(
        SolverPoint[] points,
        CFDScalarFieldRenderer.ScalarField field,
        ref float min,
        ref float max,
        ref int finiteCount,
        ref bool hasVelocityVector)
    {
        if (points == null)
            return;

        for (int i = 0; i < points.Length; i++)
        {
            float value = GetScalarValue(points[i], field);
            if (float.IsNaN(value) || float.IsInfinity(value))
                continue;

            if (field == CFDScalarFieldRenderer.ScalarField.Velocity && HasValidVelocityVector(points[i]))
                hasVelocityVector = true;

            if (finiteCount == 0)
            {
                min = value;
                max = value;
            }
            else
            {
                min = Mathf.Min(min, value);
                max = Mathf.Max(max, value);
            }

            finiteCount++;
        }
    }

    private bool HasValidVelocityVector(SolverPoint point)
    {
        if (point == null)
            return false;

        if (!IsFinite(point.velocityX) || !IsFinite(point.velocityY))
            return false;

        return ResolveSpeed(point) > 0.0001f;
    }

    private bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private bool IsScalarAvailable(CFDScalarFieldRenderer.ScalarField field)
    {
        float min;
        float max;
        return TryGetScalarRange(field, out min, out max);
    }

    private void UpdateScalarButtonAvailability()
    {
        foreach (KeyValuePair<CFDScalarFieldRenderer.ScalarField, Button> pair in scalarButtons)
        {
            bool available = IsScalarAvailable(pair.Key);
            pair.Value.interactable = available;
            SetButtonSelected(pair.Value, pair.Key == selectedScalar);
        }
    }

    private int FindThroatIndex()
    {
        int throatIndex = 0;
        float smallestHeight = float.MaxValue;
        for (int i = 0; i < stations.Count; i++)
        {
            float height = stations[i].maxY - stations[i].minY;
            if (height < smallestHeight)
            {
                smallestHeight = height;
                throatIndex = i;
            }
        }

        return throatIndex;
    }

    private void SetStationCard(StationCardView card, StationValues values)
    {
        if (card == null)
            return;

        SetText(card.primaryLabel, CFDScalarFieldRenderer.GetScalarDisplayName(selectedScalar));
        SetText(card.machValue, values == null ? "-" : FormatStationPrimaryValue(values));
        SetText(card.pressureValue, values == null ? "-" : CFDScalarFieldRenderer.FormatScalarValue(values.pressure, CFDScalarFieldRenderer.ScalarField.Pressure));
        SetText(card.temperatureValue, values == null ? "-" : CFDScalarFieldRenderer.FormatScalarValue(values.temperature, CFDScalarFieldRenderer.ScalarField.Temperature));
    }

    private string FormatStationPrimaryValue(StationValues values)
    {
        if (values == null)
            return "-";

        switch (selectedScalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return CFDScalarFieldRenderer.FormatScalarValue(values.pressure, CFDScalarFieldRenderer.ScalarField.Pressure);
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return CFDScalarFieldRenderer.FormatScalarValue(values.temperature, CFDScalarFieldRenderer.ScalarField.Temperature);
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return CFDScalarFieldRenderer.FormatScalarValue(values.speed, CFDScalarFieldRenderer.ScalarField.Velocity);
            case CFDScalarFieldRenderer.ScalarField.Density:
                return "-";
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return values.mach.ToString("0.000");
        }
    }

    private string GetExitMachText()
    {
        if (stations.Count == 0)
            return "-";

        return GetStationValues(stations[stations.Count - 1]).mach.ToString("0.000");
    }

    private string GetPressureRatioText()
    {
        if (stations.Count == 0)
            return "-";

        float inletPressure = GetStationValues(stations[0]).pressure;
        float outletPressure = GetStationValues(stations[stations.Count - 1]).pressure;
        if (Mathf.Approximately(inletPressure, 0f))
            return "-";

        return (outletPressure / inletPressure).ToString("0.###") + " outlet/inlet static";
    }

    private string GetNozzleLengthText()
    {
        SolverRequest input = latestResponse == null ? null : latestResponse.input;
        SolverResponseFixed fixedGeometry = latestResponse == null ? null : latestResponse.@fixed;

        if (input != null && fixedGeometry != null)
            return (fixedGeometry.convergingLength + input.diffuserLength).ToString("0.###");

        if (stations.Count == 0)
            return "-";

        return (stations[stations.Count - 1].x - stations[0].x).ToString("0.###");
    }

    private string GetSolverStatusText()
    {
        if (latestResponse == null)
            return "unavailable";

        if (!latestResponse.success)
            return "failed";

        if (latestResponse.metadata == null)
            return "unavailable";

        if (latestResponse.metadata.converged)
            return "Converged\nResidual: " + latestResponse.metadata.relativeResidual.ToString("0.###E+0");

        if (latestResponse.metadata.finiteNonConvergedVisualization)
        {
            float residual = latestResponse.metadata.visualizationBestResidual > 0f
                ? latestResponse.metadata.visualizationBestResidual
                : latestResponse.metadata.relativeResidual;
            return "Accepted for visualization\nResidual: " + residual.ToString("0.###E+0") +
                "\nTrue convergence target: " + latestResponse.metadata.trueConvergenceTolerance.ToString("0.###E+0");
        }

        return "completed, not converged";
    }

    private float GetScalarValue(SolverPoint point, CFDScalarFieldRenderer.ScalarField field)
    {
        if (point == null)
            return 0f;

        switch (field)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return point.pressure;
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return point.temperature;
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return ResolveSpeed(point);
            case CFDScalarFieldRenderer.ScalarField.Density:
                return point.density;
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return point.mach;
        }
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

    private string GetLegendTitle(CFDScalarFieldRenderer.ScalarField field, float min, float max)
    {
        if (field == CFDScalarFieldRenderer.ScalarField.Mach)
            return "Mach number M";

        if (field == CFDScalarFieldRenderer.ScalarField.Pressure)
        {
            float maxAbs = Mathf.Max(Mathf.Abs(min), Mathf.Abs(max));
            if (maxAbs >= 1000000f)
                return "Pressure (MPa)";
            if (maxAbs >= 1000f)
                return "Pressure (kPa)";
            return "Pressure (Pa)";
        }

        return CFDScalarFieldRenderer.GetScalarDisplayName(field) + " (" + CFDScalarFieldRenderer.GetScalarUnit(field) + ")";
    }

    private string BuildLegendTickText(float min, float max, CFDScalarFieldRenderer.ScalarField field)
    {
        float q1 = Mathf.Lerp(min, max, 0.25f);
        float q2 = Mathf.Lerp(min, max, 0.5f);
        float q3 = Mathf.Lerp(min, max, 0.75f);
        return CFDScalarFieldRenderer.FormatScalarValue(q1, field) + "    " +
            CFDScalarFieldRenderer.FormatScalarValue(q2, field) + "    " +
            CFDScalarFieldRenderer.FormatScalarValue(q3, field);
    }

    private string GetIterationStatusText(SolverResponseMetadata metadata)
    {
        if (metadata == null)
            return "-";

        if (metadata.finiteNonConvergedVisualization && metadata.visualizationBestIteration > 0)
        {
            if (metadata.passEndIteration > 0)
                return metadata.visualizationBestIteration + " displayed\npass end " + metadata.passEndIteration;

            return metadata.visualizationBestIteration + " displayed";
        }

        return metadata.iterations.ToString();
    }

    private string GetResidualStatusText(SolverResponseMetadata metadata)
    {
        if (metadata == null)
            return "-";

        if (metadata.finiteNonConvergedVisualization && metadata.visualizationBestResidual > 0f)
        {
            if (metadata.passEndResidual > 0f)
                return metadata.visualizationBestResidual.ToString("0.###E+0") + " displayed\npass end " + metadata.passEndResidual.ToString("0.###E+0");

            return metadata.visualizationBestResidual.ToString("0.###E+0") + " displayed";
        }

        return metadata.relativeResidual.ToString("0.###E+0");
    }

    private string GetResidualNoteText(SolverResponseMetadata metadata, float targetResidual)
    {
        if (metadata == null)
            return string.Empty;

        string note = targetResidual > 0f
            ? "Target " + targetResidual.ToString("0.###E+0")
            : "Target unavailable";

        if (metadata.visualizationResidualThreshold > 0f)
            note += " | visualization threshold " + metadata.visualizationResidualThreshold.ToString("0.###E+0");

        if (metadata.finiteNonConvergedVisualization && metadata.visualizationBestIteration > 0)
        {
            note += " | displayed iter " + metadata.visualizationBestIteration +
                " residual " + metadata.visualizationBestResidual.ToString("0.###E+0");
            if (metadata.passEndIteration > 0)
                note += " | pass end " + metadata.passEndIteration + " / " + metadata.passEndResidual.ToString("0.###E+0");
        }

        return note;
    }

    private OverviewVelocityVectorOverlay EnsureVelocityVectorOverlay(RectTransform parent)
    {
        if (parent == null)
            return null;

        Transform existing = parent.Find("VelocityVectorOverlay");
        GameObject overlayObject = existing == null
            ? new GameObject("VelocityVectorOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(OverviewVelocityVectorOverlay))
            : existing.gameObject;
        overlayObject.transform.SetParent(parent, false);

        RectTransform rect = overlayObject.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);

        OverviewVelocityVectorOverlay overlay = overlayObject.GetComponent<OverviewVelocityVectorOverlay>();
        overlay.raycastTarget = false;
        overlay.SetVisible(false);
        return overlay;
    }

    private OverviewScientificPlotOverlay EnsureScientificPlotOverlay(RectTransform parent)
    {
        if (parent == null)
            return null;

        Transform existing = parent.Find("ScientificPlotOverlay");
        GameObject overlayObject = existing == null
            ? new GameObject("ScientificPlotOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(OverviewScientificPlotOverlay))
            : existing.gameObject;
        overlayObject.transform.SetParent(parent, false);

        RectTransform rect = overlayObject.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);

        OverviewScientificPlotOverlay overlay = overlayObject.GetComponent<OverviewScientificPlotOverlay>();
        overlay.raycastTarget = false;
        overlay.color = Color.white;
        return overlay;
    }

    private void UpdateScientificPlotOverlay()
    {
        if (scientificPlotOverlay == null && scalarFieldViewport != null)
            scientificPlotOverlay = EnsureScientificPlotOverlay(scalarFieldViewport);

        if (scientificPlotOverlay == null)
            return;

        scientificPlotOverlay.SetData(latestResponse, scalarFieldRenderer);
        scientificPlotOverlay.transform.SetAsLastSibling();
    }

    private void UpdateVelocityOverlay()
    {
        if (velocityVectorOverlay == null && scalarFieldViewport != null)
            velocityVectorOverlay = EnsureVelocityVectorOverlay(scalarFieldViewport);

        if (velocityVectorOverlay == null)
            return;

        velocityVectorOverlay.SetData(latestResponse, IsSolverFidelityRendering());
        bool showVectors = selectedScalar == CFDScalarFieldRenderer.ScalarField.Velocity && velocityVectorOverlay.HasValidVectors;
        velocityVectorOverlay.SetVisible(showVectors);
        if (showVectors)
            velocityVectorOverlay.transform.SetAsLastSibling();
    }

    private void UpdateResidualChart()
    {
        if (residualChart == null)
            return;

        SolverResponseMetadata metadata = latestResponse == null ? null : latestResponse.metadata;
        if (metadata == null || metadata.residualHistorySamples == null || metadata.residualHistorySamples.Length == 0)
        {
            residualChart.SetData(null, 0, 0f, 0, 0f, 0f, 0f);
            SetText(residualTitleText, "Residual History unavailable");
            SetText(residualNoteText, "No residual samples were included in this result.");
            return;
        }

        float targetResidual = latestResponse.@fixed == null ? 0f : latestResponse.@fixed.tolerance;
        residualChart.SetData(
            metadata.residualHistorySamples,
            metadata.visualizationBestIteration,
            metadata.visualizationBestResidual,
            metadata.passEndIteration,
            metadata.passEndResidual,
            targetResidual,
            metadata.visualizationResidualThreshold);

        SetText(residualTitleText, "Residual History (relative, log scale)");
        SetText(residualNoteText, GetResidualNoteText(metadata, targetResidual));
    }

    private void SetUnavailable()
    {
        SetText(legendMinText, "-");
        SetText(legendTitleText, "Mach number M");
        SetText(legendTicksText, string.Empty);
        SetText(legendMaxText, "-");
        if (axialChart != null)
            axialChart.SetData(null, null, 0f, 0f, 0f);
        if (residualChart != null)
            residualChart.SetData(null, 0, 0f, 0, 0f, 0f, 0f);
        if (scientificPlotOverlay != null)
            scientificPlotOverlay.SetData(null, scalarFieldRenderer);
        SetChartMarkerLabelsActive(false);
        if (velocityVectorOverlay != null)
            velocityVectorOverlay.Clear();
    }

    private void EditGeometry()
    {
        SetPage("GeometryPage", true);
        SetPage("FlowInitializationPopup", false);
        SetPage("MainOverviewPage", false);
    }

    private void NewSimulation()
    {
        selectedScalar = CFDScalarFieldRenderer.ScalarField.Mach;
        ApplyScalarSelection(selectedScalar);
        EditGeometry();
    }

    private void ContinueToConvergence()
    {
        if (solverManager != null)
            solverManager.ContinueLatestToConvergence();
    }

    private void SetPage(string objectName, bool active)
    {
        GameObject target = FindSceneObject(objectName);
        if (target != null)
            target.SetActive(active);
    }

    private RectTransform CreatePanel(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return go.GetComponent<RectTransform>();
    }

    private RectTransform CreateRow(string name, Transform parent, float height)
    {
        RectTransform row = CreatePanel(name, parent, new Color(0f, 0f, 0f, 0f));
        SetLayout(row, -1f, height, 0f);
        HorizontalLayoutGroup layout = EnsureComponent<HorizontalLayoutGroup>(row.gameObject);
        layout.spacing = 8;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        return row;
    }

    private StationCardView CreateStationCard(Transform parent, string title)
    {
        RectTransform card = CreatePanel(title + "StationCard", parent, new Color(0.035f, 0.082f, 0.125f, 0.95f));
        SetLayout(card, 168f, 106f, 0f);
        SetHeightConstraints(card, 106f, 106f, 0f);
        VerticalLayoutGroup layout = EnsureComponent<VerticalLayoutGroup>(card.gameObject);
        layout.padding = new RectOffset(10, 10, 6, 6);
        layout.spacing = 2;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandHeight = false;

        StationCardView view = new StationCardView();
        view.root = card;
        view.title = AddText(card, title, 12, TextAlignmentOptions.Left);
        view.title.fontStyle = FontStyles.Bold;
        view.title.color = new Color(0.35f, 0.88f, 1f, 1f);
        LayoutElement titleLayout = EnsureComponent<LayoutElement>(view.title.gameObject);
        titleLayout.minHeight = 18f;
        titleLayout.preferredHeight = 18f;

        view.machValue = AddStationValueRow(card, "Mach", out view.primaryLabel);
        view.pressureValue = AddStationValueRow(card, "Pressure");
        view.temperatureValue = AddStationValueRow(card, "Temp");
        return view;
    }

    private TMP_Text AddStationValueRow(Transform parent, string label)
    {
        TMP_Text labelText;
        return AddStationValueRow(parent, label, out labelText);
    }

    private TMP_Text AddStationValueRow(Transform parent, string label, out TMP_Text labelText)
    {
        RectTransform row = CreatePanel(label + "StationRow", parent, new Color(0f, 0f, 0f, 0f));
        SetLayout(row, -1f, 20f, 0f);
        SetHeightConstraints(row, 20f, 20f, 0f);
        HorizontalLayoutGroup layout = EnsureComponent<HorizontalLayoutGroup>(row.gameObject);
        layout.spacing = 6;
        layout.childControlWidth = true;
        layout.childControlHeight = true;

        labelText = AddText(row, label, 11, TextAlignmentOptions.Left);
        labelText.color = new Color(0.56f, 0.68f, 0.76f, 1f);
        TMP_Text valueText = AddText(row, "-", 11, TextAlignmentOptions.Right);
        valueText.color = new Color(0.88f, 0.96f, 1f, 1f);
        valueText.enableWordWrapping = false;
        SetFlexible(labelText.rectTransform, 1f);
        SetLayout(valueText.rectTransform, 70f, -1f, 0f);
        return valueText;
    }

    private TMP_Text CreateSummaryCard(Transform parent, string title)
    {
        RectTransform card = CreatePanel(title.Replace(" ", "") + "Card", parent, new Color(0.035f, 0.082f, 0.125f, 0.95f));
        SetLayout(card, 0f, -1f, 1f);
        RectTransform accent = CreatePanel("Accent", card, new Color(0.08f, 0.62f, 0.72f, 0.8f));
        accent.anchorMin = new Vector2(0f, 1f);
        accent.anchorMax = new Vector2(1f, 1f);
        accent.pivot = new Vector2(0.5f, 1f);
        accent.offsetMin = new Vector2(0f, -2f);
        accent.offsetMax = Vector2.zero;
        TMP_Text text = AddText(card, title + "\n-", 12, TextAlignmentOptions.Center);
        Stretch(text.rectTransform, 5f);
        return text;
    }

    private Button CreateButton(Transform parent, string label, bool selected, UnityEngine.Events.UnityAction action)
    {
        GameObject go = new GameObject(label.Replace(" ", "") + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Button button = go.GetComponent<Button>();
        Image image = go.GetComponent<Image>();
        TMP_Text text = AddText(go.transform, label, 13, TextAlignmentOptions.Center);
        Stretch(text.rectTransform, 4f);
        button.onClick.RemoveAllListeners();
        if (action != null)
            button.onClick.AddListener(action);
        LayoutElement layout = EnsureComponent<LayoutElement>(go);
        layout.preferredHeight = 34f;
        layout.flexibleWidth = 1f;
        SetButtonSelected(button, selected);
        return button;
    }

    private Button CreateActionButton(Transform parent, string label, UnityEngine.Events.UnityAction action)
    {
        Button button = CreateButton(parent, label, false, action);
        LayoutElement layout = EnsureComponent<LayoutElement>(button.gameObject);
        layout.preferredHeight = 38f;
        layout.flexibleWidth = 1f;
        return button;
    }

    private TMP_Text CreateChartMarkerLabel(Transform parent, string label)
    {
        TMP_Text text = AddText(parent, label, 10, TextAlignmentOptions.Center);
        text.color = new Color(0.76f, 0.91f, 1f, 0.82f);
        RectTransform rect = text.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0f);
        rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(62f, 16f);
        rect.anchoredPosition = new Vector2(0f, 20f);
        return text;
    }

    private void UpdateChartMarkerLabel(TMP_Text label, float stationX, float minX, float maxX)
    {
        if (label == null)
            return;

        float t = Mathf.Clamp01(Mathf.InverseLerp(minX, maxX, stationX));
        RectTransform rect = label.rectTransform;
        t = Mathf.Clamp(t, 0.06f, 0.94f);
        rect.anchorMin = new Vector2(t, 0f);
        rect.anchorMax = new Vector2(t, 0f);
        rect.anchoredPosition = new Vector2(0f, 20f);
    }

    private void SetChartMarkerLabelsActive(bool isActive)
    {
        if (chartInletMarkerText != null)
            chartInletMarkerText.gameObject.SetActive(isActive);
        if (chartThroatMarkerText != null)
            chartThroatMarkerText.gameObject.SetActive(isActive);
        if (chartOutletMarkerText != null)
            chartOutletMarkerText.gameObject.SetActive(isActive);
    }

    private void QueueScalarRendererRefresh()
    {
        if (!initialized || scalarFieldRenderer == null || latestResponse == null || !latestResponse.success)
            return;

        if (pendingRendererRefresh != null)
            StopCoroutine(pendingRendererRefresh);

        pendingRendererRefresh = StartCoroutine(RefreshScalarRendererAfterLayout(false));
    }

    private IEnumerator RefreshScalarRendererAfterLayout(bool retried)
    {
        yield return null;
        RebuildOverviewLayout();

        Vector2 viewportSize = GetRectSize(scalarFieldViewport);
        Debug.Log("[Overview] Scalar viewport size: " + viewportSize.x.ToString("0.0") + " x " + viewportSize.y.ToString("0.0"));
        if (viewportSize.x < 50f || viewportSize.y < 50f)
        {
            if (!retried)
            {
                pendingRendererRefresh = StartCoroutine(RefreshScalarRendererAfterLayout(true));
                yield break;
            }

            Debug.LogError("[Overview] ScalarFieldViewport is too small for rendering.");
            pendingRendererRefresh = null;
            yield break;
        }

        scalarFieldRenderer.SetViewportRect(scalarFieldViewport);
        ConfigureScalarRendererRectTransform();
        scalarFieldRenderer.SetScalarField(selectedScalar);
        scalarFieldRenderer.RefreshScalarField(latestResponse);
        UpdateScientificPlotOverlay();
        UpdateVelocityOverlay();
        ValidateOverviewLayout();
        pendingRendererRefresh = null;
    }

    private void RebuildOverviewLayout()
    {
        if (mainContent != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(mainContent);
        Canvas.ForceUpdateCanvases();
        if (scalarFieldCard != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(scalarFieldCard);
        Canvas.ForceUpdateCanvases();
    }

    private void ConfigureScalarRendererRectTransform()
    {
        if (scalarFieldRenderer == null || scalarFieldViewport == null)
            return;

        RectTransform rendererRect = scalarFieldRenderer.GetComponent<RectTransform>();
        if (rendererRect == null)
            return;

        rendererRect.SetParent(scalarFieldViewport, false);
        rendererRect.SetAsLastSibling();
        rendererRect.anchorMin = Vector2.zero;
        rendererRect.anchorMax = Vector2.one;
        rendererRect.offsetMin = Vector2.zero;
        rendererRect.offsetMax = Vector2.zero;
    }

    private void CreateScalarButton(Transform parent, string label, CFDScalarFieldRenderer.ScalarField field)
    {
        Button button = CreateButton(parent, label, field == selectedScalar, () => ApplyScalarSelection(field));
        scalarButtons[field] = button;
    }

    private void SetButtonSelected(Button button, bool selected)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image != null)
        {
            if (!button.interactable)
            {
                image.color = new Color(0.035f, 0.055f, 0.075f, 0.74f);
                return;
            }

            image.color = selected ? new Color(0.02f, 0.45f, 0.58f, 0.95f) : new Color(0.045f, 0.09f, 0.135f, 0.92f);
        }
    }

    private void AddHeader(Transform parent, string label)
    {
        TMP_Text text = AddText(parent, label, 18, TextAlignmentOptions.Left);
        LayoutElement layout = EnsureComponent<LayoutElement>(text.gameObject);
        layout.preferredHeight = 34f;
    }

    private void AddNavigationChip(Transform parent, string label, bool active, UnityEngine.Events.UnityAction action)
    {
        RectTransform chip = CreatePanel(label + "NavigationChip", parent, active ? new Color(0.02f, 0.45f, 0.58f, 0.95f) : new Color(0.04f, 0.08f, 0.12f, 0.9f));
        SetLayout(chip, -1f, 36f, 0f);
        Button button = EnsureComponent<Button>(chip.gameObject);
        button.onClick.RemoveAllListeners();
        if (action != null)
            button.onClick.AddListener(action);
        Image image = chip.GetComponent<Image>();
        if (image != null)
            image.raycastTarget = true;
        TMP_Text text = AddText(chip, label, 14, TextAlignmentOptions.Center);
        Stretch(text.rectTransform, 4f);
    }

    private void AddHeaderBlock(Transform parent)
    {
        RectTransform block = CreatePanel("OverviewTitleBlock", parent, new Color(0f, 0f, 0f, 0f));
        SetLayout(block, 0f, 48f, 1f);
        VerticalLayoutGroup layout = EnsureComponent<VerticalLayoutGroup>(block.gameObject);
        layout.spacing = 0;
        layout.childControlWidth = true;
        layout.childControlHeight = false;

        TMP_Text title = AddText(block, "CEE Nozzle CFD Overview", 19, TextAlignmentOptions.Left);
        title.fontStyle = FontStyles.Bold;
        LayoutElement titleLayout = EnsureComponent<LayoutElement>(title.gameObject);
        titleLayout.preferredHeight = 25f;

        TMP_Text subtitle = AddText(block, "2D CFD scalar field", 12, TextAlignmentOptions.Left);
        subtitle.color = new Color(0.52f, 0.68f, 0.78f, 1f);
        LayoutElement subtitleLayout = EnsureComponent<LayoutElement>(subtitle.gameObject);
        subtitleLayout.preferredHeight = 17f;
    }

    private Image CreateLegendGradientImage(Transform parent)
    {
        GameObject go = new GameObject("LegendGradient", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.raycastTarget = false;

        int width = 256;
        int height = 12;
        legendGradientTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        legendGradientTexture.wrapMode = TextureWrapMode.Clamp;
        legendGradientTexture.filterMode = FilterMode.Bilinear;

        Gradient gradient = GetOverviewGradient();
        Color[] pixels = new Color[width * height];
        for (int x = 0; x < width; x++)
        {
            Color color = gradient.Evaluate(width == 1 ? 0f : x / (float)(width - 1));
            for (int y = 0; y < height; y++)
                pixels[y * width + x] = color;
        }

        legendGradientTexture.SetPixels(pixels);
        legendGradientTexture.Apply(false);
        image.sprite = Sprite.Create(legendGradientTexture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f));
        image.type = Image.Type.Simple;
        return image;
    }

    private void RefreshLegendGradientTexture()
    {
        if (legendGradientTexture == null || legendGradientImage == null)
            return;

        Gradient gradient = GetOverviewGradient();
        int width = legendGradientTexture.width;
        int height = legendGradientTexture.height;
        Color[] pixels = new Color[width * height];
        for (int x = 0; x < width; x++)
        {
            Color color = gradient.Evaluate(width == 1 ? 0f : x / (float)(width - 1));
            for (int y = 0; y < height; y++)
                pixels[y * width + x] = color;
        }

        legendGradientTexture.SetPixels(pixels);
        legendGradientTexture.Apply(false);
    }

    private Gradient GetOverviewGradient()
    {
        return IsSolverFidelityRendering()
            ? CFDScalarFieldRenderer.CreateScientificGradient(selectedScalar)
            : CreateOverviewGradient();
    }

    private bool IsSolverFidelityRendering()
    {
        return scalarFieldRenderer != null && scalarFieldRenderer.SolverFidelityRendering;
    }

    private Gradient CreateOverviewGradient()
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

    private void AddSectionHeader(string text)
    {
        TMP_Text label = AddText(rightContent, text, 13, TextAlignmentOptions.Left);
        label.color = new Color(0.35f, 0.88f, 1f, 1f);
        LayoutElement layout = EnsureComponent<LayoutElement>(label.gameObject);
        layout.preferredHeight = 22f;
    }

    private TMP_Text AddInfoRow(string label)
    {
        return AddInfoRow(label, 24f, false);
    }

    private TMP_Text AddInfoRow(string label, float rowHeight, bool wrapValue)
    {
        RectTransform row = CreatePanel(label.Replace(" ", "") + "Row", rightContent, new Color(0f, 0f, 0f, 0f));
        SetLayout(row, -1f, rowHeight, 0f);
        SetHeightConstraints(row, rowHeight, rowHeight, 0f);
        HorizontalLayoutGroup rowLayout = EnsureComponent<HorizontalLayoutGroup>(row.gameObject);
        rowLayout.spacing = 8;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;

        TMP_Text labelText = AddText(row, label, 12, TextAlignmentOptions.Left);
        labelText.color = new Color(0.56f, 0.68f, 0.76f, 1f);
        TMP_Text valueText = AddText(row, "-", wrapValue ? 10 : 12, TextAlignmentOptions.Right);
        valueText.color = new Color(0.88f, 0.96f, 1f, 1f);
        valueText.enableWordWrapping = wrapValue;
        valueText.overflowMode = wrapValue ? TextOverflowModes.Truncate : TextOverflowModes.Overflow;
        SetLayout(labelText.rectTransform, 126f, -1f, 0f);
        SetFlexible(valueText.rectTransform, 1f);
        return valueText;
    }

    private TMP_Text AddCenteredText(Transform parent, string value, int size, Color color)
    {
        TMP_Text text = AddText(parent, value, size, TextAlignmentOptions.Center);
        text.color = color;
        Stretch(text.rectTransform, 10f);
        return text;
    }

    private TMP_Text AddText(Transform parent, string value, int size, TextAlignmentOptions alignment)
    {
        GameObject go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        TMP_Text text = go.GetComponent<TMP_Text>();
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = new Color(0.84f, 0.93f, 1f, 1f);
        text.raycastTarget = false;
        return text;
    }

    private string FormatSummaryValue(string title, string value)
    {
        return "<size=10><color=#8EAABE>" + title + "</color></size>\n<size=17><b><color=#E8F8FF>" + value + "</color></b></size>";
    }

    private void SetText(TMP_Text text, string value)
    {
        if (text != null)
            text.text = value;
    }

    private void SetLayout(RectTransform rect, float preferredWidth, float preferredHeight, float flexibleWidth)
    {
        LayoutElement layout = EnsureComponent<LayoutElement>(rect.gameObject);
        if (preferredWidth >= 0f)
            layout.preferredWidth = preferredWidth;
        if (preferredHeight >= 0f)
            layout.preferredHeight = preferredHeight;
        layout.flexibleWidth = flexibleWidth;
    }

    private void SetHeightConstraints(RectTransform rect, float minHeight, float preferredHeight, float flexibleHeight)
    {
        LayoutElement layout = EnsureComponent<LayoutElement>(rect.gameObject);
        layout.minHeight = minHeight;
        layout.preferredHeight = preferredHeight;
        layout.flexibleHeight = flexibleHeight;
    }

    private void SetFlexible(RectTransform rect, float flexibleWidth)
    {
        LayoutElement layout = EnsureComponent<LayoutElement>(rect.gameObject);
        layout.flexibleWidth = flexibleWidth;
    }

    private void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * padding;
        rect.offsetMax = Vector2.one * -padding;
    }

    private IEnumerator ValidateLayoutAfterRebuild()
    {
        yield return null;
        RebuildOverviewLayout();
        ValidateOverviewLayout();
    }

    private void ValidateOverviewLayout()
    {
        if (mainContent == null || rightPanel == null)
            return;

        Rect mainRect = GetWorldRect(mainContent);
        Rect rightRect = GetWorldRect(rightPanel);
        if (mainRect.xMax > rightRect.xMin + 0.5f)
            Debug.LogWarning("[Overview Layout] MainContent overlaps SimulationInformationPanel.\n" +
                "Main rect: " + FormatRect(mainRect) + "\n" +
                "Right panel rect: " + FormatRect(rightRect));

        if (scalarFieldViewport != null && scalarFieldCard != null && !ContainsRect(GetWorldRect(scalarFieldCard), GetWorldRect(scalarFieldViewport)))
            Debug.LogWarning("[Overview Layout] ScalarFieldViewport is outside ScalarFieldCard.");

        if (scalarFieldViewport != null && stationRow != null)
            WarnIfVerticalOverlap(
                "StationCardRow overlaps ScalarFieldViewport.",
                "Viewport rect",
                GetWorldRect(scalarFieldViewport),
                "Station rect",
                GetWorldRect(stationRow));

        if (scalarFieldCard != null && stationRow != null)
            WarnIfVerticalOverlap(
                "StationCardRow overlaps ScalarFieldCard.",
                "Scalar card rect",
                GetWorldRect(scalarFieldCard),
                "Station rect",
                GetWorldRect(stationRow));

        if (stationRow != null && legendRoot != null)
            WarnIfVerticalOverlap(
                "ScalarLegend overlaps StationCardRow.",
                "Station rect",
                GetWorldRect(stationRow),
                "Legend rect",
                GetWorldRect(legendRoot));

        ValidateStationCardLayout(stationInletCard);
        ValidateStationCardLayout(stationThroatCard);
        ValidateStationCardLayout(stationOutletCard);

        if (legendRoot != null && summaryGrid != null)
            WarnIfVerticalOverlap(
                "SummaryCardRow overlaps ScalarLegendRow.",
                "Legend rect",
                GetWorldRect(legendRoot),
                "Summary rect",
                GetWorldRect(summaryGrid));

        if (summaryGrid != null && chartPanel != null)
            WarnIfVerticalOverlap(
                "AxialDistributionPanel overlaps SummaryCardRow.",
                "Summary rect",
                GetWorldRect(summaryGrid),
                "Chart rect",
                GetWorldRect(chartPanel));
    }

    private void WarnIfVerticalOverlap(string message, string upperName, Rect upperRect, string lowerName, Rect lowerRect)
    {
        const float tolerance = 2f;
        float overlapMin = Mathf.Max(upperRect.yMin, lowerRect.yMin);
        float overlapMax = Mathf.Min(upperRect.yMax, lowerRect.yMax);
        if (overlapMax <= overlapMin + tolerance)
            return;

            Debug.LogWarning("[Overview Layout] " + message + "\n" +
            upperName + ": " + FormatRect(upperRect) + "\n" +
            lowerName + ": " + FormatRect(lowerRect));
    }

    private void ValidateStationCardLayout(StationCardView card)
    {
        if (card == null || card.root == null)
            return;

        Rect cardRect = GetWorldRect(card.root);
        ValidateTextInsideStationCard(card.root.name, "Title", card.title, cardRect);
        ValidateTextInsideStationCard(card.root.name, "Primary label", card.primaryLabel, cardRect);
        ValidateTextInsideStationCard(card.root.name, "Mach value", card.machValue, cardRect);
        ValidateTextInsideStationCard(card.root.name, "Pressure value", card.pressureValue, cardRect);
        ValidateTextInsideStationCard(card.root.name, "Temperature value", card.temperatureValue, cardRect);

        if (summaryGrid != null)
            WarnIfVerticalOverlap(
                card.root.name + " overlaps SummaryCardRow.",
                "Station card rect",
                cardRect,
                "Summary rect",
                GetWorldRect(summaryGrid));
    }

    private void ValidateTextInsideStationCard(string cardName, string textName, TMP_Text text, Rect cardRect)
    {
        if (text == null)
            return;

        Rect textRect = GetWorldRect(text.rectTransform);
        if (ContainsRect(cardRect, textRect))
            return;

        Debug.LogWarning("[Overview Layout] " + cardName + " " + textName + " is outside its station card.\n" +
            "Card rect: " + FormatRect(cardRect) + "\n" +
            "Text rect: " + FormatRect(textRect));
    }

    private Vector2 GetRectSize(RectTransform rect)
    {
        if (rect == null)
            return Vector2.zero;

        Rect worldRect = GetWorldRect(rect);
        return new Vector2(Mathf.Abs(worldRect.width), Mathf.Abs(worldRect.height));
    }

    private string FormatRect(Rect rect)
    {
        return "x=[" + rect.xMin.ToString("0.0") + "," + rect.xMax.ToString("0.0") +
            "], y=[" + rect.yMin.ToString("0.0") + "," + rect.yMax.ToString("0.0") + "]";
    }

    private Rect GetWorldRect(RectTransform rect)
    {
        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
    }

    private bool ContainsRect(Rect outer, Rect inner)
    {
        return inner.xMin >= outer.xMin - 0.5f &&
            inner.xMax <= outer.xMax + 0.5f &&
            inner.yMin >= outer.yMin - 0.5f &&
            inner.yMax <= outer.yMax + 0.5f;
    }

    private void CleanupLegacyOverlayObjects()
    {
        string[] legacyNames =
        {
            "PressureLegendLabel",
            "TemperatureLegendLabel",
            "MinMachLabel",
            "MaxMachLabel",
            "LiveCFDSummary",
            "MachLegend",
            "MachLegendTitle",
            "MachLegendMin",
            "MachLegendMax"
        };

        Transform[] transforms = Resources.FindObjectsOfTypeAll<Transform>();
        for (int i = 0; i < legacyNames.Length; i++)
        {
            for (int j = 0; j < transforms.Length; j++)
            {
                Transform legacy = transforms[j];
                if (legacy == null || legacy.name != legacyNames[i] || !legacy.gameObject.scene.IsValid())
                    continue;

                legacy.gameObject.SetActive(false);
            }
        }
    }

    private void LogScalarFieldCardChildren()
    {
        if (scalarFieldCard == null)
            return;

        string children = string.Empty;
        for (int i = 0; i < scalarFieldCard.childCount; i++)
        {
            if (i > 0)
                children += ", ";
            children += scalarFieldCard.GetChild(i).name;
        }

        Debug.Log("[Overview] ScalarFieldCard children: " + children);
    }

    private RectTransform EnsureRectTransform(GameObject target)
    {
        RectTransform rect = target.GetComponent<RectTransform>();
        if (rect == null)
            rect = target.AddComponent<RectTransform>();
        return rect;
    }

    private T EnsureComponent<T>(GameObject target) where T : Component
    {
        T component = target.GetComponent<T>();
        if (component == null)
            component = target.AddComponent<T>();
        return component;
    }

    private int CompareByXThenY(SolverPoint a, SolverPoint b)
    {
        int xComparison = a.x.CompareTo(b.x);
        return xComparison != 0 ? xComparison : a.y.CompareTo(b.y);
    }

    private GameObject FindSceneObject(string objectName)
    {
        GameObject activeObject = GameObject.Find(objectName);
        if (activeObject != null)
            return activeObject;

        GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i].name == objectName && objects[i].scene.IsValid())
                return objects[i];
        }

        return null;
    }
}
