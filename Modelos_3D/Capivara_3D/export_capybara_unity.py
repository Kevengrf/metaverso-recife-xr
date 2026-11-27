import bpy
import math
import os
import sys
import shutil
import numpy as np
from mathutils import Vector, Euler

sys.path.insert(0, "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/Modelos_3D/Capivara_3D")
import build_capybara_walk as bcw

UNITY_CAPY_DIR = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity/Assets/Recife3D/Capivara"
os.makedirs(UNITY_CAPY_DIR, exist_ok=True)


def bake_all_8_game_animations(arm_obj):
    """
    Creates 8 game-ready Actions on Capivara_Armature (0.82m standing height):
    Bipedal (Em Pé - 0.82m):
      1) Capy_Idle       (48f)
      2) Capy_Walk       (32f)
      3) Capy_Run        (20f)
      4) Capy_Jump       (20f)
    Quadruped (4 Patas - ~0.48m shoulder / 0.56m head, toggled with Triangle!):
      5) Capy_Quad_Idle  (48f)
      6) Capy_Quad_Walk  (28f)
      7) Capy_Quad_Run   (16f)
    Aquatic (Rio Capibaribe):
      8) Capy_Swim       (28f)
    """
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode='POSE')
    pb = arm_obj.pose.bones
    for b in pb:
        b.rotation_mode = 'XYZ'

    rest_mats = {b.name: b.bone.matrix_local.to_3x3() for b in pb}

    def w2p_rot(bone_name, rx_deg=0.0, ry_deg=0.0, rz_deg=0.0):
        B = rest_mats[bone_name]
        R_w = Euler((math.radians(rx_deg), math.radians(ry_deg), math.radians(rz_deg)), 'XYZ').to_matrix()
        return (B.inverted() @ R_w @ B).to_euler('XYZ')

    def w2p_mat(bone_name, R_w):
        B = rest_mats[bone_name]
        return (B.inverted() @ R_w @ B).to_euler('XYZ')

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

    def reset_pose():
        for b in pb:
            b.location = (0, 0, 0)
            b.rotation_euler = (0, 0, 0)
            b.scale = (1, 1, 1)

    def keyframe_all(frame):
        pb["Hips"].keyframe_insert(data_path="location", frame=frame)
        for bname in all_anim_bones:
            pb[bname].keyframe_insert(data_path="rotation_euler", frame=frame)

    def new_action(name):
        act = bpy.data.actions.new(name=name)
        act.use_fake_user = True
        if arm_obj.animation_data is None:
            arm_obj.animation_data_create()
        arm_obj.animation_data.action = act
        reset_pose()
        return act

    # =========================================================================
    # 1. CAPY_IDLE (Bipedal 48f)
    # =========================================================================
    act_idle = new_action("Capy_Idle")
    for f in range(1, 50):
        ph = ((f - 1) / 48.0) * 2.0 * math.pi
        breath = math.sin(ph * 2.0)
        sway = math.sin(ph)

        pb["Hips"].location = w2p_loc("Hips", 0.006 * sway, 0.0, -0.005 * (1.0 - breath))
        pb["Hips"].rotation_euler = w2p_rot("Hips", rx_deg=1.5, ry_deg=-1.5 * sway, rz_deg=-2.0 * sway)
        pb["Spine"].rotation_euler = w2p_rot("Spine", rx_deg=1.5 * breath, ry_deg=1.0 * sway, rz_deg=1.5 * sway)
        pb["Chest"].rotation_euler = w2p_rot("Chest", rx_deg=2.2 * breath, ry_deg=1.0 * sway, rz_deg=2.5 * sway)
        pb["Neck"].rotation_euler = w2p_rot("Neck", rx_deg=-1.5 * breath, rz_deg=3.0 * math.sin(ph))
        pb["Head"].rotation_euler = w2p_rot("Head", rx_deg=-2.0 + 2.0 * breath, ry_deg=2.5 * math.sin(ph), rz_deg=6.5 * math.sin(ph))

        flick_l = 12.0 * max(0.0, math.sin(ph * 2.0 + 0.4)) ** 4
        flick_r = 10.0 * max(0.0, math.sin(ph * 2.0 - 1.3)) ** 4
        pb["Ear.L"].rotation_euler = w2p_rot("Ear.L", rx_deg=3.0 * breath + flick_l, ry_deg=4.0 * breath)
        pb["Ear.R"].rotation_euler = w2p_rot("Ear.R", rx_deg=3.0 * breath + flick_r, ry_deg=-4.0 * breath)

        for side, sgn in (("L", 1.0), ("R", -1.0)):
            pb[f"Shoulder.{side}"].rotation_euler = w2p_rot(f"Shoulder.{side}", ry_deg=10.0 * sgn)
            R_down = Euler((0.0, math.radians((48.0 - 2.0 * breath) * sgn), 0.0), 'XYZ').to_matrix()
            R_sw = Euler((math.radians(-4.0 + 2.5 * breath), 0.0, 0.0), 'XYZ').to_matrix()
            pb[f"UpperArm.{side}"].rotation_euler = w2p_mat(f"UpperArm.{side}", R_sw @ R_down)
            pb[f"Forearm.{side}"].rotation_euler = w2p_mat(f"Forearm.{side}", Euler((0.0, math.radians(6.0 * sgn), math.radians(-18.0 * sgn)), 'XYZ').to_matrix())
            pb[f"Hand.{side}"].rotation_euler = w2p_rot(f"Hand.{side}", ry_deg=6.0 * sgn)

            pb[f"Thigh.{side}"].rotation_euler = w2p_rot(f"Thigh.{side}", rx_deg=-4.0, ry_deg=-2.0 * sgn)
            pb[f"Shin.{side}"].rotation_euler = w2p_rot(f"Shin.{side}", rx_deg=8.0)
            pb[f"Foot.{side}"].rotation_euler = w2p_rot(f"Foot.{side}", rx_deg=-5.5)
            pb[f"Toe.{side}"].rotation_euler = (0, 0, 0)

        keyframe_all(f)

    # =========================================================================
    # 2 & 3. CAPY_WALK (Bipedal 32f) & CAPY_RUN (Bipedal 20f)
    # =========================================================================
    def bake_biped_loco(act_name, frames, thigh_amp, shin_amp, arm_amp, bob_z, lean_fwd):
        act = new_action(act_name)
        for f in range(1, frames + 2):
            phase = ((f - 1) / float(frames)) * 2.0 * math.pi
            s1, c1 = math.sin(phase), math.cos(phase)
            s2, c2 = math.sin(2.0 * phase), math.cos(2.0 * phase)

            pb["Hips"].location = w2p_loc("Hips", 0.015 * s1, 0.0, bob_z * (-c2))
            hips_rx = lean_fwd + 2.0 * c2
            pb["Hips"].rotation_euler = w2p_rot("Hips", rx_deg=hips_rx, ry_deg=-4.5 * s1, rz_deg=-7.5 * s1)

            pb["Spine"].rotation_euler = w2p_rot("Spine", rx_deg=lean_fwd * 0.45 - 1.2 * c2, ry_deg=2.5 * s1, rz_deg=4.5 * s1)
            pb["Chest"].rotation_euler = w2p_rot("Chest", rx_deg=lean_fwd * 0.55 - 1.5 * c2, ry_deg=3.0 * s1, rz_deg=8.5 * s1)
            pb["Neck"].rotation_euler = w2p_rot("Neck", rx_deg=-lean_fwd * 0.6 + 1.8 * s2, ry_deg=-1.5 * s1, rz_deg=-3.5 * s1)
            pb["Head"].rotation_euler = w2p_rot("Head", rx_deg=-lean_fwd * 0.7 + 3.0 * math.sin(2.0 * phase - 0.5), ry_deg=-2.5 * s1, rz_deg=-5.0 * s1)

            ear_flap = (9.0 if frames > 24 else 16.0) * math.sin(2.0 * phase - 1.1)
            pb["Ear.L"].rotation_euler = w2p_rot("Ear.L", rx_deg=ear_flap, ry_deg=4.5 * math.cos(2.0 * phase - 0.9))
            pb["Ear.R"].rotation_euler = w2p_rot("Ear.R", rx_deg=ear_flap, ry_deg=-4.5 * math.cos(2.0 * phase - 0.9))

            for side, ph in (("L", phase), ("R", phase + math.pi)):
                sp, cp = math.sin(ph), math.cos(ph)
                sgn = 1.0 if side == "L" else -1.0
                thigh_rx = -thigh_amp * sp - 3.0
                swing_lift = max(0.0, cp) ** 1.25
                cushion = max(0.0, math.sin(ph - 0.35)) * max(0.0, -cp)
                shin_rx = shin_amp * swing_lift + 10.0 * cushion + 4.0

                desired_foot_world_rx = -12.0 * max(0.0, sp) + 22.0 * max(0.0, -sp) + 10.0 * swing_lift
                foot_rx = desired_foot_world_rx - (hips_rx + thigh_rx + shin_rx)
                toe_rx = 15.0 * max(0.0, -sp) * max(0.0, -cp)

                pb[f"Thigh.{side}"].rotation_euler = w2p_rot(f"Thigh.{side}", rx_deg=thigh_rx, ry_deg=-2.0 * sgn)
                pb[f"Shin.{side}"].rotation_euler = w2p_rot(f"Shin.{side}", rx_deg=shin_rx)
                pb[f"Foot.{side}"].rotation_euler = w2p_rot(f"Foot.{side}", rx_deg=foot_rx)
                pb[f"Toe.{side}"].rotation_euler = w2p_rot(f"Toe.{side}", rx_deg=toe_rx)

            for side, sgn, arm_fwd in (("L", 1.0, -s1), ("R", -1.0, s1)):
                pb[f"Shoulder.{side}"].rotation_euler = w2p_rot(f"Shoulder.{side}", ry_deg=10.0 * sgn, rz_deg=4.5 * sgn * arm_fwd)
                drop_angle = 46.0 if frames > 24 else 38.0
                R_down = Euler((0.0, math.radians(drop_angle * sgn), 0.0), 'XYZ').to_matrix()
                R_swing = Euler((math.radians(-arm_amp * arm_fwd), 0.0, math.radians(-8.0 * sgn * arm_fwd)), 'XYZ').to_matrix()
                pb[f"UpperArm.{side}"].rotation_euler = w2p_mat(f"UpperArm.{side}", R_swing @ R_down)

                bend_deg = (22.0 if frames > 24 else 42.0) + 12.0 * max(0.0, arm_fwd)
                R_elbow = Euler((0.0, math.radians(6.0 * sgn), math.radians(-bend_deg * sgn)), 'XYZ').to_matrix()
                pb[f"Forearm.{side}"].rotation_euler = w2p_mat(f"Forearm.{side}", R_elbow)
                pb[f"Hand.{side}"].rotation_euler = w2p_mat(f"Hand.{side}", Euler((0.0, math.radians(8.0 * sgn), math.radians(-6.0 * sgn * c1)), 'XYZ').to_matrix())

            keyframe_all(f)
        return act

    act_walk = bake_biped_loco("Capy_Walk", frames=32, thigh_amp=27.0, shin_amp=36.0, arm_amp=24.0, bob_z=0.016, lean_fwd=3.5)
    act_run  = bake_biped_loco("Capy_Run",  frames=20, thigh_amp=38.0, shin_amp=52.0, arm_amp=38.0, bob_z=0.028, lean_fwd=9.0)

    # =========================================================================
    # 4. CAPY_JUMP (20f)
    # =========================================================================
    act_jump = new_action("Capy_Jump")
    for f in range(1, 22):
        ph = ((f - 1) / 20.0) * 2.0 * math.pi
        fl = math.sin(ph)
        pb["Hips"].location = w2p_loc("Hips", 0.0, 0.0, 0.025)
        pb["Hips"].rotation_euler = w2p_rot("Hips", rx_deg=-4.0)
        pb["Spine"].rotation_euler = w2p_rot("Spine", rx_deg=-3.0)
        pb["Chest"].rotation_euler = w2p_rot("Chest", rx_deg=-4.0)
        pb["Head"].rotation_euler = w2p_rot("Head", rx_deg=-6.0 + 2.0 * fl)
        pb["Ear.L"].rotation_euler = w2p_rot("Ear.L", rx_deg=-14.0 + 5.0 * fl, ry_deg=8.0)
        pb["Ear.R"].rotation_euler = w2p_rot("Ear.R", rx_deg=-14.0 + 5.0 * fl, ry_deg=-8.0)

        for side, sgn in (("L", 1.0), ("R", -1.0)):
            pb[f"Shoulder.{side}"].rotation_euler = w2p_rot(f"Shoulder.{side}", ry_deg=-6.0 * sgn)
            R_up = Euler((math.radians(-18.0), math.radians((18.0 + 4.0 * fl) * sgn), 0.0), 'XYZ').to_matrix()
            pb[f"UpperArm.{side}"].rotation_euler = w2p_mat(f"UpperArm.{side}", R_up)
            pb[f"Forearm.{side}"].rotation_euler = w2p_mat(f"Forearm.{side}", Euler((0.0, 0.0, math.radians(-26.0 * sgn)), 'XYZ').to_matrix())

            pb[f"Thigh.{side}"].rotation_euler = w2p_rot(f"Thigh.{side}", rx_deg=-34.0 + 4.0 * fl * sgn, ry_deg=-4.0 * sgn)
            pb[f"Shin.{side}"].rotation_euler = w2p_rot(f"Shin.{side}", rx_deg=54.0)
            pb[f"Foot.{side}"].rotation_euler = w2p_rot(f"Foot.{side}", rx_deg=12.0)

        keyframe_all(f)

    # =========================================================================
    # HELPER FOR QUADRUPED (4 PATAS) & SWIMMING POSES!
    # Let's check exact world transformations when torso pitches forward (~76 deg):
    # - In rest pose:
    #   Hips->Spine->Chest->Neck->Head points +Z (up), facing -Y (front).
    #   Rotating around World +X by +theta tips +Z forward toward -Y!
    #     Check R_x(+theta) on (0, 0, +1): y' = -sin(theta) (< 0 = -Y FRONT!), z' = cos(theta)!
    #   YES! So pitching Hips by +66 deg, Spine +8 deg, Chest +6 deg gives total chest pitch = +80 deg
    #   (body horizontal facing -Y!).
    #   Then to keep the Head horizontal looking forward (-Y) instead of looking down at the floor,
    #   Neck pitches -38 deg and Head pitches -42 deg (-38 - 42 = -80 deg -> cancels +80 deg so Head is level!).
    # - Now look at the ARMS (Front Legs in Quadruped!) attached to Chest (which is pitched +80 deg around +X):
    #   In Chest's pitched frame:
    #     Local +X*sgn is STILL World +X*sgn (because R_x leaves X unchanged!).
    #     If we rotate UpperArm around its parent's Y axis? Wait: let's compute UpperArm's EXACT local rotation
    #     from its accumulated parent world matrix M_parent so there is ZERO guesswork!!
    # =========================================================================
    def set_world_rot(bone_name, parent_world_delta, desired_world_delta):
        """
        Given parent's accumulated world rotation delta `parent_world_delta` (3x3 Matrix)
        and the bone's desired world rotation delta `desired_world_delta` (3x3 Matrix),
        the relative world delta is R_rel = parent_world_delta.inverted() @ desired_world_delta,
        mapped into `bone_name`'s rest basis B via B^-1 @ R_rel @ B!
        100% MATHEMATICALLY EXACT FOR ANY HIERARCHY DEPTH!
        """
        B = rest_mats[bone_name]
        R_rel = parent_world_delta.inverted() @ desired_world_delta
        pb[bone_name].rotation_euler = (B.inverted() @ R_rel @ B).to_euler('XYZ')
        return desired_world_delta

    def E(rx=0.0, ry=0.0, rz=0.0):
        return Euler((math.radians(rx), math.radians(ry), math.radians(rz)), 'XYZ').to_matrix()

    def apply_quad_or_swim_frame(
        hips_dz, hips_pitch, spine_pitch, chest_pitch, head_pitch, head_yaw,
        hips_roll, hips_yaw, ear_rx,
        fl_swing, fr_swing, hl_swing, hr_swing,
        fl_lift, fr_lift, hl_lift, hr_lift,
        is_swim=False
    ):
        pb["Hips"].location = w2p_loc("Hips", 0.0, 0.08 if not is_swim else 0.04, hips_dz)

        M_hips = set_world_rot("Hips", E(0, 0, 0), E(hips_pitch, hips_roll, hips_yaw))
        M_spine = set_world_rot("Spine", M_hips, E(hips_pitch + spine_pitch, hips_roll * 0.5, hips_yaw * 0.5))
        M_chest = set_world_rot("Chest", M_spine, E(hips_pitch + spine_pitch + chest_pitch, -hips_roll * 0.4, -hips_yaw * 0.5))
        # Lift Neck and Head so snout points straight forward horizontally in Quadruped & Swim!
        M_neck = set_world_rot("Neck", M_chest, E(22.0 + head_pitch * 0.5, 0.0, head_yaw * 0.4))
        M_head = set_world_rot("Head", M_neck, E(4.0 + head_pitch, 0.0, head_yaw))

        set_world_rot("Ear.L", M_head, M_head @ E(ear_rx, 5.0, 0.0))
        set_world_rot("Ear.R", M_head, M_head @ E(ear_rx, -5.0, 0.0))

        # FRONT LEGS (Arms in rest T-pose point along +X*sgn):
        # Rotating rest arm (+X*sgn, 0, 0) by R_y(82 * sgn) points it straight DOWN (0, 0, -1) under the shoulders!
        # Then pre-multiplying by E(swing_rx, 0, 0) swings the vertical front leg forward (rx < 0 -> -Y) and back (rx > 0 -> +Y)!
        for side, sgn, f_swing, f_lift in (("L", 1.0, fl_swing, fl_lift), ("R", -1.0, fr_swing, fr_lift)):
            M_sh = set_world_rot(f"Shoulder.{side}", M_chest, M_chest @ E(0.0, 18.0 * sgn, 0.0))
            down_deg = 85.0 if not is_swim else 68.0
            # UpperArm points straight down under the shoulders to touch Z=0!
            R_arm_base = E(-f_swing + 8.0 * f_lift, 0.0, 0.0) @ E(0.0, down_deg * sgn, -4.0 * sgn)
            M_ua = set_world_rot(f"UpperArm.{side}", M_sh, R_arm_base)

            elbow_rx = -f_swing + (30.0 * f_lift if not is_swim else 32.0 * f_lift + 12.0)
            R_fa = E(elbow_rx, 0.0, 0.0) @ E(0.0, 88.0 * sgn, 0.0)
            M_fa = set_world_rot(f"Forearm.{side}", M_ua, R_fa)

            paw_pitch = (-8.0 + 32.0 * f_lift) if not is_swim else (35.0 + 25.0 * f_lift)
            R_hand = E(paw_pitch, 0.0, 0.0) @ E(0.0, 82.0 * sgn, -18.0 * sgn)
            set_world_rot(f"Hand.{side}", M_fa, R_hand)

        # HIND LEGS (Rest pose ALREADY points straight down (0, 0, -1) with Foot pointing -Y!):
        # Because set_world_rot cancels M_hips (+68 deg), passing E(-h_swing, 0, 0) keeps hind legs
        # pointing straight DOWN to the ground regardless of Hips pitch!
        for side, sgn, h_swing, h_lift in (("L", 1.0, hl_swing, hl_lift), ("R", -1.0, hr_swing, hr_lift)):
            base_thigh = -10.0 if not is_swim else 28.0
            M_th = set_world_rot(f"Thigh.{side}", M_hips, E(base_thigh - h_swing, -3.0 * sgn, 0.0))
            shin_bend = (22.0 + 34.0 * h_lift) if not is_swim else (42.0 + 28.0 * h_lift)
            M_shn = set_world_rot(f"Shin.{side}", M_th, E(base_thigh - h_swing + shin_bend, 0.0, 0.0))
            foot_world = (24.0 * h_lift - 6.0 * h_swing / 25.0) if not is_swim else (48.0 + 20.0 * h_lift)
            M_ft = set_world_rot(f"Foot.{side}", M_shn, E(foot_world, 0.0, 0.0))
            set_world_rot(f"Toe.{side}", M_ft, E(foot_world + 8.0 * h_lift, 0.0, 0.0))

    # =========================================================================
    # 5. CAPY_QUAD_IDLE (48f — Relaxed standing on all 4 paws!)
    # =========================================================================
    act_q_idle = new_action("Capy_Quad_Idle")
    for f in range(1, 50):
        ph = ((f - 1) / 48.0) * 2.0 * math.pi
        br = math.sin(ph * 2.0)
        look = math.sin(ph)
        flick = 12.0 * max(0.0, math.sin(ph * 2.0 + 0.6)) ** 4
        apply_quad_or_swim_frame(
            hips_dz=0.014 + 0.004 * br,
            hips_pitch=70.0, spine_pitch=11.0 + 1.5 * br, chest_pitch=8.0 + 1.5 * br,
            head_pitch=2.0 * br, head_yaw=7.0 * look,
            hips_roll=1.2 * look, hips_yaw=1.5 * look,
            ear_rx=4.0 + flick,
            fl_swing=2.0, fr_swing=-2.0, hl_swing=-2.0, hr_swing=2.0,
            fl_lift=0.0, fr_lift=0.0, hl_lift=0.0, hr_lift=0.0,
            is_swim=False
        )
        keyframe_all(f)

    # =========================================================================
    # 6. CAPY_QUAD_WALK (28f — Diagonal 4-legged walk: FL+HR vs FR+HL)
    # =========================================================================
    act_q_walk = new_action("Capy_Quad_Walk")
    for f in range(1, 30):
        ph = ((f - 1) / 28.0) * 2.0 * math.pi
        # Diagonal gait with slight natural quadruped phase offset (0.35 rad)
        ph_fl = ph
        ph_fr = ph + math.pi
        ph_hr = ph + 0.35
        ph_hl = ph + math.pi + 0.35

        c2 = math.cos(2.0 * ph)
        s1 = math.sin(ph)
        apply_quad_or_swim_frame(
            hips_dz=0.016 + 0.010 * (-c2),
            hips_pitch=70.0 + 2.0 * c2,
            spine_pitch=11.0 - 1.5 * c2,
            chest_pitch=8.0 + 1.5 * c2,
            head_pitch=3.0 * math.sin(2.0 * ph - 0.5),
            head_yaw=-3.0 * s1,
            hips_roll=-3.5 * s1,
            hips_yaw=-4.5 * s1,
            ear_rx=8.0 * math.sin(2.0 * ph - 0.9),
            fl_swing=25.0 * math.sin(ph_fl),
            fr_swing=25.0 * math.sin(ph_fr),
            hl_swing=26.0 * math.sin(ph_hl),
            hr_swing=26.0 * math.sin(ph_hr),
            fl_lift=max(0.0, math.cos(ph_fl)) ** 1.3,
            fr_lift=max(0.0, math.cos(ph_fr)) ** 1.3,
            hl_lift=max(0.0, math.cos(ph_hl)) ** 1.3,
            hr_lift=max(0.0, math.cos(ph_hr)) ** 1.3,
            is_swim=False
        )
        keyframe_all(f)

    # =========================================================================
    # 7. CAPY_QUAD_RUN (16f — Energetic 4-legged bounding gallop!)
    # =========================================================================
    act_q_run = new_action("Capy_Quad_Run")
    for f in range(1, 18):
        ph = ((f - 1) / 16.0) * 2.0 * math.pi
        # Gallop: front leads slightly offset (0.45 rad), hind pair drives opposite phase (ph + pi)!
        ph_fl = ph
        ph_fr = ph + 0.50
        ph_hl = ph + math.pi
        ph_hr = ph + math.pi + 0.45

        s1, c1 = math.sin(ph), math.cos(ph)
        apply_quad_or_swim_frame(
            hips_dz=0.028 + 0.026 * s1,
            hips_pitch=68.0 - 8.0 * c1,
            spine_pitch=11.0 + 10.0 * c1,   # Dynamic spine flexion & extension!
            chest_pitch=8.0 + 6.0 * c1,
            head_pitch=-4.0 * c1,
            head_yaw=0.0,
            hips_roll=-2.0 * s1,
            hips_yaw=0.0,
            ear_rx=18.0 + 12.0 * s1,       # Ears streaming back in the wind!
            fl_swing=38.0 * math.sin(ph_fl),
            fr_swing=38.0 * math.sin(ph_fr),
            hl_swing=40.0 * math.sin(ph_hl),
            hr_swing=40.0 * math.sin(ph_hr),
            fl_lift=max(0.0, math.cos(ph_fl)) ** 1.2,
            fr_lift=max(0.0, math.cos(ph_fr)) ** 1.2,
            hl_lift=max(0.0, math.cos(ph_hl)) ** 1.2,
            hr_lift=max(0.0, math.cos(ph_hr)) ** 1.2,
            is_swim=False
        )
        keyframe_all(f)

    # =========================================================================
    # 8. CAPY_SWIM (28f — Semi-aquatic Capybara paddling with nose & ears above water!)
    # =========================================================================
    act_swim = new_action("Capy_Swim")
    for f in range(1, 30):
        ph = ((f - 1) / 28.0) * 2.0 * math.pi
        s1 = math.sin(ph)
        c2 = math.cos(2.0 * ph)
        apply_quad_or_swim_frame(
            hips_dz=0.020 + 0.010 * s1,
            hips_pitch=58.0,               # Slightly buoyant hindquarters, chest & head high!
            spine_pitch=8.0,
            chest_pitch=4.0,
            head_pitch=-8.0 + 2.5 * c2,    # Snout, eyes, and ears held proudly above the river surface!
            head_yaw=-3.0 * s1,
            hips_roll=-4.0 * s1,
            hips_yaw=-5.0 * s1,
            ear_rx=6.0 + 4.0 * c2,
            fl_swing=32.0 * math.sin(ph),
            fr_swing=32.0 * math.sin(ph + math.pi),
            hl_swing=30.0 * math.sin(ph + math.pi + 0.4),
            hr_swing=30.0 * math.sin(ph + 0.4),
            fl_lift=max(0.0, math.cos(ph)),
            fr_lift=max(0.0, math.cos(ph + math.pi)),
            hl_lift=max(0.0, math.cos(ph + math.pi + 0.4)),
            hr_lift=max(0.0, math.cos(ph + 0.4)),
            is_swim=True
        )
        keyframe_all(f)

    # Keep Actions clean without overlapping unmuted NLA strips (so each Action bakes independently in FBX!)
    arm_obj.animation_data.action = act_idle
    bpy.ops.object.mode_set(mode='OBJECT')
    return act_q_walk, act_swim


