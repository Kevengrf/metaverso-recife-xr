import bpy
import re
import os
import math
import shutil
import numpy as np
from mathutils import Vector, Euler

OUT_DIR = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/Modelos_3D/Carpincho_LowPoly"
SRC_ASCII_FBX = os.path.expanduser("~/Downloads/lowpo+carpincho.FBX")
SRC_TEX = os.path.join(OUT_DIR, "lowpo carpincho_DefaultMaterial_BaseColor.png")
UNITY_CAPY_DIR = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity/Assets/Recife3D/Capivara"
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(UNITY_CAPY_DIR, exist_ok=True)


def clear_scene():
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete(use_global=False)
    for col in (bpy.data.meshes, bpy.data.armatures, bpy.data.materials, bpy.data.actions, bpy.data.images, bpy.data.cameras, bpy.data.lights):
        for item in list(col):
            if item.users == 0:
                col.remove(item)


def load_ascii_fbx_carpincho():
    """
    Parses the ASCII FBX `lowpo+carpincho.FBX` directly into a crisp flat-shaded Blender Mesh
    oriented with -Y = Front, +X = Left (.L), -X = Right (.R), +Z = Up, soles at Z = 0.000,
    quadruped ear-top height = 0.54m (~0.82m when standing upright!).
    """
    txt = open(SRC_ASCII_FBX, "r", errors="ignore").read()
    verts_raw = np.fromstring(re.search(r"Vertices:\s*\*\d+\s*\{\s*a:\s*([0-9eE\+\-\.,\s]+)\}", txt).group(1), sep=",").reshape(-1, 3)
    pvi = np.fromstring(re.search(r"PolygonVertexIndex:\s*\*\d+\s*\{\s*a:\s*([0-9\+\-\.,\s]+)\}", txt).group(1), sep=",", dtype=np.int32)
    uvs_raw = np.fromstring(re.search(r"UV:\s*\*\d+\s*\{\s*a:\s*([0-9eE\+\-\.,\s]+)\}", txt).group(1), sep=",").reshape(-1, 2)
    uvi = np.fromstring(re.search(r"UVIndex:\s*\*\d+\s*\{\s*a:\s*([0-9\+\-\.,\s]+)\}", txt).group(1), sep=",", dtype=np.int32)

    S = 0.54 / float(verts_raw[:, 2].max() - verts_raw[:, 2].min())
    z0 = -float(verts_raw[:, 2].min())
    # Center slightly along Y so midpoint between front (-0.03) and hind (+0.34) legs sits near Y = +0.15
    verts = np.column_stack([-verts_raw[:, 1] * S, verts_raw[:, 0] * S, (verts_raw[:, 2] + z0) * S])

    faces = []
    face_uvs = []
    cur_f, cur_u = [], []
    for idx, uv_idx in zip(pvi, uvi):
        if idx < 0:
            cur_f.append(int(~idx))
            cur_u.append(uvs_raw[uv_idx])
            faces.append(cur_f)
            face_uvs.append(cur_u)
            cur_f, cur_u = [], []
        else:
            cur_f.append(int(idx))
            cur_u.append(uvs_raw[uv_idx])

    mesh = bpy.data.meshes.new("Carpincho_LowPoly_Mesh")
    mesh.from_pydata(verts.tolist(), [], faces)
    uv_layer = mesh.uv_layers.new(name="UVMap")
    li = 0
    for fu in face_uvs:
        for uv in fu:
            uv_layer.data[li].uv = (float(uv[0]), float(uv[1]))
            li += 1
    # Keep crisp faceted low-poly shading identical to CGTrader preview!
    for p in mesh.polygons:
        p.use_smooth = False
    mesh.update()

    obj = bpy.data.objects.new("Carpincho_LowPoly", mesh)
    bpy.context.collection.objects.link(obj)
    return obj, verts


def apply_original_texture(obj):
    dst_tex = os.path.join(UNITY_CAPY_DIR, "Tex_Carpincho_LowPoly_BaseColor.png")
    shutil.copy2(SRC_TEX, dst_tex)

    mat = bpy.data.materials.new("Mat_Carpincho_LowPoly")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.86
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.22
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(dst_tex)
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    obj.data.materials.clear()
    obj.data.materials.append(mat)


