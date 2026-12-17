"""Build the editable Jiggo scene with Blender's Python API."""

from math import cos, pi, sin
from pathlib import Path
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree


ROOT = Path(__file__).resolve().parent.parent
REFERENCE = ROOT / "aussehen" / "Gemini_Generated_Image_3aaed2709acea97e.jpeg"
SCALE = 600.0
GROUND = 1400.0
FRONT = 412
BACK = 1704
SIDE = 1018
TAU = 2 * pi

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
bpy.context.preferences.filepaths.save_version = 0


def collection(name, parent):
    result = bpy.data.collections.new(name)
    parent.children.link(result)
    return result


avatar = collection("JIGGO", scene.collection)
head = collection("Kopf und Hände", avatar)
clothes = collection("Oberteil", avatar)
jacket = collection("Pufferweste und Kapuze", avatar)
pants = collection("Jeans und Bund", avatar)
shoes = collection("Sneaker", avatar)
locks = collection("Dreads", avatar)
accessories = collection("Accessoire", avatar)
studio = collection("Studio", scene.collection)


def pixel_array(img):
    width, height = img.size
    values = np.empty(width * height * 4, dtype=np.float32)
    img.pixels.foreach_get(values)
    return values.reshape(height, width, 4)[::-1, :, :3].copy()


reference = bpy.data.images.load(str(REFERENCE))
reference.name = "Jiggo · Figurenbogen aus aussehen"
reference.use_fake_user = True
reference.pack()
sheet = pixel_array(reference)


def world(point):
    x, depth, y = point
    return x / SCALE, -depth / SCALE, (GROUND - y) / SCALE


def smooth(low, high, values):
    t = np.clip((values - low) / (high - low), 0, 1)
    return t * t * (3 - 2 * t)


def mix(a, b, weight):
    weight = np.asarray(weight)
    return np.asarray(a) * (1 - weight[..., None]) + np.asarray(b) * weight[..., None]


def rgb(*values):
    return np.asarray(values, dtype=np.float32) / 255


def sample(x, y):
    x = np.clip(x, 0, sheet.shape[1] - 2)
    y = np.clip(y, 0, sheet.shape[0] - 2)
    ix, iy = x.astype(int), y.astype(int)
    return mix(mix(sheet[iy, ix], sheet[iy, ix + 1], x - ix),
               mix(sheet[iy + 1, ix], sheet[iy + 1, ix + 1], x - ix), y - iy)


def dark_fabric(color, fallback, limit=0.56):
    # At seams, a projection can land beyond the silhouette into the backdrop.
    return mix(color, fallback, smooth(limit, limit + 0.19, color.mean(axis=-1)))


def power(value, exponent):
    return np.sign(value) * abs(value) ** exponent


def material(name, base, roughness=0.55, texture=None, metallic=0):
    result = bpy.data.materials.new(name)
    result.use_nodes = True
    result.diffuse_color = (*base, 1)
    nodes = result.node_tree.nodes
    shader = nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*base, 1)
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Metallic"].default_value = metallic
    if texture is not None:
        shader.inputs["Specular IOR Level"].default_value = 0.24
        node = nodes.new("ShaderNodeTexImage")
        node.image = texture
        nodes.active = node
        result.node_tree.links.new(node.outputs["Color"], shader.inputs["Base Color"])
    return result


def image_material(name, colors, roughness):
    height, width = colors.shape[:2]
    image = bpy.data.images.new(name, width, height, alpha=False)
    pixels = np.ones((height, width, 4), dtype=np.float32)
    pixels[:, :, :3] = np.clip(colors, 0, 1)
    image.pixels.foreach_set(pixels[::-1].ravel())
    image.pack()
    return material(name, (0.25, 0.25, 0.25), roughness, image)


def surface_texture(name, rows, shader, roughness, size):
    width, height = size
    u, v = np.meshgrid(np.linspace(0, 1, width), np.linspace(0, 1, height))
    grid = np.asarray(rows)
    fi, fj = v * (grid.shape[0] - 1), u * (grid.shape[1] - 1)
    i = np.minimum(fi.astype(int), grid.shape[0] - 2)
    j = np.minimum(fj.astype(int), grid.shape[1] - 2)
    x, d, y = mix(mix(grid[i, j], grid[i, j + 1], fj - j),
                  mix(grid[i + 1, j], grid[i + 1, j + 1], fj - j), fi - i).transpose(2, 0, 1)
    return image_material(name, shader(u, v, x, d, y), roughness)


def grid_mesh(name, rows, mat, target, caps=True, flat=False):
    steps, sides = len(rows) - 1, len(rows[0]) - 1
    vertices = [world(point) for row in rows for point in row[:-1]]
    faces, uv = [], []
    for i in range(steps):
        for j in range(sides):
            next_j = (j + 1) % sides
            faces.append((i * sides + j, (i + 1) * sides + j,
                          (i + 1) * sides + next_j, i * sides + next_j))
            uv.append(((j / sides, 1 - i / steps), (j / sides, 1 - (i + 1) / steps),
                       ((j + 1) / sides, 1 - (i + 1) / steps), ((j + 1) / sides, 1 - i / steps)))
    if caps:
        faces.extend((tuple(range(sides)), tuple(steps * sides + j for j in reversed(range(sides)))))
        uv.extend([[(0.5, 0.99)] * sides, [(0.5, 0.01)] * sides])
    return mesh_object(name, vertices, faces, mat, target, uv, flat)


def mesh_object(name, vertices, faces, mat, target, uv=None, flat=False):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(mat)
    if uv is not None:
        layer = mesh.uv_layers.new()
        for poly in mesh.polygons:
            for loop, coords in zip(poly.loop_indices, uv[poly.index]):
                layer.uv[loop].vector = coords
    for poly in mesh.polygons:
        poly.use_smooth = not flat
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    target.objects.link(obj)
    return obj


