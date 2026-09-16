import math
import os

import bpy
from mathutils import Vector


"""
Create a Unity-ready CEE rocket/nozzle model for the NozzleViz Flow View.

Usage in Blender:
    blender --background --python create_cee_flow_rocket.py

The generated hierarchy is intentionally simple and interaction-ready:
    RocketRoot
        RocketBody
        NoseCone
        EngineSection
        Nozzle
        Fin_01
        Fin_02
        Fin_03
        Fin_04
        ExhaustPlume

Coordinate convention:
    +Z = nose/forward
    -Z = aft/exhaust direction
"""


SEGMENTS = 96
NOZZLE_AXIAL_SEGMENTS = 36
PROJECT_ROOT = r"C:\Users\Admin\NozzleViz"
BLENDER_DIR = os.path.join(PROJECT_ROOT, "Tools", "Blender")
FBX_DIR = os.path.join(PROJECT_ROOT, "Assets", "Models", "Rocket")
BLEND_PATH = os.path.join(BLENDER_DIR, "cee_flow_rocket.blend")
FBX_PATH = os.path.join(FBX_DIR, "CEEFlowRocket.fbx")


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()


def make_material(name, color, metallic=0.0, roughness=0.55):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    bsdf = material.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = color
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        bsdf.inputs["Alpha"].default_value = color[3]
    material.diffuse_color = color
    return material


def create_cylinder(name, radius, depth, location, material, vertices=SEGMENTS):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices,
        radius=radius,
        depth=depth,
        end_fill_type="NGON",
        location=location,
    )
    obj = bpy.context.object
    obj.name = name
    obj.data.name = name + "Mesh"
    obj.data.materials.append(material)
    return obj


def create_cone(name, radius1, radius2, depth, location, material, vertices=SEGMENTS):
    bpy.ops.mesh.primitive_cone_add(
        vertices=vertices,
        radius1=radius1,
        radius2=radius2,
        depth=depth,
        end_fill_type="NGON",
        location=location,
    )
    obj = bpy.context.object
    obj.name = name
    obj.data.name = name + "Mesh"
    obj.data.materials.append(material)
    return obj


def nozzle_outer_radius(t):
    # t=0 at engine attachment, t=1 at exit. This creates a visible C-D nozzle:
    # small inlet lip, narrow throat, larger bell exit.
    throat_t = 0.32
    inlet_radius = 0.58
    throat_radius = 0.34
    exit_radius = 0.92
    if t <= throat_t:
        u = t / throat_t
        smooth = u * u * (3.0 - 2.0 * u)
        return inlet_radius + (throat_radius - inlet_radius) * smooth

    u = (t - throat_t) / (1.0 - throat_t)
    # Bell-like expansion, less plain than a cone but still collider-friendly.
    smooth = 1.0 - math.cos(u * math.pi * 0.5)
    return throat_radius + (exit_radius - throat_radius) * smooth


def nozzle_inner_radius(t):
    wall = 0.075
    return max(0.16, nozzle_outer_radius(t) - wall)