def build_carpincho_armature():
    """
    Builds Capivara_Armature with the EXACT SAME 21 bone names as the previous capybara
    so Unity AnimatorController + RecifeCapybaraPistol (Hand.R) work identically!
    Rest pose = Natural 4-legged Quadruped pose of lowpo+carpincho.FBX:
      - Snout at (0, -0.417, 0.32), Rump at (0, +0.499, 0.25)
      - Front legs at (±0.062, -0.029, 0.24 -> 0.00)
      - Hind legs  at (±0.060, +0.336, 0.23 -> 0.00)
      - Ears       at (±0.062, -0.063, 0.49 -> 0.54)
    """
    arm_data = bpy.data.armatures.new("Carpincho_Rig_Data")
    arm_obj = bpy.data.objects.new("Capivara_Armature", arm_data)
    bpy.context.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode='EDIT')
    eb = arm_data.edit_bones

    def add_b(name, head, tail, parent=None, connect=False, deform=True):
        b = eb.new(name)
        b.head = Vector(head)
        b.tail = Vector(tail)
        b.use_deform = deform
        b.roll = 0.0
        if parent:
            b.parent = eb[parent]
            b.use_connect = connect
        return b

    add_b("Root",  (0.0,  0.00, 0.00), (0.0,  0.20, 0.00), deform=False)
    # Spine runs forward from Pelvis (+0.34) -> Chest (-0.04) -> Neck (-0.10) -> Head (-0.39)
    add_b("Hips",  (0.0,  0.34, 0.25), (0.0,  0.20, 0.28), parent="Root",  connect=False)
    add_b("Spine", (0.0,  0.20, 0.28), (0.0,  0.07, 0.30), parent="Hips",  connect=True)
    add_b("Chest", (0.0,  0.07, 0.30), (0.0, -0.05, 0.31), parent="Spine", connect=True)
    add_b("Neck",  (0.0, -0.05, 0.31), (0.0, -0.11, 0.36), parent="Chest", connect=True)
    add_b("Head",  (0.0, -0.11, 0.36), (0.0, -0.39, 0.33), parent="Neck",  connect=True)

    for side, sgn in (("L", 1.0), ("R", -1.0)):
        # Ears
        add_b(f"Ear.{side}", (0.060 * sgn, -0.062, 0.485), (0.068 * sgn, -0.062, 0.540), parent="Head", connect=False)

        # Front Legs (mapped to Shoulder / UpperArm / Forearm / Hand so Hand.R holds the 3D Pistol!)
        add_b(f"Shoulder.{side}", (0.042 * sgn, -0.028, 0.27), (0.062 * sgn, -0.028, 0.22), parent="Chest", connect=False)
        add_b(f"UpperArm.{side}", (0.062 * sgn, -0.028, 0.22), (0.062 * sgn, -0.028, 0.12), parent=f"Shoulder.{side}", connect=True)
        add_b(f"Forearm.{side}",  (0.062 * sgn, -0.028, 0.12), (0.062 * sgn, -0.028, 0.035), parent=f"UpperArm.{side}", connect=True)
        add_b(f"Hand.{side}",     (0.062 * sgn, -0.028, 0.035), (0.062 * sgn, -0.072, 0.014), parent=f"Forearm.{side}", connect=True)

        # Hind Legs (Thigh / Shin / Foot / Toe)
        add_b(f"Thigh.{side}", (0.060 * sgn, 0.345, 0.22), (0.060 * sgn, 0.345, 0.12), parent="Hips", connect=False)
        add_b(f"Shin.{side}",  (0.060 * sgn, 0.345, 0.12), (0.060 * sgn, 0.348, 0.035), parent=f"Thigh.{side}", connect=True)
        add_b(f"Foot.{side}",  (0.060 * sgn, 0.348, 0.035), (0.060 * sgn, 0.308, 0.014), parent=f"Shin.{side}", connect=True)
        add_b(f"Toe.{side}",   (0.060 * sgn, 0.308, 0.014), (0.060 * sgn, 0.275, 0.010), parent=f"Foot.{side}", connect=True)

    bpy.ops.object.mode_set(mode='OBJECT')
    return arm_obj


def point_to_seg_dist(pts, a, b):
    ab = b - a
    l2 = float(np.dot(ab, ab)) + 1e-10
    t = np.clip(np.dot(pts - a[None, :], ab) / l2, 0.0, 1.0)
    proj = a[None, :] + t[:, None] * ab[None, :]
    return np.linalg.norm(pts - proj, axis=1)


