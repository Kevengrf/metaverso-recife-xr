---
name: recife-vr-verificacao-visual
description: Pipeline automatizado de rebuild da cena Unity 6, geração de screenshots multi-ângulo unity_render_*.png e validação visual antes de builds APK.
---

# Skill: Rebuild & Verificação Visual Automatizada — Metaverso Recife

Toda alteração visual na Ilha do Recife **deve ser validada** por reconstrução headless e inspeção dos PNGs antes de declarar pronto ou gerar APK.

## 1. Fluxo Completo de Rebuild + Captura de Renders
A função `RecifeVRSceneSetup.BuildCompleteRecifeCity()` reconstrói a cena inteira e chama automaticamente `RenderCapybaraSkinVerification()`, salvando `unity_render_*.png` na pasta configurada e permitindo copiar para `Renders_Preview/`.

```bash
pkill -x Unity || true; sleep 2
rm -rf RecifeVR_Unity/Temp/__Backupscenes RecifeVR_Unity/build_scene.log
/Applications/Unity/Hub/Editor/6000.6.8f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -quit \
  -projectPath "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity" \
  -executeMethod RecifeVRSceneSetup.BuildCompleteRecifeCity \
  -logFile "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity/build_scene.log"
```

## 2. Como Adicionar uma Nova Vista de Validação
1. Em `RecifeVRSceneSetup.cs`, dentro de `RenderCapybaraSkinVerification()`, adicione uma chamada `CaptureCameraToPng(cam, posCam, Quaternion.LookRotation(alvo - posCam, Vector3.up), $"{artifactDir}/unity_render_NN_descricao.png");`.
2. Após o comando retornar **`UNITY_EXIT=0`** e **zero erros `CS`/`Exception`** em `build_scene.log`:
   - Copie os PNGs atualizados para `Renders_Preview/`.
   - **Abra e inspecione visualmente** os PNGs afetados (alinhamento no lote, cobogós/letreiros, ausência de prédios flutuando ou invadindo a pista, horizonte/cores diurnas e noturnas).
3. Somente após aprovar os renders e (se necessário) reabrir o Unity Editor para o usuário (`open -a /Applications/Unity/Hub/Editor/6000.6.8f1/Unity.app ...`), siga para o build de APK ou commit.
