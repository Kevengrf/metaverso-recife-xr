# Modelos 3D & Pipelines de Rigging no Blender 5.3

Esta pasta reúne os scripts Python automatizados para **Blender 5.3+** utilizados para construir, texturizar, criar esqueleto (*rigging*) e animar os personagens e esculturas do **Metaverso Recife 1:1 XR**.

---

## 1. `Carpincho_LowPoly/` — Capivara Low-Poly Facetada (Skin Principal)
- **Script:** `build_carpincho_unity.py`
- **Arquivos gerados:**
  - `Carpincho_LowPoly_Animado.blend`
  - `../RecifeVR_Unity/Assets/Recife3D/Capivara/Carpincho_LowPoly_Playable.fbx`
  - `../RecifeVR_Unity/Assets/Recife3D/Capivara/Tex_Carpincho_LowPoly_BaseColor.png`
- **Detalhes técnicos:** converte malha ASCII FBX (`714` vértices facetados preservando *flat shading* e `UVChannel_1`), vincula esqueleto de **21 ossos** (`Capivara_Armature`) calibrado para **`0,82 m` em pé** (`0,54 m` quadrúpede) e exporta **8 ações NLA/FBX**:
  - Bípede: `Capy_Idle`, `Capy_Walk`, `Capy_Run`, `Capy_Jump`
  - Quadrúpede (`△` / `Y` / `G`): `Capy_Quad_Idle`, `Capy_Quad_Walk`, `Capy_Quad_Run`
  - Água: `Capy_Swim`

```bash
/Applications/Blender.app/Contents/MacOS/Blender --background --python Modelos_3D/Carpincho_LowPoly/build_carpincho_unity.py
```

---

## 2. `Capivara_3D/` — Capivara Estilizada 2K (Skin 2 + Animação Standalone)
- **Scripts:**
  - `build_capybara_walk.py` — gera a cena standalone `Capivara_Andando_Em_Pe.blend`, `Capivara_Andando_Em_Pe.glb`, `Capivara_Andando_Em_Pe.fbx` e o preview animado `capivara_andando_em_pe.gif`.
  - `export_capybara_unity.py` — exporta `Capivara_Playable_082m.fbx` + `Tex_Capivara_Albedo_2K.png` com as mesmas **8 animações** para o Unity 6.

```bash
/Applications/Blender.app/Contents/MacOS/Blender --background --python Modelos_3D/Capivara_3D/export_capybara_unity.py
```

---

## 3. `Retrato_3D/` — Busto / Retrato Estilizado 3D
- **Script:** `build_portrait_3d.py`
- **Arquivos gerados:** `Moca_Retrato_3D.blend`, `Moca_Retrato_3D.glb` e renders multi-ângulo (`render_01_frente.png` a `render_05_closeup_rosto.png`).