def beveled_profile(name, outline, layers, point, mat, target, bevel_width):
    vertices = [world(point(x, y, depth)) for depth in layers for x, y in outline]
    count = len(outline)
    faces = [tuple(reversed(range(count))), tuple(range(count, count * 2))]
    for i in range(count):
        j = (i + 1) % count
        faces.append((i, j, count + j, count + i))

    obj = mesh_object(name, vertices, faces, mat, target, flat=True)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(obj.data)
    bm.free()
    bevel = obj.modifiers.new("Weiche Kanten", "BEVEL")
    bevel.width = bevel_width / SCALE
    bevel.segments = 3
    bevel.harden_normals = True
    obj.modifiers.new("Flächennormalen", "WEIGHTED_NORMAL")
    return obj


def loft_rows(profile, steps=36, sides=48, exponent=1):
    """Each row defines image height, X, depth, width and front/back radius."""
    profile = np.asarray(profile)
    return [[(x + width * power(sin(a), exponent),
              depth + thickness * power(cos(a), exponent), y)
             for a in np.linspace(0, TAU, sides + 1)]
            for y, x, depth, width, thickness in zip(*[
                np.interp(np.linspace(profile[0, 0], profile[-1, 0], steps + 1),
                          profile[:, 0], profile[:, i]) for i in range(profile.shape[1])
            ])]


def piece(name, profile, mat, target, exponent=1, steps=24, sides=36):
    return grid_mesh(name, loft_rows(profile, steps, sides, exponent), mat, target)


def sweep(name, points, radii, mat, target, sides=12, steps=28, twist=0, coarse=0):
    centers, sizes = spline(points, radii, steps)
    rows = sweep_rows(centers, sizes, sides, twist, coarse)
    return grid_mesh(name, rows, mat, target)


def spline(points, radii, steps):
    p = [Vector(point) for point in points]
    coords, widths = [], []
    for t in np.linspace(0, len(p) - 1, steps + 1):
        i = min(int(t), len(p) - 2)
        u = t - i
        a, b, c, d = p[max(0, i - 1)], p[i], p[i + 1], p[min(i + 2, len(p) - 1)]
        coords.append(0.5 * ((2 * b) + (c - a) * u +
                             (2 * a - 5 * b + 4 * c - d) * u ** 2 +
                             (d - a + 3 * (b - c)) * u ** 3))
        widths.append(radii[i] * (1 - u) + radii[i + 1] * u)
    return coords, widths


def sweep_rows(centers, widths, sides, twist, coarse):
    rows = []
    along = Vector((0, 1, 0))
    for i, (center, width) in enumerate(zip(centers, widths)):
        tangent = (centers[min(i + 1, len(centers) - 1)] - centers[max(i - 1, 0)]).normalized()
        projected = along - tangent * along.dot(tangent)
        if projected.length < 0.01:
            direction = Vector((1, 0, 0))
            projected = direction - tangent * direction.dot(tangent)
        along = projected.normalized()
        across = along.cross(tangent)
        v = i / (len(centers) - 1)
        row = []
        for a in np.linspace(0, TAU, sides + 1):
            radius = float(width) * (1 + coarse * (sin(3 * a + 15 * v + twist) +
                                                    0.5 * cos(5 * a + 40 * v + twist)))
            row.append(tuple(center + radius * (cos(a) * along + 0.94 * sin(a) * across)))
        rows.append(row)
    return rows


skin = material("Warmer Hautton", (0.234, 0.128, 0.070), 0.65)
blue = material("Königsblau", (0.021, 0.060, 0.47), 0.57)
cotton = material("Weißer Stoff", (0.81, 0.83, 0.86), 0.68)
nylon = material("Schwarze Naht", (0.017, 0.016, 0.017), 0.39)
zipper = material("Reißverschluss", (0.034, 0.033, 0.035), 0.44, metallic=0.15)
hair_base = material("Schwarzer Haaransatz", (0.019, 0.017, 0.021), 0.8)


def shirt_shader(u, v, x, d, y):
    gap = np.interp(y, [438, 470, 550, 672, 830, 856], [53, 46, 41, 27, 22, 23])
    color = sample(FRONT + np.clip(x, -gap, gap), np.clip(y, 459, 844))
    return mix(rgb(28, 48, 151), color, smooth(25, 105, d))


shirt_rows = loft_rows([(440, 0, 9, 56, 75), (468, 0, 11, 107, 101),
                        (525, 0, 8, 126, 103), (657, 0, 8, 131, 105),
                        (780, 0, 10, 125, 106), (855, 0, 11, 129, 105)], 50, 64, 0.76)
grid_mesh("Shirt mit Brustmotiv und Kette", shirt_rows,
          surface_texture("Shirt · Vorlage", shirt_rows, shirt_shader, 0.62, (640, 700)), clothes)


def sleeve_shader(u, v, x, d, y):
    theta = u * TAU
    frontness = np.cos(theta)
    panel = smooth(-0.16, -0.12, frontness - 0.15 * np.sin(theta))
    collar_angle = 531 + 28 * (1 - frontness) + 7 * np.sin(theta)
    white = panel * smooth(collar_angle - 1.5, collar_angle + 2, y)
    blue_tone = mix(rgb(29, 39, 123), rgb(36, 63, 194), smooth(-0.8, 1, frontness))
    blue_tone *= (1 - 0.09 * smooth(645, 675, y))[..., None]
    pale = mix(rgb(211, 213, 225), rgb(241, 242, 249), smooth(-0.15, 1, frontness))
    return mix(blue_tone, pale, white)


def make_hand(sign):
    # A bevelled C-shaped palm with the open grip seen in the reference.
    outline = [(229, 824), (261, 818), (291, 836), (304, 861), (305, 900),
               (291, 931), (276, 947), (262, 948), (251, 936), (253, 913),
               (262, 891), (234, 876), (224, 910), (212, 915), (204, 906),
               (199, 885), (201, 861), (209, 842)]
    points = [(sign * x, d + 0.21 * (x - 250), y + (4 if sign == 1 else 0))
              for d in (61, 126) for x, y in outline]
    n = len(outline)
    faces = [tuple(reversed(range(n))), tuple(range(n, 2 * n))]
    faces += [(j, (j + 1) % n, n + (j + 1) % n, n + j) for j in range(n)]
    hand_obj = mesh_object("Greifhand " + ("links" if sign == 1 else "rechts"),
                           [world(p) for p in points], faces, skin, head, flat=True)
    bm = bmesh.new()
    bm.from_mesh(hand_obj.data)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(hand_obj.data)
    bm.free()
    bevel = hand_obj.modifiers.new("Abgerundete Griffkanten", "BEVEL")
    bevel.width, bevel.segments = 7 / SCALE, 3
    bevel.harden_normals = True
    hand_obj.modifiers.new("Flächennormalen", "WEIGHTED_NORMAL")


