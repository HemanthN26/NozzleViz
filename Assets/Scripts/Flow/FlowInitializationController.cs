using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

[Serializable]
public class FlowInitializationEvent : UnityEvent<FlowInitializationData>
{
}

public class FlowInitializationController : MonoBehaviour
{
    [Header("Workflow Pages")]
    [SerializeField] private GameObject geometryPage;
    [SerializeField] private GameObject flowInitializationPopup;
    [SerializeField] private GameObject mainOverviewPage;

    [Header("Parameter Sliders")]
    [SerializeField] private Slider pressureSlider;
    [SerializeField] private Slider temperatureSlider;
    [SerializeField] private Slider densitySlider;
    [SerializeField] private Slider velocitySlider;

    [Header("Live Value Labels")]
    [SerializeField] private TMP_Text pressureValueText;
    [SerializeField] private TMP_Text temperatureValueText;
    [SerializeField] private TMP_Text densityValueText;
    [SerializeField] private TMP_Text velocityValueText;

    [Header("Regime Cards")]
    [SerializeField] private Button subsonicCardButton;
    [SerializeField] private Button supersonicCardButton;
    [SerializeField] private Button shockwaveCardButton;
    [SerializeField] private Image subsonicCardBackground;
    [SerializeField] private Image supersonicCardBackground;
    [SerializeField] private Image shockwaveCardBackground;
    [SerializeField] private TMP_Text subsonicCardTitle;
    [SerializeField] private TMP_Text supersonicCardTitle;
    [SerializeField] private TMP_Text shockwaveCardTitle;

    [Header("Actions")]
    [SerializeField] private Button startSimulationButton;
    [SerializeField] private Button closePopupButton;

    [Header("Style")]
    [SerializeField] private Color inactiveCardColor = new Color(0.035f, 0.075f, 0.14f, 1f);
    [SerializeField] private Color activeCardColor = new Color(0.02f, 0.42f, 0.55f, 1f);
    [SerializeField] private Color inactiveTextColor = new Color(0.65f, 0.78f, 0.95f, 1f);
    [SerializeField] private Color activeTextColor = new Color(0.9f, 1f, 1f, 1f);

    [Header("Events")]
    [SerializeField] private FlowInitializationEvent onSimulationStarted;

    public FlowInitializationData CurrentData { get; private set; }

    private FlowRegimeType selectedRegime = FlowRegimeType.Subsonic;

    private void Awake()
    {
        ConfigureSliderRanges();
        RefreshValues();
        RefreshRegimeCards();
    }

    private void OnEnable()
    {
        AddListeners();
    }

    private void OnDisable()
    {
        RemoveListeners();
    }

    public void OpenPopup()
    {
        SetActive(geometryPage, true);
        SetActive(flowInitializationPopup, true);
        SetActive(mainOverviewPage, false);
        RefreshValues();
        RefreshRegimeCards();
    }

    public void ClosePopup()
    {
        SetActive(flowInitializationPopup, false);
    }

    public void SelectSubsonic()
    {
        SelectRegime(FlowRegimeType.Subsonic);
    }

    public void SelectSupersonic()
    {
        SelectRegime(FlowRegimeType.Supersonic);
    }

    public void SelectShockwave()
    {
        SelectRegime(FlowRegimeType.Shockwave);
    }

    public void StartSimulation()
    {
        RefreshValues();

        SetActive(geometryPage, false);
        SetActive(flowInitializationPopup, false);
        SetActive(mainOverviewPage, true);

        onSimulationStarted?.Invoke(CurrentData);
    }

