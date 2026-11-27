import bpy
import bmesh
import math
import os
import sys
import numpy as np
from mathutils import Vector, Euler, Matrix

# Try PIL for fast 2K texture rasterization + GIF creation
try:
    from PIL import Image, ImageFilter
    HAS_PIL = True
except ImportError:
    HAS_PIL = False

OUT_DIR = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/Modelos_3D/Capivara_3D"
SRC_FBX = os.path.expanduser("~/Downloads/Capybara.fbx")
os.makedirs(OUT_DIR, exist_ok=True)


def clear_scene():
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete(use_global=False)
    for block in (bpy.data.meshes, bpy.data.armatures, bpy.data.materials, bpy.data.actions, bpy.data.images, bpy.data.cameras, bpy.data.lights):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


def detect_eye_centers(coords, norms):
    """Find exact sculpted eye bump centers on the front of the head (Z in [2.35, 3.05], X > 0.15, Y < -0.6)."""
    mask = (coords[:, 2] > 2.40) & (coords[:, 2] < 2.98) & (coords[:, 0] > 0.16) & (coords[:, 0] < 0.62) & (coords[:, 1] < -0.85)
    sub_c = coords[mask]
    sub_n = norms[mask]
    if len(sub_c) == 0:
        return np.array([0.34, -1.35, 2.68])
    # Eye center points strongly forward (-Y)
    weights = np.clip(-sub_n[:, 1], 0.05, 1.0) ** 3
    # Also prefer local protrusion (most negative Y for its Z/X neighborhood)
    protrusion = np.clip((-sub_c[:, 1] - 0.9) / 0.6, 0.1, 1.5) ** 2
    w = weights * protrusion
    eye_l = (sub_c * w[:, None]).sum(axis=0) / w.sum()
    print("Detected sculpted Left Eye center (raw coords):", eye_l.round(3))
    return eye_l


