using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(MeshFilter))]
[RequireComponent(typeof(MeshRenderer))]
[RequireComponent(typeof(MeshCollider))]
public class ThreeDInternalFieldRenderer : MonoBehaviour
{
    private static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
    private static readonly int ClipEnabledId = Shader.PropertyToID("_ClipEnabled");
    private static readonly int ClipPlanePositionId = Shader.PropertyToID("_ClipPlanePosition");
    private static readonly int ClipPlaneNormalId = Shader.PropertyToID("_ClipPlaneNormal");
    private static readonly int ClipInvertId = Shader.PropertyToID("_ClipInvert");

    [SerializeField] private int maxAxialSamples = 112;
    [SerializeField] private int radialSamples = 18;
    [SerializeField] private int angularSegments = 64;
    [SerializeField, Range(0.05f, 0.65f)] private float opacity = 0.26f;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private Material material;
    private Mesh mesh;
    private ThreeDCFDSample[] vertexSamples;
    private int[] triangles;
    private bool initialized;
    private bool geometryBuilt;
    private bool visibilityLogged;
    private NozzleGeometryData lastGeometry;
    private float lastMinX;
    private float lastMaxX;

    public MeshCollider Collider => meshCollider;
    public MeshRenderer Renderer => meshRenderer;
    public bool IsVisible => gameObject.activeInHierarchy && meshRenderer != null && meshRenderer.enabled;

    public void Initialize(Material sourceMaterial)
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        meshCollider = GetComponent<MeshCollider>();

        if (material == null || material.shader == null || !material.shader.isSupported)
        {
            Shader shader = sourceMaterial == null ? null : sourceMaterial.shader;
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("NozzleViz/URPVertexColorLit");
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("NozzleViz/URPVertexColorUnlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            material = new Material(shader)
            {
                name = "ThreeDInternalFieldMaterial"
            };
        }

        ConfigureOpaqueMaterial();
        if (meshRenderer.sharedMaterial != material)
            meshRenderer.sharedMaterial = material;

        if (initialized)
            return;

        initialized = true;
        meshRenderer.enabled = false;
        meshCollider.enabled = false;
        gameObject.SetActive(false);
    }

    public bool Refresh(
        NozzleGeometryData geometry,
        ThreeDCFDSampler sampler,
        CFDScalarFieldRenderer.ScalarField scalar,
        Gradient colorMap,
        float scalarMin,
        float scalarMax,
        bool visible)
    {
        if (sampler == null || !sampler.HasData)
        {
            SetVisible(false);
            return false;
        }

        BuildMeshIfNeeded(geometry, sampler);
        if (!geometryBuilt || mesh == null)
        {
            SetVisible(false);
            return false;
        }

        ApplyScalar(sampler, scalar, colorMap, scalarMin, scalarMax);
        SetVisible(visible);

        if (visible && !visibilityLogged)
        {
            visibilityLogged = true;
            Debug.Log("[3D Internal Field] Visible=true | axial=" + GetAxialCount(sampler) +
                " | radial=" + Mathf.Max(2, radialSamples) +
                " | angular=" + Mathf.Max(12, angularSegments) +
                " | reconstruction=full-360");
        }

        return true;
    }

    public void ApplyClipping(ThreeDClippingController clippingController)
    {
        if (material == null)
            return;

        bool enabled = clippingController != null && clippingController.ClippingEnabled;
        material.SetFloat(ClipEnabledId, enabled ? 1f : 0f);
        if (!enabled || clippingController == null)
            return;

        material.SetVector(ClipPlanePositionId, clippingController.LastPlanePosition);
        material.SetVector(ClipPlaneNormalId, clippingController.LastPlaneNormal);
        material.SetFloat(ClipInvertId, clippingController.Invert ? 1f : 0f);
    }

    public bool TrySample(int triangleIndex, Vector3 barycentric, out ThreeDCFDSample sample)
    {
        sample = default;
        if (vertexSamples == null || triangles == null || triangleIndex < 0)
            return false;

        int offset = triangleIndex * 3;
        if (offset + 2 >= triangles.Length)
            return false;

        int a = triangles[offset];
        int b = triangles[offset + 1];
        int c = triangles[offset + 2];
        if (a < 0 || b < 0 || c < 0 ||
            a >= vertexSamples.Length ||
            b >= vertexSamples.Length ||
            c >= vertexSamples.Length)
        {
            return false;
        }

        sample = Lerp(vertexSamples[a], vertexSamples[b], vertexSamples[c], barycentric);
        return true;
    }