def render_quad_check(arm_obj, act_q_walk):
    """Quick 3-second render of Quadruped pose to visually verify all 4 paws & head angle."""
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.cycles.samples = 10
    sc.cycles.use_denoising = True
    sc.render.resolution_x = 640
    sc.render.resolution_y = 480

    world = bpy.data.worlds.new("CheckWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.20, 0.25, 0.32, 1.0)
    sc.world = world

    bpy.ops.mesh.primitive_plane_add(size=3.0, location=(0, 0, 0))
    fl = bpy.context.active_object

    ld = bpy.data.lights.new("Sun", 'SUN')
    ld.energy = 3.5
    lo = bpy.data.objects.new("Sun", ld)
    sc.collection.objects.link(lo)
    lo.rotation_euler = (math.radians(50), 0, math.radians(-35))

    cd = bpy.data.cameras.new("Cam")
    co = bpy.data.objects.new("Cam", cd)
    sc.collection.objects.link(co)
    co.location = (-1.15, -1.25, 0.58)
    target = bpy.data.objects.new("Tgt", None)
    sc.collection.objects.link(target)
    target.location = (0, -0.05, 0.28)
    tr = co.constraints.new(type='TRACK_TO')
    tr.target = target
    tr.track_axis = 'TRACK_NEGATIVE_Z'
    tr.up_axis = 'UP_Y'
    sc.camera = co

    arm_obj.animation_data.action = act_q_walk
    sc.frame_set(6)
    sc.render.filepath = os.path.join(bcw.OUT_DIR, "render_05_quadrupede_check.png")
    bpy.ops.render.render(write_still=True)

    # Clean temporary studio objects before FBX export
    for o in (fl, lo, co, target):
        bpy.data.objects.remove(o, do_unlink=True)
    arm_obj.animation_data.action = bpy.data.actions["Capy_Idle"]
    sc.frame_set(1)


def main():
    bcw.clear_scene()
    bpy.ops.import_scene.fbx(filepath=bcw.SRC_FBX)
    for img in list(bpy.data.images):
        bpy.data.images.remove(img)
    for mat in list(bpy.data.materials):
        bpy.data.materials.remove(mat)

    mesh_obj = bpy.data.objects["LouPoly"]
    mesh_obj.name = "Capivara_Malha"
    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.shade_smooth()

    m = mesh_obj.data
    coords_raw = np.array([v.co[:] for v in m.vertices], dtype=np.float32)

    src_tex = os.path.join(bcw.OUT_DIR, "capivara_albedo_2k.png")
    dst_tex = os.path.join(UNITY_CAPY_DIR, "Tex_Capivara_Albedo_2K.png")
    if not os.path.exists(src_tex):
        norms_raw = np.array([v.normal[:] for v in m.vertices], dtype=np.float32)
        eye_l = bcw.detect_eye_centers(coords_raw, norms_raw)
        bcw.generate_capybara_albedo_2k(m, eye_l, src_tex)
    shutil.copy2(src_tex, dst_tex)
    bcw.apply_material(mesh_obj, dst_tex)

    raw_height = float(coords_raw[:, 2].max() - coords_raw[:, 2].min())
    z_shift = -float(coords_raw[:, 2].min())
    scale_f = 0.82 / raw_height

    for v in m.vertices:
        v.co.x *= scale_f
        v.co.y *= scale_f
        v.co.z = (v.co.z + z_shift) * scale_f
    m.update()

    arm_obj = bcw.build_armature(scale_f, z_shift)
    bcw.bind_and_refine_weights(mesh_obj, arm_obj, scale_f, z_shift)
    act_q_walk, act_swim = bake_all_8_game_animations(arm_obj)
    render_quad_check(arm_obj, act_q_walk)

    bpy.ops.object.select_all(action='DESELECT')
    mesh_obj.select_set(True)
    arm_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    fbx_out = os.path.join(UNITY_CAPY_DIR, "Capivara_Playable_082m.fbx")
    bpy.ops.export_scene.fbx(
        filepath=fbx_out,
        use_selection=True,
        object_types={'ARMATURE', 'MESH'},
        use_mesh_modifiers=True,
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        path_mode='AUTO'
    )
    print("Exported 8-clip Capybara FBX:", fbx_out)


if __name__ == "__main__":
    main()
