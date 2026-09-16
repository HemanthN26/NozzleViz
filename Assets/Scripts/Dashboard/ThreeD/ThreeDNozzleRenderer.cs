using UnityEngine;
using UnityEngine.Rendering;

public class ThreeDNozzleRenderer : MonoBehaviour
{
    [SerializeField] private int axialSegments = 128;
    [SerializeField] private int radialSegments = 48;
    [SerializeField] private Gradient colorMap = CFDColorMap.CreateDefault();

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private Material runtimeMaterial;
    private Mesh mesh;
    private int[] meshTriangles;
    private NozzleGeometryData lastGeometry;
    private bool hasGeometry;
    private bool meshTraceLogged;
    private float lastScalarMin;
    private float lastScalarMax = 1f;
    private int lastFiniteScalarCount;
    private int lastScalarPointCount;
    private float[] lastScalarValues;
    private int[] vertexCellIds;
    private bool usingCEEMeshSurface;
    private int lastCEENx = -1;
    private int lastCEENy = -1;
    private int lastCEENodeCount = -1;

    public Mesh SharedMesh => mesh;
    public Bounds MeshBounds => mesh == null ? new Bounds(Vector3.zero, Vector3.one) : mesh.bounds;
    public Bounds RendererBounds => TransformBounds(MeshBounds, transform.localToWorldMatrix);
    public float LastScalarMin => lastScalarMin;
    public float LastScalarMax => lastScalarMax;
    public Gradient ColorMap => colorMap ?? CFDColorMap.CreateDefault();
    public string MaterialName => meshRenderer == null || meshRenderer.sharedMaterial == null ? "null" : meshRenderer.sharedMaterial.name;
    public string ShaderName => meshRenderer == null || meshRenderer.sharedMaterial == null || meshRenderer.sharedMaterial.shader == null ? "null" : meshRenderer.sharedMaterial.shader.name;
    public bool ShaderSupported => meshRenderer != null &&
        meshRenderer.sharedMaterial != null &&
        meshRenderer.sharedMaterial.shader != null &&
        meshRenderer.sharedMaterial.shader.isSupported;
    public int VertexCount => mesh == null ? 0 : mesh.vertexCount;
    public int TriangleCount => mesh == null || mesh.triangles == null ? 0 : mesh.triangles.Length / 3;
    public bool HasVertexColors => mesh != null && mesh.colors != null && mesh.colors.Length == mesh.vertexCount;
    public int NormalCount => mesh == null || mesh.normals == null ? 0 : mesh.normals.Length;
    public bool HasValidNormals => mesh != null && mesh.normals != null && mesh.normals.Length == mesh.vertexCount;
    public bool HasRimGeometry => mesh != null && mesh.vertexCount > (Mathf.Max(2, axialSegments + 1) * Mathf.Max(8, radialSegments));
    public bool UsesLitShader => ShaderName.Contains("Lit");
    public int LastFiniteScalarCount => lastFiniteScalarCount;
    public int LastScalarPointCount => lastScalarPointCount;
    public Material RuntimeMaterial => runtimeMaterial;
    public MeshCollider Collider => meshCollider;
    public MeshRenderer Renderer => meshRenderer;
    public int RuntimeMaterialInstanceId => runtimeMaterial == null ? 0 : runtimeMaterial.GetInstanceID();
    public int SharedMaterialInstanceId => meshRenderer == null || meshRenderer.sharedMaterial == null ? 0 : meshRenderer.sharedMaterial.GetInstanceID();
    public int RendererMaterialInstanceId
    {
        get
        {
            SyncRendererMaterialInstance();
            return runtimeMaterial == null ? 0 : runtimeMaterial.GetInstanceID();
        }
    }

    public string GetMaterialDebugLabel()
    {
        SyncRendererMaterialInstance();
        return runtimeMaterial == null
            ? "null"
            : runtimeMaterial.name +
                " runtimeID=" + RuntimeMaterialInstanceId +
                " sharedID=" + SharedMaterialInstanceId +
                " rendererMaterialID=" + RendererMaterialInstanceId;
    }

