using System;
using System.Collections.Generic;

[Serializable]
public class FlowDataset
{
    public readonly List<FlowSample> Samples = new List<FlowSample>();

    public int Count => Samples.Count;

    public bool HasData => Samples.Count > 0;

    public float[] GetValues(FlowVariable variable)
    {
        float[] values = new float[Samples.Count];

        for (int i = 0; i < Samples.Count; i++)
        {
            values[i] = Samples[i].GetValue(variable);
        }

        return values;
    }
}

[Serializable]
public struct FlowSample
{
    public float position;
    public float mach;
    public float pressure;
    public float temperature;
    public float velocity;
    public float density;

    public float GetValue(FlowVariable variable)
    {
        switch (variable)
        {
            case FlowVariable.Pressure:
                return pressure;
            case FlowVariable.Temperature:
                return temperature;
            case FlowVariable.Velocity:
                return velocity;
            case FlowVariable.Density:
                return density;
            case FlowVariable.Mach:
                return mach;
            default:
                return pressure;
        }
    }
}
