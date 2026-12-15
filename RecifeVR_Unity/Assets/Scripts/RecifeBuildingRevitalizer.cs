using System.Collections.Generic;
using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Sistema de Revitalização de 6 Prédios Ociosos Georreferenciados do Recife Antigo:
    /// - Preserva 100% o Static Batching (IndexFormat.UInt32) da cidade usando cascas arquitetônicas overlay (+3.5cm)
    ///   com materiais compartilhados GPU-Instanced fora da hierarquia estática.
    /// - Estado Inicial (Ocioso/Degradado): fachada acinzentada/desbotada, pilhas de lixo na calçada frontal e
    ///   metadado exibindo "[IMOVEL SEM USO — PRECISA DE REVITALIZACAO]".
    /// - Fluxo de Reforma em 3 Passos:
    ///   1. Limpar todo o lixo acumulado na frente do imóvel;
    ///   2. Interagir ([E] / [X] / [B] / Grip ou via câmera CTTU) e escolher o futuro uso:
    ///      Centro Cultural | Hub Criativo | Cafe / Galeria | Moradia Estudantil;
    ///   3. Transformação: fachada ganha cores históricas vivas (inspiradas nos casarões coloniais/ecléticos do Recife Antigo),
    ///      iluminação noturna emissiva (17h40–03h00), placa discreta com o novo uso, bônus de Bom Cidadão (+45s no MISTÉRIO),
    ///      zona protegida contra lixo de NPCs e atualização automática da rota roxa do GPS Dijkstra.
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeBuildingRevitalizer : MonoBehaviour
    {
        public static RecifeBuildingRevitalizer Instance { get; private set; }

        public enum RevitalizedUseType
        {
            CentroCultural = 0,
            HubCriativo = 1,
            CafeGaleria = 2,
            MoradiaEstudantil = 3
        }

        private struct TargetSpec
        {
            public long osmId;
            public string label;
            public Vector2 fallbackCenterXZ;
            public Vector2 streetDirHint;
            public int paletteIndex;

            public TargetSpec(long id, string lbl, float x, float z, float dirX, float dirZ, int pal)
            {
                osmId = id;
                label = lbl;
                fallbackCenterXZ = new Vector2(x, z);
                streetDirHint = new Vector2(dirX, dirZ).normalized;
                paletteIndex = pal;
            }
        }

        public class IdleBuildingEntry
        {
            public long osmId;
            public string displayLabel;
            public RecifeBuildingMetadata metadata;
            public string originalBuildingName;
            public string originalIptuType;
            public Vector2 centerXZ;
            public Vector3 entranceWorldPos;
            public Vector3 facadeNormal;
            public int paletteIndex;
            public bool isRevitalized;
            public RevitalizedUseType chosenUse;

            public GameObject overlayRoot;
            public MeshRenderer facadeOverlayRenderer;
            public MeshRenderer corniceOverlayRenderer;
            public GameObject nightWindowsRoot;
            public GameObject plaqueRoot;
            public TextMesh plaqueText;
            public TextMesh statusMarkerText;
        }

        // 6 prédios georreferenciados reais em city_database_unity.json nos 4 eixos históricos emblemáticos
        private static readonly TargetSpec[] TARGET_SPECS = new TargetSpec[]
        {
            new TargetSpec(371960118, "Casarao Rua do Bom Jesus, 172",          1.9f,  110.2f, -1f,  0f, 0),
            new TargetSpec(371960095, "Sobrado Rua do Bom Jesus, 206",         11.1f,  135.3f, -1f,  0f, 1),
            new TargetSpec(371960141, "Sobrado Av. Marques de Olinda, 65",   -109.7f,  -43.3f,  0f,  1f, 2),
            new TargetSpec(371959983, "Palacete Av. Marques de Olinda, 184", -231.2f,  -18.7f,  0f, -1f, 3),
            new TargetSpec(371790942, "Edificio Rua da Moeda, 50",           -131.5f, -125.7f,  0f, -1f, 0),
            new TargetSpec(371961632, "Armazem Cais do Apolo, 180",          -187.6f,  229.3f, -1f,  0f, 1)
        };

        private readonly List<IdleBuildingEntry> entries = new List<IdleBuildingEntry>(6);
        public IReadOnlyList<IdleBuildingEntry> Entries => entries;
        public int TotalIdleBuildingsCount => entries.Count > 0 ? entries.Count : TARGET_SPECS.Length;

        public IdleBuildingEntry PendingChoiceBuilding { get; private set; }

        private Transform overlaysGroupRoot;
        private Material matDegradedGray;
        private Material matDegradedTrim;
        private Material matRestoredTrimWhite;
        private Material[] matRestoredPalettes;
        private Material matNightWindowLit;
        private Material matPlaqueBg;
        private AudioClip sfxRevitalizeSuccess;

        private bool initialized = false;
        private bool lastNightLitState = false;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }

            GameObject root = new GameObject("09B_Revitalizacao_Predios_Ociosos_Overlays");
            root.transform.SetParent(null, false);
            overlaysGroupRoot = root.transform;

            InitSharedMaterialsAndAudio();
        }

        void Start()
        {
            InitializeTargetBuildings();
        }

        private void InitSharedMaterialsAndAudio()
        {
            Shader lit = RecifeShaderHelper.GetLitShader();
            Shader unlit = RecifeShaderHelper.GetUnlitShader();

            // Fachada degradada/ociosa: cinza concreto desbotado e úmido
            matDegradedGray = MakeInstanced(lit, new Color(0.41f, 0.42f, 0.40f), 0.08f);
            matDegradedTrim = MakeInstanced(lit, new Color(0.32f, 0.33f, 0.31f), 0.08f);

            // Paletas restauradas vivas inspiradas nos casarões históricos coloridos do Recife Antigo (imagens de referência)
            matRestoredTrimWhite = MakeInstanced(lit, new Color(0.96f, 0.95f, 0.91f), 0.28f);
            matRestoredPalettes = new Material[]
            {
                MakeInstanced(lit, new Color(0.92f, 0.72f, 0.24f), 0.26f), // Amarelo-Ocre Imperial
                MakeInstanced(lit, new Color(0.85f, 0.38f, 0.34f), 0.26f), // Rosa-Coral Terracota
                MakeInstanced(lit, new Color(0.22f, 0.58f, 0.78f), 0.28f), // Azul Colonial Pernambucano
                MakeInstanced(lit, new Color(0.24f, 0.66f, 0.46f), 0.26f)  // Verde Esmeralda Histórico
            };

            matNightWindowLit = new Material(unlit)
            {
                color = new Color(1.0f, 0.86f, 0.52f),
                enableInstancing = true
            };

            matPlaqueBg = MakeInstanced(lit, new Color(0.08f, 0.22f, 0.42f), 0.45f);

            // Acorde curto ascendente de conquista urbana
            int sr = 22050;
            int n = Mathf.RoundToInt(sr * 0.45f);
            float[] samples = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = (t < 0.45f) ? 523.25f : 659.25f; // Dó5 -> Mi5
                float env = (1f - t) * 0.55f;
                samples[i] = Mathf.Sin(2f * Mathf.PI * f * (i / (float)sr)) * env;
            }
            sfxRevitalizeSuccess = AudioClip.Create("SFX_BuildingRevitalized", n, 1, sr, false);
            sfxRevitalizeSuccess.SetData(samples, 0);
        }

        private Material MakeInstanced(Shader s, Color c, float smoothness)
        {
            Material m = new Material(s);
            RecifeShaderHelper.ApplyPbrProperties(m, c, null, smoothness, 0f);
            m.enableInstancing = true;
            return m;
        }

        private void InitializeTargetBuildings()
        {
            if (initialized) return;
            initialized = true;

            var allMetas = FindObjectsByType<RecifeBuildingMetadata>(FindObjectsSortMode.None);
            var byOsm = new Dictionary<long, RecifeBuildingMetadata>(allMetas.Length);
            for (int i = 0; i < allMetas.Length; i++)
            {
                if (allMetas[i] != null && !byOsm.ContainsKey(allMetas[i].osmId))
                    byOsm[allMetas[i].osmId] = allMetas[i];
            }

            for (int i = 0; i < TARGET_SPECS.Length; i++)
            {
                var spec = TARGET_SPECS[i];
                byOsm.TryGetValue(spec.osmId, out RecifeBuildingMetadata meta);

                Vector2 center = meta != null ? meta.centerMarcoZeroMeters : spec.fallbackCenterXZ;
                string origName = meta != null ? meta.buildingName : spec.label;
                string origType = meta != null ? meta.iptuBuildingType : "Comercial Historico";

                var entry = new IdleBuildingEntry
                {
                    osmId = spec.osmId,
                    displayLabel = spec.label,
                    metadata = meta,
                    originalBuildingName = origName,
                    originalIptuType = origType,
                    centerXZ = center,
                    paletteIndex = spec.paletteIndex,
                    isRevitalized = false
                };

                BuildDynamicFacadeOverlay(entry, spec);
                entries.Add(entry);
            }

            ResetAllIdleBuildings();
        }

        private void BuildDynamicFacadeOverlay(IdleBuildingEntry entry, TargetSpec spec)
        {
            GameObject root = new GameObject($"Overlay_Imovel_{entry.osmId}");
            root.transform.SetParent(overlaysGroupRoot, false);
            entry.overlayRoot = root;

            Vector2[] worldPoly = (entry.metadata != null && entry.metadata.footprintVerticesXZ != null && entry.metadata.footprintVerticesXZ.Length >= 3)
                ? entry.metadata.footprintVerticesXZ
                : CreateFallbackRectPoly(entry.centerXZ, 16f, 18f);

            float height = (entry.metadata != null && entry.metadata.heightMainMeters > 3f)
                ? entry.metadata.heightMainMeters
                : 15.5f;

            // Constrói casca lateral inflada +0.045m para cobrir o estado degradado/restaurado sem Z-fighting e sem quebrar o StaticBatching
            Mesh wallMesh = BuildInflatedWallShellMesh(worldPoly, entry.centerXZ, 0.14f, height + 0.04f, 0.045f, $"Shell_{entry.osmId}");
            GameObject shellGo = new GameObject("Casca_Fachada");
            shellGo.transform.SetParent(root.transform, false);
            var mf = shellGo.AddComponent<MeshFilter>();
            mf.sharedMesh = wallMesh;
            entry.facadeOverlayRenderer = shellGo.AddComponent<MeshRenderer>();
            entry.facadeOverlayRenderer.sharedMaterial = matDegradedGray;

            // Cornija superior / moldura histórica
            Mesh corniceMesh = BuildInflatedWallShellMesh(worldPoly, entry.centerXZ, Mathf.Max(2.8f, height - 0.85f), height + 0.16f, 0.085f, $"Cornice_{entry.osmId}");
            GameObject corniceGo = new GameObject("Cornija_Historica");
            corniceGo.transform.SetParent(root.transform, false);
            corniceGo.AddComponent<MeshFilter>().sharedMesh = corniceMesh;
            entry.corniceOverlayRenderer = corniceGo.AddComponent<MeshRenderer>();
            entry.corniceOverlayRenderer.sharedMaterial = matDegradedTrim;

            // Determina a aresta frontal voltada para a rua para posicionar lixo, placa e janelas iluminadas
            FindBestStreetFacingEdge(worldPoly, entry.centerXZ, spec.streetDirHint, out Vector3 edgeMid, out Vector3 outNormal, out float edgeLen);
            entry.facadeNormal = outNormal;
            entry.entranceWorldPos = edgeMid + outNormal * 1.85f;
            entry.entranceWorldPos.y = 0.16f;

            // Janelas iluminadas noturnas (ativas apenas quando o prédio é revitalizado + horário noturno 17h40–03h00)
            GameObject winRoot = new GameObject("Janelas_Noturnas_Restauradas");
            winRoot.transform.SetParent(root.transform, false);
            int floors = Mathf.Clamp(Mathf.RoundToInt(height / 3.6f), 2, 5);
            int cols = Mathf.Clamp(Mathf.FloorToInt(edgeLen / 3.2f), 2, 5);
            Vector3 rightDir = Vector3.Cross(Vector3.up, outNormal).normalized;

            for (int f = 1; f < floors; f++)
            {
                float wy = 1.6f + f * 3.3f;
                if (wy > height - 1.2f) break;
                for (int c = 0; c < cols; c++)
                {
                    float offsetAlong = (cols == 1) ? 0f : Mathf.Lerp(-edgeLen * 0.34f, edgeLen * 0.34f, c / (float)(cols - 1));
                    GameObject wQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    wQuad.name = $"Janela_Luz_{f}_{c}";
                    wQuad.transform.SetParent(winRoot.transform, false);
                    Destroy(wQuad.GetComponent<Collider>());
                    wQuad.transform.position = new Vector3(edgeMid.x, wy, edgeMid.z) + rightDir * offsetAlong + outNormal * 0.11f;
                    wQuad.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
                    wQuad.transform.localScale = new Vector3(1.15f, 1.85f, 1f);
                    wQuad.GetComponent<Renderer>().sharedMaterial = matNightWindowLit;
                }
            }
            winRoot.SetActive(false);
            entry.nightWindowsRoot = winRoot;

            // Placa discreta de identificação do novo uso na fachada térrea
            GameObject plaqueGo = new GameObject("Placa_Novo_Uso");
            plaqueGo.transform.SetParent(root.transform, false);
            plaqueGo.transform.position = new Vector3(edgeMid.x, 2.55f, edgeMid.z) + outNormal * 0.14f;
            plaqueGo.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);

            GameObject pBoard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pBoard.transform.SetParent(plaqueGo.transform, false);
            pBoard.transform.localScale = new Vector3(3.4f, 0.78f, 0.06f);
            Destroy(pBoard.GetComponent<Collider>());
            pBoard.GetComponent<Renderer>().sharedMaterial = matPlaqueBg;

            GameObject pTxtGo = new GameObject("Texto_Placa");
            pTxtGo.transform.SetParent(plaqueGo.transform, false);
            pTxtGo.transform.localPosition = new Vector3(0f, 0f, -0.045f);
            pTxtGo.transform.localScale = Vector3.one * 0.032f;
            TextMesh tm = pTxtGo.AddComponent<TextMesh>();
            tm.fontSize = 36;
            tm.fontStyle = FontStyle.Bold;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.98f, 0.92f, 0.65f);
            entry.plaqueText = tm;
            plaqueGo.SetActive(false);
            entry.plaqueRoot = plaqueGo;

            // Letreiro flutuante discreto quando o imóvel está ocioso para orientar o jogador na rua
            GameObject markerGo = new GameObject("Aviso_Imovel_Ocioso");
            markerGo.transform.SetParent(root.transform, false);
            markerGo.transform.position = new Vector3(edgeMid.x, 3.35f, edgeMid.z) + outNormal * 0.30f;
            markerGo.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
            markerGo.transform.localScale = Vector3.one * 0.036f;
            TextMesh mtm = markerGo.AddComponent<TextMesh>();
            mtm.fontSize = 32;
            mtm.fontStyle = FontStyle.Bold;
            mtm.anchor = TextAnchor.MiddleCenter;
            mtm.alignment = TextAlignment.Center;
            mtm.color = new Color(1.0f, 0.66f, 0.20f);
            mtm.text = "[IMOVEL SEM USO]\nLIMPE A FRENTE PARA REVITALIZAR";
            entry.statusMarkerText = mtm;
        }

        private Vector2[] CreateFallbackRectPoly(Vector2 c, float w, float d)
        {
            float hw = w * 0.5f, hd = d * 0.5f;
            return new Vector2[]
            {
                new Vector2(c.x - hw, c.y - hd),
                new Vector2(c.x + hw, c.y - hd),
                new Vector2(c.x + hw, c.y + hd),
                new Vector2(c.x - hw, c.y + hd)
            };
        }

        private Mesh BuildInflatedWallShellMesh(Vector2[] poly, Vector2 center, float yBottom, float yTop, float inflateMeters, string meshName)
        {
            int n = poly.Length;
            Vector2[] inf = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 dir = poly[i] - center;
                if (dir.sqrMagnitude < 0.001f) dir = Vector2.right;
                inf[i] = poly[i] + dir.normalized * inflateMeters;
            }

            // Garante orientação consistente para faces externas visíveis de fora (double-sided leve p/ segurança contra winding OSM misto)
            var verts = new List<Vector3>(n * 8);
            var norms = new List<Vector3>(n * 8);
            var uvs = new List<Vector2>(n * 8);
            var tris = new List<int>(n * 12);

            for (int i = 0; i < n; i++)
            {
                Vector2 a = inf[i];
                Vector2 b = inf[(i + 1) % n];
                float len = Vector2.Distance(a, b);
                if (len < 0.05f) continue;

                Vector3 p0 = new Vector3(a.x, yBottom, a.y);
                Vector3 p1 = new Vector3(b.x, yBottom, b.y);
                Vector3 p2 = new Vector3(b.x, yTop, b.y);
                Vector3 p3 = new Vector3(a.x, yTop, a.y);

                Vector3 edge = (p1 - p0).normalized;
                Vector3 nrm = Vector3.Cross(Vector3.up, edge).normalized;
                Vector3 mid = (p0 + p1) * 0.5f;
                Vector3 fromCenter = mid - new Vector3(center.x, yBottom, center.y);
                if (Vector3.Dot(nrm, fromCenter) < 0f)
                    nrm = -nrm;

                int baseIdx = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
                norms.Add(nrm); norms.Add(nrm); norms.Add(nrm); norms.Add(nrm);
                float h = yTop - yBottom;
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(len * 0.25f, 0f));
                uvs.Add(new Vector2(len * 0.25f, h * 0.25f));
                uvs.Add(new Vector2(0f, h * 0.25f));

                // Verifica winding em relação à normal externa
                Vector3 triN = Vector3.Cross(p1 - p0, p2 - p0);
                if (Vector3.Dot(triN, nrm) >= 0f)
                {
                    tris.Add(baseIdx + 0); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
                    tris.Add(baseIdx + 0); tris.Add(baseIdx + 2); tris.Add(baseIdx + 3);
                }
                else
                {
                    tris.Add(baseIdx + 0); tris.Add(baseIdx + 2); tris.Add(baseIdx + 1);
                    tris.Add(baseIdx + 0); tris.Add(baseIdx + 3); tris.Add(baseIdx + 2);
                }
            }

            Mesh m = new Mesh { name = meshName };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private void FindBestStreetFacingEdge(Vector2[] poly, Vector2 center, Vector2 dirHint, out Vector3 bestMid, out Vector3 bestNormal, out float bestLen)
        {
            bestMid = new Vector3(center.x, 0.16f, center.y) + new Vector3(dirHint.x, 0f, dirHint.y) * 8f;
            bestNormal = new Vector3(dirHint.x, 0f, dirHint.y).normalized;
            bestLen = 10f;
            float bestScore = -999f;

            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Length];
                float len = Vector2.Distance(a, b);
                if (len < 3.5f) continue;

                Vector2 mid = (a + b) * 0.5f;
                Vector2 edge = (b - a) / len;
                Vector2 n2 = new Vector2(-edge.y, edge.x);
                if (Vector2.Dot(n2, mid - center) < 0f) n2 = -n2;

                float align = Vector2.Dot(n2, dirHint);
                float score = align * 2.0f + Mathf.Min(len, 22f) * 0.04f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestMid = new Vector3(mid.x, 0.16f, mid.y);
                    bestNormal = new Vector3(n2.x, 0f, n2.y).normalized;
                    bestLen = len;
                }
            }
        }

        public void ResetAllIdleBuildings()
        {
            if (!initialized) InitializeTargetBuildings();
            PendingChoiceBuilding = null;

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                e.isRevitalized = false;

                if (e.facadeOverlayRenderer != null) e.facadeOverlayRenderer.sharedMaterial = matDegradedGray;
                if (e.corniceOverlayRenderer != null) e.corniceOverlayRenderer.sharedMaterial = matDegradedTrim;
                if (e.nightWindowsRoot != null) e.nightWindowsRoot.SetActive(false);
                if (e.plaqueRoot != null) e.plaqueRoot.SetActive(false);

                if (e.metadata != null)
                {
                    e.metadata.buildingName = $"[IMOVEL SEM USO — PRECISA DE REVITALIZACAO] {e.displayLabel}";
                    e.metadata.iptuBuildingType = "IMOVEL OCIOSO / DEGRADADO";
                }

                // Gera pilha inicial de 7 itens de lixo na calçada em frente ao prédio
                if (RecifeMangroveEcology.Instance != null)
                {
                    Vector3 right = Vector3.Cross(Vector3.up, e.facadeNormal).normalized;
                    for (int k = 0; k < 7; k++)
                    {
                        float lat = (k - 3) * 0.95f + Random.Range(-0.25f, 0.25f);
                        float fwd = 1.15f + (k % 3) * 0.65f;
                        Vector3 lPos = e.entranceWorldPos - e.facadeNormal * 1.85f + e.facadeNormal * fwd + right * lat;
                        lPos.y = 0.15f;
                        var kind = (RecifeMangroveEcology.LitterKind)(k % 3);
                        RecifeMangroveEcology.Instance.SpawnLitter(lPos, kind, forceMangroveFlag: false, ownerBuildingOsm: e.osmId);
                    }
                }

                UpdateIdleMarkerLabel(e);
            }
        }

        void Update()
        {
            if (!initialized) return;

            bool nightLit = RecifeNightLightingController.Instance != null &&
                            RecifeNightLightingController.Instance.ComputeNightFactor() > 0.45f;

            if (nightLit != lastNightLitState)
            {
                lastNightLitState = nightLit;
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e.isRevitalized && e.nightWindowsRoot != null)
                        e.nightWindowsRoot.SetActive(nightLit);
                }
            }
        }

        public void NotifyBuildingLitterUpdated(long osmId)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].osmId == osmId)
                {
                    UpdateIdleMarkerLabel(entries[i]);
                    int rem = GetRemainingFrontLitter(entries[i]);
                    if (RecifeGtaSaHudAndMenu.Instance != null)
                    {
                        if (rem == 0)
                            RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"Frente limpa! Aperte [E] ou [X] para REVITALIZAR {entries[i].displayLabel}!");
                        else
                            RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"Lixo removido! Faltam {rem} na frente do imovel.");
                    }
                    break;
                }
            }
        }

        public int GetRemainingFrontLitter(IdleBuildingEntry e)
        {
            if (RecifeMangroveEcology.Instance == null) return 0;
            return RecifeMangroveEcology.Instance.CountActiveLitterForBuilding(e.osmId);
        }

        private void UpdateIdleMarkerLabel(IdleBuildingEntry e)
        {
            if (e.statusMarkerText == null) return;
            if (e.isRevitalized)
            {
                e.statusMarkerText.gameObject.SetActive(false);
                return;
            }
            e.statusMarkerText.gameObject.SetActive(true);
            int rem = GetRemainingFrontLitter(e);
            e.statusMarkerText.text = (rem > 0)
                ? $"[IMOVEL SEM USO — PRECISA DE REVITALIZACAO]\nLimpe o lixo da calcada ({rem} restantes)"
                : "[FRENTE LIMPA — PRONTO PARA REFORMA]\nAperte [E / X] para escolher o Novo Uso!";
            e.statusMarkerText.color = (rem > 0)
                ? new Color(1.0f, 0.62f, 0.20f)
                : new Color(0.32f, 0.96f, 0.52f);
        }

        public string GetNearbyRevitalizePrompt(Vector3 playerPos)
        {
            IdleBuildingEntry e = FindNearestIdleBuilding(playerPos, 11.5f);
            if (e == null) return null;
            int rem = GetRemainingFrontLitter(e);
            if (rem > 0)
                return $"Limpe {rem} lixos na calcada com [E / X] p/ reformar";
            return $"[E / X] Revitalizar {e.displayLabel}";
        }

        public bool TryStartRevitalizationInteraction(Vector3 playerPos)
        {
            IdleBuildingEntry e = FindNearestIdleBuilding(playerPos, 11.5f);
            if (e == null) return false;

            int rem = GetRemainingFrontLitter(e);
            if (rem > 0)
            {
                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"Ainda ha {rem} lixos na frente deste imovel! Limpe antes de reformar.");
                return true;
            }

            OpenUseChoiceForBuilding(e);
            return true;
        }

        /// <summary>
        /// Permite também sincronizar/iniciar reforma via Câmera CTTU mais próxima se a frente já estiver limpa.
        /// </summary>
        public bool TrySyncFromCttuCamera(Vector3 cameraWorldPos)
        {
            IdleBuildingEntry best = FindNearestIdleBuilding(cameraWorldPos, 185f);
            if (best == null) return false;

            if (GetRemainingFrontLitter(best) == 0)
            {
                OpenUseChoiceForBuilding(best);
                return true;
            }

            if (RecifeGtaSaHudAndMenu.Instance != null)
            {
                RecifeGtaSaHudAndMenu.Instance.SetGpsTarget(best.centerXZ, $"[OCIOSO] {best.displayLabel}");
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"CTTU localizou {best.displayLabel} no GPS! Limpe a frente para reformar.");
            }
            return true;
        }

        private void OpenUseChoiceForBuilding(IdleBuildingEntry entry)
        {
            PendingChoiceBuilding = entry;
            if (RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.OpenRevitalizeChoiceMenu();
        }

        public static string GetUseTypeTitle(RevitalizedUseType use) => use switch
        {
            RevitalizedUseType.CentroCultural => "CENTRO CULTURAL",
            RevitalizedUseType.HubCriativo => "HUB CRIATIVO (PORTO DIGITAL)",
            RevitalizedUseType.CafeGaleria => "CAFE & GALERIA DE ARTE",
            _ => "MORADIA ESTUDANTIL"
        };

        public void ConfirmRevitalizationChoice(RevitalizedUseType chosenUse)
        {
            if (PendingChoiceBuilding == null || PendingChoiceBuilding.isRevitalized)
                return;

            var e = PendingChoiceBuilding;
            PendingChoiceBuilding = null;
            e.isRevitalized = true;
            e.chosenUse = chosenUse;

            Material restoredMat = matRestoredPalettes[e.paletteIndex % matRestoredPalettes.Length];
            if (e.facadeOverlayRenderer != null) e.facadeOverlayRenderer.sharedMaterial = restoredMat;
            if (e.corniceOverlayRenderer != null) e.corniceOverlayRenderer.sharedMaterial = matRestoredTrimWhite;

            bool nightNow = RecifeNightLightingController.Instance != null &&
                            RecifeNightLightingController.Instance.ComputeNightFactor() > 0.45f;
            if (e.nightWindowsRoot != null) e.nightWindowsRoot.SetActive(nightNow);

            string useTitle = GetUseTypeTitle(chosenUse);
            if (e.plaqueRoot != null && e.plaqueText != null)
            {
                e.plaqueText.text = $"★ {useTitle} ★\nPATRIMONIO REVITALIZADO";
                e.plaqueRoot.SetActive(true);
            }
            UpdateIdleMarkerLabel(e);

            if (e.metadata != null)
            {
                e.metadata.buildingName = $"{useTitle} — {e.displayLabel} [REVITALIZADO]";
                e.metadata.iptuBuildingType = useTitle;
            }

            if (sfxRevitalizeSuccess != null)
                AudioSource.PlayClipAtPoint(sfxRevitalizeSuccess, e.entranceWorldPos + Vector3.up * 2f, 0.9f);

            if (RecifeCitizenSystem.Instance != null)
                RecifeCitizenSystem.Instance.RewardBuildingRevitalized();

            if (RecifeGameModeManager.Instance != null)
                RecifeGameModeManager.Instance.AddRevitalizationTimeBonus();

            // Se a partida ainda continua, aponta o GPS Dijkstra automaticamente para o próximo prédio pendente no modo MISTÉRIO
            var gm = RecifeGameModeManager.Instance;
            if (gm != null && !gm.isRunEnded)
            {
                if (gm.currentMode == RecifeGameModeManager.GameMode.Misterio)
                    RouteGpsToNearestPendingBuilding();

                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"REVITALIZADO COMO {useTitle}! Quadra protegida!");
            }
        }

        public bool IsInsideProtectedZone(Vector3 worldPos)
        {
            const float PROTECTED_RADIUS_SQ = 34f * 34f;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!entries[i].isRevitalized) continue;
                float dx = entries[i].centerXZ.x - worldPos.x;
                float dz = entries[i].centerXZ.y - worldPos.z;
                if (dx * dx + dz * dz <= PROTECTED_RADIUS_SQ)
                    return true;
            }
            return false;
        }

        public void RouteGpsToNearestPendingBuilding()
        {
            var hud = RecifeGtaSaHudAndMenu.Instance;
            if (hud == null) return;

            Vector3 refPos = RecifeVRPlayerController.Instance != null
                ? RecifeVRPlayerController.Instance.transform.position
                : Vector3.zero;

            IdleBuildingEntry next = FindNearestIdleBuilding(refPos, 99999f);
            if (next != null)
            {
                hud.SetGpsTarget(next.centerXZ, $"[REVITALIZAR] {next.displayLabel}");
            }
        }

        private IdleBuildingEntry FindNearestIdleBuilding(Vector3 pos, float maxDist)
        {
            float bestSq = maxDist * maxDist;
            IdleBuildingEntry best = null;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.isRevitalized) continue;
                float dx = e.entranceWorldPos.x - pos.x;
                float dz = e.entranceWorldPos.z - pos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = e;
                }
            }
            return best;
        }
    }
}