    private void ConfigureSliderRanges()
    {
        ConfigureSlider(pressureSlider, 0.05f, 5.0f, 0.10f);
        ConfigureSlider(temperatureSlider, 150f, 2500f, 300f);
        ConfigureSlider(densitySlider, 0.02f, 15f, 1.225f);
        ConfigureSlider(velocitySlider, 0f, 2000f, 120f);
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

    private void AddListeners()
    {
        AddSliderListener(pressureSlider);
        AddSliderListener(temperatureSlider);
        AddSliderListener(densitySlider);
        AddSliderListener(velocitySlider);

        if (subsonicCardButton != null)
        {
            subsonicCardButton.onClick.AddListener(SelectSubsonic);
        }

        if (supersonicCardButton != null)
        {
            supersonicCardButton.onClick.AddListener(SelectSupersonic);
        }

        if (shockwaveCardButton != null)
        {
            shockwaveCardButton.onClick.AddListener(SelectShockwave);
        }

        if (startSimulationButton != null)
        {
            startSimulationButton.onClick.AddListener(StartSimulation);
        }

        if (closePopupButton != null)
        {
            closePopupButton.onClick.AddListener(ClosePopup);
        }
    }

    private void RemoveListeners()
    {
        RemoveSliderListener(pressureSlider);
        RemoveSliderListener(temperatureSlider);
        RemoveSliderListener(densitySlider);
        RemoveSliderListener(velocitySlider);

        if (subsonicCardButton != null)
        {
            subsonicCardButton.onClick.RemoveListener(SelectSubsonic);
        }

        if (supersonicCardButton != null)
        {
            supersonicCardButton.onClick.RemoveListener(SelectSupersonic);
        }

        if (shockwaveCardButton != null)
        {
            shockwaveCardButton.onClick.RemoveListener(SelectShockwave);
        }

        if (startSimulationButton != null)
        {
            startSimulationButton.onClick.RemoveListener(StartSimulation);
        }

        if (closePopupButton != null)
        {
            closePopupButton.onClick.RemoveListener(ClosePopup);
        }
    }

    private void AddSliderListener(Slider slider)
    {
        if (slider != null)
        {
            slider.onValueChanged.AddListener(OnSliderChanged);
        }
    }

    private void RemoveSliderListener(Slider slider)
    {
        if (slider != null)
        {
            slider.onValueChanged.RemoveListener(OnSliderChanged);
        }
    }

    private void OnSliderChanged(float value)
    {
        RefreshValues();
    }

    private void SelectRegime(FlowRegimeType regimeType)
    {
        selectedRegime = regimeType;
        RefreshValues();
        RefreshRegimeCards();
    }

    private void RefreshValues()
    {
        CurrentData = new FlowInitializationData
        {
            pressureMpa = GetSliderValue(pressureSlider),
            temperatureK = GetSliderValue(temperatureSlider),
            densityKgPerM3 = GetSliderValue(densitySlider),
            velocityMps = GetSliderValue(velocitySlider),
            regimeType = selectedRegime
        };

        SetText(pressureValueText, $"{CurrentData.pressureMpa:0.00} MPa");
        SetText(temperatureValueText, $"{CurrentData.temperatureK:0} K");
        SetText(densityValueText, $"{CurrentData.densityKgPerM3:0.000} kg/m³");
        SetText(velocityValueText, $"{CurrentData.velocityMps:0} m/s");
    }

    private float GetSliderValue(Slider slider)
    {
        return slider == null ? 0f : slider.value;
    }

    private void RefreshRegimeCards()
    {
        ApplyCardState(
            FlowRegimeType.Subsonic,
            subsonicCardBackground,
            subsonicCardTitle
        );

        ApplyCardState(
            FlowRegimeType.Supersonic,
            supersonicCardBackground,
            supersonicCardTitle
        );

        ApplyCardState(
            FlowRegimeType.Shockwave,
            shockwaveCardBackground,
            shockwaveCardTitle
        );
    }

    private void ApplyCardState(FlowRegimeType regimeType, Image background, TMP_Text title)
    {
        bool isActive = selectedRegime == regimeType;

        if (background != null)
        {
            background.color = isActive ? activeCardColor : inactiveCardColor;
        }

        if (title != null)
        {
            title.color = isActive ? activeTextColor : inactiveTextColor;
        }
    }

    private void SetText(TMP_Text label, string value)
    {
        if (label != null)
        {
            label.text = value;
        }
    }

    private void SetActive(GameObject target, bool isActive)
    {
        if (target != null)
        {
            target.SetActive(isActive);
        }
    }
}
