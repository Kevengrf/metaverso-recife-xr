# Skills Oficiais do Projeto — Metaverso Recife 1:1 XR

Esta pasta contém **Skills especializadas** no padrão `SKILL.md` para que qualquer desenvolvedor do time Alpha (e sua IA assistente — Antigravity, Claude Code, Cursor ou Codex) trabalhe seguindo exatamente os padrões do projeto sem regressões.

## Skills Disponíveis
| Skill | Foco | Quando Usar |
| :--- | :--- | :--- |
| [`recife-vr-arquitetura-gis`](recife-vr-arquitetura-gis/SKILL.md) | Sistema `1:1`, JSON/GIS, `RecifeVRSceneSetup.cs`, builders de edifícios e streetscapes | Ao modelar ou corrigir qualquer prédio, praça, muro, ponte ou logradouro no Bairro do Recife |
| [`recife-vr-otimizacao-quest`](recife-vr-otimizacao-quest/SKILL.md) | Performance Meta Quest 3S, `StaticBatching`, `CombineVisualSubmeshesUnderParent`, `UInt32` e build APK | Ao evitar travamentos de startup/FPS, proteger objetos dinâmicos do bake ou exportar APK Android ARM64 |
| [`recife-vr-sistemas-gameplay`](recife-vr-sistemas-gameplay/SKILL.md) | Humano `1,75 m`, Capivaras `0,82 m`, Pistola, Trânsito CTTU, Câmeras `ctOS`, Água, HUD GTA SA & Ciclo 24h | Ao alterar controles VR/Desktop, iluminação noturna, horários, trânsito ou HUD |
| [`recife-vr-verificacao-visual`](recife-vr-verificacao-visual/SKILL.md) | Pipeline batchmode Unity 6 + câmera `unity_render_*.png` + checklist de inspeção visual | Antes de finalizar qualquer tarefa de cena ou compilar APK para o óculos |

---

## Instalação Rápida (Mac / Linux)

### 1. Antigravity / Gemini Global Skills (`~/.gemini/config/skills/`)
```bash
mkdir -p ~/.gemini/config/skills
cp -R skills/recife-vr-* ~/.gemini/config/skills/
```

### 2. Claude Code / Cursor (Skills no Workspace ou Home)
- **Cursor:** copie as pastas para `.cursor/rules/` ou aponte as instruções do projeto para `AI_ONBOARDING.md`.
- **Claude Code:**
```bash
mkdir -p ~/.claude/skills
cp -R skills/recife-vr-* ~/.claude/skills/
```

> **Dica de Onboarding:** Peça para a IA ler primeiro [`../AI_ONBOARDING.md`](../AI_ONBOARDING.md) e depois carregar a skill correspondente à tarefa.