def generate_capybara_albedo_2k(mesh, eye_l_raw, out_png):
    """
    Rasterizes exact 3D mesh coordinates (in raw LouPoly space) onto the UVMap
    so fur gradients, dark snout, nostrils, cute eyes, eyebrows, ears, belly, and paws
    land with zero distortion on the exact 3D sculpted anatomy!
    """
    W = H = 1024
    pos_buf = np.zeros((H, W, 3), dtype=np.float32)
    nrm_buf = np.zeros((H, W, 3), dtype=np.float32)
    cov_buf = np.zeros((H, W), dtype=bool)

    mesh.calc_loop_triangles()
    uv_layer = mesh.uv_layers.active.data
    verts = mesh.vertices

    # Rasterize all UV triangles into (H, W)
    for tri in mesh.loop_triangles:
        l0, l1, l2 = tri.loops
        uv0 = uv_layer[l0].uv
        uv1 = uv_layer[l1].uv
        uv2 = uv_layer[l2].uv

        p0 = np.array(verts[tri.vertices[0]].co[:], dtype=np.float32)
        p1 = np.array(verts[tri.vertices[1]].co[:], dtype=np.float32)
        p2 = np.array(verts[tri.vertices[2]].co[:], dtype=np.float32)

        n0 = np.array(verts[tri.vertices[0]].normal[:], dtype=np.float32)
        n1 = np.array(verts[tri.vertices[1]].normal[:], dtype=np.float32)
        n2 = np.array(verts[tri.vertices[2]].normal[:], dtype=np.float32)

        # Pixel coordinates (v=0 is bottom in Blender UV, flip Y for image top-down)
        x0, y0 = uv0.x * (W - 1), (1.0 - uv0.y) * (H - 1)
        x1, y1 = uv1.x * (W - 1), (1.0 - uv1.y) * (H - 1)
        x2, y2 = uv2.x * (W - 1), (1.0 - uv2.y) * (H - 1)

        xmin = max(0, int(math.floor(min(x0, x1, x2))) - 1)
        xmax = min(W - 1, int(math.ceil(max(x0, x1, x2))) + 1)
        ymin = max(0, int(math.floor(min(y0, y1, y2))) - 1)
        ymax = min(H - 1, int(math.ceil(max(y0, y1, y2))) + 1)
        if xmin > xmax or ymin > ymax:
            continue

        denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(denom) < 1e-8:
            continue

        xs = np.arange(xmin, xmax + 1, dtype=np.float32)
        ys = np.arange(ymin, ymax + 1, dtype=np.float32)
        gx, gy = np.meshgrid(xs, ys)

        w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / denom
        w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / denom
        w2 = 1.0 - w0 - w1

        inside = (w0 >= -0.02) & (w1 >= -0.02) & (w2 >= -0.02)
        if not np.any(inside):
            continue

        cw0 = np.clip(w0[inside], 0.0, 1.0)
        cw1 = np.clip(w1[inside], 0.0, 1.0)
        cw2 = np.clip(w2[inside], 0.0, 1.0)
        s = cw0 + cw1 + cw2 + 1e-8
        cw0, cw1, cw2 = cw0 / s, cw1 / s, cw2 / s

        iy = gy[inside].astype(np.int32)
        ix = gx[inside].astype(np.int32)
        pos_buf[iy, ix] = cw0[:, None] * p0 + cw1[:, None] * p1 + cw2[:, None] * p2
        nrm_buf[iy, ix] = cw0[:, None] * n0 + cw1[:, None] * n1 + cw2[:, None] * n2
        cov_buf[iy, ix] = True

    # Shade every covered pixel in 3D space matching the CGTrader capybara reference!
    rgb = np.zeros((H, W, 3), dtype=np.float32)
    # Default warm golden-brown fur background (prevents dark seam bleeding!)
    base_fur = np.array([0.58, 0.35, 0.19], dtype=np.float32)
    rgb[:, :] = base_fur

    x = pos_buf[:, :, 0]
    y = pos_buf[:, :, 1]
    z = pos_buf[:, :, 2]
    nx = nrm_buf[:, :, 0]
    ny = nrm_buf[:, :, 1]
    nz = nrm_buf[:, :, 2]
    ax = np.abs(x)

    # 1. Fine micro-hair fur grain (no low-frequency wavy stripes!)
    rng_hash = np.sin(x * 317.3 + z * 113.7 + y * 241.9) * 43758.5453
    fine_grain = rng_hash - np.floor(rng_hash)
    hair_strands = np.sin(x * 190.0 + np.sin(z * 32.0) * 1.4 + y * 140.0) * 0.5 + 0.5
    fur_var = 0.93 + 0.11 * (0.55 * hair_strands + 0.45 * fine_grain)

    col = base_fur[None, None, :] * fur_var[:, :, None]

    # 2. Lighter warm golden belly & chest patch (front -Y, central X, Z in [-2.0, +0.9])
    belly_mask = np.exp(-((ax / 0.95) ** 2.2)) * np.exp(-(((z + 0.65) / 1.45) ** 2.0)) * np.clip((-ny + 0.2) / 0.9, 0.0, 1.0)
    belly_mask *= np.clip((-y + 0.6) / 1.4, 0.0, 1.0)
    belly_col = np.array([0.71, 0.47, 0.28], dtype=np.float32)
    col = col * (1.0 - 0.55 * belly_mask[:, :, None]) + belly_col * (0.55 * belly_mask[:, :, None])

    # 3. Slightly richer reddish-brown back & dorsal mane (+Y ridge)
    mane_mask = np.exp(-((ax / 0.26) ** 2.0)) * np.clip((y - 0.75) / 0.7, 0.0, 1.0) * np.clip((z + 1.8) / 1.2, 0.0, 1.0)
    mane_col = np.array([0.33, 0.18, 0.09], dtype=np.float32)
    col = col * (1.0 - 0.78 * mane_mask[:, :, None]) + mane_col * (0.78 * mane_mask[:, :, None])

    # 4. Cute dark greyish-brown capybara snout / nose pad covering the front muzzle (matching CGTrader preview!)
    snout_dist = np.sqrt((x / 0.56) ** 2 + ((y - (-2.12)) / 0.62) ** 2 + ((z - 2.00) / 0.52) ** 2)
    snout_mask = np.clip(1.22 - snout_dist, 0.0, 1.0) ** 1.5
    snout_col = np.array([0.21, 0.15, 0.13], dtype=np.float32)
    col = col * (1.0 - 0.92 * snout_mask[:, :, None]) + snout_col * (0.92 * snout_mask[:, :, None])

    # Nostrils on snout
    nostril_d = np.sqrt(((ax - 0.22) / 0.085) ** 2 + ((y - (-2.12)) / 0.18) ** 2 + ((z - 2.08) / 0.080) ** 2)
    nostril_mask = np.clip(1.15 - nostril_d, 0.0, 1.0) ** 1.8
    col = col * (1.0 - 0.88 * nostril_mask[:, :, None]) + np.array([0.06, 0.04, 0.03])[None, None, :] * (0.88 * nostril_mask[:, :, None])

    # Cute subtle philtrum + friendly smile curve under snout
    philtrum = np.exp(-((ax / 0.035) ** 2)) * np.clip(1.0 - np.abs(z - 1.70) / 0.22, 0.0, 1.0) * np.clip((-y - 1.50) / 0.28, 0.0, 1.0)
    smile_curve_z = 1.46 + 0.36 * (ax ** 2)
    smile = np.exp(-(((z - smile_curve_z) / 0.042) ** 2)) * np.clip(1.0 - ax / 0.44, 0.0, 1.0) * np.clip((-y - 1.42) / 0.28, 0.0, 1.0)
    mouth_mask = np.clip(philtrum + smile, 0.0, 1.0)
    col = col * (1.0 - 0.75 * mouth_mask[:, :, None]) + np.array([0.14, 0.08, 0.06])[None, None, :] * (0.75 * mouth_mask[:, :, None])

    # Lower lip warm pinkish-brown tint inside sculpted mouth hollow
    lip_d = np.sqrt((x / 0.32) ** 2 + ((y - (-1.75)) / 0.35) ** 2 + ((z - 1.36) / 0.15) ** 2)
    lip_mask = np.clip(1.05 - lip_d, 0.0, 1.0) ** 1.8
    col = col * (1.0 - 0.45 * lip_mask[:, :, None]) + np.array([0.42, 0.23, 0.18])[None, None, :] * (0.45 * lip_mask[:, :, None])

    # 5. Dark brown ears (outer tips + warm dark inner ear hollow at Z > 3.08, |X| > 0.48)
    ear_d = np.sqrt(((ax - 0.76) / 0.30) ** 2 + ((z - 3.38) / 0.28) ** 2 + ((y - 0.12) / 0.32) ** 2)
    ear_outer = np.clip(1.22 - ear_d, 0.0, 1.0) ** 1.5
    ear_inner = np.clip(1.05 - np.sqrt(((ax - 0.74) / 0.17) ** 2 + ((z - 3.35) / 0.17) ** 2), 0.0, 1.0) * np.clip(-ny, 0.0, 1.0)
    col = col * (1.0 - 0.85 * ear_outer[:, :, None]) + np.array([0.17, 0.09, 0.05])[None, None, :] * (0.85 * ear_outer[:, :, None])
    col = col * (1.0 - 0.55 * ear_inner[:, :, None]) + np.array([0.36, 0.20, 0.15])[None, None, :] * (0.55 * ear_inner[:, :, None])

    # Top hair tuft dark brown accent
    tuft_mask = np.clip((z - 3.38) / 0.18, 0.0, 1.0) * np.clip(1.0 - ax / 0.25, 0.0, 1.0)
    col = col * (1.0 - 0.78 * tuft_mask[:, :, None]) + np.array([0.18, 0.10, 0.05])[None, None, :] * (0.78 * tuft_mask[:, :, None])

    # 6. Warm, friendly Eyes matching CGTrader preview (larger warm iris, gentle upper eyelid, expressive eyebrows!)
    ex = max(float(eye_l_raw[0]), 0.355)
    ez = float(eye_l_raw[2]) + 0.04
    front_face = np.clip((-y - 0.65) / 0.45, 0.0, 1.0)

    ed_x = (ax - ex) / 0.135
    ed_z = (z - ez) / 0.155
    er = np.sqrt(ed_x ** 2 + ed_z ** 2)

    lash_mask = np.clip((1.14 - er) / 0.16, 0.0, 1.0) * front_face
    sclera_mask = np.clip((0.96 - er) / 0.13, 0.0, 1.0) * front_face

    # Larger warm brown iris so she looks cute & friendly (no startled white ring at top/bottom!)
    iris_x = (ax - (ex - 0.015)) / 0.106
    iris_z = (z - (ez + 0.004)) / 0.132
    ir = np.sqrt(iris_x ** 2 + iris_z ** 2)
    iris_mask = np.clip((1.0 - ir) / 0.14, 0.0, 1.0) * sclera_mask
    pupil_mask = np.clip((0.62 - ir) / 0.14, 0.0, 1.0) * iris_mask

    # Gentle upper eyelid fold so top of eye looks friendly & relaxed
    upper_lid = np.clip((z - (ez + 0.088)) / 0.032, 0.0, 1.0) * sclera_mask

    # Catchlight sparkle
    hl_l = np.sqrt(((x - (ex - 0.030)) / 0.028) ** 2 + ((z - (ez + 0.038)) / 0.032) ** 2)
    hl_r = np.sqrt(((x - (-ex - 0.030)) / 0.028) ** 2 + ((z - (ez + 0.038)) / 0.032) ** 2)
    hl_mask = (np.clip(1.0 - np.minimum(hl_l, hl_r), 0.0, 1.0) ** 1.3) * sclera_mask * (1.0 - upper_lid)

    col = col * (1.0 - 0.90 * lash_mask[:, :, None]) + np.array([0.10, 0.05, 0.03])[None, None, :] * (0.90 * lash_mask[:, :, None])
    col = col * (1.0 - 0.94 * sclera_mask[:, :, None]) + np.array([0.95, 0.93, 0.90])[None, None, :] * (0.94 * sclera_mask[:, :, None])
    col = col * (1.0 - 0.96 * iris_mask[:, :, None]) + np.array([0.22, 0.11, 0.05])[None, None, :] * (0.96 * iris_mask[:, :, None])
    col = col * (1.0 - 0.97 * pupil_mask[:, :, None]) + np.array([0.03, 0.02, 0.02])[None, None, :] * (0.97 * pupil_mask[:, :, None])
    col = col * (1.0 - 0.88 * upper_lid[:, :, None]) + np.array([0.28, 0.15, 0.08])[None, None, :] * (0.88 * upper_lid[:, :, None])
    col = col * (1.0 - 0.96 * hl_mask[:, :, None]) + np.array([1.00, 1.00, 1.00])[None, None, :] * (0.96 * hl_mask[:, :, None])

    # Expressive arched dark eyebrows above eyes
    brow_z_center = ez + 0.25 - 0.40 * ((ax - ex) ** 2)
    brow_d = np.sqrt(((ax - (ex + 0.01)) / 0.16) ** 2 + ((z - brow_z_center) / 0.048) ** 2)
    brow_mask = (np.clip(1.08 - brow_d, 0.0, 1.0) ** 1.5) * front_face
    col = col * (1.0 - 0.88 * brow_mask[:, :, None]) + np.array([0.13, 0.06, 0.03])[None, None, :] * (0.88 * brow_mask[:, :, None])

    # 7. Darker brown paws (hands at |X| > 2.85 and feet toes at Z < -3.38)
    hand_tip = np.clip((ax - 2.75) / 0.48, 0.0, 1.0)
    foot_tip = np.clip((-3.30 - z) / 0.26, 0.0, 1.0) * np.clip((-y + 0.25) / 0.7, 0.0, 1.0)
    paw_mask = np.clip(np.maximum(hand_tip, foot_tip), 0.0, 1.0)
    col = col * (1.0 - 0.68 * paw_mask[:, :, None]) + np.array([0.23, 0.13, 0.08])[None, None, :] * (0.68 * paw_mask[:, :, None])

    rgb[cov_buf] = np.clip(col[cov_buf], 0.0, 1.0)

    # Dilate covered UV islands by 8 pixels so mipmaps/seams never bleed background
    mask_curr = cov_buf.copy()
    for _ in range(8):
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (-1, 1), (1, -1), (1, 1)):
            shifted_m = np.roll(np.roll(mask_curr, dy, axis=0), dx, axis=1)
            shifted_c = np.roll(np.roll(rgb, dy, axis=0), dx, axis=1)
            fill = (~mask_curr) & shifted_m
            rgb[fill] = shifted_c[fill]
            mask_curr |= fill

    img_u8 = (np.clip(rgb, 0.0, 1.0) * 255.0).astype(np.uint8)
    if HAS_PIL:
        im = Image.fromarray(img_u8, mode='RGB').resize((2048, 2048), Image.Resampling.BILINEAR)
        im.save(out_png)
    else:
        # Save via Blender Image API
        bimg = bpy.data.images.new("CapyAlbedoTmp", width=W, height=H)
        rgba = np.ones((H, W, 4), dtype=np.float32)
        rgba[:, :, :3] = np.flipud(rgb)
        bimg.pixels = rgba.ravel().tolist()
        bimg.filepath_raw = out_png
        bimg.file_format = 'PNG'
        bimg.save()
        bpy.data.images.remove(bimg)
    print("Saved 2K Capybara Albedo texture:", out_png)