for sign in (-1, 1):
    side_name = "links" if sign == 1 else "rechts"
    sleeve = loft_rows([(464, sign * 171, 8, 10, 36), (478, sign * 177, 11, 30, 54),
                        (505, sign * 188, 8, 41, 57), (560, sign * 205, 1, 43, 53),
                        (641, sign * 226, -5, 45, 47), (667, sign * 231, 5, 41, 46),
                        (724, sign * 246, 35, 44, 50), (788, sign * 257, 62, 46, 50),
                        (808, sign * 260, 70, 47, 47), (824, sign * 259, 72, 40, 42)],
                       44, 56, 0.79)
    grid_mesh("Ärmel " + side_name, sleeve,
              surface_texture("Blau-weißer Ärmel " + side_name, sleeve, sleeve_shader, 0.58, (384, 400)),
              clothes)
    piece("Handgelenk " + side_name, [(812, sign * 258, 76, 36, 32),
                                      (850, sign * 250, 85, 35, 32)], skin, head, 0.75)
    make_hand(sign)


def vest_radius(y):
    seams = [577, 682, 789, 846]
    return sum(10.5 * np.exp(-((y - seam) / 5.3) ** 2) for seam in seams)


def vest_shape(u, y, layer=0):
    width = np.interp(y, [446, 466, 516, 562, 616, 668, 723, 783, 820, 852],
                      [103, 135, 141, 148, 174, 173, 175, 167, 171, 168])
    gap = np.interp(y, [446, 470, 515, 550, 610, 681, 790, 852],
                    [56, 49, 45, 41, 35, 27, 24, 23])
    start = np.arcsin((gap / width) ** (1 / 0.69))
    a = start + u * (TAU - 2 * start)
    ripple = 1.7 * sin(31 * a + 0.10 * y) + 1.2 * sin(19 * a - 0.045 * y)
    pinch = vest_radius(y)
    x = (width - pinch * 0.52 + ripple + layer) * power(sin(a), 0.69)
    d = (119 - pinch + ripple + layer) * power(cos(a), 0.72)
    d += 6 * max(0, cos(a))
    return x, d, y


def vest_shader(u, v, x, d, y):
    front_color = sample(FRONT + 0.96 * x, np.clip(y, 462, 848))
    back_color = sample(BACK - x * 0.93, np.clip(y, 469, 850))
    side_color = sample(SIDE + np.maximum(d, 0) * 0.75 + 15, np.clip(y, 524, 846))
    fold = 0.020 * np.cos(y * 0.084 + np.sin(u * 70) * 0.8)
    fallback = rgb(24, 24, 28) + fold[..., None]
    front_color = dark_fabric(front_color, fallback, 0.57)
    back_color = dark_fabric(back_color, fallback, 0.58)
    side_color = dark_fabric(side_color, fallback, 0.41)
    return mix(mix(side_color, front_color, smooth(18, 98, d)),
               back_color, smooth(11, 104, -d))


def vest_shell():
    steps, sides = 90, 104
    rows = [[vest_shape(j / sides, y) for j in range(sides + 1)]
            for y in np.linspace(446, 852, steps + 1)]
    mat = surface_texture("Glänzende Steppweste · Vorlage", rows, vest_shader, 0.48, (1200, 930))
    vertices = [world(point) for row in rows for point in row]
    faces, uv = [], []
    for i in range(steps):
        for j in range(sides):
            n = i * (sides + 1) + j
            faces.append((n, n + sides + 1, n + sides + 2, n + 1))
            uv.append(((j / sides, 1 - i / steps), (j / sides, 1 - (i + 1) / steps),
                       ((j + 1) / sides, 1 - (i + 1) / steps), ((j + 1) / sides, 1 - i / steps)))
    shell = mesh_object("Offene Pufferweste", vertices, faces, mat, jacket, uv)
    thickness = shell.modifiers.new("Gefütterte Innenseite", "SOLIDIFY")
    thickness.thickness = 6 / SCALE
    return shell


vest = vest_shell()
for sign in (-1, 1):
    u = 0 if sign == 1 else 1
    edge = [vest_shape(u, y, 1.0) for y in range(480, 853, 13)]
    sweep("Reißverschlusskante", edge, [3.0] * len(edge), zipper, jacket, sides=8, steps=48)
hem = [vest_shape(u, 851, 0.5) for u in np.linspace(0, 1, 33)]
sweep("Saum der Weste", hem, [3.5] * len(hem), nylon, jacket, sides=8, steps=55)


def hood_shader(u, v, x, d, y):
    y = np.clip(y, 327, 568)
    fallback = rgb(26, 25, 29)
    rear = dark_fabric(sample(BACK - 0.91 * x, y), fallback)
    side = dark_fabric(sample(SIDE - 116 + 0.23 * (d + 100), y), fallback, 0.49)
    return mix(side, rear, smooth(34, 134, -d))


hood_rows = loft_rows([(323, 0, -101, 35, 12), (341, 0, -108, 76, 29),
                      (377, 0, -112, 116, 48), (417, 0, -105, 143, 61),
                      (466, 0, -101, 141, 62), (507, 0, -102, 115, 52),
                      (552, 0, -100, 60, 40), (576, 0, -99, 14, 15)], 48, 64, 0.84)
hood = grid_mesh("Abgelegte Kapuze", hood_rows,
                 surface_texture("Kapuze · Rückansicht", hood_rows, hood_shader, 0.43, (768, 600)), jacket)