    public void EnsureInitialized()
    {
        meshFilter = GetComponent<MeshFilter>();
        if (meshFilter == null)
            meshFilter = gameObject.AddComponent<MeshFilter>();

        meshRenderer = GetComponent<MeshRenderer>();
        if (meshRenderer == null)
            meshRenderer = gameObject.AddComponent<MeshRenderer>();

        meshCollider = GetComponent<MeshCollider>();
        if (meshCollider == null)
            meshCollider = gameObject.AddComponent<MeshCollider>();

        Shader shader = ResolveVertexColorShader();
        if (runtimeMaterial == null ||
            runtimeMaterial.shader == null ||
            !runtimeMaterial.shader.isSupported ||
            runtimeMaterial.shader != shader)
        {
            runtimeMaterial = new Material(shader)
            {
                name = "ThreeDNozzleVertexColorMaterial"
            };
        }

        if (meshRenderer.sharedMaterial != runtimeMaterial)
            meshRenderer.sharedMaterial = runtimeMaterial;
        if (meshRenderer.sharedMaterials == null ||
            meshRenderer.sharedMaterials.Length != 1 ||
            meshRenderer.sharedMaterials[0] != runtimeMaterial)
        {
            meshRenderer.sharedMaterials = new[] { runtimeMaterial };
        }

        runtimeMaterial.SetFloat("_AmbientStrength", 0.46f);
        runtimeMaterial.SetFloat("_DiffuseStrength", 0.5f);
        runtimeMaterial.SetFloat("_RimStrength", 0.14f);

        Debug.Log("[3D View] Material: " + MaterialName + " | Shader: " + ShaderName + " | Supported: " + ShaderSupported);
        Debug.Log("[3D View] Renderer path: " + GetHierarchyPath(transform) +
            " | pipeline=" + GetRenderPipelineName() +
            " | materialNull=" + (meshRenderer.sharedMaterial == null) +
            " | shaderNull=" + (meshRenderer.sharedMaterial == null || meshRenderer.sharedMaterial.shader == null) +
            " | scalarSource=mesh.vertexColors");
    }

    public bool RefreshGeometry(NozzleGeometryData geometry, SolverResponse response = null)
    {
        EnsureInitialized();
        CEEMeshBlock ceeMesh = GetValidCEEMesh(response);
        bool useCEEMesh = ceeMesh != null;
        if (hasGeometry &&
            Mathf.Approximately(lastGeometry.outletDiameter, geometry.outletDiameter) &&
            Mathf.Approximately(lastGeometry.diffuserLength, geometry.diffuserLength) &&
            lastGeometry.diffuserProfile == geometry.diffuserProfile &&
            usingCEEMeshSurface == useCEEMesh &&
            (!useCEEMesh ||
                (lastCEENx == ceeMesh.nx && lastCEENy == ceeMesh.ny && lastCEENodeCount == ceeMesh.nodeX.Length)))
        {
            return false;
        }

        if (mesh != null)
            Destroy(mesh);

        mesh = useCEEMesh
            ? CreateCEESurfaceMesh(ceeMesh)
            : NozzleMeshUtility.CreateNozzleMesh(geometry, axialSegments, radialSegments);
        meshTriangles = mesh.triangles;
        meshFilter.sharedMesh = mesh;
        meshCollider.sharedMesh = null;
        meshCollider.sharedMesh = mesh;
        meshCollider.enabled = false;
        lastGeometry = geometry;
        hasGeometry = true;
        usingCEEMeshSurface = useCEEMesh;
        lastCEENx = useCEEMesh ? ceeMesh.nx : -1;
        lastCEENy = useCEEMesh ? ceeMesh.ny : -1;
        lastCEENodeCount = useCEEMesh ? ceeMesh.nodeX.Length : -1;
        Debug.Log("[3D View] Mesh vertices=" + VertexCount +
            " | triangles=" + TriangleCount +
            " | vertexColors=" + HasVertexColors +
            " | normals=" + NormalCount +
            " | normalsMatchVertices=" + HasValidNormals +
            " | rims=" + HasRimGeometry +
            " | source=" + (usingCEEMeshSurface ? "ceeMesh-nozzle+plume" : "procedural-nozzle") +
            " | recalculateNormals=false");
        LogNozzleMeshTrace();
        return true;
    }

