---
name: recife-vr-sistemas-gameplay
description: Padrões dos scripts runtime (Player Humano 1,75m e Capivara 0,82m, Pistola, Trânsito CTTU, Câmeras ctOS, Água, HUD GTA SA e Ciclo 24h).
---

# Skill: Sistemas Runtime & Gameplay — Metaverso Recife

Consulte esta skill antes de modificar qualquer script em `RecifeVR_Unity/Assets/Scripts/`.

## 1. Jogador, Skins & Armamento
- **Humano (`1.75 m`)** e **Capivaras (`Carpincho_LowPoly` e `Capivara_Playable_082m`, `0.82 m` em pé / `0.54 m` quadrúpede)** coexistem em `RecifeVRPlayerController.cs`.
  - **Regra crítica:** Nunca altere a escala da capivara para tamanho humano; mantenha a proporção `0.82 m` e os 8 clipes (`Capy_Idle/Walk/Run/Jump`, `Capy_Quad_*`, `Capy_Swim`).
  - Troca Bípede ↔ Quadrúpede: `△` / `Y` (gamepad/VR) ou `G` / `Tab`.
- **Pistola 3D (`RecifeCapybaraPistol.cs`):**
  - Spawn **sempre desarmado** (`isPistolEquipped = false`). O jogador equipa pelo Menu (`ESC` -> `PISTOLA 3D`).
  - Funciona para Humano e Capivara em 1ª e 3ª pessoa, dispara projéteis/efeitos em veículos, ciclistas e câmeras CTTU.

## 2. Trânsito CTTU & Câmeras Ao Vivo
- **`RecifeTrafficSystem.cs` + `RecifeVehicle.cs`:** respeitam estritamente o `Guia_Transito_E_Cameras_CTTU_Recife_Antigo.md` (Ponte Maurício de Nassau entra, Buarque de Macedo sai, Av. Rio Branco/Bom Jesus/Moeda bloqueadas a carros).
- **`RecifeCttuLiveCameras.cs`:** mantém as **5 câmeras reais Serttel/CTTU** (`CAMFT009`, `CAM-LB14`, `CTTU-AP01`, `CAMFT008`, `CAM-LB13`). Apontar e atirar no ícone ciano ou teclar `C` abre a janela ao vivo.

## 3. Ciclo 24h, Clima, HUD & Água
- **Iluminação (`RecifeSunSkyController` & `RecifeNightLightingController`):**
  - À noite, **somente o céu escurece (`#030612`)**; fachadas permanecem iluminadas e legíveis.
  - Se adicionar luzes fixas em `CreateFixedLandmarkLights()`, mantenha **o mesmo tamanho exato** nos 3 arrays paralelos: `fixedSpots[]`, `fixedColors[]` e `fixedRanges[]`.
- **HUD & Menu (`RecifeGtaSaHudAndMenu.cs`):**
  - Se adicionar um teleporte em `MenuPage.Teleports`, atualize simultaneamente: `GetCurrentPageItemCount()`, `tps[]` em `GetRowInfo()`, e `case MenuPage.Teleports:` em `ActivateCurrentOption()`.
- **Água (`RecifeWaterSystem`):** preserva escadaria de acesso no Marco Zero e empuxo de nado + convés sólido dos barcos (`RecifeBoatFloating.cs`).