hanging_tab = material("Dunkles Gurtband der Aufhängeschlaufe", (0.032, 0.030, 0.032), 0.80)
sweep("Aufhängeschlaufe hinten", [(-18, -129, 357), (-19, -143, 339), (-13, -148, 321),
                                 (0, -148, 313), (13, -148, 321), (19, -143, 339), (18, -129, 357)],
      [4.0, 4.3, 4.5, 4.6, 4.5, 4.3, 4.0], hanging_tab, jacket, sides=12, steps=28)


def collar_shader(u, v, x, d, y):
    x = np.sign(x) * np.clip(abs(x), 93, 149)
    tone = dark_fabric(sample(FRONT + x, np.clip(y, 424, 557)), rgb(32, 32, 39), 0.49)
    return mix(rgb(28, 28, 33), tone, smooth(54, 139, d))


collars = []
for sign in (-1, 1):
    collar_rows = loft_rows([(397, 104 * sign, 89, 19, 16), (414, 115 * sign, 87, 35, 38),
                             (452, 119 * sign, 101, 42, 49), (489, 115 * sign, 104, 40, 50),
                             (529, 102 * sign, 102, 32, 43), (557, 93 * sign, 95, 13, 22)],
                            34, 40, 0.88)
    collars.append(grid_mesh("Gepolsterter Kragen", collar_rows,
                             surface_texture("Kragen · Vorlage", collar_rows, collar_shader, 0.46, (420, 450)),
                             jacket))
    collars.append(sweep("Kragenwulst", [(132 * sign, 97, 428), (132 * sign, 44, 397),
                                          (129 * sign, -16, 387), (109 * sign, -79, 381)],
                         [20, 15, 15, 18], nylon, jacket, sides=14, steps=22))


def face_shader(u, v, x, d, y):
    upper = np.clip(y, 229, 463)
    outline_y = [227, 248, 279, 310, 328, 352, 375, 399, 421, 439, 461]
    left = np.interp(upper, outline_y, [31, 38, 49, 58, 64, 62, 59, 52, 44, 38, 15])
    right = np.interp(upper, outline_y, [31, 41, 49, 56, 58, 55, 51, 45, 41, 32, 15])
    clipped = np.clip(x, -left, right)
    color = sample(FRONT + clipped, upper)
    side = sample(SIDE + np.interp(y, [220, 285, 350, 398, 459], [108, 129, 145, 142, 117]), upper)
    skin_tone = mix(rgb(86, 56, 47), side, 0.25)
    coverage = smooth(39, 97, d) * (1 - 0.58 * smooth(0, 22, abs(x - clipped)))
    return mix(skin_tone, color, coverage)


face = loft_rows([(213, 0, 22, 15, 37), (231, 0, 29, 47, 78), (260, 0, 29, 66, 90),
                  (291, 0, 28, 74, 95), (320, 0, 26, 80, 97), (352, 0, 25, 79, 99),
                  (385, 0, 28, 69, 92), (416, 0, 35, 62, 82), (441, 0, 46, 49, 67),
                  (463, 0, 63, 24, 39), (469, 0, 66, 10, 23)], 66, 84, 0.90)
for row in face:
    for i, (x, d, y) in enumerate(row):
        facing = max(0, cos(TAU * i / (len(row) - 1))) ** 4
        nose = 28 * np.exp(-((x - 0.5) / 16) ** 2 - ((y - 354) / 15) ** 2)
        nose += 12 * np.exp(-((x - 0.5) / 12) ** 2 - ((y - 334) / 30) ** 2)
        lips = 12 * np.exp(-((x - 1.5) / 36) ** 2 - ((y - 391) / 12) ** 2)
        cheeks = 7 * np.exp(-((abs(x) - 42) / 19) ** 2 - ((y - 358) / 26) ** 2)
        sockets = 8 * np.exp(-((abs(x) - 35) / 18) ** 2 - ((y - 326) / 10) ** 2)
        chin = 6 * np.exp(-(x / 34) ** 2 - ((y - 428) / 20) ** 2)
        row[i] = (x, d + facing * (nose + lips + cheeks + chin - sockets), y)
face_mat = surface_texture("Gesicht · Projektion der Frontansicht", face, face_shader, 0.67, (880, 820))
grid_mesh("Gesicht mit Nase, Lippen und Kinn", face, face_mat, head)
piece("Hals", [(407, 0, 10, 48, 66), (453, 0, 14, 47, 59), (493, 0, 15, 56, 63)],
      skin, head, 0.84)


def waistband_shader(u, v, x, d, y):
    front_img = sample(FRONT + x * 0.95, 840 + 79 * v)
    back_img = sample(BACK - x * 0.96, 843 + 53 * v)
    side_img = sample(SIDE + np.clip(d, -98, 54), 842 + 64 * v)
    middle = mix(side_img, front_img, smooth(-14, 95, d))
    return mix(middle, back_img, smooth(31, 98, -d))


waist = loft_rows([(835, 0, 0, 133, 106), (865, 0, 3, 139, 111),
                  (901, 0, 4, 144, 111), (948, 0, 6, 134, 100)], 30, 64, 0.75)
for i, row in enumerate(waist):
    for j, (x, d, y) in enumerate(row):
        rear = 0.5 * (1 - cos(TAU * j / (len(row) - 1)))
        row[j] = (x, d, y - (7 + 30 * rear) * smooth(0.28, 1, i / (len(waist) - 1)))
grid_mesh("Grün gemusterter Bund", waist,
          surface_texture("Bund · Vorlage", waist, waistband_shader, 0.62, (768, 440)), pants)


def jeans_shader(u, v, x, d, y):
    yy = np.clip(y, 908, 1350)
    shift = np.interp(yy, [905, 970, 1040, 1170, 1330], [0, 3, 96, 114, 129])
    xp = np.sign(x) * (abs(x) * 0.93 + 0.07 * shift)
    tint = rgb(23, 23, 26)
    front_img = dark_fabric(sample(FRONT + xp, yy), tint, 0.36)
    rear_img = dark_fabric(sample(BACK - xp * 0.94, yy), tint, 0.36)
    side_img = dark_fabric(sample(SIDE + d * 0.72 + 12, np.maximum(991, yy)), tint, 0.34)
    across = mix(side_img, front_img, smooth(2, 87, d))
    color = mix(across, rear_img, smooth(2, 76, -d))
    weave = 0.005 * np.sin(TAU * (u * 151 + v * 132)) * np.sin(TAU * (u * 61 - v * 218))
    return color + weave[..., None]


