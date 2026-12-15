using System.Collections.Generic;
using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Sistema de Investigação "As Escrituras Perdidas do Recife Antigo" exclusivo do MODO MISTÉRIO:
    /// - Diferencia completamente o Modo Mistério (investigação de enigmas históricos + pistas 3D + rastreio via Urubu/CTTU)
    ///   do Modo Caos (sandbox 100% livre com todas as ruínas já abertas e sem cronômetro).
    /// - No Modo Mistério, os 6 imóveis em ruínas começam com suas escrituras desaparecidas (ocultos do GPS inicial).
    /// - A cada Caso (1 a 6), o jogador recebe um Enigma Histórico apontando para um marco real do Recife Antigo
    ///   (Rosa dos Ventos, Sinagoga Kahal Zur Israel, Torre Malakoff, Banco do Brasil, Cais da Alfândega, Estátua de Chico Science),
    ///   com sensor de proximidade (Frio / Morno / Quente) e possibilidade de pedir dicas ao Urubu do Mangue ou rastrear pelas Câmeras CTTU [H].
    /// - Ao encontrar e decifrar a Escritura Dourada 3D no marco histórico, a ruína correspondente é revelada no GPS
    ///   e liberada para limpeza de escombros e restauração com placa "VENDE-SE".
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeMysteryInvestigation : MonoBehaviour
    {
        public static RecifeMysteryInvestigation Instance { get; private set; }

        public class MysteryCase
        {
            public int caseNumber;
            public string caseTitle;
            public string landmarkName;
            public Vector3 clueWorldPos;
            public string riddleHudText;
            public string vultureHintText;
            public string revelationText;
            public long targetOsmId;
            public string targetBuildingLabel;
        }

        private readonly List<MysteryCase> cases = new List<MysteryCase>(6);
        private readonly HashSet<long> unlockedOsmIds = new HashSet<long>();

        public int currentCaseIndex = 0;
        public bool currentClueFound = false;
        public bool currentClueTrackedByHint = false;

        private Transform clueVisualRoot;
        private Transform clueScrollGroup;
        private Transform clueGlowRing;
        private TextMesh clueFloatingLabel;
        private Material matGoldGlow;
        private Material matParchment;
        private Material matWaxSealRed;
        private Material matPedestalStone;
        private AudioClip sfxClueDiscovered;

        private string activeBannerTitle = "";
        private string activeBannerBody = "";
        private float activeBannerTimer = 0f;

        public bool IsMysteryActive =>
            RecifeGameModeManager.Instance != null &&
            RecifeGameModeManager.Instance.currentMode == RecifeGameModeManager.GameMode.Misterio &&
            !RecifeGameModeManager.Instance.isRunEnded;

        public bool IsCurrentCluePending =>
            IsMysteryActive && currentCaseIndex >= 0 && currentCaseIndex < cases.Count && !currentClueFound;

        public Vector2 CurrentClueXZ
        {
            get
            {
                if (currentCaseIndex >= 0 && currentCaseIndex < cases.Count)
                {
                    Vector3 p = cases[currentCaseIndex].clueWorldPos;
                    return new Vector2(p.x, p.z);
                }
                return Vector2.zero;
            }
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }

            BuildCasesDatabase();
            InitVisualArtifactAndAudio();
            if (clueVisualRoot != null) clueVisualRoot.gameObject.SetActive(false);
        }

        private void BuildCasesDatabase()
        {
            cases.Clear();

            cases.Add(new MysteryCase
            {
                caseNumber = 1,
                caseTitle = "CASO 1/6 — O MARCO DAS MARES",
                landmarkName = "Rosa dos Ventos de Cicero Dias (Marco Zero)",
                clueWorldPos = new Vector3(2.5f, 0.18f, 1.5f),
                riddleHudText = "PISTA 1/6: \"Onde a Rosa dos Ventos de Cicero Dias aponta para o mar, jaz a 1a Escritura.\"",
                vultureHintText = "Craa! O vento sopra dos arrecifes direto pro centro colorido do Marco Zero! Olha bem no meio da Rosa dos Ventos, visse?",
                revelationText = "Registro Mercantil de 1898 decifrado! O documento revela o Casarao em ruinas na Rua do Bom Jesus, 172. Siga o GPS para limpar os escombros e restaura-lo!",
                targetOsmId = 371960118,
                targetBuildingLabel = "Casarao Rua do Bom Jesus, 172"
            });

            cases.Add(new MysteryCase
            {
                caseNumber = 2,
                caseTitle = "CASO 2/6 — A RUA DOS JUDEUS",
                landmarkName = "Sinagoga Kahal Zur Israel (Rua do Bom Jesus)",
                clueWorldPos = new Vector3(-13.5f, 0.18f, 151.5f),
                riddleHudText = "PISTA 2/6: \"Na rua mais antiga da ilha, diante da 1a Sinagoga das Americas (sec. XVII), brilha o 2o pergaminho.\"",
                vultureHintText = "Craa! Bate asa pra Rua do Bom Jesus! Bem na calcada da Sinagoga Kahal Zur Israel tem uma lanterna dourada piscando!",
                revelationText = "Escritura colonial sefardita recuperada! Ela comprova a origem do Sobrado abandonado na Rua do Bom Jesus, 206. Limpe e restaure o imovel!",
                targetOsmId = 371960095,
                targetBuildingLabel = "Sobrado Rua do Bom Jesus, 206"
            });

            cases.Add(new MysteryCase
            {
                caseNumber = 3,
                caseTitle = "CASO 3/6 — O OBSERVATORIO DO ARSENAL",
                landmarkName = "Torre Malakoff (Praca do Arsenal da Marinha)",
                clueWorldPos = new Vector3(14.0f, 0.18f, 241.0f),
                riddleHudText = "PISTA 3/6: \"Sob a torre que vigiava os astros e navios na Praca do Arsenal, repousa a chave de um velho armazem.\"",
                vultureHintText = "Craa! Pousei no topo da Torre Malakoff agorinha! Vai na Praca do Arsenal que a 3a Escritura ta brilhando perto do portal!",
                revelationText = "Manifesto Naval Imperial decifrado! Ele destrava o antigo Armazem portuário em ruinas no Cais do Apolo, 180!",
                targetOsmId = 371961632,
                targetBuildingLabel = "Armazem Cais do Apolo, 180"
            });

            cases.Add(new MysteryCase
            {
                caseNumber = 4,
                caseTitle = "CASO 4/6 — AS ONDAS MODERNISTAS",
                landmarkName = "Calcada Portuguesa do Banco do Brasil (Av. Rio Branco)",
                clueWorldPos = new Vector3(-172.0f, 0.18f, 52.0f),
                riddleHudText = "PISTA 4/6: \"Onde pedras portuguesas desenham ondas diante dos azulejos do Edificio Capiba (Banco do Brasil).\"",
                vultureHintText = "Craa! Desce o boulevard da Avenida Rio Branco! Na calcada ondulada em frente ao Banco do Brasil deixaram cair o 4o lacre!",
                revelationText = "Hipoteca historica resgatada! O cofre do Edificio Capiba aponta o Sobrado abandonado na Av. Marques de Olinda, 65!",
                targetOsmId = 371960141,
                targetBuildingLabel = "Sobrado Av. Marques de Olinda, 65"
            });

            cases.Add(new MysteryCase
            {
                caseNumber = 5,
                caseTitle = "CASO 5/6 — O CAIS DOS ALFANDEGARIOS",
                landmarkName = "Cais do Paco Alfandega (Beira do Capibaribe)",
                clueWorldPos = new Vector3(-300.0f, 0.18f, -158.0f),
                riddleHudText = "PISTA 5/6: \"Na beira sul do Capibaribe, diante do antigo convento que virou Alfandega, reluz o penultimo selo.\"",
                vultureHintText = "Craa! Cheiro bom de lama e maresia la no Cais do Paco Alfandega! Procura perto da balaustrada do rio!",
                revelationText = "Livro da Alfandega Imperial decifrado! Liberada a reforma do Palacete historico na Av. Marques de Olinda, 184!",
                targetOsmId = 371959983,
                targetBuildingLabel = "Palacete Av. Marques de Olinda, 184"
            });

            cases.Add(new MysteryCase
            {
                caseNumber = 6,
                caseTitle = "CASO 6/6 — UMA ANTENA NA LAMA",
                landmarkName = "Estatua de Chico Science (Rua da Moeda)",
                clueWorldPos = new Vector3(-183.0f, 0.18f, -156.5f),
                riddleHudText = "PISTA FINAL 6/6: \"Onde o alquimista do Manguebeat de chapeu de palha observa os bares boemios da Rua da Moeda!\"",
                vultureHintText = "Craa! Essa e minha favorita: Manguetown! Vai na Rua da Moeda visitar a Estatua de Chico Science, meu irmao de lama!",
                revelationText = "Manifesto Caranguejos com Cerebro encontrado! Destravado o ultimo imovel do misterio: Edificio Rua da Moeda, 50!",
                targetOsmId = 371790942,
                targetBuildingLabel = "Edificio Rua da Moeda, 50"
            });
        }

        private void InitVisualArtifactAndAudio()
        {
            Shader lit = RecifeShaderHelper.GetLitShader();
            Shader unlit = RecifeShaderHelper.GetUnlitShader();

            matGoldGlow = new Material(unlit) { color = new Color(1.0f, 0.84f, 0.22f, 1f) };
            matParchment = new Material(lit);
            RecifeShaderHelper.ApplyPbrProperties(matParchment, new Color(0.95f, 0.88f, 0.68f), null, 0.30f, 0f);
            matWaxSealRed = new Material(lit);
            RecifeShaderHelper.ApplyPbrProperties(matWaxSealRed, new Color(0.84f, 0.12f, 0.14f), null, 0.45f, 0f);
            matPedestalStone = new Material(lit);
            RecifeShaderHelper.ApplyPbrProperties(matPedestalStone, new Color(0.22f, 0.25f, 0.30f), null, 0.25f, 0.2f);

            GameObject root = new GameObject("09C_Reliquia_Escritura_Modo_Misterio");
            root.transform.SetParent(null, false);
            clueVisualRoot = root.transform;

            // Aro dourado pulsante no chão
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "Aro_Sinal_Pista";
            ring.transform.SetParent(clueVisualRoot, false);
            ring.transform.localPosition = new Vector3(0f, 0.04f, 0f);
            ring.transform.localScale = new Vector3(2.1f, 0.03f, 2.1f);
            Destroy(ring.GetComponent<Collider>());
            ring.GetComponent<Renderer>().sharedMaterial = matGoldGlow;
            clueGlowRing = ring.transform;

            // Coluna de luz fina vertical para ser avistada ao explorar o quarteirão
            GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.name = "Feixe_Dourado_Misterio";
            beam.transform.SetParent(clueVisualRoot, false);
            beam.transform.localPosition = new Vector3(0f, 2.10f, 0f);
            beam.transform.localScale = new Vector3(0.11f, 2.10f, 0.11f);
            Destroy(beam.GetComponent<Collider>());
            beam.GetComponent<Renderer>().sharedMaterial = matGoldGlow;

            // Pedestal colonial baixo
            GameObject ped = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ped.name = "Pedestal_Reliquia";
            ped.transform.SetParent(clueVisualRoot, false);
            ped.transform.localPosition = new Vector3(0f, 0.42f, 0f);
            ped.transform.localScale = new Vector3(0.56f, 0.42f, 0.56f);
            Destroy(ped.GetComponent<Collider>());
            ped.GetComponent<Renderer>().sharedMaterial = matPedestalStone;

            // Pergaminho / Escritura Antiga flutuante com lacre de cera vermelha
            GameObject scrollGrp = new GameObject("Pergaminho_Escritura_3D");
            scrollGrp.transform.SetParent(clueVisualRoot, false);
            scrollGrp.transform.localPosition = new Vector3(0f, 1.32f, 0f);
            clueScrollGroup = scrollGrp.transform;

            GameObject sheet = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sheet.transform.SetParent(clueScrollGroup, false);
            sheet.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
            sheet.transform.localScale = new Vector3(0.52f, 0.66f, 0.04f);
            Destroy(sheet.GetComponent<Collider>());
            sheet.GetComponent<Renderer>().sharedMaterial = matParchment;

            GameObject rollTop = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rollTop.transform.SetParent(clueScrollGroup, false);
            rollTop.transform.localPosition = new Vector3(0f, 0.29f, -0.11f);
            rollTop.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            rollTop.transform.localScale = new Vector3(0.09f, 0.28f, 0.09f);
            Destroy(rollTop.GetComponent<Collider>());
            rollTop.GetComponent<Renderer>().sharedMaterial = matParchment;

            GameObject rollBot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            rollBot.transform.SetParent(clueScrollGroup, false);
            rollBot.transform.localPosition = new Vector3(0f, -0.29f, 0.11f);
            rollBot.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            rollBot.transform.localScale = new Vector3(0.09f, 0.28f, 0.09f);
            Destroy(rollBot.GetComponent<Collider>());
            rollBot.GetComponent<Renderer>().sharedMaterial = matParchment;

            GameObject seal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            seal.transform.SetParent(clueScrollGroup, false);
            seal.transform.localPosition = new Vector3(0f, -0.04f, -0.03f);
            seal.transform.localRotation = Quaternion.Euler(112f, 0f, 0f);
            seal.transform.localScale = new Vector3(0.16f, 0.03f, 0.16f);
            Destroy(seal.GetComponent<Collider>());
            seal.GetComponent<Renderer>().sharedMaterial = matWaxSealRed;

            // Texto 3D flutuante acima da Escritura
            GameObject lblGo = new GameObject("Letreiro_Escritura_Misterio");
            lblGo.transform.SetParent(clueVisualRoot, false);
            lblGo.transform.localPosition = new Vector3(0f, 2.45f, 0f);
            lblGo.transform.localScale = Vector3.one * 0.038f;
            clueFloatingLabel = lblGo.AddComponent<TextMesh>();
            clueFloatingLabel.fontSize = 36;
            clueFloatingLabel.fontStyle = FontStyle.Bold;
            clueFloatingLabel.anchor = TextAnchor.MiddleCenter;
            clueFloatingLabel.alignment = TextAlignment.Center;
            clueFloatingLabel.color = new Color(1.0f, 0.88f, 0.28f);

            // Acorde misterioso de descoberta (Lá menor -> Fá# -> Lá5 brilhante)
            int sr = 22050;
            int n = Mathf.RoundToInt(sr * 0.68f);
            float[] samples = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = (t < 0.30f) ? 440f : ((t < 0.60f) ? 554.37f : 880f);
                float env = Mathf.Sin(Mathf.Clamp01(t * 1.05f) * Mathf.PI) * 0.50f;
                samples[i] = (Mathf.Sin(2f * Mathf.PI * f * (i / (float)sr)) * 0.7f +
                              Mathf.Sin(2f * Mathf.PI * (f * 1.5f) * (i / (float)sr)) * 0.3f) * env;
            }
            sfxClueDiscovered = AudioClip.Create("SFX_MysteryClueDiscovered", n, 1, sr, false);
            sfxClueDiscovered.SetData(samples, 0);
        }

        public void StartMysteryInvestigation()
        {
            unlockedOsmIds.Clear();
            currentCaseIndex = 0;
            currentClueFound = false;
            currentClueTrackedByHint = false;

            if (RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.ClearWaypointPublic();

            ActivateCurrentCaseClueVisual();

            if (RecifeBuildingRevitalizer.Instance != null)
                RecifeBuildingRevitalizer.Instance.RefreshAllMarkersForMysteryState();

            if (cases.Count > 0)
            {
                ShowDossierBanner(
                    cases[0].caseTitle,
                    $"{cases[0].riddleHudText}\nDICA: Explore o marco historico, pergunte a um Urubu no Mangue ou rastreie pelas Cameras CTTU [H]!",
                    8.5f);
            }
        }

        public void DisableMysteryForChaos()
        {
            unlockedOsmIds.Clear();
            currentClueFound = false;
            currentClueTrackedByHint = false;
            activeBannerTimer = 0f;
            if (clueVisualRoot != null)
                clueVisualRoot.gameObject.SetActive(false);

            if (RecifeBuildingRevitalizer.Instance != null)
                RecifeBuildingRevitalizer.Instance.RefreshAllMarkersForMysteryState();
        }

        private void ActivateCurrentCaseClueVisual()
        {
            if (!IsMysteryActive || currentCaseIndex < 0 || currentCaseIndex >= cases.Count || currentClueFound)
            {
                if (clueVisualRoot != null) clueVisualRoot.gameObject.SetActive(false);
                return;
            }

            MysteryCase c = cases[currentCaseIndex];
            if (clueVisualRoot != null)
            {
                clueVisualRoot.position = c.clueWorldPos;
                clueVisualRoot.gameObject.SetActive(true);
            }
            if (clueFloatingLabel != null)
            {
                clueFloatingLabel.text = $"★ ESCRITURA PERDIDA ({c.caseNumber}/{cases.Count}) ★\nAPERTE [E], [C] OU CLIQUE PARA DECIFRAR";
            }
        }

        void Update()
        {
            if (activeBannerTimer > 0f)
                activeBannerTimer = Mathf.Max(0f, activeBannerTimer - Time.deltaTime);

            if (!IsMysteryActive)
            {
                if (clueVisualRoot != null && clueVisualRoot.gameObject.activeSelf)
                    clueVisualRoot.gameObject.SetActive(false);
                return;
            }

            if (clueVisualRoot != null && clueVisualRoot.gameObject.activeSelf)
            {
                float t = Time.time;
                if (clueScrollGroup != null)
                {
                    clueScrollGroup.localPosition = new Vector3(0f, 1.32f + Mathf.Sin(t * 2.6f) * 0.12f, 0f);
                    clueScrollGroup.localRotation = Quaternion.Euler(0f, t * 55f, 0f);
                }
                if (clueGlowRing != null)
                {
                    float pulse = 1.95f + Mathf.Sin(t * 3.8f) * 0.22f;
                    clueGlowRing.localScale = new Vector3(pulse, 0.03f, pulse);
                }

                // Faz o texto 3D olhar para a câmera do jogador
                var player = RecifeVRPlayerController.Instance;
                Transform cam = player != null && player.cameraTransform != null ? player.cameraTransform : Camera.main?.transform;
                if (cam != null && clueFloatingLabel != null)
                {
                    Vector3 lookDir = clueFloatingLabel.transform.position - cam.position;
                    lookDir.y = 0f;
                    if (lookDir.sqrMagnitude > 0.01f)
                        clueFloatingLabel.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                }
            }
        }

        public bool IsBuildingUnlockedForRestoration(long osmId)
        {
            // No Modo Caos (ou fora do Modo Mistério), todos os prédios estão liberados!
            if (!IsMysteryActive)
                return true;

            return unlockedOsmIds.Contains(osmId);
        }

        public string GetNearbyCluePrompt(Vector3 playerPos)
        {
            if (!IsCurrentCluePending) return null;
            MysteryCase c = cases[currentCaseIndex];
            float dx = c.clueWorldPos.x - playerPos.x;
            float dz = c.clueWorldPos.z - playerPos.z;
            if (dx * dx + dz * dz <= 5.2f * 5.2f)
            {
                return $"★ APERTE [E], [C] OU CLIQUE: Decifrar Escritura Perdida ({c.caseTitle})";
            }
            return null;
        }

        public bool TryCollectNearbyClue(Vector3 playerPos)
        {
            if (!IsCurrentCluePending) return false;
            MysteryCase c = cases[currentCaseIndex];
            float dx = c.clueWorldPos.x - playerPos.x;
            float dz = c.clueWorldPos.z - playerPos.z;
            if (dx * dx + dz * dz > 5.2f * 5.2f)
                return false;

            currentClueFound = true;
            unlockedOsmIds.Add(c.targetOsmId);
            if (clueVisualRoot != null)
                clueVisualRoot.gameObject.SetActive(false);

            if (sfxClueDiscovered != null)
                AudioSource.PlayClipAtPoint(sfxClueDiscovered, c.clueWorldPos + Vector3.up * 1.4f, 0.95f);

            if (RecifeBuildingRevitalizer.Instance != null)
            {
                RecifeBuildingRevitalizer.Instance.RefreshAllMarkersForMysteryState();
                RouteGpsToUnlockedBuilding(c.targetOsmId, c.targetBuildingLabel);
            }

            ShowDossierBanner($"★ ESCRITURA #{c.caseNumber} DECIFRADA! ★", c.revelationText, 7.5f);

            if (RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"ESCRITURA ENCONTRADA! Ruina liberada no GPS: {c.targetBuildingLabel}");

            return true;
        }

        private void RouteGpsToUnlockedBuilding(long osmId, string fallbackLabel)
        {
            var rev = RecifeBuildingRevitalizer.Instance;
            var hud = RecifeGtaSaHudAndMenu.Instance;
            if (rev == null || hud == null) return;

            var list = rev.Entries;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].osmId == osmId)
                {
                    hud.SetGpsTarget(list[i].EntranceXZ, $"[REVITALIZAR] {list[i].displayLabel}");
                    return;
                }
            }
        }

        public void AdvanceAfterBuildingRestored(long restoredOsmId)
        {
            if (!IsMysteryActive) return;

            // Avança para o próximo caso cujo imóvel ainda não tenha sido restaurado
            int nextIdx = currentCaseIndex + 1;
            while (nextIdx < cases.Count && unlockedOsmIds.Contains(cases[nextIdx].targetOsmId))
                nextIdx++;

            if (nextIdx >= cases.Count)
            {
                if (clueVisualRoot != null) clueVisualRoot.gameObject.SetActive(false);
                return;
            }

            currentCaseIndex = nextIdx;
            currentClueFound = false;
            currentClueTrackedByHint = false;

            if (RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.ClearWaypointPublic();

            ActivateCurrentCaseClueVisual();

            if (RecifeBuildingRevitalizer.Instance != null)
                RecifeBuildingRevitalizer.Instance.RefreshAllMarkersForMysteryState();

            MysteryCase nextCase = cases[currentCaseIndex];
            ShowDossierBanner(
                $"NOVO ENIGMA: {nextCase.caseTitle}",
                $"{nextCase.riddleHudText}\n(Dica: Pergunte ao Urubu no Mangue ou use [H] Camera CTTU -> PISTA/SYNC)",
                8.0f);
        }

        public string GetVultureHintForCurrentClue()
        {
            if (!IsMysteryActive || currentCaseIndex < 0 || currentCaseIndex >= cases.Count)
                return null;

            MysteryCase c = cases[currentCaseIndex];
            if (!currentClueFound)
            {
                currentClueTrackedByHint = true;
                if (RecifeGtaSaHudAndMenu.Instance != null)
                {
                    RecifeGtaSaHudAndMenu.Instance.SetGpsTarget(
                        new Vector2(c.clueWorldPos.x, c.clueWorldPos.z),
                        $"PISTA DO URUBU: {c.landmarkName}");
                }
                return $"{c.vultureHintText} (Marquei a pista no teu GPS!)";
            }

            return $"Craa! Tu ja achou a Escritura #{c.caseNumber}! Agora corre la em {c.targetBuildingLabel}, limpa os escombros e bota a placa de VENDE-SE!";
        }

        public bool TryGiveCttuHint(Vector3 cameraWorldPos)
        {
            if (!IsMysteryActive || currentCaseIndex < 0 || currentCaseIndex >= cases.Count)
                return false;

            MysteryCase c = cases[currentCaseIndex];
            if (!currentClueFound)
            {
                currentClueTrackedByHint = true;
                if (RecifeGtaSaHudAndMenu.Instance != null)
                {
                    RecifeGtaSaHudAndMenu.Instance.SetGpsTarget(
                        new Vector2(c.clueWorldPos.x, c.clueWorldPos.z),
                        $"ctOS PISTA #{c.caseNumber}: {c.landmarkName}");
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"ctOS RASTREOU A ESCRITURA #{c.caseNumber}: {c.landmarkName}!");
                }
                ShowDossierBanner("RASTREIO ctOS // CTTU CONCLUIDO", $" Brilho termico da Escritura #{c.caseNumber} detectado em: {c.landmarkName}! Rota marcada no GPS.", 5.5f);
                return true;
            }

            RouteGpsToUnlockedBuilding(c.targetOsmId, c.targetBuildingLabel);
            return true;
        }

        public string GetHudObjectiveLine(Vector3 playerPos)
        {
            if (!IsMysteryActive || currentCaseIndex < 0 || currentCaseIndex >= cases.Count)
                return "";

            MysteryCase c = cases[currentCaseIndex];
            if (!currentClueFound)
            {
                float dist = Vector2.Distance(new Vector2(playerPos.x, playerPos.z), new Vector2(c.clueWorldPos.x, c.clueWorldPos.z));
                string radarHeat = dist < 24f ? "MUITO QUENTE!" : (dist < 75f ? "QUENTE" : (dist < 165f ? "MORNO" : "FRIO"));
                return $"{c.riddleHudText}  [SINAL: {radarHeat}]";
            }

            return $"RUINA REVELADA ({c.caseNumber}/6): Limpe e restaure {c.targetBuildingLabel}";
        }

        private void ShowDossierBanner(string title, string body, float duration)
        {
            activeBannerTitle = title;
            activeBannerBody = body;
            activeBannerTimer = duration;
        }

        void OnGUI()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive) return;
            if (activeBannerTimer <= 0f || !IsMysteryActive) return;
            var player = RecifeVRPlayerController.Instance;
            if (player == null || !player.isGameActive) return;

            float sw = Screen.width;
            float sh = Screen.height;
            float hs = Mathf.Clamp(Mathf.Min(sw / 1280f, sh / 720f), 0.48f, 1.15f);

            float bw = Mathf.Min(sw - 40f, 640f * hs);
            float bh = 92f * hs;
            Rect box = new Rect((sw - bw) * 0.5f, 108f * hs, bw, bh);

            Color prev = GUI.color;
            GUI.color = new Color(0.04f, 0.05f, 0.10f, 0.94f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = new Color(0.96f, 0.78f, 0.22f, 1f);
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, 3f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.yMax - 2f, box.width, 2f), Texture2D.whiteTexture);
            GUI.color = prev;

            GUIStyle tSt = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(11, Mathf.RoundToInt(15f * hs)),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            tSt.normal.textColor = new Color(1.0f, 0.86f, 0.28f);
            GUI.Label(new Rect(box.x + 12f, box.y + 6f * hs, box.width - 24f, 24f * hs), activeBannerTitle, tSt);

            GUIStyle bSt = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(10, Mathf.RoundToInt(12.5f * hs)),
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                alignment = TextAnchor.UpperCenter
            };
            bSt.normal.textColor = new Color(0.92f, 0.95f, 0.98f);
            GUI.Label(new Rect(box.x + 16f, box.y + 32f * hs, box.width - 32f, bh - 36f * hs), activeBannerBody, bSt);
        }
    }
}