def bind_clean_lowpoly_weights(mesh_obj, arm_obj, coords):
    """
    Assigns anatomically zoned smooth capsule weights to all 714 vertices so:
    - Front legs & Hind legs separate cleanly without pulling the belly or opposite leg;
    - Head & Snout stay crisp and faceted without stretching when standing upright (-78 deg pitch)!
    """
    bpy.ops.object.select_all(action='DESELECT')
    mesh_obj.select_set(True)
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.parent_set(type='ARMATURE')

    deform_bones = [b for b in arm_obj.data.bones if b.use_deform]
    bone_names = [b.name for b in deform_bones]
    b_idx = {n: i for i, n in enumerate(bone_names)}
    vgroups = {n: mesh_obj.vertex_groups.get(n) or mesh_obj.vertex_groups.new(name=n) for n in bone_names}

    n_verts = len(coords)
    W = np.zeros((n_verts, len(bone_names)), dtype=np.float64)

    for bi, b in enumerate(deform_bones):
        a = np.array(b.head_local[:], dtype=np.float64)
        bn = np.array(b.tail_local[:], dtype=np.float64)
        d = point_to_seg_dist(coords, a, bn)
        if b.name in ("Hips", "Spine", "Chest"):
            sigma = 0.115
        elif b.name == "Head":
            sigma = 0.125
        elif b.name.startswith("Ear"):
            sigma = 0.032
        else:
            sigma = 0.052
        W[:, bi] = np.exp(-((d / sigma) ** 2.2))

    x = coords[:, 0]
    y = coords[:, 1]
    z = coords[:, 2]

    # 1. Rigidly protect Head & Snout (y < -0.11 and z > 0.18) so pitching upright keeps the low-poly head 100% crisp!
    head_zone = np.clip((-y - 0.09) / 0.08, 0.0, 1.0) * np.clip((z - 0.17) / 0.06, 0.0, 1.0)
    ear_zone = np.clip((z - 0.475) / 0.03, 0.0, 1.0)
    head_only = head_zone * (1.0 - ear_zone)
    for body_b in ("Hips", "Spine", "Chest", "Shoulder.L", "Shoulder.R", "UpperArm.L", "UpperArm.R", "Forearm.L", "Forearm.R", "Hand.L", "Hand.R"):
        W[:, b_idx[body_b]] *= (1.0 - head_zone)
    W[:, b_idx["Neck"]] *= (1.0 - 0.85 * head_only)
    W[:, b_idx["Head"]] += 2.2 * (head_only ** 1.3)

    # 2. Protect Legs: only vertices below z < 0.21 belong to UpperArm/Forearm/Hand or Thigh/Shin/Foot/Toe,
    #    and strictly separate Front (y < +0.15) vs Hind (y > +0.16) and Left (x > 0) vs Right (x < 0)!
    leg_height_mask = np.clip((0.22 - z) / 0.07, 0.0, 1.0)
    front_y_mask = np.clip((0.14 - y) / 0.10, 0.0, 1.0) * np.clip((y - (-0.14)) / 0.07, 0.0, 1.0)
    hind_y_mask = np.clip((y - 0.18) / 0.10, 0.0, 1.0)

    for side, sgn in (("L", 1.0), ("R", -1.0)):
        side_mask = np.clip((x * sgn - 0.005) / 0.035, 0.0, 1.0)
        W[:, b_idx[f"Ear.{side}"]] *= side_mask * ear_zone

        f_mask = side_mask * front_y_mask * leg_height_mask
        W[:, b_idx[f"Shoulder.{side}"]] *= side_mask * front_y_mask * np.clip((0.28 - z) / 0.08, 0.0, 1.0)
        for fb in (f"UpperArm.{side}", f"Forearm.{side}", f"Hand.{side}"):
            W[:, b_idx[fb]] *= f_mask

        h_mask = side_mask * hind_y_mask * leg_height_mask
        for hb in (f"Thigh.{side}", f"Shin.{side}", f"Foot.{side}", f"Toe.{side}"):
            W[:, b_idx[hb]] *= h_mask

    # Prevent torso bones from pulling down the lower paws (z < 0.11)
    paw_free = np.clip((z - 0.08) / 0.08, 0.0, 1.0)
    for tb in ("Hips", "Spine", "Chest", "Neck", "Head"):
        W[:, b_idx[tb]] *= np.maximum(paw_free, 1.0 - leg_height_mask)

    # Normalize
    s = W.sum(axis=1, keepdims=True)
    zero_rows = s[:, 0] < 1e-6
    if np.any(zero_rows):
        W[zero_rows, b_idx["Spine"]] = 1.0
        s = W.sum(axis=1, keepdims=True)
    W /= s

    for n in bone_names:
        vgroups[n].remove(list(range(n_verts)))
    for vi in range(n_verts):
        for bi in np.nonzero(W[vi] > 1e-4)[0]:
            vgroups[bone_names[bi]].add([vi], float(W[vi, bi]), 'REPLACE')

    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.mode_set(mode='WEIGHT_PAINT')
    bpy.ops.object.vertex_group_smooth(group_select_mode='ALL', factor=0.35, repeat=2)
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)
    bpy.ops.object.mode_set(mode='OBJECT')