def denim_rows(sign):
    profile_h = [1046, 1081, 1128, 1165, 1203, 1251, 1293, 1341]
    profile_x = [93, 100, 110, 108, 121, 132, 129, 131]
    profile_depth = [13, 19, 28, 20, 28, 22, 17, 20]
    profile_w = [81, 86, 80, 77, 85, 87, 73, 69]
    profile_r = [95, 95, 103, 88, 96, 101, 88, 83]
    rows = []
    for level in np.linspace(0, 1, 97):
        row = []
        for a in np.linspace(0, TAU, 73):
            ss, cc = sin(a), cos(a)
            y = 1046 + (1346 - 1046) * (level - 0.27) / 0.73
            if level < 0.27:
                progress = level / 0.27
                split_y = 924 + 18 * cc + 115 * max(0, -ss) ** 0.88
                split_x = 141 * max(0, ss) ** 0.70
                x = (1 - progress) * split_x + progress * (93 + 81 * power(ss, 0.81))
                d = (112 - 17 * progress) * power(cc, 0.81) + 7
                y = (1 - progress) * split_y + progress * (1046 + 14 * max(0, -ss))
            else:
                x = np.interp(y, profile_h, profile_x) + np.interp(y, profile_h, profile_w) * power(ss, 0.81)
                d = np.interp(y, profile_h, profile_depth) + np.interp(y, profile_h, profile_r) * power(cc, 0.81)
                fade = smooth(1046, 1080, y)
                phase = sign * 1.1 + 0.44 * ss + 0.50 * sin(3 * a)
                folds = fade * (4 * sin(y * 0.135 + 2.8 * ss + phase)
                                + 2.8 * sin(y * 0.251 + 3 * cc + phase)
                                + 2.6 * sin(y * 0.093 - 1.5 * cc + phase))
                for crease, amount, width in [(1138, -6, 6), (1179, 8, 8), (1214, -7, 5),
                                              (1249, 8, 7), (1276, -8, 5), (1314, 5, 7)]:
                    angle = 8 * sin(a + 0.03 * crease) + 4 * sign
                    folds += amount * np.exp(-((y - crease + angle) / width) ** 2)
                x += folds * ss * 0.57
                d += folds * cc * 0.66
                y += 14 * max(0, -ss) * (1 - smooth(1046, 1090, y))
                y += smooth(1295, 1346, y) * (-18 * max(cc, 0) + 8 * max(-cc, 0)
                                               + 4 * sin(3 * a + sign))
            d += sign * 8 * smooth(0.26, 1, level)
            row.append((sign * x, d, y))
        # The mirrored leg must keep the same outward winding.
        rows.append(row if sign == 1 else list(reversed(row)))
    return rows


legs = []
for sign in (-1, 1):
    rows = denim_rows(sign)
    leg = grid_mesh("Jeansbein", rows, surface_texture("Schwarzer Denim · Vorlage", rows, jeans_shader,
                                                    0.71, (896, 900)), pants, caps=False)
    legs.append(leg)

bpy.ops.object.select_all(action="DESELECT")
for leg in legs:
    leg.select_set(True)
bpy.context.view_layer.objects.active = legs[0]
bpy.ops.object.join()
denim = bpy.context.object
denim.name = "Baggy Jeans mit Faltenwurf"
bm = bmesh.new()
bm.from_mesh(denim.data)
bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=0.00002)
bm.to_mesh(denim.data)
bm.free()

def leather_shader(u, v, x, d, y):
    grain = (0.43 + 0.14 * np.sin(TAU * (u * 81 + v * 13))
             + 0.15 * np.sin(TAU * (u * 157 - v * 29)) + 0.16 * np.sin(TAU * (u * 251 + v * 33)))
    leather = mix(rgb(24, 22, 23), rgb(48, 43, 44), np.clip(grain, 0, 1))
    stitch_dash = smooth(0.1, 0.75, np.cos(TAU * 142 * u))
    stitch_lines = np.exp(-((v - 0.13) / 0.019) ** 2) + np.exp(-((v - 0.87) / 0.019) ** 2)
    return mix(leather, rgb(100, 94, 95), 0.49 * stitch_lines * stitch_dash)


belt = collection("Ledergürtel und LV-Schnalle", pants)
belt_rows = loft_rows([(911, 0, 5, 145, 119), (915, 0, 5, 149, 122),
                       (941, 0, 5, 149, 122), (945, 0, 5, 146, 119)],
                      steps=12, sides=96, exponent=0.73)
belt_mesh = grid_mesh("Gerader Lederriemen", belt_rows,
                      surface_texture("Schwarzes Leder mit Steppnaht", belt_rows, leather_shader, 0.48, (1480, 128)),
                      belt, caps=False)
lining = belt_mesh.modifiers.new("Lederstärke", "SOLIDIFY")
lining.thickness = 3 / SCALE

strap = material("Dunkle Denim-Schlaufen", (0.023, 0.021, 0.024), 0.75)
for angle in (0.59, 1.93, pi, 4.38, TAU - 0.59):
    x = 151 * power(sin(angle), 0.73)
    d = 5 + 124 * power(cos(angle), 0.73)
    inset_x = 5 * sin(angle)
    inset_d = 5 * cos(angle)
    piece("Gürtelschlaufe", [(905, x - inset_x, d - inset_d, 4.3, 4.3),
                            (912, x, d, 6.5, 4.0), (942, x, d, 6.5, 4.0),
                            (952, x - inset_x, d - inset_d, 4.3, 4.3)],
          strap, belt, exponent=0.60, steps=10, sides=16)

silver = material("Silberfarbene Schließe", (0.69, 0.69, 0.72), 0.24, metallic=0.80)
buckle_back = material("Dunkles Metall der Schließe", (0.075, 0.072, 0.077), 0.38, metallic=0.56)


def buckle_point(x, y, depth):
    return x * 0.85 - 4, depth, 928 + y * 0.88


