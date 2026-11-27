using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using RecifeVR;

[InitializeOnLoad]
public class RecifeVRSceneSetup
{
    private const string SCENE_PATH = "Assets/Scenes/RecifeMarcoZeroVR.unity";
    private const string DB_JSON_PATH = "Assets/Recife3D/city_database_unity.json";
    private const string GEN_DIR = "Assets/Recife3D/Generated";
    private const string FLAG_FILE = "Temp/RecifeCityBuilt_v5.flag";

    [Serializable]
    private class SubVolumeData
    {
        public int objectid;
        public float height_m;
        public float area_m2;
        public float cx;
        public float cz;
        public float[] poly_flat_xz;
    }

    [Serializable]
    private class BuildingData
    {
        public int index;
        public long osm_id;
        public string name;
        public string street;
        public string number;
        public int quadra;
        public int lote;
        public float ux;
        public float uz;
        public float dist_marco_zero_m;
        public float width_m;
        public float depth_m;
        public float footprint_area_m2;
        public float height_main_m;
        public float height_max_m;
        public int estimated_floors;
        public string year_built;
        public float iptu_built_area_m2;
        public string iptu_type;
        public string architectural_style;
        public float[] facade_color;
        public float[] trim_color;
        public float[] roof_color;
        public bool has_domes;
        public string[] pois_inside;
        public float[] poly_flat_xz;
        public List<SubVolumeData> sub_volumes;
    }

    [Serializable]
    private class StreetSegmentData
    {
        public float[] pts_flat_xz;
    }

    [Serializable]
    private class StreetData
    {
        public string name;
        public string highway_type;
        public string surface;
        public int lanes;
        public float width_m;
        public float total_length_m;
        public List<StreetSegmentData> segments;
    }

    [Serializable]
    private class CityDatabasePayload
    {
        public int total_buildings;
        public int total_streets;
        public List<BuildingData> buildings;
        public List<StreetData> streets;
    }

    static RecifeVRSceneSetup()
    {
        EditorApplication.delayCall += AutoBuildIfNeeded;
    }

    private static void AutoBuildIfNeeded()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        if ((!File.Exists(FLAG_FILE) || !File.Exists(SCENE_PATH)) && File.Exists(DB_JSON_PATH))
        {
            BuildCompleteRecifeCity();
            File.WriteAllText(FLAG_FILE, DateTime.Now.ToString("O"));
            return;
        }

