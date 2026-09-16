using UnityEngine;

public static class NozzleMeshUtility
{
    public static float InletDiameter => NozzleFixedGeometryConfig.InletDiameter;
    public static float ThroatDiameter => NozzleFixedGeometryConfig.ThroatDiameter;
    public static float ConvergingLength => NozzleFixedGeometryConfig.ConvergingLength;

    public static float GetPhysicalRadius(float x, NozzleGeometryData geometry)
    {
        return GetRadius(x, geometry);
    }

    public static float PhysicalToMeshX(float physicalX, NozzleGeometryData geometry)
    {
        float convergingLength = GetConvergingLength(geometry);
        float totalLength = convergingLength + Mathf.Max(0.0001f, geometry.diffuserLength);
        float xOffset = totalLength * 0.5f - convergingLength;
        return physicalX - xOffset;
    }

    public static Mesh CreateNozzleMesh(NozzleGeometryData geometry, int axialSegments, int radialSegments)
    {
        int rings = Mathf.Max(2, axialSegments + 1);
        int sides = Mathf.Max(8, radialSegments);
        int bodyVertexCount = rings * sides;
        int rimVertexCount = sides * 4;
        Vector3[] vertices = new Vector3[bodyVertexCount + rimVertexCount];
        Vector3[] normals = new Vector3[vertices.Length];
        Color[] colors = new Color[vertices.Length];
        int bodyTriangleIndexCount = (rings - 1) * sides * 6;
        int rimTriangleIndexCount = sides * 12;
        int[] triangles = new int[bodyTriangleIndexCount + rimTriangleIndexCount];

        float convergingLength = GetConvergingLength(geometry);
        float totalLength = convergingLength + Mathf.Max(0.0001f, geometry.diffuserLength);
        float xOffset = totalLength * 0.5f - convergingLength;
        float inletMeshX = -convergingLength - xOffset;
        float outletMeshX = geometry.diffuserLength - xOffset;

        for (int ring = 0; ring < rings; ring++)
        {
            float t = ring / (float)(rings - 1);
            float physicalX = Mathf.Lerp(-convergingLength, geometry.diffuserLength, t);
            float radius = GetRadius(physicalX, geometry);
            float meshX = physicalX - xOffset;
            float previousX = Mathf.Lerp(-convergingLength, geometry.diffuserLength, Mathf.Clamp01(t - 1f / Mathf.Max(1, rings - 1)));
            float nextX = Mathf.Lerp(-convergingLength, geometry.diffuserLength, Mathf.Clamp01(t + 1f / Mathf.Max(1, rings - 1)));
            float radiusSlope = (GetRadius(nextX, geometry) - GetRadius(previousX, geometry)) / Mathf.Max(0.0001f, nextX - previousX);

            for (int side = 0; side < sides; side++)
            {
                float angle = side / (float)sides * Mathf.PI * 2f;
                int index = ring * sides + side;
                float y = Mathf.Cos(angle) * radius;
                float z = Mathf.Sin(angle) * radius;

                vertices[index] = new Vector3(meshX, y, z);
                normals[index] = new Vector3(-radiusSlope, Mathf.Cos(angle), Mathf.Sin(angle)).normalized;
                colors[index] = Color.white;
            }
        }

        int triangleIndex = 0;
        for (int ring = 0; ring < rings - 1; ring++)
        {
            for (int side = 0; side < sides; side++)
            {
                int nextSide = (side + 1) % sides;
                int a = ring * sides + side;
                int b = ring * sides + nextSide;
                int c = (ring + 1) * sides + side;
                int d = (ring + 1) * sides + nextSide;

                triangles[triangleIndex++] = a;
                triangles[triangleIndex++] = c;
                triangles[triangleIndex++] = b;
                triangles[triangleIndex++] = b;
                triangles[triangleIndex++] = c;
                triangles[triangleIndex++] = d;
            }
        }

        AddRim(vertices, normals, colors, triangles, bodyVertexCount, ref triangleIndex, inletMeshX, GetRadius(-convergingLength, geometry), -Vector3.right, sides);
        AddRim(vertices, normals, colors, triangles, bodyVertexCount + sides * 2, ref triangleIndex, outletMeshX, GetRadius(geometry.diffuserLength, geometry), Vector3.right, sides);

        Mesh mesh = new Mesh
        {
            name = "ProceduralNozzleMesh"
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.colors = colors;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddRim(
        Vector3[] vertices,
        Vector3[] normals,
        Color[] colors,
        int[] triangles,
        int startIndex,
        ref int triangleIndex,
        float meshX,
        float radius,
        Vector3 normal,
        int sides)
    {
        float innerRadius = Mathf.Max(radius * 0.86f, radius - 0.16f);
        for (int side = 0; side < sides; side++)
        {
            float angle = side / (float)sides * Mathf.PI * 2f;
            float y = Mathf.Cos(angle);
            float z = Mathf.Sin(angle);
            int outer = startIndex + side;
            int inner = startIndex + sides + side;

            vertices[outer] = new Vector3(meshX, y * radius, z * radius);
            vertices[inner] = new Vector3(meshX, y * innerRadius, z * innerRadius);
            normals[outer] = normal;
            normals[inner] = normal;
            colors[outer] = Color.white;
            colors[inner] = Color.white;
        }

        for (int side = 0; side < sides; side++)
        {
            int nextSide = (side + 1) % sides;
            int outer = startIndex + side;
            int outerNext = startIndex + nextSide;
            int inner = startIndex + sides + side;
            int innerNext = startIndex + sides + nextSide;

            if (normal.x < 0f)
            {
                triangles[triangleIndex++] = outer;
                triangles[triangleIndex++] = outerNext;
                triangles[triangleIndex++] = inner;
                triangles[triangleIndex++] = inner;
                triangles[triangleIndex++] = outerNext;
                triangles[triangleIndex++] = innerNext;
            }
            else
            {
                triangles[triangleIndex++] = outer;
                triangles[triangleIndex++] = inner;
                triangles[triangleIndex++] = outerNext;
                triangles[triangleIndex++] = outerNext;
                triangles[triangleIndex++] = inner;
                triangles[triangleIndex++] = innerNext;
            }
        }
    }

    public static void ApplyMachColors(Mesh mesh, SolverResponse response, Gradient gradient)
    {
        if (mesh == null || response == null || response.points == null || response.points.Length == 0)
            return;

        Color[] colors = new Color[mesh.vertexCount];
        Vector3[] vertices = mesh.vertices;
        float minMeshX = mesh.bounds.min.x;
        float maxMeshX = mesh.bounds.max.x;
        float minMach = response.summary != null ? response.summary.minMach : response.points[0].mach;
        float maxMach = response.summary != null ? response.summary.maxMach : response.points[0].mach;

        if (response.summary == null)
        {
            for (int i = 1; i < response.points.Length; i++)
            {
                minMach = Mathf.Min(minMach, response.points[i].mach);
                maxMach = Mathf.Max(maxMach, response.points[i].mach);
            }
        }

        if (Mathf.Approximately(minMach, maxMach))
            maxMach = minMach + 0.0001f;

        Gradient machGradient = gradient ?? CreateDefaultMachGradient();
        for (int i = 0; i < vertices.Length; i++)
        {
            float normalizedX = Mathf.InverseLerp(minMeshX, maxMeshX, vertices[i].x);
            float mach = SampleNearestMach(response.points, normalizedX);
            colors[i] = machGradient.Evaluate(Mathf.InverseLerp(minMach, maxMach, mach));
        }

        mesh.colors = colors;
    }

    public static Gradient CreateDefaultMachGradient()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.blue, 0f),
                new GradientColorKey(Color.cyan, 0.25f),
                new GradientColorKey(Color.green, 0.5f),
                new GradientColorKey(new Color(1f, 0.72f, 0f), 0.75f),
                new GradientColorKey(Color.red, 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }

    private static float GetRadius(float x, NozzleGeometryData geometry)
    {
        float convergingLength = GetConvergingLength(geometry);
        float inletRadius = GetInletDiameter(geometry) * 0.5f;
        float throatRadius = GetThroatDiameter(geometry) * 0.5f;
        float outletRadius = geometry.outletDiameter * 0.5f;

        if (x <= 0f)
        {
            float t = Mathf.InverseLerp(-convergingLength, 0f, x);
            return Mathf.Lerp(inletRadius, throatRadius, SmoothStep(t));
        }

        float diffuserT = Mathf.InverseLerp(0f, Mathf.Max(0.0001f, geometry.diffuserLength), x);
        float profileT = ApplyDiffuserProfile(diffuserT, geometry.diffuserProfile);
        return Mathf.Lerp(throatRadius, outletRadius, profileT);
    }

    private static float ApplyDiffuserProfile(float t, DiffuserProfileType profile)
    {
        t = Mathf.Clamp01(t);

        switch (profile)
        {
            case DiffuserProfileType.Cosine:
                return 0.5f * (1f - Mathf.Cos(Mathf.PI * t));
            case DiffuserProfileType.Conical:
                return t;
            case DiffuserProfileType.Superelliptical:
            default:
                const float n = 2.4f;
                return 1f - Mathf.Pow(Mathf.Clamp01(1f - Mathf.Pow(t, n)), 1f / n);
        }
    }

    private static float SmoothStep(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    private static float GetInletDiameter(NozzleGeometryData geometry)
    {
        return geometry.inletDiameter > 0f ? geometry.inletDiameter : NozzleFixedGeometryConfig.InletDiameter;
    }

    private static float GetThroatDiameter(NozzleGeometryData geometry)
    {
        return geometry.throatDiameter > 0f ? geometry.throatDiameter : NozzleFixedGeometryConfig.ThroatDiameter;
    }

    private static float GetConvergingLength(NozzleGeometryData geometry)
    {
        return geometry.convergingLength > 0f ? geometry.convergingLength : NozzleFixedGeometryConfig.ConvergingLength;
    }

    private static float SampleNearestMach(SolverPoint[] points, float normalizedX)
    {
        float minX = points[0].x;
        float maxX = points[0].x;

        for (int i = 1; i < points.Length; i++)
        {
            minX = Mathf.Min(minX, points[i].x);
            maxX = Mathf.Max(maxX, points[i].x);
        }

        float targetX = Mathf.Lerp(minX, maxX, normalizedX);
        float bestDistance = Mathf.Abs(points[0].x - targetX);
        float mach = points[0].mach;

        for (int i = 1; i < points.Length; i++)
        {
            float distance = Mathf.Abs(points[i].x - targetX);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                mach = points[i].mach;
            }
        }

        return mach;
    }
}