beveled_profile("Basis der Schließe", [(-35, -17), (38, -17), (38, 17), (-35, 17)],
                (126, 132), buckle_point, buckle_back, belt, 3.0)
beveled_profile("LV-Schnalle · L", [
    (-16, -18), (5, -18), (5, -14), (-1, -12), (-10, 13), (6, 13),
    (11, 8), (14, 8), (10, 18), (-33, 18), (-33, 15), (-25, 13),
    (-16, -13), (-20, -15), (-19, -18),
], (132, 136), buckle_point, silver, belt, 1.0)
beveled_profile("LV-Schnalle · V", [
    (-11, -20), (11, -20), (11, -16), (6, -15), (15, 9), (29, -15),
    (24, -17), (24, -20), (41, -20), (41, -17), (36, -15), (13, 19),
    (9, 19), (-6, -15), (-11, -17),
], (135, 139), buckle_point, silver, belt, 1.0)


su, sv = np.meshgrid(np.linspace(0, 1, 768), np.linspace(0, 1, 96))
tread = (0.5 + 0.5 * np.cos(TAU * su * 59)) ** 2 * np.sin(pi * sv)
sole_white = image_material("Geriffelte Gummisohle",
                            mix(rgb(223, 223, 229), rgb(165, 165, 174), 0.63 * tread), 0.71)
shoe_upper = material("Weißer Sneaker", (0.86, 0.86, 0.88), 0.67)
outsole = material("Dünne Laufsohle", (0.053, 0.048, 0.045), 0.79)
for sign in (-1, 1):
    x = sign * 132
    shift = sign * 8
    piece("Sneaker-Obermaterial", [(1286, x, 8 + shift, 45, 55), (1309, x, 19 + shift, 53, 75),
                                   (1333, x, 37 + shift, 59, 101), (1355, x, 39 + shift, 63, 113),
                                   (1378, x, 37 + shift, 62, 113)], shoe_upper, shoes, 0.80)
    sole_rows = loft_rows([(1353, x, 37 + shift, 62, 111), (1359, x, 38 + shift, 66, 111),
                           (1387, x, 37 + shift, 64, 113), (1397, x, 34 + shift, 56, 106)], 12, 128, 0.66)
    for i, row in enumerate(sole_rows):
        for j, (xx, d, y) in enumerate(row):
            wave = 0.016 * sin(62 * TAU * j / (len(row) - 1)) * sin(pi * i / (len(sole_rows) - 1))
            row[j] = (x + (xx - x) * (1 + wave), 37 + (d - 37) * (1 + wave), y)
    grid_mesh("Geriffelte Gummisohle", sole_rows, sole_white, shoes)
    piece("Profil unter dem Schuh", [(1393, x, 35 + shift, 58, 109), (1399, x, 34 + shift, 55, 106)],
          outsole, shoes, 0.69, steps=3)


scalp = []
for t in np.linspace(0, 1, 31):
    row = []
    for a in np.linspace(0, TAU, 65):
        frontness = cos(a)
        end = np.interp(frontness, [-1, -0.5, 0, 0.5, 0.85, 1],
                        [392, 381, 344, 303, 265, 229])
        wave = 2 * sin(9 * a + 7 * t) + 1.6 * cos(15 * a - 6 * t)
        size = 2 + (120 + wave) * sin(t * pi / 2)
        row.append((size * sin(a), -1 + size * 0.92 * cos(a), 197 + (end - 197) * t ** 1.58))
    scalp.append(row)
grid_mesh("Kopfhaut und Haaransatz", scalp, hair_base, locks)


def dread_material(seed, bleached):
    u, v = np.meshgrid(np.linspace(0, TAU, 208), np.linspace(0, 1, 348))
    wave = (0.31 * np.sin(5 * u + 21 * v + seed) + 0.21 * np.sin(8 * u - 47 * v + seed)
            + 0.11 * np.sin(24 * u + 120 * v) + 0.09 * np.sin(49 * u + 47 * v))
    mottling = 0.32 * np.sin(3 * u + 26 * v) * np.sin(3 * u - 11 * v + seed)
    soft_ridges = 0.19 * np.sin(2 * u - 10 * v + seed)
    charcoal = mix(rgb(19, 18, 21), rgb(44, 42, 47), np.clip(0.32 + wave + soft_ridges, 0, 1))
    if bleached:
        threshold = 0.24 + 0.13 * sin(seed) + 0.19 * np.sin(u + seed) + 0.09 * wave
        bleach = smooth(threshold, threshold + 0.19, v + 0.12 * mottling)
        patches = smooth(0.36, 0.65, wave + mottling + 0.20 * np.sin(3 * u + 29 * v))
        bleach *= 1 - 0.69 * patches * (1 - smooth(0.81, 0.98, v))
        sand = mix(rgb(119, 91, 69), rgb(219, 197, 169), np.clip(0.61 + wave + mottling, 0, 1))
        charcoal = mix(charcoal, sand, bleach)
    label = "Beige aufgehellt" if bleached else "Dunkel"
    return image_material(f"Dreads · {label} {seed + 1}", charcoal, 0.79)


dark_locks = [dread_material(i, False) for i in range(4)]
light_locks = [dread_material(i, True) for i in range(4)]


def objects_bvh(objects):
    verts, polys = [], []
    for obj in objects:
        mesh = obj.data
        mesh.calc_loop_triangles()
        offset = len(verts)
        verts.extend(obj.matrix_world @ vertex.co for vertex in mesh.vertices)
        polys.extend(tuple(offset + j for j in tri.vertices) for tri in mesh.loop_triangles)
    return BVHTree.FromPolygons(verts, polys, all_triangles=True)


def lock(name, points, radius, shade, seed):
    profile = np.interp(np.linspace(0, 1, len(points)), [0, 0.18, 0.6, 0.84, 1],
                        [0.46, 1.04, 1, 0.86, 0.28]) * radius
    return sweep(name, points, profile, shade, locks, sides=13, steps=39, twist=seed, coarse=0.11)


