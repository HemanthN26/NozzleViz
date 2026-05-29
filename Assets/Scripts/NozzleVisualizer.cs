using UnityEngine;
using UnityEngine.UI;

public class NozzleVisualizer : MonoBehaviour
{
    [Header("Nozzle Segments")]
    [SerializeField] private Image[] nozzleSegments;

    [Header("Nozzle Shape")]
    [SerializeField] private bool controlSegmentGeometry = true;
    [SerializeField, Range(0.05f, 0.8f)] private float throatPosition = 0.42f;
    [SerializeField, Range(0.1f, 1f)] private float inletHeight = 0.55f;
    [SerializeField, Range(0.05f, 0.6f)] private float throatHeight = 0.22f;
    [SerializeField, Range(0.1f, 1f)] private float exitHeight = 0.82f;

    [Header("Color Mapping")]
    [SerializeField] private Gradient flowGradient;
    [SerializeField] private bool useFixedRange;
    [SerializeField] private float fixedMin;
    [SerializeField] private float fixedMax = 1f;

    private void Awake()
    {
        EnsureDefaultGradient();
        PrepareSegments();
    }

    public void UpdateVisualization(float[] values)
    {
        if (values == null || values.Length == 0)
        {
            Debug.LogWarning("NozzleVisualizer: No values provided.");
            return;
        }

        if (nozzleSegments == null || nozzleSegments.Length == 0)
        {
            Debug.LogError("NozzleVisualizer: Assign nozzle segment Images in the Inspector.");
            return;
        }

        if (controlSegmentGeometry)
        {
            ApplyNozzleShape();
        }

        float min = useFixedRange ? fixedMin : GetMin(values);
        float max = useFixedRange ? fixedMax : GetMax(values);
        float range = Mathf.Max(max - min, 0.00001f);

        for (int i = 0; i < nozzleSegments.Length; i++)
        {
            float position = nozzleSegments.Length == 1 ? 0f : i / (float)(nozzleSegments.Length - 1);
            float value = Sample(values, position);
            float normalized = Mathf.Clamp01((value - min) / range);

            nozzleSegments[i].color = flowGradient.Evaluate(normalized);
        }
    }

    private void PrepareSegments()
    {
        if (nozzleSegments == null)
        {
            return;
        }

        HorizontalLayoutGroup horizontalLayout = GetComponent<HorizontalLayoutGroup>();
        if (horizontalLayout != null && controlSegmentGeometry)
        {
            horizontalLayout.enabled = false;
        }

        for (int i = 0; i < nozzleSegments.Length; i++)
        {
            if (nozzleSegments[i] != null)
            {
                nozzleSegments[i].raycastTarget = false;
            }
        }
    }

    private void ApplyNozzleShape()
    {
        RectTransform parentRect = transform as RectTransform;
        if (parentRect == null)
        {
            return;
        }

        float parentWidth = parentRect.rect.width;
        float parentHeight = parentRect.rect.height;
        float segmentWidth = parentWidth / nozzleSegments.Length;

        for (int i = 0; i < nozzleSegments.Length; i++)
        {
            Image segment = nozzleSegments[i];
            if (segment == null)
            {
                continue;
            }

            RectTransform segmentRect = segment.rectTransform;
            float position = nozzleSegments.Length == 1 ? 0f : i / (float)(nozzleSegments.Length - 1);
            float heightFactor = EvaluateNozzleHeight(position);
            float segmentHeight = parentHeight * heightFactor;

            segmentRect.anchorMin = new Vector2(0.5f, 0.5f);
            segmentRect.anchorMax = new Vector2(0.5f, 0.5f);
            segmentRect.pivot = new Vector2(0.5f, 0.5f);
            segmentRect.sizeDelta = new Vector2(segmentWidth + 1f, segmentHeight);
            segmentRect.anchoredPosition = new Vector2(
                -parentWidth * 0.5f + segmentWidth * (i + 0.5f),
                0f
            );
        }
    }

    private float EvaluateNozzleHeight(float position)
    {
        if (position <= throatPosition)
        {
            float t = Mathf.InverseLerp(0f, throatPosition, position);
            return Mathf.Lerp(inletHeight, throatHeight, Smooth(t));
        }

        float divergingT = Mathf.InverseLerp(throatPosition, 1f, position);
        return Mathf.Lerp(throatHeight, exitHeight, Smooth(divergingT));
    }

    private static float Smooth(float value)
    {
        return value * value * (3f - 2f * value);
    }

    private void EnsureDefaultGradient()
    {
        if (flowGradient != null && flowGradient.colorKeys.Length > 0)
        {
            return;
        }

        flowGradient = new Gradient();
        flowGradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.05f, 0.25f, 1f), 0f),
                new GradientColorKey(Color.green, 0.33f),
                new GradientColorKey(Color.yellow, 0.66f),
                new GradientColorKey(Color.red, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.9f, 0f),
                new GradientAlphaKey(0.9f, 1f)
            }
        );
    }

    private static float Sample(float[] values, float normalizedPosition)
    {
        float exactIndex = normalizedPosition * (values.Length - 1);
        int lowerIndex = Mathf.FloorToInt(exactIndex);
        int upperIndex = Mathf.CeilToInt(exactIndex);

        if (lowerIndex == upperIndex)
        {
            return values[lowerIndex];
        }

        float blend = exactIndex - lowerIndex;
        return Mathf.Lerp(values[lowerIndex], values[upperIndex], blend);
    }

    private static float GetMin(float[] values)
    {
        float min = values[0];

        for (int i = 1; i < values.Length; i++)
        {
            min = Mathf.Min(min, values[i]);
        }

        return min;
    }

    private static float GetMax(float[] values)
    {
        float max = values[0];

        for (int i = 1; i < values.Length; i++)
        {
            max = Mathf.Max(max, values[i]);
        }

        return max;
    }
}
