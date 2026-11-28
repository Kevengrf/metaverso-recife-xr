---
name: recife-vr-otimizacao-quest
description: Diretrizes de performance para Meta Quest 3S e Desktop, mesh combine estático UInt32, proteção de scripts dinâmicos e compilação de APK Android ARM64.
---

# Skill: Otimização Quest 3S & Pipeline de Build APK

Use esta skill quando trabalhar com **performance (FPS/startup)**, combinação de malhas, configuração XR/Android ou compilação do **APK** para Meta Quest.

## 1. Regras de Otimização (Nunca Regredir)
1. **Static Mesh Combine no Build da Cena:** Toda geometria estática de edifícios (`03_Edificios_*`) e streetscapes (`06B_`..`06H_`, `Vegetacao_`) passa por `CombineVisualSubmeshesUnderParent(..., markStatic: true, skipColliderHolders: true)` usando **`IndexFormat.UInt32`**.
2. **Objetos Protegidos (`IsProtectedFromMeshBake`):**
   - Nunca combine sub-objetos que tenham `Collider`, `Light`, `Animator`, `RecifeRuaDaMoedaSchedule`, `RecifeBomJesusFeiraSchedule` ou pertençam a `Estatua_Chico_Science`, `Bares_Noturnos_RuaDaMoeda` e `Feirinha_Domingo_BomJesus`.
   - Motivo: scripts de horário ativam/desativam esses GameObjects dinamicamente e colisores precisos dependem dos nós originais.
3. **Proibição de Varredura Pesada em `Awake()`:** `RecifeNightLightingController.Awake()` já utiliza `rioBrancoLitMaterials` pré-populado no Editor; não reintroduza buscas globais por todos os `MeshRenderer` da cena no startup se `rioBrancoLitMaterials.Count > 0`.
4. **Limites de Luzes em Tempo Real:** Use `LightShadows.None` e alcance controlado nas `PointLight` fixas de marcos noturnos (`RecifeNightLightingController.CreateFixedLandmarkLights`).

## 2. Pipeline de Build Android APK (Meta Quest 3S)
- **Especificação:** Unity `6000.6.8f1`, `IL2CPP`, `ARM64`, `Linear ColorSpace`, `MinSdkVersion 29`, package `com.comunidadeiv.recifevr`.
- **Sempre feche instâncias abertas do Unity Editor antes do batchmode** (`pkill -x Unity || true; sleep 2`) para não travar o lock da pasta `Library/`.
- **Comando Oficial de Build APK:**
```bash
pkill -x Unity || true; sleep 2
rm -f RecifeVR_Unity/build_apk.log
/Applications/Unity/Hub/Editor/6000.6.8f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -quit \
  -projectPath "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity" \
  -executeMethod RecifeVR.Editor.RecifeVRBuildScript.BuildAndroidAPK \
  -logFile "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity/build_apk.log"
```
- **Saída esperada:** `RecifeVR_Unity/Builds/Android/RecifeMarcoZeroVR.apk` (gitignored via `[Bb]uilds/`) e log contendo `SUCESSO! APK compilado` / `BuildResult.Succeeded`.