# Keep the face framing, then turn the tips inward under the padded collar.
front_paths = [
    ([(8, 79, 206), (30, 98, 225), (49, 99, 265), (64, 106, 307),
      (73, 107, 355), (77, 113, 389), (83, 113, 425), (92, 95, 460)], 13),
    ([(21, 75, 205), (43, 92, 218), (63, 99, 254), (80, 104, 300),
      (91, 107, 352), (98, 115, 390), (105, 105, 433), (107, 89, 477)], 15),
    ([(32, 61, 203), (58, 79, 219), (84, 94, 258), (96, 102, 311),
      (105, 108, 360), (112, 114, 391), (117, 98, 430), (115, 72, 472)], 18),
    ([(45, 39, 205), (73, 61, 225), (103, 77, 265), (116, 93, 309),
      (127, 99, 362), (132, 93, 409), (120, 68, 461)], 20),
    ([(56, 12, 215), (90, 39, 232), (118, 55, 270), (131, 63, 324),
      (142, 63, 370), (137, 53, 420), (124, 39, 470)], 18),
    ([(55, -16, 216), (99, 11, 233), (128, 20, 263), (140, 20, 324),
      (146, 19, 379), (133, 17, 419), (118, 8, 465)], 17),
]

front_dreads, rear_dreads = [], []
rng = random.Random(41301)
for sign in (-1, 1):
    for i, (path, radius) in enumerate(front_paths):
        coords = []
        for j, (x, d, y) in enumerate(path):
            amount = j / (len(path) - 1)
            coords.append((sign * (x * (0.95 if i >= 3 else 1) + rng.uniform(-5, 5) * amount),
                           d + rng.uniform(-5, 5) * amount, y + amount * rng.uniform(-15, 17)))
        light = i in ({1, 5} if sign == -1 else {0, 4})
        shade = (light_locks if light else dark_locks)[(i + (sign > 0)) % 4]
        front_dreads.append(lock(f"Dread vorne {'L' if sign == 1 else 'R'} {i + 1:02d}",
                                 coords, radius, shade, i * 1.7 + sign))

for i, a in enumerate(np.linspace(1.55, TAU - 1.55, 18)):
    y_end = rng.uniform(418, 487)
    rad = rng.uniform(15.0, 20.5)
    points = []
    for j, (radius, y) in enumerate([(48, 206), (87, 223), (116, 252), (130, 292),
                                     (130, 337), (121, 386), (106, y_end)]):
        angle = a + 0.025 * sin(i * 7 + j * 0.75) + (j / 6) * rng.uniform(-0.06, 0.06)
        points.append((radius * 0.94 * sin(angle), radius * 0.97 * cos(angle), y + rng.uniform(-6, 6)))
    shade = (light_locks if i in (1, 2, 4, 13, 15, 16) else dark_locks)[i % 4]
    rear_dreads.append(lock(f"Dread hinten {i + 1:02d}", points, rad, shade, 2.5 * i))

front_contacts = len(objects_bvh(front_dreads).overlap(objects_bvh(collars)))
rear_contacts = len(objects_bvh(rear_dreads).overlap(objects_bvh([hood])))
print(f"Dreads im Stoff: {front_contacts} Dreieckskontakte am Kragen, {rear_contacts} an der Kapuze", flush=True)


# Stylized solid surfaces for the handheld prop.
def prop_point(cross, length, depth):
    return (220 + 0.98 * cross + 0.21 * length,
            114 + depth - 0.075 * length,
            801 - 0.21 * cross + 0.978 * length)


def prop_finish(name, color, roughness, metal, texture_size):
    finish = material("Requisite · " + name, color, roughness, metallic=metal)
    nodes = finish.node_tree.nodes
    links = finish.node_tree.links
    shader = nodes.get("Principled BSDF")
    grain = nodes.new("ShaderNodeTexNoise")
    grain.inputs["Scale"].default_value = texture_size
    grain.inputs["Detail"].default_value = 2.2
    variation = nodes.new("ShaderNodeMapRange")
    variation.inputs["To Min"].default_value = roughness - 0.08
    variation.inputs["To Max"].default_value = roughness + 0.10
    links.new(grain.outputs["Fac"], variation.inputs["Value"])
    links.new(variation.outputs["Result"], shader.inputs["Roughness"])
    bump = nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.15
    bump.inputs["Distance"].default_value = 0.00065
    links.new(grain.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], shader.inputs["Normal"])
    return finish


prop_shell = prop_finish("Schwarzstahl", (0.021, 0.022, 0.025), 0.41, 0.70, 112)
prop_trim = prop_finish("Polierte Kanten", (0.039, 0.041, 0.044), 0.34, 0.77, 128)
prop_grip = prop_finish("Gummierte Oberfläche", (0.014, 0.013, 0.014), 0.75, 0.05, 70)
prop_inlay = prop_finish("Dunkles Flächenrelief", (0.013, 0.014, 0.017), 0.48, 0.52, 92)

beveled_profile("Langer Korpus der Requisite", [
    (-15, 1), (9, 1), (17, 8), (21, 23), (19, 81), (24, 101), (23, 156),
    (20, 182), (15, 203), (7, 214), (-10, 214), (-18, 199), (-21, 176),
    (-18, 112), (-24, 91), (-20, 24),
], (-16, 17), prop_point, prop_shell, accessories, 4.5)
for face in (-1, 1):
    beveled_profile("Seitliches Flächenrelief", [
        (-13, 19), (6, 18), (12, 34), (11, 138), (7, 178), (-8, 184), (-15, 168), (-16, 45),
    ], (15.6 * face, 18.2 * face), prop_point, prop_inlay, accessories, 2.0)
    beveled_profile("Lichtkante der Seitenfläche", [
        (-13, 33), (-10, 22), (-6, 23), (-9, 105), (-6, 167), (-10, 174), (-12, 157),
    ], (17.3 * face, 19.8 * face), prop_point, prop_trim, accessories, 1.3)
    for length in (42, 53, 64, 75):
        beveled_profile("Kurze Ziernut",
                        [(2, length), (11, length + 2), (11, length + 5), (2, length + 4)],
                        (17.7 * face, 19.4 * face), prop_point, prop_shell, accessories, 0.65)