    public void SetInteractionColliderEnabled(bool enabled)
    {
        if (meshCollider != null)
            meshCollider.enabled = enabled;
    }

    public bool ApplyScalar(SolverResponse response, CFDScalarFieldRenderer.ScalarField scalar)
    {
        if (mesh == null || response == null)
            return false;

        float min;
        float max;
        if (!CFDColorMap.TryGetRange(response, scalar, out min, out max))
            return false;

        Vector3[] vertices = mesh.vertices;
        Color[] colors = new Color[vertices.Length];
        if (lastScalarValues == null || lastScalarValues.Length != vertices.Length)
            lastScalarValues = new float[vertices.Length];
        if (usingCEEMeshSurface && vertexCellIds != null && response.ceeMesh != null && response.ceeMesh.cells != null)
        {
            lastScalarPointCount = response.ceeMesh.cells.Length;
            lastFiniteScalarCount = 0;
            CEEMeshCell[] cells = response.ceeMesh.cells;
            for (int i = 0; i < vertices.Length; i++)
            {
                int cellId = vertexCellIds[i];
                float scalarValue = 0f;
                if (cellId >= 0 && cellId < cells.Length)
                    scalarValue = CFDColorMap.GetScalar(cells[cellId], scalar);

                if (IsFinite(scalarValue))
                    lastFiniteScalarCount++;
                lastScalarValues[i] = scalarValue;
                colors[i] = CFDColorMap.Evaluate(scalarValue, min, max, colorMap);
            }

            mesh.colors = colors;
            lastScalarMin = min;
            lastScalarMax = max;
            Debug.Log("[3D View] Scalar=" + scalar + " | min=" + min.ToString("0.###") +
                " | max=" + max.ToString("0.###") +
                " | finite=" + lastFiniteScalarCount + "/" + vertices.Length +
                " | source=ceeMesh surface cells");
            Debug.Log("[3D View] VertexColors=" + HasVertexColors + " | vertices=" + vertices.Length);
            return true;
        }

        if (response.points == null || response.points.Length == 0)
            return false;

        float meshMinX = mesh.bounds.min.x;
        float meshMaxX = mesh.bounds.max.x;
        AxialScalarSample[] samples = BuildAxialSurfaceSamples(response, scalar);
        if (samples.Length == 0)
            return false;

        for (int i = 0; i < vertices.Length; i++)
        {
            float normalizedX = Mathf.InverseLerp(meshMinX, meshMaxX, vertices[i].x);
            float scalarValue = SampleAxialScalar(samples, normalizedX);
            lastScalarValues[i] = scalarValue;
            colors[i] = CFDColorMap.Evaluate(scalarValue, min, max, colorMap);
        }

        mesh.colors = colors;
        lastScalarMin = min;
        lastScalarMax = max;
        Debug.Log("[3D View] Scalar=" + scalar + " | min=" + min.ToString("0.###") +
            " | max=" + max.ToString("0.###") +
            " | finite=" + lastFiniteScalarCount + "/" + lastScalarPointCount);
        Debug.Log("[3D View] VertexColors=" + HasVertexColors + " | vertices=" + vertices.Length);
        return true;
    }