def apply_material(obj, tex_path):
    mat = bpy.data.materials.new("Mat_Capivara_Pelagem")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    tex = nt.nodes.new("ShaderNodeTexImage")
    img = bpy.data.images.load(tex_path)
    tex.image = img

    bsdf.inputs["Roughness"].default_value = 0.82
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.28
    if "Sheen Weight" in bsdf.inputs:
        bsdf.inputs["Sheen Weight"].default_value = 0.35

    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    obj.data.materials.clear()
    obj.data.materials.append(mat)


def build_armature(scale_f, z_shift):
    """
    Creates a clean symmetric bipedal Armature matching LouPoly's exact anatomy.
    Facing -Y (Blender standard Front), +X = Left (.L), -X = Right (.R).
    """
    def P(x, y, z):
        return Vector((x * scale_f, y * scale_f, (z + z_shift) * scale_f))

    arm_data = bpy.data.armatures.new("Capivara_Rig_Data")
    arm_obj = bpy.data.objects.new("Capivara_Armature", arm_data)
    bpy.context.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode='EDIT')
    eb = arm_data.edit_bones

    def add_bone(name, head, tail, parent=None, connect=False, deform=True, roll=0.0):
        b = eb.new(name)
        b.head = head
        b.tail = tail
        b.use_deform = deform
        b.roll = roll
        if parent is not None:
            b.parent = eb[parent]
            b.use_connect = connect
        return b

    # Root & Spine
    add_bone("Root", P(0.0, 0.0, -3.599), P(0.0, 0.8, -3.599), deform=False)
    add_bone("Hips", P(0.0, 0.38, -1.65), P(0.0, 0.42, -0.75), parent="Root", connect=False)
    add_bone("Spine", P(0.0, 0.42, -0.75), P(0.0, 0.40, 0.25), parent="Hips", connect=True)
    add_bone("Chest", P(0.0, 0.40, 0.25), P(0.0, 0.25, 1.15), parent="Spine", connect=True)
    add_bone("Neck", P(0.0, 0.25, 1.15), P(0.0, 0.08, 1.68), parent="Chest", connect=True)
    add_bone("Head", P(0.0, 0.08, 1.68), P(0.0, -0.05, 3.32), parent="Neck", connect=True)

    # Symmetric Limbs & Ears (.L = +X, .R = -X)
    for side, sgn in (("L", 1.0), ("R", -1.0)):
        # Cute floppy ears
        add_bone(f"Ear.{side}", P(0.58 * sgn, 0.12, 3.16), P(0.86 * sgn, 0.10, 3.55), parent="Head", connect=False)

        # Arms (T-pose along X)
        add_bone(f"Shoulder.{side}", P(0.52 * sgn, 0.48, 0.67), P(1.08 * sgn, 0.55, 0.67), parent="Chest", connect=False, roll=0.0)
        add_bone(f"UpperArm.{side}", P(1.08 * sgn, 0.55, 0.67), P(1.95 * sgn, 0.58, 0.66), parent=f"Shoulder.{side}", connect=True, roll=0.0)
        add_bone(f"Forearm.{side}", P(1.95 * sgn, 0.58, 0.66), P(2.68 * sgn, 0.58, 0.64), parent=f"UpperArm.{side}", connect=True, roll=0.0)
        add_bone(f"Hand.{side}", P(2.68 * sgn, 0.58, 0.64), P(3.26 * sgn, 0.57, 0.61), parent=f"Forearm.{side}", connect=True, roll=0.0)

        # Legs & Feet (standing upright — hip joint placed right at leg-pelvis emergence Z=-1.92)
        add_bone(f"Thigh.{side}", P(0.68 * sgn, 0.38, -1.92), P(0.66 * sgn, 0.30, -2.62), parent="Hips", connect=False, roll=0.0)
        add_bone(f"Shin.{side}", P(0.66 * sgn, 0.30, -2.62), P(0.68 * sgn, 0.36, -3.28), parent=f"Thigh.{side}", connect=True, roll=0.0)
        add_bone(f"Foot.{side}", P(0.68 * sgn, 0.36, -3.28), P(0.76 * sgn, -0.18, -3.52), parent=f"Shin.{side}", connect=True, roll=0.0)
        add_bone(f"Toe.{side}", P(0.76 * sgn, -0.18, -3.52), P(0.80 * sgn, -0.54, -3.56), parent=f"Foot.{side}", connect=True, roll=0.0)

    bpy.ops.object.mode_set(mode='OBJECT')
    arm_data.display_type = 'OCTAHEDRAL'
    arm_obj.show_in_front = False
    return arm_obj