def bake_all_8_carpincho_animations(arm_obj):
    """
    Bakes the exact same 8 clip names onto Capivara_Armature:
    - Quadruped (Native 4-legged pose!): Capy_Quad_Idle, Capy_Quad_Walk, Capy_Quad_Run
    - Aquatic: Capy_Swim
    - Bipedal Upright (~0.82m tall standing on hind legs + pistol arm!): Capy_Idle, Capy_Walk, Capy_Run, Capy_Jump
    """
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode='POSE')
    pb = arm_obj.pose.bones
    for b in pb:
        b.rotation_mode = 'XYZ'

    rest_mats = {b.name: b.bone.matrix_local.to_3x3() for b in pb}

    def E(rx=0.0, ry=0.0, rz=0.0):
        return Euler((math.radians(rx), math.radians(ry), math.radians(rz)), 'XYZ').to_matrix()

    def set_world_rot(bone_name, parent_world_delta, desired_world_delta):
        B = rest_mats[bone_name]
        R_rel = parent_world_delta.inverted() @ desired_world_delta
        pb[bone_name].rotation_euler = (B.inverted() @ R_rel @ B).to_euler('XYZ')
        return desired_world_delta

    def w2p_loc(bone_name, dx=0.0, dy=0.0, dz=0.0):
        B = rest_mats[bone_name]
        return B.inverted() @ Vector((dx, dy, dz))

    all_anim_bones = (
        "Hips", "Spine", "Chest", "Neck", "Head", "Ear.L", "Ear.R",
        "Shoulder.L", "UpperArm.L", "Forearm.L", "Hand.L",
        "Shoulder.R", "UpperArm.R", "Forearm.R", "Hand.R",
        "Thigh.L", "Shin.L", "Foot.L", "Toe.L",
        "Thigh.R", "Shin.R", "Foot.R", "Toe.R"
    )

    def new_action(name):
        act = bpy.data.actions.new(name=name)
        act.use_fake_user = True
        if arm_obj.animation_data is None:
            arm_obj.animation_data_create()
        arm_obj.animation_data.action = act
        for b in pb:
            b.location = (0, 0, 0)
            b.rotation_euler = (0, 0, 0)
            b.scale = (1, 1, 1)
        return act

    def keyframe_all(frame):
        pb["Hips"].keyframe_insert(data_path="location", frame=frame)
        for bname in all_anim_bones:
            pb[bname].keyframe_insert(data_path="rotation_euler", frame=frame)

    # =========================================================================
    # A. QUADRUPED & SWIMMING (Rest pose is ALREADY 4-legged horizontal!)
    # Note on World X rotation for downward legs (0, 0, -1):
    #   R_x(-swing) moves (0, 0, -1) toward -Y (FORWARD)!
    #   R_x(+bend)  moves (0, 0, -1) toward +Y (BACKWARD)!
    # Note on World X rotation for forward spine/head (0, -1, 0):
    #   R_x(-angle) tips (0, -1, 0) UPWARD (+Z)!
    #   R_x(+angle) tips (0, -1, 0) DOWNWARD (-Z)!
    # =========================================================================
    def apply_quad_frame(
        dy, dz, hips_rx, spine_rx, chest_rx, head_rx, head_rz, roll_y, yaw_z, ear_rx,
        fl_sw, fr_sw, hl_sw, hr_sw, fl_lf, fr_lf, hl_lf, hr_lf, is_swim=False
    ):
        pb["Hips"].location = w2p_loc("Hips", 0.0, dy, dz)
        M_h = set_world_rot("Hips",  E(),  E(hips_rx, roll_y, yaw_z))
        M_s = set_world_rot("Spine", M_h,  E(hips_rx + spine_rx, roll_y * 0.5, yaw_z * 0.5))
        M_c = set_world_rot("Chest", M_s,  E(hips_rx + spine_rx + chest_rx, -roll_y * 0.4, -yaw_z * 0.4))
        M_n = set_world_rot("Neck",  M_c,  E(head_rx * 0.5, 0.0, head_rz * 0.4))
        M_hd = set_world_rot("Head", M_n,  E(head_rx, 0.0, head_rz))

        set_world_rot("Ear.L", M_hd, M_hd @ E(ear_rx,  4.0, 0.0))
        set_world_rot("Ear.R", M_hd, M_hd @ E(ear_rx, -4.0, 0.0))

        for side, sgn, sw, lf in (("L", 1.0, fl_sw, fl_lf), ("R", -1.0, fr_sw, fr_lf)):
            M_sh = set_world_rot(f"Shoulder.{side}", M_c, M_c)
            ua_rx = (-sw - 10.0 * lf) if not is_swim else (-sw + 18.0)
            M_ua = set_world_rot(f"UpperArm.{side}", M_sh, E(ua_rx, 0.0, 0.0))
            fa_rx = (-sw + 32.0 * lf) if not is_swim else (-sw + 42.0 + 20.0 * lf)
            M_fa = set_world_rot(f"Forearm.{side}", M_ua, E(fa_rx, 0.0, 0.0))
            hd_rx = (18.0 * lf) if not is_swim else (38.0 + 18.0 * lf)
            set_world_rot(f"Hand.{side}", M_fa, E(hd_rx, 0.0, 0.0))

        for side, sgn, sw, lf in (("L", 1.0, hl_sw, hl_lf), ("R", -1.0, hr_sw, hr_lf)):
            th_rx = (-sw - 8.0 * lf) if not is_swim else (-sw + 22.0)
            M_th = set_world_rot(f"Thigh.{side}", M_h, E(th_rx, 0.0, 0.0))
            sh_rx = (-sw + 34.0 * lf) if not is_swim else (-sw + 46.0 + 22.0 * lf)
            M_sn = set_world_rot(f"Shin.{side}", M_th, E(sh_rx, 0.0, 0.0))
            ft_rx = (20.0 * lf) if not is_swim else (42.0 + 18.0 * lf)
            M_ft = set_world_rot(f"Foot.{side}", M_sn, E(ft_rx, 0.0, 0.0))
            set_world_rot(f"Toe.{side}", M_ft, E(ft_rx, 0.0, 0.0))

    # 1. Capy_Quad_Idle (48f)
    act_q_idle = new_action("Capy_Quad_Idle")
    for f in range(1, 50):
        ph = ((f - 1) / 48.0) * 2.0 * math.pi
        br = math.sin(ph * 2.0)
        lk = math.sin(ph)
        flk = 14.0 * max(0.0, math.sin(ph * 2.0 + 0.5)) ** 4
        apply_quad_frame(
            dy=-0.14, dz=0.004 * br,
            hips_rx=0.0, spine_rx=1.2 * br, chest_rx=1.2 * br,
            head_rx=-2.0 + 2.0 * br, head_rz=7.5 * lk,
            roll_y=1.2 * lk, yaw_z=1.5 * lk, ear_rx=flk,
            fl_sw=0.0, fr_sw=0.0, hl_sw=0.0, hr_sw=0.0,
            fl_lf=0.0, fr_lf=0.0, hl_lf=0.0, hr_lf=0.0
        )
        keyframe_all(f)

    # 2. Capy_Quad_Walk (28f)
    act_q_walk = new_action("Capy_Quad_Walk")
    for f in range(1, 30):
        ph = ((f - 1) / 28.0) * 2.0 * math.pi
        ph_fl, ph_fr = ph, ph + math.pi
        ph_hr, ph_hl = ph + 0.35, ph + math.pi + 0.35
        s1, c2 = math.sin(ph), math.cos(2.0 * ph)
        apply_quad_frame(
            dy=-0.14, dz=0.010 * (-c2),
            hips_rx=1.5 * c2, spine_rx=-1.2 * c2, chest_rx=1.2 * c2,
            head_rx=-2.0 + 2.8 * math.sin(2.0 * ph - 0.5), head_rz=-3.0 * s1,
            roll_y=-3.0 * s1, yaw_z=-3.5 * s1, ear_rx=8.0 * math.sin(2.0 * ph - 0.9),
            fl_sw=26.0 * math.sin(ph_fl), fr_sw=26.0 * math.sin(ph_fr),
            hl_sw=26.0 * math.sin(ph_hl), hr_sw=26.0 * math.sin(ph_hr),
            fl_lf=max(0.0, math.cos(ph_fl)) ** 1.3, fr_lf=max(0.0, math.cos(ph_fr)) ** 1.3,
            hl_lf=max(0.0, math.cos(ph_hl)) ** 1.3, hr_lf=max(0.0, math.cos(ph_hr)) ** 1.3
        )
        keyframe_all(f)

    # 3. Capy_Quad_Run (16f — Gallop!)
    act_q_run = new_action("Capy_Quad_Run")
    for f in range(1, 18):
        ph = ((f - 1) / 16.0) * 2.0 * math.pi
        ph_fl, ph_fr = ph, ph + 0.48
        ph_hl, ph_hr = ph + math.pi, ph + math.pi + 0.45
        s1, c1 = math.sin(ph), math.cos(ph)
        apply_quad_frame(
            dy=-0.14, dz=0.015 + 0.025 * s1,
            hips_rx=-7.0 * c1, spine_rx=9.0 * c1, chest_rx=6.0 * c1,
            head_rx=-3.0 - 4.0 * c1, head_rz=0.0,
            roll_y=-2.0 * s1, yaw_z=0.0, ear_rx=16.0 + 10.0 * s1,
            fl_sw=40.0 * math.sin(ph_fl), fr_sw=40.0 * math.sin(ph_fr),
            hl_sw=42.0 * math.sin(ph_hl), hr_sw=42.0 * math.sin(ph_hr),
            fl_lf=max(0.0, math.cos(ph_fl)) ** 1.2, fr_lf=max(0.0, math.cos(ph_fr)) ** 1.2,
            hl_lf=max(0.0, math.cos(ph_hl)) ** 1.2, hr_lf=max(0.0, math.cos(ph_hr)) ** 1.2
        )
        keyframe_all(f)

    # 4. Capy_Swim (28f)
    act_swim = new_action("Capy_Swim")
    for f in range(1, 30):
        ph = ((f - 1) / 28.0) * 2.0 * math.pi
        s1, c2 = math.sin(ph), math.cos(2.0 * ph)
        apply_quad_frame(
            dy=-0.14, dz=-0.02 + 0.008 * s1,
            hips_rx=-8.0, spine_rx=-2.0, chest_rx=-2.0,
            head_rx=-10.0 + 2.5 * c2, head_rz=-3.0 * s1,
            roll_y=-3.5 * s1, yaw_z=-4.0 * s1, ear_rx=5.0 + 4.0 * c2,
            fl_sw=32.0 * math.sin(ph), fr_sw=32.0 * math.sin(ph + math.pi),
            hl_sw=30.0 * math.sin(ph + math.pi + 0.4), hr_sw=30.0 * math.sin(ph + 0.4),
            fl_lf=max(0.0, math.cos(ph)), fr_lf=max(0.0, math.cos(ph + math.pi)),
            hl_lf=max(0.0, math.cos(ph + math.pi + 0.4)), hr_lf=max(0.0, math.cos(ph + 0.4)),
            is_swim=True
        )
        keyframe_all(f)

    # =========================================================================
    # B. BIPEDAL UPRIGHT POSES (~0.82m standing on hind legs + pistol ready!)
    # Remember: pitching Hips by rx = -72 deg (Spine -8, Chest -6 -> -86 deg)
    # lifts the horizontal body (0, -1, 0) UPWARD (+Z) right over the hind legs!
    # Shifting Hips dy = -0.34m places her hind feet right at X/Y origin (0, 0, 0)!
    # Setting Head desired world delta to E(+2 deg) keeps her face horizontal looking forward (-Y)!
    # =========================================================================
    def apply_biped_frame(
        dx, dy, dz, torso_lean_fwd, head_nod, head_yaw, roll_y, yaw_z, ear_rx,
        arm_l_sw, arm_r_sw, arm_out_deg,
        leg_l_sw, leg_r_sw, leg_l_lift, leg_r_lift
    ):
        pb["Hips"].location = w2p_loc("Hips", dx, dy, dz)
        up_hips = -72.0 + torso_lean_fwd
        M_h = set_world_rot("Hips",  E(),  E(up_hips, roll_y, yaw_z))
        M_s = set_world_rot("Spine", M_h,  E(up_hips - 7.0, roll_y * 0.5, -yaw_z * 0.4))
        M_c = set_world_rot("Chest", M_s,  E(up_hips - 13.0, -roll_y * 0.4, -yaw_z * 0.8))
        # Neck transitions from vertical (-85 deg) to level (0 deg), Head looks straight forward (-Y)!
        M_n = set_world_rot("Neck",  M_c,  E(-32.0 + head_nod * 0.5, 0.0, head_yaw * 0.5))
        M_hd = set_world_rot("Head", M_n,  E(2.0 + head_nod, 0.0, head_yaw))

        set_world_rot("Ear.L", M_hd, M_hd @ E(ear_rx,  4.0, 0.0))
        set_world_rot("Ear.R", M_hd, M_hd @ E(ear_rx, -4.0, 0.0))

        # Front Legs become cute Upright Arms hanging beside & slightly in front of her chest!
        # In rest pose UpperArm/Forearm point straight down (0, 0, -1).
        # Rotating by E(-22 - arm_sw, -arm_out*sgn, 0) points them down, slightly forward (-Y), and slightly outward (±X)!
        for side, sgn, a_sw in (("L", 1.0, arm_l_sw), ("R", -1.0, arm_r_sw)):
            M_sh = set_world_rot(f"Shoulder.{side}", M_c, E(-15.0, -arm_out_deg * 0.5 * sgn, 0.0))
            M_ua = set_world_rot(f"UpperArm.{side}", M_sh, E(-18.0 - a_sw, -arm_out_deg * sgn, 0.0))
            M_fa = set_world_rot(f"Forearm.{side}",  M_ua, E(-36.0 - a_sw * 1.15, -arm_out_deg * 0.7 * sgn, 0.0))
            set_world_rot(f"Hand.{side}", M_fa, E(-25.0 - a_sw, 0.0, 0.0))

        # Hind Legs stay vertical under Hips (set_world_rot cancels Hips -72 deg!)
        for side, sgn, l_sw, l_lf in (("L", 1.0, leg_l_sw, leg_l_lift), ("R", -1.0, leg_r_sw, leg_r_lift)):
            th_rx = -l_sw - 4.0
            M_th = set_world_rot(f"Thigh.{side}", M_h, E(th_rx, -2.0 * sgn, 0.0))
            sn_rx = -l_sw + 36.0 * l_lf + 6.0
            M_sn = set_world_rot(f"Shin.{side}", M_th, E(sn_rx, 0.0, 0.0))
            ft_rx = -10.0 * max(0.0, l_sw / 28.0) + 18.0 * max(0.0, -l_sw / 28.0) + 12.0 * l_lf
            M_ft = set_world_rot(f"Foot.{side}", M_sn, E(ft_rx, 0.0, 0.0))
            set_world_rot(f"Toe.{side}", M_ft, E(ft_rx + 8.0 * l_lf, 0.0, 0.0))

    # 5. Capy_Idle (Bipedal Upright 48f)
    act_idle = new_action("Capy_Idle")
    for f in range(1, 50):
        ph = ((f - 1) / 48.0) * 2.0 * math.pi
        br = math.sin(ph * 2.0)
        sw = math.sin(ph)
        flk = 13.0 * max(0.0, math.sin(ph * 2.0 + 0.4)) ** 4
        apply_biped_frame(
            dx=0.006 * sw, dy=-0.34, dz=0.015 + 0.005 * br,
            torso_lean_fwd=2.0 * br, head_nod=2.0 * br, head_yaw=7.0 * sw,
            roll_y=1.5 * sw, yaw_z=-2.5 * sw, ear_rx=flk,
            arm_l_sw=3.0 * br, arm_r_sw=-3.0 * br, arm_out_deg=14.0,
            leg_l_sw=0.0, leg_r_sw=0.0, leg_l_lift=0.0, leg_r_lift=0.0
        )
        keyframe_all(f)

    # 6. Capy_Walk (Bipedal Upright 32f)
    act_walk = new_action("Capy_Walk")
    for f in range(1, 34):
        ph = ((f - 1) / 32.0) * 2.0 * math.pi
        s1, c1 = math.sin(ph), math.cos(ph)
        c2 = math.cos(2.0 * ph)
        apply_biped_frame(
            dx=0.014 * s1, dy=-0.34, dz=0.015 + 0.014 * (-c2),
            torso_lean_fwd=4.0 + 1.5 * c2, head_nod=2.5 * math.sin(2.0 * ph - 0.5), head_yaw=-3.5 * s1,
            roll_y=-3.5 * s1, yaw_z=-6.5 * s1, ear_rx=8.0 * math.sin(2.0 * ph - 0.9),
            arm_l_sw=-22.0 * s1, arm_r_sw=22.0 * s1, arm_out_deg=15.0,
            leg_l_sw=28.0 * s1, leg_r_sw=-28.0 * s1,
            leg_l_lift=max(0.0, c1) ** 1.25, leg_r_lift=max(0.0, -c1) ** 1.25
        )
        keyframe_all(f)

    # 7. Capy_Run (Bipedal Upright 20f)
    act_run = new_action("Capy_Run")
    for f in range(1, 22):
        ph = ((f - 1) / 20.0) * 2.0 * math.pi
        s1, c1 = math.sin(ph), math.cos(ph)
        c2 = math.cos(2.0 * ph)
        apply_biped_frame(
            dx=0.018 * s1, dy=-0.34, dz=0.022 + 0.024 * (-c2),
            torso_lean_fwd=10.0 + 2.0 * c2, head_nod=3.5 * math.sin(2.0 * ph - 0.5), head_yaw=-4.0 * s1,
            roll_y=-4.5 * s1, yaw_z=-9.0 * s1, ear_rx=15.0 * math.sin(2.0 * ph - 1.0),
            arm_l_sw=-36.0 * s1, arm_r_sw=36.0 * s1, arm_out_deg=16.0,
            leg_l_sw=40.0 * s1, leg_r_sw=-40.0 * s1,
            leg_l_lift=max(0.0, c1) ** 1.2, leg_r_lift=max(0.0, -c1) ** 1.2
        )
        keyframe_all(f)

    # 8. Capy_Jump (Bipedal Hop 20f)
    act_jump = new_action("Capy_Jump")
    for f in range(1, 22):
        ph = ((f - 1) / 20.0) * 2.0 * math.pi
        fl = math.sin(ph)
        apply_biped_frame(
            dx=0.0, dy=-0.34, dz=0.038,
            torso_lean_fwd=-4.0, head_nod=-5.0 + 2.0 * fl, head_yaw=0.0,
            roll_y=0.0, yaw_z=0.0, ear_rx=-12.0 + 4.0 * fl,
            arm_l_sw=35.0 + 5.0 * fl, arm_r_sw=35.0 - 5.0 * fl, arm_out_deg=24.0,
            leg_l_sw=24.0, leg_r_sw=24.0, leg_l_lift=0.95, leg_r_lift=0.95
        )
        keyframe_all(f)

    arm_obj.animation_data.action = act_idle
    bpy.ops.object.mode_set(mode='OBJECT')
    return act_walk, act_q_walk


