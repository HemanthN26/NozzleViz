using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GeometryOnboardingController : MonoBehaviour
{
    [Header("Input Sliders")]
    [SerializeField] private Slider inletDiameterSlider;
    [SerializeField] private Slider throatDiameterSlider;
    [SerializeField] private Slider outletDiameterSlider;
    [SerializeField] private Slider convergingLengthSlider;
    [SerializeField] private Slider divergingLengthSlider;

    [Header("Live Value Labels")]
    [SerializeField] private TMP_Text inletDiameterValue;
    [SerializeField] private TMP_Text throatDiameterValue;
    [SerializeField] private TMP_Text outletDiameterValue;
    [SerializeField] private TMP_Text convergingLengthValue;
    [SerializeField] private TMP_Text divergingLengthValue;

    [Header("Profile")]
    [SerializeField] private TMP_Dropdown profileDropdown;

    [Header("Preview")]
    [SerializeField] private NozzleGeometryPreview geometryPreview;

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

    private void Awake()
    {
        ConfigureSliderRanges();
        ConfigureDropdown();
        CacheSliders();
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
        ConfigureSlider(inletDiameterSlider, 0.2f, 1.5f, 0.75f);
        ConfigureSlider(throatDiameterSlider, 0.08f, 0.8f, 0.25f);
        ConfigureSlider(outletDiameterSlider, 0.2f, 2.0f, 1.05f);
        ConfigureSlider(convergingLengthSlider, 0.2f, 2.0f, 0.65f);
        ConfigureSlider(divergingLengthSlider, 0.4f, 3.5f, 1.35f);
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
            "Super Elliptical",
            "Elliptical",
            "Inverse Sin",
            "Cubic Hermite"
        });
        profileDropdown.value = (int)GeometryProfileType.SuperElliptical;
        profileDropdown.RefreshShownValue();
    }

    private void CacheSliders()
    {
        sliders.Clear();
        sliders.Add(inletDiameterSlider);
        sliders.Add(throatDiameterSlider);
        sliders.Add(outletDiameterSlider);
        sliders.Add(convergingLengthSlider);
        sliders.Add(divergingLengthSlider);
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

        if (geometry.throatDiameter > geometry.inletDiameter * 0.95f)
        {
            geometry.throatDiameter = geometry.inletDiameter * 0.95f;
            if (throatDiameterSlider != null)
            {
                throatDiameterSlider.SetValueWithoutNotify(geometry.throatDiameter);
            }
        }

        if (geometry.throatDiameter > geometry.outletDiameter * 0.95f)
        {
            geometry.throatDiameter = geometry.outletDiameter * 0.95f;
            if (throatDiameterSlider != null)
            {
                throatDiameterSlider.SetValueWithoutNotify(geometry.throatDiameter);
            }
        }

        SetText(inletDiameterValue, FormatMeters(geometry.inletDiameter));
        SetText(throatDiameterValue, FormatMeters(geometry.throatDiameter));
        SetText(outletDiameterValue, FormatMeters(geometry.outletDiameter));
        SetText(convergingLengthValue, FormatMeters(geometry.convergingLength));
        SetText(divergingLengthValue, FormatMeters(geometry.divergingLength));

        if (geometryPreview != null)
        {
            geometryPreview.SetGeometry(geometry);
        }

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
        return new NozzleGeometryData
        {
            inletDiameter = GetSliderValue(inletDiameterSlider, 0.75f),
            throatDiameter = GetSliderValue(throatDiameterSlider, 0.25f),
            outletDiameter = GetSliderValue(outletDiameterSlider, 1.05f),
            convergingLength = GetSliderValue(convergingLengthSlider, 0.65f),
            divergingLength = GetSliderValue(divergingLengthSlider, 1.35f),
            profileType = profileDropdown == null ? GeometryProfileType.SuperElliptical : (GeometryProfileType)profileDropdown.value
        };
    }

    private float GetSliderValue(Slider slider, float fallback)
    {
        return slider == null ? fallback : slider.value;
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

    private void SetText(TMP_Text label, string value)
    {
        if (label != null)
        {
            label.text = value;
        }
    }
}