    private Mesh CreateCEESurfaceMesh(CEEMeshBlock ceeMesh)
    {
        int sides = Mathf.Max(16, radialSegments);
        int quadCount = ceeMesh.nx * sides;
        int vertexCount = quadCount * 4;
        int triangleIndexCount = quadCount * 6;
        Vector3[] vertices = new Vector3[vertexCount];
        Vector3[] normals = new Vector3[vertexCount];
        Color[] colors = new Color[vertexCount];
        int[] triangles = new int[triangleIndexCount];
        vertexCellIds = new int[vertexCount];

        float xMin = float.PositiveInfinity;
        float xMax = float.NegativeInfinity;
        for (int i = 0; i < ceeMesh.nodeX.Length; i++)
        {
            xMin = Mathf.Min(xMin, ceeMesh.nodeX[i]);
            xMax = Mathf.Max(xMax, ceeMesh.nodeX[i]);
        }
        float centerX = 0.5f * (xMin + xMax);

        int v = 0;
        int t = 0;
        int outerRow = Mathf.Max(0, ceeMesh.ny - 1);
        for (int i = 0; i < ceeMesh.nx; i++)
        {
            int leftUpper = GetCEENodeIndex(ceeMesh, ceeMesh.ny, i);
            int rightUpper = GetCEENodeIndex(ceeMesh, ceeMesh.ny, i + 1);
            float x0 = ceeMesh.nodeX[leftUpper] - centerX;
            float x1 = ceeMesh.nodeX[rightUpper] - centerX;
            float r0 = Mathf.Abs(ceeMesh.nodeY[leftUpper]);
            float r1 = Mathf.Abs(ceeMesh.nodeY[rightUpper]);
            int cellId = outerRow * ceeMesh.nx + i;

            for (int angular = 0; angular < sides; angular++)
            {
                int nextAngular = (angular + 1) % sides;
                float theta0 = angular / (float)sides * Mathf.PI * 2f;
                float theta1 = nextAngular / (float)sides * Mathf.PI * 2f;
                Vector3 n0 = new Vector3(0f, Mathf.Cos(theta0), Mathf.Sin(theta0));
                Vector3 n1 = new Vector3(0f, Mathf.Cos(theta1), Mathf.Sin(theta1));
                int start = v;

                vertices[v] = new Vector3(x0, n0.y * r0, n0.z * r0);
                normals[v] = n0;
                colors[v] = Color.white;
                vertexCellIds[v++] = cellId;

                vertices[v] = new Vector3(x1, n0.y * r1, n0.z * r1);
                normals[v] = n0;
                colors[v] = Color.white;
                vertexCellIds[v++] = cellId;

                vertices[v] = new Vector3(x0, n1.y * r0, n1.z * r0);
                normals[v] = n1;
                colors[v] = Color.white;
                vertexCellIds[v++] = cellId;

                vertices[v] = new Vector3(x1, n1.y * r1, n1.z * r1);
                normals[v] = n1;
                colors[v] = Color.white;
                vertexCellIds[v++] = cellId;

                triangles[t++] = start;
                triangles[t++] = start + 1;
                triangles[t++] = start + 2;
                triangles[t++] = start + 2;
                triangles[t++] = start + 1;
                triangles[t++] = start + 3;
            }
        }

        Mesh ceeSurfaceMesh = new Mesh
        {
            name = "ThreeDCEENozzlePlumeSurface",
            indexFormat = vertexCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        ceeSurfaceMesh.vertices = vertices;
        ceeSurfaceMesh.normals = normals;
        ceeSurfaceMesh.colors = colors;
        ceeSurfaceMesh.triangles = triangles;
        ceeSurfaceMesh.RecalculateBounds();
        return ceeSurfaceMesh;
    }

    private static CEEMeshBlock GetValidCEEMesh(SolverResponse response)
    {
        CEEMeshBlock ceeMesh = response == null ? null : response.ceeMesh;
        if (ceeMesh == null ||
            ceeMesh.nx <= 0 ||
            ceeMesh.ny <= 0 ||
            ceeMesh.nodeX == null ||
            ceeMesh.nodeY == null ||
            ceeMesh.cells == null)
        {
            return null;
        }

        int expectedNodes = (ceeMesh.nx + 1) * (ceeMesh.ny + 1);
        int expectedCells = ceeMesh.nx * ceeMesh.ny;
        if (ceeMesh.nodeX.Length != expectedNodes ||
            ceeMesh.nodeY.Length != expectedNodes ||
            ceeMesh.cells.Length != expectedCells)
        {
            return null;
        }

        return ceeMesh;
    }

    private static int GetCEENodeIndex(CEEMeshBlock ceeMesh, int j, int i)
    {
        return j * (ceeMesh.nx + 1) + i;
    }

    public bool TrySampleScalar(int triangleIndex, Vector3 barycentricCoordinate, out float value)
    {
        value = 0f;
        if (mesh == null ||
            lastScalarValues == null ||
            triangleIndex < 0 ||
            meshTriangles == null)
        {
            return false;
        }

        int triangleOffset = triangleIndex * 3;
        int[] triangles = meshTriangles;
        if (triangleOffset + 2 >= triangles.Length)
            return false;

        int a = triangles[triangleOffset];
        int b = triangles[triangleOffset + 1];
        int c = triangles[triangleOffset + 2];
        if (a < 0 || b < 0 || c < 0 ||
            a >= lastScalarValues.Length ||
            b >= lastScalarValues.Length ||
            c >= lastScalarValues.Length)
        {
            return false;
        }

        value =
            lastScalarValues[a] * barycentricCoordinate.x +
            lastScalarValues[b] * barycentricCoordinate.y +
            lastScalarValues[c] * barycentricCoordinate.z;
        return true;
    }

    private AxialScalarSample[] BuildAxialSurfaceSamples(SolverResponse response, CFDScalarFieldRenderer.ScalarField scalar)
    {
        SolverPoint[] points = response.points;
        lastScalarPointCount = points.Length;
        lastFiniteScalarCount = 0;
        SolverPoint[] sorted = (SolverPoint[])points.Clone();
        System.Array.Sort(sorted, (a, b) => a.x.CompareTo(b.x));

        System.Collections.Generic.List<AxialScalarSample> samples = new System.Collections.Generic.List<AxialScalarSample>();
        int index = 0;
        while (index < sorted.Length)
        {
            float x = sorted[index].x;
            float bestAbsY = -1f;
            float value = CFDColorMap.GetScalar(sorted[index], scalar);
            while (index < sorted.Length && Mathf.Abs(sorted[index].x - x) < 0.0001f)
            {
                float scalarValue = CFDColorMap.GetScalar(sorted[index], scalar);
                if (IsFinite(scalarValue))
                    lastFiniteScalarCount++;

                float absY = Mathf.Abs(sorted[index].y);
                if (absY > bestAbsY && IsFinite(scalarValue))
                {
                    bestAbsY = absY;
                    value = scalarValue;
                }

                index++;
            }

            samples.Add(new AxialScalarSample { x = x, value = value });
        }

        return samples.ToArray();
    }

    private Shader ResolveVertexColorShader()
    {
        bool usingUrp = GraphicsSettings.currentRenderPipeline != null &&
            GraphicsSettings.currentRenderPipeline.GetType().FullName.Contains("Universal");

        string[] shaderNames = usingUrp
            ? new[]
            {
                "NozzleViz/URPVertexColorLit",
                "NozzleViz/URPVertexColorUnlit",
                "NozzleViz/VertexColorUnlit"
            }
            : new[]
            {
                "NozzleViz/VertexColorSoftLit",
                "NozzleViz/VertexColorUnlit"
            };

        for (int i = 0; i < shaderNames.Length; i++)
        {
            Shader shader = Shader.Find(shaderNames[i]);
            if (shader != null && shader.isSupported)
                return shader;
        }

        string[] fallbackNames = usingUrp
            ? new[] { "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Lit" }
            : new[] { "Unlit/Color", "Standard" };

        for (int i = 0; i < fallbackNames.Length; i++)
        {
            Shader shader = Shader.Find(fallbackNames[i]);
            if (shader != null && shader.isSupported)
                return shader;
        }

        throw new System.InvalidOperationException("No supported 3D nozzle shader found.");
    }

    private void SyncRendererMaterialInstance()
    {
        if (meshRenderer == null)
            return;

        Material rendererMaterial = meshRenderer.material;
        if (rendererMaterial != null && runtimeMaterial != rendererMaterial)
            runtimeMaterial = rendererMaterial;

        if (runtimeMaterial != null && meshRenderer.sharedMaterial != runtimeMaterial)
            meshRenderer.sharedMaterial = runtimeMaterial;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static string GetRenderPipelineName()
    {
        return GraphicsSettings.currentRenderPipeline == null
            ? "Built-in"
            : GraphicsSettings.currentRenderPipeline.GetType().FullName;
    }

    private static string GetHierarchyPath(Transform target)
    {
        if (target == null)
            return string.Empty;

        string path = target.name;
        Transform current = target.parent;
        while (current != null)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }

    private static Bounds TransformBounds(Bounds bounds, Matrix4x4 matrix)
    {
        Vector3 center = matrix.MultiplyPoint3x4(bounds.center);
        Vector3 extents = bounds.extents;

        Vector3 axisX = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        Vector3 axisY = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        Vector3 axisZ = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));

        extents.x = Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x);
        extents.y = Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y);
        extents.z = Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z);

        return new Bounds(center, extents * 2f);
    }

    private void LogNozzleMeshTrace()
    {
        if (meshTraceLogged || mesh == null || meshRenderer == null)
            return;

        meshTraceLogged = true;
        Material[] materials = meshRenderer.sharedMaterials;
        Debug.Log("[NOZZLE MESH TRACE]\n" +
            "meshName=" + mesh.name + "\n" +
            "vertexCount=" + mesh.vertexCount + "\n" +
            "triangleCount=" + (mesh.triangles == null ? 0 : mesh.triangles.Length / 3) + "\n" +
            "subMeshCount=" + mesh.subMeshCount + "\n" +
            "rendererMaterialCount=" + (materials == null ? 0 : materials.Length));

        for (int i = 0; i < mesh.subMeshCount; i++)
        {
            SubMeshDescriptor descriptor = mesh.GetSubMesh(i);
            Material material = materials != null && i < materials.Length ? materials[i] : null;
            Shader shader = material == null ? null : material.shader;
            Debug.Log("[NOZZLE MESH TRACE] submeshIndex=" + i +
                " | topology=" + descriptor.topology +
                " | indexCount=" + descriptor.indexCount +
                " | baseVertex=" + descriptor.baseVertex +
                " | materialIndex=" + i +
                " | materialName=" + (material == null ? "null" : material.name) +
                " | shaderName=" + (shader == null ? "null" : shader.name) +
                " | shaderSupported=" + (shader != null && shader.isSupported));
        }

        if (materials == null)
            return;

        for (int i = 0; i < materials.Length; i++)
        {
            Material material = materials[i];
            Shader shader = material == null ? null : material.shader;
            Debug.Log("[NOZZLE MESH TRACE] materialSlot=" + i +
                " | materialName=" + (material == null ? "null" : material.name) +
                " | shaderName=" + (shader == null ? "null" : shader.name) +
                " | shaderSupported=" + (shader != null && shader.isSupported));
        }
    }

    private float SampleAxialScalar(AxialScalarSample[] samples, float normalizedX)
    {
        if (samples.Length == 1)
            return samples[0].value;

        float targetX = Mathf.Lerp(samples[0].x, samples[samples.Length - 1].x, normalizedX);
        int upper = 1;
        while (upper < samples.Length && samples[upper].x < targetX)
            upper++;

        if (upper >= samples.Length)
            return samples[samples.Length - 1].value;

        AxialScalarSample a = samples[upper - 1];
        AxialScalarSample b = samples[upper];
        float t = Mathf.InverseLerp(a.x, b.x, targetX);
        return Mathf.Lerp(a.value, b.value, t);
    }

    private struct AxialScalarSample
    {
        public float x;
        public float value;
    }

    private void OnDestroy()
    {
        if (mesh != null)
        {
            Destroy(mesh);
            mesh = null;
        }

        if (runtimeMaterial != null)
        {
            Destroy(runtimeMaterial);
            runtimeMaterial = null;
        }
    }
}