    public void SetVisible(bool visible)
    {
        gameObject.SetActive(visible);
        if (meshRenderer != null)
            meshRenderer.enabled = visible;
        if (meshCollider != null)
            meshCollider.enabled = false;
    }

    public void SetInteractionColliderEnabled(bool enabled)
    {
        if (meshCollider != null)
            meshCollider.enabled = enabled && IsVisible;
    }

    private void BuildMeshIfNeeded(NozzleGeometryData geometry, ThreeDCFDSampler sampler)
    {
        int axialCount = GetAxialCount(sampler);
        int radialCount = Mathf.Max(2, radialSamples);
        int sides = Mathf.Max(12, angularSegments);
        int verticesPerAxialStation = 1 + (radialCount - 1) * sides;
        int vertexCount = axialCount * verticesPerAxialStation;
        int triangleCount = Mathf.Max(1, axialCount - 1) * Mathf.Max(1, radialCount - 1) * sides * 6;

        bool geometryMatches =
            geometryBuilt &&
            Mathf.Approximately(lastGeometry.outletDiameter, geometry.outletDiameter) &&
            Mathf.Approximately(lastGeometry.diffuserLength, geometry.diffuserLength) &&
            lastGeometry.diffuserProfile == geometry.diffuserProfile &&
            Mathf.Approximately(lastMinX, sampler.MinX) &&
            Mathf.Approximately(lastMaxX, sampler.MaxX);

        if (geometryMatches &&
            mesh != null &&
            mesh.vertexCount == vertexCount &&
            triangles != null &&
            triangles.Length == triangleCount)
        {
            return;
        }

        if (mesh != null)
            Destroy(mesh);

        mesh = new Mesh
        {
            name = "ThreeDInternalFieldMesh",
            indexFormat = vertexCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };

        Vector3[] vertices = new Vector3[vertexCount];
        Vector3[] normals = new Vector3[vertexCount];
        Color[] colors = new Color[vertexCount];
        vertexSamples = new ThreeDCFDSample[vertexCount];
        triangles = new int[triangleCount];

        for (int axial = 0; axial < axialCount; axial++)
        {
            float xT = axialCount == 1 ? 0f : axial / (float)(axialCount - 1);
            float physicalX = Mathf.Lerp(sampler.MinX, sampler.MaxX, xT);
            float meshX = sampler.PhysicalToDisplayX(physicalX);
            float wallRadius;
            if (!sampler.TryGetRadiusAtX(physicalX, out wallRadius))
                wallRadius = 0f;

            int centerIndex = GetInternalVertexIndex(axial, 0, 0, radialCount, sides);
            vertices[centerIndex] = new Vector3(meshX, 0f, 0f);
            normals[centerIndex] = Vector3.right;
            colors[centerIndex] = Color.clear;

            for (int radial = 0; radial < radialCount; radial++)
            {
                if (radial == 0)
                    continue;

                float radiusT = radial / (float)(radialCount - 1);
                float radius = wallRadius * radiusT;
                for (int angular = 0; angular < sides; angular++)
                {
                    float theta = angular / (float)sides * Mathf.PI * 2f;
                    float y = radius * Mathf.Cos(theta);
                    float z = radius * Mathf.Sin(theta);
                    int index = GetInternalVertexIndex(axial, radial, angular, radialCount, sides);
                    vertices[index] = new Vector3(meshX, y, z);
                    normals[index] = new Vector3(0f, Mathf.Cos(theta), Mathf.Sin(theta));
                    colors[index] = Color.clear;
                }
            }
        }

        int t = 0;
        AddFullReconstructionTriangles(triangles, ref t, axialCount, radialCount, sides);

        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.colors = colors;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        meshFilter.sharedMesh = mesh;
        meshCollider.sharedMesh = null;
        meshCollider.sharedMesh = mesh;
        geometryBuilt = true;
        lastGeometry = geometry;
        lastMinX = sampler.MinX;
        lastMaxX = sampler.MaxX;
        Debug.Log("[3D Internal Field] Full 360 mesh built | vertices=" + vertexCount +
            " | triangles=" + (triangleCount / 3) +
            " | axial=" + axialCount +
            " | radial=" + radialCount +
            " | angular=" + sides +
            " | centerlineVertices=" + axialCount);
    }

