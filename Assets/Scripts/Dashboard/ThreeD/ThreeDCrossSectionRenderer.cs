using UnityEngine;

[RequireComponent(typeof(MeshFilter))]
[RequireComponent(typeof(MeshRenderer))]
[RequireComponent(typeof(MeshCollider))]
public class ThreeDCrossSectionRenderer : MonoBehaviour
{
    [SerializeField] private int radialSegments = 18;
    [SerializeField] private int angularSegments = 64;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private Material material;
    private Mesh mesh;
    private ThreeDCFDSample[] vertexSamples;
    private float[] vertexRadii;
    private int[] triangles;
    private bool visibleLogged;
    private bool initialized;

    public MeshCollider Collider => meshCollider;
    public MeshRenderer Renderer => meshRenderer;
    public bool IsVisible => gameObject.activeInHierarchy && meshRenderer != null && meshRenderer.enabled;
    public float CurrentPhysicalX { get; private set; }
    public float CurrentMeshX { get; private set; }
    public float CurrentRadius { get; private set; }

    public void Initialize(Material sharedMaterial)
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        meshCollider = GetComponent<MeshCollider>();

        material = sharedMaterial;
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
        float normalizedX,
        bool visible)
    {
        if (sampler == null || !sampler.HasData)
        {
            SetVisible(false);
            return false;
        }

        float physicalX = Mathf.Lerp(sampler.MinX, sampler.MaxX, Mathf.Clamp01(normalizedX));
        float radius;
        if (!sampler.TryGetRadiusAtX(physicalX, out radius) || radius <= 0f)
        {
            Debug.LogWarning("[3D Section] CFD sample unavailable at x=" + physicalX.ToString("0.###") + ", r=0");
            SetVisible(false);
            return false;
        }

        CurrentPhysicalX = physicalX;
        CurrentMeshX = sampler.PhysicalToDisplayX(physicalX);
        CurrentRadius = radius;

        BuildMeshIfNeeded();
        Vector3[] vertices = mesh.vertices;
        Color[] colors = new Color[vertices.Length];
        Gradient gradient = colorMap ?? CFDColorMap.CreateDefault();

        for (int i = 0; i < vertices.Length; i++)
        {
            float vertexRadius = vertexRadii[i] * radius;
            vertices[i] = new Vector3(CurrentMeshX, vertexSamples == null ? vertices[i].y : vertices[i].y, vertices[i].z);

            ThreeDCFDSample sample;
            if (!sampler.TrySample(physicalX, vertexRadius, out sample))
            {
                colors[i] = Color.clear;
                continue;
            }

            vertexSamples[i] = sample;
            colors[i] = CFDColorMap.Evaluate(sample.GetScalar(scalar), scalarMin, scalarMax, gradient);
        }

        int rings = Mathf.Max(2, radialSegments + 1);
        int sides = Mathf.Max(12, angularSegments);
        for (int radial = 0; radial < rings; radial++)
        {
            float radiusT = radial / (float)Mathf.Max(1, radialSegments);
            float sectionRadius = radius * radiusT;
            for (int angular = 0; angular < sides; angular++)
            {
                int index = radial * sides + angular;
                float angle = angular / (float)sides * Mathf.PI * 2f;
                vertices[index] = new Vector3(CurrentMeshX, Mathf.Cos(angle) * sectionRadius, Mathf.Sin(angle) * sectionRadius);
            }
        }

        mesh.vertices = vertices;
        mesh.colors = colors;
        mesh.RecalculateBounds();
        meshCollider.sharedMesh = null;
        meshCollider.sharedMesh = mesh;
        SetVisible(visible);

        if (visible && !visibleLogged)
        {
            visibleLogged = true;
            Debug.Log("[3D Section] Visible=true | X=" + physicalX.ToString("0.###") +
                " | Radius=" + radius.ToString("0.###") +
                " | Scalar=" + scalar);
        }

        return true;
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

    public float GetRadiusAtLocalPoint(Vector3 localPoint)
    {
        return Mathf.Sqrt(localPoint.y * localPoint.y + localPoint.z * localPoint.z);
    }

    public void SetVisible(bool visible)
    {
        gameObject.SetActive(visible);
        if (meshRenderer != null)
            meshRenderer.enabled = visible;
        if (meshCollider != null)
            meshCollider.enabled = visible;
    }

    private void BuildMeshIfNeeded()
    {
        int rings = Mathf.Max(2, radialSegments + 1);
        int sides = Mathf.Max(12, angularSegments);
        int vertexCount = rings * sides;
        int triangleCount = Mathf.Max(1, radialSegments) * sides * 12;

        if (mesh != null && mesh.vertexCount == vertexCount && triangles != null && triangles.Length == triangleCount)
            return;

        if (mesh != null)
            Destroy(mesh);

        mesh = new Mesh { name = "ThreeDInternalCrossSectionMesh" };
        Vector3[] vertices = new Vector3[vertexCount];
        Vector3[] normals = new Vector3[vertexCount];
        Color[] colors = new Color[vertexCount];
        vertexSamples = new ThreeDCFDSample[vertexCount];
        vertexRadii = new float[vertexCount];
        triangles = new int[triangleCount];

        for (int radial = 0; radial < rings; radial++)
        {
            float radiusT = radial / (float)Mathf.Max(1, radialSegments);
            for (int angular = 0; angular < sides; angular++)
            {
                int index = radial * sides + angular;
                vertices[index] = Vector3.zero;
                normals[index] = Vector3.right;
                colors[index] = Color.white;
                vertexRadii[index] = radiusT;
            }
        }

        int t = 0;
        for (int radial = 0; radial < radialSegments; radial++)
        {
            for (int angular = 0; angular < sides; angular++)
            {
                int next = (angular + 1) % sides;
                int a = radial * sides + angular;
                int b = radial * sides + next;
                int c = (radial + 1) * sides + angular;
                int d = (radial + 1) * sides + next;

                triangles[t++] = a;
                triangles[t++] = c;
                triangles[t++] = b;
                triangles[t++] = b;
                triangles[t++] = c;
                triangles[t++] = d;
                triangles[t++] = a;
                triangles[t++] = b;
                triangles[t++] = c;
                triangles[t++] = b;
                triangles[t++] = d;
                triangles[t++] = c;
            }
        }

        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.colors = colors;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        meshFilter.sharedMesh = mesh;
        meshCollider.sharedMesh = mesh;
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
    }
}
