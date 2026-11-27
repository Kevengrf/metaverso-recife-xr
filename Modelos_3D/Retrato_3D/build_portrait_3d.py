import bpy
import bmesh
import math
import random
from mathutils import Vector

# ==============================================================================
# RETRATO 3D DE ALTA QUALIDADE NO BLENDER 5.3 — VERSÃO 2 (REFINADA)
# Baseado nas 4 vistas de referência (Frente, Perfil Dir, Costas, Perfil Esq)
# Coordenadas: Z para cima, frente olhando para -Y, escala real em metros
# ==============================================================================

OUTPUT_DIR = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/Modelos_3D/Retrato_3D"
BLEND_PATH = f"{OUTPUT_DIR}/Moca_Retrato_3D.blend"
GLB_PATH = f"{OUTPUT_DIR}/Moca_Retrato_3D.glb"
HEAD_DZ = -0.038  # Proporção anatômica exata do pescoço (fiel à IMG_6310 e IMG_6311)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def set_smooth(obj):
    if obj.type == 'MESH' and obj.data:
        mesh = obj.data
        mesh.polygons.foreach_set("use_smooth", [True] * len(mesh.polygons))
        mesh.update()


def add_subsurf(obj, levels=2, render_levels=2):
    mod = obj.modifiers.new(name="Subsurf", type='SUBSURF')
    mod.levels = levels
    mod.render_levels = render_levels
    return mod


def link_obj(obj):
    bpy.context.scene.collection.objects.link(obj)
    return obj


def gauss(val, center, sigma):
    d = (val - center) / sigma
    return math.exp(-0.5 * d * d)


def clamp(v, lo, hi):
    return max(lo, min(hi, v))


def smoothstep(edge0, edge1, x):
    t = clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def lerp(a, b, t):
    return a + (b - a) * t


# ==============================================================================
# MATERIAIS PBR CALIBRADOS PARA AgX (CORES RICAS E NATURAIS)
# ==============================================================================