def render_verification_pair(arm_obj, act_walk, act_q_walk):
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.cycles.samples = 10
    sc.cycles.use_denoising = True
    sc.render.resolution_x = 640
    sc.render.resolution_y = 600

    w = bpy.data.worlds.new("StudioW")
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs["Color"].default_value = (0.72, 0.78, 0.80, 1.0)
    sc.world = w

    bpy.ops.mesh.primitive_plane_add(size=3.0, location=(0, 0, 0))
    fl = bpy.context.active_object

    ld = bpy.data.lights.new("Sun", 'SUN')
    ld.energy = 2.8
    lo = bpy.data.objects.new("Sun", ld)
    sc.collection.objects.link(lo)
    lo.rotation_euler = (0.9, 0, -0.6)

    cd = bpy.data.cameras.new("Cam")
    co = bpy.data.objects.new("Cam", cd)
    sc.collection.objects.link(co)
    co.location = (-0.95, -1.35, 0.62)
    tgt = bpy.data.objects.new("Tgt", None)
    sc.collection.objects.link(tgt)
    tgt.location = (0, 0.0, 0.36)
    tr = co.constraints.new('TRACK_TO')
    tr.target = tgt
    tr.track_axis = 'TRACK_NEGATIVE_Z'
    tr.up_axis = 'UP_Y'
    sc.camera = co

    # 1. Render Upright Bipedal Walk!
    arm_obj.animation_data.action = act_walk
    sc.frame_set(9)
    sc.render.filepath = os.path.join(OUT_DIR, "render_carpincho_01_em_pe.png")
    bpy.ops.render.render(write_still=True)

    # 2. Render 4-Legged Quadruped Walk!
    tgt.location = (0, 0.0, 0.25)
    co.location = (-0.85, -1.05, 0.48)
    arm_obj.animation_data.action = act_q_walk
    sc.frame_set(7)
    sc.render.filepath = os.path.join(OUT_DIR, "render_carpincho_02_quadrupede.png")
    bpy.ops.render.render(write_still=True)

    for o in (fl, lo, co, tgt):
        bpy.data.objects.remove(o, do_unlink=True)
    arm_obj.animation_data.action = bpy.data.actions["Capy_Idle"]
    sc.frame_set(1)