        // Quando o Editor abrir interativamente (ex: ao sair do Safe Mode ou abrir pelo Unity Hub),
        // abrir automaticamente a cena RecifeMarcoZeroVR.unity e focar a câmera no Marco Zero!
        if (!Application.isBatchMode && File.Exists(SCENE_PATH))
        {
            var active = EditorSceneManager.GetActiveScene();
            if (active.path != SCENE_PATH)
            {
                EditorSceneManager.OpenScene(SCENE_PATH, OpenSceneMode.Single);
                if (SceneView.lastActiveSceneView != null)
                {
                    SceneView.lastActiveSceneView.LookAt(new Vector3(-15f, 12f, 45f), Quaternion.Euler(18f, -30f, 0f), 95f);
                }
            }
        }
    }

    [MenuItem("RecifeVR/1. Construir Cidade 3D Completa 1:1 (463 Edifícios + 225 Vias + Banco de Dados)")]
    public static void BuildCompleteRecifeCity()
    {
        Debug.Log("[RecifeVR] Iniciando construção da Ilha do Recife 1:1 a partir das bases LiDAR + IPTU 2026 + OSM...");

        if (!File.Exists(DB_JSON_PATH))
        {
            Debug.LogError("[RecifeVR] Arquivo de banco de dados não encontrado: " + DB_JSON_PATH);
            return;
        }

        Directory.CreateDirectory("Assets/Scenes");
        Directory.CreateDirectory(GEN_DIR);

        CityDatabasePayload db = JsonUtility.FromJson<CityDatabasePayload>(File.ReadAllText(DB_JSON_PATH));
        if (db == null || db.buildings == null)
        {
            Debug.LogError("[RecifeVR] Falha ao desserializar city_database_unity.json");
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 1. Iluminação Solar Tropical do Recife + Ambiente
        SetupLightingAndSky();

        // 2. Gerar Texturas Arquitetônicas Procedurais Limpas (Janelas, Cornijas, Calçamento, Rosa dos Ventos)
        Shader stdShader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
        Texture2D facadeTex = CreateArchitecturalFacadeTexture();
        Texture2D rioBrancoEmissionMask = CreateWindowEmissionMaskGrid("Tex_RioBranco_WindowEmissionMask.png", true);
        Texture2D island20pctEmissionMask = CreateWindowEmissionMaskGrid("Tex_Ilha_WindowEmissionMask_20pct.png", false);
        Texture2D cobbleTex = CreateCobblestoneTexture();
        string realRosaPath = $"{GEN_DIR}/Tex_Rosa_Dos_Ventos_Cicero_Dias_Real.png";
        AssetDatabase.ImportAsset(realRosaPath, ImportAssetOptions.ForceUpdate);
        Texture2D rosaTex = AssetDatabase.LoadAssetAtPath<Texture2D>(realRosaPath) ?? CreateRosaDosVentosTexture();
        Texture2D wavesRioBrancoTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_AvRioBranco_PedraPortuguesa_Waves.png");
        List<Material> rioBrancoLitMaterials = new List<Material>();

        Material matIslandGround = CreateSavedMaterial("Mat_Chao_Ilha_Paralelepipedo", stdShader, new Color(0.68f, 0.66f, 0.62f), cobbleTex, 0.12f);
        matIslandGround.mainTextureScale = new Vector2(180f, 320f);

        Material matAsphalt = CreateSavedMaterial("Mat_Via_Asfalto_Recife", stdShader, new Color(0.18f, 0.19f, 0.22f), null, 0.22f);
        Material matPedestrian = CreateSavedMaterial("Mat_Via_Pedra_Historica", stdShader, new Color(0.52f, 0.49f, 0.44f), cobbleTex, 0.18f);
        matPedestrian.mainTextureScale = new Vector2(14f, 14f);

        // Paralelepípedo cinza real (UV planar mundial = sentido infinito perfeitamente ordenado em todos os cruzamentos!)
        Texture2D internalCobbleTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Paralelepipedo_RuaInterna_Real.png");
        Material matInternalCobble = CreateSavedMaterial(
            "Mat_Via_Paralelepipedo_RuasInternas_Real",
            stdShader,
            new Color(0.82f, 0.82f, 0.82f),
            internalCobbleTex != null ? internalCobbleTex : cobbleTex,
            0.16f);
        matInternalCobble.mainTextureScale = Vector2.one;

        Material matRioBranco = CreateSavedMaterial("Mat_AvRioBranco_PedraPortuguesa_Ondas", stdShader, Color.white, wavesRioBrancoTex, 0.22f);
        if (matRioBranco.mainTexture != null) matRioBranco.mainTextureScale = new Vector2(3.0f, 25.0f);

        CreateProceduralWaterTextures(out Texture2D waterAlbedoTex, out Texture2D waterNormalTex);
        Material matWater = CreateSavedMaterial("Mat_Rio_Capibaribe_Estuario", stdShader, Color.white, waterAlbedoTex, 0.88f);
        matWater.mainTextureScale = new Vector2(85f, 85f);
        if (waterNormalTex != null && matWater.HasProperty("_BumpMap"))
        {
            matWater.SetTexture("_BumpMap", waterNormalTex);
            matWater.SetTextureScale("_BumpMap", new Vector2(110f, 110f));
            matWater.SetFloat("_BumpScale", 0.85f);
            matWater.EnableKeyword("_NORMALMAP");
        }
        if (matWater.HasProperty("_Metallic")) matWater.SetFloat("_Metallic", 0.18f);
        Material matRosa = CreateSavedMaterial("Mat_Rosa_Dos_Ventos_Cicero_Dias", stdShader, Color.white, rosaTex, 0.25f);
        Material matRoof = CreateSavedMaterial("Mat_Telhado_Ceramico_Recife", stdShader, new Color(0.54f, 0.28f, 0.19f), null, 0.15f);
        Material matDomeCopper = CreateSavedMaterial("Mat_Cupula_Metalica_Historica", stdShader, new Color(0.28f, 0.29f, 0.31f), null, 0.68f);
        Material matTreeTrunk = CreateSavedMaterial("Mat_Tronco_Palmeira_Imperial", stdShader, new Color(0.42f, 0.36f, 0.30f), null, 0.10f);
        Material matTreeCrown = CreateSavedMaterial("Mat_Copa_Arvore_Tropical", stdShader, new Color(0.18f, 0.42f, 0.20f), null, 0.15f);

        // Cache de materiais de fachada por cor/estilo
        Dictionary<string, Material> facadeMatCache = new Dictionary<string, Material>();

        // 3. Raiz Organizacional do Mapa 1:1
        GameObject cityRoot = new GameObject("IlhaDoRecife_Mapa3D_1to1");

        // =========================================================================
        // CAMADA 01: TERRENO DA ILHA, CAIS PORTUÁRIO, RIOS E PRAÇAS MONUMENTAIS
        // =========================================================================
        GameObject terrainGroup = new GameObject("01_Terreno_Ilha_Cais_Pracas_E_Rios");
        terrainGroup.transform.SetParent(cityRoot.transform, false);

        // Plano de Água Estuarino + Rio Capibaribe (sem MeshCollider sólido para permitir mergulhar e nadar!)
        GameObject waterObj = GameObject.CreatePrimitive(PrimitiveType.Plane);
        waterObj.name = "Oceano_E_Rio_Capibaribe";
        waterObj.transform.SetParent(terrainGroup.transform, false);
        waterObj.transform.position = new Vector3(-100f, -0.22f, 220f);
        waterObj.transform.localScale = new Vector3(220f, 1f, 240f);
        UnityEngine.Object.DestroyImmediate(waterObj.GetComponent<Collider>());
        waterObj.GetComponent<Renderer>().sharedMaterial = matWater;
        waterObj.AddComponent<RecifeWaterAnimation>();

        // Leito Sólido de Segurança sob o Rio (topo em Y = -2.20m — permite nadar na água Y=-0.22m sem nunca cair fora do mapa!)
        GameObject safetyFloor = new GameObject("Chao_Seguranca_AntiQueda_Solido");
        safetyFloor.transform.SetParent(terrainGroup.transform, false);
        safetyFloor.transform.position = new Vector3(-100f, -7.20f, 220f);
        var safetyBox = safetyFloor.AddComponent<BoxCollider>();
        safetyBox.size = new Vector3(3000f, 10.0f, 3000f);

        // Plataforma Sólida da Ilha do Recife recortada EXATAMENTE no contorno geográfico real da ilha (ZERO rebarbas cinzas retangulares!)
        Vector2[] islandShorelinePoly = new Vector2[]
        {
            // Orla Leste (Porto / Marco Zero / Armazéns — subindo de Sul para Norte)
            new Vector2(-200f, -420f),
            new Vector2(-150f, -300f),
            new Vector2( -90f, -200f),
            new Vector2( -32f, -105f),
            new Vector2(  25.5f, -58f),
            new Vector2(  25.5f,  70f),
            new Vector2(  55f,   112f),
            new Vector2(  95f,   165f),
            new Vector2( 115f,   225f),
            new Vector2( 110f,   345f),
            new Vector2( 175f,   425f),
            new Vector2( 205f,   520f),
            new Vector2( 205f,   740f),
            new Vector2( 170f,  1090f),
            // Orla Oeste (Rio Capibaribe / Cais do Apolo / Mangue — descendo de Norte para Sul)
            new Vector2(-185f,  1090f),
            new Vector2(-210f,   800f),
            new Vector2(-148f,   620f),
            new Vector2(-236f,   460f),
            new Vector2(-221f,   332f), // Topo Norte da Mureta do Cais do Apolo
            new Vector2(-262f,   210f), // Cais do Apolo / Porto Digital
            new Vector2(-300f,   100f), // Cabeceira Norte da Ponte Buarque de Macedo
            new Vector2(-315f,    78f), // Cabeceira Sul da Ponte Buarque de Macedo
            new Vector2(-373f,   -52f), // Cabeceira da Ponte Maurício de Nassau
            new Vector2(-350f,  -135f), // Margem Sul após Maurício de Nassau
            new Vector2(-320f,  -240f), // Cais da Alfândega Oeste
            new Vector2(-276f,  -340f),
            new Vector2(-245f,  -420f)
        };

        GameObject islandBase = new GameObject("Chao_Solido_Ilha_Do_Recife_Caminhavel_E_Dirigivel");
        islandBase.transform.SetParent(terrainGroup.transform, false);
        islandBase.transform.position = new Vector3(0f, -1.0f, 0f);
        Mesh islandMesh = BuildExtrudedBuildingMesh(islandShorelinePoly, 1.0f, "Mesh_Terreno_Ilha_Recife_Real");
        if (islandMesh != null)
        {
            var imf = islandBase.AddComponent<MeshFilter>();
            imf.sharedMesh = islandMesh;
            var imr = islandBase.AddComponent<MeshRenderer>();
            imr.sharedMaterials = new Material[] { matPedestrian, matIslandGround };
            var imc = islandBase.AddComponent<MeshCollider>();
            imc.sharedMesh = islandMesh;
        }

        // Muro de Contenção de Granito do Cais do Marco Zero (X = +25.5m) COM ABERTURA NA ESCADARIA (Z = -6m) PARA ENTRAR E NADAR NO RIO!
        AddPartCube(terrainGroup.transform, "Cais_Do_Marco_Zero_Muro_Granito",
            new Vector3(25.5f, -0.25f, 5f), new Vector3(1.2f, 0.70f, 130f), matPedestrian);
        AddPartCube(terrainGroup.transform, "Cais_Do_Marco_Zero_Peitoril_Sul",
            new Vector3(25.5f, 0.35f, -35.5f), new Vector3(1.4f, 0.20f, 49f), matPedestrian);
        AddPartCube(terrainGroup.transform, "Cais_Do_Marco_Zero_Peitoril_Norte",
            new Vector3(25.5f, 0.35f, 34.5f), new Vector3(1.4f, 0.20f, 71f), matPedestrian);

        // Escadaria sólida caminhável de acesso à água no Píer do Marco Zero (com colisores para descer e subir nadando!)
        for (int st = 0; st < 4; st++)
        {
            GameObject stepGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stepGo.name = $"Pier_MarcoZero_Degrau_{st + 1}";
            stepGo.transform.SetParent(terrainGroup.transform, false);
            stepGo.transform.position = new Vector3(26.3f + st * 0.85f, -0.02f - st * 0.11f, -6f);
            stepGo.transform.localScale = new Vector3(1.05f, 0.22f, 9.5f);
            stepGo.GetComponent<Renderer>().sharedMaterial = matPedestrian;
        }

        // O Barquinho / Catamarã de Travessia do Marco Zero ao Parque das Esculturas (Física de Flutuação Suave — Imagem 7)
        GameObject boat = new GameObject("Barquinho_Travessia_MarcoZero_Brennand");
        boat.transform.SetParent(terrainGroup.transform, false);
        boat.transform.position = new Vector3(30.5f, -0.22f, -6.0f);
        boat.transform.rotation = Quaternion.Euler(0f, 32f, 0f);

        Material matBoatHull = CreateSavedMaterial("Mat_Barco_Casco_AzulBranco", stdShader, new Color(0.12f, 0.42f, 0.72f), null, 0.55f);
        Material matBoatDeck = CreateSavedMaterial("Mat_Barco_Conves_Madeira", stdShader, new Color(0.62f, 0.46f, 0.28f), null, 0.25f);
        Material matBoatCanopy = CreateSavedMaterial("Mat_Barco_Toldo_Amarelo", stdShader, new Color(0.95f, 0.82f, 0.15f), null, 0.20f);

        AddPartCube(boat.transform, "Casco_Principal", new Vector3(0f, 0.35f, 0f), new Vector3(3.2f, 0.85f, 8.5f), matBoatHull);
        AddPartCube(boat.transform, "Borda_Branca", new Vector3(0f, 0.82f, 0f), new Vector3(3.35f, 0.15f, 8.6f), matPedestrian);
        AddPartCube(boat.transform, "Conves_Madeira", new Vector3(0f, 0.75f, 0f), new Vector3(2.9f, 0.08f, 7.8f), matBoatDeck);
        AddPartCube(boat.transform, "Toldo_Amarelo", new Vector3(0f, 2.35f, -0.2f), new Vector3(3.0f, 0.08f, 6.2f), matBoatCanopy);
        AddPartCube(boat.transform, "Haste_Toldo_1", new Vector3(-1.35f, 1.55f, 2.6f), new Vector3(0.06f, 1.6f, 0.06f), matBoatHull);
        AddPartCube(boat.transform, "Haste_Toldo_2", new Vector3( 1.35f, 1.55f, 2.6f), new Vector3(0.06f, 1.6f, 0.06f), matBoatHull);
        AddPartCube(boat.transform, "Haste_Toldo_3", new Vector3(-1.35f, 1.55f, -2.8f), new Vector3(0.06f, 1.6f, 0.06f), matBoatHull);
        AddPartCube(boat.transform, "Haste_Toldo_4", new Vector3( 1.35f, 1.55f, -2.8f), new Vector3(0.06f, 1.6f, 0.06f), matBoatHull);
        boat.AddComponent<RecifeBoatFloating>();

        // Esplanada da Praça Rio Branco (Marco Zero) - Topo em Y = 0.08m
        GameObject pracaMZ = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pracaMZ.name = "Esplanada_Praca_Rio_Branco_Marco_Zero";
        pracaMZ.transform.SetParent(terrainGroup.transform, false);
        pracaMZ.transform.position = new Vector3(0f, 0.04f, 5f);
        pracaMZ.transform.localScale = new Vector3(50f, 0.08f, 110f);
        pracaMZ.GetComponent<Renderer>().sharedMaterial = matPedestrian;

        // Rosa dos Ventos de Cícero Dias (Diâmetro real = 43.0m -> Raio = 21.5m em (2, 0.14, 0))
        GameObject rosaObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rosaObj.name = "Rosa_Dos_Ventos_Cicero_Dias_43m_Km0";
        rosaObj.transform.SetParent(terrainGroup.transform, false);
        rosaObj.transform.position = new Vector3(2f, 0.13f, 0f);
        rosaObj.transform.localScale = new Vector3(43.0f, 0.03f, 43.0f);
        UnityEngine.Object.DestroyImmediate(rosaObj.GetComponent<Collider>());
        rosaObj.GetComponent<Renderer>().sharedMaterial = matRosa;

        // Monumento Busto do Barão do Rio Branco (+24.3m Leste, +31.4m Norte)
        CreateBaraoMonument(terrainGroup.transform, new Vector3(24.3f, 0.08f, 31.4f), matPedestrian, matDomeCopper);

        // Palmeiras Imperiais e Árvores Históricas da Praça Rio Branco (Marco Zero)
        CreateMarcoZeroTrees(terrainGroup.transform, matTreeTrunk, matTreeCrown);

        // Dique dos Arrecifes, Águas do Capibaribe e Parque das Esculturas de Francisco Brennand (+260m Leste, -363m Sul, 446.7m do Marco Zero)
        BuildBrennandSculptureParkAndWater(terrainGroup.transform, stdShader);

        // Mobiliário Urbano, Muretas do Cais do Apolo em X, Ponte Buarque de Macedo, Paradas de Ônibus e Semáforos
        BuildUrbanFurnitureAndWaterfront(terrainGroup.transform, stdShader);

        // Bares da Rua da Moeda: Cadeiras Plásticas 3D (Plastic_Chair.obj) Vermelhas e Amarelas + Mesas + Guarda-sóis!
        BuildRuaDaMoedaBars(terrainGroup.transform, stdShader);

        // =========================================================================
        // CAMADA 02: MALHA VIÁRIA (225 RUAS, AVENIDAS, CALÇADÕES E PONTES 1:1)
        // =========================================================================
        GameObject streetsGroup = new GameObject($"02_Malha_Viaria_{db.streets.Count}_Logradouros_E_Pontes");
        streetsGroup.transform.SetParent(cityRoot.transform, false);

        int builtStreets = 0;
        foreach (var st in db.streets)
        {
            if (st.segments == null || st.segments.Count == 0) continue;
            // O Dique de Brennand já possui geometria própria (Molhe_Arrecifes_Naturais_Arenito); evita fita de rua atravessando a água!
            if (st.name.Contains("Dique do Recife")) continue;

            // Ignora pequenos trechos de píer/escada OSM (Via_Interna_*) que avançam sobre a água a Leste do Cais do Marco Zero (X > 25.6m)
            if (st.name.StartsWith("Via_Interna_"))
            {
                bool overMarcoZeroWater = false;
                for (int si = 0; si < st.segments.Count && !overMarcoZeroWater; si++)
                {
                    var arr = st.segments[si].pts_flat_xz;
                    if (arr == null) continue;
                    for (int pi = 0; pi + 1 < arr.Length; pi += 2)
                    {
                        if (arr[pi] > 25.6f && arr[pi + 1] > -65f && arr[pi + 1] < 95f)
                        {
                            overMarcoZeroWater = true;
                            break;
                        }
                    }
                }
                if (overMarcoZeroWater) continue;
            }

            GameObject stObj = new GameObject($"Via_{SanitizeName(st.name)}_{st.total_length_m:F0}m");
            stObj.transform.SetParent(streetsGroup.transform, false);

            var stMeta = stObj.AddComponent<RecifeStreetMetadata>();
            stMeta.streetName = st.name;
            stMeta.highwayType = st.highway_type;
            stMeta.surfaceType = st.surface;
            stMeta.lanes = st.lanes;
            stMeta.widthMeters = st.width_m;
            stMeta.totalLengthMeters = st.total_length_m;
            stMeta.segmentCount = st.segments.Count;

            bool isMainAvenue = st.name.Contains("Cais do Apolo") ||
                                st.name.Contains("Alfredo Lisboa") ||
                                st.name.Contains("Marquês de Olinda") ||
                                st.name.Contains("Marques de Olinda") ||
                                st.name.Contains("Barbosa Lima") ||
                                st.name.Contains("Cais da Alfândega") ||
                                st.name.Contains("Cais da Alfandega") ||
                                st.name.Contains("Ponte") ||
                                st.name.Contains("Rio Branco") ||
                                st.name.Contains("Marco Zero") ||
                                st.highway_type == "primary" ||
                                st.highway_type == "secondary" ||
                                st.highway_type == "trunk";

            bool isInternalCobble = !isMainAvenue && st.highway_type != "footway" && st.highway_type != "cycleway" && st.highway_type != "path";
            bool isPed = st.highway_type == "pedestrian" || st.surface == "paving_stones" || st.surface == "sett" || st.surface == "cobblestone" || st.name.Contains("Rio Branco") || st.name.Contains("Bom Jesus") || st.name.Contains("Moeda");
            // Avenida Rio Branco fica sempre como UM CHÃO SÓ, inteiro e contínuo (Y = 0.20m) acima de qualquer rua transversal!
            float yOffset = st.name.Contains("Ponte") ? 0.22f
                          : (st.name.Contains("Rio Branco") ? 0.20f
                          : (isPed ? 0.13f : 0.11f));

            Mesh roadMesh = BuildStreetRibbonMesh(st, yOffset, isInternalCobble);
            if (roadMesh != null && roadMesh.vertexCount > 0)
            {
                var mf = stObj.AddComponent<MeshFilter>();
                mf.sharedMesh = roadMesh;
                var mr = stObj.AddComponent<MeshRenderer>();
                Material chosenRoadMat = matAsphalt;
                if (st.name.Contains("Rio Branco")) chosenRoadMat = matRioBranco;
                else if (isInternalCobble) chosenRoadMat = matInternalCobble;
                else if (isPed) chosenRoadMat = matPedestrian;
                mr.sharedMaterial = chosenRoadMat;
                var mc = stObj.AddComponent<MeshCollider>();
                mc.sharedMesh = roadMesh;
                builtStreets++;
            }
        }

        // =========================================================================
        // CAMADA 03: EDIFÍCIOS INDIVIDUAIS (463 OBJETOS + BANCO DE DADOS + VOLUMES LiDAR)
        // =========================================================================
        GameObject buildingsGroup = new GameObject($"03_Edificios_{db.buildings.Count}_Objetos_E_BancoDeDados");
        buildingsGroup.transform.SetParent(cityRoot.transform, false);

        Dictionary<int, Transform> quadraFolders = new Dictionary<int, Transform>();
        int builtBuildings = 0;

        foreach (var b in db.buildings)
        {
            if (b.poly_flat_xz == null || b.poly_flat_xz.Length < 6) continue;

            int q = b.quadra;
            if (!quadraFolders.TryGetValue(q, out Transform qFolder))
            {
                string qTitle = q > 0 ? $"Quadra_{q:D3}" : "Quadra_Sem_Codigo_PCR";
                GameObject qObj = new GameObject(qTitle);
                qObj.transform.SetParent(buildingsGroup.transform, false);
                qFolder = qObj.transform;
                quadraFolders[q] = qFolder;
            }

            string shortTitle = !string.IsNullOrEmpty(b.name) ? b.name.Split('(')[0].Trim() : "Edificio";
            string objName = $"[Q{q:D3}] {b.street}, {b.number} - {shortTitle} ({b.height_max_m:F1}m)";
            GameObject bObj = new GameObject(objName);
            bObj.transform.SetParent(qFolder, false);
            bObj.transform.position = new Vector3(b.ux, 0f, b.uz);

            // Anexar Componente de Banco de Dados Oficial (IPTU 2026 + LiDAR + OSM)
            var meta = bObj.AddComponent<RecifeBuildingMetadata>();
            meta.buildingIndex = b.index;
            meta.osmId = b.osm_id;
            meta.buildingName = b.name;
            meta.streetName = b.street;
            meta.houseNumber = b.number;
            meta.quadraOficial = b.quadra;
            meta.loteOficial = b.lote;
            meta.centerMarcoZeroMeters = new Vector2(b.ux, b.uz);
            meta.distanceFromMarcoZeroM = b.dist_marco_zero_m;
            meta.widthMeters = b.width_m;
            meta.depthMeters = b.depth_m;
            meta.footprintAreaM2 = b.footprint_area_m2;
            meta.heightMainMeters = b.height_main_m;
            meta.heightMaxDomeOrTowerMeters = b.height_max_m;
            meta.estimatedFloors = b.estimated_floors;
            meta.hasDomesOrTowers = b.has_domes || (b.sub_volumes != null && b.sub_volumes.Count > 0);
            meta.yearBuilt = b.year_built;
            meta.iptuBuiltAreaM2 = b.iptu_built_area_m2;
            meta.iptuBuildingType = b.iptu_type;
            meta.architecturalStyle = b.architectural_style;
            meta.poisInside = b.pois_inside;

            if (b.facade_color != null && b.facade_color.Length >= 3)
                meta.facadeColor = new Color(b.facade_color[0], b.facade_color[1], b.facade_color[2]);
            if (b.trim_color != null && b.trim_color.Length >= 3)
                meta.trimColor = new Color(b.trim_color[0], b.trim_color[1], b.trim_color[2]);
            if (b.roof_color != null && b.roof_color.Length >= 3)
                meta.roofColor = new Color(b.roof_color[0], b.roof_color[1], b.roof_color[2]);

            int vCount = b.poly_flat_xz.Length / 2;
            Vector2[] localPoly = new Vector2[vCount];
            meta.footprintVerticesXZ = new Vector2[vCount];
            for (int i = 0; i < vCount; i++)
            {
                float vx = b.poly_flat_xz[i * 2];
                float vz = b.poly_flat_xz[i * 2 + 1];
                meta.footprintVerticesXZ[i] = new Vector2(vx, vz);
                localPoly[i] = new Vector2(vx - b.ux, vz - b.uz);
            }

            // Tratamento arquitetônico especial 1:1 para o Edifício Sede do Porto Digital (Antigo BANDEPE - Acácio Gil Borsoi, Cais do Apolo 222)
            if (b.osm_id == 284701544)
            {
                bObj.name = "[Q210] Cais do Apolo, 222 - Edifício Sede do Porto Digital (Antigo BANDEPE - Acácio Gil Borsoi, 60.5m)";
                meta.buildingName = "Edifício Sede do Porto Digital (Antigo Edifício Sede do BANDEPE — Acácio Gil Borsoi, 1969)";
                meta.streetName = "Cais do Apolo";
                meta.houseNumber = "222";
                meta.quadraOficial = 210;
                meta.yearBuilt = "1969";
                meta.estimatedFloors = 16;
                meta.heightMainMeters = 54.5f;
                meta.heightMaxDomeOrTowerMeters = 60.5f;
                meta.architecturalStyle = "Modernismo Brutalista Pernambucano (Acácio Gil Borsoi — Concreto Aparente, Brise-Soleil Vertical e Cortina de Vidro Verde)";
                BuildPortoDigitalBandepeBuilding(bObj, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para o Edifício Sede do Banco do Brasil (Rubem de Almeida Serra, 1960 / Mural Paulo Werneck)
            if (b.osm_id == 371960106)
            {
                bObj.name = "[Q165] Av. Rio Branco, 240 - Edifício Sede do Banco do Brasil (Rubem de Almeida Serra, Mural Paulo Werneck, 66.8m)";
                meta.buildingName = "Edifício Sede do Banco do Brasil (Rubem de Almeida Serra, 1960 — Mural de Azulejos Paulo Werneck)";
                meta.streetName = "Avenida Rio Branco";
                meta.houseNumber = "240";
                meta.quadraOficial = 165;
                meta.yearBuilt = "1960";
                meta.estimatedFloors = 15;
                meta.heightMainMeters = 65.0f;
                meta.heightMaxDomeOrTowerMeters = 66.78f;
                meta.architecturalStyle = "Modernismo Institucional (Rubem de Almeida Serra — Fachada em Fitas de Vidro, Embasamento com Escadarias, Mural de Azulejos Paulo Werneck e Fachada Cais do Apolo em Pastilhas Azuis)";
                BuildBancoDoBrasilBuilding(bObj, stdShader);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para o Palacete Eclético Av. Alfredo Lisboa (OSM 371959971 - Imagem 1 no lugar da Imagem 2)
            if (b.osm_id == 371959971)
            {
                bObj.name = "[Q170] Av. Alfredo Lisboa, 18 - Palacete Eclético (1915, Torres Cilíndricas, Cúpulas de Zinco, Marquise de Madeira)";
                meta.buildingName = "Palacete Eclético Av. Alfredo Lisboa (Torres Cilíndricas, Marquise de Madeira, Janela Tripla em Arco)";
                meta.streetName = "Avenida Alfredo Lisboa";
                meta.houseNumber = "18";
                meta.quadraOficial = 170;
                meta.yearBuilt = "1915";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 19.42f;
                meta.heightMaxDomeOrTowerMeters = 24.44f;
                meta.architecturalStyle = "Ecletismo Cosmopolita / Beaux-Arts (Torres Cilíndricas Gêmeas, Cúpulas de Zinco, Marquise Rústica de Madeira e Janela Tripla)";
                BuildAssociacaoComercialBuilding(bObj, stdShader);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para a Caixa Cultural Recife (OSM 371959997, 1912 - Versão Original Restaurada)
            if (b.osm_id == 371959997)
            {
                bObj.name = "[Q168] Av. Alfredo Lisboa, 505 - Caixa Cultural Recife (Antigo London & River Plate Bank, 1912, Torres Cilíndricas)";
                meta.buildingName = "Caixa Cultural Recife (Antigo London & River Plate Bank / Bolsa de Valores PE/PB, 1912)";
                meta.streetName = "Avenida Alfredo Lisboa";
                meta.houseNumber = "505";
                meta.quadraOficial = 168;
                meta.yearBuilt = "1912";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 19.42f;
                meta.heightMaxDomeOrTowerMeters = 24.44f;
                meta.architecturalStyle = "Ecletismo Corporativo (Fachada Amarela, Embasamento em Pedra e Torres Cilíndricas com Cúpulas Prateadas)";
                BuildCaixaCulturalBuilding(bObj, stdShader);
                builtBuildings++;
                continue;
            }

            // Ajuste fiel de cor e fachada modernista para o edifício vizinho (Av. Rio Branco 243 / 261, esquina com Cais do Apolo - Foto 1)
            if (b.osm_id == 371960168)
            {
                meta.buildingName = "Edifício Modernista Av. Rio Branco, 243 / 261 (Esquina Cais do Apolo)";
                meta.facadeColor = new Color(0.89f, 0.86f, 0.77f); // Bege claro real da Foto 1
            }
            else if (b.osm_id == 371960188 || b.osm_id == 371960069 || b.osm_id == 371959992)
            {
                meta.facadeColor = new Color(0.79f, 0.82f, 0.85f); // Cinza-azulado claro real ao lado do 261 (Foto 1)
            }
            else if (b.osm_id == 371960007)
            {
                meta.buildingName = "Sobrado Histórico Av. Rio Branco, 162 (Esq. Rua do Apolo / Teatro Apolo)";
                meta.facadeColor = new Color(0.88f, 0.83f, 0.73f); // Bege/areia histórico colonial
            }
            else if (b.osm_id == 371960025 || b.osm_id == 371960181 || b.osm_id == 371960178 || b.osm_id == 371960162 || b.osm_id == 371960066 || b.osm_id == 371960127)
            {
                meta.facadeColor = new Color(0.88f, 0.84f, 0.75f); // Creme/areia histórico real da Rua Álvares Cabral / Marquês de Olinda (Fotos 2, 3 e 4)
            }

            // Identifica o perfil de iluminação noturna por edifício (17:40 -> 03:00 AM):
            // - Av. Rio Branco: ~56% das janelas acesas organicamente
            // - TODOS os demais edifícios da ilha (incluindo frente do Marco Zero): 20% das janelas de cada prédio acesas!
            bool isRioBrancoBuilding =
                (!string.IsNullOrEmpty(meta.streetName) && meta.streetName.IndexOf("Rio Branco", System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                (!string.IsNullOrEmpty(meta.buildingName) && meta.buildingName.IndexOf("Rio Branco", System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                (b.ux >= -290f && b.ux <= -22f && b.uz >= 10f && b.uz <= 95f);

            bool isIslandSparse20Building = !isRioBrancoBuilding;
            string litPrefix = isRioBrancoBuilding ? "RB_" : "IL20_";

            // Obter ou criar Material da Fachada com a cor real do edifício (grid 5x5 -> scale 0.2 mantém tamanho real de cada janela!)
            string colorKey = $"{litPrefix}{Mathf.RoundToInt(meta.facadeColor.r * 255)}_{Mathf.RoundToInt(meta.facadeColor.g * 255)}_{Mathf.RoundToInt(meta.facadeColor.b * 255)}";
            if (!facadeMatCache.TryGetValue(colorKey, out Material bMat))
            {
                bMat = CreateSavedMaterial($"Mat_Fachada_{colorKey}", stdShader, meta.facadeColor, facadeTex, 0.22f);
                bMat.mainTextureScale = new Vector2(0.2f, 0.2f);
                Texture2D chosenMask = isRioBrancoBuilding ? rioBrancoEmissionMask : (isIslandSparse20Building ? island20pctEmissionMask : null);
                if (chosenMask != null)
                {
                    bMat.SetTexture("_EmissionMap", chosenMask);
                    bMat.SetColor("_EmissionColor", Color.black);
                    bMat.DisableKeyword("_EMISSION");
                    rioBrancoLitMaterials.Add(bMat);
                }
                facadeMatCache[colorKey] = bMat;
            }

            Mesh bMesh = BuildExtrudedBuildingMesh(localPoly, b.height_main_m, $"Mesh_Bldg_{b.index}_{b.osm_id}");
            if (bMesh != null)
            {
                var mf = bObj.AddComponent<MeshFilter>();
                mf.sharedMesh = bMesh;
                var mr = bObj.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new Material[] { bMat, matRoof };
                var mc = bObj.AddComponent<MeshCollider>();
                mc.sharedMesh = bMesh;
                builtBuildings++;
            }

            // Construir Sub-Volumes LiDAR 3D (Cúpulas gêmeas da Caixa Cultural e Associação Comercial, Torres e Coroamentos)
            if (b.sub_volumes != null && b.sub_volumes.Count > 0)
            {
                int svIdx = 0;
                foreach (var sv in b.sub_volumes)
                {
                    if (sv.poly_flat_xz == null || sv.poly_flat_xz.Length < 6) continue;
                    // Ignorar artefatos estreitos ou o torreão traseiro da ACP para manter as 2 cúpulas frontais idênticas ao Street View
                    if (sv.area_m2 < 4.5f) continue;
                    if (b.has_domes && sv.area_m2 >= 18f && sv.area_m2 < 26f) continue;

                    svIdx++;
                    int svPts = sv.poly_flat_xz.Length / 2;
                    Vector2[] svLocal = new Vector2[svPts];
                    for (int i = 0; i < svPts; i++)
                    {
                        svLocal[i] = new Vector2(sv.poly_flat_xz[i * 2] - b.ux, sv.poly_flat_xz[i * 2 + 1] - b.uz);
                    }

                    bool isDomeVol = b.has_domes && sv.area_m2 < 18f;
                    string svName = isDomeVol
                        ? $"Cupula_Torre_LiDAR_{svIdx}_{sv.height_m:F1}m"
                        : $"Volume_Superior_LiDAR_{svIdx}_{sv.height_m:F1}m";

                    GameObject svObj = new GameObject(svName);
                    svObj.transform.SetParent(bObj.transform, false);
                    svObj.transform.localPosition = Vector3.zero;

                    // No LiDAR 3D, sv.height_m (ex: 24.44m na Caixa Cultural, 25.66m na ACP) é o TOPO da cúpula metálica.
                    // Portanto, o tambor de alvenaria sobe até (height_main_m + 2.1m) e a cúpula esférica coroa até sv.height_m!
                    float drumHeight = isDomeVol ? (b.height_main_m + 2.1f) : sv.height_m;
                    Mesh svMesh = BuildExtrudedBuildingMesh(svLocal, drumHeight, $"Mesh_SubVol_{sv.objectid}");
                    if (svMesh != null)
                    {
                        var svMf = svObj.AddComponent<MeshFilter>();
                        svMf.sharedMesh = svMesh;
                        var svMr = svObj.AddComponent<MeshRenderer>();
                        svMr.sharedMaterials = new Material[] { bMat, isDomeVol ? matDomeCopper : matRoof };
                    }

                    // Se for cúpula (Caixa Cultural, Associação Comercial, Torre Malakoff), adicionar domo hemisférico + pináculo no topo do tambor!
                    if (isDomeVol)
                    {
                        float radius = Mathf.Clamp(Mathf.Sqrt(sv.area_m2 / Mathf.PI) * 1.12f, 2.0f, 2.7f);
                        float domeCenterY = drumHeight + radius * 0.15f;
                        GameObject domeSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        domeSphere.name = "Domo_Metalico_Cupula";
                        domeSphere.transform.SetParent(svObj.transform, false);
                        domeSphere.transform.localPosition = new Vector3(sv.cx - b.ux, domeCenterY, sv.cz - b.uz);
                        domeSphere.transform.localScale = new Vector3(radius * 2.05f, radius * 2.25f, radius * 2.05f);
                        UnityEngine.Object.DestroyImmediate(domeSphere.GetComponent<Collider>());
                        domeSphere.GetComponent<Renderer>().sharedMaterial = matDomeCopper;

                        GameObject spire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        spire.name = "Pinaculo_Cupula";
                        spire.transform.SetParent(svObj.transform, false);
                        spire.transform.localPosition = new Vector3(sv.cx - b.ux, domeCenterY + radius * 1.25f, sv.cz - b.uz);
                        spire.transform.localScale = new Vector3(0.14f, 1.35f, 0.14f);
                        UnityEngine.Object.DestroyImmediate(spire.GetComponent<Collider>());
                        spire.GetComponent<Renderer>().sharedMaterial = matDomeCopper;
                    }
                }
            }
        }

        // =========================================================================
        // CAMADA 00: PLAYER PEDESTRE 1:1 (1.70m) & VEÍCULO URBANO (TECLA V)
        // =========================================================================
        GameObject playerObj = new GameObject("00_Player_Explorador_Recife_1to1_Pedestre_E_Veiculo");
        // Posicionado no ângulo EXATO da foto do Google Street View na Praça Rio Branco (olhando para ACP, Av. Rio Branco, Caixa Cultural e Rua do Bom Jesus!)
        playerObj.transform.position = new Vector3(16.0f, 0.20f, -6.0f);
        playerObj.transform.rotation = Quaternion.Euler(0f, -32.0f, 0f);

        var cc = playerObj.AddComponent<CharacterController>();
        cc.height = 1.80f;
        cc.center = new Vector3(0f, 0.90f, 0f);
        cc.radius = 0.38f;

        GameObject camObj = new GameObject("Main Camera");
        camObj.tag = "MainCamera";
        camObj.transform.SetParent(playerObj.transform, false);
        camObj.transform.localPosition = new Vector3(0f, 1.70f, 0f);
        camObj.transform.localRotation = Quaternion.identity;

        var cam = camObj.AddComponent<Camera>();
        cam.nearClipPlane = 0.15f;
        cam.farClipPlane = 2500f;
        cam.fieldOfView = 68f;
        camObj.AddComponent<AudioListener>();

        var ctrl = playerObj.AddComponent<RecifeVRPlayerController>();
        ctrl.humanEyeHeight = 1.70f;
        ctrl.capybaraStandingHeight = 0.82f;
        ctrl.capybaraEyeHeight = 0.72f;
        ctrl.cameraTransform = camObj.transform;

        // Configurar a Skin Jogável da Capivara em Pé (0.82m, metade de um humano!) + AnimatorController (Idle, Walk, Run, Jump)
        SetupPlayableCapybaraSkin(playerObj, ctrl, stdShader);

        // Adicionar Sistemas de Realismo, Pistolinha da Capivara, Modos de Cinema, Filtro Visual, Importador 3D e Transição GTA V
        camObj.AddComponent<RecifeCinematicFilter>();
        playerObj.AddComponent<RecifeCapybaraPistol>();
        playerObj.AddComponent<RecifeCinematicModes>();
        playerObj.AddComponent<RecifeRuntimeObjImporter>();
        playerObj.AddComponent<RecifeCreativeEditor>();
        playerObj.AddComponent<RecifeGTACameraTransition>();

        // Camada 08: Sistema de Física e Lógica de Água do Rio Capibaribe + Frota de Barquinhos Básicos!
        GameObject waterSysObj = new GameObject("08_Sistema_Agua_E_Barquinhos_Capibaribe");
        waterSysObj.transform.SetParent(cityRoot.transform, false);
        waterSysObj.AddComponent<RecifeWaterSystem>();

        // Gerenciador de Trânsito Urbano Autônomo 100% INDEPENDENTE do personagem protagonista
        GameObject trafficManager = new GameObject("05_Sistema_Trafego_Urbano_Recife");
        trafficManager.transform.SetParent(cityRoot.transform, false);
        trafficManager.AddComponent<RecifeTrafficSystem>();
        trafficManager.AddComponent<RecifeCttuLiveCameras>();

        // Camada 06: Dados Abertos Oficiais da Prefeitura do Recife (Postes, Semáforos, Paraciclos, Bike PE e Árvores)
        // + Controlador Noturno 100% Independente do Protagonista
        GameObject nightRoot = new GameObject("06_Iluminacao_Publica_E_Dados_Abertos_PCR");
        nightRoot.transform.SetParent(cityRoot.transform, false);
        var nightCtrl = nightRoot.AddComponent<RecifeNightLightingController>();
        nightCtrl.rioBrancoLitMaterials = rioBrancoLitMaterials;
        BuildOpenDataUrbanLayer(nightRoot.transform, stdShader, nightCtrl, matTreeTrunk, matTreeCrown);

        // Camada 07: Vida Urbana 100% Autônoma (Pedestres, Ciclistas e Patinetes Elétricos independentes do jogador!)
        GameObject lifeManager = new GameObject("07_Sistema_Vida_Urbana_Recife");
        lifeManager.transform.SetParent(cityRoot.transform, false);
        lifeManager.AddComponent<RecifeCityLifeSystem>();

        // Posicionar também a câmera da Scene View do Editor olhando para o Marco Zero
        if (SceneView.lastActiveSceneView != null)
        {
            SceneView.lastActiveSceneView.LookAt(new Vector3(-15f, 12f, 45f), Quaternion.Euler(18f, -30f, 0f), 95f);
        }

        // Ativa a iluminação noturna (17:45) ANTES de salvar os materiais e a cena para já abrir aceso no Editor e no Play!
        nightCtrl.ApplyLightingForCurrentTime(true);

        AssetDatabase.SaveAssets();
        EditorSceneManager.SaveScene(scene, SCENE_PATH);
        Debug.Log($"[RecifeVR] Cidade 3D 1:1 construída com sucesso! {builtBuildings} edifícios individuais com banco de dados e {builtStreets} logradouros salvos em {SCENE_PATH}.");

        // Renderizar imagens de verificação diretamente da câmera do Unity 6!
        RenderVerificationViews(cam);
    }

    private static void SetupLightingAndSky()
    {
        GameObject sunObj = new GameObject("Sol_Tropical_Recife_Dinamico");
        var light = sunObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = new Color(1.0f, 0.97f, 0.90f);
        light.intensity = 1.35f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 0.72f;

        var sunCtrl = sunObj.AddComponent<RecifeSunSkyController>();
        sunCtrl.directionalSunLight = light;
        // Iniciar às 17:45 (5 min após o acendimento automático às 17:40) para que todos os postes e janelas já iniciem acesos!
        sunCtrl.SetTimeOfDay(17.75f);
    }

    private static void CreateMarcoZeroTrees(Transform parent, Material trunkMat, Material crownMat)
    {
        GameObject root = new GameObject("Vegetacao_Historica_Praca_Rio_Branco_Palmeiras_E_Ficus");
        root.transform.SetParent(parent, false);

        // Árvore frondosa na esquina da Associação Comercial com o Boulevard da Av. Rio Branco (visível na foto do Street View!)
        GameObject ficus = new GameObject("Arvore_Esquina_Av_Rio_Branco");
        ficus.transform.SetParent(root.transform, false);
        ficus.transform.position = new Vector3(-32.5f, 0.08f, 36.5f);

        GameObject fTrunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        fTrunk.transform.SetParent(ficus.transform, false);
        fTrunk.transform.localPosition = new Vector3(0f, 2.8f, 0f);
        fTrunk.transform.localScale = new Vector3(0.55f, 2.8f, 0.55f);
        UnityEngine.Object.DestroyImmediate(fTrunk.GetComponent<Collider>());
        fTrunk.GetComponent<Renderer>().sharedMaterial = trunkMat;

        GameObject fCrown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        fCrown.transform.SetParent(ficus.transform, false);
        fCrown.transform.localPosition = new Vector3(0f, 6.8f, 0f);
        fCrown.transform.localScale = new Vector3(7.5f, 5.2f, 7.5f);
        UnityEngine.Object.DestroyImmediate(fCrown.GetComponent<Collider>());
        fCrown.GetComponent<Renderer>().sharedMaterial = crownMat;

        // Fileira de Palmeiras Imperiais à direita da Praça do Marco Zero (em frente aos Sobrados do Bom Jesus e Centro de Artesanato)
        Vector3[] palmPositions = new Vector3[]
        {
            new Vector3(10.5f, 0.08f, 48.0f),
            new Vector3(14.5f, 0.08f, 58.0f),
            new Vector3(18.5f, 0.08f, 68.0f),
            new Vector3(22.0f, 0.08f, 44.0f),
            new Vector3(26.5f, 0.08f, 54.0f),
        };

        for (int i = 0; i < palmPositions.Length; i++)
        {
            GameObject palm = new GameObject($"Palmeira_Imperial_{i + 1}");
            palm.transform.SetParent(root.transform, false);
            palm.transform.position = palmPositions[i];

            float h = 11.5f + (i % 2) * 1.5f;
            GameObject pTrunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pTrunk.transform.SetParent(palm.transform, false);
            pTrunk.transform.localPosition = new Vector3(0f, h * 0.5f, 0f);
            pTrunk.transform.localScale = new Vector3(0.38f, h * 0.5f, 0.38f);
            UnityEngine.Object.DestroyImmediate(pTrunk.GetComponent<Collider>());
            pTrunk.GetComponent<Renderer>().sharedMaterial = trunkMat;

            GameObject pCrown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            pCrown.transform.SetParent(palm.transform, false);
            pCrown.transform.localPosition = new Vector3(0f, h, 0f);
            pCrown.transform.localScale = new Vector3(4.2f, 2.2f, 4.2f);
            UnityEngine.Object.DestroyImmediate(pCrown.GetComponent<Collider>());
            pCrown.GetComponent<Renderer>().sharedMaterial = crownMat;
        }
    }

    private static void CreateBaraoMonument(Transform parent, Vector3 pos, Material stoneMat, Material bronzeMat)
    {
        GameObject root = new GameObject("Monumento_Busto_Barao_Do_Rio_Branco");
        root.transform.SetParent(parent, false);
        root.transform.position = pos;

        GameObject ped = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ped.name = "Pedestal_Granito";
        ped.transform.SetParent(root.transform, false);
        ped.transform.localPosition = new Vector3(0f, 1.6f, 0f);
        ped.transform.localScale = new Vector3(1.8f, 3.2f, 1.8f);
        ped.GetComponent<Renderer>().sharedMaterial = stoneMat;

        GameObject bust = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        bust.name = "Estatua_Bronze_Barao";
        bust.transform.SetParent(root.transform, false);
        bust.transform.localPosition = new Vector3(0f, 3.85f, 0f);
        bust.transform.localScale = new Vector3(0.85f, 0.95f, 0.85f);
        bust.GetComponent<Renderer>().sharedMaterial = bronzeMat;
    }

    private static void CreateBrennandReefAndTower(Transform parent, Material stoneMat, Material bronzeMat)
    {
        GameObject root = new GameObject("Parque_Das_Esculturas_Francisco_Brennand_Arrecifes");
        root.transform.SetParent(parent, false);

        GameObject reef = GameObject.CreatePrimitive(PrimitiveType.Cube);
        reef.name = "Molhe_De_Pedra_Arrecifes_Porto";
        reef.transform.SetParent(root.transform, false);
        reef.transform.position = new Vector3(215f, 0.4f, -180f);
        reef.transform.localScale = new Vector3(18f, 2.2f, 520f);
        reef.GetComponent<Renderer>().sharedMaterial = stoneMat;

        GameObject tower = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        tower.name = "Coluna_De_Cristal_Brennand_32m";
        tower.transform.SetParent(root.transform, false);
        tower.transform.position = new Vector3(217f, 16.0f, -91f);
        tower.transform.localScale = new Vector3(3.2f, 16.0f, 3.2f);
        tower.GetComponent<Renderer>().sharedMaterial = bronzeMat;
    }

    /// <summary>
    /// Constrói um Mesh 3D sólido extrudado em escala 1:1 (Submesh 0 = Paredes com UV em metros para janelas/cornijas; Submesh 1 = Telhado + Parapeito).
    /// </summary>
    private static Mesh BuildExtrudedBuildingMesh(Vector2[] poly, float height, string meshName)
    {
        if (poly == null || poly.Length < 3) return null;

        // Garantir orientação anti-horária (CCW) no plano XZ para triangulação e normais externas corretas
        float signedArea = 0f;
        for (int i = 0; i < poly.Length; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % poly.Length];
            signedArea += (a.x * b.y - b.x * a.y);
        }

        Vector2[] pts = new Vector2[poly.Length];
        if (signedArea < 0f)
        {
            for (int i = 0; i < poly.Length; i++) pts[i] = poly[poly.Length - 1 - i];
        }
        else
        {
            Array.Copy(poly, pts, poly.Length);
        }

        List<Vector3> verts = new List<Vector3>();
        List<Vector3> norms = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> wallTris = new List<int>();
        List<int> roofTris = new List<int>();

        // 1. Paredes laterais com coordenadas UV baseadas em metros reais (1 repetição horizontal a cada 3.2m = 1 janela; 1 repetição vertical a cada 3.6m = 1 andar!)
        float distAccum = 0f;
        float vTiles = Mathf.Max(1f, Mathf.Round(height / 3.6f));

        for (int i = 0; i < pts.Length; i++)
        {
            Vector2 p0 = pts[i];
            Vector2 p1 = pts[(i + 1) % pts.Length];
            float segLen = Vector2.Distance(p0, p1);
            if (segLen < 0.05f) continue;

            Vector2 dir = (p1 - p0) / segLen;
            // Como pts é CCW em XZ, a normal externa no sistema Left-Handed (X=Right, Y=Up, Z=Forward) é (dir.y, 0, -dir.x)
            Vector3 normal = new Vector3(dir.y, 0f, -dir.x).normalized;

            float u0 = distAccum / 3.2f;
            float u1 = (distAccum + segLen) / 3.2f;
            distAccum += segLen;

            int baseIdx = verts.Count;
            verts.Add(new Vector3(p0.x, 0f, p0.y));
            verts.Add(new Vector3(p1.x, 0f, p1.y));
            verts.Add(new Vector3(p1.x, height, p1.y));
            verts.Add(new Vector3(p0.x, height, p0.y));

            norms.Add(normal);
            norms.Add(normal);
            norms.Add(normal);
            norms.Add(normal);

            uvs.Add(new Vector2(u0, 0f));
            uvs.Add(new Vector2(u1, 0f));
            uvs.Add(new Vector2(u1, vTiles));
            uvs.Add(new Vector2(u0, vTiles));

            // Winding horário olhando de fora para dentro (Unity Left-Handed)
            wallTris.Add(baseIdx + 0);
            wallTris.Add(baseIdx + 3);
            wallTris.Add(baseIdx + 2);

            wallTris.Add(baseIdx + 0);
            wallTris.Add(baseIdx + 2);
            wallTris.Add(baseIdx + 1);
        }

        // 2. Telhado superior triangulado por Ear-Clipping
        int roofBase = verts.Count;
        for (int i = 0; i < pts.Length; i++)
        {
            verts.Add(new Vector3(pts[i].x, height, pts[i].y));
            norms.Add(Vector3.up);
            uvs.Add(pts[i] * 0.1f);
        }

        List<int> earIndices = TriangulatePolygonCCW(pts);
        for (int i = 0; i < earIndices.Count; i += 3)
        {
            // Em XZ Left-Handed com Y para cima, triângulo CCW visto de cima tem ordem invertida para normal +Y
            roofTris.Add(roofBase + earIndices[i]);
            roofTris.Add(roofBase + earIndices[i + 2]);
            roofTris.Add(roofBase + earIndices[i + 1]);
        }

        Mesh mesh = new Mesh();
        mesh.name = meshName;
        if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(wallTris, 0);
        mesh.SetTriangles(roofTris, 1);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static List<int> TriangulatePolygonCCW(Vector2[] pts)
    {
        List<int> result = new List<int>();
        int n = pts.Length;
        if (n < 3) return result;

        List<int> V = new List<int>(n);
        for (int i = 0; i < n; i++) V.Add(i);

        int count = 2 * n;
        for (int v = n - 1; V.Count > 2;)
        {
            if ((count--) <= 0) break;

            int u = v;
            if (u >= V.Count) u = 0;
            v = u + 1;
            if (v >= V.Count) v = 0;
            int w = v + 1;
            if (w >= V.Count) w = 0;

            if (SnipEar(pts, u, v, w, V))
            {
                result.Add(V[u]);
                result.Add(V[v]);
                result.Add(V[w]);
                V.RemoveAt(v);
                count = 2 * V.Count;
            }
        }
        return result;
    }

    private static bool SnipEar(Vector2[] pts, int u, int v, int w, List<int> V)
    {
        Vector2 A = pts[V[u]];
        Vector2 B = pts[V[v]];
        Vector2 C = pts[V[w]];

        if (Mathf.Epsilon > (((B.x - A.x) * (C.y - A.y)) - ((B.y - A.y) * (C.x - A.x))))
            return false;

        for (int p = 0; p < V.Count; p++)
        {
            if ((p == u) || (p == v) || (p == w)) continue;
            Vector2 P = pts[V[p]];
            if (PointInTriangle(A, B, C, P)) return false;
        }
        return true;
    }

    private static bool PointInTriangle(Vector2 A, Vector2 B, Vector2 C, Vector2 P)
    {
        float ax = C.x - B.x, ay = C.y - B.y;
        float bx = A.x - C.x, by = A.y - C.y;
        float cx = B.x - A.x, cy = B.y - A.y;
        float apx = P.x - A.x, apy = P.y - A.y;
        float bpx = P.x - B.x, bpy = P.y - B.y;
        float cpx = P.x - C.x, cpy = P.y - C.y;

        float aCrossBP = ax * bpy - ay * bpx;
        float cCrossAP = cx * apy - cy * apx;
        float bCrossCP = bx * cpy - by * cpx;

        return (aCrossBP >= 0f) && (bCrossCP >= 0f) && (cCrossAP >= 0f);
    }

    private static Mesh BuildStreetRibbonMesh(StreetData st, float yOffset, bool worldPlanarUV = false)
    {
        List<Vector3> verts = new List<Vector3>();
        List<Vector3> norms = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> tris = new List<int>();

        float halfW = Mathf.Max(2.5f, st.width_m * 0.5f);

        foreach (var seg in st.segments)
        {
            if (seg.pts_flat_xz == null || seg.pts_flat_xz.Length < 4) continue;
            int n = seg.pts_flat_xz.Length / 2;
            float dist = 0f;

            for (int i = 0; i < n - 1; i++)
            {
                Vector2 p0 = new Vector2(seg.pts_flat_xz[i * 2], seg.pts_flat_xz[i * 2 + 1]);
                Vector2 p1 = new Vector2(seg.pts_flat_xz[(i + 1) * 2], seg.pts_flat_xz[(i + 1) * 2 + 1]);
                float len = Vector2.Distance(p0, p1);
                if (len < 0.1f) continue;

                Vector2 dir = (p1 - p0) / len;
                Vector2 perp = new Vector2(-dir.y, dir.x) * halfW;

                int bIdx = verts.Count;
                Vector3 vA = new Vector3(p0.x - perp.x, yOffset, p0.y - perp.y);
                Vector3 vB = new Vector3(p0.x + perp.x, yOffset, p0.y + perp.y);
                Vector3 vC = new Vector3(p1.x + perp.x, yOffset, p1.y + perp.y);
                Vector3 vD = new Vector3(p1.x - perp.x, yOffset, p1.y - perp.y);
                verts.Add(vA); verts.Add(vB); verts.Add(vC); verts.Add(vD);

                for (int k = 0; k < 4; k++) norms.Add(Vector3.up);

                if (worldPlanarUV)
                {
                    // Projeção planar mundial contínua (1 tile = 2.6m x 2.6m): todos os tijolos seguem um sentido infinito ordenado!
                    const float tileScale = 0.38f;
                    uvs.Add(new Vector2(vA.x * tileScale, vA.z * tileScale));
                    uvs.Add(new Vector2(vB.x * tileScale, vB.z * tileScale));
                    uvs.Add(new Vector2(vC.x * tileScale, vC.z * tileScale));
                    uvs.Add(new Vector2(vD.x * tileScale, vD.z * tileScale));
                }
                else
                {
                    float v0 = dist * 0.15f;
                    float v1 = (dist + len) * 0.15f;
                    uvs.Add(new Vector2(0f, v0));
                    uvs.Add(new Vector2(1f, v0));
                    uvs.Add(new Vector2(1f, v1));
                    uvs.Add(new Vector2(0f, v1));
                }
                dist += len;

                // Winding horário (CW) visto de cima -> normal apontando para +Y (Unity Left-Handed)
                tris.Add(bIdx + 0);
                tris.Add(bIdx + 1);
                tris.Add(bIdx + 2);

                tris.Add(bIdx + 0);
                tris.Add(bIdx + 2);
                tris.Add(bIdx + 3);
            }
        }

        if (verts.Count == 0) return null;
        Mesh m = new Mesh();
        m.name = $"Mesh_Street_{SanitizeName(st.name)}";
        if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
        m.SetVertices(verts);
        m.SetNormals(norms);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        return m;
    }

    private static Texture2D CreateArchitecturalFacadeTexture()
    {
        string path = $"{GEN_DIR}/Tex_Fachada_Arquitetonica.png";
        int W = 512, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);

        for (int py = 0; py < H; py++)
        {
            int y = ((py * 5) % H) * 256 / H;
            for (int px = 0; px < W; px++)
            {
                int x = ((px * 5) % W) * 256 / W;

                // Base reboco liso claro (multiplicado pela cor real do edifício no Material)
                Color c = new Color(0.96f, 0.95f, 0.93f, 1f);

                // Cornija horizontal entre pavimentos (topo e base do tile)
                if (y >= 242 || y < 10)
                {
                    c = new Color(1.0f, 1.0f, 1.0f, 1f);
                }
                else if (y >= 238 || (y >= 10 && y < 14))
                {
                    c = new Color(0.78f, 0.76f, 0.73f, 1f);
                }

                // Pilastra vertical sutil nas bordas
                if (x < 10 || x >= 246)
                {
                    c *= 0.94f;
                }

                // Janela Clássica / Eclética com Moldura Branca e Venezianas Escuras no centro do tile
                bool inFrameX = (x >= 54 && x <= 202);
                bool inFrameY = (y >= 36 && y <= 212);
                bool inGlassX = (x >= 68 && x <= 188);
                bool inGlassY = (y >= 50 && y <= 198);

                // Topo em arco suave da janela
                float archDx = (x - 128f) / 60f;
                float archDy = (y - 175f) / 28f;
                bool inArchGlass = (y > 175) ? (archDx * archDx + archDy * archDy <= 1.0f && inGlassX) : inGlassY;
                bool inArchFrame = (y > 175) ? (archDx * archDx + archDy * archDy <= 1.35f && inFrameX) : inFrameY;

                if (inFrameX && inArchFrame)
                {
                    if (inGlassX && inArchGlass)
                    {
                        // Vidro escuro reflexivo + esquadrias brancas cruzadas
                        bool mullion = (Mathf.Abs(x - 128) <= 4) || (Mathf.Abs(y - 125) <= 4) || (Mathf.Abs(y - 172) <= 3);
                        c = mullion ? new Color(0.95f, 0.95f, 0.93f, 1f) : new Color(0.20f, 0.25f, 0.32f, 1f);
                    }
                    else
                    {
                        // Moldura arquitetônica branca ao redor da janela
                        c = new Color(0.99f, 0.98f, 0.96f, 1f);
                    }
                }

                tex.SetPixel(px, py, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }


    private static Texture2D CreateCobblestoneTexture()
    {
        string path = $"{GEN_DIR}/Tex_Paralelepipedo_Recife.png";
        int W = 128, H = 128;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        for (int y = 0; y < H; y++)
        {
            int row = y / 16;
            int xShift = (row % 2) * 16;
            for (int x = 0; x < W; x++)
            {
                int gx = (x + xShift) % 32;
                int gy = y % 16;
                bool joint = (gx < 2 || gy < 2);
                float v = joint ? 0.55f : (0.82f + 0.08f * Mathf.Sin((x + y) * 0.25f));
                tex.SetPixel(x, y, new Color(v, v * 0.98f, v * 0.95f, 1f));
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }


    private static Texture2D CreateRosaDosVentosTexture()
    {
        string path = $"{GEN_DIR}/Tex_Rosa_Dos_Ventos_Cicero_Dias.png";
        int W = 512, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        Vector2 center = new Vector2(W * 0.5f, H * 0.5f);

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                Vector2 d = new Vector2(x, y) - center;
                float r = d.magnitude / (W * 0.48f);
                float ang = Mathf.Atan2(d.y, d.x);

                Color c = new Color(0.76f, 0.70f, 0.58f, 1f);
                if (r <= 1.0f)
                {
                    float star8 = Mathf.Abs(Mathf.Cos(ang * 4f));
                    if (r > 0.92f) c = new Color(0.22f, 0.46f, 0.58f, 1f);
                    else if (r < 0.14f) c = new Color(0.88f, 0.68f, 0.24f, 1f);
                    else if (r < 0.28f + star8 * 0.58f)
                    {
                        int sector = Mathf.FloorToInt(((ang + Mathf.PI) / (2f * Mathf.PI)) * 16f);
                        c = (sector % 2 == 0)
                            ? new Color(0.82f, 0.42f, 0.26f, 1f)
                            : new Color(0.24f, 0.56f, 0.68f, 1f);
                    }
                    else
                    {
                        c = new Color(0.86f, 0.80f, 0.66f, 1f);
                    }
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }


    private static Material CreateSavedMaterial(string name, Shader shader, Color color, Texture2D mainTex, float smoothness)
    {
        string path = $"{GEN_DIR}/{name}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        if (mainTex != null) mat.mainTexture = mainTex;
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material CreateSavedMaterial(string name, Shader shader, Color color, Texture2D mainTex, float smoothness, float metallic)
    {
        string path = $"{GEN_DIR}/{name}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        if (mainTex != null) mat.mainTexture = mainTex;
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static string SanitizeName(string s)
    {
        if (string.IsNullOrEmpty(s)) return "SemNome";
        foreach (char c in Path.GetInvalidFileNameChars())
            s = s.Replace(c, '_');
        return s.Replace(' ', '_').Replace('/', '_');
    }

    /// <summary>
    /// Reconstrói em escala 1:1 fiel o Edifício Sede do Porto Digital (Antigo BANDEPE - Cais do Apolo, 222),
    /// projetado por Acácio Gil Borsoi (1966-1969), com suas 4 fachadas reais:
    /// - Norte (183 Cais do Apolo): Cortina de vidro verde-azulado, 2 faixas verticais verde-acinzentadas, núcleo branco central, rampa azul e marquise térrea.
    /// - Oeste (222 Cais do Apolo) e Leste (Rua Álvares Cabral): Empenas monumentais de concreto aparente em placas, rasgo vertical central com 5 brises verticais 3D, letreiro "PortoDigital" no topo e marquise em balanço.
    /// - Sul: Cortina de vidro com 17 aletas verticais 3D de brise-soleil em concreto aparente.
    /// - Topo: Coroamento / ático recuado em concreto aparente brutalista com grelhas e antenas.
    /// </summary>
    private static void BuildPortoDigitalBandepeBuilding(GameObject bObj, Shader stdShader, List<Material> nightLitMaterials)
    {
        // Centro e orientação exata do prisma retangular puro da torre (23.6m x 19.3m), sem extrudar a rampa/marquise térrea até o topo!
        bObj.transform.position = new Vector3(-305.16f, 0f, 2.93f);
        bObj.transform.rotation = Quaternion.Euler(0f, -9.51f, 0f);

        // BoxCollider na raiz para colisão e inspeção via clique (RecifeBuildingMetadata)
        var rootCol = bObj.AddComponent<BoxCollider>();
        rootCol.center = new Vector3(0f, 30.25f, 0f);
        rootCol.size = new Vector3(23.6f, 60.5f, 19.3f);

        // Materiais dedicados do Edifício BANDEPE / Porto Digital
        Texture2D glassTex = CreateBandepeCurtainGlassTexture();
        Texture2D glassEmissionMask = CreateBandepeCurtainGlassEmissionMask();
        Texture2D coreTex = CreateBandepeCenterCoreTexture();
        Texture2D concreteTex = CreateBandepeConcreteSlabTexture();
        Texture2D logoTex = CreatePortoDigitalLogoTexture();

        Material matGlass = CreateSavedMaterial("Mat_Bandepe_Vidro_Verde_Borsoi", stdShader, Color.white, glassTex, 0.72f);
        if (matGlass != null && glassEmissionMask != null && matGlass.HasProperty("_EmissionMap"))
        {
            matGlass.SetTexture("_EmissionMap", glassEmissionMask);
            matGlass.SetColor("_EmissionColor", Color.black);
            matGlass.DisableKeyword("_EMISSION");
            EditorUtility.SetDirty(matGlass);
            if (nightLitMaterials != null && !nightLitMaterials.Contains(matGlass))
                nightLitMaterials.Add(matGlass);
        }
        Material matCoreWhite = CreateSavedMaterial("Mat_Bandepe_Nucleo_Branco", stdShader, Color.white, coreTex, 0.25f);
        Material matGreenBand = CreateSavedMaterial("Mat_Bandepe_Faixa_Verde_Borsoi", stdShader, new Color(0.30f, 0.41f, 0.35f), null, 0.22f);
        Material matConcrete = CreateSavedMaterial("Mat_Bandepe_Concreto_Aparente", stdShader, Color.white, concreteTex, 0.16f);
        Material matCrownConcrete = CreateSavedMaterial("Mat_Bandepe_Atico_Concreto", stdShader, new Color(0.71f, 0.68f, 0.63f), concreteTex, 0.12f);
        Material matBrise = CreateSavedMaterial("Mat_Bandepe_Brise_Vertical", stdShader, new Color(0.80f, 0.78f, 0.73f), null, 0.18f);
        Material matWhiteFrame = CreateSavedMaterial("Mat_Bandepe_Moldura_Branca", stdShader, new Color(0.92f, 0.91f, 0.88f), null, 0.25f);
        Material matDarkLobby = CreateSavedMaterial("Mat_Bandepe_Pilotis_Vidro_Escuro", stdShader, new Color(0.14f, 0.18f, 0.20f), null, 0.65f);
        Material matBlueRamp = CreateSavedMaterial("Mat_Bandepe_Azul_PortoDigital", stdShader, new Color(0.13f, 0.34f, 0.66f), null, 0.30f);
        Material matLogo = CreateSavedMaterial("Mat_Bandepe_Logo_PortoDigital", stdShader, Color.white, logoTex, 0.25f);

        // 1. EMBASAMENTO / PILOTIS (y = 0m a 5.0m)
        AddPartCube(bObj.transform, "Pilotis_Nucleo_Térreo_Envidracado", new Vector3(0f, 2.5f, 0f), new Vector3(21.4f, 5.0f, 17.2f), matDarkLobby);
        AddPartCube(bObj.transform, "Friso_Azul_Mezanino", new Vector3(0f, 4.85f, 0f), new Vector3(23.7f, 0.55f, 19.4f), matBlueRamp);

        // Pilares estruturais de concreto aparente no pilotis
        float[] px = { -11.2f, -5.6f, 0f, 5.6f, 11.2f };
        foreach (float x in px)
        {
            AddPartCube(bObj.transform, "Pilar_Pilotis_Norte", new Vector3(x, 2.5f, 9.2f), new Vector3(0.65f, 5.0f, 0.75f), matConcrete);
            AddPartCube(bObj.transform, "Pilar_Pilotis_Sul", new Vector3(x, 2.5f, -9.2f), new Vector3(0.65f, 5.0f, 0.75f), matConcrete);
        }

        // Marquise Norte e Rampa Azul de Acessibilidade (Voltada para 183 Cais do Apolo / Av. Rio Branco - Foto 1)
        AddPartCube(bObj.transform, "Marquise_Entrada_Norte", new Vector3(-1.2f, 4.45f, 13.0f), new Vector3(7.4f, 0.55f, 6.8f), matConcrete);
        AddPartCube(bObj.transform, "Pilar_Marquise_Norte_Esq", new Vector3(-4.4f, 2.2f, 15.8f), new Vector3(0.45f, 4.4f, 0.45f), matConcrete);
        AddPartCube(bObj.transform, "Pilar_Marquise_Norte_Dir", new Vector3(2.0f, 2.2f, 15.8f), new Vector3(0.45f, 4.4f, 0.45f), matConcrete);
        AddPartCube(bObj.transform, "Rampa_Acessibilidade_Azul_Norte", new Vector3(-2.5f, 0.65f, 14.2f), new Vector3(14.5f, 1.1f, 1.2f), matBlueRamp);
        AddPartCube(bObj.transform, "Mureta_Patio_Norte", new Vector3(0f, 0.45f, 17.5f), new Vector3(21.0f, 0.7f, 0.4f), matWhiteFrame);

        // Marquise Oeste em Balanço (Voltada para 222 Cais do Apolo - Fotos 2 e 3) + Escadaria + Escultura da Praça + Árvore
        AddPartCube(bObj.transform, "Marquise_Balanco_Oeste_CaisDoApolo", new Vector3(-13.6f, 4.65f, 0f), new Vector3(3.8f, 0.75f, 7.6f), matConcrete);
        AddPartCube(bObj.transform, "Escadaria_Acesso_Oeste", new Vector3(-12.9f, 0.55f, 0f), new Vector3(2.4f, 1.1f, 5.6f), matConcrete);
        AddPartCube(bObj.transform, "Mureta_Praca_Oeste_Branca", new Vector3(-18.2f, 0.95f, -3.5f), new Vector3(4.6f, 1.5f, 5.8f), matWhiteFrame);
        AddPartCube(bObj.transform, "Faixa_Azul_Praca_Oeste", new Vector3(-18.25f, 0.35f, -3.5f), new Vector3(4.7f, 0.6f, 5.9f), matBlueRamp);
        AddPartCube(bObj.transform, "Escultura_Pedra_Base", new Vector3(-19.2f, 1.95f, -4.2f), new Vector3(1.1f, 0.7f, 1.1f), matConcrete);
        AddPartCube(bObj.transform, "Escultura_Pedra_Torso", new Vector3(-19.2f, 2.75f, -4.2f), new Vector3(0.85f, 1.05f, 0.80f), matCrownConcrete);
        AddPartCube(bObj.transform, "Escultura_Pedra_Cabeca", new Vector3(-19.3f, 3.50f, -4.2f), new Vector3(0.55f, 0.55f, 0.55f), matCrownConcrete);

        // Árvore frondosa na Praça Oeste do Cais do Apolo (visível nas Fotos 2 e 3 à esquerda da entrada)
        Material matTreeTrunk = CreateSavedMaterial("Mat_Bandepe_Tronco", stdShader, new Color(0.36f, 0.27f, 0.19f), null, 0.10f);
        Material matTreeCrown = CreateSavedMaterial("Mat_Bandepe_Copa_Verde", stdShader, new Color(0.19f, 0.42f, 0.18f), null, 0.15f);
        AddPartCube(bObj.transform, "Arvore_Praca_Oeste_Tronco", new Vector3(-16.2f, 2.4f, 3.8f), new Vector3(0.55f, 4.8f, 0.55f), matTreeTrunk);
        GameObject treeCrown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        treeCrown.name = "Arvore_Praca_Oeste_Copa";
        treeCrown.transform.SetParent(bObj.transform, false);
        treeCrown.transform.localPosition = new Vector3(-16.2f, 6.4f, 3.8f);
        treeCrown.transform.localScale = new Vector3(7.4f, 5.6f, 7.2f);
        UnityEngine.Object.DestroyImmediate(treeCrown.GetComponent<Collider>());
        treeCrown.GetComponent<Renderer>().sharedMaterial = matTreeCrown;

        // 2. CORPO PRINCIPAL DA TORRE (y = 5.0m a 54.5m -> altura = 49.5m, centro Y = 29.75m)
        float bodyY = 29.75f;
        float bodyH = 49.5f;

        // Fachada Norte (+Z = +9.55m) e Sul (-Z = -9.55m):
        // Panos de vidro verde-azulado à esquerda e direita + 2 faixas verticais verde-Borsoi + núcleo central branco
        AddPartCube(bObj.transform, "Fachada_Norte_Vidro_Esq", new Vector3(-7.45f, bodyY, 9.45f), new Vector3(7.0f, bodyH, 0.3f), matGlass);
        AddPartCube(bObj.transform, "Fachada_Norte_Vidro_Dir", new Vector3(7.45f, bodyY, 9.45f), new Vector3(7.0f, bodyH, 0.3f), matGlass);
        AddPartCube(bObj.transform, "Fachada_Norte_Faixa_Verde_Esq", new Vector3(-3.05f, bodyY, 9.52f), new Vector3(1.9f, bodyH, 0.35f), matGreenBand);
        AddPartCube(bObj.transform, "Fachada_Norte_Nucleo_Branco_Central", new Vector3(0f, bodyY, 9.54f), new Vector3(4.2f, bodyH, 0.38f), matCoreWhite);
        AddPartCube(bObj.transform, "Fachada_Norte_Faixa_Verde_Dir", new Vector3(3.05f, bodyY, 9.52f), new Vector3(1.9f, bodyH, 0.35f), matGreenBand);

        // Pilastras de canto em concreto aparente
        AddPartCube(bObj.transform, "Pilastra_Concreto_NO", new Vector3(-11.35f, 32.75f, 9.45f), new Vector3(0.9f, 55.5f, 0.45f), matConcrete);
        AddPartCube(bObj.transform, "Pilastra_Concreto_NE", new Vector3(11.35f, 32.75f, 9.45f), new Vector3(0.9f, 55.5f, 0.45f), matConcrete);
        AddPartCube(bObj.transform, "Pilastra_Concreto_SO", new Vector3(-11.35f, 32.75f, -9.45f), new Vector3(0.9f, 55.5f, 0.45f), matConcrete);
        AddPartCube(bObj.transform, "Pilastra_Concreto_SE", new Vector3(11.35f, 32.75f, -9.45f), new Vector3(0.9f, 55.5f, 0.45f), matConcrete);

        // Aletas verticais 3D nas extremidades da Fachada Norte (Foto 1)
        float[] northBriseX = { -10.2f, -8.8f, -7.4f, -6.0f, 6.0f, 7.4f, 8.8f, 10.2f };
        foreach (float bx in northBriseX)
        {
            AddPartCube(bObj.transform, "Brise_Vertical_Norte", new Vector3(bx, bodyY, 9.68f), new Vector3(0.14f, bodyH, 0.32f), matBrise);
        }

        // Fachada Sul (-Z = -9.45m): Cortina de vidro verde-azulado + 17 brises verticais 3D de concreto aparente (Foto 4)
        AddPartCube(bObj.transform, "Fachada_Sul_Cortina_Vidro", new Vector3(0f, bodyY, -9.45f), new Vector3(21.8f, bodyH, 0.3f), matGlass);
        for (int i = -8; i <= 8; i++)
        {
            AddPartCube(bObj.transform, $"Brise_Vertical_Sul_{i + 9}", new Vector3(i * 1.28f, bodyY, -9.68f), new Vector3(0.16f, bodyH, 0.45f), matBrise);
        }

        // 3. EMPENAS MONUMENTAIS OESTE (Cais do Apolo - Fotos 2 e 3) E LESTE (Rua Álvares Cabral - Foto 4)
        float[] sidesX = { -11.65f, 11.65f };
        for (int s = 0; s < 2; s++)
        {
            float sx = sidesX[s];
            float sign = Mathf.Sign(sx);
            string sideLabel = s == 0 ? "Oeste_CaisDoApolo" : "Leste_AlvaresCabral";

            // Duas grandes empenas laterais cegas em placas de concreto aparente (z = -9.65..-2.85 e z = +2.85..+9.65, subindo até 60.5m)
            AddPartCube(bObj.transform, $"Empena_Concreto_{sideLabel}_Sul", new Vector3(sx, 30.25f, -6.25f), new Vector3(0.45f, 60.5f, 6.8f), matConcrete);
            AddPartCube(bObj.transform, $"Empena_Concreto_{sideLabel}_Norte", new Vector3(sx, 30.25f, 6.25f), new Vector3(0.45f, 60.5f, 6.8f), matConcrete);

            // Fechamento superior de concreto acima do rasgo vertical (y = 52.5m a 60.5m)
            AddPartCube(bObj.transform, $"Empena_Topo_Concreto_{sideLabel}", new Vector3(sx, 56.5f, 0f), new Vector3(0.45f, 8.0f, 5.7f), matConcrete);

            // Letreiro "PortoDigital" azul no topo da empena (y = 55.4m a 57.8m - Fotos 2, 3 e 6)
            AddPartCube(bObj.transform, $"Letreiro_PortoDigital_{sideLabel}", new Vector3(sx + sign * 0.25f, 56.6f, 0f), new Vector3(0.08f, 2.2f, 6.8f), matLogo);

            // Rasgo Vertical Central Envidraçado (z = -2.85 a +2.85, y = 5.0m a 52.5m)
            AddPartCube(bObj.transform, $"Rasgo_Central_Vidro_{sideLabel}", new Vector3(sx - sign * 0.15f, 28.75f, 0f), new Vector3(0.25f, 47.5f, 5.7f), matGlass);

            // Moldura branca/concreto claro contornando o rasgo vertical central
            AddPartCube(bObj.transform, $"Moldura_Rasgo_Esq_{sideLabel}", new Vector3(sx + sign * 0.18f, 28.75f, -2.85f), new Vector3(0.32f, 47.8f, 0.35f), matWhiteFrame);
            AddPartCube(bObj.transform, $"Moldura_Rasgo_Dir_{sideLabel}", new Vector3(sx + sign * 0.18f, 28.75f, 2.85f), new Vector3(0.32f, 47.8f, 0.35f), matWhiteFrame);
            AddPartCube(bObj.transform, $"Moldura_Rasgo_Topo_{sideLabel}", new Vector3(sx + sign * 0.18f, 52.55f, 0f), new Vector3(0.32f, 0.40f, 6.0f), matWhiteFrame);

            // 5 Brises Verticais 3D dentro do Rasgo Central (Fotos 2, 3 e 4)
            for (int bIdx = -2; bIdx <= 2; bIdx++)
            {
                AddPartCube(bObj.transform, $"Brise_Rasgo_Central_{sideLabel}_{bIdx + 3}",
                    new Vector3(sx + sign * 0.12f, 28.75f, bIdx * 0.95f),
                    new Vector3(0.38f, 47.4f, 0.14f), matBrise);
            }
        }

        // 4. COROAMENTO / ÁTICO RECUADO EM CONCRETO APARENTE (y = 54.5m a 60.5m - Fotos 1, 4 e 6)
        AddPartCube(bObj.transform, "Coroamento_Atico_Concreto_Topo", new Vector3(0f, 57.5f, 0f), new Vector3(22.8f, 6.0f, 18.6f), matCrownConcrete);
        // Grelha de ventilação central na caixa d'água/casa de máquinas (visível na Foto 1)
        AddPartCube(bObj.transform, "Grelha_CasaDeMaquinas_Norte", new Vector3(0f, 57.5f, 9.35f), new Vector3(3.6f, 4.2f, 0.15f), matDarkLobby);
        AddPartCube(bObj.transform, "Grelha_CasaDeMaquinas_Sul", new Vector3(0f, 57.5f, -9.35f), new Vector3(3.6f, 4.2f, 0.15f), matDarkLobby);

        // Antenas de telecomunicação no topo do edifício
        AddPartCube(bObj.transform, "Antena_Topo_1", new Vector3(-1.5f, 62.5f, 0f), new Vector3(0.12f, 4.0f, 0.12f), matWhiteFrame);
        AddPartCube(bObj.transform, "Antena_Topo_2", new Vector3(1.8f, 62.0f, 0.5f), new Vector3(0.10f, 3.0f, 0.10f), matWhiteFrame);
    }

    private static void AddPartCube(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
    }

    private static GameObject AddPartCubeRotated(Transform parent, string name, Vector3 localPos, Vector3 localScale, Quaternion localRot, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = localScale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    private static GameObject AddPartCylinder(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    private static GameObject AddPartSphere(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    private static Texture2D CreateBandepeCurtainGlassTexture()
    {
        string path = $"{GEN_DIR}/Tex_Bandepe_CurtainGlass.png";
        int W = 256, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        int floors = 15;
        int cols = 4;

        for (int y = 0; y < H; y++)
        {
            float fy = (y / (float)H) * floors;
            int flr = Mathf.FloorToInt(fy);
            float fFrac = fy - flr;

            for (int x = 0; x < W; x++)
            {
                float fx = (x / (float)W) * cols;
                int col = Mathf.FloorToInt(fx);
                float cFrac = fx - col;

                // Esquadrias de alumínio / concreto branco entre andares e entre panos de vidro
                bool hSpandrel = (fFrac < 0.09f || fFrac > 0.93f);
                bool vMullion = (cFrac < 0.06f || cFrac > 0.94f || Mathf.Abs(cFrac - 0.5f) < 0.025f);

                Color c;
                if (hSpandrel || vMullion)
                {
                    c = new Color(0.88f, 0.89f, 0.87f, 1f);
                }
                else if (fFrac < 0.34f)
                {
                    // Peitoril em vidro temperado verde-escuro / placa esverdeada (típico do Bandepe)
                    c = new Color(0.22f, 0.38f, 0.37f, 1f);
                }
                else
                {
                    // Vidro verde-azulado com variação realista de persianas claras internas (como na Foto 1!)
                    int hash = ((flr * 31 + col * 17) % 7);
                    if (hash == 0 || hash == 3)
                        c = new Color(0.58f, 0.69f, 0.67f, 1f); // Persiana clara fechada atrás do vidro verde
                    else
                        c = new Color(0.28f, 0.47f, 0.46f, 1f); // Vidro verde-azulado profundo
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>
    /// Máscara de emissão noturna para o Edifício Sede do Porto Digital (BANDEPE):
    /// acende ~60% das janelas de escritório de forma orgânica à noite (e mantém 40% + esquadrias apagadas).
    /// </summary>
    private static Texture2D CreateBandepeCurtainGlassEmissionMask()
    {
        string path = $"{GEN_DIR}/Tex_Bandepe_CurtainGlass_EmissionMask.png";
        int W = 256, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        int floors = 15;
        int cols = 4;

        for (int y = 0; y < H; y++)
        {
            float fy = (y / (float)H) * floors;
            int flr = Mathf.FloorToInt(fy);
            float fFrac = fy - flr;

            for (int x = 0; x < W; x++)
            {
                float fx = (x / (float)W) * cols;
                int col = Mathf.FloorToInt(fx);
                float cFrac = fx - col;

                bool hSpandrel = (fFrac < 0.09f || fFrac > 0.93f);
                bool vMullion = (cFrac < 0.06f || cFrac > 0.94f || Mathf.Abs(cFrac - 0.5f) < 0.025f);
                bool isGlassPane = (!hSpandrel && !vMullion && fFrac >= 0.34f);

                Color c = Color.black;
                if (isGlassPane)
                {
                    int subPane = (cFrac < 0.5f) ? 0 : 1;
                    // Hash determinístico: ~60% (6 de cada 10) das janelas ficam acesas à noite!
                    int h = ((flr * 37 + col * 19 + subPane * 13) % 10);
                    if (h < 6)
                    {
                        // Mistura realista de escritórios com luz quente (âmbar/amarela) e luz fria (branco-escritório)
                        c = (h % 3 == 0)
                            ? new Color(0.82f, 0.92f, 1.00f, 1f)
                            : new Color(1.00f, 0.88f, 0.62f, 1f);
                    }
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Texture2D CreateBandepeCenterCoreTexture()
    {
        string path = $"{GEN_DIR}/Tex_Bandepe_CenterCore.png";
        int W = 128, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        int floors = 15;

        for (int y = 0; y < H; y++)
        {
            float fy = (y / (float)H) * floors;
            float fFrac = fy - Mathf.Floor(fy);

            for (int x = 0; x < W; x++)
            {
                float xFrac = x / (float)W;
                // Faixa central branca com basculante horizontal escuro no centro de cada pavimento (Foto 1)
                bool isVentWindow = (xFrac > 0.28f && xFrac < 0.72f && fFrac > 0.52f && fFrac < 0.78f);
                Color c = isVentWindow
                    ? new Color(0.18f, 0.24f, 0.25f, 1f)
                    : new Color(0.93f, 0.93f, 0.91f, 1f);
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }


    private static Texture2D CreateBandepeConcreteSlabTexture()
    {
        string path = $"{GEN_DIR}/Tex_Bandepe_ConcreteSlabs.png";
        int W = 256, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);

        for (int y = 0; y < H; y++)
        {
            bool hJoint = (y % 32 == 0 || y % 32 == 1);
            for (int x = 0; x < W; x++)
            {
                bool vJoint = (x % 64 == 0 || x % 64 == 1);
                float noise = 0.025f * Mathf.Sin(x * 0.17f + y * 0.11f) + 0.015f * Mathf.Cos(y * 0.37f);
                float baseVal = (hJoint || vJoint) ? 0.66f : (0.78f + noise);
                tex.SetPixel(x, y, new Color(baseVal, baseVal * 0.97f, baseVal * 0.91f, 1f));
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }


    private static Texture2D CreatePortoDigitalLogoTexture()
    {
        string path = $"{GEN_DIR}/Tex_Logo_PortoDigital.png";
        int W = 256, H = 64;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                // Fundo de concreto claro da placa superior
                Color c = new Color(0.79f, 0.77f, 0.72f, 1f);
                // Símbolo circular azul à esquerda + barra tipográfica azul "PortoDigital" (como nas Fotos 2 e 3)
                float dx = (x - 42f) / 18f;
                float dy = (y - 32f) / 18f;
                float r2 = dx * dx + dy * dy;
                bool inSymbol = (r2 >= 0.30f && r2 <= 1.0f);
                bool inLetters = (x >= 70 && x <= 228 && y >= 20 && y <= 44 && ((x / 10) % 2 == 0 || (y >= 28 && y <= 35)));
                if (inSymbol || inLetters)
                {
                    c = new Color(0.12f, 0.32f, 0.64f, 1f);
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }


    /// <summary>
    /// Reconstrói em escala 1:1 fiel o Edifício Sede do Banco do Brasil no Recife (Avenida Rio Branco, 240 / Cais do Apolo),
    /// projetado por Rubem de Almeida Serra (1960), com suas características monumentais reais:
    /// - Empena monumental voltada para a Av. Rio Branco com o célebre painel mural de azulejos de Paulo Werneck;
    /// - Fachada da torre com 15 pavimentos de janelas em fita contínuas e marquises horizontais de concreto branco;
    /// - Embasamento elevado com a escadaria monumental em granito, marquise amarela do Banco do Brasil e jardineiras com palmeiras;
    /// - Fachada voltada para o Cais do Apolo revestida em pastilhas azuis e malha modernista de concreto;
    /// - Ático / Caixa d'água brutalista recuada coroando a 66.78m (conforme base LiDAR 3D da PCR).
    /// </summary>
    private static void BuildBancoDoBrasilBuilding(GameObject bObj, Shader stdShader)
    {
        // Posição base e orientação exata no terreno (rotacionado em 85.5° para a frente com escadas, marquise amarela e fitas de vidro ficar 100% virada para o Rio Capibaribe e a Ponte Buarque de Macedo!)
        bObj.transform.position = new Vector3(-233.9f, 0f, 90.5f);
        bObj.transform.rotation = Quaternion.Euler(0f, 85.5f, 0f);

        // BoxCollider na raiz para raycasting e inspeção via clique
        var rootCol = bObj.AddComponent<BoxCollider>();
        rootCol.center = new Vector3(-12.0f, 32.5f, 10.0f);
        rootCol.size = new Vector3(56.0f, 65.0f, 25.0f);

        // Materiais dedicados
        Texture2D werneckTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Azulejo_PauloWerneck_BancoDoBrasil.png");
        Texture2D ribbonGlassTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_BB_Fitas_Vidro_RioBranco.png");
        Texture2D blueTileTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_BB_Pastilhas_Azuis_CaisDoApolo.png");
        Texture2D logoTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_BB_Logo_Marquise.png");
        Texture2D graniteTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_BB_Granito_Podio.png");

        Material matWerneck = CreateSavedMaterial("Mat_BB_Azulejo_PauloWerneck", stdShader, Color.white, werneckTex, 0.42f);
        matWerneck.mainTextureScale = new Vector2(4.5f, 24.0f);

        Material matRibbonGlass = CreateSavedMaterial("Mat_BB_Fitas_Vidro_RioBranco", stdShader, Color.white, ribbonGlassTex, 0.68f);
        matRibbonGlass.mainTextureScale = new Vector2(3.0f, 15.0f);

        Material matBlueCais = CreateSavedMaterial("Mat_BB_Pastilhas_Azuis_CaisDoApolo", stdShader, Color.white, blueTileTex, 0.45f);
        matBlueCais.mainTextureScale = new Vector2(4.0f, 14.0f);

        Material matLogoBB = CreateSavedMaterial("Mat_BB_Logo_Marquise_Amarela", stdShader, Color.white, logoTex, 0.28f);
        Material matGranite = CreateSavedMaterial("Mat_BB_Granito_Podio_Degraus", stdShader, Color.white, graniteTex, 0.18f);
        matGranite.mainTextureScale = new Vector2(16.0f, 4.0f);

        Material matWhiteConcrete = CreateSavedMaterial("Mat_BB_Concreto_Branco_Modernista", stdShader, new Color(0.95f, 0.95f, 0.93f), null, 0.22f);
        Material matGreyConcrete = CreateSavedMaterial("Mat_BB_Concreto_Aparente_Placas", stdShader, new Color(0.82f, 0.81f, 0.78f), null, 0.16f);
        Material matDarkGlass = CreateSavedMaterial("Mat_BB_Vidro_Terreo_Escuro", stdShader, new Color(0.12f, 0.16f, 0.20f), null, 0.75f);
        Material matDarkMetal = CreateSavedMaterial("Mat_BB_Metal_Corrimao", stdShader, new Color(0.22f, 0.22f, 0.25f), null, 0.55f);

        Material matPalmTrunk = CreateSavedMaterial("Mat_BB_Palmeira_Tronco", stdShader, new Color(0.38f, 0.30f, 0.22f), null, 0.12f);
        Material matPalmCrown = CreateSavedMaterial("Mat_BB_Palmeira_Copa", stdShader, new Color(0.18f, 0.46f, 0.16f), null, 0.20f);

        // 1. EMBASAMENTO ELEVADO (PODIUM) & ESCADARIA MONUMENTAL ("as escadinhas na frente" - Imagens 2 e 6)
        // Pódio elevado a 1.40m de altura sobre a calçada da Av. Rio Branco
        AddPartCube(bObj.transform, "Podio_Elevado_Praca_Acesso",
            new Vector3(-5.0f, 0.70f, -4.5f), new Vector3(42.0f, 1.40f, 9.0f), matGranite);

        // Mureta de contenção lateral do pódio
        AddPartCube(bObj.transform, "Mureta_Podio_Esq",
            new Vector3(-26.2f, 0.95f, -4.5f), new Vector3(0.45f, 1.90f, 9.0f), matWhiteConcrete);

        // Escadaria Monumental Frontal (16.5m de largura com 8 degraus de 17.5cm de espelho e 45cm de piso)
        int stepCount = 8;
        float stepWidth = 16.5f;
        float stepHeight = 1.40f / stepCount;
        float stepDepth = 0.45f;
        for (int s = 0; s < stepCount; s++)
        {
            float sy = (s + 0.5f) * stepHeight;
            float sz = -8.8f - (stepCount - 1 - s) * stepDepth;
            AddPartCube(bObj.transform, $"Degrau_Frontal_Escadaria_{s + 1}",
                new Vector3(1.5f, sy, sz),
                new Vector3(stepWidth, stepHeight, stepDepth + 0.04f), matGranite);
        }

        // Guarda-corpos / muretas laterais da escadaria
        AddPartCube(bObj.transform, "Mureta_Escadaria_Esq",
            new Vector3(-7.0f, 1.15f, -10.6f), new Vector3(0.55f, 1.50f, 3.8f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Mureta_Escadaria_Dir",
            new Vector3(10.0f, 1.15f, -10.6f), new Vector3(0.55f, 1.50f, 3.8f), matWhiteConcrete);

        // Corrimãos em metal escuro
        AddPartCube(bObj.transform, "Corrimao_Escadaria_Centro",
            new Vector3(1.5f, 1.45f, -10.6f), new Vector3(0.10f, 0.95f, 3.6f), matDarkMetal);
        AddPartCube(bObj.transform, "Corrimao_Escadaria_Esq",
            new Vector3(-6.5f, 1.45f, -10.6f), new Vector3(0.08f, 0.95f, 3.6f), matDarkMetal);
        AddPartCube(bObj.transform, "Corrimao_Escadaria_Dir",
            new Vector3(9.5f, 1.45f, -10.6f), new Vector3(0.08f, 0.95f, 3.6f), matDarkMetal);

        // Jardineiras e Palmeiras Tropicais em frente ao edifício (como visto nas Fotos 2 e 6!)
        AddPartCube(bObj.transform, "Jardineira_Frontal_Esq",
            new Vector3(-16.0f, 0.95f, -7.2f), new Vector3(13.0f, 0.70f, 3.2f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Jardineira_Frontal_Dir",
            new Vector3(12.8f, 0.95f, -7.2f), new Vector3(4.5f, 0.70f, 3.2f), matWhiteConcrete);

        Vector3[] palmLocalPositions = new Vector3[]
        {
            new Vector3(-19.5f, 0.85f, -7.2f),
            new Vector3(-15.0f, 0.85f, -7.2f),
            new Vector3(-10.5f, 0.85f, -7.2f),
            new Vector3(12.8f, 0.85f, -7.2f)
        };
        for (int pIdx = 0; pIdx < palmLocalPositions.Length; pIdx++)
        {
            Vector3 pos = palmLocalPositions[pIdx];
            GameObject palm = new GameObject($"Palmeira_BB_{pIdx + 1}");
            palm.transform.SetParent(bObj.transform, false);
            palm.transform.localPosition = pos;

            float trunkH = 8.5f + (pIdx % 2) * 1.5f;
            GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.transform.SetParent(palm.transform, false);
            trunk.transform.localPosition = new Vector3(0f, trunkH * 0.5f, 0f);
            trunk.transform.localScale = new Vector3(0.32f, trunkH * 0.5f, 0.32f);
            UnityEngine.Object.DestroyImmediate(trunk.GetComponent<Collider>());
            trunk.GetComponent<Renderer>().sharedMaterial = matPalmTrunk;

            GameObject crown = new GameObject("Copa_Palmeira");
            crown.transform.SetParent(palm.transform, false);
            crown.transform.localPosition = new Vector3(0f, trunkH, 0f);

            for (int fr = 0; fr < 8; fr++)
            {
                float angle = fr * 45f;
                GameObject frond = GameObject.CreatePrimitive(PrimitiveType.Cube);
                frond.name = $"Palha_{fr + 1}";
                frond.transform.SetParent(crown.transform, false);
                frond.transform.localRotation = Quaternion.Euler(28f, angle, 0f);
                frond.transform.localPosition = frond.transform.localRotation * new Vector3(0f, 0.2f, 1.6f);
                frond.transform.localScale = new Vector3(0.65f, 0.08f, 3.2f);
                UnityEngine.Object.DestroyImmediate(frond.GetComponent<Collider>());
                frond.GetComponent<Renderer>().sharedMaterial = matPalmCrown;
            }
        }

        // 2. HALL TÉRREO & MARQUISE COM LOGO DO BANCO DO BRASIL (Foto 2)
        // Salão nobre de atendimento com vidro temperado escuro
        AddPartCube(bObj.transform, "Hall_Terreo_Vidro",
            new Vector3(1.5f, 2.90f, -1.5f), new Vector3(18.0f, 3.0f, 3.0f), matDarkGlass);

        // Pilares do pórtico de entrada
        AddPartCube(bObj.transform, "Pilar_Entrada_Esq",
            new Vector3(-6.8f, 2.90f, -4.5f), new Vector3(0.65f, 3.0f, 0.65f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Pilar_Entrada_Dir",
            new Vector3(9.8f, 2.90f, -4.5f), new Vector3(0.65f, 3.0f, 0.65f), matWhiteConcrete);

        // Marquise em balanço (topo em concreto branco)
        AddPartCube(bObj.transform, "Marquise_Entrada_Concreto",
            new Vector3(1.5f, 4.45f, -4.2f), new Vector3(17.4f, 0.55f, 5.5f), matWhiteConcrete);

        // Testeira frontal amarela com a logomarca do BANCO DO BRASIL
        AddPartCube(bObj.transform, "Fita_Logo_BancoDoBrasil_Amarela",
            new Vector3(1.5f, 4.45f, -6.98f), new Vector3(17.4f, 0.65f, 0.08f), matLogoBB);

        // 3. A EMPENA MONUMENTAL COM O PAINEL DE AZULEJOS DE PAULO WERNECK (Lado Leste / Av. Rio Branco - Fotos 2, 6 e 7)
        // Volume prismático da circulação vertical (elevadores e escadaria enclausurada)
        float wingW = 10.8f;
        float wingH = 61.5f;
        float wingD = 18.5f;
        Vector3 wingCenter = new Vector3(10.8f, 32.15f, 2.2f);
        AddPartCube(bObj.transform, "Volume_Circulacao_Vertical_Werneck",
            wingCenter, new Vector3(wingW, wingH, wingD), matGreyConcrete);

        // Painel Mural de Azulejos de Paulo Werneck na face frontal voltada para o Rio Capibaribe
        AddPartCube(bObj.transform, "Painel_Mural_Azulejo_PauloWerneck_Rio",
            new Vector3(10.8f, 32.5f, -7.08f), new Vector3(10.2f, 60.0f, 0.12f), matWerneck);

        // Moldura arquitetônica branca contornando o painel frontal
        AddPartCube(bObj.transform, "Moldura_Werneck_Topo",
            new Vector3(10.8f, 62.8f, -7.05f), new Vector3(11.2f, 0.85f, 0.35f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Moldura_Werneck_Base",
            new Vector3(10.8f, 2.1f, -7.05f), new Vector3(11.2f, 0.85f, 0.35f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Moldura_Werneck_Esq",
            new Vector3(5.5f, 32.5f, -7.05f), new Vector3(0.55f, 61.8f, 0.35f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Moldura_Werneck_Dir",
            new Vector3(16.1f, 32.5f, -7.05f), new Vector3(0.55f, 61.8f, 0.35f), matWhiteConcrete);

        // Painel Mural de Azulejos de Paulo Werneck na face Sul voltada para a Av. Rio Branco (+X)
        // Garante que pedestres caminhando do Marco Zero pela Av. Rio Branco vejam o icônico mural colorido e zero paredes cegas!
        AddPartCube(bObj.transform, "Painel_Mural_Azulejo_PauloWerneck_RioBranco",
            new Vector3(16.26f, 32.5f, 2.2f), new Vector3(0.12f, 60.0f, 17.8f), matWerneck);
        AddPartCube(bObj.transform, "Moldura_Werneck_RioBranco_Topo",
            new Vector3(16.32f, 62.8f, 2.2f), new Vector3(0.25f, 0.85f, 18.2f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Moldura_Werneck_RioBranco_Base",
            new Vector3(16.32f, 2.1f, 2.2f), new Vector3(0.25f, 0.85f, 18.2f), matWhiteConcrete);

        // Rasgo vertical envidraçado de circulação na face interna (oeste) da empena (visível na Foto 2 e 6)
        AddPartCube(bObj.transform, "Rasgo_Vidro_Circulacao_Werneck",
            new Vector3(5.35f, 32.5f, -1.8f), new Vector3(0.15f, 56.0f, 3.2f), matDarkGlass);
        for (int bIdx = -2; bIdx <= 2; bIdx++)
        {
            AddPartCube(bObj.transform, $"Brise_Vertical_Circulacao_{bIdx + 3}",
                new Vector3(5.25f, 32.5f, -1.8f + bIdx * 0.75f), new Vector3(0.25f, 56.0f, 0.12f), matWhiteConcrete);
        }

        // 4. CORPO PRINCIPAL DA TORRE (Fachada em Fitas de Vidro - Av. Rio Branco - Foto 2)
        // Torre com 15 pavimentos de escritórios modernos
        float towerW = 20.5f;
        float towerH = 59.5f;
        float towerD = 21.0f;
        Vector3 towerCenter = new Vector3(-3.5f, 34.5f, 10.5f);
        AddPartCube(bObj.transform, "Corpo_Torre_Escritorios",
            towerCenter, new Vector3(towerW, towerH, towerD), matWhiteConcrete);

        // Painel de Fitas de Vidro Verde-Reflexivo na fachada frontal (z = 0.0f)
        AddPartCube(bObj.transform, "Fachada_Fitas_Vidro_Frontal",
            new Vector3(-3.5f, 34.5f, -0.05f), new Vector3(20.4f, 59.0f, 0.15f), matRibbonGlass);

        // Painel de Fitas de Vidro na fachada posterior (z = 21.05f)
        AddPartCube(bObj.transform, "Fachada_Fitas_Vidro_Posterior",
            new Vector3(-3.5f, 34.5f, 21.05f), new Vector3(20.4f, 59.0f, 0.15f), matRibbonGlass);

        // 15 Marquises horizontais em balanço (brises de concreto branco) entre cada pavimento na frente e atrás
        for (int fl = 1; fl <= 15; fl++)
        {
            float fy = 4.8f + fl * 3.85f;
            AddPartCube(bObj.transform, $"Marquise_Horizontal_Andar_{fl}",
                new Vector3(-3.5f, fy, -0.45f), new Vector3(20.8f, 0.28f, 0.95f), matWhiteConcrete);
            AddPartCube(bObj.transform, $"Marquise_Horizontal_Posterior_Andar_{fl}",
                new Vector3(-3.5f, fy, 21.45f), new Vector3(20.8f, 0.28f, 0.95f), matWhiteConcrete);
        }

        // 5. ASA VOLTADA PARA O CAIS DO APOLO (Pastilhas Azuis - Fotos 3 e 4)
        // Asa oeste estendendo-se até o Cais do Apolo com 14 pavimentos
        float caisW = 26.5f;
        float caisH = 52.0f;
        float caisD = 22.0f;
        Vector3 caisCenter = new Vector3(-27.2f, 26.0f, 10.5f);
        AddPartCube(bObj.transform, "Volume_Asa_CaisDoApolo",
            caisCenter, new Vector3(caisW, caisH, caisD), matWhiteConcrete);

        // Fachada frontal (z = -0.55f) da Asa com pastilhas azuis e janelas modernistas (eliminando a parede cinza cega!)
        AddPartCube(bObj.transform, "Fachada_Pastilhas_Azuis_Frontal",
            new Vector3(-27.2f, 26.0f, -0.55f), new Vector3(26.2f, 51.5f, 0.15f), matBlueCais);

        // Pilastras verticais brancas na fachada frontal da asa
        for (int pIdx = 0; pIdx < 5; pIdx++)
        {
            float px = -39.0f + pIdx * 6.0f;
            AddPartCube(bObj.transform, $"Pilastra_Branca_Frontal_{pIdx + 1}",
                new Vector3(px, 26.0f, -0.65f), new Vector3(0.45f, 52.0f, 0.25f), matWhiteConcrete);
        }

        // Fachada oeste (Cais do Apolo, x = -40.5f) com pastilhas azuis e janelas modernistas
        AddPartCube(bObj.transform, "Fachada_Pastilhas_Azuis_CaisDoApolo",
            new Vector3(-40.5f, 26.0f, 10.5f), new Vector3(0.15f, 51.5f, 21.8f), matBlueCais);

        // Fachada norte / posterior com pastilhas azuis (z = 21.55f)
        AddPartCube(bObj.transform, "Fachada_Pastilhas_Azuis_Norte",
            new Vector3(-27.2f, 26.0f, 21.55f), new Vector3(26.2f, 51.5f, 0.15f), matBlueCais);

        // Pilastras estruturais brancas verticais na fachada do Cais do Apolo
        for (int pIdx = 0; pIdx < 5; pIdx++)
        {
            float pz = 1.0f + pIdx * 4.8f;
            AddPartCube(bObj.transform, $"Pilastra_Branca_Cais_{pIdx + 1}",
                new Vector3(-40.6f, 26.0f, pz), new Vector3(0.35f, 52.0f, 0.45f), matWhiteConcrete);
        }

        // Portão de acesso garagem / subsolo no Cais do Apolo
        AddPartCube(bObj.transform, "Portao_Garagem_CaisDoApolo",
            new Vector3(-40.6f, 1.8f, 6.5f), new Vector3(0.25f, 3.4f, 6.5f), matDarkMetal);

        // 6. COROAMENTO / ÁTICO / CAIXA D'ÁGUA (Topo a 66.78m - Base LiDAR da PCR)
        AddPartCube(bObj.transform, "Atico_CaixaDagua_Concreto_Topo",
            new Vector3(-5.0f, 65.4f, 11.2f), new Vector3(18.5f, 3.2f, 15.0f), matGreyConcrete);

        // Grelhas de ventilação mecânica no ático
        AddPartCube(bObj.transform, "Grelha_Ventilacao_Atico_Sul",
            new Vector3(-5.0f, 65.4f, 3.6f), new Vector3(8.5f, 2.2f, 0.15f), matDarkMetal);
        AddPartCube(bObj.transform, "Grelha_Ventilacao_Atico_Norte",
            new Vector3(-5.0f, 65.4f, 18.8f), new Vector3(8.5f, 2.2f, 0.15f), matDarkMetal);

        // Mastro e antenas de telecomunicação no topo
        AddPartCube(bObj.transform, "Antena_Telecom_BB_1",
            new Vector3(-3.5f, 68.8f, 10.5f), new Vector3(0.14f, 4.5f, 0.14f), matWhiteConcrete);
        AddPartCube(bObj.transform, "Antena_Telecom_BB_2",
            new Vector3(4.0f, 68.2f, 12.0f), new Vector3(0.12f, 3.5f, 0.12f), matWhiteConcrete);
    }

    /// <summary>
    /// Palacete Eclético da Av. Alfredo Lisboa (Imagem 1 do usuário posicionada no lugar da Imagem 2).
    /// Possui:
    /// - Duas torres cilíndricas gêmeas de esquina com cúpulas de zinco e agulhas de coroamento;
    /// - Marquise rústica de madeira em balanço com mãos francesas diagonais cobrindo o portal e as bases das torres;
    /// - Escadaria de 3 degraus em granito rústico;
    /// - Pavimento nobre com a colossal janela tripla em arco pleno com moldura saliente;
    /// - Segundo andar com janelas moldadas, tela patrimonial verde e frontão central esculpido com volutas e escultura alada;
    /// - Árvore frondosa na calçada frontal voltada para a Praça do Marco Zero.
    /// </summary>
    private static void BuildAssociacaoComercialBuilding(GameObject bObj, Shader stdShader)
    {
        // Posição no lote da Imagem 2 voltado para a Praça do Marco Zero (+Z local vira direção +X, -Z mundo com rotação 148°)
        bObj.transform.position = new Vector3(-46.0f, 0f, 30.0f);
        bObj.transform.rotation = Quaternion.Euler(0f, 148.0f, 0f);

        var rootCol = bObj.AddComponent<BoxCollider>();
        rootCol.center = new Vector3(0f, 10.0f, -10.0f);
        rootCol.size = new Vector3(18.0f, 25.0f, 28.0f);

        // Carregar texturas dedicadas fiéis à foto real
        Texture2D patinaTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_PatinaFacade.png");
        Texture2D archTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_CentralArch.png");
        Texture2D woodCanopyTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_WoodCanopy.png");
        Texture2D zincTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_ZincDome.png");
        Texture2D graniteTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_CC_RusticatedGraniteBase.png");

        Material matPatina = CreateSavedMaterial("Mat_407AL_PatinaFacade", stdShader, Color.white, patinaTex, 0.22f);
        if (matPatina.mainTexture != null) matPatina.mainTextureScale = new Vector2(2.0f, 3.0f);

        Material matCentralArch = CreateSavedMaterial("Mat_407AL_CentralArch", stdShader, Color.white, archTex, 0.45f);
        Material matWoodCanopy = CreateSavedMaterial("Mat_407AL_WoodCanopy", stdShader, Color.white, woodCanopyTex, 0.18f);
        if (matWoodCanopy.mainTexture != null) matWoodCanopy.mainTextureScale = new Vector2(4.0f, 1.0f);

        Material matZincDome = CreateSavedMaterial("Mat_407AL_ZincDome", stdShader, Color.white, zincTex, 0.65f, 0.75f);
        Material matGraniteBase = CreateSavedMaterial("Mat_407AL_GraniteBase", stdShader, Color.white, graniteTex, 0.20f);
        if (matGraniteBase.mainTexture != null) matGraniteBase.mainTextureScale = new Vector2(4.0f, 1.0f);

        Material matCreamTrim = CreateSavedMaterial("Mat_407AL_CreamTrim", stdShader, new Color(0.92f, 0.94f, 0.90f), null, 0.25f);
        Material matDarkWoodDoor = CreateSavedMaterial("Mat_407AL_DarkWoodDoor", stdShader, new Color(0.33f, 0.15f, 0.11f), null, 0.35f);
        Material matDarkIron = CreateSavedMaterial("Mat_407AL_DarkIron", stdShader, new Color(0.18f, 0.18f, 0.20f), null, 0.60f, 0.85f);
        Material matPatinaNet = CreateSavedMaterial("Mat_407AL_GreenNet", stdShader, new Color(0.24f, 0.38f, 0.30f, 0.85f), null, 0.15f);
        Material matTreeTrunk = CreateSavedMaterial("Mat_ACP_TreeTrunk", stdShader, new Color(0.35f, 0.27f, 0.19f), null, 0.10f);
        Material matTreeCrown = CreateSavedMaterial("Mat_ACP_TreeCrown", stdShader, new Color(0.15f, 0.38f, 0.15f), null, 0.18f);

        // =========================================================================
        // 1. AS DUAS ESBELTAS TORRES CILÍNDRICAS DE ESQUINA (Leste +X e Oeste -X)
        // =========================================================================
        float[] towerX = new float[] { 4.25f, -4.25f };
        for (int t = 0; t < 2; t++)
        {
            float tx = towerX[t];
            Vector3 tPos = new Vector3(tx, 0f, 0f);
            string tName = $"Torre_Cilindrica_{(t == 0 ? "Leste" : "Oeste")}";

            // 1.1 Base de Granito Rústico (0 a 1.8m)
            AddPartCylinder(bObj.transform, $"{tName}_Base_Granito", tPos + new Vector3(0f, 0.9f, 0f), new Vector3(3.3f, 0.9f, 3.3f), matGraniteBase);
            AddPartCylinder(bObj.transform, $"{tName}_Torus_Base", tPos + new Vector3(0f, 1.85f, 0f), new Vector3(3.45f, 0.10f, 3.45f), matCreamTrim);

            // 1.2 Fuste do Térreo (1.9m a 6.8m, altura 4.9m)
            AddPartCylinder(bObj.transform, $"{tName}_Terreo_Fuste", tPos + new Vector3(0f, 4.35f, 0f), new Vector3(3.0f, 2.45f, 3.0f), matPatina);
            AddPartCube(bObj.transform, $"{tName}_Janela_Terreo", tPos + new Vector3(0f, 4.2f, 1.48f), new Vector3(1.1f, 2.6f, 0.12f), matCentralArch);

            // 1.3 Friso da Cinta / Apoio da Marquise (6.8m a 7.2m)
            AddPartCylinder(bObj.transform, $"{tName}_Cinta_1", tPos + new Vector3(0f, 7.0f, 0f), new Vector3(3.25f, 0.25f, 3.25f), matCreamTrim);

            // 1.4 Piano Nóbile (7.2m a 13.0m, altura 5.8m)
            AddPartCylinder(bObj.transform, $"{tName}_PianoNobile_Fuste", tPos + new Vector3(0f, 10.1f, 0f), new Vector3(3.0f, 2.9f, 3.0f), matPatina);
            AddPartCube(bObj.transform, $"{tName}_Janela_PianoNobile", tPos + new Vector3(0f, 10.1f, 1.48f), new Vector3(1.2f, 3.2f, 0.12f), matCentralArch);

            // 1.5 Friso do Segundo Andar (13.0m a 13.4m)
            AddPartCylinder(bObj.transform, $"{tName}_Cinta_2", tPos + new Vector3(0f, 13.2f, 0f), new Vector3(3.2f, 0.20f, 3.2f), matCreamTrim);

            // 1.6 Segundo Andar (13.4m a 18.0m, altura 4.6m)
            AddPartCylinder(bObj.transform, $"{tName}_2Andar_Fuste", tPos + new Vector3(0f, 15.7f, 0f), new Vector3(3.0f, 2.3f, 3.0f), matPatina);
            AddPartCube(bObj.transform, $"{tName}_Janela_2Andar", tPos + new Vector3(0f, 15.7f, 1.48f), new Vector3(1.1f, 2.4f, 0.12f), matCentralArch);

            // 1.7 Cornija Denticulada e Tambor da Cúpula (18.0m a 19.5m)
            AddPartCylinder(bObj.transform, $"{tName}_Cornija_Tambor", tPos + new Vector3(0f, 18.6f, 0f), new Vector3(3.4f, 0.40f, 3.4f), matCreamTrim);
            AddPartCylinder(bObj.transform, $"{tName}_Anel_Superior", tPos + new Vector3(0f, 19.2f, 0f), new Vector3(3.25f, 0.35f, 3.25f), matCreamTrim);

            // 1.8 Cúpula Ogival/Hemisférica em Zinco Ardósia (19.5m a 22.8m)
            AddPartSphere(bObj.transform, $"{tName}_Cupula_Zinco", tPos + new Vector3(0f, 19.8f, 0f), new Vector3(3.1f, 4.0f, 3.1f), matZincDome);

            // 1.9 Lanternim e Agulha de Coroamento (22.8m a 24.44m cota oficial LiDAR PCR)
            AddPartCylinder(bObj.transform, $"{tName}_Lanternim", tPos + new Vector3(0f, 22.8f, 0f), new Vector3(1.0f, 0.45f, 1.0f), matZincDome);
            AddPartCylinder(bObj.transform, $"{tName}_Agulha", tPos + new Vector3(0f, 23.85f, 0f), new Vector3(0.10f, 0.55f, 0.10f), matDarkIron);
            AddPartSphere(bObj.transform, $"{tName}_Esfera_Topo", tPos + new Vector3(0f, 24.40f, 0f), new Vector3(0.28f, 0.28f, 0.28f), matCreamTrim);
        }

        // =========================================================================
        // 2. FACHADA CENTRAL ENTRE AS TORRES (Largura 8.5m ao longo de X, voltada para +Z)
        // =========================================================================
        // 2.1 Embasamento de Granito e Escadaria de Acesso
        AddPartCube(bObj.transform, "Central_Base_Granito", new Vector3(0f, 0.9f, 0f), new Vector3(8.5f, 1.8f, 1.0f), matGraniteBase);

        // Escadaria central de granito de 3 degraus na frente da porta monumental (+Z)
        AddPartCube(bObj.transform, "Central_Escada_Degrau_1", new Vector3(0f, 0.10f, 1.1f), new Vector3(4.2f, 0.20f, 1.2f), matGraniteBase);
        AddPartCube(bObj.transform, "Central_Escada_Degrau_2", new Vector3(0f, 0.30f, 0.7f), new Vector3(3.8f, 0.20f, 0.8f), matGraniteBase);
        AddPartCube(bObj.transform, "Central_Escada_Degrau_3", new Vector3(0f, 0.50f, 0.3f), new Vector3(3.4f, 0.20f, 0.4f), matGraniteBase);

        // 2.2 Térreo com Porta Dupla Monumental em Madeira Escura e Bandeira de Ferro
        AddPartCube(bObj.transform, "Central_Terreo_Parede", new Vector3(0f, 4.35f, 0f), new Vector3(8.5f, 4.9f, 1.0f), matPatina);
        AddPartCube(bObj.transform, "Central_Portal_Moldura", new Vector3(0f, 4.2f, 0.52f), new Vector3(3.0f, 4.2f, 0.15f), matCreamTrim);
        AddPartCube(bObj.transform, "Central_Porta_Madeira", new Vector3(0f, 3.4f, 0.55f), new Vector3(2.2f, 3.2f, 0.08f), matDarkWoodDoor);
        AddPartCube(bObj.transform, "Central_Bandeira_Ferro", new Vector3(0f, 5.4f, 0.55f), new Vector3(2.2f, 1.2f, 0.08f), matDarkIron);

        // 2.3 A ICÔNICA MARQUISE RÚSTICA DE MADEIRA (Fotos do Street View)
        // Projeta-se 2.7m sobre a calçada (+Z) e cobre toda a frente e as bases das torres
        AddPartCube(bObj.transform, "Marquise_Madeira_Deck", new Vector3(0f, 4.35f, 1.85f), new Vector3(11.8f, 0.22f, 2.7f), matWoodCanopy);
        AddPartCube(bObj.transform, "Marquise_Fita_Borda", new Vector3(0f, 4.25f, 3.20f), new Vector3(11.9f, 0.35f, 0.12f), matWoodCanopy);
        float[] braceX = new float[] { -4.5f, -2.25f, 0f, 2.25f, 4.5f };
        for (int m = 0; m < braceX.Length; m++)
        {
            GameObject brace = GameObject.CreatePrimitive(PrimitiveType.Cube);
            brace.name = $"Marquise_Misula_{m + 1}";
            brace.transform.SetParent(bObj.transform, false);
            brace.transform.localPosition = new Vector3(braceX[m], 3.55f, 1.0f);
            brace.transform.localRotation = Quaternion.Euler(-38f, 0f, 0f);
            brace.transform.localScale = new Vector3(0.18f, 0.16f, 1.6f);
            UnityEngine.Object.DestroyImmediate(brace.GetComponent<Collider>());
            brace.GetComponent<Renderer>().sharedMaterial = matWoodCanopy;
        }

        // 2.4 Pavimento Nóbile com a COLOSSAL JANELA TRIPLA EM ARCO PLENO
        AddPartCube(bObj.transform, "Central_PianoNobile_Parede", new Vector3(0f, 10.1f, 0f), new Vector3(8.5f, 5.8f, 1.0f), matPatina);
        AddPartCube(bObj.transform, "Central_Janela_Tripla_Arco", new Vector3(0f, 10.3f, 0.52f), new Vector3(5.6f, 5.2f, 0.15f), matCentralArch);
        AddPartCube(bObj.transform, "Central_Arco_Moldura_Saliente", new Vector3(0f, 10.3f, 0.56f), new Vector3(6.0f, 5.5f, 0.10f), matCreamTrim);

        // 2.5 Segundo Pavimento com 3 Janelas Moldadas e Rede de Proteção Superior
        AddPartCube(bObj.transform, "Central_2Andar_Parede", new Vector3(0f, 15.7f, 0f), new Vector3(8.5f, 4.6f, 1.0f), matPatina);
        float[] win2X = new float[] { -2.6f, 0f, 2.6f };
        for (int w = 0; w < win2X.Length; w++)
        {
            AddPartCube(bObj.transform, $"Central_Janela_2Andar_{w + 1}", new Vector3(win2X[w], 15.6f, 0.52f), new Vector3(1.4f, 2.5f, 0.12f), matCentralArch);
        }
        AddPartCube(bObj.transform, "Central_Tela_Patrimonial_Verde", new Vector3(0f, 16.5f, 0.55f), new Vector3(8.4f, 3.2f, 0.06f), matPatinaNet);

        // 2.6 Cornija Denticulada e Frontão Esculpido Barroco/Eclético
        AddPartCube(bObj.transform, "Central_Cornija_Topo", new Vector3(0f, 18.6f, 0.15f), new Vector3(8.8f, 0.55f, 1.4f), matCreamTrim);
        AddPartCube(bObj.transform, "Central_Platibanda", new Vector3(0f, 19.3f, 0f), new Vector3(8.5f, 0.90f, 1.0f), matCreamTrim);

        // Frontão Central Monumental com Volutas e Acrotério Alado
        AddPartCube(bObj.transform, "Frontao_Central_Timpano", new Vector3(0f, 20.2f, 0.30f), new Vector3(4.8f, 1.6f, 0.35f), matCreamTrim);
        AddPartCube(bObj.transform, "Frontao_Central_Voluta_Esq", new Vector3(-2.6f, 19.8f, 0.30f), new Vector3(0.8f, 1.2f, 0.30f), matCreamTrim);
        AddPartCube(bObj.transform, "Frontao_Central_Voluta_Dir", new Vector3(2.6f, 19.8f, 0.30f), new Vector3(0.8f, 1.2f, 0.30f), matCreamTrim);
        AddPartCube(bObj.transform, "Frontao_Escultura_Alada", new Vector3(0f, 21.6f, 0.35f), new Vector3(1.6f, 1.4f, 0.45f), matCreamTrim);

        // =========================================================================
        // 3. CORPO TRASEIRO DO EDIFÍCIO (Profundidade de 25.0m para dentro da quadra em -Z)
        // =========================================================================
        Vector3 rearPos = new Vector3(0f, 9.7f, -12.5f);
        AddPartCube(bObj.transform, "Corpo_Edificio_Fundo", rearPos, new Vector3(13.5f, 19.4f, 24.0f), matPatina);
        AddPartCube(bObj.transform, "Laje_Teto_Cobertura", rearPos + Vector3.up * 9.8f, new Vector3(13.9f, 0.40f, 24.4f), matCreamTrim);

        // Árvore frondosa na calçada frontal (idêntica ao Street View)
        GameObject tree = new GameObject("Arvore_Frondosa_Calcada");
        tree.transform.SetParent(bObj.transform, false);
        tree.transform.localPosition = new Vector3(-6.2f, 0f, 3.2f);

        GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        trunk.transform.SetParent(tree.transform, false);
        trunk.transform.localPosition = new Vector3(0f, 2.5f, 0f);
        trunk.transform.localRotation = Quaternion.Euler(5f, 0f, -8f);
        trunk.transform.localScale = new Vector3(0.45f, 2.5f, 0.45f);
        UnityEngine.Object.DestroyImmediate(trunk.GetComponent<Collider>());
        trunk.GetComponent<Renderer>().sharedMaterial = matTreeTrunk;

        GameObject crown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        crown.name = "Copa_Frondosa";
        crown.transform.SetParent(tree.transform, false);
        crown.transform.localPosition = new Vector3(-0.5f, 5.2f, 0f);
        crown.transform.localScale = new Vector3(5.5f, 4.0f, 5.0f);
        UnityEngine.Object.DestroyImmediate(crown.GetComponent<Collider>());
        crown.GetComponent<Renderer>().sharedMaterial = matTreeCrown;
    }

    /// <summary>
    /// Caixa Cultural Recife (1912 - Antigo London & River Plate Bank / Bolsa de Valores).
    /// Versão original aprovada com fachada amarela canário, embasamento em pedra e torres com cúpulas prateadas.
    /// </summary>
    private static void BuildCaixaCulturalBuilding(GameObject bObj, Shader stdShader)
    {
        // Posicionada na frente do Marco Zero com a fachada principal e as 2 torres com cúpulas prateadas voltadas para a Rosa dos Ventos (2, 0)!
        bObj.transform.position = new Vector3(-17.00f, 0f, 56.10f);
        bObj.transform.rotation = Quaternion.Euler(0f, 26.0f, 0f);

        var rootCol = bObj.AddComponent<BoxCollider>();
        rootCol.center = new Vector3(0f, 11.0f, 0f);
        rootCol.size = new Vector3(32f, 24f, 32f);

        Texture2D yellowTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_CaixaCultural_YellowFacade.png");

        Material matYellow = CreateSavedMaterial("Mat_CC_YellowFacade", stdShader, Color.white, yellowTex, 0.25f);
        matYellow.mainTextureScale = new Vector2(3.0f, 2.0f);

        Material matWhiteTrim = CreateSavedMaterial("Mat_CC_WhiteTrim", stdShader, new Color(0.95f, 0.94f, 0.92f), null, 0.22f);
        Material matSilverDome = CreateSavedMaterial("Mat_CC_SilverDome", stdShader, new Color(0.58f, 0.62f, 0.65f), null, 0.60f);
        Material matStoneBase = CreateSavedMaterial("Mat_CC_StoneBase", stdShader, new Color(0.72f, 0.68f, 0.62f), null, 0.16f);
        Material matDarkMetal = CreateSavedMaterial("Mat_CC_DarkMetal", stdShader, new Color(0.18f, 0.18f, 0.20f), null, 0.55f);

        AddPartCube(bObj.transform, "Embasamento_Pedra", new Vector3(0f, 0.60f, 0f), new Vector3(30.0f, 1.20f, 30.0f), matStoneBase);
        AddPartCube(bObj.transform, "Corpo_CaixaCultural_Amarelo", new Vector3(0f, 10.0f, 0f), new Vector3(29.6f, 17.6f, 29.6f), matYellow);

        Vector3[] towerPositions = new Vector3[] {
            new Vector3(11.5f, 10.5f, -14.8f),
            new Vector3(15.2f, 10.5f, -10.8f)
        };

        for (int tIdx = 0; tIdx < towerPositions.Length; tIdx++)
        {
            Vector3 pos = towerPositions[tIdx];

            GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinder.name = $"Torre_Cilindrica_{tIdx + 1}";
            cylinder.transform.SetParent(bObj.transform, false);
            cylinder.transform.localPosition = pos;
            cylinder.transform.localScale = new Vector3(4.2f, 10.5f, 4.2f);
            UnityEngine.Object.DestroyImmediate(cylinder.GetComponent<Collider>());
            cylinder.GetComponent<Renderer>().sharedMaterial = matYellow;

            AddPartCube(bObj.transform, $"Friso_Torre_{tIdx + 1}", pos + Vector3.up * 10.8f, new Vector3(4.6f, 0.55f, 4.6f), matWhiteTrim);

            GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = $"Cupula_Prateada_{tIdx + 1}";
            dome.transform.SetParent(bObj.transform, false);
            dome.transform.localPosition = pos + Vector3.up * 12.8f;
            dome.transform.localScale = new Vector3(4.4f, 3.8f, 4.4f);
            UnityEngine.Object.DestroyImmediate(dome.GetComponent<Collider>());
            dome.GetComponent<Renderer>().sharedMaterial = matSilverDome;

            GameObject spire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            spire.name = $"Agulha_Torre_{tIdx + 1}";
            spire.transform.SetParent(bObj.transform, false);
            spire.transform.localPosition = pos + Vector3.up * 15.2f;
            spire.transform.localScale = new Vector3(0.12f, 1.4f, 0.12f);
            UnityEngine.Object.DestroyImmediate(spire.GetComponent<Collider>());
            spire.GetComponent<Renderer>().sharedMaterial = matDarkMetal;
        }

        AddPartCube(bObj.transform, "Platibanda_Superior", new Vector3(0f, 19.3f, 0f), new Vector3(30.2f, 1.20f, 30.2f), matWhiteTrim);
    }

    /// <summary>
    /// Mobiliário Urbano, Muretas do Cais do Apolo em X (Imagem 5), Ponte Buarque de Macedo com Balaústres Cyan (Imagem 4),
    /// Parada de Ônibus Grande Recife (Imagem 8), Semáforos e Faixas de Pedestre (Imagem 3).
    /// </summary>
    private static void BuildUrbanFurnitureAndWaterfront(Transform parent, Shader stdShader)
    {
        GameObject urbanRoot = new GameObject("04_Mobiliario_Urbano_Muretas_Pontes_E_Sinalizacao");
        urbanRoot.transform.SetParent(parent, false);

        Texture2D muretaXTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_CaisDoApolo_Mureta_X_Pattern.png");
        Texture2D bridgeBalustradeTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Ponte_Balaustres_CyanWhite.png");
        Texture2D busSignTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_GrandeRecife_BusSign.png");

        Material matMuretaX = CreateSavedMaterial("Mat_CaisDoApolo_Mureta_X", stdShader, Color.white, muretaXTex, 0.35f);
        if (matMuretaX.mainTexture != null) matMuretaX.mainTextureScale = new Vector2(12.0f, 1.0f);

        Material matBridgeBal = CreateSavedMaterial("Mat_Ponte_Balaustres_Cyan", stdShader, Color.white, bridgeBalustradeTex, 0.35f);
        if (matBridgeBal.mainTexture != null) matBridgeBal.mainTextureScale = new Vector2(16.0f, 1.0f);

        Material matCyanRail = CreateSavedMaterial("Mat_Mureta_CyanRail", stdShader, new Color(0.0f, 0.55f, 0.68f), null, 0.40f);
        Material matAsphalt = CreateSavedMaterial("Mat_Via_Asfalto_Recife", stdShader, new Color(0.18f, 0.19f, 0.22f), null, 0.22f);
        Material matBridgeSidewalk = CreateSavedMaterial("Mat_Ponte_Calcada_Bege", stdShader, new Color(0.85f, 0.82f, 0.74f), null, 0.18f);
        Material matRedSidewalk = CreateSavedMaterial("Mat_Cais_Calcada_Vermelha", stdShader, new Color(0.65f, 0.32f, 0.24f), null, 0.20f);
        Material matBusSign = CreateSavedMaterial("Mat_GrandeRecife_BusSign", stdShader, Color.white, busSignTex, 0.30f);
        Material matBusGreen = CreateSavedMaterial("Mat_GrandeRecife_Green", stdShader, new Color(0.10f, 0.37f, 0.18f), null, 0.30f);
        Material matBusGlass = CreateSavedMaterial("Mat_GrandeRecife_Glass", stdShader, new Color(0.35f, 0.55f, 0.65f, 0.60f), null, 0.85f);
        Material matDarkMetal = CreateSavedMaterial("Mat_Semaforo_MetalPreto", stdShader, new Color(0.15f, 0.15f, 0.16f), null, 0.65f);
        Material matYellowSignal = CreateSavedMaterial("Mat_Semaforo_Amarelo", stdShader, new Color(0.95f, 0.80f, 0.12f), null, 0.45f);
        Material matLightRed = CreateSavedMaterial("Mat_Sinal_Vermelho", stdShader, new Color(0.90f, 0.15f, 0.12f), null, 0.75f);
        Material matLightYellow = CreateSavedMaterial("Mat_Sinal_Amarelo", stdShader, new Color(0.95f, 0.85f, 0.15f), null, 0.75f);
        Material matLightGreen = CreateSavedMaterial("Mat_Sinal_Verde", stdShader, new Color(0.15f, 0.85f, 0.35f), null, 0.75f);
        Material matZebraWhite = CreateSavedMaterial("Mat_Faixa_Pedestre_Branca", stdShader, new Color(0.95f, 0.95f, 0.95f), null, 0.18f);

        // =========================================================================
        // 1. MARGEM DO RIO CAPIBARIBE NO CAIS DO APOLO (TRECHO NORTE + TRECHO SUL)
        // Sequência exata: Rua -> Calçada Vermelha -> Mureta em X (Ciano) -> Arbustos Grandes do Mangue -> Rio!
        // =========================================================================
        Material matMangueDark = CreateSavedMaterial("Mat_Mangue_Capibaribe_Escuro", stdShader, new Color(0.11f, 0.30f, 0.12f), null, 0.12f);
        Material matMangueMid = CreateSavedMaterial("Mat_Mangue_Capibaribe_Medio", stdShader, new Color(0.16f, 0.38f, 0.15f), null, 0.14f);
        matMangueDark.enableInstancing = true;
        matMangueMid.enableInstancing = true;

        // Trecho NORTE (recuado 100% fora da pista de asfalto — encostado na margem do rio!)
        BuildCaisWaterfrontSegment(
            urbanRoot.transform,
            "CaisDoApolo_Margem_Norte_Calcada_Mureta_Mangue",
            new Vector3(-306.5f, 0.15f, 99.0f),
            new Vector3(-226.5f, 0.15f, 331.0f),
            matRedSidewalk, matMuretaX, matCyanRail, matMangueDark, matMangueMid, 101);

        // Trecho SUL (cabeceira da Ponte Maurício de Nassau -> abaixo da Ponte Buarque, fora da pista!)
        BuildCaisWaterfrontSegment(
            urbanRoot.transform,
            "CaisDoApolo_Margem_Sul_Calcada_Mureta_Mangue",
            new Vector3(-373.0f, 0.15f, -52.0f),
            new Vector3(-315.5f, 0.15f,  76.5f),
            matRedSidewalk, matMuretaX, matCyanRail, matMangueDark, matMangueMid, 202);

        // CONEXÕES CURVADAS DAS MURETAS (Balaustrada da Ponte Buarque <-> Mureta em X da Margem do Rio — Ponto 1 e Sul!)
        BuildCurvedWallJunction(
            urbanRoot.transform, "Conexao_Curvada_Mureta_Norte_Ponto1",
            new Vector3(-306.0f, 0.15f, 94.6f), // Final da balaustrada Norte da Ponte
            new Vector3(-309.2f, 0.15f, 96.4f), // Ponto de controle da curva suave
            new Vector3(-308.6f, 0.15f, 99.5f), // Início da mureta em X Norte do Cais do Apolo
            matMuretaX, matCyanRail, matRedSidewalk);

        BuildCurvedWallJunction(
            urbanRoot.transform, "Conexao_Curvada_Mureta_Sul",
            new Vector3(-310.2f, 0.15f, 80.5f), // Final da balaustrada Sul da Ponte
            new Vector3(-314.5f, 0.15f, 79.2f), // Ponto de controle da curva suave
            new Vector3(-317.6f, 0.15f, 76.5f), // Topo da mureta em X Sul do Cais do Apolo
            matMuretaX, matCyanRail, matRedSidewalk);

        // Asfalto contínuo do cruzamento conectando Ponte Buarque + Cais do Apolo Norte + Cais do Apolo Sul + Av. Rio Branco
        AddPartCube(urbanRoot.transform, "Cruzamento_Asfalto_Conector_Buarque_Apolo",
            new Vector3(-301.0f, 0.16f, 85.0f), new Vector3(24.0f, 0.12f, 24.0f), matAsphalt);

        // =========================================================================
        // 2. PONTE BUARQUE DE MACEDO (1890) — ALINHAMENTO 100% EXATO AO TRAÇADO REAL DO OSM!
        // =========================================================================
        Vector3 bStart = new Vector3(-307.82f, 0.22f, 87.60f);
        Vector3 bEnd = new Vector3(-581.74f, 0.22f, 167.75f);
        Vector3 bCenter = (bStart + bEnd) * 0.5f;
        float bLen = Vector3.Distance(bStart, bEnd);
        Quaternion bRot = Quaternion.LookRotation(bEnd - bStart, Vector3.up);

        GameObject pBuarque = new GameObject("Ponte_Buarque_De_Macedo_1890_Fiel");
        pBuarque.transform.SetParent(urbanRoot.transform, false);
        pBuarque.transform.position = bCenter;
        pBuarque.transform.rotation = bRot;

        // Pista de asfalto nivelada
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Pista_Asfalto", new Vector3(0f, 0f, 0f), new Vector3(10.0f, 0.20f, bLen), matAsphalt);
        // Calçadas de pedestre em lajota bege nas duas laterais
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Calcada_Esq", new Vector3(-6.2f, 0.08f, 0f), new Vector3(2.4f, 0.25f, bLen), matBridgeSidewalk);
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Calcada_Dir", new Vector3(6.2f, 0.08f, 0f), new Vector3(2.4f, 0.25f, bLen), matBridgeSidewalk);

        // Balaustradas brancas e corrimão cyan (Imagem 4)
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Balaustrada_Esq", new Vector3(-7.3f, 0.65f, 0f), new Vector3(0.32f, 1.15f, bLen), matBridgeBal);
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Balaustrada_Dir", new Vector3(7.3f, 0.65f, 0f), new Vector3(0.32f, 1.15f, bLen), matBridgeBal);
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Corrimao_Cyan_Esq", new Vector3(-7.3f, 1.25f, 0f), new Vector3(0.42f, 0.12f, bLen), matCyanRail);
        AddPartCube(pBuarque.transform, "Ponte_Buarque_Corrimao_Cyan_Dir", new Vector3(7.3f, 1.25f, 0f), new Vector3(0.42f, 0.12f, bLen), matCyanRail);

        // =========================================================================
        // 3. PARADA DE ÔNIBUS OFICIAL GRANDE RECIFE (Cais do Apolo, 183 — Imagem 8)
        // =========================================================================
        Vector3 busPos = new Vector3(-312.0f, 0.15f, 135.0f);
        GameObject busShelter = new GameObject("Parada_De_Onibus_GrandeRecife_CaisDoApolo_183");
        busShelter.transform.SetParent(urbanRoot.transform, false);
        busShelter.transform.position = busPos;
        busShelter.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        AddPartCube(busShelter.transform, "Abrigo_Teto_Curvo_Verde", new Vector3(0f, 2.55f, 0.5f), new Vector3(4.2f, 0.10f, 2.2f), matBusGreen);
        AddPartCube(busShelter.transform, "Abrigo_Painel_Vidro", new Vector3(0f, 1.35f, -0.45f), new Vector3(3.8f, 2.2f, 0.06f), matBusGlass);
        AddPartCube(busShelter.transform, "Abrigo_Coluna_1", new Vector3(-1.8f, 1.35f, -0.45f), new Vector3(0.12f, 2.5f, 0.12f), matDarkMetal);
        AddPartCube(busShelter.transform, "Abrigo_Coluna_2", new Vector3(1.8f, 1.35f, -0.45f), new Vector3(0.12f, 2.5f, 0.12f), matDarkMetal);
        AddPartCube(busShelter.transform, "Abrigo_Assento", new Vector3(0f, 0.48f, 0.1f), new Vector3(3.2f, 0.08f, 0.45f), matDarkMetal);
        AddPartCube(busShelter.transform, "Totem_Parada_Onibus_Verde", new Vector3(-2.6f, 1.6f, -0.45f), new Vector3(0.45f, 3.2f, 0.08f), matBusSign);

        // =========================================================================
        // 4. FAIXAS DE PEDESTRES 1, 2 e 3 + 1 SEMÁFORO EM CADA FAIXA (Desenho exato do usuário!)
        // =========================================================================
        // Faixa 1: Entrada Norte (Cais do Apolo Norte -> Cruzamento / Ponte)
        CreateCrosswalkRotated(urbanRoot.transform, "Faixa_Pedestre_1_Norte", new Vector3(-299.0f, 0.24f, 95.5f), 11.0f, 3.6f, 18f, matZebraWhite);
        // Faixa 2: Saída/Entrada Leste (Boulevard Av. Rio Branco)
        CreateCrosswalkRotated(urbanRoot.transform, "Faixa_Pedestre_2_RioBranco", new Vector3(-289.5f, 0.24f, 84.5f), 11.0f, 3.6f, -74f, matZebraWhite);
        // Faixa 3: Entrada Sul (Cais do Apolo Sul / frente Porto Digital)
        CreateCrosswalkRotated(urbanRoot.transform, "Faixa_Pedestre_3_Sul", new Vector3(-302.5f, 0.24f, 73.5f), 11.0f, 3.6f, -20f, matZebraWhite);

        Vector3[] semaforoPositions = new Vector3[] {
            new Vector3(-305.5f, 0.15f, 97.0f), // Semáforo da Faixa 1 (Calçada Norte)
            new Vector3(-288.0f, 0.15f, 91.5f), // Semáforo da Faixa 2 (Esquina Rio Branco / Banco do Brasil)
            new Vector3(-295.0f, 0.15f, 72.0f)  // Semáforo da Faixa 3 (Esquina Sul / Porto Digital)
        };
        float[] semaforoYaws = new float[] { 18f, -74f, 160f };

        for (int sIdx = 0; sIdx < semaforoPositions.Length; sIdx++)
        {
            Vector3 sPos = semaforoPositions[sIdx];
            GameObject sem = new GameObject($"Semaforo_Faixa_{sIdx + 1}");
            sem.transform.SetParent(urbanRoot.transform, false);
            sem.transform.position = sPos;
            sem.transform.rotation = Quaternion.Euler(0f, semaforoYaws[sIdx], 0f);

            AddPartCube(sem.transform, "Poste_Metal", new Vector3(0f, 2.75f, 0f), new Vector3(0.20f, 5.5f, 0.20f), matDarkMetal);
            AddPartCube(sem.transform, "Braco_Horizontal", new Vector3(1.8f, 5.3f, 0f), new Vector3(3.8f, 0.16f, 0.16f), matDarkMetal);
            AddPartCube(sem.transform, "Caixa_Semaforo", new Vector3(3.2f, 4.6f, 0f), new Vector3(0.55f, 1.4f, 0.40f), matYellowSignal);
            AddPartCube(sem.transform, "Foco_Vermelho", new Vector3(3.2f, 5.05f, 0.22f), new Vector3(0.28f, 0.28f, 0.08f), matLightRed);
            AddPartCube(sem.transform, "Foco_Amarelo", new Vector3(3.2f, 4.60f, 0.22f), new Vector3(0.28f, 0.28f, 0.08f), matLightYellow);
            AddPartCube(sem.transform, "Foco_Verde", new Vector3(3.2f, 4.15f, 0.22f), new Vector3(0.28f, 0.28f, 0.08f), matLightGreen);
        }
    }

    private static void CreateCrosswalkRotated(Transform parent, string name, Vector3 center, float width, float length, float yawDeg, Material matWhite)
    {
        GameObject cw = new GameObject(name);
        cw.transform.SetParent(parent, false);
        cw.transform.position = center;
        cw.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

        int stripeCount = Mathf.FloorToInt(width / 0.95f);
        for (int i = 0; i < stripeCount; i++)
        {
            if (i % 2 == 0)
            {
                float xOff = -width * 0.5f + i * 0.95f;
                AddPartCube(cw.transform, $"Faixa_{i}", new Vector3(xOff, 0f, 0f), new Vector3(0.50f, 0.02f, length), matWhite);
            }
        }
    }

    /// <summary>
    /// Conexão curvada suave (Bezier quadrática em 6 segmentos) ligando as muretas da Ponte Buarque
    /// às muretas em X da margem do Rio Capibaribe (Ponto 1 e lado Sul).
    /// </summary>
    private static void BuildCurvedWallJunction(
        Transform parent, string name, Vector3 p0, Vector3 p1, Vector3 p2,
        Material matMuretaX, Material matCyanRail, Material matRedSidewalk)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);

        int segs = 6;
        Vector3 prev = p0;
        for (int i = 1; i <= segs; i++)
        {
            float t = i / (float)segs;
            float u = 1f - t;
            Vector3 curr = u * u * p0 + 2f * u * t * p1 + t * t * p2;

            Vector3 mid = (prev + curr) * 0.5f;
            float segLen = Vector3.Distance(prev, curr) + 0.15f;
            Quaternion segRot = Quaternion.LookRotation((curr - prev).normalized, Vector3.up);

            AddPartCubeRotated(root.transform, $"Curva_Mureta_{i}", mid + Vector3.up * 0.55f, new Vector3(0.36f, 1.10f, segLen), segRot, matMuretaX);
            AddPartCubeRotated(root.transform, $"Curva_Corrimao_{i}", mid + Vector3.up * 1.12f, new Vector3(0.46f, 0.12f, segLen), segRot, matCyanRail);
            AddPartCubeRotated(root.transform, $"Curva_Base_{i}", mid + Vector3.up * 0.06f, new Vector3(0.46f, 0.15f, segLen), segRot, matCyanRail);
            AddPartCubeRotated(root.transform, $"Curva_Calcada_{i}", mid + Vector3.up * 0.03f, new Vector3(2.8f, 0.12f, segLen), segRot, matRedSidewalk);

            prev = curr;
        }
    }

    private static void CreateCrosswalk(Transform parent, Vector3 center, float width, float length, Material matWhite)
    {
        int stripeCount = Mathf.FloorToInt(width / 1.0f);
        for (int i = 0; i < stripeCount; i++)
        {
            if (i % 2 == 0)
            {
                float xOff = -width * 0.5f + i * 1.0f;
                AddPartCube(parent, "Faixa_Pedestre_Zebra", center + new Vector3(xOff, 0f, 0f), new Vector3(0.55f, 0.02f, length), matWhite);
            }
        }
    }

    /// <summary>
    /// Constrói um trecho completo da orla do Rio Capibaribe no Cais do Apolo:
    /// Rua (+X) -> Calçada Vermelha (X=0) -> Mureta em X com Corrimão Ciano (X=-2.1) -> Arbustos Grandes do Mangue (X=-5 a -11) -> Rio!
    /// </summary>
    private static void BuildCaisWaterfrontSegment(
        Transform parent, string segmentName, Vector3 start, Vector3 end,
        Material matRedSidewalk, Material matMuretaX, Material matCyanRail,
        Material matMangueDark, Material matMangueMid, int seed)
    {
        Vector3 center = (start + end) * 0.5f;
        float length = Vector3.Distance(start, end);
        Quaternion rot = Quaternion.LookRotation(end - start, Vector3.up);

        GameObject root = new GameObject(segmentName);
        root.transform.SetParent(parent, false);
        root.transform.position = center;
        root.transform.rotation = rot;

        // 1. Calçada Vermelha (largura 4.2m encostada na rua à direita +X)
        AddPartCube(root.transform, "CaisDoApolo_Calcada_Vermelha", new Vector3(0f, 0.04f, 0f), new Vector3(4.2f, 0.14f, length), matRedSidewalk);

        // 2. Mureta em X com Corrimão e Base Ciano na borda voltada para o Rio (-X = -2.1m)
        AddPartCube(root.transform, "CaisDoApolo_Mureta_Gradil_X", new Vector3(-2.1f, 0.55f, 0f), new Vector3(0.35f, 1.10f, length), matMuretaX);
        AddPartCube(root.transform, "CaisDoApolo_Mureta_Corrimao_Cyan", new Vector3(-2.1f, 1.12f, 0f), new Vector3(0.45f, 0.12f, length), matCyanRail);
        AddPartCube(root.transform, "CaisDoApolo_Mureta_Base_Cyan", new Vector3(-2.1f, 0.06f, 0f), new Vector3(0.45f, 0.15f, length), matCyanRail);

        // 3. Arbustos Grandes e Densos do Mangue (do outro lado da mureta, já na margem do Rio Capibaribe!)
        GameObject mangueRoot = new GameObject("Manguezal_Margem_Rio");
        mangueRoot.transform.SetParent(root.transform, false);
        System.Random rng = new System.Random(seed);

        float halfLen = length * 0.5f;
        int idx = 0;
        for (float z = -halfLen + 3.0f; z <= halfLen - 3.0f; z += 5.2f)
        {
            idx++;
            // Fileira interna de arbustos grandes colada atrás da mureta (X = -4.6 a -6.8)
            float x1 = -4.8f - (float)rng.NextDouble() * 2.0f;
            float w1 = 5.4f + (float)rng.NextDouble() * 3.0f;
            float h1 = 3.2f + (float)rng.NextDouble() * 2.6f;
            float d1 = 5.6f + (float)rng.NextDouble() * 3.2f;
            AddPartSphere(mangueRoot.transform, $"Mangue_Arbusto_A_{idx}", new Vector3(x1, h1 * 0.35f, z), new Vector3(w1, h1, d1), (idx % 2 == 0) ? matMangueDark : matMangueMid);

            // Segunda fileira avançando suavemente sobre a lâmina d'água do rio (X = -8.2 a -11.5)
            if (idx % 2 == 0)
            {
                float x2 = -8.4f - (float)rng.NextDouble() * 3.0f;
                float w2 = 5.0f + (float)rng.NextDouble() * 3.5f;
                float h2 = 2.6f + (float)rng.NextDouble() * 2.2f;
                float d2 = 6.0f + (float)rng.NextDouble() * 3.5f;
                AddPartSphere(mangueRoot.transform, $"Mangue_Arbusto_B_{idx}", new Vector3(x2, h2 * 0.28f, z + 1.8f), new Vector3(w2, h2, d2), matMangueDark);
            }
        }
    }

    /// <summary>
    /// O Parque das Esculturas & A Coluna de Cristal de Francisco Brennand (32m) + Espelho D'Água Estuarino.
    /// </summary>
    private static void BuildBrennandSculptureParkAndWater(Transform parent, Shader stdShader)
    {
        GameObject parkRoot = new GameObject("01_Parque_Das_Esculturas_Francisco_Brennand_E_Aguas");
        parkRoot.transform.SetParent(parent, false);

        Texture2D waterTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Agua_Rio_Albedo.png")
                          ?? AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_EstuaryWater.png");
        Texture2D waterNrm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Agua_Rio_Normal.png");
        Texture2D brennandTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Brennand_TerracottaCeramic.png");
        Texture2D stoneTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Pedra_Pavimento_Recife.png");

        Material matWater = CreateSavedMaterial("Mat_EstuaryWater_Recife", stdShader, Color.white, waterTex, 0.88f);
        matWater.mainTextureScale = new Vector2(45f, 45f);
        if (waterNrm != null && matWater.HasProperty("_BumpMap"))
        {
            matWater.SetTexture("_BumpMap", waterNrm);
            matWater.SetTextureScale("_BumpMap", new Vector2(60f, 60f));
            matWater.SetFloat("_BumpScale", 0.85f);
            matWater.EnableKeyword("_NORMALMAP");
        }
        if (matWater.HasProperty("_Metallic")) matWater.SetFloat("_Metallic", 0.18f);

        Material matReefStone = CreateSavedMaterial("Mat_Arrecife_Natural_Arenito", stdShader, new Color(0.42f, 0.38f, 0.32f), stoneTex, 0.15f);
        matReefStone.mainTextureScale = new Vector2(10f, 50f);

        Material matBrennandCeramic = CreateSavedMaterial("Mat_Brennand_Ceramica_Coluna", stdShader, Color.white, brennandTex, 0.38f);
        matBrennandCeramic.mainTextureScale = new Vector2(2f, 8f);

        Material matBrennandBronze = CreateSavedMaterial("Mat_Brennand_Bronze_Puro", stdShader, new Color(0.48f, 0.38f, 0.24f), null, 0.65f);
        Material matPierWood = CreateSavedMaterial("Mat_Brennand_Pier_Madeira", stdShader, new Color(0.35f, 0.25f, 0.16f), null, 0.20f);

        // 1. ESPELHO D'ÁGUA ESTUARINO (unificado em Y=-0.215m sem MeshCollider sólido + animação de marolas!)
        GameObject water = GameObject.CreatePrimitive(PrimitiveType.Plane);
        water.name = "Superficie_Aguas_Bacia_Porto_Capibaribe";
        water.transform.SetParent(parkRoot.transform, false);
        water.transform.position = new Vector3(80f, -0.215f, -80f);
        water.transform.localScale = new Vector3(120f, 1f, 120f);
        UnityEngine.Object.DestroyImmediate(water.GetComponent<Collider>());
        water.GetComponent<Renderer>().sharedMaterial = matWater;
        water.AddComponent<RecifeWaterAnimation>();

        // 2. MOLHE DE ARRECIFES NATURAIS (750m) — ALINHADO 100% EM UMA LINHA SÓ SOBRE O DIQUE DO RECIFE (Ângulo real +23.2°!)
        Vector3 diqueCenter = new Vector3(238.0f, 1.10f, -32.0f);
        Quaternion diqueRot = Quaternion.Euler(0f, 23.2f, 0f);
        Vector3 diqueFwd = diqueRot * Vector3.forward; // Direção exata do Dique (Sul -> Norte)
        Vector3 diqueRight = diqueRot * Vector3.right; // Direção Leste (Oceano) / -Right = Oeste (Marco Zero)

        GameObject reef = GameObject.CreatePrimitive(PrimitiveType.Cube);
        reef.name = "Molhe_Arrecifes_Naturais_Arenito";
        reef.transform.SetParent(parkRoot.transform, false);
        reef.transform.position = diqueCenter;
        reef.transform.rotation = diqueRot;
        reef.transform.localScale = new Vector3(22.0f, 2.20f, 750.0f);
        reef.GetComponent<Renderer>().sharedMaterial = matReefStone;

        // 3. A MONUMENTAL COLUNA DE CRISTAL DE FRANCISCO BRENNAND (32.0 METROS — ESCULPIDA NO BLENDER 5.3!)
        // Posicionada exatamente no círculo marcado pelo usuário sobre a linha única do Dique, em frente ao Marco Zero!
        Vector3 towerPos = new Vector3(259.0f, 2.2f, 15.0f);
        GameObject towerRoot = new GameObject("Coluna_De_Cristal_Francisco_Brennand_32m");
        towerRoot.transform.SetParent(parkRoot.transform, false);
        towerRoot.transform.position = towerPos;
        towerRoot.transform.rotation = diqueRot;

        string brennandObjPath = "Assets/Recife3D/Props/Torre_De_Cristal_Brennand_32m.obj";
        AssetDatabase.ImportAsset(brennandObjPath, ImportAssetOptions.ForceUpdate);
        string pedTexPath = $"{GEN_DIR}/Tex_Brennand_Pedestal_Tiles.png";
        string fusteTexPath = $"{GEN_DIR}/Tex_Brennand_Fuste_AzulTiles.png";
        AssetDatabase.ImportAsset(pedTexPath, ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(fusteTexPath, ImportAssetOptions.ForceUpdate);

        Texture2D texPedTiles = AssetDatabase.LoadAssetAtPath<Texture2D>(pedTexPath);
        Texture2D texFusteTiles = AssetDatabase.LoadAssetAtPath<Texture2D>(fusteTexPath);

        Material matPedestalTiles = CreateSavedMaterial("Mat_Brennand_Pedestal_Ceramica", stdShader, Color.white, texPedTiles, 0.28f);
        Material matPortaGrade = CreateSavedMaterial("Mat_Brennand_Porta_Grade", stdShader, new Color(0.16f, 0.17f, 0.19f), null, 0.50f);
        Material matFusteAzul = CreateSavedMaterial("Mat_Brennand_Fuste_AzulPetroleo", stdShader, Color.white, texFusteTiles, 0.78f);
        Material matRamos = CreateSavedMaterial("Mat_Brennand_Ramos_CinzaVerde", stdShader, new Color(0.64f, 0.70f, 0.66f), null, 0.35f);
        Material matSerpentes = CreateSavedMaterial("Mat_Brennand_Serpentes_Bronze", stdShader, new Color(0.18f, 0.28f, 0.27f), null, 0.58f);
        Material matCoroaFloral = CreateSavedMaterial("Mat_Brennand_Coroa_Floral_Bronze", stdShader, new Color(0.56f, 0.60f, 0.56f), null, 0.55f);

        GameObject brennandPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(brennandObjPath);
        if (brennandPrefab != null)
        {
            GameObject inst = UnityEngine.Object.Instantiate(brennandPrefab, towerRoot.transform);
            inst.name = "Torre_De_Cristal_Brennand_32m_Escultura";
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;

            foreach (var r in inst.GetComponentsInChildren<MeshRenderer>())
            {
                var origMats = r.sharedMaterials;
                Material[] mapped = new Material[origMats.Length];
                for (int mi = 0; mi < origMats.Length; mi++)
                {
                    string mn = (origMats[mi] != null ? origMats[mi].name : r.gameObject.name);
                    if (mn.Contains("Pedestal")) mapped[mi] = matPedestalTiles;
                    else if (mn.Contains("Porta")) mapped[mi] = matPortaGrade;
                    else if (mn.Contains("Fuste")) mapped[mi] = matFusteAzul;
                    else if (mn.Contains("Ramos")) mapped[mi] = matRamos;
                    else if (mn.Contains("Serpentes")) mapped[mi] = matSerpentes;
                    else if (mn.Contains("Coroa")) mapped[mi] = matCoroaFloral;
                    else mapped[mi] = matRamos;
                }
                r.sharedMaterials = mapped;
            }
            // Colisor sólido no pedestal e fuste
            var col = towerRoot.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 16f, 0f);
            col.size = new Vector3(6.8f, 32f, 6.8f);
        }
        else
        {
            GameObject fallbackShaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fallbackShaft.transform.SetParent(towerRoot.transform, false);
            fallbackShaft.transform.localPosition = new Vector3(0f, 16f, 0f);
            fallbackShaft.transform.localScale = new Vector3(3.4f, 16f, 3.4f);
            fallbackShaft.GetComponent<Renderer>().sharedMaterial = matFusteAzul;
        }

        // 4. A SERPENTE MARINHA DE BRONZE (24 metros — alinhada sobre a linha única do Dique!)
        GameObject snakeRoot = new GameObject("Serpente_Marinha_Bronze_Brennand");
        snakeRoot.transform.SetParent(parkRoot.transform, false);
        snakeRoot.transform.position = towerPos + diqueFwd * 28.0f;
        snakeRoot.transform.rotation = diqueRot;
        for (int s = 0; s < 12; s++)
        {
            float sz = s * 2.0f;
            float sx = Mathf.Sin(s * 0.7f) * 1.8f;
            GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            seg.name = $"Segmento_Serpente_{s + 1}";
            seg.transform.SetParent(snakeRoot.transform, false);
            seg.transform.localPosition = new Vector3(sx, 0.45f, sz);
            seg.transform.localScale = new Vector3(1.2f, 0.9f, 1.8f);
            UnityEngine.Object.DestroyImmediate(seg.GetComponent<Collider>());
            seg.GetComponent<Renderer>().sharedMaterial = matBrennandBronze;
        }

        // 5. TOTENS E PELICANOS DE BRONZE (alinhados ao longo da linha única do Parque das Esculturas!)
        float[] totemOffsets = new float[] { -140f, -95f, -50f, 65f, 115f, 165f };
        for (int t = 0; t < totemOffsets.Length; t++)
        {
            GameObject totem = new GameObject($"Totem_Mitico_Brennand_{t + 1}");
            totem.transform.SetParent(parkRoot.transform, false);
            totem.transform.position = towerPos + diqueFwd * totemOffsets[t];
            totem.transform.rotation = diqueRot;

            GameObject tBase = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tBase.transform.SetParent(totem.transform, false);
            tBase.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            tBase.transform.localScale = new Vector3(1.6f, 2.0f, 1.6f);
            tBase.GetComponent<Renderer>().sharedMaterial = matBrennandCeramic;

            GameObject tFigure = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tFigure.transform.SetParent(totem.transform, false);
            tFigure.transform.localPosition = new Vector3(0f, 2.8f, 0f);
            tFigure.transform.localScale = new Vector3(0.9f, 1.6f, 0.9f);
            tFigure.GetComponent<Renderer>().sharedMaterial = matBrennandBronze;
        }

        // 6. PÍER DE ATRACAÇÃO DE MADEIRA (voltado para o Marco Zero, encostado na face Oeste do Dique)
        GameObject pier = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pier.name = "Pier_Atracacao_Balsa_Parque";
        pier.transform.SetParent(parkRoot.transform, false);
        pier.transform.position = towerPos - diqueFwd * 22.0f - diqueRight * 13.5f + Vector3.down * 1.75f;
        pier.transform.rotation = diqueRot;
        pier.transform.localScale = new Vector3(16.0f, 0.45f, 6.0f);
        pier.GetComponent<Renderer>().sharedMaterial = matPierWood;
    }

    /// <summary>
    /// As Quatro Pontes Históricas da Ilha do Recife (Maurício de Nassau, Buarque de Macedo, Giratória e Limoeiro).
    /// </summary>
    private static void BuildFourHistoricBridges(Transform parent, Shader stdShader)
    {
        GameObject bridgesRoot = new GameObject("02_As_Quatro_Pontes_Historicas_Do_Recife");
        bridgesRoot.transform.SetParent(parent, false);

        Material matConcreteBridge = CreateSavedMaterial("Mat_Ponte_Concreto_Recife", stdShader, new Color(0.82f, 0.81f, 0.78f), null, 0.16f);
        Material matAsphaltBridge = CreateSavedMaterial("Mat_Ponte_Asfalto", stdShader, new Color(0.18f, 0.18f, 0.20f), null, 0.25f);
        Material matIronRailing = CreateSavedMaterial("Mat_Ponte_GuardaCorpo_Ferro", stdShader, new Color(0.15f, 0.16f, 0.18f), null, 0.65f);
        Material matBronzeStatue = CreateSavedMaterial("Mat_Ponte_Estatua_Bronze", stdShader, new Color(0.42f, 0.35f, 0.25f), null, 0.60f);
        Material matLampGlass = CreateSavedMaterial("Mat_Ponte_Poste_Vidro", stdShader, new Color(1.0f, 0.96f, 0.75f), null, 0.90f);

        // 1. PONTE MAURÍCIO DE NASSAU (1644 / 1917 — 180 metros)
        Vector3 nassauStart = new Vector3(-130f, 2.8f, -55f);
        Vector3 nassauEnd = new Vector3(-285f, 2.8f, -135f);
        Vector3 nassauCenter = (nassauStart + nassauEnd) * 0.5f;
        float nassauLength = Vector3.Distance(nassauStart, nassauEnd);
        Quaternion nassauRot = Quaternion.LookRotation(nassauEnd - nassauStart, Vector3.up);

        GameObject pNassau = new GameObject("Ponte_Mauricio_De_Nassau_1644_1917");
        pNassau.transform.SetParent(bridgesRoot.transform, false);
        pNassau.transform.position = nassauCenter;
        pNassau.transform.rotation = nassauRot;

        AddPartCube(pNassau.transform, "Tabuleiro_Ponte_Nassau", new Vector3(0f, 0f, 0f), new Vector3(15.0f, 1.4f, nassauLength), matAsphaltBridge);
        AddPartCube(pNassau.transform, "GuardaCorpo_Nassau_Esq", new Vector3(-7.2f, 1.1f, 0f), new Vector3(0.35f, 1.1f, nassauLength), matIronRailing);
        AddPartCube(pNassau.transform, "GuardaCorpo_Nassau_Dir", new Vector3(7.2f, 1.1f, 0f), new Vector3(0.35f, 1.1f, nassauLength), matIronRailing);

        for (int pi = -2; pi <= 2; pi++)
        {
            if (pi == 0) continue;
            float pz = pi * (nassauLength * 0.22f);
            AddPartCube(pNassau.transform, $"Pilar_Nassau_{pi}", new Vector3(0f, -2.4f, pz), new Vector3(16.5f, 4.8f, 5.5f), matConcreteBridge);
        }

        int lampCount = Mathf.FloorToInt(nassauLength / 22f);
        for (int l = 0; l <= lampCount; l++)
        {
            float lz = -nassauLength * 0.5f + l * 22f;
            CreateBelleEpoqueLamp(pNassau.transform, new Vector3(-7.2f, 1.1f, lz), matIronRailing, matLampGlass);
            CreateBelleEpoqueLamp(pNassau.transform, new Vector3(7.2f, 1.1f, lz), matIronRailing, matLampGlass);
        }

        Vector3[] statueOffsets = new Vector3[] {
            new Vector3(-8.5f, 1.4f, -nassauLength * 0.48f),
            new Vector3( 8.5f, 1.4f, -nassauLength * 0.48f),
            new Vector3(-8.5f, 1.4f,  nassauLength * 0.48f),
            new Vector3( 8.5f, 1.4f,  nassauLength * 0.48f)
        };
        string[] statueNames = new string[] { "Estatua_O_Comercio", "Estatua_A_Navegacao", "Estatua_A_Justica", "Estatua_A_Agricultura" };
        for (int st = 0; st < statueOffsets.Length; st++)
        {
            GameObject statueObj = new GameObject(statueNames[st]);
            statueObj.transform.SetParent(pNassau.transform, false);
            statueObj.transform.localPosition = statueOffsets[st];

            GameObject sPed = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sPed.transform.SetParent(statueObj.transform, false);
            sPed.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            sPed.transform.localScale = new Vector3(2.0f, 2.4f, 2.0f);
            sPed.GetComponent<Renderer>().sharedMaterial = matConcreteBridge;

            GameObject sFigure = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            sFigure.transform.SetParent(statueObj.transform, false);
            sFigure.transform.localPosition = new Vector3(0f, 3.4f, 0f);
            sFigure.transform.localScale = new Vector3(0.95f, 2.0f, 0.95f);
            sFigure.GetComponent<Renderer>().sharedMaterial = matBronzeStatue;
        }

        // 2. PONTE BUARQUE DE MACEDO (1890 — 285 metros)
        Vector3 buarqueStart = new Vector3(-275f, 2.8f, 65f);
        Vector3 buarqueEnd = new Vector3(-460f, 2.8f, 160f);
        Vector3 buarqueCenter = (buarqueStart + buarqueEnd) * 0.5f;
        float buarqueLength = Vector3.Distance(buarqueStart, buarqueEnd);
        Quaternion buarqueRot = Quaternion.LookRotation(buarqueEnd - buarqueStart, Vector3.up);

        GameObject pBuarque = new GameObject("Ponte_Buarque_De_Macedo_1890");
        pBuarque.transform.SetParent(bridgesRoot.transform, false);
        pBuarque.transform.position = buarqueCenter;
        pBuarque.transform.rotation = buarqueRot;

        AddPartCube(pBuarque.transform, "Tabuleiro_Buarque", new Vector3(0f, 0f, 0f), new Vector3(14.5f, 1.4f, buarqueLength), matAsphaltBridge);
        AddPartCube(pBuarque.transform, "Balaustrada_Buarque_Esq", new Vector3(-6.9f, 1.05f, 0f), new Vector3(0.45f, 1.05f, buarqueLength), matConcreteBridge);
        AddPartCube(pBuarque.transform, "Balaustrada_Buarque_Dir", new Vector3(6.9f, 1.05f, 0f), new Vector3(0.45f, 1.05f, buarqueLength), matConcreteBridge);

        int bLampCount = Mathf.FloorToInt(buarqueLength / 22f);
        for (int l = 0; l <= bLampCount; l++)
        {
            float lz = -buarqueLength * 0.5f + l * 22f;
            CreateBelleEpoqueLamp(pBuarque.transform, new Vector3(-6.9f, 1.05f, lz), matIronRailing, matLampGlass);
            CreateBelleEpoqueLamp(pBuarque.transform, new Vector3(6.9f, 1.05f, lz), matIronRailing, matLampGlass);

            if (l > 0 && l < bLampCount && (l % 2 == 0))
            {
                AddPartCube(pBuarque.transform, $"Pilar_Ingles_Esq_{l}", new Vector3(-5.5f, -2.5f, lz), new Vector3(1.4f, 5.0f, 1.4f), matIronRailing);
                AddPartCube(pBuarque.transform, $"Pilar_Ingles_Dir_{l}", new Vector3(5.5f, -2.5f, lz), new Vector3(1.4f, 5.0f, 1.4f), matIronRailing);
            }
        }

        // 3. PONTE GIRATÓRIA (1971 — 205 metros)
        Vector3 giratStart = new Vector3(-80f, 2.5f, -230f);
        Vector3 giratEnd = new Vector3(-180f, 2.5f, -350f);
        Vector3 giratCenter = (giratStart + giratEnd) * 0.5f;
        float giratLength = Vector3.Distance(giratStart, giratEnd);
        Quaternion giratRot = Quaternion.LookRotation(giratEnd - giratStart, Vector3.up);

        GameObject pGirat = new GameObject("Ponte_Giratoria_1971");
        pGirat.transform.SetParent(bridgesRoot.transform, false);
        pGirat.transform.position = giratCenter;
        pGirat.transform.rotation = giratRot;

        AddPartCube(pGirat.transform, "Tabuleiro_Giratoria", new Vector3(0f, 0f, 0f), new Vector3(18.0f, 1.6f, giratLength), matAsphaltBridge);
        AddPartCube(pGirat.transform, "Mureta_NewJersey_Esq", new Vector3(-8.6f, 1.1f, 0f), new Vector3(0.55f, 1.1f, giratLength), matConcreteBridge);
        AddPartCube(pGirat.transform, "Mureta_NewJersey_Dir", new Vector3(8.6f, 1.1f, 0f), new Vector3(0.55f, 1.1f, giratLength), matConcreteBridge);

        // 4. PONTE DO LIMOEIRO (230 metros)
        Vector3 limStart = new Vector3(-150f, 2.5f, 380f);
        Vector3 limEnd = new Vector3(-320f, 2.5f, 510f);
        Vector3 limCenter = (limStart + limEnd) * 0.5f;
        float limLength = Vector3.Distance(limStart, limEnd);
        Quaternion limRot = Quaternion.LookRotation(limEnd - limStart, Vector3.up);

        GameObject pLim = new GameObject("Ponte_Do_Limoeiro");
        pLim.transform.SetParent(bridgesRoot.transform, false);
        pLim.transform.position = limCenter;
        pLim.transform.rotation = limRot;

        AddPartCube(pLim.transform, "Tabuleiro_Limoeiro", new Vector3(0f, 0f, 0f), new Vector3(15.0f, 1.5f, limLength), matAsphaltBridge);
        AddPartCube(pLim.transform, "GuardaCorpo_Limoeiro_Esq", new Vector3(-7.2f, 1.05f, 0f), new Vector3(0.45f, 1.05f, limLength), matConcreteBridge);
        AddPartCube(pLim.transform, "GuardaCorpo_Limoeiro_Dir", new Vector3(7.2f, 1.05f, 0f), new Vector3(0.45f, 1.05f, limLength), matConcreteBridge);
    }

    private static void CreateBelleEpoqueLamp(Transform parent, Vector3 localPos, Material metalMat, Material glassMat)
    {
        GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        post.name = "Poste_BelleEpoque";
        post.transform.SetParent(parent, false);
        post.transform.localPosition = localPos + Vector3.up * 1.8f;
        post.transform.localScale = new Vector3(0.18f, 1.8f, 0.18f);
        UnityEngine.Object.DestroyImmediate(post.GetComponent<Collider>());
        post.GetComponent<Renderer>().sharedMaterial = metalMat;

        GameObject globe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        globe.name = "Globo_Luminoso";
        globe.transform.SetParent(post.transform, false);
        globe.transform.localPosition = new Vector3(0f, 1.15f, 0f);
        globe.transform.localScale = new Vector3(2.4f, 0.24f, 2.4f);
        UnityEngine.Object.DestroyImmediate(globe.GetComponent<Collider>());
        globe.GetComponent<Renderer>().sharedMaterial = glassMat;
    }

    /// <summary>
    /// Mobiliário Urbano, Paradas de Ônibus Grande Recife e Hubs de Tecnologia do Porto Digital.
    /// </summary>
    private static void BuildStreetFurnitureAndTechHubs(Transform parent, Shader stdShader)
    {
        GameObject furnRoot = new GameObject("03_Mobiliario_Urbano_Paradas_E_PortoDigital");
        furnRoot.transform.SetParent(parent, false);

        Material matInox = CreateSavedMaterial("Mat_Abrigo_Inox", stdShader, new Color(0.85f, 0.86f, 0.88f), null, 0.70f);
        Material matGlass = CreateSavedMaterial("Mat_Abrigo_Vidro", stdShader, new Color(0.35f, 0.55f, 0.60f, 0.55f), null, 0.85f);
        Material matSignBlue = CreateSavedMaterial("Mat_Parada_Azul_GrandeRecife", stdShader, new Color(0.10f, 0.35f, 0.75f), null, 0.30f);
        Material matTechOrange = CreateSavedMaterial("Mat_PortoDigital_Laranja", stdShader, new Color(0.95f, 0.45f, 0.12f), null, 0.35f);

        Vector3[] busStops = new Vector3[] {
            new Vector3(-285f, 0.2f, 25f),
            new Vector3(-315f, 0.2f, -15f),
            new Vector3(-120f, 0.2f, -180f),
            new Vector3(-160f, 0.2f, -290f)
        };

        for (int i = 0; i < busStops.Length; i++)
        {
            GameObject shelter = new GameObject($"Abrigo_Onibus_GrandeRecife_{i + 1}");
            shelter.transform.SetParent(furnRoot.transform, false);
            shelter.transform.position = busStops[i];

            AddPartCube(shelter.transform, "Coluna_Inox_1", new Vector3(-1.8f, 1.3f, 0f), new Vector3(0.15f, 2.6f, 0.15f), matInox);
            AddPartCube(shelter.transform, "Coluna_Inox_2", new Vector3( 1.8f, 1.3f, 0f), new Vector3(0.15f, 2.6f, 0.15f), matInox);
            AddPartCube(shelter.transform, "Teto_Abrigo_Vidro", new Vector3(0f, 2.65f, 0.6f), new Vector3(4.2f, 0.08f, 2.2f), matGlass);
            AddPartCube(shelter.transform, "Painel_Traseiro_Vidro", new Vector3(0f, 1.3f, -0.05f), new Vector3(3.8f, 2.2f, 0.05f), matGlass);
            AddPartCube(shelter.transform, "Assento_Passageiros", new Vector3(0f, 0.48f, 0.35f), new Vector3(3.2f, 0.06f, 0.45f), matInox);
            AddPartCube(shelter.transform, "Placa_Parada_Azul", new Vector3(2.3f, 2.4f, 0f), new Vector3(0.65f, 0.65f, 0.06f), matSignBlue);
        }

        Vector3[] techTotems = new Vector3[] {
            new Vector3(-4f, 0.2f, 32f),
            new Vector3(-65f, 0.2f, 85f),
            new Vector3(-302f, 0.2f, 3f)
        };

        for (int t = 0; t < techTotems.Length; t++)
        {
            GameObject totem = new GameObject($"Totem_Porto_Digital_{t + 1}");
            totem.transform.SetParent(furnRoot.transform, false);
            totem.transform.position = techTotems[t];

            AddPartCube(totem.transform, "Totem_Pilar_Preto", new Vector3(0f, 1.5f, 0f), new Vector3(0.65f, 3.0f, 0.22f), matInox);
            AddPartCube(totem.transform, "Placa_Logo_PortoDigital", new Vector3(0f, 2.65f, -0.12f), new Vector3(0.55f, 0.55f, 0.04f), matTechOrange);
        }
    }

    /// <summary>
    /// Renderiza 9 câmeras de verificação diretamente do motor 3D do Unity 6 para confirmar a fidelidade 1:1.
    /// </summary>
    private static void RenderVerificationViews(Camera cam)
    {
        if (cam == null) return;
        string artifactDir = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d";
        if (!Directory.Exists(artifactDir)) return;

        Transform p = cam.transform.parent != null ? cam.transform.parent : cam.transform;
        Vector3 origPos = p.position;
        Quaternion origRot = p.rotation;
        Vector3 origCamLocalPos = cam.transform.localPosition;
        Quaternion origCamLocalRot = cam.transform.localRotation;

        // 1. Ângulo EXATO da Imagem 2 na Praça Rio Branco (Marco Zero -> Mostra que o prédio branco cilíndrico foi desfeito e a vista está limpa!)
        CaptureCameraToPng(cam, new Vector3(18f, 2.8f, -8f), Quaternion.Euler(6f, -42f, 0f),
            $"{artifactDir}/unity_render_1_marco_zero_streetview.png");

        // 2. Entrada do Boulevard da Av. Rio Branco em escala humana (1.85m) entre Associação Comercial (esq) e Caixa Cultural (dir)
        CaptureCameraToPng(cam, new Vector3(-25f, 1.85f, 39f), Quaternion.Euler(-5f, -55f, 0f),
            $"{artifactDir}/unity_render_2_av_rio_branco.png");

        // 3. Rua do Bom Jesus em escala humana (1.85m) olhando para os Sobrados Coloniais Coloridos e Sinagoga Kahal Zur Israel
        CaptureCameraToPng(cam, new Vector3(-47f, 1.85f, 70f), Quaternion.Euler(-6f, 26f, 0f),
            $"{artifactDir}/unity_render_3_rua_bom_jesus.png");

        // 4. Vista Aérea Isométrica da Ilha do Recife 3D no Unity 6
        CaptureCameraToPng(cam, new Vector3(160f, 165f, -150f), Quaternion.Euler(32f, -42f, 0f),
            $"{artifactDir}/unity_render_4_ilha_overview.png");

        float origFov = cam.fieldOfView;
        cam.fieldOfView = 76f;

        // 5. Edifício Sede do Porto Digital / Antigo BANDEPE visto de 183 Cais do Apolo (Ângulo exato da Foto 1 e do print do usuário no Unity!)
        CaptureCameraToPng(cam, new Vector3(-304.6f, 2.2f, 70.0f), Quaternion.Euler(-24f, 171f, 0f),
            $"{artifactDir}/unity_render_5_porto_digital_norte_183.png");

        // 6. Edifício Sede do Porto Digital / Antigo BANDEPE visto de 217/222 Cais do Apolo (Ângulo exato das Fotos 2 e 3: Empena de Concreto, Rasgo Central com Brises, Logo PortoDigital, Árvore, Escultura e Marquise!)
        CaptureCameraToPng(cam, new Vector3(-355.5f, 2.2f, -22.5f), Quaternion.Euler(-26f, 54f, 0f),
            $"{artifactDir}/unity_render_6_porto_digital_oeste_222.png");

        // 7. Edifício Sede do Banco do Brasil visto da Ponte Buarque de Macedo / Rio Capibaribe (Frente com Escadaria, Marquise e Vidros 100% virada para o Rio!)
        CaptureCameraToPng(cam, new Vector3(-310.0f, 4.5f, 88.0f), Quaternion.Euler(-10f, 88f, 0f),
            $"{artifactDir}/unity_render_7_banco_do_brasil_rio_branco.png");

        // 8. Edifício Sede do Banco do Brasil visto da Avenida Rio Branco (Painel de Azulejos Paulo Werneck, Molduras e Torre)
        CaptureCameraToPng(cam, new Vector3(-215.0f, 2.2f, 50.0f), Quaternion.Euler(-22f, -25f, 0f),
            $"{artifactDir}/unity_render_8_banco_do_brasil_mural_werneck.png");

        // 9. Edifício Sede do Banco do Brasil visto de perto na orla do Rio (Escadas, Marquise Amarela, Hall e Palmeiras)
        CaptureCameraToPng(cam, new Vector3(-268.0f, 2.2f, 88.0f), Quaternion.Euler(-18f, 86f, 0f),
            $"{artifactDir}/unity_render_9_banco_do_brasil_cais_do_apolo.png");

        // 10. Palacete Eclético Av. Alfredo Lisboa (Imagem 1 no lugar da Imagem 2, com torres de zinco, marquise e janela tripla)
        CaptureCameraToPng(cam, new Vector3(-25.0f, 2.5f, 5.0f), Quaternion.Euler(6f, -40f, 0f),
            $"{artifactDir}/unity_render_10_associacao_comercial_acp.png");

        // 11. Caixa Cultural Recife (Versão Original Restaurada com fachada amarela canário e cúpulas prateadas)
        CaptureCameraToPng(cam, new Vector3(5.0f, 2.0f, 25.0f), Quaternion.Euler(4f, -35f, 0f),
            $"{artifactDir}/unity_render_11_caixa_cultural_recife.png");

        // 12. Parque das Esculturas & A Coluna de Cristal de Francisco Brennand (32m) vista através das águas do Marco Zero
        CaptureCameraToPng(cam, new Vector3(12.0f, 2.5f, -4.0f), Quaternion.Euler(-4f, 144f, 0f),
            $"{artifactDir}/unity_render_12_parque_esculturas_coluna_cristal.png");

        // 13. Ângulo EXATO da Imagem 1 (Mostra que a ponte flutuante e as paradas de ônibus foram completamente removidas!)
        CaptureCameraToPng(cam, new Vector3(-242.0f, 2.0f, 62.0f), Quaternion.Euler(-8f, 72f, 0f),
            $"{artifactDir}/unity_render_13_ponte_mauricio_de_nassau.png");

        // 14. NASCER DO SOL (05:30) — O Sol nasce a Leste, exatamente atrás da Coluna de Cristal no Parque das Esculturas (Azimute 144.6°)
        if (RecifeSunSkyController.Instance != null)
        {
            RecifeSunSkyController.Instance.SetPreset(RecifeSunSkyController.TimePreset.NascerDoSol_05h30);
        }
        CaptureCameraToPng(cam, new Vector3(6.0f, 2.2f, -2.0f), Quaternion.Euler(-6f, 144.6f, 0f),
            $"{artifactDir}/unity_render_14_amanhecer_sol_coluna_cristal.png");

        // 15. PÔR DO SOL DOURADO (17:30) — O Sol se põe a Oeste atrás do Banco do Brasil, Ponte Buarque e Rio Capibaribe
        if (RecifeSunSkyController.Instance != null)
        {
            RecifeSunSkyController.Instance.SetPreset(RecifeSunSkyController.TimePreset.PorDoSolDourado_17h30);
        }
        CaptureCameraToPng(cam, new Vector3(-200.0f, 2.8f, 48.0f), Quaternion.Euler(-4f, -95f, 0f),
            $"{artifactDir}/unity_render_15_por_do_sol_ponte_buarque.png");

        // 16. TRÂNSITO URBANO (12:00) — Fluxo de Ônibus Grande Recife, Carros e Motos em Cais do Apolo (Porto Digital)
        if (RecifeSunSkyController.Instance != null)
        {
            RecifeSunSkyController.Instance.SetPreset(RecifeSunSkyController.TimePreset.MeioDia_12h00);
        }
        CaptureCameraToPng(cam, new Vector3(-295.0f, 2.6f, 130.0f), Quaternion.Euler(6f, 28f, 0f),
            $"{artifactDir}/unity_render_16_trafego_onibus_cais_apolo.png");

        // 17. NOITE NA AVENIDA RIO BRANCO (20:30) — Céu azul escuro + Estrelas + Lua + Janelas da Rio Branco acesas + Postes nas calçadas
        var sunCtrl = UnityEngine.Object.FindFirstObjectByType<RecifeSunSkyController>();
        if (sunCtrl != null) sunCtrl.SetPreset(RecifeSunSkyController.TimePreset.NoiteEstrelada_20h30);
        var nightCtrl = UnityEngine.Object.FindFirstObjectByType<RecifeNightLightingController>();
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);
        // Enquadramento limpo no centro do calçadão da Av. Rio Branco olhando para Oeste (postes apenas nas calçadas laterais!)
        CaptureCameraToPng(cam, new Vector3(-75.0f, 3.2f, 21.0f), Quaternion.Euler(-4f, -74f, 0f),
            $"{artifactDir}/unity_render_17_noite_rio_branco_acesa.png");

        // 19. PORTO DIGITAL À NOITE (20:30) — ~60% das janelas acesas + céu noturno estrelado
        CaptureCameraToPng(cam, new Vector3(-255.0f, 18.0f, 75.0f), Quaternion.Euler(-12f, -142f, 0f),
            $"{artifactDir}/unity_render_19_porto_digital_noite.png");

        // 21. RUA DA MOEDA LADO A À NOITE (20:30) — Bares abertos (17h-03h), lotada de mesas/cadeiras até nas calçadas e clientes sentados!
        var moedaSched = UnityEngine.Object.FindFirstObjectByType<RecifeRuaDaMoedaSchedule>();
        if (moedaSched != null) moedaSched.ApplyState(true);
        CaptureCameraToPng(cam, new Vector3(-188.0f, 3.2f, -158.0f), Quaternion.Euler(4f, -98f, 0f),
            $"{artifactDir}/unity_render_21_rua_da_moeda_bares.png");

        // 24. MARCO ZERO À NOITE (20:30) — Verificação de todos os edifícios na frente do Marco Zero com 20% das janelas acesas!
        CaptureCameraToPng(cam, new Vector3(16.0f, 2.2f, -6.0f), Quaternion.Euler(-4f, -32f, 0f),
            $"{artifactDir}/unity_render_24_marco_zero_noite.png");

        // 20. MANHÃ TROPICAL NO MARCO ZERO (09:00) — Céu azul claro (sem estrelas, sol nascendo a Leste)
        if (sunCtrl != null) sunCtrl.SetPreset(RecifeSunSkyController.TimePreset.ManhaTropical_09h00);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);
        if (moedaSched != null) moedaSched.ApplyState(true);
        CaptureCameraToPng(cam, new Vector3(16.0f, 2.2f, -6.0f), Quaternion.Euler(-4f, -32f, 0f),
            $"{artifactDir}/unity_render_20_manha_09h00_marco_zero.png");

        // 23. RUA DA MOEDA DE DIA (09:00) — Vazia e tranquila + Chico Science na calçada!
        CaptureCameraToPng(cam, new Vector3(-188.0f, 20.0f, -160.0f), Quaternion.Euler(90f, 0f, 0f),
            $"{artifactDir}/unity_render_23_estatua_chico_science.png");

        // 22. TORRE DE CRISTAL DE BRENNAND (32m) — Close-up no Dique Unificado em frente ao Marco Zero!
        CaptureCameraToPng(cam, new Vector3(222.0f, 14.0f, -15.0f), Quaternion.Euler(-8f, 52f, 0f),
            $"{artifactDir}/unity_render_22_torre_brennand_closeup.png");

        // Retornar às 17:45 (pós 17:40) para iniciar a cena já com todos os postes, janelas e bares da Rua da Moeda abertos!
        if (sunCtrl != null) sunCtrl.SetTimeOfDay(17.75f);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);
        if (moedaSched != null) moedaSched.ApplyState(true);

        // 18. VISTA AÉREA DO CRUZAMENTO PONTE BUARQUE x CAIS DO APOLO x AV. RIO BRANCO (17:45 — postes acesos)
        CaptureCameraToPng(cam, new Vector3(-285.0f, 110.0f, 82.0f), Quaternion.Euler(90f, 0f, 0f),
            $"{artifactDir}/unity_render_18_cruzamento_buarque_apolo.png");

        // 25 & 26. SKIN JOGÁVEL DA CAPIVARA EM PÉ (0.82M vs HUMANO 1.75M) CAMINHANDO NO MARCO ZERO!
        RenderCapybaraSkinVerification(cam, p, sunCtrl, nightCtrl, artifactDir);

        cam.fieldOfView = origFov;

        p.position = origPos;
        p.rotation = origRot;
        cam.transform.localPosition = origCamLocalPos;
        cam.transform.localRotation = origCamLocalRot;
    }

    private static void CaptureCameraToPng(Camera cam, Vector3 worldPos, Quaternion worldRot, string outPath)
    {
        int W = 1600, H = 900;
        RenderTexture rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
        RenderTexture prev = RenderTexture.active;
        cam.targetTexture = rt;
        cam.transform.position = worldPos;
        cam.transform.rotation = worldRot;
        cam.Render();

        RenderTexture.active = rt;
        Texture2D shot = new Texture2D(W, H, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        shot.Apply();

        cam.targetTexture = null;
        RenderTexture.active = prev;
        UnityEngine.Object.DestroyImmediate(rt);

        File.WriteAllBytes(outPath, shot.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(shot);
        Debug.Log("[RecifeVR] Render de verificação salvo: " + outPath);
    }

    // =========================================================================
    // SKIN JOGÁVEL: CAPIVARA EM PÉ (0.82M — ESCALA REAL DE CAPIVARA, NÃO HUMANA!)
    // COM ANIMAÇÕES DE JOGO (IDLE, WALK, RUN, JUMP) VIA ANIMATOR CONTROLLER
    // =========================================================================
    private static void SetupPlayableCapybaraSkin(GameObject playerObj, RecifeVRPlayerController ctrl, Shader stdShader)
    {
        // 1. Skin Principal Solicitada: Carpincho Low-Poly (lowpo+carpincho.FBX + texture.rar) com todas as 8 animações + Pistolinha!
        BuildPlayableCapybaraVariant(
            playerObj, stdShader,
            "Assets/Recife3D/Capivara/Tex_Carpincho_LowPoly_BaseColor.png",
            "Assets/Recife3D/Capivara/Carpincho_LowPoly_Playable.fbx",
            "Assets/Recife3D/Capivara/Carpincho_LowPoly_Animator.controller",
            "Mat_Carpincho_LowPoly_Original",
            "Avatar_Carpincho_LowPoly_3D",
            true,
            out GameObject lpPivot, out Animator lpAnim);
        ctrl.capybaraLowPolyVisual = lpPivot;
        ctrl.capybaraLowPolyAnimator = lpAnim;

        // 2. Skin Capivara 2 (mantida disponível na rotação de skins do Menu / Tecla K)
        BuildPlayableCapybaraVariant(
            playerObj, stdShader,
            "Assets/Recife3D/Capivara/Tex_Capivara_Albedo_2K.png",
            "Assets/Recife3D/Capivara/Capivara_Playable_082m.fbx",
            "Assets/Recife3D/Capivara/Capivara_Animator.controller",
            "Mat_Capivara_Playable_2K",
            "Avatar_Capivara_3D",
            false,
            out GameObject c2Pivot, out Animator c2Anim);
        ctrl.capybaraAvatarVisual = c2Pivot;
        ctrl.capybaraAnimator = c2Anim;
    }

    private static void BuildPlayableCapybaraVariant(
        GameObject playerObj, Shader stdShader,
        string texPath, string fbxPath, string controllerPath, string matName, string pivotName, bool preserveFlatLowPolyNormals,
        out GameObject pivotOut, out Animator animOut)
    {
        pivotOut = null;
        animOut = null;

        if (!File.Exists(fbxPath))
        {
            Debug.LogWarning("[RecifeVR] FBX de Capivara não encontrado em " + fbxPath);
            return;
        }

        AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
        var texImp = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (texImp != null)
        {
            texImp.maxTextureSize = 2048;
            texImp.sRGBTexture = true;
            texImp.SaveAndReimport();
        }
        Texture2D capyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        Material matCapy = CreateSavedMaterial(matName, stdShader, Color.white, capyTex, 0.14f);

        AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
        var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (modelImp != null)
        {
            modelImp.animationType = ModelImporterAnimationType.Generic;
            modelImp.importAnimation = true;
            modelImp.materialImportMode = ModelImporterMaterialImportMode.None;
            if (preserveFlatLowPolyNormals)
                modelImp.importNormals = ModelImporterNormals.Import;
            modelImp.clipAnimations = Array.Empty<ModelImporterClipAnimation>();
            modelImp.SaveAndReimport();

            var defaultClips = modelImp.defaultClipAnimations;
            if (defaultClips != null && defaultClips.Length > 0)
            {
                for (int i = 0; i < defaultClips.Length; i++)
                {
                    defaultClips[i].loopTime = true;
                    defaultClips[i].lockRootRotation = false;
                    defaultClips[i].lockRootHeightY = false;
                    defaultClips[i].lockRootPositionXZ = false;
                }
                modelImp.clipAnimations = defaultClips;
                modelImp.SaveAndReimport();
                Debug.Log($"[RecifeVR] {pivotName} Clips importados: {defaultClips.Length} animações!");
            }
        }

        AnimationClip clipIdle = null, clipWalk = null, clipRun = null, clipJump = null;
        AnimationClip clipQuadIdle = null, clipQuadWalk = null, clipQuadRun = null, clipSwim = null;
        var subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
        foreach (var sa in subAssets)
        {
            if (sa is AnimationClip ac && !ac.name.StartsWith("__preview__"))
            {
                if (ac.name.Contains("Quad_Idle")) clipQuadIdle = ac;
                else if (ac.name.Contains("Quad_Walk")) clipQuadWalk = ac;
                else if (ac.name.Contains("Quad_Run")) clipQuadRun = ac;
                else if (ac.name.Contains("Swim")) clipSwim = ac;
                else if (ac.name.Contains("Idle")) clipIdle = ac;
                else if (ac.name.Contains("Walk")) clipWalk = ac;
                else if (ac.name.Contains("Run")) clipRun = ac;
                else if (ac.name.Contains("Jump")) clipJump = ac;
            }
        }
        if (clipIdle == null) clipIdle = clipWalk;
        if (clipRun == null) clipRun = clipWalk;
        if (clipJump == null) clipJump = clipWalk;
        if (clipQuadIdle == null) clipQuadIdle = clipIdle;
        if (clipQuadWalk == null) clipQuadWalk = clipWalk;
        if (clipQuadRun == null) clipQuadRun = clipQuadWalk;
        if (clipSwim == null) clipSwim = clipQuadWalk;

        if (File.Exists(controllerPath))
            AssetDatabase.DeleteAsset(controllerPath);

        AnimatorController animCtrl = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        animCtrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        animCtrl.AddParameter("IsGrounded", AnimatorControllerParameterType.Bool);
        animCtrl.AddParameter("IsQuadruped", AnimatorControllerParameterType.Bool);
        animCtrl.AddParameter("IsSwimming", AnimatorControllerParameterType.Bool);

        AnimatorState bipedState = animCtrl.CreateBlendTreeInController("Biped_Locomotion", out BlendTree btBiped, 0);
        btBiped.blendType = BlendTreeType.Simple1D;
        btBiped.blendParameter = "Speed";
        btBiped.useAutomaticThresholds = false;
        if (clipIdle != null) btBiped.AddChild(clipIdle, 0.0f);
        if (clipWalk != null) btBiped.AddChild(clipWalk, 1.0f);
        if (clipRun != null) btBiped.AddChild(clipRun, 2.0f);
        var chB = btBiped.children;
        for (int ci = 0; ci < chB.Length; ci++)
        {
            if (ci == 1) chB[ci].timeScale = 1.25f;
            else if (ci == 2) chB[ci].timeScale = 1.45f;
        }
        btBiped.children = chB;

        AnimatorState quadState = animCtrl.CreateBlendTreeInController("Quad_Locomotion", out BlendTree btQuad, 0);
        btQuad.blendType = BlendTreeType.Simple1D;
        btQuad.blendParameter = "Speed";
        btQuad.useAutomaticThresholds = false;
        if (clipQuadIdle != null) btQuad.AddChild(clipQuadIdle, 0.0f);
        if (clipQuadWalk != null) btQuad.AddChild(clipQuadWalk, 1.0f);
        if (clipQuadRun != null) btQuad.AddChild(clipQuadRun, 2.0f);
        var chQ = btQuad.children;
        for (int ci = 0; ci < chQ.Length; ci++)
        {
            if (ci == 1) chQ[ci].timeScale = 1.30f;
            else if (ci == 2) chQ[ci].timeScale = 1.55f;
        }
        btQuad.children = chQ;

        var sm = animCtrl.layers[0].stateMachine;
        sm.defaultState = bipedState;

        var b2q = bipedState.AddTransition(quadState);
        b2q.hasExitTime = false; b2q.duration = 0.16f;
        b2q.AddCondition(AnimatorConditionMode.If, 0f, "IsQuadruped");

        var q2b = quadState.AddTransition(bipedState);
        q2b.hasExitTime = false; q2b.duration = 0.16f;
        q2b.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsQuadruped");

        if (clipSwim != null)
        {
            AnimatorState swimState = sm.AddState("Swim");
            swimState.motion = clipSwim;

            var b2s = bipedState.AddTransition(swimState);
            b2s.hasExitTime = false; b2s.duration = 0.15f;
            b2s.AddCondition(AnimatorConditionMode.If, 0f, "IsSwimming");

            var q2s = quadState.AddTransition(swimState);
            q2s.hasExitTime = false; q2s.duration = 0.15f;
            q2s.AddCondition(AnimatorConditionMode.If, 0f, "IsSwimming");

            var s2q = swimState.AddTransition(quadState);
            s2q.hasExitTime = false; s2q.duration = 0.18f;
            s2q.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSwimming");
            s2q.AddCondition(AnimatorConditionMode.If, 0f, "IsQuadruped");

            var s2b = swimState.AddTransition(bipedState);
            s2b.hasExitTime = false; s2b.duration = 0.18f;
            s2b.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSwimming");
            s2b.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsQuadruped");
        }

        if (clipJump != null)
        {
            AnimatorState jumpState = sm.AddState("Jump");
            jumpState.motion = clipJump;

            var b2j = bipedState.AddTransition(jumpState);
            b2j.hasExitTime = false; b2j.duration = 0.08f;
            b2j.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsGrounded");
            b2j.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSwimming");

            var q2j = quadState.AddTransition(jumpState);
            q2j.hasExitTime = false; q2j.duration = 0.08f;
            q2j.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsGrounded");
            q2j.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsSwimming");

            var j2q = jumpState.AddTransition(quadState);
            j2q.hasExitTime = false; j2q.duration = 0.10f;
            j2q.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
            j2q.AddCondition(AnimatorConditionMode.If, 0f, "IsQuadruped");

            var j2b = jumpState.AddTransition(bipedState);
            j2b.hasExitTime = false; j2b.duration = 0.10f;
            j2b.AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
            j2b.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsQuadruped");
        }
        EditorUtility.SetDirty(animCtrl);

        GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbxPrefab == null) return;

        GameObject capyPivot = new GameObject(pivotName);
        capyPivot.transform.SetParent(playerObj.transform, false);
        capyPivot.transform.localPosition = Vector3.zero;
        capyPivot.transform.localRotation = Quaternion.identity;
        capyPivot.transform.localScale = Vector3.one;

        Quaternion savedPlayerRot = playerObj.transform.rotation;
        playerObj.transform.rotation = Quaternion.identity;

        GameObject inst = UnityEngine.Object.Instantiate(fbxPrefab, capyPivot.transform);
        inst.name = $"{pivotName}_Model_082m";
        inst.transform.localPosition = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale = Vector3.one;

        if (clipIdle != null)
            clipIdle.SampleAnimation(inst, 0.0f);

        Transform footL = null, toeL = null;
        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Foot.L") footL = t;
            else if (t.name == "Toe.L") toeL = t;
        }
        if (footL != null && toeL != null)
        {
            Vector3 toeVec = toeL.position - footL.position;
            toeVec.y = 0f;
            if (toeVec.sqrMagnitude > 1e-6f)
            {
                float yawAngle = Mathf.Atan2(toeVec.x, toeVec.z) * Mathf.Rad2Deg;
                inst.transform.localRotation = Quaternion.Euler(0f, -yawAngle, 0f) * inst.transform.localRotation;
            }
        }

        var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr != null)
        {
            smr.sharedMaterial = matCapy;
            smr.updateWhenOffscreen = true;
            Bounds wb = smr.bounds;
            if (wb.size.y > 0.05f)
            {
                float scaleFix = 0.82f / wb.size.y;
                inst.transform.localScale = inst.transform.localScale * scaleFix;
            }
            wb = smr.bounds;
            float groundDeltaY = capyPivot.transform.position.y - wb.min.y;
            inst.transform.position += new Vector3(0f, groundDeltaY, 0f);
            Debug.Log($"[RecifeVR] {pivotName} calibrada: altura em pé={smr.bounds.size.y:F3}m (meta 0.820m), alinhada para +Z!");
        }

        playerObj.transform.rotation = savedPlayerRot;

        Animator anim = inst.GetComponent<Animator>();
        if (anim == null) anim = inst.AddComponent<Animator>();
        anim.runtimeAnimatorController = animCtrl;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        anim.applyRootMotion = false;

        pivotOut = capyPivot;
        animOut = anim;
        capyPivot.SetActive(false);
    }

    private static void RenderCapybaraSkinVerification(Camera cam, Transform playerT, RecifeSunSkyController sunCtrl, RecifeNightLightingController nightCtrl, string artifactDir)
    {
        var ctrl = playerT.GetComponent<RecifeVRPlayerController>();
        GameObject targetVis = (ctrl != null && ctrl.capybaraLowPolyVisual != null) ? ctrl.capybaraLowPolyVisual : ctrl?.capybaraAvatarVisual;
        if (ctrl == null || targetVis == null) return;

        // Manequim Humano 1.75m em 3ª pessoa apontando sua própria pistola 18cm (valida visualmente Humano 3ª pessoa armado + Capivara 0.82m armada!)
        Shader std = Shader.Find("Standard");
        GameObject refHuman = new GameObject("Temp_Ref_Humano_175m");
        refHuman.transform.position = new Vector3(15.1f, 0.20f, -4.8f);
        refHuman.transform.rotation = Quaternion.Euler(0f, -32f, 0f);
        Material mShirt = new Material(std) { color = new Color(0.16f, 0.48f, 0.82f) };
        Material mPants = new Material(std) { color = new Color(0.18f, 0.20f, 0.26f) };
        Material mSkin = new Material(std) { color = new Color(0.76f, 0.56f, 0.42f) };
        AddPartCube(refHuman.transform, "Legs", new Vector3(0f, 0.44f, 0f), new Vector3(0.40f, 0.88f, 0.22f), mPants);
        AddPartCube(refHuman.transform, "Torso", new Vector3(0f, 1.18f, 0f), new Vector3(0.46f, 0.62f, 0.26f), mShirt);
        AddPartSphere(refHuman.transform, "Head", new Vector3(0f, 1.62f, 0f), new Vector3(0.26f, 0.28f, 0.26f), mSkin);
        AddPartCube(refHuman.transform, "ArmR_Aiming", new Vector3(0.31f, 1.38f, 0.28f), new Vector3(0.14f, 0.14f, 0.56f), mSkin);
        Material mGunDarkH = new Material(std) { color = new Color(0.14f, 0.15f, 0.18f) };
        Material mGunSlideH = new Material(std) { color = new Color(0.75f, 0.78f, 0.82f) };
        AddPartCube(refHuman.transform, "Human_Grip", new Vector3(0.31f, 1.34f, 0.58f), new Vector3(0.034f, 0.10f, 0.045f), mGunDarkH);
        AddPartCube(refHuman.transform, "Human_Slide", new Vector3(0.31f, 1.42f, 0.64f), new Vector3(0.038f, 0.036f, 0.185f), mGunSlideH);

        if (sunCtrl != null) sunCtrl.SetPreset(RecifeSunSkyController.TimePreset.ManhaTropical_09h00);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);

        targetVis.SetActive(true);
        GameObject modelInst = targetVis.transform.GetChild(0).gameObject;
        Animator animComp = modelInst.GetComponent<Animator>();
        if (animComp != null) animComp.enabled = false; // Permite SampleAnimation puro em Edit Mode sem ser sobrescrito pelo estado padrão!

        string fbxPath = (targetVis == ctrl.capybaraLowPolyVisual)
            ? "Assets/Recife3D/Capivara/Carpincho_LowPoly_Playable.fbx"
            : "Assets/Recife3D/Capivara/Capivara_Playable_082m.fbx";
        var subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
        AnimationClip cWalk = null, cQuad = null, cIdle = null;
        foreach (var sa in subAssets)
        {
            if (sa is AnimationClip ac && !ac.name.StartsWith("__preview__"))
            {
                if (ac.name.Contains("Quad_Walk")) cQuad = ac;
                else if (ac.name.Contains("Walk")) cWalk = ac;
                else if (ac.name.Contains("Idle") && !ac.name.Contains("Quad")) cIdle = ac;
            }
        }
        if (cWalk != null) cWalk.SampleAnimation(modelInst, 0.35f);

        Transform handR = null;
        foreach (var t in modelInst.GetComponentsInChildren<Transform>(true))
            if (t.name == "Hand.R") { handR = t; break; }
        GameObject demoGun = new GameObject("Temp_Demo_Pistolinha");
        Material mGunDark = new Material(std) { color = new Color(0.14f, 0.15f, 0.18f) };
        Material mGunSlide = new Material(std) { color = new Color(0.75f, 0.78f, 0.82f) };
        if (handR != null)
        {
            demoGun.transform.position = handR.position + playerT.forward * 0.055f + Vector3.up * 0.015f;
            demoGun.transform.rotation = Quaternion.LookRotation(playerT.forward, Vector3.up);
            demoGun.transform.localScale = Vector3.one;
            AddPartCube(demoGun.transform, "Grip", new Vector3(0f, -0.036f, -0.032f), new Vector3(0.026f, 0.082f, 0.036f), mGunDark);
            AddPartCube(demoGun.transform, "Slide", new Vector3(0f, 0.024f, 0.022f), new Vector3(0.030f, 0.028f, 0.145f), mGunSlide);
        }

        // Vista 25: Carpincho Low-Poly em Pé (0.82m) com Pistolinha na mão ao lado de um Humano (1.75m)!
        Vector3 pPos = playerT.position;
        Vector3 fwd = playerT.forward;
        Vector3 frontCamPos = pPos + fwd * 1.95f + playerT.right * 0.78f + Vector3.up * 0.82f;
        CaptureCameraToPng(cam, frontCamPos, Quaternion.LookRotation((pPos + Vector3.up * 0.48f) - frontCamPos),
            $"{artifactDir}/unity_render_25_capivara_skin_3a_pessoa.png");

        // Vista 26: Carpincho Low-Poly no modo QUADRÚPEDE (4 Patas — alternado com Triângulo!)
        UnityEngine.Object.DestroyImmediate(demoGun);
        if (cQuad != null) cQuad.SampleAnimation(modelInst, 0.25f);
        Vector3 quadCamPos = pPos + fwd * 1.35f - playerT.right * 0.85f + Vector3.up * 0.56f;
        CaptureCameraToPng(cam, quadCamPos, Quaternion.LookRotation((pPos + Vector3.up * 0.28f) - quadCamPos),
            $"{artifactDir}/unity_render_26_capivara_skin_frente_escala.png");

        // Vista 27: Píer de escadas do Marco Zero + Orla Norte (onde aparecia a rebarba de paralelepípedo na foto das 21:17) agora 100% água limpa!
        CaptureCameraToPng(cam, new Vector3(22.0f, 2.05f, 36.0f), Quaternion.Euler(8f, 65f, 0f),
            $"{artifactDir}/unity_render_27_rio_agua_textura_e_barquinhos.png");

        if (cIdle != null) cIdle.SampleAnimation(modelInst, 0.0f);
        if (animComp != null) animComp.enabled = true;
        targetVis.SetActive(false);
        UnityEngine.Object.DestroyImmediate(refHuman);
        UnityEngine.Object.DestroyImmediate(mShirt);
        UnityEngine.Object.DestroyImmediate(mPants);
        UnityEngine.Object.DestroyImmediate(mSkin);
        UnityEngine.Object.DestroyImmediate(mGunDark);
        UnityEngine.Object.DestroyImmediate(mGunSlide);
        UnityEngine.Object.DestroyImmediate(mGunDarkH);
        UnityEngine.Object.DestroyImmediate(mGunSlideH);

        if (sunCtrl != null) sunCtrl.SetTimeOfDay(17.75f);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);
    }

    private static void CreateProceduralWaterTextures(out Texture2D albedoOut, out Texture2D normalOut)
    {
        string albPath = $"{GEN_DIR}/Tex_Agua_Rio_Albedo.png";
        string nrmPath = $"{GEN_DIR}/Tex_Agua_Rio_Normal.png";
        int S = 256;

        Texture2D alb = new Texture2D(S, S, TextureFormat.RGBA32, true);
        Texture2D nrm = new Texture2D(S, S, TextureFormat.RGBA32, true);
        float[,] hField = new float[S, S];

        for (int y = 0; y < S; y++)
        {
            float v = (y / (float)S) * Mathf.PI * 2f;
            for (int x = 0; x < S; x++)
            {
                float u = (x / (float)S) * Mathf.PI * 2f;
                // Ondas tileáveis periódicas (senos/cossenos múltiplos inteiros de 2*pi = zero costura!)
                float w1 = Mathf.Sin(u * 3f + v * 2f) * 0.35f;
                float w2 = Mathf.Cos(u * 5f - v * 4f) * 0.25f;
                float w3 = Mathf.Sin(u * 8f + v * 7f + Mathf.Sin(u * 2f)) * 0.20f;
                float caustic = Mathf.Pow(Mathf.Abs(Mathf.Sin(u * 6f + Mathf.Cos(v * 5f)) * Mathf.Cos(v * 6f - Mathf.Sin(u * 4f))), 3.0f);
                float h = (w1 + w2 + w3) * 0.5f + 0.5f;
                hField[y, x] = h + caustic * 0.25f;

                Color deepTeal = new Color(0.06f, 0.30f, 0.40f, 1f);
                Color midTropical = new Color(0.11f, 0.46f, 0.54f, 1f);
                Color crestFoam = new Color(0.46f, 0.80f, 0.84f, 1f);

                Color c = Color.Lerp(deepTeal, midTropical, Mathf.Clamp01(h));
                c = Color.Lerp(c, crestFoam, Mathf.Clamp01(caustic * 0.55f));
                alb.SetPixel(x, y, c);
            }
        }

        // Calcula mapa de normais tangent-space contínuo nas bordas
        for (int y = 0; y < S; y++)
        {
            int ym = (y - 1 + S) % S;
            int yp = (y + 1) % S;
            for (int x = 0; x < S; x++)
            {
                int xm = (x - 1 + S) % S;
                int xp = (x + 1) % S;
                float dx = (hField[y, xp] - hField[y, xm]) * 2.4f;
                float dy = (hField[yp, x] - hField[ym, x]) * 2.4f;
                Vector3 n = new Vector3(-dx, -dy, 1.0f).normalized;
                nrm.SetPixel(x, y, new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f));
            }
        }

        File.WriteAllBytes(albPath, alb.EncodeToPNG());
        File.WriteAllBytes(nrmPath, nrm.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(alb);
        UnityEngine.Object.DestroyImmediate(nrm);

        AssetDatabase.ImportAsset(albPath, ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(nrmPath, ImportAssetOptions.ForceUpdate);

        var nImp = AssetImporter.GetAtPath(nrmPath) as TextureImporter;
        if (nImp != null)
        {
            nImp.textureType = TextureImporterType.NormalMap;
            nImp.wrapMode = TextureWrapMode.Repeat;
            nImp.SaveAndReimport();
        }
        var aImp = AssetImporter.GetAtPath(albPath) as TextureImporter;
        if (aImp != null)
        {
            aImp.wrapMode = TextureWrapMode.Repeat;
            aImp.SaveAndReimport();
        }

        albedoOut = AssetDatabase.LoadAssetAtPath<Texture2D>(albPath);
        normalOut = AssetDatabase.LoadAssetAtPath<Texture2D>(nrmPath);
    }

    // =========================================================================
    // RUA DA MOEDA — LADO A (FOTOS 1–7): BOLAS DE CIMENTO LISO, BANCOS DE CONCRETO,
    // ÁRVORES FRONDOSAS, BARES (VERMELHO/LARANJA/AMARELO) E ESTÁTUA DE CHICO SCIENCE!
    // =========================================================================

    private static void BuildRuaDaMoedaBars(Transform parent, Shader stdShader)
    {
        GameObject barsRoot = new GameObject("06_Rua_Da_Moeda_LadoA_Bares_E_ChicoScience");
        barsRoot.transform.SetParent(parent, false);

        // Carrega a malha real do modelo Plastic_Chair.obj (extraído do Plastic_Chair.blend do usuário!)
        string chairAssetPath = "Assets/Recife3D/Props/Plastic_Chair.obj";
        AssetDatabase.ImportAsset(chairAssetPath, ImportAssetOptions.ForceUpdate);
        Mesh chairMesh = null;
        var allAssets = AssetDatabase.LoadAllAssetsAtPath(chairAssetPath);
        if (allAssets != null)
        {
            foreach (var obj in allAssets)
            {
                if (obj is Mesh m) { chairMesh = m; break; }
            }
        }

        // Materiais GPU Instanced
        Material matChairRed = CreateSavedMaterial("Mat_Cadeira_Plastico_Vermelha", stdShader, new Color(0.86f, 0.11f, 0.12f), null, 0.62f);
        Material matChairOrange = CreateSavedMaterial("Mat_Cadeira_Plastico_Laranja", stdShader, new Color(0.94f, 0.36f, 0.08f), null, 0.62f);
        Material matChairYellow = CreateSavedMaterial("Mat_Cadeira_Plastico_Amarela", stdShader, new Color(0.96f, 0.78f, 0.10f), null, 0.62f);
        Material matTableWhite = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Branca", stdShader, new Color(0.95f, 0.94f, 0.91f), null, 0.55f);
        Material matTableRed = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Vermelha", stdShader, new Color(0.84f, 0.12f, 0.13f), null, 0.55f);
        Material matTableOrange = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Laranja", stdShader, new Color(0.92f, 0.35f, 0.08f), null, 0.55f);
        Material matTableYellow = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Amarela", stdShader, new Color(0.95f, 0.76f, 0.12f), null, 0.55f);
        Material matUmbrellaRed = CreateSavedMaterial("Mat_GuardaSol_Bar_Vermelho", stdShader, new Color(0.86f, 0.12f, 0.14f), null, 0.25f);
        Material matUmbrellaYellow = CreateSavedMaterial("Mat_GuardaSol_Bar_Amarelo", stdShader, new Color(0.92f, 0.68f, 0.14f), null, 0.25f);
        Material matPoleMetal = CreateSavedMaterial("Mat_Haste_GuardaSol_Metal", stdShader, new Color(0.75f, 0.77f, 0.80f), null, 0.65f);
        Material matConcreteSmooth = CreateSavedMaterial("Mat_Concreto_Liso_RuaDaMoeda", stdShader, new Color(0.74f, 0.73f, 0.70f), null, 0.24f);
        Material matTreeTrunk = CreateSavedMaterial("Mat_Tronco_Arvore_RuaDaMoeda", stdShader, new Color(0.32f, 0.24f, 0.17f), null, 0.10f);
        Material matTreeLeaves = CreateSavedMaterial("Mat_Copa_Arvore_RuaDaMoeda", stdShader, new Color(0.16f, 0.42f, 0.14f), null, 0.16f);

        matChairRed.enableInstancing = true;
        matChairOrange.enableInstancing = true;
        matChairYellow.enableInstancing = true;
        matTableWhite.enableInstancing = true;
        matTableRed.enableInstancing = true;
        matTableOrange.enableInstancing = true;
        matTableYellow.enableInstancing = true;
        matUmbrellaRed.enableInstancing = true;
        matUmbrellaYellow.enableInstancing = true;
        matPoleMetal.enableInstancing = true;
        matConcreteSmooth.enableInstancing = true;

        // LADO A DA RUA DA MOEDA: do Shopping Paço da Alfândega (Oeste: -252, -166.5) até ANTES da rua transversal (Leste: -193, -158.8)
        // Mantém o cruzamento transversal 100% livre (zero mesas, zero cadeiras e zero bolinhas no meio da rua!)
        Vector3 ladoAStart = new Vector3(-252f, 0.13f, -166.5f);
        Vector3 ladoAEnd = new Vector3(-193f, 0.13f, -158.8f);
        Vector3 fwd = (ladoAEnd - ladoAStart).normalized;          // Oeste -> Leste
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized; // +Right = Sul (Lado FabLab / Soparia), -Right = Norte (Lado Bar de Jubileu)
        float streetYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

        // 1. ESTÁTUA DE CHICO SCIENCE (ESCULPIDA NO BLENDER 5.3) — Recuada SOBRE A CALÇADA da esquina Sul-Oeste (em frente à Soparia de Rogê)!
        string chicoObjPath = "Assets/Recife3D/Props/Estatua_Chico_Science_Manguebeat.obj";
        AssetDatabase.ImportAsset(chicoObjPath, ImportAssetOptions.ForceUpdate);
        GameObject chicoPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(chicoObjPath);
        if (chicoPrefab != null)
        {
            GameObject chicoRoot = new GameObject("Estatua_Chico_Science_Manguebeat_RuaDaMoeda");
            chicoRoot.transform.SetParent(barsRoot.transform, false);
            chicoRoot.transform.position = new Vector3(-192.6f, 0.14f, -165.8f); // Sobre a calçada, fora da rua!
            chicoRoot.transform.rotation = Quaternion.Euler(0f, streetYaw - 55f, 0f);

            GameObject inst = UnityEngine.Object.Instantiate(chicoPrefab, chicoRoot.transform);
            inst.name = "Chico_Science_E_Caranguejo_3D";
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;

            Material mPed = CreateSavedMaterial("Mat_Chico_Pedestal", stdShader, new Color(0.78f, 0.79f, 0.77f), null, 0.25f);
            Material mCrab = CreateSavedMaterial("Mat_Chico_Caranguejo", stdShader, new Color(0.78f, 0.66f, 0.34f), null, 0.35f);
            Material mDark = CreateSavedMaterial("Mat_Chico_Oculos", stdShader, new Color(0.08f, 0.08f, 0.08f), null, 0.70f);
            Material mShoe = CreateSavedMaterial("Mat_Chico_TenisVermelho", stdShader, new Color(0.75f, 0.16f, 0.14f), null, 0.40f);
            Material mSock = CreateSavedMaterial("Mat_Chico_MeiaBranca", stdShader, new Color(0.94f, 0.92f, 0.88f), null, 0.20f);
            Material mKnee = CreateSavedMaterial("Mat_Chico_DobraMarrom", stdShader, new Color(0.54f, 0.24f, 0.14f), null, 0.25f);
            Material mShorts = CreateSavedMaterial("Mat_Chico_BermudaXadrez", stdShader, new Color(0.18f, 0.25f, 0.36f), null, 0.22f);
            Material mShirt = CreateSavedMaterial("Mat_Chico_CamisetaCreme", stdShader, new Color(0.94f, 0.90f, 0.80f), null, 0.20f);
            Material mSkin = CreateSavedMaterial("Mat_Chico_Pele", stdShader, new Color(0.66f, 0.44f, 0.30f), null, 0.30f);
            Material mHat = CreateSavedMaterial("Mat_Chico_ChapeuPalha", stdShader, new Color(0.86f, 0.76f, 0.52f), null, 0.22f);

            foreach (var r in inst.GetComponentsInChildren<MeshRenderer>())
            {
                var orig = r.sharedMaterials;
                Material[] mapped = new Material[orig.Length];
                for (int mi = 0; mi < orig.Length; mi++)
                {
                    string mn = orig[mi] != null ? orig[mi].name : r.gameObject.name;
                    if (mn.Contains("Pedestal")) mapped[mi] = mPed;
                    else if (mn.Contains("Caranguejo")) mapped[mi] = mCrab;
                    else if (mn.Contains("Oculos")) mapped[mi] = mDark;
                    else if (mn.Contains("Tenis")) mapped[mi] = mShoe;
                    else if (mn.Contains("Meia")) mapped[mi] = mSock;
                    else if (mn.Contains("Dobra")) mapped[mi] = mKnee;
                    else if (mn.Contains("Bermuda")) mapped[mi] = mShorts;
                    else if (mn.Contains("Camiseta")) mapped[mi] = mShirt;
                    else if (mn.Contains("Pele")) mapped[mi] = mSkin;
                    else if (mn.Contains("Chapeu")) mapped[mi] = mHat;
                    else mapped[mi] = mPed;
                }
                r.sharedMaterials = mapped;
            }
            var col = chicoRoot.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 2.1f, 0f);
            col.size = new Vector3(1.1f, 4.2f, 1.1f);
        }

        // 2. BOLAS DE CIMENTO LISO & BANCOS DE CONCRETO — ESTRITAMENTE NA BORDA DA CALÇADA DO LADO A (nunca no meio da rua!)
        GameObject spheresRoot = new GameObject("Bolas_Cimento_Liso_E_Bancos_LadoA");
        spheresRoot.transform.SetParent(barsRoot.transform, false);
        int sphereCount = 11;
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < sphereCount; i++)
            {
                float frac = 0.06f + (i / (float)sphereCount) * 0.86f;
                Vector3 spPos = Vector3.Lerp(ladoAStart, ladoAEnd, frac) + right * (side * 4.65f);
                GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                ball.name = $"Bola_Cimento_Liso_{(side > 0 ? "FabLab" : "Jubileu")}_{i + 1}";
                ball.transform.SetParent(spheresRoot.transform, false);
                ball.transform.position = new Vector3(spPos.x, 0.36f, spPos.z);
                ball.transform.localScale = Vector3.one * 0.54f;
                UnityEngine.Object.DestroyImmediate(ball.GetComponent<Collider>());
                ball.GetComponent<Renderer>().sharedMaterial = matConcreteSmooth;

                // Bancos retangulares baixos de concreto liso encostados na calçada
                if (i == 2 || i == 7)
                {
                    GameObject bench = new GameObject($"Banco_Concreto_LadoA_{side}_{i}");
                    bench.transform.SetParent(spheresRoot.transform, false);
                    bench.transform.position = spPos - right * (side * 0.55f);
                    bench.transform.rotation = Quaternion.Euler(0f, streetYaw, 0f);
                    AddPartCube(bench.transform, "Assento_Concreto", new Vector3(0f, 0.44f, 0f), new Vector3(0.55f, 0.12f, 2.2f), matConcreteSmooth);
                    AddPartCube(bench.transform, "Pe_Concreto_1", new Vector3(0f, 0.20f, -0.92f), new Vector3(0.52f, 0.40f, 0.18f), matConcreteSmooth);
                    AddPartCube(bench.transform, "Pe_Concreto_2", new Vector3(0f, 0.20f,  0.92f), new Vector3(0.52f, 0.40f, 0.18f), matConcreteSmooth);
                }
            }
        }

        // 3. ÁRVORES FRONDOSAS DO LADO A (removida a árvore da esquina marcada com X!)
        GameObject treesRoot = new GameObject("Arvores_Frondosas_RuaDaMoeda_LadoA");
        treesRoot.transform.SetParent(barsRoot.transform, false);
        (Vector3 pos, float trunkH, float crownW, float crownH)[] moedaTrees = new[]
        {
            (ladoAStart + fwd * 5.5f + right * 0.5f,  4.8f, 9.5f, 6.0f), // Grande árvore em frente ao Paço da Alfândega (Foto 1)
            (Vector3.Lerp(ladoAStart, ladoAEnd, 0.36f) - right * 4.1f, 4.2f, 7.2f, 5.0f), // Árvore lado Bar de Jubileu
            (Vector3.Lerp(ladoAStart, ladoAEnd, 0.62f) + right * 4.1f, 4.4f, 7.2f, 5.2f), // Árvore lado FabLab
        };
        for (int ti = 0; ti < moedaTrees.Length; ti++)
        {
            var t = moedaTrees[ti];
            GameObject tr = new GameObject($"Arvore_RuaDaMoeda_{ti + 1}");
            tr.transform.SetParent(treesRoot.transform, false);
            tr.transform.position = new Vector3(t.pos.x, 0.13f, t.pos.z);

            AddPartCylinder(tr.transform, "Tronco", new Vector3(0f, t.trunkH * 0.5f, 0f), new Vector3(0.50f, t.trunkH * 0.5f, 0.50f), matTreeTrunk);
            AddPartSphere(tr.transform, "Copa_Principal", new Vector3(0f, t.trunkH + t.crownH * 0.32f, 0f), new Vector3(t.crownW, t.crownH, t.crownW * 0.92f), matTreeLeaves);
            AddPartSphere(tr.transform, "Copa_Aux_1", new Vector3(t.crownW * 0.25f, t.trunkH + t.crownH * 0.22f, t.crownW * 0.18f), new Vector3(t.crownW * 0.65f, t.crownH * 0.72f, t.crownW * 0.65f), matTreeLeaves);
            AddPartSphere(tr.transform, "Copa_Aux_2", new Vector3(-t.crownW * 0.22f, t.trunkH + t.crownH * 0.26f, -t.crownW * 0.16f), new Vector3(t.crownW * 0.62f, t.crownH * 0.68f, t.crownW * 0.62f), matTreeLeaves);
        }

        // Materiais para clientes sentados nos bares da Rua da Moeda!
        Material[] patronSkins = new[] {
            CreateSavedMaterial("Mat_Cliente_Pele1", stdShader, new Color(0.84f, 0.66f, 0.52f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Pele2", stdShader, new Color(0.62f, 0.43f, 0.30f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Pele3", stdShader, new Color(0.38f, 0.25f, 0.18f), null, 0.18f)
        };
        Material[] patronShirts = new[] {
            CreateSavedMaterial("Mat_Cliente_Camisa1", stdShader, new Color(0.92f, 0.92f, 0.92f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa2", stdShader, new Color(0.16f, 0.52f, 0.88f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa3", stdShader, new Color(0.92f, 0.26f, 0.24f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa4", stdShader, new Color(0.95f, 0.78f, 0.18f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa5", stdShader, new Color(0.18f, 0.68f, 0.44f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa6", stdShader, new Color(0.20f, 0.22f, 0.26f), null, 0.18f)
        };
        Material matPatronPants = CreateSavedMaterial("Mat_Cliente_Calca", stdShader, new Color(0.16f, 0.22f, 0.34f), null, 0.15f);
        Material matBeerBottle = CreateSavedMaterial("Mat_Garrafa_Cerveja", stdShader, new Color(0.38f, 0.22f, 0.06f), null, 0.78f);

        // 4. BARES NOTURNOS DA RUA DA MOEDA (17:00 às 03:00 AM): SEM GUARDA-SOL, CHEIO DE MESAS/CADEIRAS NO MEIO DA RUA E NAS CALÇADAS!
        GameObject nightBarsObj = new GameObject("Bares_Noturnos_RuaDaMoeda_17h_03h");
        nightBarsObj.transform.SetParent(barsRoot.transform, false);
        var sched = barsRoot.AddComponent<RecifeRuaDaMoedaSchedule>();
        sched.nightBarsContainer = nightBarsObj;

        // 3 fileiras densas (Calçada Sul Soparia de Rogê + Meio da Rua + Calçada Norte Bar de Jubileu)
        float[] laneOffsets = new float[] { 4.85f, 2.35f, -0.10f, -2.55f, -4.80f };
        int setCounter = 0;
        for (int li = 0; li < laneOffsets.Length; li++)
        {
            float lat = laneOffsets[li];
            bool isSidewalk = Mathf.Abs(lat) > 4.0f;
            int countInLane = isSidewalk ? 7 : 6; // ~32 conjuntos densos = 128 cadeiras + ~75 clientes sentados!

            for (int i = 0; i < countInLane; i++)
            {
                float frac = 0.14f + (i / (float)countInLane) * 0.80f;
                Vector3 center = Vector3.Lerp(ladoAStart, ladoAEnd, frac) + right * lat;

                // Deixa espaço livre logo em frente à Estátua de Chico Science na esquina Sul-Oeste
                if (Vector2.Distance(new Vector2(center.x, center.z), new Vector2(-192.6f, -165.8f)) < 2.6f) continue;

                setCounter++;
                int colorBucket = (setCounter * 3 + li * 2) % 10;
                Material chairMat = colorBucket < 4 ? matChairRed : (colorBucket < 7 ? matChairOrange : matChairYellow);
                Material tableMat = colorBucket < 4 ? matTableRed : (colorBucket < 7 ? matTableOrange : (setCounter % 4 == 0 ? matTableWhite : matTableYellow));

                GameObject setGo = new GameObject($"Bar_Noturno_LadoA_{setCounter}");
                setGo.transform.SetParent(nightBarsObj.transform, false);
                setGo.transform.position = center;
                setGo.transform.rotation = Quaternion.Euler(0f, streetYaw + ((setCounter % 3 - 1) * 5f), 0f);

                // Mesa quadrada de bar plástico (sem guarda-sol!) + garrafas de cerveja
                AddPartCube(setGo.transform, "Mesa_Tampo", new Vector3(0f, 0.72f, 0f), new Vector3(0.78f, 0.05f, 0.78f), tableMat);
                AddPartCube(setGo.transform, "Mesa_Pe_1", new Vector3(-0.33f, 0.36f, -0.33f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
                AddPartCube(setGo.transform, "Mesa_Pe_2", new Vector3( 0.33f, 0.36f, -0.33f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
                AddPartCube(setGo.transform, "Mesa_Pe_3", new Vector3(-0.33f, 0.36f,  0.33f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
                AddPartCube(setGo.transform, "Mesa_Pe_4", new Vector3( 0.33f, 0.36f,  0.33f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
                AddPartCylinder(setGo.transform, "Garrafa_1", new Vector3(-0.12f, 0.86f, 0.08f), new Vector3(0.06f, 0.12f, 0.06f), matBeerBottle);
                AddPartCylinder(setGo.transform, "Garrafa_2", new Vector3( 0.14f, 0.86f, -0.06f), new Vector3(0.06f, 0.12f, 0.06f), matBeerBottle);

                Vector3[] chairOffsets = new Vector3[]
                {
                    new Vector3( 0.00f, 0f, -0.76f),
                    new Vector3( 0.00f, 0f,  0.76f),
                    new Vector3(-0.76f, 0f,  0.00f),
                    new Vector3( 0.76f, 0f,  0.00f)
                };
                float[] chairYaws = new float[] { 0f, 180f, 90f, -90f };

                for (int c = 0; c < 4; c++)
                {
                    GameObject ch = new GameObject($"Cadeira_Plastico_{c + 1}");
                    ch.transform.SetParent(setGo.transform, false);
                    ch.transform.localPosition = chairOffsets[c];
                    ch.transform.localRotation = Quaternion.Euler(0f, chairYaws[c] + ((c % 2 == 0 ? 1 : -1) * 7f), 0f);

                    if (chairMesh != null)
                    {
                        var mf = ch.AddComponent<MeshFilter>();
                        mf.sharedMesh = chairMesh;
                        var mr = ch.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = chairMat;
                    }
                    else
                    {
                        AddPartCube(ch.transform, "Assento", new Vector3(0f, 0.44f, 0f), new Vector3(0.46f, 0.05f, 0.46f), chairMat);
                        AddPartCube(ch.transform, "Encosto", new Vector3(0f, 0.66f, -0.21f), new Vector3(0.46f, 0.42f, 0.05f), chairMat);
                    }

                    // ~60% das cadeiras com clientes sentados aproveitando a noite da Rua da Moeda!
                    int pSeed = setCounter * 7 + c * 3 + li;
                    if (pSeed % 5 < 3)
                    {
                        GameObject patron = new GameObject($"Cliente_Sentado_{c + 1}");
                        patron.transform.SetParent(ch.transform, false);
                        patron.transform.localPosition = Vector3.zero;

                        Material sk = patronSkins[pSeed % patronSkins.Length];
                        Material sh = patronShirts[pSeed % patronShirts.Length];

                        AddPartCube(patron.transform, "Tronco", new Vector3(0f, 0.78f, -0.04f), new Vector3(0.38f, 0.48f, 0.22f), sh);
                        AddPartSphere(patron.transform, "Cabeca", new Vector3(0f, 1.16f, -0.02f), new Vector3(0.22f, 0.24f, 0.22f), sk);
                        AddPartCube(patron.transform, "Coxas", new Vector3(0f, 0.50f, 0.14f), new Vector3(0.34f, 0.14f, 0.42f), matPatronPants);
                        AddPartCube(patron.transform, "Perna_E", new Vector3(-0.10f, 0.24f, 0.30f), new Vector3(0.12f, 0.44f, 0.12f), matPatronPants);
                        AddPartCube(patron.transform, "Perna_D", new Vector3( 0.10f, 0.24f, 0.30f), new Vector3(0.12f, 0.44f, 0.12f), matPatronPants);
                        AddPartCube(patron.transform, "Braco_E", new Vector3(-0.22f, 0.76f, 0.16f), new Vector3(0.10f, 0.10f, 0.38f), sk);
                        AddPartCube(patron.transform, "Braco_D", new Vector3( 0.22f, 0.76f, 0.16f), new Vector3(0.10f, 0.10f, 0.38f), sk);
                    }
                }
            }
        }
    }

    // =========================================================================
    // MÁSCARA DE EMISSÃO NOTURNA DAS JANELAS DA AVENIDA RIO BRANCO
    // =========================================================================

    /// <summary>
    /// Gera máscara de emissão noturna em grade 5x5 (25 janelas individuais por repetição):
    /// - isRioBranco=true: ~56% das janelas acesas organicamente (boulevard vibrante, sem virar bloco sólido!)
    /// - isRioBranco=false: EXATAMENTE 20% das janelas de cada prédio (5 de 25, espalhadas 1 por andar!)
    /// </summary>
    private static Texture2D CreateWindowEmissionMaskGrid(string fileName, bool isRioBranco)
    {
        string path = $"{GEN_DIR}/{fileName}";
        int W = 512, H = 512;
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);

        for (int py = 0; py < H; py++)
        {
            int cellY = (py * 5) / H; // 0..4
            int y = ((py * 5) % H) * 256 / H;
            for (int px = 0; px < W; px++)
            {
                int cellX = (px * 5) / W; // 0..4
                int x = ((px * 5) % W) * 256 / W;

                Color c = Color.black; // Paredes, molduras e janelas apagadas = preto puro

                bool cellLit;
                if (isRioBranco)
                {
                    // ~56% (14 de 25 janelas) acesas de forma orgânica na Av. Rio Branco
                    int h = (cellX * 13 + cellY * 29 + 7) % 25;
                    cellLit = (h < 14);
                }
                else
                {
                    // EXATAMENTE 20% (5 de 25 janelas) — 1 janela aleatória por andar/coluna!
                    cellLit = (cellX == 0 && cellY == 0) ||
                              (cellX == 3 && cellY == 1) ||
                              (cellX == 1 && cellY == 2) ||
                              (cellX == 4 && cellY == 3) ||
                              (cellX == 2 && cellY == 4);
                }

                if (cellLit)
                {
                    bool inGlassX = (x >= 68 && x <= 188);
                    bool inGlassY = (y >= 50 && y <= 198);
                    float archDx = (x - 128f) / 60f;
                    float archDy = (y - 175f) / 28f;
                    bool inArchGlass = (y > 175) ? (archDx * archDx + archDy * archDy <= 1.0f && inGlassX) : inGlassY;

                    if (inGlassX && inArchGlass)
                    {
                        bool mullion = (Mathf.Abs(x - 128) <= 4) || (Mathf.Abs(y - 125) <= 4) || (Mathf.Abs(y - 172) <= 3);
                        if (!mullion)
                        {
                            float vGrad = Mathf.Lerp(0.72f, 1.0f, (y - 50f) / 148f);
                            // Alterna suavemente entre luz quente âmbar e luz branca-morna de apartamento/escritório
                            bool coolTone = ((cellX + cellY) % 3 == 0);
                            c = coolTone
                                ? new Color(0.95f * vGrad, 0.94f * vGrad, 0.82f * vGrad, 1f)
                                : new Color(1.00f * vGrad, 0.85f * vGrad, 0.54f * vGrad, 1f);
                        }
                    }
                }
                tex.SetPixel(px, py, c);
            }
        }

        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null)
        {
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // =========================================================================
    // CAMADA 06: DADOS ABERTOS OFICIAIS DA PREFEITURA DO RECIFE (GIS 1:1)
    // Postes de Iluminação 2025, Semáforos CTTU, Paraciclos, Bike PE e Árvores
    // =========================================================================

    [System.Serializable]
    private class OpenDataLamp
    {
        public float ux;
        public float uz;
        public string address;
        public string pole_type;
        public bool is_led;
        public bool is_rio_branco;
    }

    [System.Serializable]
    private class OpenDataTrafficLight
    {
        public float ux;
        public float uz;
        public string location;
    }

    [System.Serializable]
    private class OpenDataPointItem
    {
        public float ux;
        public float uz;
        public string name;
    }

    [System.Serializable]
    private class OpenDataTree
    {
        public float ux;
        public float uz;
        public string species;
        public bool is_heritage;
    }

    [System.Serializable]
    private class OpenDataGisPayload
    {
        public List<OpenDataLamp> street_lamps;
        public List<OpenDataTrafficLight> traffic_lights;
        public List<OpenDataPointItem> bike_racks;
        public List<OpenDataPointItem> bike_stations;
        public List<OpenDataTree> trees;
    }

    private static void BuildOpenDataUrbanLayer(Transform parent, Shader stdShader, RecifeNightLightingController nightCtrl, Material matTreeTrunk, Material matTreeCrown)
    {
        string gisPath = "Assets/Recife3D/recife_open_data_gis.json";
        if (!File.Exists(gisPath))
        {
            Debug.LogWarning("[RecifeVR] Arquivo recife_open_data_gis.json não encontrado; pulando camada GIS da Prefeitura.");
            return;
        }

        OpenDataGisPayload gis = JsonUtility.FromJson<OpenDataGisPayload>(File.ReadAllText(gisPath));
        if (gis == null) return;

        // Materiais compartilhados (GPU Instancing habilitado para manter 72–90 FPS no Meta Quest 3S!)
        Material matPoleMetal = CreateSavedMaterial("Mat_PCR_Poste_Metal", stdShader, new Color(0.20f, 0.22f, 0.24f), null, 0.45f, 0.65f);
        Material matPoleConcrete = CreateSavedMaterial("Mat_PCR_Poste_Concreto", stdShader, new Color(0.62f, 0.62f, 0.60f), null, 0.18f);
        Material matLampLed = CreateSavedMaterial("Mat_PCR_Luminaria_LED", stdShader, new Color(0.85f, 0.88f, 0.90f), null, 0.85f);
        Material matLampSodium = CreateSavedMaterial("Mat_PCR_Luminaria_Sodio", stdShader, new Color(0.88f, 0.82f, 0.72f), null, 0.80f);
        Material matBikeOrange = CreateSavedMaterial("Mat_PCR_BikePE_Laranja", stdShader, new Color(0.95f, 0.42f, 0.08f), null, 0.45f);
        Material matRackSteel = CreateSavedMaterial("Mat_PCR_Paraciclo_Aco", stdShader, new Color(0.75f, 0.78f, 0.80f), null, 0.70f, 0.80f);
        Material matSemYellow = CreateSavedMaterial("Mat_PCR_Semaforo_Amarelo", stdShader, new Color(0.94f, 0.78f, 0.10f), null, 0.40f);
        Material matSemRed = CreateSavedMaterial("Mat_PCR_Semaforo_Foco_Vermelho", stdShader, new Color(0.95f, 0.12f, 0.10f), null, 0.80f);
        Material matSemAmb = CreateSavedMaterial("Mat_PCR_Semaforo_Foco_Amarelo", stdShader, new Color(0.95f, 0.82f, 0.10f), null, 0.80f);
        Material matSemGrn = CreateSavedMaterial("Mat_PCR_Semaforo_Foco_Verde", stdShader, new Color(0.10f, 0.92f, 0.32f), null, 0.80f);

        // Textura radial suave para as poças de luz no chão sob TODOS os postes (100% globais e independentes do jogador!)
        Texture2D radialLightTex = CreateRadialLightPoolTexture();
        Shader spriteShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? stdShader;
        Material matPoolLed = CreateSavedMaterial("Mat_PCR_LightPool_LED", spriteShader, new Color(1.0f, 0.95f, 0.82f, 0.34f), radialLightTex, 0.1f);
        Material matPoolSodium = CreateSavedMaterial("Mat_PCR_LightPool_Sodio", spriteShader, new Color(1.0f, 0.72f, 0.30f, 0.34f), radialLightTex, 0.1f);
        matPoolLed.enableInstancing = true;
        matPoolSodium.enableInstancing = true;

        matPoleMetal.enableInstancing = true;
        matPoleConcrete.enableInstancing = true;
        matLampLed.enableInstancing = true;
        matLampSodium.enableInstancing = true;
        matBikeOrange.enableInstancing = true;
        matRackSteel.enableInstancing = true;
        matSemRed.enableInstancing = true;
        matSemAmb.enableInstancing = true;
        matSemGrn.enableInstancing = true;

        nightCtrl.lampLedMaterial = matLampLed;
        nightCtrl.lampSodiumMaterial = matLampSodium;
        nightCtrl.lampGroundPoolLedMaterial = matPoolLed;
        nightCtrl.lampGroundPoolSodiumMaterial = matPoolSodium;
        nightCtrl.trafficRedMaterial = matSemRed;
        nightCtrl.trafficYellowMaterial = matSemAmb;
        nightCtrl.trafficGreenMaterial = matSemGrn;
        nightCtrl.lampLightPositions.Clear();
        nightCtrl.lampIsLedFlags.Clear();

        GameObject lightPoolsRoot = new GameObject("PCR_Pocas_De_Luz_Chao_Globais");
        lightPoolsRoot.transform.SetParent(parent, false);
        nightCtrl.lampLightPoolsContainer = lightPoolsRoot;

        // 1. POSTES DE ILUMINAÇÃO PÚBLICA REAIS (PCR 2025 — TODA A ILHA DO RECIFE!)
        // Eixo exato da Avenida Rio Branco (Marco Zero -> Cais do Apolo, largura 18m)
        Vector2 rbStart = new Vector2(-40.22f, 11.07f);
        Vector2 rbEnd = new Vector2(-292.40f, 83.52f);
        Vector2 rbDir = (rbEnd - rbStart).normalized;
        Vector2 rbNormal = new Vector2(-rbDir.y, rbDir.x); // Perpendicular apontando para as calçadas laterais
        float rbLength = Vector2.Distance(rbStart, rbEnd);

        GameObject lampsRoot = new GameObject("PCR_Postes_Iluminacao_Publica");
        lampsRoot.transform.SetParent(parent, false);

        // 1A. Fileiras alinhadas nas DUAS CALÇADAS LATERAIS da Avenida Rio Branco (±8.4m do eixo, a cada 24m — ZERO postes no meio da rua!)
        int rbSidewalkPoles = 0;
        for (float d = 14f; d <= rbLength - 14f; d += 24f)
        {
            Vector2 centerPt = rbStart + rbDir * d;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 sidePt = centerPt + rbNormal * (8.4f * side);
                rbSidewalkPoles++;
                GameObject pole = new GameObject($"Poste_RioBranco_Calcada_{rbSidewalkPoles}");
                pole.transform.SetParent(lampsRoot.transform, false);
                pole.transform.position = new Vector3(sidePt.x, 0.14f, sidePt.y);

                float poleH = 5.6f;
                AddPartCylinder(pole.transform, "Haste_Poste", new Vector3(0f, poleH * 0.5f, 0f), new Vector3(0.18f, poleH * 0.5f, 0.18f), matPoleMetal);
                AddPartSphere(pole.transform, "Globo_Luminaria", new Vector3(0f, poleH + 0.25f, 0f), new Vector3(0.55f, 0.55f, 0.55f), matLampLed);

                AddGroundLightPool(lightPoolsRoot.transform, sidePt.x, sidePt.y, 16f, matPoolLed);
                nightCtrl.lampLightPositions.Add(new Vector3(sidePt.x, poleH + 0.15f, sidePt.y));
                nightCtrl.lampIsLedFlags.Add(true);
            }
        }

        // 1B. Postes oficiais da PCR 2025 no restante da Ilha do Recife (filtrando o corredor da Av. Rio Branco para não duplicar no meio da rua!)
        int islandPoles = 0;
        if (gis.street_lamps != null)
        {
            for (int i = 0; i < gis.street_lamps.Count; i++)
            {
                var lp = gis.street_lamps[i];
                Vector2 pt = new Vector2(lp.ux, lp.uz);

                // Calcula distância até o eixo central da Avenida Rio Branco
                float proj = Mathf.Clamp(Vector2.Dot(pt - rbStart, rbDir), 0f, rbLength);
                Vector2 closest = rbStart + rbDir * proj;
                if (Vector2.Distance(pt, closest) < 15.0f) continue; // Corredor da Av. Rio Branco já tem os postes perfeitos na calçada!

                // Remove excesso de postes na esplanada circular da Rosa dos Ventos / Marco Zero (iluminada por luzes invisíveis brancas e amarelas!)
                if (Vector2.Distance(pt, new Vector2(2f, 0f)) < 32.0f) continue;

                // Evita postes sobre a lâmina d'água a Leste do Cais do Marco Zero (X > 24.8m entre Z = -65m e Z = +102m)
                if (lp.ux > 24.8f && lp.uz > -65f && lp.uz < 102f) continue;

                islandPoles++;
                GameObject pole = new GameObject($"Poste_PCR_{islandPoles}");
                pole.transform.SetParent(lampsRoot.transform, false);
                pole.transform.position = new Vector3(lp.ux, 0.14f, lp.uz);

                Material bulbMat = lp.is_led ? matLampLed : matLampSodium;
                Material poolMat = lp.is_led ? matPoolLed : matPoolSodium;
                float poleH = 7.2f;

                AddPartCylinder(pole.transform, "Haste_Poste", new Vector3(0f, poleH * 0.5f, 0f), new Vector3(0.18f, poleH * 0.5f, 0.18f), matPoleConcrete);
                AddPartCube(pole.transform, "Braco_Luminaria", new Vector3(0.55f, poleH - 0.1f, 0f), new Vector3(1.1f, 0.10f, 0.10f), matPoleConcrete);
                AddPartCube(pole.transform, "Luminaria_Lampada", new Vector3(1.05f, poleH - 0.18f, 0f), new Vector3(0.55f, 0.16f, 0.30f), bulbMat);

                AddGroundLightPool(lightPoolsRoot.transform, lp.ux + 0.9f, lp.uz, 14f, poolMat);
                nightCtrl.lampLightPositions.Add(new Vector3(lp.ux, poleH + 0.15f, lp.uz));
                nightCtrl.lampIsLedFlags.Add(lp.is_led);
            }
            Debug.Log($"[RecifeVR] Instanciados {rbSidewalkPoles} postes nas calçadas da Av. Rio Branco + {islandPoles} postes oficiais PCR no restante da ilha (todos com poça de luz global).");
        }

        // 1C. Iluminação leve na borda da Rosa dos Ventos / Marco Zero (sem ofuscar as cores do desenho de Cícero Dias!)
        AddGroundLightPool(lightPoolsRoot.transform, -18.0f,  16.0f, 22.0f, matPoolSodium);  // Brilho suave na borda Noroeste
        AddGroundLightPool(lightPoolsRoot.transform,  20.0f, -15.0f, 22.0f, matPoolSodium);  // Brilho suave na borda Sudeste

        // 2. SEMÁFOROS OFICIAIS CTTU (COM FOCOS VERMELHO / AMARELO / VERDE ATIVOS EM TODA A ILHA!)
        if (gis.traffic_lights != null)
        {
            GameObject semRoot = new GameObject($"PCR_Semaforos_CTTU_{gis.traffic_lights.Count}");
            semRoot.transform.SetParent(parent, false);

            for (int i = 0; i < gis.traffic_lights.Count; i++)
            {
                var tl = gis.traffic_lights[i];
                GameObject sObj = new GameObject($"Semaforo_CTTU_{i + 1}_{SanitizeName(tl.location)}");
                sObj.transform.SetParent(semRoot.transform, false);
                sObj.transform.position = new Vector3(tl.ux, 0.14f, tl.uz);

                AddPartCylinder(sObj.transform, "Coluna_Semaforo", new Vector3(0f, 2.75f, 0f), new Vector3(0.20f, 2.75f, 0.20f), matPoleMetal);
                AddPartCube(sObj.transform, "Braco_Semaforo", new Vector3(1.4f, 5.2f, 0f), new Vector3(2.8f, 0.16f, 0.16f), matPoleMetal);
                AddPartCube(sObj.transform, "Caixa_Focos", new Vector3(2.5f, 4.7f, 0f), new Vector3(0.45f, 1.30f, 0.36f), matSemYellow);
                AddPartSphere(sObj.transform, "Foco_Vermelho", new Vector3(2.5f, 5.10f, 0.20f), new Vector3(0.24f, 0.24f, 0.12f), matSemRed);
                AddPartSphere(sObj.transform, "Foco_Amarelo", new Vector3(2.5f, 4.70f, 0.20f), new Vector3(0.24f, 0.24f, 0.12f), matSemAmb);
                AddPartSphere(sObj.transform, "Foco_Verde", new Vector3(2.5f, 4.30f, 0.20f), new Vector3(0.24f, 0.24f, 0.12f), matSemGrn);
            }
        }

        // 3. PARACICLOS OFICIAIS (50) & ESTAÇÕES BIKE PE (10)
        if (gis.bike_racks != null)
        {
            GameObject racksRoot = new GameObject($"PCR_Paraciclos_{gis.bike_racks.Count}");
            racksRoot.transform.SetParent(parent, false);
            for (int i = 0; i < gis.bike_racks.Count; i++)
            {
                var rk = gis.bike_racks[i];
                if (rk.ux > 24.8f && rk.uz > -65f && rk.uz < 102f) continue;
                GameObject rObj = new GameObject($"Paraciclo_PCR_{i + 1}");
                rObj.transform.SetParent(racksRoot.transform, false);
                rObj.transform.position = new Vector3(rk.ux, 0.15f, rk.uz);
                AddPartCube(rObj.transform, "Arco_Paraciclo", new Vector3(0f, 0.45f, 0f), new Vector3(0.85f, 0.75f, 0.10f), matRackSteel);
            }
        }

        if (gis.bike_stations != null)
        {
            GameObject stRoot = new GameObject($"PCR_Estacoes_BikePE_{gis.bike_stations.Count}");
            stRoot.transform.SetParent(parent, false);
            for (int i = 0; i < gis.bike_stations.Count; i++)
            {
                var bs = gis.bike_stations[i];
                GameObject bObj = new GameObject($"Estacao_BikePE_{i + 1}_{SanitizeName(bs.name)}");
                bObj.transform.SetParent(stRoot.transform, false);
                bObj.transform.position = new Vector3(bs.ux, 0.15f, bs.uz);
                AddPartCube(bObj.transform, "Totem_BikePE", new Vector3(-2.6f, 1.15f, 0f), new Vector3(0.45f, 2.3f, 0.25f), matBikeOrange);
                AddPartCube(bObj.transform, "Base_Estacao_Bikes", new Vector3(0f, 0.08f, 0f), new Vector3(5.2f, 0.16f, 0.9f), matRackSteel);
            }
        }

        // 4. ÁRVORES TOMBADAS / GEORREFERENCIADAS
        if (gis.trees != null)
        {
            GameObject trRoot = new GameObject($"PCR_Arvores_Georreferenciadas_{gis.trees.Count}");
            trRoot.transform.SetParent(parent, false);
            for (int i = 0; i < gis.trees.Count; i++)
            {
                var tr = gis.trees[i];
                if (tr.ux > 24.8f && tr.uz > -65f && tr.uz < 102f) continue;
                GameObject tObj = new GameObject($"Arvore_PCR_{i + 1}_{SanitizeName(tr.species)}");
                tObj.transform.SetParent(trRoot.transform, false);
                tObj.transform.position = new Vector3(tr.ux, 0.14f, tr.uz);
                float trunkScale = tr.is_heritage ? 1.4f : 0.45f;
                float crownScale = tr.is_heritage ? 9.5f : 4.5f;
                AddPartCylinder(tObj.transform, "Tronco", new Vector3(0f, 3.0f, 0f), new Vector3(trunkScale, 3.0f, trunkScale), matTreeTrunk);
                AddPartSphere(tObj.transform, "Copa", new Vector3(0f, 6.8f, 0f), new Vector3(crownScale, crownScale * 0.7f, crownScale), matTreeCrown);
            }
        }
    }

    private static void AddGroundLightPool(Transform parent, float x, float z, float diameter, Material poolMat)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = "Poca_Luz_Chao";
        q.transform.SetParent(parent, false);
        q.transform.position = new Vector3(x, 0.23f, z);
        q.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        q.transform.localScale = new Vector3(diameter, diameter, 1f);
        UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
        q.GetComponent<Renderer>().sharedMaterial = poolMat;
    }

    private static Texture2D CreateRadialLightPoolTexture()
    {
        string path = $"{GEN_DIR}/Tex_PCR_LightPool_Radial.png";
        int S = 128;
        Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
        float half = S * 0.5f;

        for (int y = 0; y < S; y++)
        {
            for (int x = 0; x < S; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a; // Falloff radial suave e natural
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null)
        {
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