def create_materials():
    mats = {}

    # 1. Pele Morena Clara / Parda Dourada (calibrada EXATAMENTE com a foto facial sem óculos!)
    m_skin = bpy.data.materials.new("Mat_Pele_Realista")
    m_skin.use_nodes = True
    nt = m_skin.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.48
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.30
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.22
    if "Subsurface Scale" in bsdf.inputs:
        bsdf.inputs["Subsurface Scale"].default_value = 0.007
    if "Subsurface Radius" in bsdf.inputs:
        bsdf.inputs["Subsurface Radius"].default_value = (1.0, 0.35, 0.18)

    tc = nt.nodes.new("ShaderNodeTexCoord")
    noise_col = nt.nodes.new("ShaderNodeTexNoise")
    noise_col.inputs["Scale"].default_value = 14.0
    noise_col.inputs["Detail"].default_value = 5.0
    ramp_col = nt.nodes.new("ShaderNodeValToRGB")
    ramp_col.color_ramp.elements[0].position = 0.20
    ramp_col.color_ramp.elements[0].color = (0.270, 0.095, 0.068, 1.0)
    ramp_col.color_ramp.elements[1].position = 0.80
    ramp_col.color_ramp.elements[1].color = (0.335, 0.125, 0.088, 1.0)
    nt.links.new(tc.outputs["Object"], noise_col.inputs["Vector"])
    nt.links.new(noise_col.outputs["Fac"], ramp_col.inputs["Fac"])
    nt.links.new(ramp_col.outputs["Color"], bsdf.inputs["Base Color"])

    # Micro-poros sutis
    noise_pore = nt.nodes.new("ShaderNodeTexNoise")
    noise_pore.inputs["Scale"].default_value = 280.0
    noise_pore.inputs["Detail"].default_value = 6.0
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.020
    bump.inputs["Distance"].default_value = 0.0007
    nt.links.new(tc.outputs["Object"], noise_pore.inputs["Vector"])
    nt.links.new(noise_pore.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])

    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    mats["skin"] = m_skin

    # 1b. Pele do Rosto com Projeção Fotográfica Real (foto limpa sem óculos + blend suave com a pele!)
    m_face = bpy.data.materials.new("Mat_Rosto_Foto_Real")
    m_face.use_nodes = True
    nt = m_face.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.46
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.30
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.18
    if "Subsurface Scale" in bsdf.inputs:
        bsdf.inputs["Subsurface Scale"].default_value = 0.006
    if "Subsurface Radius" in bsdf.inputs:
        bsdf.inputs["Subsurface Radius"].default_value = (1.0, 0.35, 0.18)

    uv_node = nt.nodes.new("ShaderNodeTexCoord")
    img_node = nt.nodes.new("ShaderNodeTexImage")
    face_img = bpy.data.images.load(f"{OUTPUT_DIR}/face_albedo_aligned.png")
    face_img.pack()
    img_node.image = face_img
    img_node.extension = 'CLIP'

    mix_col = nt.nodes.new("ShaderNodeMix")
    mix_col.data_type = 'RGBA'
    mix_col.inputs["A"].default_value = (0.302, 0.108, 0.077, 1.0)
    nt.links.new(uv_node.outputs["UV"], img_node.inputs["Vector"])
    nt.links.new(img_node.outputs["Alpha"], mix_col.inputs["Factor"])
    nt.links.new(img_node.outputs["Color"], mix_col.inputs["B"])
    nt.links.new(mix_col.outputs["Result"], bsdf.inputs["Base Color"])

    # Micro-poros sutis
    npore = nt.nodes.new("ShaderNodeTexNoise")
    npore.inputs["Scale"].default_value = 280.0
    npore.inputs["Detail"].default_value = 5.0
    fbump = nt.nodes.new("ShaderNodeBump")
    fbump.inputs["Strength"].default_value = 0.018
    fbump.inputs["Distance"].default_value = 0.0006
    nt.links.new(uv_node.outputs["Object"], npore.inputs["Vector"])
    nt.links.new(npore.outputs["Fac"], fbump.inputs["Height"])
    nt.links.new(fbump.outputs["Normal"], bsdf.inputs["Normal"])

    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    mats["face_photo"] = m_face

    # 2. Lábios (Rosado-amarronzado natural hidratado, fiel à IMG_6314)
    m_lips = bpy.data.materials.new("Mat_Labios")
    m_lips.use_nodes = True
    bsdf = m_lips.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.24, 0.088, 0.075, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.32
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.28
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.16
        bsdf.inputs["Coat Roughness"].default_value = 0.24
    mats["lips"] = m_lips

    # 2b. Dentes (Esmalte natural levemente marfim, nunca branco artificial estourado)
    m_teeth = bpy.data.materials.new("Mat_Dentes")
    m_teeth.use_nodes = True
    bsdf = m_teeth.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.82, 0.78, 0.71, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.14
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.22
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.65
        bsdf.inputs["Coat Roughness"].default_value = 0.06
    mats["teeth"] = m_teeth

    # 2c. Interior da boca (escuro rosado-vinho natural)
    m_mouth_in = bpy.data.materials.new("Mat_Boca_Interior")
    m_mouth_in.use_nodes = True
    bsdf = m_mouth_in.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.045, 0.012, 0.014, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.45
    mats["mouth_inner"] = m_mouth_in

    # 3. Cabelo Cacheado Preto / Castanho Muito Escuro Natural (SEM brilho metálico!)
    m_hair = bpy.data.materials.new("Mat_Cabelo_Cacheado")
    m_hair.use_nodes = True
    nt = m_hair.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.007, 0.005, 0.004, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.52
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.22
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.05
        bsdf.inputs["Coat Roughness"].default_value = 0.38
    if "Sheen Weight" in bsdf.inputs:
        bsdf.inputs["Sheen Weight"].default_value = 0.08
    mats["hair"] = m_hair

    # 3b. Calota base texturizada com micro-cachos para fundo escuro natural
    m_hair_cap = bpy.data.materials.new("Mat_Cabelo_Base")
    m_hair_cap.use_nodes = True
    nt = m_hair_cap.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.005, 0.004, 0.003, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.72
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.12
    tc = nt.nodes.new("ShaderNodeTexCoord")
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.inputs["Scale"].default_value = 120.0
    bmp = nt.nodes.new("ShaderNodeBump")
    bmp.inputs["Strength"].default_value = 0.65
    bmp.inputs["Distance"].default_value = 0.005
    nt.links.new(tc.outputs["Object"], vor.inputs["Vector"])
    nt.links.new(vor.outputs["Distance"], bmp.inputs["Height"])
    nt.links.new(bmp.outputs["Normal"], bsdf.inputs["Normal"])
    mats["hair_cap"] = m_hair_cap

    # 4. Sobrancelhas / Cílios
    m_brow = bpy.data.materials.new("Mat_Sobrancelha")
    m_brow.use_nodes = True
    bsdf = m_brow.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.012, 0.008, 0.006, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.65
    mats["brow"] = m_brow

    # 5. Esclerótica (Branco do olho suave natural)
    m_sclera = bpy.data.materials.new("Mat_Olho_Esclerotica")
    m_sclera.use_nodes = True
    bsdf = m_sclera.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.76, 0.72, 0.68, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.08
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.6
        bsdf.inputs["Coat Roughness"].default_value = 0.03
    mats["sclera"] = m_sclera

    # 6. Íris Castanho Escuro Expressivo
    m_iris = bpy.data.materials.new("Mat_Olho_Iris")
    m_iris.use_nodes = True
    bsdf = m_iris.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.038, 0.016, 0.007, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.05
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.9
        bsdf.inputs["Coat Roughness"].default_value = 0.015
    mats["iris"] = m_iris

    # 7. Pupila Preta
    m_pupil = bpy.data.materials.new("Mat_Olho_Pupila")
    m_pupil.use_nodes = True
    bsdf = m_pupil.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.001, 0.001, 0.001, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.01
    mats["pupil"] = m_pupil

    # 8. Pinta / Sinal no Rosto
    m_mole = bpy.data.materials.new("Mat_Pinta")
    m_mole.use_nodes = True
    bsdf = m_mole.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.035, 0.016, 0.009, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.45
    mats["mole"] = m_mole

    # 9. Armação de Óculos (Acetato Tartaruga Escuro Quase Preto)
    m_frame = bpy.data.materials.new("Mat_Oculos_Armacao")
    m_frame.use_nodes = True
    nt = m_frame.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    bsdf.inputs["Roughness"].default_value = 0.16
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.55
        bsdf.inputs["Coat Roughness"].default_value = 0.08
    tc = nt.nodes.new("ShaderNodeTexCoord")
    ns = nt.nodes.new("ShaderNodeTexNoise")
    ns.inputs["Scale"].default_value = 55.0
    ns.inputs["Detail"].default_value = 4.0
    rmp = nt.nodes.new("ShaderNodeValToRGB")
    rmp.color_ramp.elements[0].position = 0.40
    rmp.color_ramp.elements[0].color = (0.008, 0.005, 0.004, 1.0)
    rmp.color_ramp.elements[1].position = 0.78
    rmp.color_ramp.elements[1].color = (0.065, 0.025, 0.009, 1.0)
    nt.links.new(tc.outputs["Object"], ns.inputs["Vector"])
    nt.links.new(ns.outputs["Fac"], rmp.inputs["Fac"])
    nt.links.new(rmp.outputs["Color"], bsdf.inputs["Base Color"])
    mats["glasses_frame"] = m_frame

    # 10. Lentes dos Óculos (Cristalinas com anti-reflexo azulado sutil — sem turvar os olhos!)
    m_lens = bpy.data.materials.new("Mat_Oculos_Lente")
    m_lens.use_nodes = True
    nt = m_lens.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    mix = nt.nodes.new("ShaderNodeMixShader")
    transp = nt.nodes.new("ShaderNodeBsdfTransparent")
    transp.inputs["Color"].default_value = (0.98, 0.99, 1.0, 1.0)
    glossy = nt.nodes.new("ShaderNodeBsdfGlossy")
    glossy.inputs["Color"].default_value = (0.45, 0.68, 1.0, 1.0)
    glossy.inputs["Roughness"].default_value = 0.03
    fresnel = nt.nodes.new("ShaderNodeLayerWeight")
    fresnel.inputs["Blend"].default_value = 0.08
    nt.links.new(fresnel.outputs["Facing"], mix.inputs["Fac"])
    nt.links.new(transp.outputs["BSDF"], mix.inputs[1])
    nt.links.new(glossy.outputs["BSDF"], mix.inputs[2])
    nt.links.new(mix.outputs["Shader"], out.inputs["Surface"])
    mats["glasses_lens"] = m_lens

    # 11. Blusa Regata Canelada Azul-Royal Profundo (fiel às 4 fotos!)
    m_blouse = bpy.data.materials.new("Mat_Blusa_Azul_Canelada")
    m_blouse.use_nodes = True
    nt = m_blouse.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.84
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.15
    if "Sheen Weight" in bsdf.inputs:
        bsdf.inputs["Sheen Weight"].default_value = 0.30
        bsdf.inputs["Sheen Roughness"].default_value = 0.65

    tc = nt.nodes.new("ShaderNodeTexCoord")
    wave = nt.nodes.new("ShaderNodeTexWave")
    wave.wave_type = 'BANDS'
    wave.bands_direction = 'X'
    wave.wave_profile = 'SIN'
    wave.inputs["Scale"].default_value = 62.0
    wave.inputs["Distortion"].default_value = 0.35
    wave.inputs["Detail"].default_value = 1.5

    ramp_blue = nt.nodes.new("ShaderNodeValToRGB")
    ramp_blue.color_ramp.elements[0].position = 0.15
    ramp_blue.color_ramp.elements[0].color = (0.008, 0.024, 0.155, 1.0)
    ramp_blue.color_ramp.elements[1].position = 0.85
    ramp_blue.color_ramp.elements[1].color = (0.018, 0.052, 0.265, 1.0)

    bump_rib = nt.nodes.new("ShaderNodeBump")
    bump_rib.inputs["Strength"].default_value = 0.22
    bump_rib.inputs["Distance"].default_value = 0.002

    nt.links.new(tc.outputs["Object"], wave.inputs["Vector"])
    nt.links.new(wave.outputs["Fac"], ramp_blue.inputs["Fac"])
    nt.links.new(ramp_blue.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(wave.outputs["Fac"], bump_rib.inputs["Height"])
    nt.links.new(bump_rib.outputs["Normal"], bsdf.inputs["Normal"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    mats["blouse"] = m_blouse

    # 12. Calça Preta Social Profunda
    m_pants = bpy.data.materials.new("Mat_Calca_Preta")
    m_pants.use_nodes = True
    bsdf = m_pants.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.007, 0.007, 0.009, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.80
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.15
    if "Sheen Weight" in bsdf.inputs:
        bsdf.inputs["Sheen Weight"].default_value = 0.18
    mats["pants"] = m_pants

    # 13. Prata Polida (Colar, Brincos, Relógio)
    m_silver = bpy.data.materials.new("Mat_Prata_Polida")
    m_silver.use_nodes = True
    bsdf = m_silver.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.88, 0.90, 0.93, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.98
    bsdf.inputs["Roughness"].default_value = 0.10
    mats["silver"] = m_silver

    # 14. Pedra Ponto de Luz
    m_gem = bpy.data.materials.new("Mat_Pingente_Cristal")
    m_gem.use_nodes = True
    bsdf = m_gem.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.98, 0.99, 1.0, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.02
    bsdf.inputs["IOR"].default_value = 2.2
    if "Transmission Weight" in bsdf.inputs:
        bsdf.inputs["Transmission Weight"].default_value = 0.95
    if "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = (0.95, 0.97, 1.0, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 0.45
    mats["gem"] = m_gem

    return mats


# ==============================================================================
# UTILITÁRIO DE TUBO SUAVE
# ==============================================================================

def create_tube_along_points(name, points, radius, closed=False, mat=None, segments=10):
    bm = bmesh.new()
    n = len(points)
    rings = []
    for i in range(n):
        p = Vector(points[i])
        if closed:
            p_prev = Vector(points[(i - 1) % n])
            p_next = Vector(points[(i + 1) % n])
            tangent = (p_next - p_prev).normalized()
        else:
            if i == 0:
                tangent = (Vector(points[1]) - p).normalized()
            elif i == n - 1:
                tangent = (p - Vector(points[-2])).normalized()
            else:
                tangent = (Vector(points[i + 1]) - Vector(points[i - 1])).normalized()

        # Transporte paralelo (evita torções de 180 graus nos cantos dos aros dos óculos!)
        if i == 0:
            ref = Vector((0, -1, 0)) if abs(tangent.y) < 0.90 else Vector((0, 0, 1))
            binorm = tangent.cross(ref).normalized()
            norm = binorm.cross(tangent).normalized()
            prev_binorm = binorm
        else:
            # Projetar binormal anterior no plano ortogonal à nova tangente
            binorm = (prev_binorm - tangent * prev_binorm.dot(tangent))
            if binorm.length < 1e-6:
                ref = Vector((0, -1, 0)) if abs(tangent.y) < 0.90 else Vector((0, 0, 1))
                binorm = tangent.cross(ref)
            binorm.normalize()
            norm = binorm.cross(tangent).normalized()
            prev_binorm = binorm

        ring = []
        for k in range(segments):
            ang = (k / segments) * 2.0 * math.pi
            offset = (binorm * math.cos(ang) + norm * math.sin(ang)) * radius
            ring.append(bm.verts.new(p + offset))
        rings.append(ring)

    count = n if closed else n - 1
    for i in range(count):
        inext = (i + 1) % n
        for k in range(segments):
            kn = (k + 1) % segments
            bm.faces.new((rings[i][k], rings[i][kn], rings[inext][kn], rings[inext][k]))

    if not closed:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    if mat:
        obj.data.materials.append(mat)
    set_smooth(obj)
    link_obj(obj)
    return obj


# ==============================================================================
# 1. FUNÇÃO CONTÍNUA DO CORPO + PESCOÇO + CABEÇA (ZERO COSTURA / ZERO DEGRAU!)
# ==============================================================================

def eval_torso_point(z, theta):
    """Superfície do corpo/torso para Z em [0.00, 0.725]."""
    sx = math.sin(theta)
    sy = -math.cos(theta)  # -1 frente, +1 costas

    if z < 0.27:
        u = z / 0.27
        rx = 0.208 - 0.030 * smoothstep(0.0, 1.0, u)
        ry_f = 0.132 - 0.014 * u
        ry_b = 0.152 - 0.022 * u
        cy = 0.010
    elif z < 0.58:
        u = (z - 0.27) / 0.31
        rx = 0.178 + 0.020 * smoothstep(0.0, 0.85, u) - 0.008 * smoothstep(0.85, 1.0, u)
        ry_f = 0.118 - 0.018 * u
        ry_b = 0.130 - 0.016 * u
        cy = 0.010 - 0.002 * u
    elif z < 0.635:
        # Ombros/Trapézio -> Base do pescoço (suave!)
        u = (z - 0.58) / 0.055
        s = smoothstep(0.0, 1.0, u)
        rx = lerp(0.190, 0.064, s)
        ry_f = lerp(0.100, 0.058, s)
        ry_b = lerp(0.114, 0.066, s)
        cy = lerp(0.008, 0.022, s)
    else:
        # Pescoço anatômico proporcional subindo até dentro da base da cabeça (Z = 0.725)
        u = clamp((z - 0.635) / 0.090, 0.0, 1.0)
        rx = 0.064 - 0.004 * math.sin(u * math.pi)
        ry_f = 0.058 - 0.003 * math.sin(u * math.pi)
        ry_b = 0.066 - 0.003 * math.sin(u * math.pi)
        cy = lerp(0.022, 0.024, u)

    ry = ry_f if sy < 0.0 else ry_b
    x = rx * sx
    y = cy + ry * sy

    # Busto curvilíneo natural (fiel aos perfis IMG_6311 e IMG_6313)
    if 0.285 <= z <= 0.565 and sy < 0.15:
        front_mask = smoothstep(0.15, -0.40, sy)
        z_bust = gauss(z, 0.425, 0.066)
        dual = 0.70 * gauss(abs(x), 0.075, 0.062) + 0.36 * gauss(x, 0.0, 0.066)
        y -= 0.104 * z_bust * dual * front_mask
        x += (0.016 if x > 0 else -0.016) * z_bust * gauss(abs(x), 0.12, 0.06) * front_mask

    # Escápulas/coluna nas costas
    if 0.32 <= z <= 0.59 and sy > 0.3:
        back_mask = smoothstep(0.3, 0.85, sy)
        y -= 0.007 * gauss(x, 0.0, 0.025) * gauss(z, 0.47, 0.11) * back_mask

    # Clavículas sutis no colo
    if 0.565 <= z <= 0.620 and sy < -0.2:
        clav = gauss(z, 0.595, 0.009) * gauss(abs(x), 0.070, 0.042) * smoothstep(-0.2, -0.7, sy)
        y -= 0.004 * clav

    return x, y


def build_head_and_lips(mats):
    """
    Escultura anatômica de alta fidelidade usando volumes SDF / Metaballs anatômicos
    convertidos em malha contínua + Voxel Remesh + Smooth + Sculpting fino de precisão:
    - Crânio + Mandíbula (com ângulo gonial real) + Queixo arredondado feminino + Pescoço
      FUNDIDOS em uma única malha orgânica sem costura nem bico!
    - Maxila convexa (cilindro dental natural sem depressão artificial sob o nariz)
    - Maçãs do rosto elevadas pelo sorriso + sulcos nasolabiais suaves (IMG_6314)
    - Nariz macio e arredondado com asas bem definidas e narinas
    - Sorriso radiante com lábios 3D e arcada dentária superior contínua
    """
    # 1. Escultura volumétrica SDF real via OpenVDB Voxel Remesh no Blender 5.3!
    # Cada bloco anatômico tem dimensões milimetricamente exatas (sem distorção de raio de Metaball)
    # e o OpenVDB Voxel Remesh + Smooth funde crânio, maxila, mandíbula, queixo e pescoço
    # em UMA ÚNICA malha contínua orgânica, sem bico, sem degrau e sem costura!
    from mathutils import Euler, Matrix
    bm_vol = bmesh.new()

    def add_ellipsoid(loc, rad_xyz, rot_xyz=(0.0, 0.0, 0.0), u=24, v=16):
        ret = bmesh.ops.create_uvsphere(bm_vol, u_segments=u, v_segments=v, radius=1.0)
        rot_m = Euler(rot_xyz, 'XYZ').to_matrix().to_4x4()
        rx, ry, rz = rad_xyz
        lx, ly, lz = loc
        for vert in ret["verts"]:
            p = Vector((vert.co.x * rx, vert.co.y * ry, vert.co.z * rz))
            p = rot_m @ p
            vert.co = Vector((p.x + lx, p.y + ly, p.z + lz))

    # --- BLOCOS ANATÔMICOS CALIBRADOS PARA FORMATO DE ROSTO OVAL-FEMININO COM TESTA PROPORCIONAL ---
    # 1. Neurocrânio (levemente mais compacto no topo para testa natural, não grande!)
    add_ellipsoid((0.0,  0.016, 0.858), (0.077, 0.094, 0.074))
    # 2. Testa oval delicada e mais baixa
    add_ellipsoid((0.0, -0.020, 0.869), (0.062, 0.064, 0.044))
    # 3. Bloco facial oval-coração contínuo (rosto liso, feminino e bem desenhado!)
    add_ellipsoid((0.0, -0.028, 0.818), (0.068, 0.064, 0.064))
    # 4. Maxila / região bucal convexa suave
    add_ellipsoid((0.0, -0.044, 0.775), (0.046, 0.046, 0.032))

    # 5. Bochechas suaves afinando delicadamente em oval até o queixo feminino (ZERO aspecto quadrado!)
    for s in (-1, 1):
        add_ellipsoid((s * 0.032, -0.032, 0.812), (0.038, 0.046, 0.040))
        add_ellipsoid((s * 0.028, -0.020, 0.778), (0.034, 0.042, 0.038))
        add_ellipsoid((s * 0.038,  0.004, 0.785), (0.028, 0.040, 0.042), rot_xyz=(0.22, 0.0, s * -0.15))
        add_ellipsoid((s * 0.018, -0.034, 0.752), (0.028, 0.038, 0.025), rot_xyz=(0.05, 0.0, s * 0.32))

    # 6. Queixo oval feminino delicado (afina suavemente como nas 3 fotos novas!)
    add_ellipsoid((0.0, -0.048, 0.740), (0.029, 0.034, 0.024))
    # 7. Plano submentoniano suave conectando ao pescoço
    add_ellipsoid((0.0, -0.010, 0.744), (0.044, 0.044, 0.024))

    # 8. Pescoço elegante fundido diretamente na base da mandíbula e nuca
    add_ellipsoid((0.0,  0.022, 0.715), (0.052, 0.054, 0.068), rot_xyz=(0.08, 0.0, 0.0))
    add_ellipsoid((0.0,  0.018, 0.665), (0.068, 0.064, 0.048))
    add_ellipsoid((0.0,  0.012, 0.638), (0.112, 0.080, 0.036))

    # 9. Nariz delicado e proporcional (acompanhando exatamente o nariz real projetado!)
    add_ellipsoid((0.0, -0.084, 0.832), (0.010, 0.016, 0.022), rot_xyz=(0.24, 0.0, 0.0))
    add_ellipsoid((0.0, -0.094, 0.808), (0.015, 0.018, 0.013))
    for s in (-1, 1):
        add_ellipsoid((s * 0.013, -0.086, 0.803), (0.011, 0.012, 0.009))

    bmesh.ops.recalc_face_normals(bm_vol, faces=bm_vol.faces)
    raw_mesh = bpy.data.meshes.new("Cabeca_Vol_Raw")
    bm_vol.to_mesh(raw_mesh)
    bm_vol.free()

    head_tmp = bpy.data.objects.new("Cabeca_SDF_Temp", raw_mesh)
    link_obj(head_tmp)

    # Aplicar OpenVDB Voxel Remesh (SDF real!) + Smooth orgânico
    rem = head_tmp.modifiers.new("Voxel_SDF", 'REMESH')
    rem.mode = 'VOXEL'
    rem.voxel_size = 0.0028
    rem.use_smooth_shade = True

    sm = head_tmp.modifiers.new("Smooth_SDF", 'SMOOTH')
    sm.factor = 0.5
    sm.iterations = 42

    # Assar o resultado do OpenVDB SDF em malha definitiva
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = head_tmp.evaluated_get(depsgraph)
    mesh = bpy.data.meshes.new_from_object(eval_obj)

    bpy.data.objects.remove(head_tmp, do_unlink=True)
    bpy.data.meshes.remove(raw_mesh, do_unlink=True)

    # Escultura fina de precisão + Projeção UV fotográfica frontal calibrada na malha SDF!
    bm = bmesh.new()
    bm.from_mesh(mesh)
    uv_layer = bm.loops.layers.uv.new("UVMap")

    for v in bm.verts:
        x, y, z = v.co.x, v.co.y, v.co.z
        if y < -0.04:
            # Concavidade suave das órbitas oculares (para os olhos fototexturizados terem profundidade 3D real!)
            eye_sock = gauss(z, 0.844, 0.012) * (gauss(x, 0.0315, 0.016) + gauss(x, -0.0315, 0.016))
            v.co.y += 0.0065 * eye_sock
            # Narinas sutis na base do nariz
            nostrils = gauss(z, 0.797, 0.0036) * (gauss(x, 0.0105, 0.0042) + gauss(x, -0.0105, 0.0042))
            v.co.y += 0.0055 * nostrils
            # Relevo 3D suave dos lábios carnudos fechados (casando EXATAMENTE com a foto sem óculos!)
            upper_lip = gauss(z, 0.7755, 0.0055) * gauss(x, 0.0, 0.022)
            mouth_sep = gauss(z, 0.7705, 0.0022) * gauss(x, 0.0, 0.024)
            lower_lip = gauss(z, 0.7645, 0.0060) * gauss(x, 0.0, 0.021)
            v.co.y -= 0.0065 * upper_lip + 0.0075 * lower_lip
            v.co.y += 0.0035 * mouth_sep
            # Sulco mentolabial suave abaixo do lábio inferior
            mento = gauss(z, 0.753, 0.0055) * gauss(x, 0.0, 0.022)
            v.co.y += 0.0035 * mento

    # Projetar coordenadas UV frontais calibradas (olhos em z=0.844 -> v=0.685, boca em z=0.771 -> v=0.498)
    for face in bm.faces:
        is_front_face = (face.calc_center_median().y < -0.005)
        for loop in face.loops:
            if is_front_face:
                vx, vy, vz = loop.vert.co
                u = 0.505 + vx * 4.10
                v_coord = 0.682 + (vz - 0.844) * 2.55
                loop[uv_layer].uv = (clamp(u, 0.0, 1.0), clamp(v_coord, 0.0, 1.0))
            else:
                loop[uv_layer].uv = (0.02, 0.02)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()

    head = bpy.data.objects.new("Cabeca_Rosto", mesh)
    head.data.materials.append(mats["face_photo"])
    set_smooth(head)
    sm2 = head.modifiers.new("Smooth_Final", 'SMOOTH')
    sm2.factor = 0.5
    sm2.iterations = 10
    link_obj(head)

    return [head]


# ==============================================================================
# 2. OLHOS EXPRESSIVOS, PÁLPEBRAS, SOBRANCELHAS, ORELHAS E PINTA
# ==============================================================================

def build_facial_features(mats):
    """Mantém orelhas 3D anatômicas e brincos prateados (olhos, sobrancelhas, pintas e lábios vêm da foto real projetada em UV!)."""
    created = []
    for side in (-1, 1):
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=16, v_segments=14, radius=1.0)
        for v in bm.verts:
            v.co.x *= 0.009
            v.co.y *= 0.016
            v.co.z *= 0.027
        m = bpy.data.meshes.new(f"Orelha_{side}")
        bm.to_mesh(m)
        bm.free()
        ear = bpy.data.objects.new(f"Orelha_{'Esq' if side > 0 else 'Dir'}", m)
        ear.location = (side * 0.080, 0.006, 0.826)
        ear.rotation_euler = (0.0, 0.0, side * -0.18)
        ear.data.materials.append(mats["skin"])
        set_smooth(ear)
        add_subsurf(ear, 1, 1)
        link_obj(ear)
        created.append(ear)

        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=10, radius=0.0032)
        m = bpy.data.meshes.new(f"Brinco_{side}")
        bm.to_mesh(m)
        bm.free()
        earring = bpy.data.objects.new(f"Brinco_{'Esq' if side > 0 else 'Dir'}", m)
        earring.location = (side * 0.084, 0.001, 0.800)
        earring.data.materials.append(mats["silver"])
        set_smooth(earring)
        link_obj(earring)
        created.append(earring)
    return created


# ==============================================================================
# 3. ÓCULOS GEOMÉTRICOS (OCTOGONAIS SUAVES)
# ==============================================================================

def build_glasses(mats):
    created = []
    # Contorno octogonal-geométrico mais largo e fiel à IMG_6314
    raw_oct = [
        (-0.016,  0.0220),
        ( 0.015,  0.0225),
        ( 0.0275, 0.0125),
        ( 0.0285, -0.0065),
        ( 0.0195, -0.0210),
        ( 0.000,  -0.0240),
        (-0.0185, -0.0205),
        (-0.0275, -0.0055),
        (-0.0260,  0.0120),
    ]

    def chaikin(pts, iters=2):
        res = pts
        for _ in range(iters):
            nxt = []
            m = len(res)
            for i in range(m):
                p0 = res[i]
                p1 = res[(i + 1) % m]
                nxt.append((0.78 * p0[0] + 0.22 * p1[0], 0.78 * p0[1] + 0.22 * p1[1]))
                nxt.append((0.22 * p0[0] + 0.78 * p1[0], 0.22 * p0[1] + 0.78 * p1[1]))
            res = nxt
        return res

    smooth_shape = chaikin(raw_oct, iters=2)
    lens_y = -0.1140
    lens_z = 0.842

    for side in (-1, 1):
        cx = side * 0.0365
        rim_pts = []
        for dx, dz in smooth_shape:
            px = cx + side * dx
            wrap_y = lens_y + 0.0075 * ((px / 0.068) ** 2)
            pz = lens_z + dz
            rim_pts.append((px, wrap_y, pz))

        rim = create_tube_along_points(
            f"Oculos_Aro_{'Esq' if side > 0 else 'Dir'}",
            rim_pts, radius=0.0023, closed=True, mat=mats["glasses_frame"], segments=10
        )
        created.append(rim)

        # Lente fina cristalina
        bm = bmesh.new()
        center_v = bm.verts.new((cx, lens_y + 0.002, lens_z))
        border_vs = [bm.verts.new(p) for p in rim_pts]
        for i in range(len(border_vs)):
            inext = (i + 1) % len(border_vs)
            bm.faces.new((center_v, border_vs[i], border_vs[inext]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        lm = bpy.data.meshes.new(f"Oculos_Lente_{side}_Mesh")
        bm.to_mesh(lm)
        bm.free()
        lens_obj = bpy.data.objects.new(f"Oculos_Lente_{'Esq' if side > 0 else 'Dir'}", lm)
        lens_obj.data.materials.append(mats["glasses_lens"])
        set_smooth(lens_obj)
        link_obj(lens_obj)
        created.append(lens_obj)

        # Haste lateral (alinhada ao aro mais largo da IMG_6314)
        temple_pts = [
            (side * 0.0645, lens_y + 0.006, lens_z + 0.0090),
            (side * 0.0715, lens_y + 0.009, lens_z + 0.0090),
            (side * 0.0775, -0.070, lens_z + 0.0080),
            (side * 0.0810, -0.025, lens_z + 0.0065),
            (side * 0.0815,  0.012, lens_z + 0.0040),
            (side * 0.0785,  0.028, lens_z - 0.0100),
            (side * 0.0750,  0.036, lens_z - 0.0260),
        ]
        temple = create_tube_along_points(
            f"Oculos_Haste_{'Esq' if side > 0 else 'Dir'}",
            temple_pts, radius=0.0020, closed=False, mat=mats["glasses_frame"], segments=8
        )
        created.append(temple)

    bridge_pts = [
        (-0.0105, lens_y + 0.001, lens_z + 0.0085),
        (-0.0050, lens_y - 0.001, lens_z + 0.0098),
        ( 0.0000, lens_y - 0.0015, lens_z + 0.0102),
        ( 0.0050, lens_y - 0.001, lens_z + 0.0098),
        ( 0.0105, lens_y + 0.001, lens_z + 0.0085),
    ]
    bridge = create_tube_along_points("Oculos_Ponte", bridge_pts, radius=0.0024, closed=False, mat=mats["glasses_frame"], segments=8)
    created.append(bridge)
    return created


# ==============================================================================
# 4. TORSO + PESCOÇO CONTÍNUO, BLUSA AZUL CANELADA LIMPA, CALÇA PRETA E BRAÇOS
# ==============================================================================

def build_torso_and_clothing(mats):
    created = []

    # 1. TORSO BASE (Z = 0.00 até 0.630 — o pescoço agora já faz parte da escultura SDF única da cabeça!)
    bm = bmesh.new()
    n_u = 72
    n_z = 56
    z_min, z_max = 0.00, 0.630

    rings = []
    for iz in range(n_z):
        t = iz / (n_z - 1)
        z = z_min + t * (z_max - z_min)
        ring = []
        for iu in range(n_u):
            theta = (iu / n_u) * 2.0 * math.pi
            x, y = eval_torso_point(z, theta)
            ring.append(bm.verts.new((x, y, z)))
        rings.append(ring)

    for iz in range(n_z - 1):
        for iu in range(n_u):
            iun = (iu + 1) % n_u
            bm.faces.new((rings[iz][iu], rings[iz][iun], rings[iz + 1][iun], rings[iz + 1][iu]))

    bot_c = bm.verts.new((0.0, 0.010, z_min))
    top_c = bm.verts.new((0.0, 0.010, z_max))
    for iu in range(n_u):
        iun = (iu + 1) % n_u
        bm.faces.new((rings[0][iun], rings[0][iu], bot_c))
        bm.faces.new((rings[-1][iu], rings[-1][iun], top_c))

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new("Torso_Pescoco_Mesh")
    bm.to_mesh(mesh)
    bm.free()

    torso = bpy.data.objects.new("Torso_Pescoco_Pele", mesh)
    torso.data.materials.append(mats["skin"])
    torso.data.materials.append(mats["pants"])
    for poly in torso.data.polygons:
        if poly.center.z < 0.275:
            poly.material_index = 1
    set_smooth(torso)
    add_subsurf(torso, 2, 2)
    link_obj(torso)
    created.append(torso)

    # 2. BLUSA REGATA CANELADA AZUL-ROYAL COM DECOTE QUADRADO PERFEITAMENTE RETO
    bm = bmesh.new()
    n_u = 96
    n_z = 48
    bz_min, bz_max = 0.268, 0.608

    grid = []
    for iz in range(n_z):
        t = iz / (n_z - 1)
        z = bz_min + t * (bz_max - bz_min)
        row = []
        for iu in range(n_u):
            theta = (iu / n_u) * 2.0 * math.pi
            x, y = eval_torso_point(z, theta)
            r_len = math.hypot(x, y - 0.008) + 1e-6
            nx, ny = x / r_len, (y - 0.008) / r_len
            off = 0.0030
            row.append(bm.verts.new((x + nx * off, y + ny * off, z)))
        grid.append(row)

    # Recorte alinhado EXATAMENTE aos índices (iu, iz) -> bordas retas, sem escadinha!
    # Decote quadrado na frente: theta perto de 0 (iu perto de 0 ou n_u)
    iz_neck_front = int(0.68 * (n_z - 1))   # Z ≈ 0.500 (linha horizontal do decote quadrado)
    iz_neck_back = int(0.92 * (n_z - 1))    # Costas altas fechadas (IMG_6312)
    iz_armhole = int(0.84 * (n_z - 1))      # Cavas dos ombros

    for iz in range(n_z - 1):
        for iu in range(n_u):
            iun = (iu + 1) % n_u
            # Ângulo relativo à frente (0 = frente, pi = costas)
            theta_mid = ((iu + 0.5) / n_u) * 2.0 * math.pi
            ang_front = min(theta_mid, 2.0 * math.pi - theta_mid)
            ang_back = abs(theta_mid - math.pi)
            ang_side = min(abs(theta_mid - 0.5 * math.pi), abs(theta_mid - 1.5 * math.pi))

            # Decote quadrado frontal limpo (reto!)
            if iz >= iz_neck_front and ang_front < 0.58:
                continue
            # Gola alta nas costas
            if iz >= iz_neck_back and ang_back < 0.45:
                continue
            # Cava lateral suave para os ombros
            if iz >= iz_armhole and ang_side < 0.36:
                continue

            bm.faces.new((grid[iz][iu], grid[iz][iun], grid[iz + 1][iun], grid[iz + 1][iu]))

    unused = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=unused, context='VERTS')
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

    bm_mesh = bpy.data.meshes.new("Blusa_Azul_Canelada_Mesh")
    bm.to_mesh(bm_mesh)
    bm.free()

    blouse = bpy.data.objects.new("Blusa_Azul_Canelada", bm_mesh)
    blouse.data.materials.append(mats["blouse"])
    set_smooth(blouse)
    sol = blouse.modifiers.new("Solidify", 'SOLIDIFY')
    sol.thickness = 0.0028
    sol.offset = 1.0
    add_subsurf(blouse, 2, 2)
    link_obj(blouse)
    created.append(blouse)

    # 2b. ALÇAS CONTÍNUAS FECHADAS SOBRE OS OMBROS (alinhadas rente à blusa, sem degrau na frente!)
    for side in (-1, 1):
        bm_s = bmesh.new()
        n_arc = 18
        n_w = 8
        s_grid = []
        for ia in range(n_arc):
            t = ia / (n_arc - 1)
            ang = lerp(-0.46 * math.pi, 0.46 * math.pi, t)
            y_c = 0.008 + 0.088 * math.sin(ang)
            z_c = 0.570 + 0.036 * math.cos(ang)
            row = []
            for iw in range(n_w):
                tw = iw / (n_w - 1)
                x_p = side * lerp(0.104, 0.162, tw)
                z_p = z_c - 0.018 * tw + 0.004 * math.sin(tw * math.pi)
                row.append(bm_s.verts.new((x_p, y_c, z_p)))
            s_grid.append(row)
        for ia in range(n_arc - 1):
            for iw in range(n_w - 1):
                if side > 0:
                    bm_s.faces.new((s_grid[ia][iw], s_grid[ia][iw + 1], s_grid[ia + 1][iw + 1], s_grid[ia + 1][iw]))
                else:
                    bm_s.faces.new((s_grid[ia][iw + 1], s_grid[ia][iw], s_grid[ia + 1][iw], s_grid[ia + 1][iw + 1]))
        bmesh.ops.recalc_face_normals(bm_s, faces=bm_s.faces)
        sm = bpy.data.meshes.new(f"Blusa_Alca_{side}_Mesh")
        bm_s.to_mesh(sm)
        bm_s.free()
        strap = bpy.data.objects.new(f"Blusa_Alca_{'Esq' if side > 0 else 'Dir'}", sm)
        strap.data.materials.append(mats["blouse"])
        set_smooth(strap)
        sol_s = strap.modifiers.new("Solidify", 'SOLIDIFY')
        sol_s.thickness = 0.0032
        sol_s.offset = 1.0
        add_subsurf(strap, 2, 2)
        link_obj(strap)
        created.append(strap)

    # 3. CÓS DA CALÇA PRETA (cintura alta bem marcada cobrindo a barra da blusa)
    bm = bmesh.new()
    n_u = 72
    c_rings = []
    for zc, off in [(0.242, 0.0065), (0.268, 0.0080), (0.282, 0.0072)]:
        ring = []
        for iu in range(n_u):
            theta = (iu / n_u) * 2.0 * math.pi
            x, y = eval_torso_point(zc, theta)
            r_len = math.hypot(x, y - 0.01) + 1e-6
            ring.append(bm.verts.new((x + (x / r_len) * off, y + ((y - 0.01) / r_len) * off, zc)))
        c_rings.append(ring)
    for iz in range(len(c_rings) - 1):
        for iu in range(n_u):
            iun = (iu + 1) % n_u
            bm.faces.new((c_rings[iz][iu], c_rings[iz][iun], c_rings[iz + 1][iun], c_rings[iz + 1][iu]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    cm = bpy.data.meshes.new("Cos_Calca_Mesh")
    bm.to_mesh(cm)
    bm.free()
    cos_obj = bpy.data.objects.new("Cos_Calca_Preta", cm)
    cos_obj.data.materials.append(mats["pants"])
    set_smooth(cos_obj)
    sol_c = cos_obj.modifiers.new("Solidify", 'SOLIDIFY')
    sol_c.thickness = 0.004
    add_subsurf(cos_obj, 1, 1)
    link_obj(cos_obj)
    created.append(cos_obj)

    # 4. BRAÇOS NATURAIS COM MÃOS NOS BOLSOS DA CALÇA
    for side in (-1, 1):
        arm_spine = [
            (side * 0.160,  0.008, 0.562, 0.056, 0.060),
            (side * 0.208,  0.006, 0.532, 0.058, 0.061),
            (side * 0.230,  0.005, 0.470, 0.055, 0.058),
            (side * 0.234,  0.008, 0.400, 0.050, 0.052),
            (side * 0.228,  0.012, 0.335, 0.045, 0.046),
            (side * 0.212, -0.002, 0.270, 0.041, 0.042),
            (side * 0.194, -0.022, 0.210, 0.034, 0.035),
            (side * 0.172, -0.042, 0.165, 0.026, 0.027),
        ]
        bm = bmesh.new()
        seg_u = 24
        a_rings = []
        for (ax, ay, az, arx, ary) in arm_spine:
            ring = []
            for iu in range(seg_u):
                ang = (iu / seg_u) * 2.0 * math.pi
                ring.append(bm.verts.new((ax + math.cos(ang) * arx, ay + math.sin(ang) * ary, az)))
            a_rings.append(ring)

        for i in range(len(a_rings) - 1):
            for iu in range(seg_u):
                iun = (iu + 1) % seg_u
                bm.faces.new((a_rings[i][iu], a_rings[i][iun], a_rings[i + 1][iun], a_rings[i + 1][iu]))

        top_v = bm.verts.new((side * 0.180, 0.007, 0.588))
        bot_v = bm.verts.new((side * 0.165, -0.045, 0.155))
        for iu in range(seg_u):
            iun = (iu + 1) % seg_u
            bm.faces.new((a_rings[0][iu], a_rings[0][iun], top_v))
            bm.faces.new((a_rings[-1][iun], a_rings[-1][iu], bot_v))

        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        am = bpy.data.meshes.new(f"Braco_{side}_Mesh")
        bm.to_mesh(am)
        bm.free()
        arm = bpy.data.objects.new(f"Braco_{'Esq' if side > 0 else 'Dir'}", am)
        arm.data.materials.append(mats["skin"])
        set_smooth(arm)
        add_subsurf(arm, 2, 2)
        link_obj(arm)
        created.append(arm)

    return created


# ==============================================================================
# 5. COLAR PRATEADO CONTÍNUO + PINGENTE + RELÓGIO
# ==============================================================================

def build_accessories(mats):
    created = []

    # Colar fino prateado em "V" contínuo e visível sobre todo o colo (IMG_6310)
    necklace_pts = []
    n_pts = 56
    for i in range(n_pts):
        u = i / n_pts
        ang = u * 2.0 * math.pi  # 0 = frente (-Y)
        sx = math.sin(ang)
        sy = -math.cos(ang)

        # Cai suavemente em V na frente até Z = 0.514 (logo acima do decote quadrado em 0.500)
        front_f = max(0.0, -sy) ** 1.15
        z = 0.642 - 0.128 * front_f

        theta_t = math.atan2(sx, -sy)
        tx, ty = eval_torso_point(z, theta_t)
        # Empurrar radialmente para fora da pele para a correntinha inteira ficar visível sobre o colo!
        r_len = math.hypot(tx, ty - 0.008) + 1e-6
        nx, ny = tx / r_len, (ty - 0.008) / r_len
        x_v = tx * (1.0 - 0.30 * (front_f ** 1.5)) + nx * 0.0080
        y_v = ty + ny * 0.0095 - 0.004 * front_f
        necklace_pts.append((x_v, y_v, z))

    necklace = create_tube_along_points(
        "Colar_Prateado", necklace_pts, radius=0.0012, closed=True, mat=mats["silver"], segments=8
    )
    created.append(necklace)

    # Pingente ponto de luz
    pendant_pos = Vector(necklace_pts[0]) + Vector((0.0, -0.0025, -0.003))
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=16, v_segments=12, radius=0.0052)
    for v in bm.verts:
        v.co.y *= 0.60
    pm = bpy.data.meshes.new("Pingente_Engaste_Mesh")
    bm.to_mesh(pm)
    bm.free()
    bezel = bpy.data.objects.new("Colar_Pingente_Engaste", pm)
    bezel.location = pendant_pos
    bezel.data.materials.append(mats["silver"])
    set_smooth(bezel)
    link_obj(bezel)
    created.append(bezel)

    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=0.0042)
    for v in bm.verts:
        v.co.y *= 0.55
    gm = bpy.data.meshes.new("Pingente_Cristal_Mesh")
    bm.to_mesh(gm)
    bm.free()
    gem = bpy.data.objects.new("Colar_Pingente_Cristal", gm)
    gem.location = pendant_pos + Vector((0.0, -0.0020, 0.0))
    gem.data.materials.append(mats["gem"])
    set_smooth(gem)
    link_obj(gem)
    created.append(gem)

    # Relógio prateado no pulso esquerdo (+X)
    wx, wy, wz = 0.194, -0.022, 0.210
    watch_pts = []
    for k in range(24):
        ang = (k / 24.0) * 2.0 * math.pi
        watch_pts.append((wx + math.cos(ang) * 0.0365, wy + math.sin(ang) * 0.0375, wz))
    watch_band = create_tube_along_points(
        "Relogio_Pulseira_Prata", watch_pts, radius=0.0045, closed=True, mat=mats["silver"], segments=8
    )
    created.append(watch_band)

    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=20, radius1=0.012, radius2=0.012, depth=0.005)
    wm = bpy.data.meshes.new("Relogio_Caixa_Mesh")
    bm.to_mesh(wm)
    bm.free()
    watch_case = bpy.data.objects.new("Relogio_Caixa", wm)
    watch_case.location = (wx + 0.034, wy - 0.005, wz)
    watch_case.rotation_euler = (0.0, math.pi / 2.0, 0.0)
    watch_case.data.materials.append(mats["silver"])
    set_smooth(watch_case)
    link_obj(watch_case)
    created.append(watch_case)

    return created


# ==============================================================================
# 6. CABELO CACHEADO 3C/4A REALISTA — ESPIRAIS REDONDAS DE ALTA RESOLUÇÃO!
# ==============================================================================

def build_curly_hair(mats):
    created = []
    rng = random.Random(77)

    # 1. Calota base texturizada (descendo suavemente até a linha natural da testa para reduzir a altura da testa!)
    bm = bmesh.new()
    n_u = 40
    n_v = 20
    rings = []
    for iv in range(n_v):
        th = iv / (n_v - 1)
        phi = -0.10 * math.pi + th * (0.60 * math.pi)
        cp = max(0.03, math.cos(phi))
        sp = math.sin(phi)
        z = 0.846 + 0.098 * sp
        ring = []
        for iu in range(n_u):
            theta = (iu / n_u) * 2.0 * math.pi
            sx = math.sin(theta)
            sy = -math.cos(theta)
            rx = 0.084 * cp
            ry = (0.080 if sy < 0 else 0.110) * cp
            x = rx * sx
            y = 0.016 + ry * sy
            if sy < -0.10 and z < 0.896:
                y = max(y, -0.020 + 0.025 * (z - 0.82) / 0.08)
            ring.append(bm.verts.new((x, y, z)))
        rings.append(ring)

    for iv in range(n_v - 1):
        for iu in range(n_u):
            iun = (iu + 1) % n_u
            bm.faces.new((rings[iv][iu], rings[iv][iun], rings[iv + 1][iun], rings[iv + 1][iu]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    cm = bpy.data.meshes.new("Cabelo_Base_Calota_Mesh")
    bm.to_mesh(cm)
    bm.free()
    cap = bpy.data.objects.new("Cabelo_Base_Calota", cm)
    cap.data.materials.append(mats["hair_cap"])
    set_smooth(cap)
    link_obj(cap)
    created.append(cap)

    # 2. Cachos espirais 3D REDONDINHOS DE VERDADE (8 passos por volta -> zero ziguezague!)
    bm_curls = bmesh.new()

    def add_spiral_curl(root_pos, length, curl_radius, strand_radius, turns, out_dir, tube_sides=4):
        # Pelo menos 8 pontos por volta para espirais perfeitamente redondas!
        steps = clamp(int(turns * 8), 24, 92)
        pts = []
        phase0 = rng.uniform(0.0, 2.0 * math.pi)
        spin_dir = rng.choice([-1.0, 1.0])
        out_v = Vector(out_dir).normalized()

        for s in range(steps):
            t = s / (steps - 1)
            # Sai suavemente da raiz formando volume natural no topo e cai com gravidade
            arch_out = math.sin(min(1.0, t * 2.2) * math.pi * 0.5) * 0.028
            flare = (t ** 1.35) * 0.016
            base_p = Vector(root_pos) + out_v * (arch_out + flare) + Vector((0.0, 0.0, -t * length))

            # Manter o rosto e têmporas 100% livres (sem cachos raspando dentro da testa/têmpora!)
            if base_p.z > 0.72 and base_p.y < -0.025 and abs(base_p.x) < 0.088:
                push_w = smoothstep(0.0, 0.25, t)
                target_x = 0.090 if base_p.x >= 0 else -0.090
                base_p.x = lerp(base_p.x, target_x, push_w * 0.92)

            # Colisão suave com o torso/costas (sem dobrar bruscamente em 90 graus sobre o ombro!)
            z_world = base_p.z + HEAD_DZ
            if z_world < 0.65:
                theta_p = math.atan2(base_p.x, -base_p.y)
                tx, ty = eval_torso_point(max(0.32, z_world), theta_p)
                r_torso = math.hypot(tx, ty - 0.008) + 0.024
                r_cur = math.hypot(base_p.x, base_p.y - 0.008)
                if r_cur < r_torso:
                    scale_r = r_torso / (r_cur + 1e-6)
                    base_p.x *= scale_r
                    base_p.y = 0.008 + (base_p.y - 0.008) * scale_r

            # Hélice perfeitamente redonda
            ang = phase0 + spin_dir * t * turns * 2.0 * math.pi
            cr = curl_radius * (0.70 + 0.35 * math.sin(t * math.pi))
            pts.append(base_p + Vector((math.cos(ang) * cr, math.sin(ang) * cr, 0.0)))

        t_rings = []
        for s in range(steps):
            p = pts[s]
            if s == 0:
                tang = (pts[1] - p).normalized()
            elif s == steps - 1:
                tang = (p - pts[-2]).normalized()
            else:
                tang = (pts[s + 1] - pts[s - 1]).normalized()

            up = Vector((0, 0, 1)) if abs(tang.z) < 0.92 else Vector((1, 0, 0))
            b1 = tang.cross(up).normalized()
            b2 = b1.cross(tang).normalized()
            sr = strand_radius * (1.0 - 0.30 * ((s / (steps - 1)) ** 2))
            ring = []
            for k in range(tube_sides):
                ka = (k / tube_sides) * 2.0 * math.pi
                ring.append(bm_curls.verts.new(p + (b1 * math.cos(ka) + b2 * math.sin(ka)) * sr))
            t_rings.append(ring)

        for s in range(steps - 1):
            for k in range(tube_sides):
                kn = (k + 1) % tube_sides
                bm_curls.faces.new((t_rings[s][k], t_rings[s][kn], t_rings[s + 1][kn], t_rings[s + 1][k]))

    # 3 camadas ricas:
    # A) 150 cachinhos curtos e cheios cobrindo 100% do TOPO/COROA (descendo suavemente até a linha natural da testa!)
    for i in range(150):
        theta = rng.uniform(0.28 * math.pi, 1.72 * math.pi)
        phi = rng.uniform(0.30 * math.pi, 0.49 * math.pi)
        cp, sp = math.cos(phi), math.sin(phi)
        sx, sy = math.sin(theta), -math.cos(theta)
        root = Vector((0.082 * cp * sx, 0.012 + (0.080 if sy < 0 else 0.106) * cp * sy, 0.836 + 0.104 * sp))
        out_dir = (sx * 0.72, max(0.15, sy * 0.78 + 0.35), 0.35 * sp)
        length = rng.uniform(0.045, 0.092)
        turns = rng.uniform(3.2, 5.0)
        add_spiral_curl(root, length, rng.uniform(0.0055, 0.0088), rng.uniform(0.0026, 0.0036), turns, out_dir, tube_sides=4)

    # B) 160 cachos laterais emoldurando o rosto e terminando limpos na altura dos ombros (sem dobrar sobre a alça!)
    for i in range(160):
        side = -1.0 if (i % 2 == 0) else 1.0
        theta = (0.5 * math.pi if side > 0 else 1.5 * math.pi) + rng.uniform(-0.22 * math.pi, 0.28 * math.pi)
        phi = rng.uniform(-0.06 * math.pi, 0.34 * math.pi)
        cp, sp = math.cos(phi), math.sin(phi)
        sx, sy = math.sin(theta), -math.cos(theta)
        root = Vector((0.086 * cp * sx, 0.014 + (0.086 if sy < 0 else 0.110) * cp * sy, 0.836 + 0.104 * sp))
        if sy < -0.42 and root.z < 0.895:
            continue
        # Terminam suavemente logo acima da clavícula/ombro (Z_local ≈ 0.645 -> Z_world ≈ 0.607), sem quebrar nem dobrar!
        target_bottom = 0.642 + rng.uniform(-0.025, 0.025)
        length = clamp(root.z - target_bottom, 0.10, 0.30)
        turns = clamp(length / rng.uniform(0.026, 0.034), 4.0, 10.0)
        out_dir = (sx * 0.95, sy * 0.85 + 0.12, 0.14 * sp)
        add_spiral_curl(root, length, rng.uniform(0.0065, 0.0102), rng.uniform(0.0028, 0.0038), turns, out_dir, tube_sides=4)

    # C) 220 cachos traseiros caindo em "U" até o meio das costas (IMG_6312)
    for i in range(220):
        theta = rng.uniform(0.60 * math.pi, 1.40 * math.pi)
        phi = rng.uniform(-0.22 * math.pi, 0.36 * math.pi)
        cp, sp = math.cos(phi), math.sin(phi)
        sx, sy = math.sin(theta), -math.cos(theta)
        root = Vector((0.088 * cp * sx, 0.012 + 0.114 * cp * sy, 0.842 + 0.122 * sp))
        # Formato em U: mais longo no centro das costas (Z ≈ 0.42), mais curto nas laterais (Z ≈ 0.54)
        center_back = max(0.0, sy) ** 1.4
        target_bottom = 0.550 - 0.135 * center_back + rng.uniform(-0.035, 0.035)
        length = clamp(root.z - target_bottom, 0.12, 0.48)
        turns = clamp(length / rng.uniform(0.028, 0.038), 4.5, 11.5)
        out_dir = (sx * 0.90, sy * 0.95 + 0.15, 0.15 * sp)
        add_spiral_curl(root, length, rng.uniform(0.0070, 0.0115), rng.uniform(0.0030, 0.0042), turns, out_dir, tube_sides=4)

    bmesh.ops.recalc_face_normals(bm_curls, faces=bm_curls.faces)
    hm = bpy.data.meshes.new("Cabelo_Cachos_3D_Mesh")
    bm_curls.to_mesh(hm)
    bm_curls.free()

    hair_obj = bpy.data.objects.new("Cabelo_Cachos_3D", hm)
    hair_obj.data.materials.append(mats["hair"])
    set_smooth(hair_obj)
    link_obj(hair_obj)
    created.append(hair_obj)

    return created


# ==============================================================================
# 7. ILUMINAÇÃO DE ESTÚDIO EQUILIBRADA E RENDER CYCLES
# ==============================================================================

def setup_studio_lighting_and_render():
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 28
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.adaptive_threshold = 0.025
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 4
    scene.cycles.diffuse_bounces = 2
    scene.cycles.glossy_bounces = 2
    scene.cycles.transmission_bounces = 4
    scene.render.resolution_x = 768
    scene.render.resolution_y = 960
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = 'AgX'
    try:
        scene.view_settings.look = 'AgX - Medium High Contrast'
    except Exception:
        pass
    scene.view_settings.exposure = -0.35

    world = bpy.data.worlds.new("World_Estudio")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.015, 0.045, 0.115, 1.0)
        bg.inputs["Strength"].default_value = 0.35

    # Key Light suave e quente (calibrada para não lavar a pele nem a blusa)
    ld1 = bpy.data.lights.new("Key_Light", type='AREA')
    ld1.energy = 68.0
    ld1.size = 1.5
    ld1.color = (1.0, 0.93, 0.85)
    l1 = bpy.data.objects.new("Key_Light", ld1)
    l1.location = (-1.20, -1.60, 1.30)
    l1.rotation_euler = (Vector((0.0, 0.0, 0.65)) - l1.location).to_track_quat('-Z', 'Y').to_euler()
    link_obj(l1)

    # Fill Light suave
    ld2 = bpy.data.lights.new("Fill_Light", type='AREA')
    ld2.energy = 26.0
    ld2.size = 1.9
    ld2.color = (0.85, 0.92, 1.0)
    l2 = bpy.data.objects.new("Fill_Light", ld2)
    l2.location = (1.45, -1.20, 0.85)
    l2.rotation_euler = (Vector((0.0, 0.0, 0.65)) - l2.location).to_track_quat('-Z', 'Y').to_euler()
    link_obj(l2)

    # Rim Light traseiro (destaca o contorno dos cachos pretos contra o fundo)
    ld3 = bpy.data.lights.new("Rim_Light", type='AREA')
    ld3.energy = 55.0
    ld3.size = 1.2
    ld3.color = (1.0, 0.96, 0.90)
    l3 = bpy.data.objects.new("Rim_Light", ld3)
    l3.location = (0.85, 1.40, 1.45)
    l3.rotation_euler = (Vector((0.0, 0.0, 0.72)) - l3.location).to_track_quat('-Z', 'Y').to_euler()
    link_obj(l3)

    # Catchlight discreto nos olhos
    ld4 = bpy.data.lights.new("Catch_Light", type='AREA')
    ld4.energy = 10.0
    ld4.size = 0.35
    ld4.color = (1.0, 1.0, 1.0)
    l4 = bpy.data.objects.new("Catch_Light", ld4)
    l4.location = (0.12, -1.35, 0.94)
    l4.rotation_euler = (Vector((0.0, 0.0, 0.84)) - l4.location).to_track_quat('-Z', 'Y').to_euler()
    link_obj(l4)

    cam_data = bpy.data.cameras.new("Camera_Retrato")
    cam_data.lens = 85.0
    cam_obj = bpy.data.objects.new("Camera_Retrato", cam_data)
    link_obj(cam_obj)
    scene.camera = cam_obj
    return cam_obj


def render_angles(cam_obj):
    scene = bpy.context.scene
    views = [
        ("render_01_frente.png",       Vector((0.00, -1.95, 0.62)), Vector((0.0, 0.0, 0.56))),
        ("render_02_tres_quartos.png", Vector((-1.05, -1.68, 0.66)), Vector((0.0, 0.0, 0.58))),
        ("render_03_perfil.png",       Vector((-1.95, -0.05, 0.64)), Vector((0.0, 0.0, 0.58))),
        ("render_04_costas.png",       Vector((0.00,  1.95, 0.64)), Vector((0.0, 0.0, 0.58))),
        ("render_05_closeup_rosto.png", Vector((-0.08, -0.95, 0.80)), Vector((0.0, -0.02, 0.78))),
    ]
    for fname, loc, tgt in views:
        cam_obj.location = loc
        cam_obj.rotation_euler = (tgt - loc).to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = f"{OUTPUT_DIR}/{fname}"
        bpy.ops.render.render(write_still=True)
        print(f"Rendered: {fname}")

    cam_obj.location = Vector((-0.75, -1.80, 0.64))
    cam_obj.rotation_euler = (Vector((0.0, 0.0, 0.57)) - cam_obj.location).to_track_quat('-Z', 'Y').to_euler()


def main():
    clear_scene()
    mats = create_materials()

    head_objs = []
    head_objs.extend(build_head_and_lips(mats))
    head_objs.extend(build_facial_features(mats))
    head_objs.extend(build_glasses(mats))
    head_objs.extend(build_curly_hair(mats))

    # Posicionar o conjunto cabeça + rosto + óculos + cabelo na altura anatômica exata do pescoço!
    for o in head_objs:
        o.location.z += HEAD_DZ

    build_torso_and_clothing(mats)
    build_accessories(mats)

    cam_obj = setup_studio_lighting_and_render()

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print(f"Saved blend: {BLEND_PATH}")

    try:
        bpy.ops.export_scene.gltf(filepath=GLB_PATH, export_format='GLB')
        print(f"Exported GLB: {GLB_PATH}")
    except Exception as e:
        print(f"GLB export warning: {e}")

    render_angles(cam_obj)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print("=== PORTRAIT 3D V2 BUILD COMPLETE ===")


if __name__ == "__main__":
    main()