def point_to_segment_dist(pts, a, b):
    ab = b - a
    ab_len2 = float(np.dot(ab, ab)) + 1e-10
    t = np.clip(np.dot(pts - a[None, :], ab) / ab_len2, 0.0, 1.0)
    proj = a[None, :] + t[:, None] * ab[None, :]
    return np.linalg.norm(pts - proj, axis=1)


def bind_and_refine_weights(mesh_obj, arm_obj, scale_f, z_shift):
    """
    Applies Blender Automatic Weights + anatomical zone refinement so:
    1) Every island (including dorsal mane islands) has 100% clean weights.
    2) Dropping arms from T-pose never pinches or collapses the round belly/ribcage!
    3) Legs separate cleanly left vs right without cross-thigh pulling.
    """
    bpy.ops.object.select_all(action='DESELECT')
    mesh_obj.select_set(True)
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.parent_set(type='ARMATURE_AUTO')

    # Check if any vertices received zero weight (e.g. disconnected dorsal mane islands)
    deform_bones = [b for b in arm_obj.data.bones if b.use_deform]
    bone_names = [b.name for b in deform_bones]
    vgroups = {name: mesh_obj.vertex_groups.get(name) or mesh_obj.vertex_groups.new(name=name) for name in bone_names}

    m = mesh_obj.data
    n_verts = len(m.vertices)
    coords = np.array([v.co[:] for v in m.vertices], dtype=np.float64)
    # Raw coords for easy anatomical zoning
    raw_x = coords[:, 0] / scale_f
    raw_y = coords[:, 1] / scale_f
    raw_z = coords[:, 2] / scale_f - z_shift

    W = np.zeros((n_verts, len(bone_names)), dtype=np.float64)
    b_idx = {name: i for i, name in enumerate(bone_names)}

    for vi, v in enumerate(m.vertices):
        for g in v.groups:
            gname = mesh_obj.vertex_groups[g.group].name
            if gname in b_idx:
                W[vi, b_idx[gname]] = g.weight

    row_sums = W.sum(axis=1)
    unweighted = row_sums < 1e-4
    print(f"Auto-weight check: {n_verts - int(unweighted.sum())}/{n_verts} weighted vertices.")

    # Compute smooth capsule fallback weights for any unweighted vertices (or entire mesh blend)
    if np.any(unweighted):
        pts_u = coords[unweighted]
        W_fb = np.zeros((pts_u.shape[0], len(bone_names)), dtype=np.float64)
        for bi, b in enumerate(deform_bones):
            a = np.array(b.head_local[:], dtype=np.float64)
            bn = np.array(b.tail_local[:], dtype=np.float64)
            d = point_to_segment_dist(pts_u, a, bn)
            sigma = 0.125 if b.name in ("Hips", "Spine", "Chest") else 0.095
            W_fb[:, bi] = np.exp(-((d / sigma) ** 2.0))
        W[unweighted] = W_fb

    # Anatomical cleanups:
    # 1. Prevent UpperArm / Forearm / Hand from pulling lower belly/pelvis/head!
    torso_protect = np.clip((1.05 - np.abs(raw_x)) / 0.32, 0.0, 1.0)
    low_body = np.clip((0.10 - raw_z) / 0.38, 0.0, 1.0)
    arm_damp = (1.0 - 0.92 * torso_protect) * (1.0 - low_body)

    # Smooth fade for thigh weights into round belly (eliminates groin diagonal crease!)
    thigh_belly_fade = np.clip((-1.35 - raw_z) / 0.65, 0.0, 1.0)

    for side, sgn in (("L", 1.0), ("R", -1.0)):
        side_fade = np.clip((raw_x * sgn + 0.12) / 0.24, 0.0, 1.0)
        for arm_b in (f"UpperArm.{side}", f"Forearm.{side}", f"Hand.{side}"):
            idx = b_idx[arm_b]
            W[:, idx] *= arm_damp * side_fade
        W[:, b_idx[f"Shoulder.{side}"]] *= side_fade
        W[:, b_idx[f"Ear.{side}"]] *= side_fade

        # 2. Smoothly separate Left vs Right legs and fade Thigh into Hips on the belly!
        leg_side_fade = np.clip((raw_x * sgn - 0.02) / 0.22, 0.0, 1.0)
        above_hips = raw_z > -1.45
        W[:, b_idx[f"Thigh.{side}"]] *= leg_side_fade * thigh_belly_fade
        for leg_b in (f"Shin.{side}", f"Foot.{side}", f"Toe.{side}"):
            idx = b_idx[leg_b]
            W[:, idx] *= leg_side_fade
            W[above_hips, idx] = 0.0

    # 3. Smoothly transition Neck->Head so pitching Chest to +90 deg in Quadruped never pinches the chin or stretches the snout!
    head_ramp = np.clip((raw_z - 0.95) / 0.65, 0.0, 1.0)
    snout_front = np.clip((-raw_y - 0.55) / 0.55, 0.0, 1.0) * np.clip((raw_z - 0.85) / 0.45, 0.0, 1.0)
    head_dom = np.maximum(head_ramp, snout_front)
    for body_b in ("Hips", "Spine", "Chest", "Shoulder.L", "Shoulder.R", "UpperArm.L", "UpperArm.R"):
        W[:, b_idx[body_b]] *= (1.0 - head_dom)
    W[:, b_idx["Neck"]] *= (1.0 - 0.82 * head_dom)
    W[:, b_idx["Head"]] += 1.5 * (head_dom ** 1.5)

    # Re-normalize so every vertex sums to 1.0
    s = W.sum(axis=1, keepdims=True)
    zero_rows = (s[:, 0] < 1e-6)
    if np.any(zero_rows):
        W[zero_rows, b_idx["Chest"]] = 1.0
        s = W.sum(axis=1, keepdims=True)
    W /= s

    # Write refined weights back to vertex groups
    for name in bone_names:
        vg = vgroups[name]
        vg.remove(list(range(n_verts)))
    for vi in range(n_verts):
        nz = np.nonzero(W[vi] > 1e-4)[0]
        for bi in nz:
            vgroups[bone_names[bi]].add([vi], float(W[vi, bi]), 'REPLACE')

    # Smooth weights across topological edges for silky-smooth belly/hip deformation
    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.mode_set(mode='WEIGHT_PAINT')
    bpy.ops.object.vertex_group_smooth(group_select_mode='ALL', factor=0.55, repeat=6)
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)
    bpy.ops.object.mode_set(mode='OBJECT')


