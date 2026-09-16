using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

public class ThreeDView : MonoBehaviour
{
    [SerializeField] private int maxRenderTextureWidth = 1600;
    [SerializeField] private int maxRenderTextureHeight = 900;
    [SerializeField] private int fallbackRenderTextureWidth = 1280;
    [SerializeField] private int fallbackRenderTextureHeight = 720;
    [SerializeField] private bool showStationMarkers;

    private RectTransform renderDisplayRect;
    private RectTransform scalarSelectorRect;
    private RectTransform cameraToolbarRect;
    private RectTransform clipControlsRect;
    private RectTransform viewportCardRect;
    private RawImage renderImage;
    private TMP_Text statusText;
    private TMP_Text legendTitleText;
    private TMP_Text legendMinText;
    private TMP_Text legendMaxText;
    private TMP_Text infoStripText;
    private RawImage legendGradientImage;
    private RectTransform hoverTooltipRect;
    private TMP_Text hoverTooltipText;
    private RenderTexture renderTexture;
    private Texture2D legendTexture;
    private Camera renderCamera;
    private Transform sceneRoot;
    private Transform cameraPivot;
    private Light keyLight;
    private Light fillLight;
    private Light rimLight;
    private ThreeDNozzleRenderer nozzleRenderer;
    private ThreeDClippingController clippingController;
    private ThreeDCrossSectionRenderer crossSectionRenderer;
    private ThreeDInternalFieldRenderer internalFieldRenderer;
    private ThreeDNozzleCameraController cameraController;
    private ThreeDStationMarkers stationMarkers;
    private ThreeDCFDSampler cfdSampler;
    private SolverResponse latestResponse;
    private NozzleGeometryData latestGeometry;
    private CFDScalarFieldRenderer.ScalarField selectedScalar = CFDScalarFieldRenderer.ScalarField.Mach;
    private Button machButton;
    private Button pressureButton;
    private Button temperatureButton;
    private Button velocityButton;
    private Button densityButton;
    private Toggle inspectToggle;
    private Toggle clipToggle;
    private Slider clipSlider;
    private Toggle clipInvertToggle;
    private Toggle showSectionToggle;
    private Toggle showInternalFieldToggle;
    private Button resetClipButton;
    private bool initialized;
    private bool hasFramedGeometry;
    private bool hasValidResponse;
    private bool diagnosticLoggedForActivation;
    private bool hoverReadyLogged;
    private bool hoverInside;
    private int currentTextureWidth;
    private int currentTextureHeight;
    private readonly StringBuilder hoverTextBuilder = new StringBuilder(192);
    private GameObject hoverMarker;
    private Material hoverMarkerMaterial;

    public Mesh SharedMesh => nozzleRenderer == null ? null : nozzleRenderer.SharedMesh;

    public void Initialize(Transform unusedWorldParent)
    {
        EnsureInitialized();
        SetVisible(false);
    }

    public void Refresh(NozzleGeometryData geometry, SolverResponse response)
    {
        EnsureInitialized();
        latestGeometry = geometry;
        latestResponse = response;
        hasValidResponse = response != null && response.success && response.points != null && response.points.Length > 0;

        try
        {
            EnsureRenderTexture();
            bool rebuiltGeometry = nozzleRenderer.RefreshGeometry(geometry, response);
            if (crossSectionRenderer != null)
                crossSectionRenderer.Initialize(nozzleRenderer.RuntimeMaterial);
            if (cfdSampler == null)
                cfdSampler = new ThreeDCFDSampler();
            cfdSampler.Build(response);
            bool colored = nozzleRenderer.ApplyScalar(response, selectedScalar);
            if (clippingController != null)
                clippingController.Initialize(nozzleRenderer);
            RefreshCrossSection();
            RefreshInternalField(colored);
            if (showStationMarkers)
            {
                stationMarkers.SetVisible(true);
                stationMarkers.Refresh(nozzleRenderer.SharedMesh, geometry, renderCamera);
            }
            else if (stationMarkers != null)
                stationMarkers.SetVisible(false);
            UpdateNozzleInteractionCollider();
            UpdateScalarControls();
            UpdateLegend(colored);
            UpdateInformationStrip();

            if (rebuiltGeometry || !hasFramedGeometry)
            {
                cameraController.FrameBounds(nozzleRenderer.RendererBounds);
                hasFramedGeometry = true;
            }

            SetStatus(string.Empty);
        }
        catch (System.Exception exception)
        {
            Debug.LogError("3D visualization unavailable. " + exception);
            SetStatus("3D visualization unavailable");
        }
    }

    public void SetVisible(bool isVisible)
    {
        gameObject.SetActive(isVisible);
        if (sceneRoot != null)
            sceneRoot.gameObject.SetActive(isVisible);

        if (isVisible)
            EnsureRenderTexture();

        if (!showStationMarkers && stationMarkers != null)
            stationMarkers.SetVisible(false);
        if (!isVisible)
        {
            HideHoverTooltip();
        }

        SetVisualizationCameraActive(renderCamera, isVisible && hasValidResponse);
        if (isVisible && !hasValidResponse)
            SetStatus("No simulation result available.");

        UpdateNozzleInteractionCollider();
        if (isVisible)
        {
            LogThreeDViewReport();
        }
        else
            diagnosticLoggedForActivation = false;
    }

    private void LateUpdate()
    {
        if (!initialized || !gameObject.activeInHierarchy)
            return;

        EnsureRenderTexture();
        UpdateHoverInspection();
    }

    private void EnsureInitialized()
    {
        if (initialized)
            return;

        RectTransform root = EnsureRectTransform(gameObject);
        Stretch(root);

        VerticalLayoutGroup layout = GetOrAdd<VerticalLayoutGroup>(gameObject);
        layout.padding = new RectOffset(172, 18, 18, 18);
        layout.spacing = 10;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        BuildHeader();
        BuildViewportCard();
        BuildInformationStrip();
        EnsureScene();
        UpdateScalarControls();
        UpdateLegend(false);
        UpdateInformationStrip();
        initialized = true;
        SetVisible(false);
        Debug.Log("[3D View] Initialized inactive.");
    }

