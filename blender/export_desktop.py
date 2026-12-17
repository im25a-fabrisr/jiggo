"""Export the deformed Blender meshes and packed textures for the Windows beta."""

from array import array
from collections import defaultdict
import gzip
from pathlib import Path
from struct import pack
import sys

import bpy


args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
companion = "--companion" in args
hook = companion or "--hook" in args
interactive = hook or "--interactive" in args
version = 4 if companion else 3 if hook else 2 if interactive else 1
output_name = {1: "jiggo-desktop.model", 2: "jiggo-interactive.model",
               3: "jiggo-hook.model", 4: "jiggo-companion.model"}[version]
output = Path(__file__).parent / output_name


def color_byte(linear):
    return int(round(255 * (12.92 * linear if linear < 0.0031308 else 1.055 * linear ** (1 / 2.4) - 0.055)))


def app_coordinates(vector, is_point):
    return vector.x, vector.z - (1.005 if is_point else 0), -vector.y


def material_bytes(mat):
    shader = mat.node_tree.nodes.get("Principled BSDF")
    color = tuple(color_byte(value) for value in shader.inputs["Base Color"].default_value[:3])
    texture = next((node.image for node in mat.node_tree.nodes if node.type == "TEX_IMAGE"), None)
    data = texture.packed_file.data if texture is not None else b""
    return bytes(color) + pack("<I", len(data)) + data


def animation_part(obj, held_parts, jacket_parts, shoe_parts):
    if obj in held_parts:
        if hook:
            shader = obj.data.materials[0].node_tree.nodes.get("Principled BSDF")
            if shader.inputs["Metallic"].default_value >= 0.30:
                return 3
        return 6 if companion else 1
    if obj.name in {"Ärmel links", "Greifhand links", "Handgelenk links"}:
        return 1
    if obj in jacket_parts:
        return 5 if hook and obj.name == "Aufhängeschlaufe hinten" else 2
    if hook and (obj in shoe_parts or obj.name == "Baggy Jeans mit Faltenwurf"):
        return 4
    return 0


def export():
    objects = [obj for obj in bpy.data.collections["JIGGO"].all_objects if obj.type == "MESH"]
    held_parts = set(bpy.data.collections["Accessoire"].all_objects) if interactive else set()
    jacket_parts = set(bpy.data.collections["Pufferweste und Kapuze"].all_objects) if interactive else set()
    shoe_parts = set(bpy.data.collections["Sneaker"].all_objects) if hook else set()
    # Use fewer triangles on screen while keeping the editable Blender meshes intact.
    for obj in objects:
        faces = len(obj.data.polygons)
        if faces >= 400:
            simplification = obj.modifiers.new("Desktop-Mesh", "DECIMATE")
            simplification.ratio = 0.16 if faces >= 4500 else 0.25

    depsgraph = bpy.context.evaluated_depsgraph_get()
    models = defaultdict(lambda: (array("f"), array("I"), {}))
    for obj in objects:
        part = animation_part(obj, held_parts, jacket_parts, shoe_parts) if interactive else 0
        evaluated = obj.evaluated_get(depsgraph)
        mesh = evaluated.to_mesh()
        transform = evaluated.matrix_world
        normal_transform = transform.to_3x3().inverted().transposed()
        mesh.calc_loop_triangles()
        uvs = mesh.uv_layers.active
        corners = mesh.corner_normals
        for triangle in mesh.loop_triangles:
            mat = mesh.materials[triangle.material_index]
            vertices, indices, lookup = models[(part, mat)]
            for loop_id in triangle.loops:
                vertex = mesh.vertices[mesh.loops[loop_id].vertex_index]
                p = app_coordinates(transform @ vertex.co, is_point=True)
                n = app_coordinates((normal_transform @ corners[loop_id].vector).normalized(), is_point=False)
                uv = uvs.uv[loop_id].vector if uvs else (0, 0)
                row = (*p, *n, uv[0], 1 - uv[1])
                if row not in lookup:
                    lookup[row] = len(vertices) // 8
                    vertices.extend(row)
                indices.append(lookup[row])
        evaluated.to_mesh_clear()

    next_model = output.with_suffix(".tmp")
    with gzip.open(next_model, "wb", compresslevel=5) as file:
        file.write(b"JIGGO3D" + bytes([version]))
        file.write(pack("<I", len(models)))
        for (part, mat), (vertices, indices, _) in models.items():
            if interactive:
                file.write(bytes([part]))
            file.write(material_bytes(mat))
            file.write(pack("<II", len(vertices) // 8, len(indices)))
            file.write(vertices.tobytes())
            file.write(indices.tobytes())
    next_model.replace(output)
    num_faces = sum(len(indices) // 3 for _, indices, _ in models.values())
    print(f"Desktop-Export: {num_faces:,} Dreiecke · {len(models)} Materialien · {output.stat().st_size:,} Bytes")


export()