def set_pose_bone_axes_and_animate(arm_obj, scale_f):
    """
    Creates two polished Actions:
    1) 'Walk_Em_Pe' (32-frame seamless in-place upright walk cycle, active by default)
    2) 'Walk_Andando_Frente' (64-frame upright walk moving forward along -Y for video showcase)
    """
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode='POSE')
    pb = arm_obj.pose.bones

    for b in pb:
        b.rotation_mode = 'XYZ'

    # First verify rotation sign directions mathematically from bone axes in rest pose!
    # Let's compute world-to-bone local rotation matrices so our desired world-space rotations
    # (pitch around World X, roll around World Y, yaw around World Z) convert EXACTLY into
    # each pose bone's local basis — ZERO guesswork about bone roll!
    rest_mats = {b.name: b.bone.matrix_local.to_3x3() for b in pb}

    def world_delta_to_pose_euler(bone_name, rx_deg=0.0, ry_deg=0.0, rz_deg=0.0):
        """
        Converts a desired world-space rotation Euler(rx, ry, rz) [XYZ in radians]
        into the exact local PoseBone Euler for `bone_name`!
        In Blender, world_rot_delta R_w maps to local pose matrix M_local = B^-1 @ R_w @ B.
        """
        B = rest_mats[bone_name]
        R_w = Euler((math.radians(rx_deg), math.radians(ry_deg), math.radians(rz_deg)), 'XYZ').to_matrix()
        M_loc = B.inverted() @ R_w @ B
        return M_loc.to_euler('XYZ')

    def world_delta_to_pose_loc(bone_name, dx=0.0, dy=0.0, dz=0.0):
        B = rest_mats[bone_name]
        return B.inverted() @ Vector((dx, dy, dz))

    def bake_walk_action(action_name, total_frames, cycles=1, forward_speed_per_cycle=0.0):
        act = bpy.data.actions.new(name=action_name)
        act.use_fake_user = True
        if arm_obj.animation_data is None:
            arm_obj.animation_data_create()
        arm_obj.animation_data.action = act

        # Reset pose
        for b in pb:
            b.location = (0, 0, 0)
            b.rotation_euler = (0, 0, 0)
            b.scale = (1, 1, 1)

        frames_per_cycle = total_frames // cycles
        for f in range(1, total_frames + 2):
            phase = ((f - 1) / float(frames_per_cycle)) * 2.0 * math.pi
            progress_cycles = (f - 1) / float(frames_per_cycle)

            # Note on World Axes (character faces -Y, +X is Left, +Z is Up):
            # - Rotating around World +X by +angle tips top(+Z) toward -Y (leans forward)
            #   and swings downward-pointing legs (-Z) toward +Y (backward)!
            #   Wait: let's check R_x(+theta) on (0, 0, -1):
            #   y' = y*cos - z*sin = -(-1)*sin = +sin(theta) (+Y = backward!).
            #   So for a downward leg (0, 0, -1):
            #     rx < 0 swings the leg FORWARD (-Y)!
            #     rx > 0 swings the leg BACKWARD (+Y)!
            #     Knee bend (folding shin backward toward +Y): rx > 0!
            # - Rotating around World +Y by +angle:
            #   x' = x*cos + z*sin, z' = -x*sin + z*cos!
            #   For Left Arm pointing along +X (1, 0, 0):
            #     ry > 0 gives z' = -sin(ry) < 0 -> LOWERS Left Arm (+X) DOWNWARD toward -Z!
            #   For Right Arm pointing along -X (-1, 0, 0):
            #     ry < 0 gives z' = -(-1)*sin(ry) = +sin(ry) < 0 -> LOWERS Right Arm (-X) DOWNWARD toward -Z!

            s1 = math.sin(phase)          # Left leg forward peak at s1 = +1
            c1 = math.cos(phase)
            s2 = math.sin(2.0 * phase)    # Double-frequency bounce
            c2 = math.cos(2.0 * phase)

            # 1. HIPS: cute bipedal bounce + weight transfer + pelvic twist
            hip_bob_z = 0.022 * (-c2)     # Lowest at contact/down, highest at passing!
            hip_sway_x = 0.020 * s1       # Shifts weight over planted leg
            hip_fwd_y = -forward_speed_per_cycle * progress_cycles  # Moves forward toward -Y if enabled!

            pb["Hips"].location = world_delta_to_pose_loc("Hips", hip_sway_x, hip_fwd_y, hip_bob_z)
            pb["Hips"].rotation_euler = world_delta_to_pose_euler(
                "Hips",
                rx_deg=3.5 + 1.5 * c2,    # Slight joyful forward posture
                ry_deg=-4.5 * s1,         # Cute pelvic roll/waddle
                rz_deg=-7.5 * s1          # Pelvic yaw bringing forward hip toward -Y
            )

            # 2. SPINE, CHEST, NECK, HEAD (counter-balance + head bob + ear flop)
            pb["Spine"].rotation_euler = world_delta_to_pose_euler(
                "Spine",
                rx_deg=2.0 - 1.2 * c2,
                ry_deg=2.5 * s1,
                rz_deg=4.5 * s1
            )
            pb["Chest"].rotation_euler = world_delta_to_pose_euler(
                "Chest",
                rx_deg=2.5 - 1.5 * c2,
                ry_deg=3.0 * s1,
                rz_deg=8.0 * s1           # Counter-rotates shoulders opposite to hips!
            )
            pb["Neck"].rotation_euler = world_delta_to_pose_euler(
                "Neck",
                rx_deg=-2.5 + 1.8 * s2,
                ry_deg=-1.5 * s1,
                rz_deg=-3.5 * s1
            )
            pb["Head"].rotation_euler = world_delta_to_pose_euler(
                "Head",
                rx_deg=-3.0 + 2.8 * math.sin(2.0 * phase - 0.5),  # Stabilized cute nod
                ry_deg=-2.5 * s1,                                  # Subtle charming head tilt
                rz_deg=-5.0 * s1                                   # Keeps face looking forward (-Y)
            )

            # Secondary floppy ear bounce (delayed phase)
            ear_flap = 8.5 * math.sin(2.0 * phase - 1.1)
            pb["Ear.L"].rotation_euler = world_delta_to_pose_euler("Ear.L", rx_deg=ear_flap, ry_deg=4.0 * math.cos(2.0 * phase - 0.9))
            pb["Ear.R"].rotation_euler = world_delta_to_pose_euler("Ear.R", rx_deg=ear_flap, ry_deg=-4.0 * math.cos(2.0 * phase - 0.9))

            # 3. LEGS & FEET (Left at phase, Right at phase + pi)
            for side, ph in (("L", phase), ("R", phase + math.pi)):
                sp = math.sin(ph)   # +1 = leg swung forward, -1 = leg pushed back
                cp = math.cos(ph)   # +1 = lifting/passing forward, -1 = planted/pushing back

                # Hip pitch: rx < 0 swings leg forward (-Y), rx > 0 swings leg back (+Y)
                thigh_rx = -27.0 * sp - 3.0
                # Slight outward stance so chubby thighs don't rub
                sgn = 1.0 if side == "L" else -1.0
                thigh_ry = -2.0 * sgn

                # Knee bend (rx > 0 bends shin backward +Y):
                # Peaks during forward swing/passing (cp > 0) + slight cushion on heel strike!
                swing_lift = max(0.0, cp) ** 1.25
                cushion = max(0.0, math.sin(ph - 0.35)) * max(0.0, -cp)
                shin_rx = 36.0 * swing_lift + 10.0 * cushion + 4.0

                # Ankle / Foot exact world-pitch tracking + heel-toe roll:
                # Desired world pitch of foot:
                # - Heel strike (sp ~ +1): toes slightly up (-12 deg)
                # - Mid-stance (cp ~ -1, sp ~ 0): flat on floor (0 deg)
                # - Push-off (sp ~ -1): heel up / toes down (+20 deg)
                # - Mid-swing (cp ~ +1): slight toe lift (+8 deg relative to shin) so toes clear the floor
                hips_rx = 3.5 + 1.5 * c2
                desired_foot_world_rx = -12.0 * max(0.0, sp) + 20.0 * max(0.0, -sp) + 10.0 * swing_lift
                foot_rx = desired_foot_world_rx - (hips_rx + thigh_rx + shin_rx)
                toe_rx = 14.0 * max(0.0, -sp) * max(0.0, -cp)

                pb[f"Thigh.{side}"].rotation_euler = world_delta_to_pose_euler(f"Thigh.{side}", rx_deg=thigh_rx, ry_deg=thigh_ry)
                pb[f"Shin.{side}"].rotation_euler = world_delta_to_pose_euler(f"Shin.{side}", rx_deg=shin_rx)
                pb[f"Foot.{side}"].rotation_euler = world_delta_to_pose_euler(f"Foot.{side}", rx_deg=foot_rx)
                pb[f"Toe.{side}"].rotation_euler = world_delta_to_pose_euler(f"Toe.{side}", rx_deg=toe_rx)

            # 4. ARMS (Dropped naturally from T-pose + opposing arm swing!)
            # Left arm swings forward when Right leg swings forward (-s1), Right arm swings forward when Left leg swings forward (+s1)!
            for side, sgn, arm_fwd in (("L", 1.0, -s1), ("R", -1.0, s1)):
                # Shoulder relaxed down slightly
                pb[f"Shoulder.{side}"].rotation_euler = world_delta_to_pose_euler(
                    f"Shoulder.{side}",
                    ry_deg=10.0 * sgn,
                    rz_deg=4.0 * sgn * arm_fwd
                )
                # UpperArm lowered ~46 deg from horizontal + swings forward/back!
                # Wait: when arm points along +X*sgn, rotating around World Z by +sgn*angle swings +X toward +Y (back) or -Y (front)?
                # Let's check R_z(theta) on (+1, 0, 0): x' = cos(theta), y' = +sin(theta)!
                # Since -Y is FRONT, to move (+1, 0, 0) toward -Y (FRONT), we want y' < 0 -> rz < 0 for Left (+1), rz > 0 for Right (-1)!
                # Wait: after lowering arm down toward -Z, swinging forward (-Y) is ALSO pitch around World X (rx < 0 moves -Z toward +Y? Wait: earlier we saw R_x(+theta) on (0,0,-1) gives y' = +sin(theta) = BACKWARD, so rx < 0 moves downward arm FORWARD (-Y)!).
                # Even cleaner: compose lowering (ry) FIRST, then world X swing (rx)! Let's multiply matrices explicitly so it's 100% exact!
                B = rest_mats[f"UpperArm.{side}"]
                R_down = Euler((0.0, math.radians(46.0 * sgn), 0.0), 'XYZ').to_matrix()
                R_swing = Euler((math.radians(-24.0 * arm_fwd), 0.0, math.radians(-8.0 * sgn * arm_fwd)), 'XYZ').to_matrix()
                pb[f"UpperArm.{side}"].rotation_euler = (B.inverted() @ (R_swing @ R_down) @ B).to_euler('XYZ')

                # Forearm natural forward elbow bend (-Y)
                Bf = rest_mats[f"Forearm.{side}"]
                # Bending T-pose forearm (+X*sgn) toward front (-Y): around Z by -sgn * bend!
                bend_deg = 22.0 + 10.0 * max(0.0, arm_fwd)
                R_elbow = Euler((0.0, math.radians(6.0 * sgn), math.radians(-bend_deg * sgn)), 'XYZ').to_matrix()
                pb[f"Forearm.{side}"].rotation_euler = (Bf.inverted() @ R_elbow @ Bf).to_euler('XYZ')

                # Cute relaxed paw bounce
                Bh = rest_mats[f"Hand.{side}"]
                R_hand = Euler((0.0, math.radians(8.0 * sgn), math.radians(-6.0 * sgn * math.cos(phase)))),
                pb[f"Hand.{side}"].rotation_euler = (Bh.inverted() @ Euler((0.0, math.radians(8.0 * sgn), math.radians(-6.0 * sgn * c1)), 'XYZ').to_matrix() @ Bh).to_euler('XYZ')

            # Insert keyframes on all animated bones
            pb["Hips"].keyframe_insert(data_path="location", frame=f)
            for bname in ("Hips", "Spine", "Chest", "Neck", "Head", "Ear.L", "Ear.R",
                          "Shoulder.L", "UpperArm.L", "Forearm.L", "Hand.L",
                          "Shoulder.R", "UpperArm.R", "Forearm.R", "Hand.R",
                          "Thigh.L", "Shin.L", "Foot.L", "Toe.L",
                          "Thigh.R", "Shin.R", "Foot.R", "Toe.R"):
                pb[bname].keyframe_insert(data_path="rotation_euler", frame=f)

        # Make interpolation cyclic/smooth if supported
        return act

    act_frente = bake_walk_action("Walk_Andando_Frente", total_frames=48, cycles=2, forward_speed_per_cycle=0.42)
    act_inplace = bake_walk_action("Walk_Em_Pe", total_frames=32, cycles=1, forward_speed_per_cycle=0.0)

    # Leave 'Walk_Em_Pe' active by default so pressing Spacebar in Blender loops smoothly in place!
    arm_obj.animation_data.action = act_inplace
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = 32
    bpy.context.scene.render.fps = 24
    bpy.ops.object.mode_set(mode='OBJECT')
    return act_inplace, act_frente


