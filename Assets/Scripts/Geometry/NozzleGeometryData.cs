using System;
using UnityEngine;

[Serializable]
public struct NozzleGeometryData
{
    public float outletDiameter;
    public float diffuserLength;
    public DiffuserProfileType diffuserProfile;

    public float inletDiameter;
    public float throatDiameter;
    public float convergingLength;
    public float divergingLength;
    public GeometryProfileType profileType;

    public float ThroatArea => Mathf.PI * throatDiameter * throatDiameter * 0.25f;
    public float ExitArea => Mathf.PI * outletDiameter * outletDiameter * 0.25f;
    public float AreaRatio => ThroatArea <= 0.000001f ? 0f : ExitArea / ThroatArea;
    public float TotalLength => convergingLength + divergingLength;
}
