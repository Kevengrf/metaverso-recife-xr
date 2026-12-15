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
            public Vector2 EntranceXZ => new Vector2(entranceWorldPos.x, entranceWorldPos.z);
            public Vector3 facadeNormal;
            public int paletteIndex;
            public bool isRevitalized;
            public RevitalizedUseType chosenUse;

            public GameObject overlayRoot;
            public MeshRenderer facadeOverlayRenderer;
            public MeshRenderer corniceOverlayRenderer;
            public GameObject ruinsPropsRoot;
            public GameObject restoredOrnamentsRoot;
            public GameObject nightWindowsRoot;
            public GameObject plaqueRoot;
            public TextMesh plaqueText;
            public TextMesh statusMarkerText;
            public GameObject beaconRoot;
            public MeshRenderer beaconRenderer;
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
        private Material matForSaleRed;
        private Material matForSaleWhite;
        private Material matBrokenVoid;
        private Material matExposedBrick;
        private Material matOldWoodPlank;
        private Material matWeedGreen;
        private Material matBeaconOrange;
        private Material matBeaconGreen;
        private Texture2D texRuinedFacade;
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

            // Fachada destruída/abandonada com textura procedural de reboco descascado, tijolos aparentes, mofo e rachaduras!
            texRuinedFacade = CreateProceduralRuinedFacadeTexture();
            matDegradedGray = new Material(lit);
            RecifeShaderHelper.ApplyPbrProperties(matDegradedGray, new Color(0.55f, 0.54f, 0.50f), texRuinedFacade, 0.05f, 0f);
            matDegradedGray.enableInstancing = true;
            matDegradedTrim = MakeInstanced(lit, new Color(0.26f, 0.25f, 0.23f), 0.05f);

            matBrokenVoid = MakeInstanced(lit, new Color(0.05f, 0.05f, 0.06f), 0.02f);
            matExposedBrick = MakeInstanced(lit, new Color(0.46f, 0.20f, 0.14f), 0.06f);
            matOldWoodPlank = MakeInstanced(lit, new Color(0.36f, 0.24f, 0.14f), 0.08f);
            matWeedGreen = MakeInstanced(lit, new Color(0.20f, 0.38f, 0.16f), 0.10f);
            matForSaleRed = MakeInstanced(lit, new Color(0.84f, 0.12f, 0.12f), 0.35f);
            matForSaleWhite = MakeInstanced(lit, new Color(0.97f, 0.97f, 0.95f), 0.32f);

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
            matBeaconOrange = new Material(unlit) { color = new Color(1.0f, 0.56f, 0.12f, 1f), enableInstancing = true };
            matBeaconGreen = new Material(unlit) { color = new Color(0.24f, 0.96f, 0.50f, 1f), enableInstancing = true };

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

        private Texture2D CreateProceduralRuinedFacadeTexture()
        {
            const int W = 128, H = 128;
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
            Color32[] px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float nx = x / (float)W;
                    float ny = y / (float)H;
                    // Ruído determinístico p/ manchas de reboco podre, tijolo exposto e rachaduras
                    float n1 = Mathf.Sin(nx * 19f + Mathf.Cos(ny * 23f) * 2.2f) * 0.5f + 0.5f;
                    float n2 = Mathf.Cos(nx * 43f - ny * 37f) * 0.5f + 0.5f;
                    float dampBottom = Mathf.Clamp01(1f - ny * 2.8f); // Umidade/limo escuro na base

                    Color c = new Color(0.42f - n1 * 0.12f, 0.41f - n1 * 0.11f, 0.38f - n1 * 0.10f, 1f);

                    // Buracos de reboco caído mostrando tijolo colonial vermelho-escuro
                    if (n1 > 0.72f && n2 > 0.42f)
                    {
                        bool mortar = (y % 6 == 0) || (((x + (y / 6) * 7) % 14) == 0);
                        c = mortar ? new Color(0.28f, 0.26f, 0.24f) : new Color(0.50f, 0.22f, 0.15f);
                    }

                    // Rachaduras diagonais profundas
                    float crack = Mathf.Abs(Mathf.Sin((nx * 3.4f + ny * 2.1f + Mathf.Sin(ny * 17f) * 0.06f) * Mathf.PI));
                    if (crack < 0.035f)
                        c = new Color(0.08f, 0.08f, 0.09f);

                    // Limo esverdeado/escuro na base úmida
                    c = Color.Lerp(c, new Color(0.16f, 0.22f, 0.14f), dampBottom * 0.55f);
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.Apply();
            return tex;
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

            // 1. RUÍNAS VISUAIS (Pedaços faltando no topo/quina, buracos escuros, tábuas pregadas, escombros e mato — somem ao revitalizar!)
            GameObject ruinsRoot = new GameObject("Ruinas_Abandono_Pedacos_Faltando");
            ruinsRoot.transform.SetParent(root.transform, false);
            int cols = Mathf.Clamp(Mathf.FloorToInt(edgeLen / 3.2f), 2, 5);
            int floors = Mathf.Clamp(Mathf.RoundToInt(height / 3.6f), 2, 5);
            Vector3 rightDir = Vector3.Cross(Vector3.up, outNormal).normalized;

            // Pedaços quebrados/faltando na platibanda e quinas superiores (cavidades escuras + tijolos quebrados)
            int missingChunks = Mathf.Clamp(cols + 1, 3, 6);
            for (int mc = 0; mc < missingChunks; mc++)
            {
                float frac = (missingChunks == 1) ? 0f : Mathf.Lerp(-0.44f, 0.44f, mc / (float)(missingChunks - 1));
                float chunkW = Mathf.Clamp(edgeLen * 0.16f, 1.3f, 2.6f) * (0.8f + (mc % 2) * 0.35f);
                float chunkH = 1.15f + (mc % 3) * 0.65f;
                Vector3 cPos = new Vector3(edgeMid.x, height - chunkH * 0.42f, edgeMid.z) + rightDir * (edgeLen * frac) + outNormal * 0.16f;

                GameObject voidBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
                voidBox.name = $"Pedaco_Faltando_Topo_{mc}";
                voidBox.transform.SetParent(ruinsRoot.transform, false);
                Destroy(voidBox.GetComponent<Collider>());
                voidBox.transform.position = cPos;
                voidBox.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up) * Quaternion.Euler(0f, 0f, (mc % 2 == 0 ? 11f : -14f));
                voidBox.transform.localScale = new Vector3(chunkW, chunkH, 0.42f);
                voidBox.GetComponent<Renderer>().sharedMaterial = matBrokenVoid;

                // Borda irregular de tijolo quebrado ao redor do buraco
                GameObject jagBrick = GameObject.CreatePrimitive(PrimitiveType.Cube);
                jagBrick.name = $"Tijolo_Quebrado_{mc}";
                jagBrick.transform.SetParent(ruinsRoot.transform, false);
                Destroy(jagBrick.GetComponent<Collider>());
                jagBrick.transform.position = cPos - Vector3.up * (chunkH * 0.48f) + outNormal * 0.04f;
                jagBrick.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up) * Quaternion.Euler(0f, 0f, (mc % 2 == 0 ? -8f : 12f));
                jagBrick.transform.localScale = new Vector3(chunkW * 0.85f, 0.34f, 0.36f);
                jagBrick.GetComponent<Renderer>().sharedMaterial = matExposedBrick;
            }

            // Janelas escuras quebradas + tábuas de madeira pregadas tortas (tapumes de abandono)
            for (int f = 0; f < floors; f++)
            {
                float wy = (f == 0) ? 1.55f : (1.5f + f * 3.25f);
                if (wy > height - 1.3f) break;
                for (int c = 0; c < cols; c++)
                {
                    float offsetAlong = (cols == 1) ? 0f : Mathf.Lerp(-edgeLen * 0.34f, edgeLen * 0.34f, c / (float)(cols - 1));
                    Vector3 wBase = new Vector3(edgeMid.x, wy, edgeMid.z) + rightDir * offsetAlong;

                    // Vão escuro quebrado
                    GameObject darkHole = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    darkHole.name = $"Vao_Quebrado_{f}_{c}";
                    darkHole.transform.SetParent(ruinsRoot.transform, false);
                    Destroy(darkHole.GetComponent<Collider>());
                    darkHole.transform.position = wBase + outNormal * 0.14f;
                    darkHole.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
                    darkHole.transform.localScale = new Vector3(1.22f, f == 0 ? 2.35f : 1.85f, 0.14f);
                    darkHole.GetComponent<Renderer>().sharedMaterial = matBrokenVoid;

                    // Tábuas diagonais pregadas nas portas/janelas
                    for (int p = 0; p < 2; p++)
                    {
                        GameObject plank = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        plank.name = $"Tabua_Tapume_{f}_{c}_{p}";
                        plank.transform.SetParent(ruinsRoot.transform, false);
                        Destroy(plank.GetComponent<Collider>());
                        plank.transform.position = wBase + Vector3.up * ((p == 0 ? -0.32f : 0.34f)) + outNormal * 0.24f;
                        float tilt = (p == 0 ? 16f : -14f) * ((c + f) % 2 == 0 ? 1f : -1f);
                        plank.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up) * Quaternion.Euler(0f, 0f, tilt);
                        plank.transform.localScale = new Vector3(1.48f, 0.19f, 0.06f);
                        plank.GetComponent<Renderer>().sharedMaterial = matOldWoodPlank;
                    }
                }
            }

            // Mato crescendo no rodapé rachado + blocos de reboco caídos junto à parede
            for (int w = 0; w < 5; w++)
            {
                float off = Mathf.Lerp(-edgeLen * 0.38f, edgeLen * 0.38f, w / 4f);
                GameObject weed = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                weed.name = $"Mato_Abandono_{w}";
                weed.transform.SetParent(ruinsRoot.transform, false);
                Destroy(weed.GetComponent<Collider>());
                weed.transform.position = new Vector3(edgeMid.x, 0.24f, edgeMid.z) + rightDir * off + outNormal * 0.32f;
                weed.transform.localScale = new Vector3(0.75f, 0.42f, 0.52f);
                weed.GetComponent<Renderer>().sharedMaterial = matWeedGreen;
            }
            entry.ruinsPropsRoot = ruinsRoot;

            // 2. ORNAMENTOS HISTÓRICOS RESTAURADOS (molduras brancas coloniais, frisos e esquadrias — ativos após revitalizar!)
            GameObject ornRoot = new GameObject("Ornamentos_Restaurados_Coloniais");
            ornRoot.transform.SetParent(root.transform, false);
            for (int f = 0; f < floors; f++)
            {
                float wy = (f == 0) ? 1.60f : (1.5f + f * 3.25f);
                if (wy > height - 1.2f) break;

                // Friso branco clássico entre andares
                if (f > 0)
                {
                    GameObject frieze = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    frieze.name = $"Friso_Andar_{f}";
                    frieze.transform.SetParent(ornRoot.transform, false);
                    Destroy(frieze.GetComponent<Collider>());
                    frieze.transform.position = new Vector3(edgeMid.x, wy - 1.35f, edgeMid.z) + outNormal * 0.13f;
                    frieze.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
                    frieze.transform.localScale = new Vector3(Mathf.Max(3f, edgeLen * 0.92f), 0.22f, 0.14f);
                    frieze.GetComponent<Renderer>().sharedMaterial = matRestoredTrimWhite;
                }

                for (int c = 0; c < cols; c++)
                {
                    float offsetAlong = (cols == 1) ? 0f : Mathf.Lerp(-edgeLen * 0.34f, edgeLen * 0.34f, c / (float)(cols - 1));
                    Vector3 wPos = new Vector3(edgeMid.x, wy, edgeMid.z) + rightDir * offsetAlong;

                    // Moldura colonial branca
                    GameObject frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    frame.name = $"Moldura_Colonial_{f}_{c}";
                    frame.transform.SetParent(ornRoot.transform, false);
                    Destroy(frame.GetComponent<Collider>());
                    frame.transform.position = wPos + outNormal * 0.13f;
                    frame.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
                    frame.transform.localScale = new Vector3(1.38f, f == 0 ? 2.55f : 2.05f, 0.12f);
                    frame.GetComponent<Renderer>().sharedMaterial = matRestoredTrimWhite;

                    // Vidro/porta escura polida dentro da moldura
                    GameObject pane = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    pane.name = $"Esquadria_Nova_{f}_{c}";
                    pane.transform.SetParent(ornRoot.transform, false);
                    Destroy(pane.GetComponent<Collider>());
                    pane.transform.position = wPos + outNormal * 0.16f;
                    pane.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
                    pane.transform.localScale = new Vector3(1.06f, f == 0 ? 2.25f : 1.72f, 0.12f);
                    pane.GetComponent<Renderer>().sharedMaterial = matPlaqueBg;
                }
            }
            ornRoot.SetActive(false);
            entry.restoredOrnamentsRoot = ornRoot;

            // Janelas iluminadas noturnas (ativas quando o prédio é revitalizado + horário noturno)
            GameObject winRoot = new GameObject("Janelas_Noturnas_Restauradas");
            winRoot.transform.SetParent(root.transform, false);

            for (int f = 1; f < floors; f++)
            {
                float wy = 1.5f + f * 3.25f;
                if (wy > height - 1.2f) break;
                for (int c = 0; c < cols; c++)
                {
                    float offsetAlong = (cols == 1) ? 0f : Mathf.Lerp(-edgeLen * 0.34f, edgeLen * 0.34f, c / (float)(cols - 1));
                    GameObject wQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    wQuad.name = $"Janela_Luz_{f}_{c}";
                    wQuad.transform.SetParent(winRoot.transform, false);
                    Destroy(wQuad.GetComponent<Collider>());
                    wQuad.transform.position = new Vector3(edgeMid.x, wy, edgeMid.z) + rightDir * offsetAlong + outNormal * 0.24f;
                    wQuad.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
                    wQuad.transform.localScale = new Vector3(1.02f, 1.68f, 1f);
                    wQuad.GetComponent<Renderer>().sharedMaterial = matNightWindowLit;
                }
            }
            winRoot.SetActive(false);
            entry.nightWindowsRoot = winRoot;

            // 3. PLACA DE "VENDE-SE" PÓS-REVITALIZAÇÃO (afastada da moldura para nunca cortar + cavalete na calçada!)
            GameObject plaqueGo = new GameObject("Placa_VendeSe_Futuro_Recife");
            plaqueGo.transform.SetParent(root.transform, false);
            plaqueGo.transform.position = new Vector3(edgeMid.x, 3.15f, edgeMid.z) + outNormal * 0.38f;
            plaqueGo.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);

            // Placa branca principal com faixa vermelha clássica de "VENDE-SE"
            GameObject pBoard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pBoard.transform.SetParent(plaqueGo.transform, false);
            pBoard.transform.localScale = new Vector3(3.60f, 1.15f, 0.08f);
            Destroy(pBoard.GetComponent<Collider>());
            pBoard.GetComponent<Renderer>().sharedMaterial = matForSaleWhite;

            GameObject pHeader = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pHeader.transform.SetParent(plaqueGo.transform, false);
            pHeader.transform.localPosition = new Vector3(0f, 0.34f, -0.015f);
            pHeader.transform.localScale = new Vector3(3.62f, 0.46f, 0.08f);
            Destroy(pHeader.GetComponent<Collider>());
            pHeader.GetComponent<Renderer>().sharedMaterial = matForSaleRed;

            GameObject pHeadTxtGo = new GameObject("Titulo_VendeSe");
            pHeadTxtGo.transform.SetParent(plaqueGo.transform, false);
            pHeadTxtGo.transform.localPosition = new Vector3(0f, 0.34f, -0.065f);
            pHeadTxtGo.transform.localScale = Vector3.one * 0.042f;
            TextMesh tmHead = pHeadTxtGo.AddComponent<TextMesh>();
            tmHead.fontSize = 44;
            tmHead.fontStyle = FontStyle.Bold;
            tmHead.anchor = TextAnchor.MiddleCenter;
            tmHead.alignment = TextAlignment.Center;
            tmHead.color = Color.white;
            tmHead.text = "VENDE-SE";

            GameObject pTxtGo = new GameObject("Subtitulo_VendeSe");
            pTxtGo.transform.SetParent(plaqueGo.transform, false);
            pTxtGo.transform.localPosition = new Vector3(0f, -0.18f, -0.065f);
            pTxtGo.transform.localScale = Vector3.one * 0.026f;
            TextMesh tm = pTxtGo.AddComponent<TextMesh>();
            tm.fontSize = 34;
            tm.fontStyle = FontStyle.Bold;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.08f, 0.16f, 0.30f);
            tm.text = "IMOVEL HISTORICO RESTAURADO\nPRONTO PARA UM NOVO FUTURO NO RECIFE";
            entry.plaqueText = tm;
            plaqueGo.SetActive(false);
            entry.plaqueRoot = plaqueGo;

            // Letreiro flutuante bem legível e marcador luminoso na calçada para orientar o jogador exatamente na porta certa!
            GameObject markerGo = new GameObject("Aviso_Imovel_Ocioso");
            markerGo.transform.SetParent(root.transform, false);
            markerGo.transform.position = new Vector3(edgeMid.x, 3.55f, edgeMid.z) + outNormal * 0.85f;
            markerGo.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
            markerGo.transform.localScale = Vector3.one * 0.045f;
            TextMesh mtm = markerGo.AddComponent<TextMesh>();
            mtm.fontSize = 36;
            mtm.fontStyle = FontStyle.Bold;
            mtm.anchor = TextAnchor.MiddleCenter;
            mtm.alignment = TextAlignment.Center;
            mtm.color = new Color(1.0f, 0.68f, 0.20f);
            mtm.text = $"★ {entry.displayLabel} ★\nPASSO 1: APERTE [E], [C] OU CLIQUE P/ LIMPAR O LIXO";
            entry.statusMarkerText = mtm;

            // Totem/aro luminoso no ponto exato da calçada frontal (estilo marcador de missão GTA)
            GameObject beaconGo = new GameObject("Marcador_Missao_Calcada");
            beaconGo.transform.SetParent(root.transform, false);
            beaconGo.transform.position = entry.entranceWorldPos;
            GameObject ringCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ringCyl.name = "Disco_Alvo_Calcada";
            ringCyl.transform.SetParent(beaconGo.transform, false);
            ringCyl.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            ringCyl.transform.localScale = new Vector3(2.4f, 0.03f, 2.4f);
            Destroy(ringCyl.GetComponent<Collider>());
            entry.beaconRenderer = ringCyl.GetComponent<MeshRenderer>();
            entry.beaconRenderer.sharedMaterial = matBeaconOrange;

            GameObject pillarCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillarCyl.name = "Coluna_Sinalizadora";
            pillarCyl.transform.SetParent(beaconGo.transform, false);
            pillarCyl.transform.localPosition = new Vector3(0f, 1.35f, 0f);
            pillarCyl.transform.localScale = new Vector3(0.14f, 1.35f, 0.14f);
            Destroy(pillarCyl.GetComponent<Collider>());
            pillarCyl.GetComponent<MeshRenderer>().sharedMaterial = matBeaconOrange;
            entry.beaconRoot = beaconGo;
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

                // Garante dupla face real (front + back) para nunca sumir parede em lotes côncavos ou de qualquer ângulo
                tris.Add(baseIdx + 0); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
                tris.Add(baseIdx + 0); tris.Add(baseIdx + 2); tris.Add(baseIdx + 3);

                int backIdx = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
                norms.Add(-nrm); norms.Add(-nrm); norms.Add(-nrm); norms.Add(-nrm);
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(len * 0.25f, 0f));
                uvs.Add(new Vector2(len * 0.25f, h * 0.25f));
                uvs.Add(new Vector2(0f, h * 0.25f));
                tris.Add(backIdx + 0); tris.Add(backIdx + 2); tris.Add(backIdx + 1);
                tris.Add(backIdx + 0); tris.Add(backIdx + 3); tris.Add(backIdx + 2);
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
                if (align < 0.25f) continue; // Ignora paredes laterais ou dos fundos!
                float frontProj = Vector2.Dot(mid - center, dirHint);
                // Prioriza a parede mais externa voltada exatamente para a rua correta (ex: Rua do Bom Jesus e nunca o fundo do lote!)
                float score = align * 3.0f + frontProj * 0.35f + Mathf.Min(len, 18f) * 0.04f;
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
                if (e.corniceOverlayRenderer != null)
                {
                    e.corniceOverlayRenderer.sharedMaterial = matDegradedTrim;
                    e.corniceOverlayRenderer.gameObject.SetActive(false); // Cornija quebrada/ausente enquanto abandonado!
                }
                if (e.ruinsPropsRoot != null) e.ruinsPropsRoot.SetActive(true);
                if (e.restoredOrnamentsRoot != null) e.restoredOrnamentsRoot.SetActive(false);
                if (e.nightWindowsRoot != null) e.nightWindowsRoot.SetActive(false);
                if (e.plaqueRoot != null) e.plaqueRoot.SetActive(false);

                if (e.metadata != null)
                {
                    e.metadata.buildingName = $"[RUINA ABANDONADA] {e.displayLabel}";
                    e.metadata.iptuBuildingType = "IMOVEL DESTRUIDO / ABANDONADO";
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
                if (e.beaconRoot != null) e.beaconRoot.SetActive(false);
                return;
            }
            e.statusMarkerText.gameObject.SetActive(true);
            bool lockedByMystery = RecifeMysteryInvestigation.Instance != null &&
                                   !RecifeMysteryInvestigation.Instance.IsBuildingUnlockedForRestoration(e.osmId);
            if (lockedByMystery)
            {
                if (e.beaconRoot != null) e.beaconRoot.SetActive(false);
                e.statusMarkerText.text = $"[IMOVEL EM RUINAS — ESCRITURA DESAPARECIDA]\nInvestigue a pista do Modo Misterio para liberar a reforma!";
                e.statusMarkerText.color = new Color(0.82f, 0.56f, 1.0f);
                return;
            }

            if (e.beaconRoot != null) e.beaconRoot.SetActive(true);
            int rem = GetRemainingFrontLitter(e);
            if (e.beaconRenderer != null)
                e.beaconRenderer.sharedMaterial = (rem > 0) ? matBeaconOrange : matBeaconGreen;
            e.statusMarkerText.text = (rem > 0)
                ? $"★ RUINA ABANDONADA: {e.displayLabel} ★\nPASSO 1/2: APERTE [E], [C] OU CLIQUE P/ RETIRAR ESCOMBROS ({rem} restantes)"
                : $"★ {e.displayLabel} — ESCOMBROS LIMPOS! ★\nPASSO 2/2: APERTE [E], [C] OU CLIQUE P/ RESTAURAR E COLOCAR PLACA VENDE-SE!";
            e.statusMarkerText.color = (rem > 0)
                ? new Color(1.0f, 0.68f, 0.20f)
                : new Color(0.32f, 0.98f, 0.54f);
        }

        public string GetNearbyRevitalizePrompt(Vector3 playerPos)
        {
            IdleBuildingEntry e = FindNearestIdleBuilding(playerPos, 15.0f);
            if (e == null) return null;
            if (RecifeMysteryInvestigation.Instance != null &&
                !RecifeMysteryInvestigation.Instance.IsBuildingUnlockedForRestoration(e.osmId))
            {
                return "ESCRITURA PERDIDA: Siga a pista do Dossie (ou pergunte ao Urubu no Mangue) para destravar esta ruina!";
            }
            int rem = GetRemainingFrontLitter(e);
            if (rem > 0)
                return $"PASSO 1/2 NA RUINA: Aperte [E], [C] ou CLIQUE para limpar os escombros (faltam {rem})";
            return $"PASSO 2/2 — CALCADA LIMPA! Aperte [E], [C] ou CLIQUE para RESTAURAR O PREDIO (PLACA VENDE-SE)!";
        }

        public bool TryStartRevitalizationInteraction(Vector3 playerPos)
        {
            IdleBuildingEntry e = FindNearestIdleBuilding(playerPos, 15.0f);
            if (e == null) return false;

            if (RecifeMysteryInvestigation.Instance != null &&
                !RecifeMysteryInvestigation.Instance.IsBuildingUnlockedForRestoration(e.osmId))
            {
                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast("Encontre primeiro a Escritura Perdida seguindo a pista do Modo Misterio!");
                return true;
            }

            int rem = GetRemainingFrontLitter(e);
            if (rem > 0)
            {
                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"Ainda ha {rem} escombros/lixos na frente! Limpe com [E] ou Clique antes de restaurar.");
                return true;
            }

            // Restaura diretamente em prédio histórico colorido com placa de VENDE-SE (sem menu de nomes!)
            CompleteDirectRestorationWithForSaleSign(e);
            return true;
        }

        /// <summary>
        /// Permite também sincronizar/iniciar reforma via Câmera CTTU mais próxima se a frente já estiver limpa.
        /// </summary>
        public bool TrySyncFromCttuCamera(Vector3 cameraWorldPos)
        {
            IdleBuildingEntry best = FindNearestIdleBuilding(cameraWorldPos, 185f);
            if (best == null) return false;

            if (RecifeMysteryInvestigation.Instance != null &&
                !RecifeMysteryInvestigation.Instance.IsBuildingUnlockedForRestoration(best.osmId))
            {
                return false;
            }

            if (GetRemainingFrontLitter(best) == 0)
            {
                CompleteDirectRestorationWithForSaleSign(best);
                return true;
            }

            if (RecifeGtaSaHudAndMenu.Instance != null)
            {
                RecifeGtaSaHudAndMenu.Instance.SetGpsTarget(best.EntranceXZ, $"[RUINA] {best.displayLabel}");
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"CTTU localizou a ruina {best.displayLabel} no GPS! Limpe os escombros para restaurar.");
            }
            return true;
        }

        private void OpenUseChoiceForBuilding(IdleBuildingEntry entry)
        {
            CompleteDirectRestorationWithForSaleSign(entry);
        }

        public static string GetUseTypeTitle(RevitalizedUseType use) => "VENDE-SE (IMOVEL RESTAURADO)";

        public void ConfirmRevitalizationChoice(RevitalizedUseType chosenUse)
        {
            if (PendingChoiceBuilding != null && !PendingChoiceBuilding.isRevitalized)
            {
                var target = PendingChoiceBuilding;
                PendingChoiceBuilding = null;
                CompleteDirectRestorationWithForSaleSign(target);
            }
        }

        public void CompleteDirectRestorationWithForSaleSign(IdleBuildingEntry e)
        {
            if (e == null || e.isRevitalized) return;
            PendingChoiceBuilding = null;
            e.isRevitalized = true;

            // Remove todas as ruínas, buracos, tábuas e mato, e revela a fachada colorida restaurada + cornijas brancas!
            if (e.ruinsPropsRoot != null) e.ruinsPropsRoot.SetActive(false);
            if (e.restoredOrnamentsRoot != null) e.restoredOrnamentsRoot.SetActive(true);

            Material restoredMat = matRestoredPalettes[e.paletteIndex % matRestoredPalettes.Length];
            if (e.facadeOverlayRenderer != null) e.facadeOverlayRenderer.sharedMaterial = restoredMat;
            if (e.corniceOverlayRenderer != null)
            {
                e.corniceOverlayRenderer.gameObject.SetActive(true);
                e.corniceOverlayRenderer.sharedMaterial = matRestoredTrimWhite;
            }

            bool nightNow = RecifeNightLightingController.Instance != null &&
                            RecifeNightLightingController.Instance.ComputeNightFactor() > 0.45f;
            if (e.nightWindowsRoot != null) e.nightWindowsRoot.SetActive(nightNow);

            if (e.plaqueRoot != null)
            {
                if (e.plaqueText != null)
                    e.plaqueText.text = "IMOVEL HISTORICO RESTAURADO\nPRONTO PARA UM NOVO FUTURO NO RECIFE";
                e.plaqueRoot.SetActive(true);
            }
            UpdateIdleMarkerLabel(e);

            if (e.metadata != null)
            {
                e.metadata.buildingName = $"[VENDE-SE • RESTAURADO] {e.displayLabel}";
                e.metadata.iptuBuildingType = "VENDE-SE — PATRIMONIO RESTAURADO P/ NOVO USO";
            }

            if (sfxRevitalizeSuccess != null)
                AudioSource.PlayClipAtPoint(sfxRevitalizeSuccess, e.entranceWorldPos + Vector3.up * 2f, 0.9f);

            if (RecifeCitizenSystem.Instance != null)
                RecifeCitizenSystem.Instance.RewardBuildingRevitalized();

            if (RecifeGameModeManager.Instance != null)
                RecifeGameModeManager.Instance.AddRevitalizationTimeBonus();

            var gm = RecifeGameModeManager.Instance;
            if (gm != null && !gm.isRunEnded)
            {
                if (RecifeMysteryInvestigation.Instance != null && gm.currentMode == RecifeGameModeManager.GameMode.Misterio)
                {
                    RecifeMysteryInvestigation.Instance.AdvanceAfterBuildingRestored(e.osmId);
                }
                else if (gm.currentMode == RecifeGameModeManager.GameMode.Misterio)
                {
                    RouteGpsToNearestPendingBuilding();
                }

                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"PREDIO RESTAURADO! Placa 'VENDE-SE' instalada para o futuro do Recife!");
            }
        }

        public void RefreshAllMarkersForMysteryState()
        {
            for (int i = 0; i < entries.Count; i++)
                UpdateIdleMarkerLabel(entries[i]);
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
                // Aponta o GPS exatamente para a entrada frontal na rua correta (e nunca para o meio/fundo do quarteirão!)
                hud.SetGpsTarget(next.EntranceXZ, $"[REVITALIZAR] {next.displayLabel}");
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

