using System;

[Serializable]
public struct FlowInitializationData
{
    public float pressureMpa;
    public float temperatureK;
    public float densityKgPerM3;
    public float velocityMps;
    public FlowRegimeType regimeType;
}