    private void BuildHeader()
    {
        RectTransform header = CreateChild("ThreeDHeader", transform);
        HorizontalLayoutGroup layout = header.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.spacing = 12;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        LayoutElement headerLayout = header.gameObject.AddComponent<LayoutElement>();
        headerLayout.preferredHeight = 58f;
        headerLayout.flexibleHeight = 0f;

        RectTransform headerText = CreateChild("HeaderText", header);
        VerticalLayoutGroup textLayout = headerText.gameObject.AddComponent<VerticalLayoutGroup>();
        textLayout.spacing = 1;
        textLayout.childAlignment = TextAnchor.MiddleLeft;
        textLayout.childControlWidth = true;
        textLayout.childControlHeight = false;
        LayoutElement textElement = headerText.gameObject.AddComponent<LayoutElement>();
        textElement.flexibleWidth = 1f;

        TMP_Text title = CreateText("3D Nozzle View", 20, FontStyles.Bold, TextAlignmentOptions.Left);
        title.transform.SetParent(headerText, false);
        TMP_Text subtitle = CreateText("Interactive scalar surface inspection", 11, FontStyles.Normal, TextAlignmentOptions.Left);
        subtitle.color = new Color(0.55f, 0.68f, 0.78f, 1f);
        subtitle.transform.SetParent(headerText, false);

        scalarSelectorRect = CreateChild("ScalarSelector", header);
        Image selectorBackground = scalarSelectorRect.gameObject.AddComponent<Image>();
        selectorBackground.color = new Color(0.015f, 0.033f, 0.055f, 0.95f);
        selectorBackground.raycastTarget = false;
        HorizontalLayoutGroup selectorLayout = scalarSelectorRect.gameObject.AddComponent<HorizontalLayoutGroup>();
        selectorLayout.padding = new RectOffset(4, 4, 4, 4);
        selectorLayout.spacing = 4;
        selectorLayout.childControlWidth = false;
        selectorLayout.childControlHeight = true;
        LayoutElement selectorElement = scalarSelectorRect.gameObject.AddComponent<LayoutElement>();
        selectorElement.preferredWidth = 336f;
        selectorElement.preferredHeight = 38f;
        selectorElement.flexibleWidth = 0f;

        machButton = CreateButton(scalarSelectorRect, "Mach", 104f, 30f, () => SetScalar(CFDScalarFieldRenderer.ScalarField.Mach));
        pressureButton = CreateButton(scalarSelectorRect, "Pressure", 104f, 30f, () => SetScalar(CFDScalarFieldRenderer.ScalarField.Pressure));
        temperatureButton = CreateButton(scalarSelectorRect, "Temperature", 112f, 30f, () => SetScalar(CFDScalarFieldRenderer.ScalarField.Temperature));
        velocityButton = CreateButton(scalarSelectorRect, "Velocity", 96f, 30f, () => SetScalar(CFDScalarFieldRenderer.ScalarField.Velocity));
        densityButton = CreateButton(scalarSelectorRect, "Density", 90f, 30f, () => SetScalar(CFDScalarFieldRenderer.ScalarField.Density));
        selectorElement.preferredWidth = 528f;
    }

    private void BuildViewportCard()
    {
        viewportCardRect = CreateChild("ThreeDViewportCard", transform);
        Image card = viewportCardRect.gameObject.AddComponent<Image>();
        card.color = new Color(0.006f, 0.014f, 0.024f, 1f);
        card.raycastTarget = false;
        LayoutElement cardLayout = viewportCardRect.gameObject.AddComponent<LayoutElement>();
        cardLayout.flexibleHeight = 1f;
        cardLayout.minHeight = 420f;

        renderDisplayRect = CreateChild("RenderTextureDisplay", viewportCardRect);
        Stretch(renderDisplayRect, 12f, 12f, 12f, 12f);
        renderImage = renderDisplayRect.gameObject.AddComponent<RawImage>();
        renderImage.color = Color.white;
        renderImage.raycastTarget = false;

        cameraToolbarRect = CreateChild("CameraToolbar", viewportCardRect);
        Anchor(cameraToolbarRect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-18f, -18f), new Vector2(496f, 34f));
        Image toolbarBackground = cameraToolbarRect.gameObject.AddComponent<Image>();
        toolbarBackground.color = new Color(0.01f, 0.025f, 0.04f, 0.82f);
        toolbarBackground.raycastTarget = false;
        HorizontalLayoutGroup toolbarLayout = cameraToolbarRect.gameObject.AddComponent<HorizontalLayoutGroup>();
        toolbarLayout.padding = new RectOffset(5, 5, 4, 4);
        toolbarLayout.spacing = 4;
        toolbarLayout.childControlWidth = false;
        toolbarLayout.childControlHeight = true;

        inspectToggle = CreateToggle(cameraToolbarRect, "Inspect", 78f, false, OnInspectModeChanged);
        CreateButton(cameraToolbarRect, "Reset View", 88f, 26f, () => cameraController.ResetView());
        CreateButton(cameraToolbarRect, "Iso", 52f, 26f, () => cameraController.SetIsometric());
        CreateButton(cameraToolbarRect, "Side", 56f, 26f, () => cameraController.SetSide());
        CreateButton(cameraToolbarRect, "Front", 62f, 26f, () => cameraController.SetFront());
        CreateButton(cameraToolbarRect, "Top", 52f, 26f, () => cameraController.SetTop());

        BuildClipControls(viewportCardRect);

        RectTransform stationOverlay = CreateChild("StationOverlay", viewportCardRect);
        Stretch(stationOverlay);

        BuildLegend(viewportCardRect);