    private void AddFullReconstructionTriangles(int[] targetTriangles, ref int t, int axialCount, int radialCount, int sides)
    {
        for (int axial = 0; axial < axialCount - 1; axial++)
        {
            for (int radial = 1; radial < radialCount; radial++)
            {
                for (int angular = 0; angular < sides; angular++)
                {
                    int nextAngular = (angular + 1) % sides;
                    int a = GetInternalVertexIndex(axial, radial, angular, radialCount, sides);
                    int b = GetInternalVertexIndex(axial, radial, nextAngular, radialCount, sides);
                    int c = GetInternalVertexIndex(axial + 1, radial, angular, radialCount, sides);
                    int d = GetInternalVertexIndex(axial + 1, radial, nextAngular, radialCount, sides);

                    targetTriangles[t++] = a;
                    targetTriangles[t++] = c;
                    targetTriangles[t++] = b;
                    targetTriangles[t++] = b;
                    targetTriangles[t++] = c;
                    targetTriangles[t++] = d;
                }
            }
        }
    }

    private static int GetInternalVertexIndex(int axial, int radial, int angular, int radialCount, int sides)
    {
        int verticesPerAxialStation = 1 + (radialCount - 1) * sides;
        if (radial <= 0)
            return axial * verticesPerAxialStation;

        return axial * verticesPerAxialStation + 1 + (radial - 1) * sides + angular;
    }

    private void ApplyScalar(
        ThreeDCFDSampler sampler,
        CFDScalarFieldRenderer.ScalarField scalar,
        Gradient colorMap,
        float scalarMin,
        float scalarMax)
    {
        Vector3[] vertices = mesh.vertices;
        Color[] colors = mesh.colors;
        if (colors == null || colors.Length != vertices.Length)
            colors = new Color[vertices.Length];
        Gradient gradient = colorMap ?? CFDColorMap.CreateDefault();
        float minMeshX = mesh.bounds.min.x;
        float maxMeshX = mesh.bounds.max.x;

        for (int i = 0; i < vertices.Length; i++)
        {
            float normalizedX = Mathf.InverseLerp(minMeshX, maxMeshX, vertices[i].x);
            float physicalX = Mathf.Lerp(sampler.MinX, sampler.MaxX, normalizedX);
            float radius = Mathf.Sqrt(vertices[i].y * vertices[i].y + vertices[i].z * vertices[i].z);
            ThreeDCFDSample sample;
            if (!sampler.TrySample(physicalX, radius, out sample))
            {
                colors[i] = Color.clear;
                continue;
            }

            vertexSamples[i] = sample;
            Color color = CFDColorMap.Evaluate(sample.GetScalar(scalar), scalarMin, scalarMax, gradient);
            color.a = opacity;
            colors[i] = color;
        }

        mesh.colors = colors;
    }

    private int GetAxialCount(ThreeDCFDSampler sampler)
    {
        return Mathf.Clamp(sampler == null ? 0 : sampler.AxialSampleCount, 2, Mathf.Max(2, maxAxialSamples));
    }

    private void ConfigureOpaqueMaterial()
    {
        if (material == null)
            return;

        if (material.HasProperty(OpacityId))
            material.SetFloat(OpacityId, opacity);
        if (material.HasProperty(SrcBlendId))
            material.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
        if (material.HasProperty(DstBlendId))
            material.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty(ZWriteId))
            material.SetFloat(ZWriteId, 0f);

        material.renderQueue = (int)RenderQueue.Transparent;
        material.SetOverrideTag("RenderType", "Transparent");
    }

    private ThreeDCFDSample Lerp(ThreeDCFDSample a, ThreeDCFDSample b, ThreeDCFDSample c, Vector3 barycentric)
    {
        return new ThreeDCFDSample
        {
            mach = a.mach * barycentric.x + b.mach * barycentric.y + c.mach * barycentric.z,
            pressure = a.pressure * barycentric.x + b.pressure * barycentric.y + c.pressure * barycentric.z,
            temperature = a.temperature * barycentric.x + b.temperature * barycentric.y + c.temperature * barycentric.z,
            density = a.density * barycentric.x + b.density * barycentric.y + c.density * barycentric.z,
            velocityX = a.velocityX * barycentric.x + b.velocityX * barycentric.y + c.velocityX * barycentric.z,
            velocityY = a.velocityY * barycentric.x + b.velocityY * barycentric.y + c.velocityY * barycentric.z,
            speed = a.speed * barycentric.x + b.speed * barycentric.y + c.speed * barycentric.z
        };
    }

    private void OnDestroy()
    {
        if (mesh != null)
        {
            Destroy(mesh);
            mesh = null;
        }

        if (material != null)
        {
            Destroy(material);
            material = null;
        }
    }
}