def setup_studio_and_render_previews(arm_obj, act_inplace, act_frente):
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.cycles.samples = 14
    sc.cycles.use_denoising = True

    # World soft warm sky
    world = bpy.data.worlds.new("StudioWorld")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.14, 0.18, 0.24, 1.0)
    bg.inputs["Strength"].default_value = 1.15
    sc.world = world

    # Circular studio floor (removed before exporting GLB/FBX!)
    bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=2.6, depth=0.04, location=(0, 0, -0.022))
    floor = bpy.context.active_object
    floor.name = "Studio_Floor"
    fmat = bpy.data.materials.new("Mat_Floor")
    fmat.use_nodes = True
    fmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.22, 0.26, 0.30, 1.0)
    fmat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.65
    floor.data.materials.append(fmat)

    # Three-point studio lighting
    def add_light(name, ltype, energy, loc, rot_deg, color=(1, 1, 1)):
        ld = bpy.data.lights.new(name, ltype)
        ld.energy = energy
        ld.color = color
        if ltype == 'AREA':
            ld.size = 2.5
        lo = bpy.data.objects.new(name, ld)
        sc.collection.objects.link(lo)
        lo.location = loc
        lo.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        return lo

    l_key = add_light("KeyLight", 'AREA', 160.0, (-1.8, -2.4, 2.5), (52, 0, -35), (1.0, 0.96, 0.90))
    l_fill = add_light("FillLight", 'AREA', 85.0, (2.2, -1.8, 1.6), (62, 0, 48), (0.85, 0.92, 1.0))
    l_rim = add_light("RimLight", 'AREA', 110.0, (0.0, 2.4, 2.2), (-50, 0, 0), (1.0, 0.95, 0.85))

    # 3/4 Front Camera
    cam_d = bpy.data.cameras.new("StudioCam")
    cam_d.lens = 52.0
    cam = bpy.data.objects.new("StudioCam", cam_d)
    sc.collection.objects.link(cam)
    cam.location = (-1.15, -2.35, 0.92)
    # Track target at waist/chest height
    target = bpy.data.objects.new("CamTarget", None)
    sc.collection.objects.link(target)
    target.location = (0.0, 0.0, 0.56)
    tr = cam.constraints.new(type='TRACK_TO')
    tr.target = target
    tr.track_axis = 'TRACK_NEGATIVE_Z'
    tr.up_axis = 'UP_Y'
    sc.camera = cam

    # Render 16 frames of the 32-frame walk cycle (every 2nd frame -> super smooth animated GIF + contact sheet!)
    arm_obj.animation_data.action = act_inplace
    frames_dir = os.path.join(OUT_DIR, "frames_walk")
    os.makedirs(frames_dir, exist_ok=True)
    sc.render.resolution_x = 560
    sc.render.resolution_y = 640
    sc.render.image_settings.file_format = 'PNG'

    rendered_paths = []
    for idx, fr in enumerate(range(1, 33, 2)):
        sc.frame_set(fr)
        fp = os.path.join(frames_dir, f"walk_{idx:02d}_f{fr:02d}.png")
        sc.render.filepath = fp
        bpy.ops.render.render(write_still=True)
        rendered_paths.append(fp)

    # Also render high-res Front & Side hero poses!
    sc.render.resolution_x = 800
    sc.render.resolution_y = 900
    sc.frame_set(9)  # Full mid-stride pose!
    sc.render.filepath = os.path.join(OUT_DIR, "render_01_andando_34.png")
    bpy.ops.render.render(write_still=True)

    cam.location = (0.0, -2.55, 0.72)
    sc.frame_set(9)
    sc.render.filepath = os.path.join(OUT_DIR, "render_02_frente_passo.png")
    bpy.ops.render.render(write_still=True)

    cam.location = (-2.55, -0.15, 0.72)
    sc.frame_set(9)
    sc.render.filepath = os.path.join(OUT_DIR, "render_03_perfil_passo.png")
    bpy.ops.render.render(write_still=True)

    # Restore nice 3/4 camera for when the user opens the .blend file!
    cam.location = (-1.15, -2.35, 0.92)
    sc.frame_set(1)

    if HAS_PIL and rendered_paths:
        imgs = [Image.open(p).convert("RGB") for p in rendered_paths]
        gif_path = os.path.join(OUT_DIR, "capivara_andando_em_pe.gif")
        imgs[0].save(
            gif_path,
            save_all=True,
            append_images=imgs[1:],
            duration=83,  # ~12 fps (every 2nd frame of 24 fps = real-time speed!)
            loop=0
        )
        # Also build a 4-frame stride contact sheet for instant visual inspection
        key_indices = [0, 4, 8, 12]
        w, h = imgs[0].size
        sheet = Image.new("RGB", (w * 4, h))
        for i, ki in enumerate(key_indices):
            sheet.paste(imgs[ki], (i * w, 0))
        sheet.save(os.path.join(OUT_DIR, "render_04_ciclo_caminhada.png"))
        print("Saved animated GIF and contact sheet:", gif_path)

    return floor, [l_key, l_fill, l_rim, cam, target]