beveled_profile("Kontur an der Oberkante", [
    (-14, 4), (-1, 1), (9, 4), (9, 17), (-13, 20),
], (-17, 18), prop_point, prop_trim, accessories, 2.1)
beveled_profile("Griff der Requisite", [
    (12, 60), (26, 62), (49, 79), (58, 93), (57, 104), (46, 117),
    (38, 121), (19, 110), (12, 96), (10, 81),
], (-12, 13), prop_point, prop_grip, accessories, 5.2)
beveled_profile("Übergang zur Ziertrommel", [(10, 136), (44, 138), (51, 172), (16, 181)],
                (-12, 13), prop_point, prop_shell, accessories, 3.6)

sweep("Runde Ziertrommel", [prop_point(49, 160, depth) for depth in (-25, -20, -12, 16, 23, 26)],
      [25, 30, 33, 33, 30, 25], prop_shell, accessories, sides=36, steps=24, coarse=0.021)
for face in (-1, 1):
    sweep("Kante der Trommelabdeckung", [prop_point(49, 160, face * depth) for depth in (22, 24, 27, 28)],
          [25, 27, 26, 23], prop_trim, accessories, sides=36, steps=12)
    sweep("Dunkle Trommelabdeckung", [prop_point(49, 160, face * depth) for depth in (26, 28, 31)],
          [24, 23, 20], prop_inlay, accessories, sides=32, steps=10)
sweep("Schmale Spitze der Requisite",
      [prop_point(0, length, 0) for length in (193, 208, 215, 229, 288, 300, 309)],
      [12, 12, 11, 9.4, 9.4, 9.3, 8.6], prop_shell, accessories, sides=28, steps=27)
sweep("Abgerundete Endkappe", [prop_point(0, length, 0) for length in (300, 303, 309, 311)],
      [9.2, 11.7, 11.7, 10.0], prop_trim, accessories, sides=28, steps=10)
sweep("Dunkler Abschluss", [prop_point(0, length, 0) for length in (310, 312)],
      [8.2, 8.0], prop_inlay, accessories, sides=28, steps=4)


def aim(obj, point):
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def camera(name, pos, focus, scale):
    data = bpy.data.cameras.new(name)
    data.type, data.ortho_scale = "ORTHO", scale
    obj = bpy.data.objects.new(name, data)
    obj.location = pos
    studio.objects.link(obj)
    aim(obj, focus)
    return obj


def light(name, loc, power_watts, size, color):
    data = bpy.data.lights.new(name, type="AREA")
    data.energy, data.shape, data.size, data.color = power_watts, "DISK", size, color
    obj = bpy.data.objects.new(name, data)
    obj.location = loc
    studio.objects.link(obj)
    aim(obj, (0, 0, 1.17))


studio_world = bpy.data.worlds.new("Neutrales Studiolicht")
studio_world.use_nodes = True
studio_world.node_tree.nodes.get("Background").inputs[0].default_value = (0.43, 0.45, 0.49, 1)
studio_world.node_tree.nodes.get("Background").inputs[1].default_value = 0.65
scene.world = studio_world
floor_mat = material("Studioboden", (0.32, 0.345, 0.38), 0.85)
floor = mesh_object("Studioboden", [(-200, -200, -0.004), (200, -200, -0.004),
                                   (200, 200, -0.004), (-200, 200, -0.004)], [(0, 1, 2, 3)],
                    floor_mat, studio, flat=True)
light("Weiches Hauptlicht", (-3.5, -4.6, 5.4), 440, 4.0, (1.0, 0.96, 0.93))
light("Aufhellung", (3.8, -2.7, 2.8), 260, 3.4, (0.89, 0.94, 1))
light("Lichtkante", (1.7, 3.8, 4.0), 510, 3.0, (0.95, 0.97, 1))
hero = camera("Dreiviertel", (2.9, -7.2, 1.55), (0, 0, 1.01), 2.2)
front_cam = camera("Vorne", (0, -7, 1.145), (0, 0, 1.01), 2.23)
back_cam = camera("Hinten", (0.7, 7.2, 1.55), (0, 0, 0.995), 2.25)
side_cam = camera("Profil", (7.3, 0, 1.14), (0, 0, 1.01), 2.22)
detail_cam = camera("Gürtel und Accessoire", (1.65, -6.20, 1.12), (0.12, -0.04, 0.79), 1.06)
scene.camera = hero
scene.render.engine = "CYCLES"
scene.cycles.samples = 24
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 5
scene.render.resolution_x = 570
scene.render.resolution_y = 760
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Medium High Contrast"
scene.view_settings.exposure = 0.30

bpy.ops.object.select_all(action="DESELECT")
bpy.context.view_layer.objects.active = None
for obj in studio.objects:
    obj.hide_set(True)
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type != "VIEW_3D":
            continue
        space = area.spaces.active
        space.overlay.show_overlays = False
        space.region_3d.view_location = (0, 0, 1.01)
        space.region_3d.view_distance = 3.30
        space.region_3d.view_rotation = hero.rotation_euler.to_quaternion()
        space.region_3d.view_perspective = "ORTHO"
        space.shading.type = "MATERIAL"

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
if "--draft" in args:
    scene.render.resolution_percentage = 68
    scene.cycles.samples = 14
    for cam, label in [(hero, "entwurf"), (front_cam, "entwurf-vorne"), (back_cam, "entwurf-hinten")]:
        scene.camera = cam
        scene.render.filepath = str(ROOT / "blender" / f"{label}.png")
        bpy.ops.render.render(write_still=True)
else:
    bpy.ops.wm.save_as_mainfile(filepath=str(ROOT / "Jiggo.blend"), compress=True)
    if "--render" in args:
        for cam, label in [(front_cam, "vorne"), (hero, "dreiviertel"), (side_cam, "profil"), (back_cam, "hinten")]:
            scene.camera = cam
            scene.render.filepath = str(ROOT / "blender" / f"{label}.png")
            bpy.ops.render.render(write_still=True)
        scene.camera = detail_cam
        scene.render.resolution_x = 740
        scene.render.resolution_y = 555
        scene.render.filepath = str(ROOT / "blender" / "details.png")
        bpy.ops.render.render(write_still=True)
