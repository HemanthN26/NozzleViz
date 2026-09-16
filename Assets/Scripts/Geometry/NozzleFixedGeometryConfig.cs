public static class NozzleFixedGeometryConfig
{
    // CEE V2 default geometry values not exposed as user controls.
    private const float DefaultInletDiameter = 2.4f;
    private const float DefaultThroatDiameter = 1.2f;
    private const float DefaultConvergingLength = 1.0f;

    public static float InletDiameter { get; private set; } = DefaultInletDiameter;
    public static float ThroatDiameter { get; private set; } = DefaultThroatDiameter;
    public static float ConvergingLength { get; private set; } = DefaultConvergingLength;

    public static void ApplySolverResponseFixedGeometry(SolverResponseFixed fixedGeometry)
    {
        if (fixedGeometry == null)
            return;

        if (fixedGeometry.inletDiameter > 0f)
            InletDiameter = fixedGeometry.inletDiameter;

        if (fixedGeometry.throatDiameter > 0f)
            ThroatDiameter = fixedGeometry.throatDiameter;

        if (fixedGeometry.convergingLength > 0f)
            ConvergingLength = fixedGeometry.convergingLength;
    }

    public static void ApplyToGeometry(ref NozzleGeometryData geometry)
    {
        geometry.inletDiameter = InletDiameter;
        geometry.throatDiameter = ThroatDiameter;
        geometry.convergingLength = ConvergingLength;
        geometry.divergingLength = geometry.diffuserLength;
    }
}