def main():
    clear_scene()
    bpy.ops.import_scene.fbx(filepath=SRC_FBX)
    # Remove broken external image links from source FBX (e.g. E:/SANSHINE/.../LowPoly1)
    for img in list(bpy.data.images):
        bpy.data.images.remove(img)
    for mat in list(bpy.data.materials):
        bpy.data.materials.remove(mat)

    mesh_obj = bpy.data.objects["LouPoly"]
    mesh_obj.name = "Capivara_Malha"
    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # Smooth shading for clean low-poly look
    bpy.ops.object.shade_smooth()

    m = mesh_obj.data
    coords_raw = np.array([v.co[:] for v in m.vertices], dtype=np.float32)
    norms_raw = np.array([v.normal[:] for v in m.vertices], dtype=np.float32)

    # 1. Bake 2K Albedo texture in raw object space before scaling mesh
    eye_l = detect_eye_centers(coords_raw, norms_raw)
    tex_path = os.path.join(OUT_DIR, "capivara_albedo_2k.png")
    generate_capybara_albedo_2k(m, eye_l, tex_path)
    apply_material(mesh_obj, tex_path)

    # 2. Shift soles of feet to Z = 0.0 and scale to 1.15m tall
    z_min = float(coords_raw[:, 2].min())
    z_shift = -z_min
    scale_f = 0.16  # 7.2 * 0.16 = 1.152 meters tall!
    for v in m.vertices:
        v.co.x *= scale_f
        v.co.y *= scale_f
        v.co.z = (v.co.z + z_shift) * scale_f
    m.update()

    # 3. Build Armature & Bind Smooth Skin Weights
    arm_obj = build_armature(scale_f, z_shift)
    bind_and_refine_weights(mesh_obj, arm_obj, scale_f, z_shift)

    # 4. Animate Bipedal Walk Cycle ("Walk_Em_Pe" & "Walk_Andando_Frente")
    act_inplace, act_frente = set_pose_bone_axes_and_animate(arm_obj, scale_f)

    # 5. Render preview frames, GIF, and hero shots
    floor, studio_objs = setup_studio_and_render_previews(arm_obj, act_inplace, act_frente)

    # 6. Save .blend file (with studio camera, lights, floor, and packed texture!)
    bpy.ops.file.pack_all()
    blend_path = os.path.join(OUT_DIR, "Capivara_Andando_Em_Pe.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    print("Saved Blender file:", blend_path)

    # 7. Export clean animated .glb and .fbx (only Armature + Mesh, no studio floor/lights!)
    bpy.ops.object.select_all(action='DESELECT')
    mesh_obj.select_set(True)
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    glb_path = os.path.join(OUT_DIR, "Capivara_Andando_Em_Pe.glb")
    bpy.ops.export_scene.gltf(
        filepath=glb_path,
        use_selection=True,
        export_animations=True,
        export_apply=False
    )
    fbx_path = os.path.join(OUT_DIR, "Capivara_Andando_Em_Pe.fbx")
    bpy.ops.export_scene.fbx(
        filepath=fbx_path,
        use_selection=True,
        object_types={'ARMATURE', 'MESH'},
        bake_anim=True,
        bake_anim_use_all_actions=True,
        add_leaf_bones=False,
        path_mode='COPY',
        embed_textures=True
    )
    print("=== CAPIVARA WALK BUILD COMPLETE ===")


if __name__ == "__main__":
    main()
