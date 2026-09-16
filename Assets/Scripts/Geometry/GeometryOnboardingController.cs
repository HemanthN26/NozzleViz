using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GeometryOnboardingController : MonoBehaviour
{
    private const float OutletDiameterDefault = 2.2f;
    private const float DiffuserLengthDefault = 2.0f;
    private const float InletPressureDefaultBar = 20f;
    private const float InletTemperatureDefaultK = 2350f;
    private const float OutletDiameterStep = 0.01f;
    private const float DiffuserLengthStep = 0.01f;
    private const float InletPressureStepBar = 0.1f;
    private const float InletTemperatureStepK = 5f;
    private const float ParameterPanelWidth = 300f;
    private const float ParameterRowHeight = 86f;
    private const float ParameterHeaderHeight = 30f;
    private const float ParameterRowSpacing = 12f;
    private const float ParameterItemSpacing = 5f;
    private const float ParameterLabelHeight = 22f;
    private const float ParameterSliderHeight = 26f;
    private const float ParameterValueHeight = 22f;

    [Header("Input Sliders")]
    [SerializeField] private Slider inletDiameterSlider;
    [SerializeField] private Slider throatDiameterSlider;
    [SerializeField] private Slider outletDiameterSlider;
    [SerializeField] private Slider convergingLengthSlider;
    [SerializeField] private Slider divergingLengthSlider;
    [SerializeField] private Slider inletMachSlider;
    [SerializeField] private Slider inletPressureSlider;
    [SerializeField] private Slider inletTemperatureSlider;

    [Header("Live Value Labels")]
    [SerializeField] private TMP_Text inletDiameterValue;
    [SerializeField] private TMP_Text throatDiameterValue;
    [SerializeField] private TMP_Text outletDiameterValue;
    [SerializeField] private TMP_Text convergingLengthValue;
    [SerializeField] private TMP_Text divergingLengthValue;
    [SerializeField] private TMP_Text inletMachValue;
    [SerializeField] private TMP_Text inletPressureValue;
    [SerializeField] private TMP_Text inletTemperatureValue;

    [Header("Profile")]
    [SerializeField] private TMP_Dropdown profileDropdown;

    [Header("Preview")]
    [SerializeField] private NozzleGeometryPreview geometryPreview;

    [Header("Combined Workflow")]
    [SerializeField] private SolverManager solverManager;
    [SerializeField] private GameObject geometryPage;
    [SerializeField] private GameObject flowInitializationPopup;
    [SerializeField] private GameObject mainOverviewPage;

    [Header("CFD Refresh")]
    // Kept for backward compatibility. CFD refresh should be triggered only after
    // a successful FastAPI solver response, not during geometry input edits.
    [SerializeField] private CFDMachDisplay cfdMachDisplay;
    [SerializeField] private CFDPointVisualizer cfdPointVisualizer;

    [Header("Summary Labels")]
    [SerializeField] private TMP_Text areaRatioValue;
    [SerializeField] private TMP_Text throatAreaValue;
    [SerializeField] private TMP_Text exitAreaValue;
    [SerializeField] private TMP_Text totalLengthValue;
    [SerializeField] private TMP_Text summaryConvergingLengthValue;
    [SerializeField] private TMP_Text summaryDivergingLengthValue;
    [SerializeField] private TMP_Text flowRegimeValue;
    [SerializeField] private TMP_Text segmentCountValue;
    [SerializeField] private TMP_Text meshQualityValue;

    private readonly List<Slider> sliders = new List<Slider>();
    private GameObject inletConditionsHeader;

    private void Awake()
    {
        ConfigureSliderRanges();
        ConfigureDropdown();
        EnsureInletConditionControls();
        ConfigureSliderRanges();
        CacheSliders();
        ConfigureVisibleInputs();
        ConfigureParameterPanelLayout();
        EnsureFlowPopupHidden();
    }

    private void OnEnable()
    {
        foreach (Slider slider in sliders)
        {
            if (slider != null)
            {
                slider.onValueChanged.AddListener(OnSliderChanged);
            }
        }

        if (profileDropdown != null)
        {
            profileDropdown.onValueChanged.AddListener(OnProfileChanged);
        }

        Refresh();
    }

    private void OnDisable()
    {
        foreach (Slider slider in sliders)
        {
            if (slider != null)
            {
                slider.onValueChanged.RemoveListener(OnSliderChanged);
            }
        }

        if (profileDropdown != null)
        {
            profileDropdown.onValueChanged.RemoveListener(OnProfileChanged);
        }
    }

    private void ConfigureSliderRanges()
    {
        ConfigureSlider(outletDiameterSlider, 2.0f, 3.0f, OutletDiameterDefault);
        ConfigureSlider(divergingLengthSlider, 2.0f, 3.0f, DiffuserLengthDefault);
        ConfigureSlider(inletPressureSlider, 10f, 30f, InletPressureDefaultBar);
        ConfigureSlider(inletTemperatureSlider, 2200f, 2500f, InletTemperatureDefaultK);
    }

    private void ConfigureSlider(Slider slider, float min, float max, float value)
    {
        if (slider == null)
        {
            return;
        }

        slider.minValue = min;
        slider.maxValue = max;
        slider.value = Mathf.Clamp(value, min, max);
        slider.wholeNumbers = false;
    }

    private void ConfigureDropdown()
    {
        if (profileDropdown == null)
        {
            return;
        }

        profileDropdown.ClearOptions();
        profileDropdown.AddOptions(new List<string>
        {
            "Ellipse",
            "Superelliptical",
            "Cosine",
            "Conical"
        });
        profileDropdown.value = (int)DiffuserProfileType.Ellipse;
        profileDropdown.RefreshShownValue();
    }

    private void CacheSliders()
    {
        sliders.Clear();
        sliders.Add(outletDiameterSlider);
        sliders.Add(divergingLengthSlider);
        sliders.Add(inletPressureSlider);
        sliders.Add(inletTemperatureSlider);
    }

    private void OnSliderChanged(float value)
    {
        Refresh();
    }

    private void OnProfileChanged(int value)
    {
        Refresh();
    }

    private void Refresh()
    {
        NozzleGeometryData geometry = GetGeometry();
        FlowInitializationData inletConditions = GetInletConditions();

        SetText(outletDiameterValue, FormatMetersTwoDecimals(geometry.outletDiameter));
        SetText(divergingLengthValue, FormatMetersTwoDecimals(geometry.diffuserLength));
        SetText(inletPressureValue, inletConditions.inletPressureBar.ToString("0.0") + " bar");
        SetText(inletTemperatureValue, inletConditions.inletTemperature.ToString("0") + " K");

        if (geometryPreview != null)
        {
            geometryPreview.SetGeometry(geometry);
        }

        Debug.Log("Geometry/flow input updated:\n" +
            "outlet=" + geometry.outletDiameter.ToString("0.0") + "\n" +
            "diffuserLength=" + geometry.diffuserLength.ToString("0.0") + "\n" +
            "profile=" + GetProfileDisplayName(geometry.diffuserProfile) + "\n" +
            "T0=" + inletConditions.inletTemperature.ToString("0") + " K\n" +
            "P0=" + inletConditions.inletPressureBar.ToString("0.0") + " bar");

        int segmentCount = EstimateSegmentCount(geometry);

        SetText(areaRatioValue, geometry.AreaRatio.ToString("0.00"));
        SetText(throatAreaValue, $"{geometry.ThroatArea:0.0000} m²");
        SetText(exitAreaValue, $"{geometry.ExitArea:0.0000} m²");
        SetText(totalLengthValue, FormatMeters(geometry.TotalLength));
        SetText(summaryConvergingLengthValue, FormatMeters(geometry.convergingLength));
        SetText(summaryDivergingLengthValue, FormatMeters(geometry.divergingLength));
        SetText(flowRegimeValue, EstimateFlowRegime(geometry));
        SetText(segmentCountValue, segmentCount.ToString());
        SetText(meshQualityValue, EstimateMeshQuality(segmentCount, geometry));
    }

    private NozzleGeometryData GetGeometry()
    {
        float outletDiameter = GetQuantizedSliderValue(outletDiameterSlider, OutletDiameterDefault, OutletDiameterStep);
        float diffuserLength = GetQuantizedSliderValue(divergingLengthSlider, DiffuserLengthDefault, DiffuserLengthStep);
        DiffuserProfileType diffuserProfile = GetDiffuserProfile();

        NozzleGeometryData geometry = new NozzleGeometryData
        {
            outletDiameter = outletDiameter,
            diffuserLength = diffuserLength,
            diffuserProfile = diffuserProfile,

            divergingLength = diffuserLength,
            profileType = ToLegacyProfileType(diffuserProfile)
        };
        NozzleFixedGeometryConfig.ApplyToGeometry(ref geometry);
        return geometry;
    }

    public NozzleGeometryData GetCurrentGeometry()
    {
        return GetGeometry();
    }

    public FlowInitializationData GetCurrentInletConditions()
    {
        return GetInletConditions();
    }

    public float CurrentInletPressureBar => GetInletConditions().inletPressureBar;
    public float CurrentInletTemperatureK => GetInletConditions().inletTemperature;

    public void StartSimulation()
    {
        EnsureFlowPopupHidden();
        Refresh();

        SolverManager manager = ResolveSolverManager();
        if (manager == null)
        {
            Debug.LogError("GeometryOnboardingController missing SolverManager reference.");
            return;
        }

        Debug.Log("Starting simulation from combined Geometry + Inlet Conditions page.");
        manager.PrepareSolverRequest(OnSolverRequestSucceeded);
    }

    private void OnSolverRequestSucceeded(SolverResponse response)
    {
        SetActive(geometryPage == null ? gameObject : geometryPage, false);
        EnsureFlowPopupHidden();
        SetActive(mainOverviewPage, true);
    }

    private float GetSliderValue(Slider slider, float fallback)
    {
        return slider == null ? fallback : slider.value;
    }

    private float GetQuantizedSliderValue(Slider slider, float fallback, float step)
    {
        if (slider == null)
            return fallback;

        float quantizedValue = Quantize(slider.value, step);
        quantizedValue = Mathf.Clamp(quantizedValue, slider.minValue, slider.maxValue);

        if (!Mathf.Approximately(slider.value, quantizedValue))
            slider.SetValueWithoutNotify(quantizedValue);

        return quantizedValue;
    }

    private float Quantize(float value, float step)
    {
        return Mathf.Round(value / step) * step;
    }

    private FlowInitializationData GetInletConditions()
    {
        float inletPressureBar = QuantizePressure(GetSliderValue(inletPressureSlider, InletPressureDefaultBar));
        float inletTemperature = QuantizeTemperature(GetSliderValue(inletTemperatureSlider, InletTemperatureDefaultK));

        if (inletPressureSlider != null && !Mathf.Approximately(inletPressureSlider.value, inletPressureBar))
            inletPressureSlider.SetValueWithoutNotify(inletPressureBar);
        if (inletTemperatureSlider != null && !Mathf.Approximately(inletTemperatureSlider.value, inletTemperature))
            inletTemperatureSlider.SetValueWithoutNotify(inletTemperature);

        return new FlowInitializationData
        {
            inletTemperature = inletTemperature,
            inletPressureBar = inletPressureBar,

            pressureMpa = inletPressureBar * 0.1f,
            temperatureK = inletTemperature,
            regimeType = FlowRegimeType.Subsonic
        };
    }

    private float QuantizePressure(float value)
    {
        return Mathf.Clamp(Mathf.Round(value * 10f) / 10f, 10f, 30f);
    }

    private float QuantizeTemperature(float value)
    {
        return Mathf.Clamp(Mathf.Round(value / 5f) * 5f, 2200f, 2500f);
    }

    private DiffuserProfileType GetDiffuserProfile()
    {
        if (profileDropdown == null)
            return DiffuserProfileType.Ellipse;

        int maxProfileIndex = System.Enum.GetValues(typeof(DiffuserProfileType)).Length - 1;
        int profileIndex = Mathf.Clamp(profileDropdown.value, 0, maxProfileIndex);
        return (DiffuserProfileType)profileIndex;
    }

    private GeometryProfileType ToLegacyProfileType(DiffuserProfileType diffuserProfile)
    {
        switch (diffuserProfile)
        {
            case DiffuserProfileType.Ellipse:
                return GeometryProfileType.Elliptical;
            case DiffuserProfileType.Superelliptical:
                return GeometryProfileType.SuperElliptical;
            case DiffuserProfileType.Cosine:
                return GeometryProfileType.InverseSin;
            case DiffuserProfileType.Conical:
                return GeometryProfileType.CubicHermite;
            default:
                return GeometryProfileType.Elliptical;
        }
    }

    private string GetProfileDisplayName(DiffuserProfileType diffuserProfile)
    {
        switch (diffuserProfile)
        {
            case DiffuserProfileType.Ellipse:
                return "Ellipse";
            case DiffuserProfileType.Superelliptical:
                return "Superelliptical";
            case DiffuserProfileType.Cosine:
                return "Cosine";
            case DiffuserProfileType.Conical:
                return "Conical";
            default:
                return "Ellipse";
        }
    }

    private int EstimateSegmentCount(NozzleGeometryData geometry)
    {
        return Mathf.Clamp(Mathf.CeilToInt(geometry.TotalLength / 0.05f), 24, 96);
    }

    private string EstimateFlowRegime(NozzleGeometryData geometry)
    {
        if (geometry.AreaRatio < 1.15f)
        {
            return "Subsonic";
        }

        if (geometry.AreaRatio < 4.0f)
        {
            return "Transonic / Choked";
        }

        return "Supersonic-capable";
    }

    private string EstimateMeshQuality(int segmentCount, NozzleGeometryData geometry)
    {
        float expansion = geometry.AreaRatio;

        if (segmentCount >= 48 && expansion <= 18f)
        {
            return "Good";
        }

        if (segmentCount >= 32)
        {
            return "Medium";
        }

        return "Coarse";
    }

    private string FormatMeters(float value)
    {
        return $"{value:0.00} m";
    }

    private string FormatMetersTwoDecimals(float value)
    {
        return $"{value:0.00} m";
    }

    private void ConfigureVisibleInputs()
    {
        SetSliderRowActive(inletDiameterSlider, false);
        SetSliderRowActive(throatDiameterSlider, false);
        SetSliderRowActive(convergingLengthSlider, false);
        SetSliderRowActive(inletMachSlider, false);

        SetSliderRowLabel(outletDiameterSlider, outletDiameterValue, "Outlet Diameter");
        SetSliderRowLabel(divergingLengthSlider, divergingLengthValue, "Diffuser Length");
        SetSliderRowLabel(inletPressureSlider, inletPressureValue, "Inlet Pressure");
        SetSliderRowLabel(inletTemperatureSlider, inletTemperatureValue, "Inlet Temperature");
    }

    private void EnsureInletConditionControls()
    {
        if (inletPressureSlider != null && inletTemperatureSlider != null)
            return;

        Transform parent = ResolveInputRowsParent();
        Slider template = divergingLengthSlider != null ? divergingLengthSlider : outletDiameterSlider;
        if (parent == null || template == null || template.transform.parent == null)
            return;

        if (inletConditionsHeader == null)
            inletConditionsHeader = CreateSectionHeader(parent, "INLET CONDITIONS");

        if (inletPressureSlider == null)
            CreateSliderRow(template, parent, "InletPressureRow", "Inlet Pressure", out inletPressureSlider, out inletPressureValue);
        if (inletTemperatureSlider == null)
            CreateSliderRow(template, parent, "InletTemperatureRow", "Inlet Temperature", out inletTemperatureSlider, out inletTemperatureValue);

        ConfigureParameterPanelLayout();
    }

    private Transform ResolveInputRowsParent()
    {
        if (divergingLengthSlider != null && divergingLengthSlider.transform.parent != null)
            return divergingLengthSlider.transform.parent.parent;
        if (outletDiameterSlider != null && outletDiameterSlider.transform.parent != null)
            return outletDiameterSlider.transform.parent.parent;
        return null;
    }

    private GameObject CreateSectionHeader(Transform parent, string text)
    {
        GameObject header = new GameObject("InletConditionsHeader", typeof(RectTransform));
        header.transform.SetParent(parent, false);

        TMP_Text template = FindParametersTitleTemplate() ?? FindLabelTemplate();
        TMP_Text label = header.AddComponent<TextMeshProUGUI>();
        if (template != null)
        {
            label.font = template.font;
            label.fontSharedMaterial = template.fontSharedMaterial;
            label.fontSize = template.fontSize;
            label.fontStyle = template.fontStyle;
            label.color = template.color;
            label.alignment = template.alignment;
        }
        label.text = text;
        if (template == null)
        {
            label.fontSize = 13f;
            label.fontStyle = FontStyles.Bold;
            label.color = new Color(0.72f, 0.9f, 1f, 1f);
        }
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;

        RectTransform rect = header.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(ParameterPanelWidth, ParameterHeaderHeight);

        LayoutElement layoutElement = header.AddComponent<LayoutElement>();
        layoutElement.preferredWidth = ParameterPanelWidth;
        layoutElement.preferredHeight = ParameterHeaderHeight;
        layoutElement.minHeight = ParameterHeaderHeight;
        layoutElement.flexibleWidth = 0f;
        layoutElement.flexibleHeight = 0f;
        return header;
    }

    private void CreateSliderRow(Slider template, Transform parent, string rowName, string labelText, out Slider slider, out TMP_Text valueLabel)
    {
        GameObject row = Instantiate(template.transform.parent.gameObject, parent);
        row.name = rowName;
        row.SetActive(true);

        slider = row.GetComponentInChildren<Slider>(true);
        valueLabel = null;

        TMP_Text[] labels = row.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i].name.ToLowerInvariant().Contains("value") || i == labels.Length - 1)
                valueLabel = labels[i];
        }

        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] != null && labels[i] != valueLabel)
            {
                labels[i].text = labelText;
                break;
            }
        }

        if (slider != null)
            slider.onValueChanged.RemoveAllListeners();

        ConfigureParameterRow(slider, valueLabel);
    }

    private void ConfigureParameterPanelLayout()
    {
        Transform parent = ResolveInputRowsParent();
        if (parent == null)
            return;

        VerticalLayoutGroup panelLayout = parent.GetComponent<VerticalLayoutGroup>();
        if (panelLayout != null)
        {
            panelLayout.spacing = ParameterRowSpacing;
            panelLayout.childControlWidth = false;
            panelLayout.childControlHeight = false;
            panelLayout.childForceExpandWidth = false;
            panelLayout.childForceExpandHeight = false;
        }

        if (inletConditionsHeader != null)
            ConfigureSectionHeaderLayout(inletConditionsHeader);

        ConfigureParameterRow(outletDiameterSlider, outletDiameterValue);
        ConfigureParameterRow(divergingLengthSlider, divergingLengthValue);
        ConfigureParameterRow(inletMachSlider, inletMachValue);
        ConfigureParameterRow(inletPressureSlider, inletPressureValue);
        ConfigureParameterRow(inletTemperatureSlider, inletTemperatureValue);
    }

    private void ConfigureSectionHeaderLayout(GameObject header)
    {
        RectTransform rect = header.GetComponent<RectTransform>();
        if (rect != null)
        {
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(ParameterPanelWidth, ParameterHeaderHeight);
        }

        TMP_Text label = header.GetComponent<TMP_Text>();
        if (label != null)
        {
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
        }

        LayoutElement layoutElement = header.GetComponent<LayoutElement>();
        if (layoutElement == null)
            layoutElement = header.AddComponent<LayoutElement>();

        layoutElement.preferredWidth = ParameterPanelWidth;
        layoutElement.preferredHeight = ParameterHeaderHeight;
        layoutElement.minHeight = ParameterHeaderHeight;
        layoutElement.flexibleWidth = 0f;
        layoutElement.flexibleHeight = 0f;
    }

    private void ConfigureParameterRow(Slider slider, TMP_Text valueLabel)
    {
        if (slider == null || slider.transform.parent == null)
            return;

        GameObject row = slider.transform.parent.gameObject;
        RectTransform rowRect = row.GetComponent<RectTransform>();
        if (rowRect != null)
        {
            rowRect.anchorMin = new Vector2(0f, 0.5f);
            rowRect.anchorMax = new Vector2(0f, 0.5f);
            rowRect.sizeDelta = new Vector2(ParameterPanelWidth, ParameterRowHeight);
        }

        LayoutElement rowLayoutElement = row.GetComponent<LayoutElement>();
        if (rowLayoutElement == null)
            rowLayoutElement = row.AddComponent<LayoutElement>();

        rowLayoutElement.preferredWidth = ParameterPanelWidth;
        rowLayoutElement.preferredHeight = ParameterRowHeight;
        rowLayoutElement.minHeight = ParameterRowHeight;
        rowLayoutElement.flexibleWidth = 0f;
        rowLayoutElement.flexibleHeight = 0f;

        VerticalLayoutGroup rowLayout = row.GetComponent<VerticalLayoutGroup>();
        if (rowLayout != null)
        {
            rowLayout.spacing = ParameterItemSpacing;
            rowLayout.childControlWidth = false;
            rowLayout.childControlHeight = false;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = false;
        }

        TMP_Text[] labels = row.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            ConfigureTextBlock(labels[i], labels[i] == valueLabel ? ParameterValueHeight : ParameterLabelHeight);
        }

        RectTransform sliderRect = slider.GetComponent<RectTransform>();
        if (sliderRect != null)
            sliderRect.sizeDelta = new Vector2(ParameterPanelWidth, ParameterSliderHeight);

        LayoutElement sliderLayoutElement = slider.GetComponent<LayoutElement>();
        if (sliderLayoutElement == null)
            sliderLayoutElement = slider.gameObject.AddComponent<LayoutElement>();

        sliderLayoutElement.preferredWidth = ParameterPanelWidth;
        sliderLayoutElement.preferredHeight = ParameterSliderHeight;
        sliderLayoutElement.minHeight = ParameterSliderHeight;
        sliderLayoutElement.flexibleWidth = 0f;
        sliderLayoutElement.flexibleHeight = 0f;
    }

    private void ConfigureTextBlock(TMP_Text text, float height)
    {
        if (text == null)
            return;

        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;

        RectTransform rect = text.GetComponent<RectTransform>();
        if (rect != null)
            rect.sizeDelta = new Vector2(ParameterPanelWidth, height);

        LayoutElement layoutElement = text.GetComponent<LayoutElement>();
        if (layoutElement == null)
            layoutElement = text.gameObject.AddComponent<LayoutElement>();

        layoutElement.preferredWidth = ParameterPanelWidth;
        layoutElement.preferredHeight = height;
        layoutElement.minHeight = height;
        layoutElement.flexibleWidth = 0f;
        layoutElement.flexibleHeight = 0f;
    }

    private TMP_Text FindLabelTemplate()
    {
        if (outletDiameterValue != null)
            return outletDiameterValue;
        if (divergingLengthValue != null)
            return divergingLengthValue;
        return GetComponentInChildren<TMP_Text>(true);
    }

    private TMP_Text FindParametersTitleTemplate()
    {
        TMP_Text[] labels = Resources.FindObjectsOfTypeAll<TMP_Text>();
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] != null &&
                labels[i].name == "ParametersTitle" &&
                labels[i].gameObject.scene.IsValid())
            {
                return labels[i];
            }
        }

        return null;
    }

    private SolverManager ResolveSolverManager()
    {
        if (solverManager != null)
            return solverManager;

        solverManager = FindObjectOfType<SolverManager>(true);
        return solverManager;
    }

    private void EnsureFlowPopupHidden()
    {
        if (flowInitializationPopup == null)
        {
            GameObject popup = GameObject.Find("FlowInitializationPopup");
            if (popup == null)
            {
                GameObject[] allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
                for (int i = 0; i < allObjects.Length; i++)
                {
                    if (allObjects[i].name == "FlowInitializationPopup" && allObjects[i].scene.IsValid())
                    {
                        popup = allObjects[i];
                        break;
                    }
                }
            }
            flowInitializationPopup = popup;
        }

        SetActive(flowInitializationPopup, false);
    }

    private void SetActive(GameObject target, bool isActive)
    {
        if (target != null)
            target.SetActive(isActive);
    }

    private void SetSliderRowActive(Slider slider, bool isActive)
    {
        if (slider != null && slider.transform.parent != null)
            slider.transform.parent.gameObject.SetActive(isActive);
    }

    private void SetSliderRowLabel(Slider slider, TMP_Text valueLabel, string labelText)
    {
        if (slider == null || slider.transform.parent == null)
            return;

        TMP_Text[] labels = slider.transform.parent.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] != null && labels[i] != valueLabel)
            {
                labels[i].text = labelText;
                return;
            }
        }
    }

    private void SetText(TMP_Text label, string value)
    {
        if (label != null)
        {
            label.text = value;
        }
    }
}