def create_nozzle(material):
    length = 1.85
    z_start = -2.85
    vertices = []
    faces = []

    # Rings are stored as outer then inner for every axial station.
    for i in range(NOZZLE_AXIAL_SEGMENTS + 1):
        t = i / NOZZLE_AXIAL_SEGMENTS
        z = z_start - t * length
        outer = nozzle_outer_radius(t)
        inner = nozzle_inner_radius(t)

        for radius in (outer, inner):
            for j in range(SEGMENTS):
                angle = 2.0 * math.pi * j / SEGMENTS
                vertices.append((math.cos(angle) * radius, math.sin(angle) * radius, z))

    ring_stride = SEGMENTS * 2
    for i in range(NOZZLE_AXIAL_SEGMENTS):
        outer_a = i * ring_stride
        inner_a = outer_a + SEGMENTS
        outer_b = (i + 1) * ring_stride
        inner_b = outer_b + SEGMENTS

        for j in range(SEGMENTS):
            n = (j + 1) % SEGMENTS
            faces.append((outer_a + j, outer_a + n, outer_b + n, outer_b + j))
            # Reverse winding for the inner wall so normals face the cavity.
            faces.append((inner_a + n, inner_a + j, inner_b + j, inner_b + n))

    # Attachment lip and exit rim connect outer and inner shells without closing openings.
    first_outer = 0
    first_inner = SEGMENTS
    last_outer = NOZZLE_AXIAL_SEGMENTS * ring_stride
    last_inner = last_outer + SEGMENTS
    for j in range(SEGMENTS):
        n = (j + 1) % SEGMENTS
        faces.append((first_outer + n, first_outer + j, first_inner + j, first_inner + n))
        faces.append((last_outer + j, last_outer + n, last_inner + n, last_inner + j))

    mesh = bpy.data.meshes.new("NozzleMesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()

    obj = bpy.data.objects.new("Nozzle", mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(material)

    # Origin near attachment/center area for sensible Unity focus/orbit behavior.
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.origin_set(type="ORIGIN_CURSOR", center="MEDIAN")
    obj.location = (0.0, 0.0, 0.0)
    obj["UnityClickable"] = True
    obj["RuntimeOpacityControlled"] = True
    return obj


def create_fin(name, angle, material):
    z_front = -1.25
    z_back = -2.55
    root_radius = 0.82
    tip_radius = 1.42
    thickness = 0.055

    radial = Vector((math.cos(angle), math.sin(angle), 0.0))
    tangent = Vector((-math.sin(angle), math.cos(angle), 0.0))

    points = [
        radial * root_radius + Vector((0.0, 0.0, z_front)),
        radial * root_radius + Vector((0.0, 0.0, z_back)),
        radial * tip_radius + Vector((0.0, 0.0, z_back + 0.22)),
    ]

    vertices = []
    for side in (-1.0, 1.0):
        offset = tangent * thickness * side
        for point in points:
            vertices.append(tuple(point + offset))

    faces = [
        (0, 1, 2),
        (5, 4, 3),
        (0, 3, 4, 1),
        (1, 4, 5, 2),
        (2, 5, 3, 0),
    ]

    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(material)
    return obj


def create_exhaust_placeholder(material):
    length = 2.45
    z_start = -4.72
    z_end = z_start - length
    vertices = []
    faces = []

    for i, radius in enumerate((0.58, 1.38)):
        z = z_start if i == 0 else z_end
        for j in range(SEGMENTS):
            angle = 2.0 * math.pi * j / SEGMENTS
            vertices.append((math.cos(angle) * radius, math.sin(angle) * radius, z))

    for j in range(SEGMENTS):
        n = (j + 1) % SEGMENTS
        faces.append((j, n, SEGMENTS + n, SEGMENTS + j))

    mesh = bpy.data.meshes.new("ExhaustPlumeMesh")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("ExhaustPlume", mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(material)
    obj["PlaceholderOnly"] = True
    return obj


def shade_smooth(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.shade_smooth()
    obj.select_set(False)


def parent_to_root(objects, root):
    for obj in objects:
        obj.parent = root


def export_rocket_fbx(root):
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children_recursive:
        child.select_set(True)

    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(
        filepath=FBX_PATH,
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        use_mesh_modifiers=True,
        add_leaf_bones=False,
        bake_space_transform=False,
        axis_forward="-Z",
        axis_up="Y",
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
    )


def setup_camera_and_lights():
    bpy.ops.object.light_add(type="AREA", location=(4.0, -5.0, 5.0))
    key = bpy.context.object
    key.name = "Key_AreaLight"
    key.data.energy = 550
    key.data.size = 5.0

    bpy.ops.object.camera_add(location=(5.6, -7.0, 3.2), rotation=(math.radians(64), 0, math.radians(38)))
    camera = bpy.context.object
    bpy.context.scene.camera = camera
    camera.name = "PreviewCamera"
    camera.data.lens = 45


def main():
    os.makedirs(BLENDER_DIR, exist_ok=True)
    os.makedirs(FBX_DIR, exist_ok=True)

    clear_scene()

    body_mat = make_material("RocketBody_Mat", (0.74, 0.79, 0.82, 1.0), metallic=0.2)
    nose_mat = make_material("NoseCone_Mat", (0.09, 0.16, 0.22, 1.0), metallic=0.1)
    engine_mat = make_material("EngineSection_Mat", (0.16, 0.18, 0.2, 1.0), metallic=0.35)
    nozzle_mat = make_material("Nozzle_RuntimeOpacity_Mat", (0.58, 0.62, 0.64, 1.0), metallic=0.45, roughness=0.36)
    fin_mat = make_material("Fin_Mat", (0.12, 0.18, 0.24, 1.0), metallic=0.2)
    plume_mat = make_material("ExhaustPlume_Placeholder_Mat", (0.22, 0.72, 1.0, 0.28), metallic=0.0, roughness=0.8)
    plume_mat.blend_method = "BLEND"
    plume_mat.use_nodes = True

    root = bpy.data.objects.new("RocketRoot", None)
    bpy.context.collection.objects.link(root)

    body = create_cylinder("RocketBody", 0.78, 5.4, (0.0, 0.0, 0.15), body_mat)
    nose = create_cone("NoseCone", 0.78, 0.0, 1.55, (0.0, 0.0, 3.625), nose_mat)
    engine = create_cylinder("EngineSection", 0.88, 0.72, (0.0, 0.0, -2.45), engine_mat)
    nozzle = create_nozzle(nozzle_mat)
    fins = [create_fin(f"Fin_{i + 1:02d}", i * math.pi * 0.5, fin_mat) for i in range(4)]
    plume = create_exhaust_placeholder(plume_mat)

    objects = [body, nose, engine, nozzle, plume] + fins
    parent_to_root(objects, root)

    for obj in objects:
        shade_smooth(obj)

    setup_camera_and_lights()

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print(f"[CEE Flow Rocket] Saved blend: {BLEND_PATH}")
    export_rocket_fbx(root)
    print(f"[CEE Flow Rocket] Exported FBX: {FBX_PATH}")


if __name__ == "__main__":
    main()
