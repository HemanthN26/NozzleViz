using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class DashboardManager : MonoBehaviour
{
    private enum DashboardTab
    {
        Overview,
        ThreeD,
        Flow
    }

    [Header("Sources")]
    [SerializeField] private SolverManager solverManager;
    [SerializeField] private GeometryOnboardingController geometryController;
    [SerializeField] private CFDScalarFieldRenderer scalarFieldRenderer;
    [SerializeField] private Transform viewWorldParent;
    [SerializeField] private GameObject flowRocketPrefab;

    [Header("Views")]
    [SerializeField] private OverviewView overviewView;
    [SerializeField] private ThreeDView threeDView;
    [SerializeField] private FlowView flowView;

    [Header("Optional UI")]
    [SerializeField] private Transform tabParent;
    [SerializeField] private Button overviewTabButton;
    [SerializeField] private Button modelTabButton;
    [SerializeField] private Button flowTabButton;

    private CanvasGroup dashboardCanvasGroup;
    private SolverResponse latestResponse;
    private DashboardTab selectedTab = DashboardTab.Overview;
    private bool initialized;
    private bool interactionEnabled;

    private void Awake()
    {
        VisualizationLayerUtility.ExcludeVisualizationLayersFromMainCameras();
        Debug.Log("[Dashboard] Awake");
    }

    private void OnEnable()
    {
        Debug.Log("[Dashboard] MainOverviewPage activated");
        Debug.Log("[DASHBOARD TRACE] OnEnable\n" + GetDashboardTraceState("OnEnable") + "\n" + Environment.StackTrace);
        Debug.Log("[Dashboard] OnEnable");
        InitializeOnce();
        if (initialized)
        {
            SetDashboardInteraction(true);
            SwitchToOverview();
        }
    }

    private void OnDisable()
    {
        SetDashboardInteraction(false);
    }

    private void Start()
    {
        Debug.Log("[Dashboard] Start");
    }

    public void RefreshDashboard(SolverResponse response)
    {
        Debug.Log("[Dashboard] RefreshDashboard called");
        Debug.Log("[DASHBOARD TRACE] RefreshDashboard\n" + GetDashboardTraceState("RefreshDashboard") + "\n" + Environment.StackTrace);
        InitializeOnce();
        if (!initialized)
            return;

        latestResponse = response;

        NozzleGeometryData geometry = geometryController != null
            ? geometryController.GetCurrentGeometry()
            : new NozzleGeometryData
            {
                outletDiameter = 10f,
                diffuserLength = 50f,
                diffuserProfile = DiffuserProfileType.Superelliptical
            };
        ApplyResponseFixedGeometry(ref geometry, latestResponse);

        overviewView.Refresh(latestResponse);
        threeDView.Refresh(geometry, latestResponse);
        flowView.Refresh(geometry, latestResponse);
        ApplyTabVisibility();
        Debug.Log("[Dashboard] Refreshed from solver response");
    }

    private void ApplyResponseFixedGeometry(ref NozzleGeometryData geometry, SolverResponse response)
    {
        SolverResponseFixed fixedGeometry = response == null ? null : response.@fixed;
        if (fixedGeometry != null)
            NozzleFixedGeometryConfig.ApplySolverResponseFixedGeometry(fixedGeometry);

        NozzleFixedGeometryConfig.ApplyToGeometry(ref geometry);
    }

    public void EnsureInitialized()
    {
        Debug.Log("[DASHBOARD TRACE] EnsureInitialized\n" + GetDashboardTraceState("EnsureInitialized") + "\n" + Environment.StackTrace);
        InitializeOnce();
        if (initialized)
            SetDashboardInteraction(gameObject.activeInHierarchy);
    }

    public void SwitchToOverview()
    {
        selectedTab = DashboardTab.Overview;
        ApplyTabVisibility();
        Debug.Log("[Dashboard] Showing Overview");
    }

    public void SwitchToModel()
    {
        selectedTab = DashboardTab.ThreeD;
        ApplyTabVisibility();
        Debug.Log("[Dashboard] Showing 3D View");
    }

    public void SwitchToFlow()
    {
        selectedTab = DashboardTab.Flow;
        ApplyTabVisibility();
        Debug.Log("[Dashboard] Showing Flow");
    }

    public void Configure(
        SolverManager solver,
        GeometryOnboardingController geometry,
        CFDScalarFieldRenderer scalarRenderer,
        Transform worldParent)
    {
        Debug.Log("[DASHBOARD TRACE] Configure\n" + GetDashboardTraceState("Configure") + "\n" + Environment.StackTrace);

        if (solverManager == null)
            solverManager = solver;

        if (geometryController == null)
            geometryController = geometry;

        if (scalarFieldRenderer == null)
            scalarFieldRenderer = scalarRenderer;

        if (viewWorldParent == null)
            viewWorldParent = worldParent;
    }

    private void InitializeOnce()
    {
        Debug.Log("[DASHBOARD TRACE] InitializeOnce\n" + GetDashboardTraceState("InitializeOnce") + "\n" + Environment.StackTrace);
        if (initialized)
            return;

        Debug.Log("[Dashboard] MainOverviewPage reference valid: " + (this != null && gameObject != null && transform != null));
        ResolveMissingReferences();
        EnsureCanvasGroup();
        SetDashboardInteraction(false);
        DisableDecorativeRaycasts();
        EnsureViews();
        EnsureTabs();
        PreserveExistingOverviewContent();

        overviewView.Initialize(scalarFieldRenderer, solverManager);
        threeDView.Initialize(viewWorldParent);
        flowView.SetRocketPrefab(flowRocketPrefab);
        flowView.Initialize(viewWorldParent);
        initialized = true;
        SetDashboardInteraction(gameObject.activeInHierarchy);
        Debug.Log("[Dashboard] Initialized");
    }

    private void EnsureViews()
    {
        if (overviewView == null || overviewView.gameObject == null)
        {
            if (overviewView != null)
                Debug.Log("[Dashboard] Reacquired destroyed reference: OverviewViewRoot");
            overviewView = EnsureView<OverviewView>("OverviewViewRoot");
        }

        if (threeDView == null || threeDView.gameObject == null)
        {
            if (threeDView != null)
                Debug.Log("[Dashboard] Reacquired destroyed reference: ThreeDViewRoot");
            threeDView = EnsureView<ThreeDView>("ThreeDViewRoot");
        }

        if (flowView == null || flowView.gameObject == null)
        {
            if (flowView != null)
                Debug.Log("[Dashboard] Reacquired destroyed reference: FlowViewRoot");
            flowView = EnsureView<FlowView>("FlowViewRoot");
        }
    }

    private T EnsureView<T>(string objectName) where T : Component
    {
        Debug.Log("[Dashboard] Ensuring view: " + objectName);

        if (gameObject == null)
            throw new InvalidOperationException("MainOverviewPage missing.");

        Transform parent = transform;
        Transform viewTransform = parent.Find(objectName);
        if (viewTransform == null)
        {
            GameObject viewObject = new GameObject(
                objectName,
                typeof(RectTransform)
            );

            viewObject.transform.SetParent(parent, false);
            viewTransform = viewObject.transform;
        }

        T view = viewTransform.GetComponent<T>();

        if (view == null)
            view = viewTransform.gameObject.AddComponent<T>();

        return view;
    }

    private void EnsureTabs()
    {
        if (gameObject == null)
            throw new InvalidOperationException("MainOverviewPage missing.");

        Transform parent = transform;
        Transform tabBar = parent.Find("TabBar");

        if (tabBar == null)
        {
            GameObject tabRoot = new GameObject(
                "TabBar",
                typeof(RectTransform)
            );

            tabRoot.transform.SetParent(parent, false);
            tabBar = tabRoot.transform;
            Debug.Log("[Dashboard] TabBar created");
        }
        else
        {
            Debug.Log("[Dashboard] TabBar found");
        }

        Debug.Log("[Dashboard] Configuring TabBar");
        tabParent = tabBar;

        RectTransform tabRect = tabBar.GetComponent<RectTransform>();
        tabRect.anchorMin = new Vector2(0f, 0f);
        tabRect.anchorMax = new Vector2(0f, 1f);
        tabRect.pivot = new Vector2(0f, 0.5f);
        tabRect.anchoredPosition = Vector2.zero;
        tabRect.sizeDelta = new Vector2(155f, 0f);

        HorizontalLayoutGroup oldHorizontalLayout = tabBar.GetComponent<HorizontalLayoutGroup>();
        if (oldHorizontalLayout != null)
            oldHorizontalLayout.enabled = false;

        VerticalLayoutGroup layoutGroup = tabBar.GetComponent<VerticalLayoutGroup>();
        if (layoutGroup == null)
            layoutGroup = tabBar.gameObject.AddComponent<VerticalLayoutGroup>();

        layoutGroup.padding = new RectOffset(12, 12, 72, 14);
        layoutGroup.childAlignment = TextAnchor.UpperCenter;
        layoutGroup.spacing = 9f;
        layoutGroup.childControlWidth = true;
        layoutGroup.childControlHeight = false;
        layoutGroup.childForceExpandWidth = true;
        layoutGroup.childForceExpandHeight = false;

        overviewTabButton = overviewTabButton != null ? overviewTabButton : EnsureTabButton("OverviewTab", "Overview", SwitchToOverview);
        modelTabButton = modelTabButton != null ? modelTabButton : EnsureTabButton("ThreeDTab", "3D View", SwitchToModel);
        flowTabButton = flowTabButton != null ? flowTabButton : EnsureTabButton("FlowTab", "Flow", SwitchToFlow);
        Transform oldGeometryTab = tabBar.Find("GeometryTab");
        if (oldGeometryTab != null)
            oldGeometryTab.gameObject.SetActive(false);
        Debug.Log("[Dashboard] TabBar ready");
    }

    private Button EnsureTabButton(string objectName, string label, UnityEngine.Events.UnityAction action)
    {
        if (tabParent == null || tabParent.gameObject == null)
            throw new MissingReferenceException("TabBar transform is not valid while ensuring button " + objectName + ".");

        Transform existingButton = tabParent.Find(objectName);
        GameObject buttonObject;

        if (existingButton == null)
        {
            buttonObject = new GameObject(objectName);
            buttonObject.transform.SetParent(tabParent, false);
        }
        else
        {
            buttonObject = existingButton.gameObject;
        }

        RectTransform rectTransform = buttonObject.GetComponent<RectTransform>();
        if (rectTransform == null)
            rectTransform = buttonObject.AddComponent<RectTransform>();
        rectTransform.sizeDelta = new Vector2(131f, 36f);

        Image image = buttonObject.GetComponent<Image>();
        if (image == null)
            image = buttonObject.AddComponent<Image>();
        image.color = new Color(0.07f, 0.13f, 0.18f, 0.88f);

        Button button = buttonObject.GetComponent<Button>();
        if (button == null)
            button = buttonObject.AddComponent<Button>();
        button.onClick.RemoveListener(action);
        button.onClick.AddListener(action);

        Transform existingLabel = buttonObject.transform.Find("Label");
        GameObject labelObject = existingLabel == null ? new GameObject("Label") : existingLabel.gameObject;
        if (existingLabel == null)
            labelObject.transform.SetParent(buttonObject.transform, false);

        RectTransform labelTransform = labelObject.GetComponent<RectTransform>();
        if (labelTransform == null)
            labelTransform = labelObject.AddComponent<RectTransform>();
        labelTransform.anchorMin = Vector2.zero;
        labelTransform.anchorMax = Vector2.one;
        labelTransform.offsetMin = Vector2.zero;
        labelTransform.offsetMax = Vector2.zero;

        TMP_Text text = labelObject.GetComponent<TMP_Text>();
        if (text == null)
            text = labelObject.AddComponent<TextMeshProUGUI>();
        text.text = label;
        text.fontSize = 14f;
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(0.84f, 0.93f, 1f, 1f);
        text.raycastTarget = false;

        return button;
    }

    private void ApplyTabVisibility()
    {
        Debug.Log("[DASHBOARD TRACE] ApplyTabVisibility\n" + GetDashboardTraceState("ApplyTabVisibility") + "\n" + Environment.StackTrace);
        if (!initialized)
            return;

        VisualizationLayerUtility.ExcludeVisualizationLayersFromMainCameras();
        VisualizationLayerUtility.DisableVisualizationCamerasAtStartup();

        if (!interactionEnabled)
        {
            SetObjectActive(tabParent, false);
            SetObjectActive(GetComponentTransform(overviewView), false);
            SetObjectActive(GetComponentTransform(threeDView), false);
            SetObjectActive(GetComponentTransform(flowView), false);
            return;
        }

        // Overview owns its existing left navigation. The shared left nav is shown on the 3D View and Flow pages.
        SetObjectActive(tabParent, selectedTab != DashboardTab.Overview);
        if (overviewView != null)
            overviewView.SetVisible(selectedTab == DashboardTab.Overview);

        if (threeDView != null)
            threeDView.SetVisible(selectedTab == DashboardTab.ThreeD);

        if (flowView != null)
            flowView.SetPageActive(selectedTab == DashboardTab.Flow);

        UpdateTabVisual(overviewTabButton, selectedTab == DashboardTab.Overview);
        UpdateTabVisual(modelTabButton, selectedTab == DashboardTab.ThreeD);
        UpdateTabVisual(flowTabButton, selectedTab == DashboardTab.Flow);
    }

    private void UpdateTabVisual(Button button, bool isSelected)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image != null)
            image.color = isSelected
                ? new Color(0.08f, 0.36f, 0.48f, 0.95f)
                : new Color(0.07f, 0.13f, 0.18f, 0.88f);
    }

    private void ResolveMissingReferences()
    {
        if (geometryController == null)
            geometryController = FindObjectOfType<GeometryOnboardingController>();

        if (scalarFieldRenderer == null)
            scalarFieldRenderer = FindObjectOfType<CFDScalarFieldRenderer>();

        if (viewWorldParent == null)
        {
            GameObject pointCloud = GameObject.Find("CFDPointCloud");
            if (pointCloud != null)
                viewWorldParent = pointCloud.transform;
        }
    }

    private void EnsureCanvasGroup()
    {
        dashboardCanvasGroup = GetComponent<CanvasGroup>();
        if (dashboardCanvasGroup == null)
            dashboardCanvasGroup = gameObject.AddComponent<CanvasGroup>();
    }

    private void DisableDecorativeRaycasts()
    {
        Image backgroundImage = GetComponent<Image>();
        if (backgroundImage != null)
            backgroundImage.raycastTarget = false;
    }

    private void SetDashboardInteraction(bool enabled)
    {
        interactionEnabled = enabled;

        if (dashboardCanvasGroup == null)
            EnsureCanvasGroup();

        dashboardCanvasGroup.alpha = enabled ? 1f : 0f;
        dashboardCanvasGroup.interactable = enabled;
        dashboardCanvasGroup.blocksRaycasts = enabled;

        SetButtonRaycastEnabled(overviewTabButton, enabled);
        SetButtonRaycastEnabled(modelTabButton, enabled);
        SetButtonRaycastEnabled(flowTabButton, enabled);

        ApplyTabVisibility();

        Debug.Log(enabled ? "[Dashboard] Interaction enabled" : "[Dashboard] Interaction disabled");
    }

    private void SetButtonRaycastEnabled(Button button, bool enabled)
    {
        if (button == null)
            return;

        Image buttonImage = button.GetComponent<Image>();
        if (buttonImage != null)
            buttonImage.raycastTarget = enabled;

        TMP_Text[] labels = button.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < labels.Length; i++)
            labels[i].raycastTarget = false;
    }

    private void SetObjectActive(Transform target, bool isActive)
    {
        if (target != null && target.gameObject.activeSelf != isActive)
            target.gameObject.SetActive(isActive);
    }

    private Transform GetComponentTransform(Component component)
    {
        if (component == null || component.gameObject == null)
            return null;

        return component.transform;
    }

    private void PreserveExistingOverviewContent()
    {
        if (overviewView == null)
            return;

        Transform overviewRoot = overviewView.transform;
        GameObject machSummaryPanel = FindSceneObject("MachSummaryPanel");
        if (machSummaryPanel != null && machSummaryPanel.transform.parent != overviewRoot)
            machSummaryPanel.transform.SetParent(overviewRoot, true);
    }

    private GameObject FindSceneObject(string objectName)
    {
        GameObject activeObject = GameObject.Find(objectName);
        if (activeObject != null)
            return activeObject;

        GameObject[] allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < allObjects.Length; i++)
        {
            GameObject candidate = allObjects[i];
            if (candidate.name == objectName && candidate.scene.IsValid())
                return candidate;
        }

        return null;
    }

    private string GetDashboardTraceState(string methodName)
    {
        UnityEngine.SceneManagement.Scene scene = gameObject.scene;
        return "Method: " + methodName + "\n" +
            "Frame: " + Time.frameCount + "\n" +
            "Dashboard ID: " + GetInstanceID() + "\n" +
            "Path: " + VisualizationLayerUtility.GetHierarchyPath(transform) + "\n" +
            "Scene: " + scene.name + " loaded=" + scene.isLoaded + "\n" +
            "Active: " + gameObject.activeSelf + "/" + gameObject.activeInHierarchy + "\n" +
            "Initialized: " + initialized + "\n" +
            "InteractionEnabled: " + interactionEnabled;
    }
}