        TMP_Text hint = CreateText("Left drag orbit | Shift-left or middle drag pan | Wheel zoom", 11, FontStyles.Normal, TextAlignmentOptions.Left);
        hint.name = "InteractionHint";
        hint.color = new Color(0.56f, 0.69f, 0.78f, 0.92f);
        hint.transform.SetParent(viewportCardRect, false);
        RectTransform hintRect = hint.rectTransform;
        Anchor(hintRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -18f), new Vector2(360f, 22f));

        statusText = CreateText("3D visualization unavailable", 16, FontStyles.Bold, TextAlignmentOptions.Center);
        statusText.name = "StatusText";
        statusText.transform.SetParent(viewportCardRect, false);
        Stretch(statusText.rectTransform);
        statusText.gameObject.SetActive(false);

        BuildHoverTooltip(viewportCardRect);
    }

    private void BuildLegend(Transform parent)
    {
        RectTransform legend = CreateChild("ScalarLegend", parent);
        Anchor(legend, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 58f), new Vector2(620f, 58f));
        Image background = legend.gameObject.AddComponent<Image>();
        background.color = new Color(0.01f, 0.025f, 0.04f, 0.82f);
        background.raycastTarget = false;
        VerticalLayoutGroup layout = legend.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 8, 8);
        layout.spacing = 4;
        layout.childControlWidth = true;
        layout.childControlHeight = false;

        RectTransform row = CreateChild("LegendGradientRow", legend);
        HorizontalLayoutGroup rowLayout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 8;
        rowLayout.childAlignment = TextAnchor.MiddleCenter;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

        legendMinText = CreateText("0.000", 11, FontStyles.Normal, TextAlignmentOptions.Left);
        legendMinText.transform.SetParent(row, false);
        legendMinText.gameObject.AddComponent<LayoutElement>().preferredWidth = 104f;

        GameObject gradientObject = new GameObject("Gradient", typeof(RectTransform), typeof(RawImage));
        gradientObject.transform.SetParent(row, false);
        legendGradientImage = gradientObject.GetComponent<RawImage>();
        legendGradientImage.raycastTarget = false;
        LayoutElement gradientLayout = gradientObject.AddComponent<LayoutElement>();
        gradientLayout.flexibleWidth = 1f;
        gradientLayout.preferredHeight = 22f;
        gradientLayout.minHeight = 22f;

        legendMaxText = CreateText("1.000", 11, FontStyles.Normal, TextAlignmentOptions.Right);
        legendMaxText.transform.SetParent(row, false);
        legendMaxText.gameObject.AddComponent<LayoutElement>().preferredWidth = 104f;

        legendTitleText = CreateText("Mach (-)", 11, FontStyles.Bold, TextAlignmentOptions.Center);
        legendTitleText.transform.SetParent(legend, false);
        legendTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;
    }

    private void BuildClipControls(Transform parent)
    {
        clipControlsRect = CreateChild("ClipControls", parent);
        Anchor(clipControlsRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -56f), new Vector2(790f, 34f));
        Image background = clipControlsRect.gameObject.AddComponent<Image>();
        background.color = new Color(0.01f, 0.025f, 0.04f, 0.82f);
        background.raycastTarget = false;

        HorizontalLayoutGroup layout = clipControlsRect.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 4, 4);
        layout.spacing = 8;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = false;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        clipToggle = CreateToggle(clipControlsRect, "Enable Clip", 104f, false, OnClipEnabledChanged);
        clipSlider = CreateSlider(clipControlsRect, 180f, 0.5f, OnClipPositionChanged);
        clipInvertToggle = CreateToggle(clipControlsRect, "Invert", 72f, false, OnClipInvertChanged);
        showSectionToggle = CreateToggle(clipControlsRect, "Show Section", 118f, false, OnShowSectionChanged);
        showInternalFieldToggle = CreateToggle(clipControlsRect, "Show Internal Field", 150f, true, OnShowInternalFieldChanged);
        resetClipButton = CreateButton(clipControlsRect, "Reset Clip", 90f, 26f, ResetClip);
    }

    private void BuildHoverTooltip(Transform parent)
    {
        hoverTooltipRect = CreateChild("HoverTooltip", parent);
        hoverTooltipRect.anchorMin = new Vector2(0.5f, 0.5f);
        hoverTooltipRect.anchorMax = new Vector2(0.5f, 0.5f);
        hoverTooltipRect.pivot = new Vector2(0f, 1f);
        hoverTooltipRect.sizeDelta = new Vector2(306f, 164f);

        Image background = hoverTooltipRect.gameObject.AddComponent<Image>();
        background.color = new Color(0.008f, 0.022f, 0.036f, 0.9f);
        background.raycastTarget = false;

        hoverTooltipText = CreateText("", 11, FontStyles.Normal, TextAlignmentOptions.Left);
        hoverTooltipText.transform.SetParent(hoverTooltipRect, false);
        hoverTooltipText.color = Color.white;
        hoverTooltipText.richText = true;
        Stretch(hoverTooltipText.rectTransform, 10f, 8f, 10f, 8f);

        hoverTooltipRect.gameObject.SetActive(false);

        if (!hoverReadyLogged)
        {
            hoverReadyLogged = true;
            Debug.Log("[3D Hover] Ready");
        }
    }

    private Toggle CreateToggle(Transform parent, string label, float width, bool defaultValue, UnityEngine.Events.UnityAction<bool> action)
    {
        GameObject toggleObject = new GameObject(label.Replace(" ", "") + "Toggle", typeof(RectTransform), typeof(Toggle));
        toggleObject.transform.SetParent(parent, false);
        LayoutElement layout = toggleObject.AddComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.preferredHeight = 26f;

        GameObject boxObject = new GameObject("Box", typeof(RectTransform), typeof(Image));
        boxObject.transform.SetParent(toggleObject.transform, false);
        RectTransform boxRect = boxObject.GetComponent<RectTransform>();
        Anchor(boxRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(16f, 16f));
        Image boxImage = boxObject.GetComponent<Image>();
        boxImage.color = new Color(0.035f, 0.07f, 0.105f, 0.96f);

        GameObject checkObject = new GameObject("Check", typeof(RectTransform), typeof(Image));
        checkObject.transform.SetParent(boxObject.transform, false);
        RectTransform checkRect = checkObject.GetComponent<RectTransform>();
        Stretch(checkRect, 3f, 3f, 3f, 3f);
        Image checkImage = checkObject.GetComponent<Image>();
        checkImage.color = new Color(0f, 0.72f, 0.88f, 1f);

        TMP_Text text = CreateText(label, 11, FontStyles.Bold, TextAlignmentOptions.Left);
        text.transform.SetParent(toggleObject.transform, false);
        RectTransform textRect = text.rectTransform;
        Anchor(textRect, Vector2.zero, Vector2.one, new Vector2(0f, 0.5f), new Vector2(21f, 0f), Vector2.zero);
        textRect.offsetMin = new Vector2(21f, 0f);
        textRect.offsetMax = Vector2.zero;

        Toggle toggle = toggleObject.GetComponent<Toggle>();
        toggle.targetGraphic = boxImage;
        toggle.graphic = checkImage;
        toggle.isOn = defaultValue;
        toggle.onValueChanged.AddListener(action);
        return toggle;
    }

    private Slider CreateSlider(Transform parent, float width, float defaultValue, UnityEngine.Events.UnityAction<float> action)
    {
        GameObject sliderObject = new GameObject("ClipPositionSlider", typeof(RectTransform), typeof(Slider));
        sliderObject.transform.SetParent(parent, false);
        LayoutElement layout = sliderObject.AddComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.preferredHeight = 26f;

        GameObject backgroundObject = new GameObject("Background", typeof(RectTransform), typeof(Image));
        backgroundObject.transform.SetParent(sliderObject.transform, false);
        RectTransform backgroundRect = backgroundObject.GetComponent<RectTransform>();
        Anchor(backgroundRect, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        backgroundRect.offsetMin = new Vector2(0f, 10f);
        backgroundRect.offsetMax = new Vector2(0f, -10f);
        Image background = backgroundObject.GetComponent<Image>();
        background.color = new Color(0.035f, 0.07f, 0.105f, 1f);

        GameObject fillAreaObject = new GameObject("Fill Area", typeof(RectTransform));
        fillAreaObject.transform.SetParent(sliderObject.transform, false);
        RectTransform fillAreaRect = fillAreaObject.GetComponent<RectTransform>();
        Stretch(fillAreaRect);

        GameObject fillObject = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillObject.transform.SetParent(fillAreaObject.transform, false);
        Stretch(fillObject.GetComponent<RectTransform>());
        Image fill = fillObject.GetComponent<Image>();
        fill.color = new Color(0f, 0.72f, 0.88f, 0.9f);

        GameObject handleAreaObject = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleAreaObject.transform.SetParent(sliderObject.transform, false);
        RectTransform handleAreaRect = handleAreaObject.GetComponent<RectTransform>();
        Stretch(handleAreaRect, 6f, 0f, 6f, 0f);

        GameObject handleObject = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handleObject.transform.SetParent(handleAreaObject.transform, false);
        RectTransform handleRect = handleObject.GetComponent<RectTransform>();
        handleRect.sizeDelta = new Vector2(12f, 20f);
        Image handle = handleObject.GetComponent<Image>();
        handle.color = new Color(0.84f, 0.93f, 1f, 1f);

        Slider slider = sliderObject.GetComponent<Slider>();
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.value = Mathf.Clamp01(defaultValue);
        slider.fillRect = fillObject.GetComponent<RectTransform>();
        slider.handleRect = handleRect;
        slider.targetGraphic = handle;
        slider.direction = Slider.Direction.LeftToRight;
        slider.onValueChanged.AddListener(action);
        return slider;
    }

    private void OnClipEnabledChanged(bool enabled)
    {
        if (clippingController != null)
            clippingController.SetClippingEnabled(enabled);
        RefreshCrossSection();
        RefreshInternalField(nozzleRenderer != null && nozzleRenderer.HasVertexColors);
    }

    private void OnInspectModeChanged(bool enabled)
    {
        if (cameraController != null)
            cameraController.SetInspectEnabled(enabled);
        UpdateNozzleInteractionCollider();
        if (!enabled)
            HideHoverTooltip();
    }

    private void OnClipPositionChanged(float value)
    {
        if (clipToggle != null && !clipToggle.isOn)
            clipToggle.SetIsOnWithoutNotify(true);

        if (clippingController != null)
            clippingController.SetNormalizedPosition(value);
        RefreshCrossSection();
        RefreshInternalField(nozzleRenderer != null && nozzleRenderer.HasVertexColors);
    }

    private void OnClipInvertChanged(bool enabled)
    {
        if (clippingController != null)
            clippingController.SetInvert(enabled);
        RefreshCrossSection();
        RefreshInternalFieldClipping();
    }

    private void OnShowSectionChanged(bool enabled)
    {
        if (enabled && clipToggle != null && !clipToggle.isOn)
            clipToggle.SetIsOnWithoutNotify(true);
        if (enabled && clippingController != null)
            clippingController.SetClippingEnabled(true);
        RefreshCrossSection();
        RefreshInternalField(nozzleRenderer != null && nozzleRenderer.HasVertexColors);
    }

    private void OnShowInternalFieldChanged(bool enabled)
    {
        RefreshInternalField(nozzleRenderer != null && nozzleRenderer.HasVertexColors);
        UpdateNozzleInteractionCollider();
    }

    private void ResetClip()
    {
        if (clipToggle != null)
            clipToggle.SetIsOnWithoutNotify(false);
        if (clipSlider != null)
            clipSlider.SetValueWithoutNotify(0.5f);
        if (clipInvertToggle != null)
            clipInvertToggle.SetIsOnWithoutNotify(false);

        if (clippingController != null)
            clippingController.ResetClip();
        if (showSectionToggle != null)
            showSectionToggle.SetIsOnWithoutNotify(false);
        RefreshCrossSection();
        RefreshInternalField(nozzleRenderer != null && nozzleRenderer.HasVertexColors);
    }

    private void UpdateHoverInspection()
    {
        if (cameraController == null ||
            !cameraController.InspectEnabled ||
            renderCamera == null ||
            nozzleRenderer == null ||
            !hasValidResponse)
        {
            HideHoverTooltip();
            return;
        }

        Mouse mouse = Mouse.current;
        if (mouse == null)
        {
            HideHoverTooltip();
            return;
        }

        Vector2 screenPosition = mouse.position.ReadValue();
        if (!cameraController.IsPointerAllowedForWorld(screenPosition))
        {
            HideHoverTooltip();
            return;
        }

        Vector2 renderLocalPoint;
        if (!TryGetRenderViewportPoint(screenPosition, out renderLocalPoint))
        {
            HideHoverTooltip();
            return;
        }

        Ray ray = renderCamera.ViewportPointToRay(new Vector3(renderLocalPoint.x, renderLocalPoint.y, 0f));
        RaycastHit hit;
        bool hitSection;
        bool hitInternal;
        if (crossSectionRenderer != null &&
            crossSectionRenderer.IsVisible &&
            crossSectionRenderer.Collider != null &&
            crossSectionRenderer.Collider.Raycast(ray, out hit, renderCamera.farClipPlane))
        {
            hitSection = true;
            hitInternal = false;
        }
        else if (internalFieldRenderer != null &&
            internalFieldRenderer.IsVisible &&
            internalFieldRenderer.Collider != null &&
            internalFieldRenderer.Collider.Raycast(ray, out hit, renderCamera.farClipPlane))
        {
            hitSection = false;
            hitInternal = true;
        }
        else if (nozzleRenderer.Collider != null &&
            nozzleRenderer.Collider.Raycast(ray, out hit, renderCamera.farClipPlane))
        {
            hitSection = false;
            hitInternal = false;
        }
        else
        {
            HideHoverTooltip();
            return;
        }

        if (!hitSection && clippingController != null && clippingController.ClippingEnabled)
        {
            float signedDistance = Vector3.Dot(
                hit.point - clippingController.LastPlanePosition,
                clippingController.LastPlaneNormal);
            if (clippingController.Invert)
                signedDistance = -signedDistance;
            if (signedDistance < 0f)
            {
                HideHoverTooltip();
                return;
            }
        }

        if (!hoverInside)
        {
            hoverInside = true;
            Debug.Log("[3D Hover] Enter");
        }

        Bounds bounds = nozzleRenderer.RendererBounds;
        float normalizedX = Mathf.InverseLerp(bounds.min.x, bounds.max.x, hit.point.x);
        ThreeDCFDSample sample;
        bool sampled = TrySampleHover(hit, hitSection, hitInternal, out sample);
        if (!sampled)
            sample = default;

        UpdateHoverTooltipText(hit.point, normalizedX, sample, sampled);
        PositionHoverTooltip(screenPosition);
        UpdateHoverMarker(hit.point, bounds);
    }

    private bool TryGetRenderViewportPoint(Vector2 screenPosition, out Vector2 viewportPoint)
    {
        viewportPoint = Vector2.zero;
        if (renderDisplayRect == null)
            return false;

        Canvas canvas = renderDisplayRect.GetComponentInParent<Canvas>();
        Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        Vector2 localPoint;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(renderDisplayRect, screenPosition, uiCamera, out localPoint))
            return false;

        Rect rect = renderDisplayRect.rect;
        if (rect.width <= 0f || rect.height <= 0f)
            return false;

        float normalizedX = Mathf.InverseLerp(rect.xMin, rect.xMax, localPoint.x);
        float normalizedY = Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y);
        if (normalizedX < 0f || normalizedX > 1f || normalizedY < 0f || normalizedY > 1f)
            return false;

        viewportPoint = new Vector2(normalizedX, normalizedY);
        return true;
    }

    private bool TrySampleHover(RaycastHit hit, bool hitSection, bool hitInternal, out ThreeDCFDSample sample)
    {
        sample = default;
        if (hitSection && crossSectionRenderer != null)
            return crossSectionRenderer.TrySample(hit.triangleIndex, hit.barycentricCoordinate, out sample);

        if (hitInternal && internalFieldRenderer != null)
            return internalFieldRenderer.TrySample(hit.triangleIndex, hit.barycentricCoordinate, out sample);

        if (cfdSampler == null || !cfdSampler.HasData || nozzleRenderer == null)
            return false;

        Vector3 localPoint = nozzleRenderer.transform.InverseTransformPoint(hit.point);
        float physicalX = cfdSampler.DisplayToPhysicalX(localPoint.x);
        float radius = Mathf.Sqrt(localPoint.y * localPoint.y + localPoint.z * localPoint.z);
        return cfdSampler.TrySample(physicalX, radius, out sample);
    }

    private void UpdateHoverTooltipText(Vector3 worldPosition, float normalizedX, ThreeDCFDSample sample, bool sampled)
    {
        if (hoverTooltipText == null)
            return;

        hoverTextBuilder.Length = 0;
        hoverTextBuilder.Append("<color=#65EEFF>Current Scalar : ");
        hoverTextBuilder.Append(GetScalarName(selectedScalar));
        hoverTextBuilder.AppendLine("</color>");
        if (sampled)
        {
            hoverTextBuilder.Append("Mach           : ");
            hoverTextBuilder.AppendLine(sample.mach.ToString("0.000"));
            hoverTextBuilder.Append("Pressure       : ");
            hoverTextBuilder.AppendLine(CFDScalarFieldRenderer.FormatScalarValue(sample.pressure, CFDScalarFieldRenderer.ScalarField.Pressure));
            hoverTextBuilder.Append("Temperature    : ");
            hoverTextBuilder.AppendLine(CFDScalarFieldRenderer.FormatScalarValue(sample.temperature, CFDScalarFieldRenderer.ScalarField.Temperature));
            hoverTextBuilder.Append("Velocity       : ");
            hoverTextBuilder.AppendLine(CFDScalarFieldRenderer.FormatScalarValue(sample.speed, CFDScalarFieldRenderer.ScalarField.Velocity));
            if (sample.density > 0f)
            {
                hoverTextBuilder.Append("Density        : ");
                hoverTextBuilder.AppendLine(CFDScalarFieldRenderer.FormatScalarValue(sample.density, CFDScalarFieldRenderer.ScalarField.Density));
            }
        }
        else
        {
            hoverTextBuilder.AppendLine("CFD sample     : unavailable");
        }
        hoverTextBuilder.Append("Axial Position : ");
        hoverTextBuilder.Append(Mathf.RoundToInt(Mathf.Clamp01(normalizedX) * 100f));
        hoverTextBuilder.AppendLine("%");
        hoverTextBuilder.Append("World Position : (");
        hoverTextBuilder.Append(worldPosition.x.ToString("0.00"));
        hoverTextBuilder.Append(", ");
        hoverTextBuilder.Append(worldPosition.y.ToString("0.00"));
        hoverTextBuilder.Append(", ");
        hoverTextBuilder.Append(worldPosition.z.ToString("0.00"));
        hoverTextBuilder.Append(")");
        hoverTooltipText.text = hoverTextBuilder.ToString();
    }

    private void PositionHoverTooltip(Vector2 screenPosition)
    {
        if (hoverTooltipRect == null || viewportCardRect == null)
            return;

        Canvas canvas = viewportCardRect.GetComponentInParent<Canvas>();
        Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        Vector2 localPoint;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(viewportCardRect, screenPosition, uiCamera, out localPoint);

        Vector2 size = hoverTooltipRect.sizeDelta;
        Rect bounds = viewportCardRect.rect;
        Vector2 desired = localPoint + new Vector2(18f, -18f);
        desired.x = Mathf.Clamp(desired.x, bounds.xMin + 8f, bounds.xMax - size.x - 8f);
        desired.y = Mathf.Clamp(desired.y, bounds.yMin + size.y + 8f, bounds.yMax - 8f);
        hoverTooltipRect.anchoredPosition = desired;
        hoverTooltipRect.gameObject.SetActive(true);
    }

    private void UpdateHoverMarker(Vector3 point, Bounds bounds)
    {
        EnsureHoverMarker();
        if (hoverMarker == null)
            return;

        float markerSize = Mathf.Max(0.035f, bounds.size.magnitude * 0.006f);
        hoverMarker.transform.position = point;
        hoverMarker.transform.localScale = Vector3.one * markerSize;
        MeshRenderer markerRenderer = hoverMarker.GetComponent<MeshRenderer>();
        if (markerRenderer != null)
            markerRenderer.enabled = true;
        hoverMarker.SetActive(true);
    }

    private void EnsureHoverMarker()
    {
        if (hoverMarker != null)
            return;

        hoverMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        hoverMarker.name = "ThreeDHoverMarker";
        hoverMarker.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(hoverMarker, VisualizationLayerUtility.ThreeDLayer);
        Collider markerCollider = hoverMarker.GetComponent<Collider>();
        if (markerCollider != null)
            Destroy(markerCollider);

        MeshRenderer renderer = hoverMarker.GetComponent<MeshRenderer>();
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null || !shader.isSupported)
            shader = Shader.Find("Unlit/Color");
        if (shader != null)
        {
            hoverMarkerMaterial = new Material(shader)
            {
                name = "ThreeDHoverMarkerMaterial"
            };
            Color markerColor = new Color(0.42f, 0.95f, 1f, 0.95f);
            hoverMarkerMaterial.color = markerColor;
            if (hoverMarkerMaterial.HasProperty("_BaseColor"))
                hoverMarkerMaterial.SetColor("_BaseColor", markerColor);
            if (hoverMarkerMaterial.HasProperty("_Color"))
                hoverMarkerMaterial.SetColor("_Color", markerColor);
            renderer.sharedMaterial = hoverMarkerMaterial;
        }

        hoverMarker.SetActive(false);
    }

    private void HideHoverTooltip()
    {
        if (hoverInside)
        {
            hoverInside = false;
            Debug.Log("[3D Hover] Exit");
        }

        if (hoverTooltipRect != null)
            hoverTooltipRect.gameObject.SetActive(false);
        if (hoverMarker != null)
            hoverMarker.SetActive(false);
    }

    private void UpdateNozzleInteractionCollider()
    {
        bool colliderEnabled =
            gameObject.activeInHierarchy &&
            hasValidResponse &&
            cameraController != null &&
            cameraController.InspectEnabled;

        if (nozzleRenderer != null)
            nozzleRenderer.SetInteractionColliderEnabled(colliderEnabled);
        if (internalFieldRenderer != null)
            internalFieldRenderer.SetInteractionColliderEnabled(colliderEnabled);
    }

    private void BuildInformationStrip()
    {
        RectTransform strip = CreateChild("ThreeDInformationStrip", transform);
        Image background = strip.gameObject.AddComponent<Image>();
        background.color = new Color(0.015f, 0.032f, 0.05f, 0.96f);
        background.raycastTarget = false;
        LayoutElement layout = strip.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 54f;
        layout.flexibleHeight = 0f;

        infoStripText = CreateText("", 12, FontStyles.Normal, TextAlignmentOptions.Center);
        infoStripText.transform.SetParent(strip, false);
        Stretch(infoStripText.rectTransform, 12f, 8f, 12f, 8f);
    }

    private void EnsureScene()
    {
        sceneRoot = new GameObject("ThreeDSceneRoot").transform;
        sceneRoot.gameObject.hideFlags = HideFlags.DontSave;
        sceneRoot.gameObject.SetActive(false);
        VisualizationLayerUtility.ApplyLayerRecursively(sceneRoot.gameObject, VisualizationLayerUtility.ThreeDLayer);

        GameObject nozzleObject = new GameObject("ThreeDNozzleMesh");
        nozzleObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(nozzleObject, VisualizationLayerUtility.ThreeDLayer);
        nozzleRenderer = nozzleObject.AddComponent<ThreeDNozzleRenderer>();
        clippingController = nozzleObject.AddComponent<ThreeDClippingController>();
        stationMarkers = nozzleObject.AddComponent<ThreeDStationMarkers>();
        stationMarkers.SetVisible(false);

        GameObject sectionObject = new GameObject("ThreeDInternalCrossSection");
        sectionObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(sectionObject, VisualizationLayerUtility.ThreeDLayer);
        crossSectionRenderer = sectionObject.AddComponent<ThreeDCrossSectionRenderer>();

        GameObject internalFieldObject = new GameObject("ThreeDInternalField");
        internalFieldObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(internalFieldObject, VisualizationLayerUtility.ThreeDLayer);
        internalFieldRenderer = internalFieldObject.AddComponent<ThreeDInternalFieldRenderer>();

        GameObject keyLightObject = new GameObject("ThreeDKeyLight", typeof(Light));
        keyLightObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(keyLightObject, VisualizationLayerUtility.ThreeDLayer);
        keyLightObject.transform.rotation = Quaternion.Euler(36f, -42f, 0f);
        keyLight = keyLightObject.GetComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 0.92f;
        keyLight.color = new Color(0.9f, 0.97f, 1f, 1f);

        GameObject fillLightObject = new GameObject("ThreeDFillLight", typeof(Light));
        fillLightObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(fillLightObject, VisualizationLayerUtility.ThreeDLayer);
        fillLightObject.transform.rotation = Quaternion.Euler(-18f, 132f, 0f);
        fillLight = fillLightObject.GetComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.26f;
        fillLight.color = new Color(0.58f, 0.73f, 0.9f, 1f);

        GameObject rimLightObject = new GameObject("ThreeDRimLight", typeof(Light));
        rimLightObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(rimLightObject, VisualizationLayerUtility.ThreeDLayer);
        rimLightObject.transform.rotation = Quaternion.Euler(8f, 158f, 0f);
        Light rim = rimLightObject.GetComponent<Light>();
        rim.type = LightType.Directional;
        rim.intensity = 0.18f;
        rim.color = new Color(0.42f, 0.66f, 0.9f, 1f);
        rimLight = rim;

        cameraPivot = new GameObject("ThreeDCameraPivot").transform;
        cameraPivot.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(cameraPivot.gameObject, VisualizationLayerUtility.ThreeDLayer);

        GameObject cameraObject = new GameObject("ThreeDRenderCamera", typeof(Camera), typeof(ThreeDNozzleCameraController));
        cameraObject.transform.SetParent(sceneRoot, false);
        VisualizationLayerUtility.ApplyLayerRecursively(cameraObject, VisualizationLayerUtility.ThreeDLayer);
        renderCamera = cameraObject.GetComponent<Camera>();
        renderCamera.enabled = false;
        renderCamera.orthographic = false;
        renderCamera.clearFlags = CameraClearFlags.SolidColor;
        renderCamera.backgroundColor = new Color(0.012f, 0.025f, 0.038f, 1f);
        renderCamera.nearClipPlane = 0.01f;
        renderCamera.farClipPlane = 100f;
        renderCamera.fieldOfView = 34f;
        renderCamera.targetDisplay = 0;
        renderCamera.cullingMask = VisualizationLayerUtility.ThreeDMask;
        renderCamera.targetTexture = renderTexture;
        Debug.Log("[3D View] Projection=Perspective | FOV=" + renderCamera.fieldOfView.ToString("0.0") +
            " | Near=" + renderCamera.nearClipPlane.ToString("0.###") +
            " | Far=" + renderCamera.farClipPlane.ToString("0.###"));

        cameraController = cameraObject.GetComponent<ThreeDNozzleCameraController>();
        cameraController.Initialize(renderCamera, cameraPivot, renderDisplayRect, new[] { scalarSelectorRect, cameraToolbarRect, clipControlsRect });
        VisualizationLayerUtility.ExcludeVisualizationLayersFromMainCameras();
    }

    private void SetScalar(CFDScalarFieldRenderer.ScalarField scalar)
    {
        selectedScalar = scalar;
        bool colored = nozzleRenderer != null && nozzleRenderer.ApplyScalar(latestResponse, selectedScalar);
        if (clippingController != null)
            clippingController.RefreshMaterial();
        RefreshCrossSection();
        RefreshInternalField(colored);
        UpdateScalarControls();
        UpdateLegend(colored);
        UpdateInformationStrip();
    }

    private void UpdateScalarControls()
    {
        SetButtonState(machButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Mach);
        SetButtonState(pressureButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Pressure);
        SetButtonState(temperatureButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Temperature);
        SetButtonState(velocityButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Velocity);
        SetButtonState(densityButton, selectedScalar == CFDScalarFieldRenderer.ScalarField.Density);
    }

    private void UpdateLegend(bool hasRange)
    {
        if (legendTitleText == null)
            return;

        legendTitleText.text = GetScalarTitle(selectedScalar);
        float min = hasRange && nozzleRenderer != null ? nozzleRenderer.LastScalarMin : 0f;
        float max = hasRange && nozzleRenderer != null ? nozzleRenderer.LastScalarMax : 1f;
        legendMinText.text = FormatScalar(min, selectedScalar);
        legendMaxText.text = FormatScalar(max, selectedScalar);
        UpdateLegendTexture(nozzleRenderer == null ? CFDColorMap.CreateDefault() : nozzleRenderer.ColorMap);
    }

    private void UpdateLegendTexture(Gradient gradient)
    {
        const int width = 256;
        if (legendTexture == null)
        {
            legendTexture = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                name = "ThreeDScalarLegendTexture",
                wrapMode = TextureWrapMode.Clamp
            };
        }

        Gradient activeGradient = gradient ?? CFDColorMap.CreateDefault();
        for (int x = 0; x < width; x++)
            legendTexture.SetPixel(x, 0, activeGradient.Evaluate(x / (float)(width - 1)));

        legendTexture.Apply(false, false);
        if (legendGradientImage != null)
            legendGradientImage.texture = legendTexture;
    }

    private void UpdateInformationStrip()
    {
        if (infoStripText == null)
            return;

        string profile = latestGeometry.diffuserProfile.ToString();
        float length = NozzleMeshUtility.ConvergingLength + Mathf.Max(0f, latestGeometry.diffuserLength);
        string solverStatus = latestResponse != null && latestResponse.metadata != null
            ? (latestResponse.metadata.converged ? "Converged" : "Not converged")
            : "Waiting";
        infoStripText.text = $"Scalar: {GetScalarName(selectedScalar)} | Profile: {profile} | Length: {length:0.0} | Outlet: {latestGeometry.outletDiameter:0.0} | Solver: {solverStatus}";
    }

    private void RefreshCrossSection()
    {
        if (crossSectionRenderer == null)
            return;

        bool visible = showSectionToggle != null &&
            showSectionToggle.isOn &&
            clipToggle != null &&
            clipToggle.isOn &&
            hasValidResponse &&
            cfdSampler != null &&
            cfdSampler.HasData;

        if (!visible)
        {
            crossSectionRenderer.SetVisible(false);
            return;
        }

        float min;
        float max;
        if (!CFDColorMap.TryGetRange(latestResponse, selectedScalar, out min, out max))
        {
            crossSectionRenderer.SetVisible(false);
            return;
        }

        float normalizedPosition = clippingController == null ? 0.5f : clippingController.NormalizedPosition;
        crossSectionRenderer.Initialize(nozzleRenderer == null ? null : nozzleRenderer.RuntimeMaterial);
        crossSectionRenderer.Refresh(
            latestGeometry,
            cfdSampler,
            selectedScalar,
            nozzleRenderer == null ? CFDColorMap.CreateDefault() : nozzleRenderer.ColorMap,
            min,
            max,
            normalizedPosition,
            true);
    }

    private void RefreshInternalField(bool hasRange)
    {
        if (internalFieldRenderer == null)
            return;

        internalFieldRenderer.Initialize(nozzleRenderer == null ? null : nozzleRenderer.RuntimeMaterial);
        EnsureOuterNozzleOpaque();

        bool visible = showInternalFieldToggle != null &&
            showInternalFieldToggle.isOn &&
            hasValidResponse &&
            cfdSampler != null &&
            cfdSampler.HasData &&
            hasRange;

        if (!visible)
        {
            internalFieldRenderer.SetVisible(false);
            UpdateNozzleInteractionCollider();
            return;
        }

        internalFieldRenderer.Refresh(
            latestGeometry,
            cfdSampler,
            selectedScalar,
            nozzleRenderer == null ? CFDColorMap.CreateDefault() : nozzleRenderer.ColorMap,
            nozzleRenderer == null ? 0f : nozzleRenderer.LastScalarMin,
            nozzleRenderer == null ? 1f : nozzleRenderer.LastScalarMax,
            true);
        RefreshInternalFieldClipping();
        UpdateNozzleInteractionCollider();
    }

    private void RefreshInternalFieldClipping()
    {
        if (internalFieldRenderer != null)
            internalFieldRenderer.ApplyClipping(clippingController);
    }

    private void EnsureOuterNozzleOpaque()
    {
        if (nozzleRenderer == null || nozzleRenderer.RuntimeMaterial == null)
            return;

        Material material = nozzleRenderer.RuntimeMaterial;
        if (material.HasProperty("_Opacity"))
            material.SetFloat("_Opacity", 1f);
        if (material.HasProperty("_SrcBlend"))
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
        if (material.HasProperty("_DstBlend"))
            material.SetFloat("_DstBlend", (float)BlendMode.Zero);
        if (material.HasProperty("_ZWrite"))
            material.SetFloat("_ZWrite", 1f);

        material.renderQueue = (int)RenderQueue.Geometry;
        material.SetOverrideTag("RenderType", "Opaque");
    }

    private void EnsureRenderTexture()
    {
        if (renderImage == null || renderCamera == null)
            return;

        Vector2 targetSize = GetViewportTextureSize();
        int width = Mathf.RoundToInt(targetSize.x);
        int height = Mathf.RoundToInt(targetSize.y);
        if (renderTexture != null &&
            Mathf.Abs(width - currentTextureWidth) < 16 &&
            Mathf.Abs(height - currentTextureHeight) < 16)
        {
            return;
        }

        if (renderTexture != null)
        {
            DetachRenderTextureFromCamera(renderTexture, false);
            if (renderImage != null && renderImage.texture == renderTexture)
                renderImage.texture = null;

            renderTexture.Release();
            Destroy(renderTexture);
        }

        renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
        {
            name = "ThreeDViewRenderTexture",
            antiAliasing = 4
        };
        renderTexture.Create();
        currentTextureWidth = width;
        currentTextureHeight = height;
        renderImage.texture = renderTexture;
        renderCamera.targetTexture = renderTexture;
        renderCamera.aspect = width / (float)height;
        Debug.Log($"[3D View] RenderTexture: {width} x {height}");

        if (hasFramedGeometry && nozzleRenderer != null)
            cameraController.FrameBounds(nozzleRenderer.RendererBounds);
    }

    private Vector2 GetViewportTextureSize()
    {
        float width = renderDisplayRect == null ? fallbackRenderTextureWidth : renderDisplayRect.rect.width;
        float height = renderDisplayRect == null ? fallbackRenderTextureHeight : renderDisplayRect.rect.height;
        if (width < 32f || height < 32f)
        {
            width = fallbackRenderTextureWidth;
            height = fallbackRenderTextureHeight;
        }

        float scale = Mathf.Min(1f, Mathf.Min(maxRenderTextureWidth / width, maxRenderTextureHeight / height));
        return new Vector2(Mathf.Max(320, Mathf.RoundToInt(width * scale)), Mathf.Max(180, Mathf.RoundToInt(height * scale)));
    }

    private void SetStatus(string message)
    {
        if (statusText == null)
            return;

        statusText.text = message;
        statusText.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    private void SetVisualizationCameraActive(Camera camera, bool active)
    {
        if (camera == null)
            return;

        if (active && camera.targetTexture == null)
        {
            Debug.LogError($"[{name}] Cannot enable visualization camera without RenderTexture.");
            camera.enabled = false;
            return;
        }

        camera.enabled = active;
        if (!active)
            Debug.Log("[3D View] Camera disabled: page inactive.");
    }

    private void LogThreeDViewReport()
    {
        if (diagnosticLoggedForActivation)
            return;

        diagnosticLoggedForActivation = true;
        Mesh mesh = nozzleRenderer == null ? null : nozzleRenderer.SharedMesh;
        Material material = nozzleRenderer == null ? null : GetNozzleMaterial();
        Shader shader = material == null ? null : material.shader;
        string pipeline = GraphicsSettings.currentRenderPipeline == null
            ? "Built-in"
            : GraphicsSettings.currentRenderPipeline.GetType().FullName;
        Debug.Log(
            "[3D VIEW REPORT]\n" +
            "Render pipeline: " + pipeline + "\n" +
            "Mesh vertices: " + (mesh == null ? 0 : mesh.vertexCount) + "\n" +
            "Mesh triangles: " + (mesh == null || mesh.triangles == null ? 0 : mesh.triangles.Length / 3) + "\n" +
            "Renderer bounds: " + (nozzleRenderer == null ? "missing" : nozzleRenderer.RendererBounds.ToString()) + "\n" +
            "Material: " + (material == null ? "null" : material.name) + "\n" +
            "Shader: " + (shader == null ? "null" : shader.name) + "\n" +
            "Shader supported: " + (shader != null && shader.isSupported) + "\n" +
            "Vertex colours: " + (mesh != null && mesh.colors != null && mesh.colors.Length == mesh.vertexCount) + "\n" +
            "RenderTexture: " + (renderTexture == null ? "null" : renderTexture.width + " x " + renderTexture.height) + "\n" +
            "Camera position: " + (cameraController == null ? Vector3.zero : cameraController.CameraPosition) + "\n" +
            "Camera target: " + (cameraController == null ? Vector3.zero : cameraController.TargetPosition) + "\n" +
            "Scalar: " + selectedScalar + "\n" +
            "Scalar min/max: " + (nozzleRenderer == null ? "missing" : nozzleRenderer.LastScalarMin.ToString("0.###") + " / " + nozzleRenderer.LastScalarMax.ToString("0.###")));
        Debug.Log(
            "[3D DEPTH REPORT]\n" +
            "Shader: " + (shader == null ? "null" : shader.name) + "\n" +
            "Lit: " + (nozzleRenderer != null && nozzleRenderer.UsesLitShader) + "\n" +
            "Normals: " + (nozzleRenderer == null ? "missing" : nozzleRenderer.NormalCount + " / " + nozzleRenderer.VertexCount + " valid=" + nozzleRenderer.HasValidNormals) + "\n" +
            "Vertices: " + (mesh == null ? 0 : mesh.vertexCount) + "\n" +
            "Caps: " + (nozzleRenderer != null && nozzleRenderer.HasRimGeometry ? "subtle inlet/outlet rim geometry" : "none") + "\n" +
            "Projection: " + (renderCamera != null && !renderCamera.orthographic ? "Perspective" : "Orthographic") + "\n" +
            "FOV: " + (renderCamera == null ? 0f : renderCamera.fieldOfView).ToString("0.0") + "\n" +
            "Key light: " + FormatLight(keyLight) + "\n" +
            "Fill light: " + FormatLight(fillLight) + "\n" +
            "Bounds: " + (nozzleRenderer == null ? "missing" : nozzleRenderer.RendererBounds.ToString()) + "\n" +
            "Camera distance: " + (cameraController == null ? 0f : cameraController.Distance).ToString("0.###"));
    }

    private Material GetNozzleMaterial()
    {
        MeshRenderer renderer = nozzleRenderer == null ? null : nozzleRenderer.GetComponent<MeshRenderer>();
        return renderer == null ? null : renderer.sharedMaterial;
    }

    private string FormatLight(Light light)
    {
        if (light == null)
            return "missing";

        return light.name + " intensity=" + light.intensity.ToString("0.##") +
            " rotation=" + light.transform.rotation.eulerAngles.ToString("F1");
    }

    private Button CreateButton(Transform parent, string label, float width, float height, UnityEngine.Events.UnityAction action)
    {
        GameObject buttonObject = new GameObject(label + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(parent, false);
        Image image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.035f, 0.07f, 0.105f, 0.96f);
        Button button = buttonObject.GetComponent<Button>();
        button.onClick.AddListener(action);
        LayoutElement layout = buttonObject.AddComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.preferredHeight = height;

        TMP_Text text = CreateText(label, 11, FontStyles.Bold, TextAlignmentOptions.Center);
        text.transform.SetParent(buttonObject.transform, false);
        Stretch(text.rectTransform);
        return button;
    }

    private void SetButtonState(Button button, bool selected)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image != null)
            image.color = selected ? new Color(0f, 0.72f, 0.88f, 0.96f) : new Color(0.035f, 0.07f, 0.105f, 0.96f);

        TMP_Text label = button.GetComponentInChildren<TMP_Text>();
        if (label != null)
            label.color = selected ? Color.white : new Color(0.74f, 0.84f, 0.92f, 1f);
    }

    private TMP_Text CreateText(string textValue, int size, FontStyles style, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        TMP_Text text = textObject.GetComponent<TMP_Text>();
        text.text = textValue;
        text.fontSize = size;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = new Color(0.84f, 0.93f, 1f, 1f);
        text.raycastTarget = false;
        return text;
    }

    private RectTransform CreateChild(string objectName, Transform parent)
    {
        GameObject child = new GameObject(objectName, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return child.GetComponent<RectTransform>();
    }

    private T GetOrAdd<T>(GameObject target) where T : Component
    {
        T component = target.GetComponent<T>();
        return component == null ? target.AddComponent<T>() : component;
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
        Stretch(rect, 0f, 0f, 0f, 0f);
    }

    private void Stretch(RectTransform rect, float left, float top, float right, float bottom)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
    }

    private void Anchor(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPosition, Vector2 size)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
    }

    private string GetScalarName(CFDScalarFieldRenderer.ScalarField scalar)
    {
        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return "Pressure";
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return "Temperature";
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return "Velocity";
            case CFDScalarFieldRenderer.ScalarField.Density:
                return "Density";
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return "Mach";
        }
    }

    private string GetScalarTitle(CFDScalarFieldRenderer.ScalarField scalar)
    {
        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return "Pressure (Pa)";
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return "Temperature (K)";
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return "Velocity (m/s)";
            case CFDScalarFieldRenderer.ScalarField.Density:
                return "Density (kg/m3)";
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return "Mach (-)";
        }
    }

    private string FormatScalar(float value, CFDScalarFieldRenderer.ScalarField scalar)
    {
        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return CFDScalarFieldRenderer.FormatScalarValue(value, CFDScalarFieldRenderer.ScalarField.Pressure);
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return CFDScalarFieldRenderer.FormatScalarValue(value, CFDScalarFieldRenderer.ScalarField.Temperature);
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return CFDScalarFieldRenderer.FormatScalarValue(value, CFDScalarFieldRenderer.ScalarField.Velocity);
            case CFDScalarFieldRenderer.ScalarField.Density:
                return CFDScalarFieldRenderer.FormatScalarValue(value, CFDScalarFieldRenderer.ScalarField.Density);
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return value.ToString("0.000");
        }
    }

    private void OnDestroy()
    {
        if (renderTexture != null)
        {
            DetachRenderTextureFromCamera(renderTexture, true);
            if (renderImage != null && renderImage.texture == renderTexture)
                renderImage.texture = null;

            renderTexture.Release();
            Destroy(renderTexture);
            renderTexture = null;
        }

        if (legendTexture != null)
        {
            Destroy(legendTexture);
            legendTexture = null;
        }

        if (hoverMarkerMaterial != null)
        {
            Destroy(hoverMarkerMaterial);
            hoverMarkerMaterial = null;
        }
    }

    private void DetachRenderTextureFromCamera(RenderTexture targetTexture, bool disableCamera)
    {
        if (renderCamera == null || targetTexture == null)
            return;

        if (renderCamera.targetTexture != targetTexture)
            return;

        if (disableCamera)
            renderCamera.enabled = false;

        renderCamera.targetTexture = null;
    }
}