def main():
    clear_scene()
    mesh_obj, coords = load_ascii_fbx_carpincho()
    apply_original_texture(mesh_obj)
    arm_obj = build_carpincho_armature()
    bind_clean_lowpoly_weights(mesh_obj, arm_obj, coords)
    act_walk, act_q_walk = bake_all_8_carpincho_animations(arm_obj)
    render_verification_pair(arm_obj, act_walk, act_q_walk)

    # Save editable .blend in Modelos_3D/Carpincho_LowPoly/
    blend_out = os.path.join(OUT_DIR, "Carpincho_LowPoly_Animado.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_out)

    # Export binary FBX directly to Unity Assets/Recife3D/Capivara/Carpincho_LowPoly_Playable.fbx!
    bpy.ops.object.select_all(action='DESELECT')
    mesh_obj.select_set(True)
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    fbx_out = os.path.join(UNITY_CAPY_DIR, "Carpincho_LowPoly_Playable.fbx")
    bpy.ops.export_scene.fbx(
        filepath=fbx_out,
        use_selection=True,
        object_types={'ARMATURE', 'MESH'},
        use_mesh_modifiers=True,
        mesh_smooth_type='FACE',
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        path_mode='AUTO'
    )
    print("=== CARPINCHO LOWPOLY 8-CLIP EXPORT COMPLETE ===", fbx_out)


if __name__ == "__main__":
    main()
