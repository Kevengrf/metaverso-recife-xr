using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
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

    private static int startupGuardFrames = 0;

    static RecifeVRSceneSetup()
    {
        EditorApplication.delayCall += AutoBuildIfNeeded;
        EditorApplication.update += EnsureMainSceneAndCameraOnStartup;
    }

    private static void EnsureMainSceneAndCameraOnStartup()
    {
        if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.update -= EnsureMainSceneAndCameraOnStartup;
            return;
        }

        startupGuardFrames++;
        if (startupGuardFrames < 4) return; // Aguarda eventual restauração de Temp/__Backupscenes terminar

        EditorApplication.update -= EnsureMainSceneAndCameraOnStartup;
        if (!File.Exists(SCENE_PATH)) return;

        var active = EditorSceneManager.GetActiveScene();
        Camera anyCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
        if (active.path != SCENE_PATH || anyCam == null || !anyCam.enabled || anyCam.targetTexture != null)
        {
            EditorSceneManager.OpenScene(SCENE_PATH, OpenSceneMode.Single);
            anyCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (anyCam != null)
            {
                anyCam.targetTexture = null;
                anyCam.targetDisplay = 0;
                anyCam.enabled = true;
                anyCam.gameObject.SetActive(true);
            }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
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
        ConfigureUrpPipelineAssets();

        CityDatabasePayload db = JsonUtility.FromJson<CityDatabasePayload>(File.ReadAllText(DB_JSON_PATH));
        if (db == null || db.buildings == null)
        {
            Debug.LogError("[RecifeVR] Falha ao desserializar city_database_unity.json");
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 1. Iluminação Solar Tropical do Recife + Ambiente
        SetupLightingAndSky();

        // 2. Gerar Texturas Arquitetônicas & Mapas Normais PBR para URP (Janelas, Cornijas, Calçamento, Rosa dos Ventos)
        Shader stdShader = RecifeShaderHelper.GetLitShader();
        Texture2D facadeTex = CreateArchitecturalFacadeTexture();
        Texture2D rioBrancoEmissionMask = CreateWindowEmissionMaskGrid("Tex_RioBranco_WindowEmissionMask.png", true);
        Texture2D island20pctEmissionMask = CreateWindowEmissionMaskGrid("Tex_Ilha_WindowEmissionMask_20pct.png", false);
        Texture2D cobbleTex = CreateCobblestoneTexture();
        Texture2D cobbleNormal = CreateNormalMapFromTexture(cobbleTex, "Tex_Paralelepipedo_Recife_Normal.png", 2.4f);
        string realRosaPath = $"{GEN_DIR}/Tex_Rosa_Dos_Ventos_Cicero_Dias_Real.png";
        AssetDatabase.ImportAsset(realRosaPath, ImportAssetOptions.ForceUpdate);
        Texture2D rosaTex = AssetDatabase.LoadAssetAtPath<Texture2D>(realRosaPath) ?? CreateRosaDosVentosTexture();
        Texture2D rosaNormal = CreateNormalMapFromTexture(rosaTex, "Tex_RosaDosVentos_Normal.png", 1.3f);
        Texture2D wavesRioBrancoTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_AvRioBranco_PedraPortuguesa_Waves.png");
        List<Material> rioBrancoLitMaterials = new List<Material>();

        Material matIslandGround = CreateSavedMaterial("Mat_Chao_Ilha_Paralelepipedo", stdShader, new Color(0.68f, 0.66f, 0.62f), cobbleTex, 0.16f);
        matIslandGround.mainTextureScale = new Vector2(1.4f, 1.4f);
        ApplyNormalMapWithScale(matIslandGround, cobbleNormal, 0.55f);

        Material matAsphalt = CreateSavedMaterial("Mat_Via_Asfalto_Recife", stdShader, new Color(0.18f, 0.19f, 0.22f), null, 0.28f);
        Material matPedestrian = CreateSavedMaterial("Mat_Via_Pedra_Historica", stdShader, new Color(0.56f, 0.53f, 0.48f), cobbleTex, 0.24f);
        matPedestrian.mainTextureScale = new Vector2(1.8f, 1.8f);
        ApplyNormalMapWithScale(matPedestrian, cobbleNormal, 0.72f);

        // Paralelepípedo cinza real (UV planar mundial = sentido infinito perfeitamente ordenado em todos os cruzamentos!)
        Texture2D internalCobbleTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Paralelepipedo_RuaInterna_Real.png");
        if (internalCobbleTex != null) { internalCobbleTex.anisoLevel = 8; internalCobbleTex.mipMapBias = -0.35f; }
        if (cobbleTex != null) { cobbleTex.anisoLevel = 8; cobbleTex.mipMapBias = -0.35f; }
        Texture2D internalCobbleNrm = CreateNormalMapFromTexture(internalCobbleTex ?? cobbleTex, "Tex_Paralelepipedo_RuaInterna_Normal.png", 2.8f);
        Material matInternalCobble = CreateSavedMaterial(
            "Mat_Via_Paralelepipedo_RuasInternas_Real",
            stdShader,
            new Color(0.82f, 0.82f, 0.82f),
            internalCobbleTex != null ? internalCobbleTex : cobbleTex,
            0.26f);
        matInternalCobble.mainTextureScale = Vector2.one;
        ApplyNormalMapWithScale(matInternalCobble, internalCobbleNrm, 0.82f);

        Texture2D tijolinhoRioBrancoTex = CreateInterlockingTijolinhoTexture();
        if (tijolinhoRioBrancoTex != null) { tijolinhoRioBrancoTex.anisoLevel = 8; tijolinhoRioBrancoTex.mipMapBias = -0.35f; }
        Texture2D tijolinhoNrm = CreateNormalMapFromTexture(tijolinhoRioBrancoTex, "Tex_AvRioBranco_Tijolinho_Normal.png", 2.2f);
        Material matRioBranco = CreateSavedMaterial("Mat_AvRioBranco_Boulevard_Tijolinhos", stdShader, Color.white, tijolinhoRioBrancoTex, 0.22f);
        if (matRioBranco.mainTexture != null)
        {
            matRioBranco.mainTexture.anisoLevel = 8;
            matRioBranco.mainTextureScale = Vector2.one; // UV planar contínuo alinhado aos tijolinhos da Av. Rio Branco!
        }
        ApplyNormalMapWithScale(matRioBranco, tijolinhoNrm, 0.65f);

        CreateProceduralWaterTextures(out Texture2D waterAlbedoTex, out Texture2D waterNormalTex);
        Material matWater = CreateSavedMaterial("Mat_Rio_Capibaribe_Estuario", stdShader, Color.white, waterAlbedoTex, 0.90f, 0.24f);
        matWater.mainTextureScale = new Vector2(85f, 85f);
        if (waterNormalTex != null && matWater.HasProperty("_BumpMap"))
        {
            matWater.SetTexture("_BumpMap", waterNormalTex);
            matWater.SetTextureScale("_BumpMap", new Vector2(110f, 110f));
            matWater.SetFloat("_BumpScale", 0.92f);
            matWater.EnableKeyword("_NORMALMAP");
        }
        Material matRosa = CreateSavedMaterial("Mat_Rosa_Dos_Ventos_Cicero_Dias", stdShader, Color.white, rosaTex, 0.34f);
        ApplyNormalMapWithScale(matRosa, rosaNormal, 0.45f);
        Material matRoof = CreateSavedMaterial("Mat_Telhado_Ceramico_Recife", stdShader, new Color(0.54f, 0.28f, 0.19f), null, 0.22f);
        Material matDomeCopper = CreateSavedMaterial("Mat_Cupula_Metalica_Historica", stdShader, new Color(0.28f, 0.29f, 0.31f), null, 0.74f, 0.78f);
        Material matTreeTrunk = CreateSavedMaterial("Mat_Tronco_Palmeira_Imperial", stdShader, new Color(0.42f, 0.36f, 0.30f), null, 0.14f);
        Material matTreeCrown = CreateSavedMaterial("Mat_Copa_Arvore_Tropical", stdShader, new Color(0.18f, 0.42f, 0.20f), null, 0.18f);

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
        // Inclui o espigão Nordeste do Marco Zero (Letreiro RECIFE) e o Píer/Varanda Urbana do Cais do Sertão na orla!
        Vector2[] islandShorelinePoly = new Vector2[]
        {
            // Orla Leste (Porto / Marco Zero / Armazéns — subindo de Sul para Norte)
            new Vector2(-200f, -420f),
            new Vector2(-150f, -300f),
            new Vector2( -90f, -200f),
            new Vector2( -32f, -105f),
            new Vector2(  25.5f, -58f),
            new Vector2(  25.5f,  24f),
            new Vector2(  41.5f,  36f),  // Espigão Nordeste do Marco Zero (Letreiro RECIFE — Imagem 3)
            new Vector2(  42.0f,  52f),
            new Vector2(  56f,   112f),
            new Vector2(  95f,   165f),
            new Vector2( 112f,   215f),  // Borda do Gramado em X do Cais do Sertão
            new Vector2( 148f,   238f),  // Avanço do Píer / Varanda Urbana do Museu Cais do Sertão (Círculo Imagem 4)
            new Vector2( 156f,   392f),  // Extremidade Norte do Píer Cais do Sertão / Receita Federal
            new Vector2( 175f,   425f),
            new Vector2( 205f,   520f),
            new Vector2( 205f,   740f),
            new Vector2( 170f,  1090f),
            // Orla Oeste (Rio Capibaribe / Cais do Apolo / Mangue — sempre à Oeste de TODOS os prédios para ZERO vazamento de água!)
            new Vector2(-185f,  1120f),
            new Vector2(-212f,  1020f), // Orla Prefeitura do Recife (Oeste de x=-191)
            new Vector2(-218f,   820f), // Orla TRT-6 / TRF5 Norte (Oeste de x=-202)
            new Vector2(-248f,   560f),
            new Vector2(-256f,   445f), // Oeste do TRF5 / CESAR Apolo (Oeste de x=-224)
            new Vector2(-276f,   335f), // Topo Norte da Mureta Cais do Apolo (Oeste de x=-259 PF)
            new Vector2(-290f,   220f), // Oeste do Ed. 51829399 / Polícia Federal (Oeste de x=-270)
            new Vector2(-308f,   100f), // Cabeceira Norte da Ponte Buarque de Macedo
            new Vector2(-318f,    76f), // Cabeceira Sul da Ponte Buarque de Macedo
            new Vector2(-376f,   -52f), // Cabeceira da Ponte Maurício de Nassau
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

        // Esplanada da Praça Rio Branco (Marco Zero) - Topo em Y = 0.12m (abaixo da Rosa dos Ventos Y=0.155m, acima das pistas Y=0.05m!)
        GameObject pracaMZ = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pracaMZ.name = "Esplanada_Praca_Rio_Branco_Marco_Zero";
        pracaMZ.transform.SetParent(terrainGroup.transform, false);
        pracaMZ.transform.position = new Vector3(4f, 0.06f, 6f);
        pracaMZ.transform.localScale = new Vector3(56f, 0.12f, 108f);
        pracaMZ.GetComponent<Renderer>().sharedMaterial = matPedestrian;

        // Rosa dos Ventos de Cícero Dias (Diâmetro real = 43.0m -> Raio = 21.5m em (2, 0.155, 0) — ZERO Z-fighting!)
        GameObject rosaObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rosaObj.name = "Rosa_Dos_Ventos_Cicero_Dias_43m_Km0";
        rosaObj.transform.SetParent(terrainGroup.transform, false);
        rosaObj.transform.position = new Vector3(2f, 0.145f, 0f);
        rosaObj.transform.localScale = new Vector3(43.0f, 0.025f, 43.0f);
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

        // Praça do Arsenal (Praça Artur Oscar): Projeto Paisagístico Roberto Burle Marx (sem gradis), Bares da Rua da Guia/Mamulengo/Boi Voador, Bonecos Gigantes & Sombrinhas de Frevo!
        BuildPracaDoArsenalComplete(terrainGroup.transform, stdShader);

        // Rua do Bom Jesus Completa (Antiga Rua dos Judeus): Calçadas Contínuas Leste/Oeste, Trilhos de Bonde, Palmeiras Imperiais,
        // Luminárias Coloniais, Cafeteria & Bonecos na Embaixada (183), Sinagoga Kahal Zur Israel (197-207) & Feirinha de Domingo!
        BuildRuaDoBomJesusStreetscape(terrainGroup.transform, stdShader);

        // Avenida Rio Branco Completa + Shopping Paço Alfândega / Cais da Alfândega Waterfront!
        BuildAvRioBrancoAndPacoAlfandegaStreetscapes(terrainGroup.transform, stdShader);

        // Rua da Guia Completa (Bares, Boi Voador, Barracão da Guia, As Galerias) + Avenida Marquês de Olinda Completa (Palacetes Bancários até Ponte Nassau)!
        BuildRuaDaGuiaAndMarquesOlindaStreetscapes(terrainGroup.transform, stdShader);

        // Avenida Cais do Apolo Completa (do Porto Digital até a Prefeitura do Recife nº 925: Esplanada, Calçadas, Palmeiras e Postes)!
        BuildCaisDoApoloAndPrefeituraStreetscape(terrainGroup.transform, stdShader);

        // Avenida Alfredo Lisboa Completa (Itaipava Catorze, Armazéns do Porto, Centro de Artesanato, Cais do Sertão, Moinho & Terminal) + Letreiro "RECIFE" no Marco Zero!
        BuildAvAlfredoLisboaStreetscapeAndMarcoZeroSign(terrainGroup.transform, stdShader, rioBrancoLitMaterials);

        // Praça Tiradentes (Canteiros, Piso em X, Monumento, Árvores e Luminárias) + Gramado de Futebol & Quadra Poliesportiva Azul!
        BuildTiradentesGramadoAndMalakoffWallStreetscape(terrainGroup.transform, stdShader);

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

            // Ao lado do Banco do Brasil não existe rua aberta ao público (espaço/pátio fechado!) — Travessa do Apolo não deve abrir ali
            if (st.name == "Travessa do Apolo") continue;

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
                                st.name.Contains("Cais da Alfândega") ||
                                st.name.Contains("Cais da Alfandega") ||
                                st.name.Contains("Ponte") ||
                                st.name.Contains("Rio Branco") ||
                                st.name.Contains("Marco Zero") ||
                                st.highway_type == "primary" ||
                                st.highway_type == "secondary" ||
                                st.highway_type == "trunk";

            bool isInternalCobble = !isMainAvenue && st.highway_type != "footway" && st.highway_type != "cycleway" && st.highway_type != "path";
            bool isPed = st.highway_type == "pedestrian" || st.surface == "paving_stones" || st.surface == "sett" || st.surface == "cobblestone" || st.name.Contains("Rio Branco") || st.name.Contains("Bom Jesus") || st.name.Contains("Moeda") || st.name.Contains("Barbosa Lima");
            // Hierarquia rigorosa de altura Y (>= 2.5cm de diferença entre pista, paralelepípedo, pedonal e calçadas — ZERO piscamento/Z-fighting!):
            // Asfalto carroçável Y=0.04 | Paralelepípedo carroçável Y=0.07 | Pedonal histórico Y=0.105 | Rio Branco Y=0.13 | Pontes Y=0.22
            float yOffset = st.name.Contains("Ponte") ? 0.22f
                          : (st.name.Contains("Rio Branco") ? 0.132f
                          : (isPed ? 0.105f : (isInternalCobble ? 0.070f : 0.042f)));

            // TODAS as ruas usam UV planar mundial contínuo para rejunte/pedra alinhados sem esticar nem cintilar!
            bool usePlanarUv = isInternalCobble || isPed || st.name.Contains("Rio Branco");
            Mesh roadMesh = BuildStreetRibbonMesh(st, yOffset, usePlanarUv, st.name.Contains("Rio Branco") ? 0.44f : 0.36f);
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

            // Ignora a "vareta" geométrica fina do OSM (osm=372106203) porque a escultura 32m de Brennand fica nessa exata coordenada!
            if (b.osm_id == 372106203) continue;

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

            // Tratamento arquitetônico especial 1:1 para o Edifício Sede do Banco do Brasil / Ponto BB Edifício Capiba (OSM 371960106 — Posição Exata no Lote Q165!)
            if (b.osm_id == 371960106)
            {
                bObj.name = "[Q165] Av. Rio Branco, 240 - Edifício Sede do Banco do Brasil / Ponto BB Edifício Capiba (1960 — Posição Exata 1:1)";
                meta.buildingName = "Edifício Sede do Banco do Brasil / Ponto BB — Edifício Capiba (Rubem Serra 1960 · Mural Paulo Werneck)";
                meta.streetName = "Avenida Rio Branco";
                meta.houseNumber = "240";
                meta.quadraOficial = 165;
                meta.yearBuilt = "1960";
                meta.estimatedFloors = 16;
                meta.heightMainMeters = 65.03f;
                meta.heightMaxDomeOrTowerMeters = 66.78f;
                meta.architecturalStyle = "Modernismo Brasileiro (Rubem de Almeida Serra, Azulejos Paulo Werneck, Fitas de Vidro, Pastilhas Azuis & Ponto BB Capiba)";
                BuildBancoDoBrasilBuilding(bObj, b, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para a Associação Comercial de Pernambuco — ACP (OSM 371959971 — Polígono Exato Q180!)
            if (b.osm_id == 371959971)
            {
                bObj.name = "[Q180] Av. Alfredo Lisboa, 18 - Associação Comercial de Pernambuco / Palácio do Comércio (1915 — Lote Exato 1:1)";
                meta.buildingName = "Associação Comercial de Pernambuco - ACP / Palácio do Comércio (1915 — Av. Alfredo Lisboa, 18)";
                meta.streetName = "Avenida Alfredo Lisboa";
                meta.houseNumber = "18";
                meta.quadraOficial = 180;
                meta.yearBuilt = "1915";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 18.30f;
                meta.heightMaxDomeOrTowerMeters = 27.80f;
                meta.architecturalStyle = "Ecletismo Beaux-Arts (Torres Cilíndricas Gêmeas em Cúpula de Zinco, Marquise de Madeira, Janela Tripla e Frontão Alado)";
                BuildAssociacaoComercialBuilding(bObj, b, localPoly, db.buildings, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para o SHOPPING PAÇO ALFÂNDEGA (OSM 51816217) e IGREJA DA MADRE DE DEUS (OSM 371794215)!
            if (b.osm_id == 51816217)
            {
                bObj.name = "[Q271] Rua da Alfândega, 35 - Shopping Paço Alfândega (Convento dos Oratorianos 1732 / Office Mall, 16.3m)";
                meta.buildingName = "Shopping Paço Alfândega (Antigo Convento dos Oratorianos / Alfândega 1732 — Cais da Alfândega)";
                meta.streetName = "Rua da Alfândega";
                meta.houseNumber = "35";
                meta.quadraOficial = 271;
                meta.yearBuilt = "1732 / Restauro 2002";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 16.33f;
                meta.heightMaxDomeOrTowerMeters = 18.80f;
                meta.architecturalStyle = "Arquitetura Colonial Conventual & Office Mall Contemporâneo (Arcarias Coloniais, Clarabóia Central de Vidro e Pórtico no Capibaribe)";
                BuildShoppingPacoAlfandegaBuilding(bObj, b, localPoly, db.buildings, stdShader, matRoof, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            if (b.osm_id == 371794215)
            {
                bObj.name = "[Q270] Rua Madre de Deus, 100 - Igreja da Madre de Deus (Barroco 1709, Torres 25.9m)";
                meta.buildingName = "Igreja da Madre de Deus (Barroco Pernambucano 1709 — Tombada IPHAN)";
                BuildIgrejaMadreDeDeusBuilding(bObj, b, localPoly, stdShader, matRoof, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // PREFEITURA DO RECIFE — PALÁCIO CAPIBARIBE ANTÔNIO FARIAS (Cais do Apolo, 925 — Torre 17 Pavimentos ~60m + Embasamentos!)
            if (b.osm_id == 371964355 || b.osm_id == 587879306 || b.osm_id == 371964356)
            {
                bool isMainTower = (b.osm_id == 371964355);
                bObj.name = isMainTower
                    ? "[Q011] Av. Cais do Apolo, 925 - Prefeitura do Recife (Palácio Capibaribe Antônio Farias, 60m)"
                    : $"[Q011] Av. Cais do Apolo, 925 - Prefeitura do Recife (Anexo Embasamento {b.osm_id})";
                meta.buildingName = "Palácio Capibaribe Antônio Farias — Sede da Prefeitura do Recife (Jorge Martins Jr., 1975 · 17 Pav.)";
                meta.streetName = "Avenida Cais do Apolo";
                meta.houseNumber = "925";
                meta.yearBuilt = "1975";
                meta.estimatedFloors = isMainTower ? 17 : 2;
                meta.heightMainMeters = isMainTower ? 60.0f : 10.5f;
                meta.heightMaxDomeOrTowerMeters = isMainTower ? 63.5f : 10.5f;
                meta.architecturalStyle = "Modernismo Cívico Brasileiro (Torre 17 Pavimentos, Pilotis Monumentais, Brises Verticais & Cortinas de Vidro)";
                BuildPrefeituraRecifeBuilding(bObj, b, localPoly, isMainTower, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // TRIBUNAL REGIONAL FEDERAL DA 5ª REGIÃO — TRF5 (Edifício Ministro Djaci Falcão, Cais do Apolo — 70.6m!)
            if (b.osm_id == 257824558)
            {
                bObj.name = "[Q011] Av. Cais do Apolo, s/n - TRF 5ª Região (Ed. Ministro Djaci Falcão, 70.6m)";
                meta.buildingName = "Tribunal Regional Federal da 5ª Região — TRF5 / Justiça Federal (Cais do Apolo)";
                meta.streetName = "Avenida Cais do Apolo";
                meta.estimatedFloors = 17;
                meta.heightMainMeters = 70.6f;
                meta.heightMaxDomeOrTowerMeters = 73.5f;
                meta.architecturalStyle = "Modernismo Institucional Corporativo (Painéis ACM Prata, Cortina de Vidro Azul-Esverdeado & Pódio Cívico)";
                BuildTrf5Building(bObj, b, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // AS DUAS ESTAÇÕES DE BRT VIA LIVRE DO CAIS DO APOLO (Estação Istmo do Recife & Estação Forte do Brum)!
            if (b.osm_id == 695755253 || b.osm_id == 695755245)
            {
                bool isForteBrum = (b.osm_id == 695755245);
                bObj.name = isForteBrum
                    ? "[BRT] Av. Cais do Apolo - Estação BRT Via Livre Forte do Brum (Prefeitura)"
                    : "[BRT] Av. Cais do Apolo - Estação BRT Via Livre Istmo do Recife";
                meta.buildingName = isForteBrum ? "Estação BRT Via Livre — Forte do Brum (Prefeitura)" : "Estação BRT Via Livre — Istmo do Recife";
                meta.streetName = "Avenida Cais do Apolo";
                meta.estimatedFloors = 1;
                meta.heightMainMeters = 4.4f;
                meta.architecturalStyle = "Infraestrutura BRT Via Livre Recife/PE (Climatizada em Vidro Temperado, Pórticos Vermelhos, Portas Automáticas & Rampas)";
                BuildEstacaoBrtViaLivreBuilding(bObj, b, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // MUSEU CAIS DO SERTÃO (Brasil Arquitetura — Armazém 10 + Bloco Amarelo-Ocre Suspenso em Cobogó Branco na Av. Alfredo Lisboa!)
            if (b.osm_id == 619552657 || b.osm_id == 619552658)
            {
                bool isMainCaisSertao = (b.osm_id == 619552657);
                bObj.name = isMainCaisSertao
                    ? "[Q026] Av. Alfredo Lisboa, s/n - Museu Cais do Sertão (Brasil Arquitetura, Cobogó Branco & Vão Livre)"
                    : "[Q026] Av. Alfredo Lisboa, s/n - Museu Cais do Sertão (Galpão Expositivo Armazém 10)";
                meta.buildingName = "Museu Cais do Sertão (Brasil Arquitetura · Armazém 10 · Cobogó & Concreto Ocre)";
                meta.streetName = "Avenida Alfredo Lisboa";
                meta.quadraOficial = 26;
                meta.yearBuilt = "2014";
                meta.estimatedFloors = isMainCaisSertao ? 4 : 2;
                meta.heightMainMeters = isMainCaisSertao ? 16.5f : 9.0f;
                meta.architecturalStyle = "Arquitetura Contemporânea Brasileira (Concreto Pigmentado Amarelo-Ocre, Manto em Cobogó Branco 1x1m e Vão Livre 65m)";
                BuildCaisDoSertaoMuseumBuilding(bObj, b, localPoly, isMainCaisSertao, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // MOINHO RECIFE BUSINESS & LIFE + MOENDO NA LAJE (Silos Cilíndricos Históricos 39m + Retrofit Vidro/Concreto + Rooftop)
            if (b.osm_id == 371961590 || b.osm_id == 371961627 || b.osm_id == 371961573 || b.osm_id == 371961512 ||
                b.osm_id == 371961572 || b.osm_id == 371961623 || b.osm_id == 371961621 || b.osm_id == 371961635 ||
                b.osm_id == 371961476 || b.osm_id == 371961486)
            {
                BuildMoinhoRecifeComplexBuilding(bObj, b, meta, localPoly, stdShader, matRoof, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // EMPREL — Empresa Municipal de Informática (Rua do Brum, 123 — Frente Praça Tiradentes / Cais do Apolo)
            if (b.osm_id == 371964305)
            {
                BuildEmprelBuilding(bObj, b, meta, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // CESAR — Centro de Estudos e Sistemas Avançados do Recife (CESAR School, Prédio Bione 220 & Sede Apolo 81)
            if (b.osm_id == 371964318 || b.osm_id == 371961581 || b.osm_id == 371961559)
            {
                BuildCesarCampusBuilding(bObj, b, meta, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // QUARTEL / CASARÕES EM L DO GRAMADO E QUADRA POLIESPORTIVA (Telhado Cerâmico Terracota 2 Águas)
            if (b.osm_id == 371964323 || b.osm_id == 371961544)
            {
                BuildQuartelGramadoRoofBuilding(bObj, b, meta, localPoly, stdShader, matRoof, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // MIRANTE DO PAÇO / EDIFÍCIO-GARAGEM PAULO MENDES DA ROCHA & MILTON BRAGA (Travessa do Amorim, 75 / Sul Alfredo Lisboa)
            if (b.osm_id == 51829359)
            {
                bObj.name = "[Q321] Travessa do Amorim, 75 - Mirante do Paço (Rooftop Panorâmico & Ed. Garagem Paulo Mendes da Rocha)";
                meta.buildingName = "Mirante do Paço (Paulo Mendes da Rocha · Rooftop 360° em Vidro & Cobertura Tensionada)";
                meta.streetName = "Avenida Alfredo Lisboa / Travessa do Amorim";
                meta.houseNumber = "75";
                meta.quadraOficial = 321;
                meta.yearBuilt = "2005 / Retrofit 2023";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 20.8f;
                meta.heightMaxDomeOrTowerMeters = 24.5f;
                meta.architecturalStyle = "Brutalismo Contemporâneo & Tensoestrutura Rooftop (Concreto Aparente, Guarda-Corpo em Vidro 2m e Membrana Tensionada)";
                BuildMiranteDoPacoBuilding(bObj, b, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // ARMAZÉNS DO PORTO, CENTRO DE ARTESANATO, ITAIPAVA CATORZE (ARMAZÉM 14) & TERMINAL MARÍTIMO DE PASSAGEIROS (AV. ALFREDO LISBOA)
            if (b.osm_id == 371960084 || b.osm_id == 51816211 || b.osm_id == 51816220 || b.osm_id == 51816221 ||
                b.osm_id == 51816249 || b.osm_id == 51816248 || b.osm_id == 846728727)
            {
                BuildAlfredoLisboaPortWarehouseBuilding(bObj, b, meta, localPoly, stdShader, matRoof, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para a Caixa Cultural Recife (OSM 371959997, 1912 - Posição Exata 1:1 no Lote + Arquitetura Neoclássica Limpa!)
            if (b.osm_id == 371959997)
            {
                bObj.name = "[Q168] Av. Alfredo Lisboa, 505 - Caixa Cultural Recife (Antigo Bank of London, 1912 — Lote Exato 1:1)";
                meta.buildingName = "Caixa Cultural Recife (Antigo Bank of London / Bolsa de Valores PE/PB — Av. Alfredo Lisboa, 505)";
                meta.streetName = "Avenida Alfredo Lisboa";
                meta.houseNumber = "505";
                meta.quadraOficial = 168;
                meta.yearBuilt = "1912";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 19.42f;
                meta.heightMaxDomeOrTowerMeters = 24.44f;
                meta.architecturalStyle = "Ecletismo Neoclássico (Colunas Caneladas, Frontão Triangular, Embasamento Rústico de Granito, Torres Circulares com Cúpulas Metálicas)";
                BuildCaixaCulturalBuilding(bObj, b, localPoly, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para a TORRE MALAKOFF (OSM 371961535, 1855 — Portão Monumental do Arsenal da Marinha, Relógio, Cúpula Astronômica e Anfiteatro)
            if (b.osm_id == 371961535)
            {
                bObj.name = "[Q120] Praça do Arsenal, s/n - Torre Malakoff (1855, Observatório Astronômico, Relógio & Anfiteatro, 29.6m)";
                meta.buildingName = "Torre Malakoff (Portão Monumental do Arsenal da Marinha & Observatório Astronômico D. Pedro II, 1855)";
                meta.streetName = "Praça do Arsenal";
                meta.houseNumber = "s/n";
                meta.quadraOficial = 120;
                meta.yearBuilt = "1855";
                meta.estimatedFloors = 5;
                meta.heightMainMeters = 11.4f;
                meta.heightMaxDomeOrTowerMeters = 29.6f;
                meta.architecturalStyle = "Arquitetura Militar Medieval & Oriental Tunisiana (Fachada Branca, Janelas Ogivais Azuis, Ameias, Relógio e Cúpula Giratória)";
                BuildTorreMalakoffMonument(bObj, stdShader);
                builtBuildings++;
                continue;
            }

            // Tratamento arquitetônico especial 1:1 para o MUSEU PAÇO DO FREVO (OSM 371960119 — Antiga Western Telegraph Company, Tombado IPHAN)
            if (b.osm_id == 371960119)
            {
                bObj.name = "[Q155] Praça do Arsenal, 91 - Museu Paço do Frevo (Antiga Western Telegraph Company, 23.5m)";
                meta.buildingName = "Paço do Frevo (Antiga Western Telegraph Company — Patrimônio Imaterial UNESCO / Tombado IPHAN)";
                meta.streetName = "Praça do Arsenal";
                meta.houseNumber = "91";
                meta.quadraOficial = 155;
                meta.yearBuilt = "1906 / Restauro 2014";
                meta.estimatedFloors = 4;
                meta.heightMainMeters = 22.7f;
                meta.heightMaxDomeOrTowerMeters = 24.2f;
                meta.architecturalStyle = "Ecletismo Neoclássico Inglês (Fachada Branca com Pilastras, Mirante Panorâmico, Estandarte Vermelho e Sombrinhas de Frevo)";
                BuildPacoDoFrevoBuilding(bObj, stdShader, rioBrancoLitMaterials);
                builtBuildings++;
                continue;
            }

            // Cores coloniais e nomes históricos fiéis dos casarões e bares ao redor da Praça do Arsenal (Rua da Guia, Bom Jesus e Observatório)
            if (b.osm_id == 371961540)
            {
                meta.buildingName = "As Galerias — Praça do Arsenal (Rua da Guia, 201)";
                meta.facadeColor = new Color(0.94f, 0.77f, 0.28f); // Amarelo ocre vibrante
            }
            else if (b.osm_id == 371961515)
            {
                meta.buildingName = "Bar Teatro Mamulengo (Ponto Tradicional de Frevo & MPB — Frente Praça do Arsenal)";
                meta.facadeColor = new Color(0.18f, 0.54f, 0.72f); // Azul-turquesa boêmio
            }
            else if (b.osm_id == 371961494)
            {
                meta.buildingName = "Restaurante e Pizzaria Boi Voador (Casarão Histórico — Praça do Arsenal)";
                meta.facadeColor = new Color(0.86f, 0.39f, 0.28f); // Terracota coral histórico
            }
            else if (b.osm_id == 371961569)
            {
                meta.buildingName = "Boteco & Petiscaria da Guia (Rua da Guia, 217 — Praça do Arsenal)";
                meta.facadeColor = new Color(0.24f, 0.58f, 0.38f); // Verde colonial
            }
            else if (b.osm_id == 605743406)
            {
                meta.buildingName = "Sobrado Colonial Colorido (Rua da Guia, 227 — Praça do Arsenal)";
                meta.facadeColor = new Color(0.89f, 0.53f, 0.50f); // Rosa colonial
            }
            else if (b.osm_id == 371961619)
            {
                meta.buildingName = "Choperia & Café do Observatório (Rua da Guia, 231)";
                meta.facadeColor = new Color(0.91f, 0.67f, 0.22f); // Mostarda dourado
            }
            else if (b.osm_id == 371961634)
            {
                meta.buildingName = "Casa / Museu dos Bonecos Gigantes (Esquina Rua do Observatório)";
                meta.facadeColor = new Color(0.22f, 0.42f, 0.76f); // Azul real festivo
            }
            else if (b.osm_id == 371960173 || b.osm_id == 371959996)
            {
                meta.buildingName = "Venda Bom Jesus — Café & Bistrô Histórico (Esquina Praça do Arsenal, 59)";
                meta.facadeColor = new Color(0.94f, 0.75f, 0.34f); // Amarelo colonial clássico
            }

            // PRÉDIO POR PRÉDIO DA RUA DO BOM JESUS (Lado Ímpar Q156 + Lado Par Q160 + Galeria Ranulpho + Despachantes):
            // Mantém as dimensões 1:1 exatas (poly_flat_xz + height_main_m), remove adesivos genéricos borrados e esculpe
            // embasamento de pedra, portais arqueados em madeira, janelas moldadas com cercadura branca, gradis de ferro,
            // frontões históricos e elementos de fotos atuais (Sinagoga Kahal Zur Israel, Embaixada dos Bonecos Gigantes, etc.)!
            if (TryBuildBomJesusCustomBuilding(bObj, b, meta, localPoly, db.buildings, stdShader, matRoof, rioBrancoLitMaterials))
            {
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
        cam.farClipPlane = 1600f;
        cam.fieldOfView = 68f;
        var urpCamData = cam.GetUniversalAdditionalCameraData();
        urpCamData.renderPostProcessing = true;
        urpCamData.antialiasing = AntialiasingMode.None;
        camObj.AddComponent<AudioListener>();

        // Volume Global URP (ACES Tonemapping + Bloom seletivo nas luzes noturnas + Vinheta leve)
        var volProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/SampleSceneProfile.asset");
        if (volProfile != null)
        {
            GameObject volGo = new GameObject("00_URP_Volume_Tonemapping_Bloom");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = volProfile;
        }

        var ctrl = playerObj.AddComponent<RecifeVRPlayerController>();
        ctrl.humanEyeHeight = 1.70f;
        ctrl.capybaraStandingHeight = 0.82f;
        ctrl.capybaraEyeHeight = 0.72f;
        ctrl.cameraTransform = camObj.transform;

        // Configurar Skins Jogáveis: Capivaras (0.82m) + Tralalero Tralala (1.15m com PBR + Tênis Azuis)!
        SetupPlayableCapybaraSkin(playerObj, ctrl, stdShader);
        SetupPlayableTralaleroSkin(playerObj, ctrl, stdShader);

        // Adicionar Sistemas de Realismo, Pistolinha da Capivara, Modos de Cinema, Filtro Visual, Importador 3D e Transição GTA V
        camObj.AddComponent<RecifeCinematicFilter>();
        playerObj.AddComponent<RecifeCapybaraPistol>();
        playerObj.AddComponent<RecifeCinematicModes>();
        playerObj.AddComponent<RecifeRuntimeObjImporter>();
        playerObj.AddComponent<RecifeCreativeEditor>();
        playerObj.AddComponent<RecifeGTACameraTransition>();

        // Camada 08: Sistema de Física e Lógica de Água do Rio Capibaribe + Frota de Barquinhos + Tubarões + Peixinhos!
        GameObject waterSysObj = new GameObject("08_Sistema_Agua_E_Barquinhos_Capibaribe");
        waterSysObj.transform.SetParent(cityRoot.transform, false);
        RecifeWaterSystem waterSys = waterSysObj.AddComponent<RecifeWaterSystem>();
        SetupSharkAssetsForWaterSystem(waterSys, stdShader);

        // Gerenciador de Trânsito Urbano Autônomo 100% INDEPENDENTE do personagem protagonista
        GameObject trafficManager = new GameObject("05_Sistema_Trafego_Urbano_Recife");
        trafficManager.transform.SetParent(cityRoot.transform, false);
        trafficManager.AddComponent<RecifeGrandeRecifeBusAPI>();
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

        // Camada 09: Loop Oficial de Gameplay (Modos MISTÉRIO / CAOS, Barras Duplas, Ecossistema do Mangue e Revitalização de 6 Prédios)
        GameObject gameplayLoopManager = new GameObject("09_Loop_Gameplay_Recife");
        gameplayLoopManager.transform.SetParent(cityRoot.transform, false);
        gameplayLoopManager.AddComponent<RecifeGameModeManager>();
        gameplayLoopManager.AddComponent<RecifeCitizenSystem>();
        gameplayLoopManager.AddComponent<RecifeMangroveEcology>();
        gameplayLoopManager.AddComponent<RecifeBuildingRevitalizer>();

        // Posicionar também a câmera da Scene View do Editor olhando para o Marco Zero
        if (SceneView.lastActiveSceneView != null)
        {
            SceneView.lastActiveSceneView.LookAt(new Vector3(-15f, 12f, 45f), Quaternion.Euler(18f, -30f, 0f), 95f);
        }

        // Gera textura tática GTA V 2048x2048 + grafo viário JSON em Resources/ para minimapa e GPS no Menu!
        BuildGtaVMapAndRoadGraphResources(db, islandShorelinePoly);

        // Otimização massiva de desempenho (combina ~40k peças decorativas por Material em sub-malhas estáticas + StaticBatching)
        // Reduz drásticamente draw calls e travamento no início do jogo, preservando colisores, iluminação e bares dinâmicos!
        OptimizeCitySceneForFastStartupAndFPS(buildingsGroup, streetsGroup, terrainGroup);
        QualitySettings.shadowDistance = 115f;

        // Ativa a iluminação noturna (17:45) ANTES de salvar os materiais e a cena para já abrir aceso no Editor e no Play!
        nightCtrl.ApplyLightingForCurrentTime(true);

        AssetDatabase.SaveAssets();
        EditorSceneManager.SaveScene(scene, SCENE_PATH);
        Debug.Log($"[RecifeVR] Cidade 3D 1:1 construída com sucesso! {builtBuildings} edifícios individuais com banco de dados e {builtStreets} logradouros salvos em {SCENE_PATH}.");

        // Renderizar imagens de verificação diretamente da câmera do Unity 6!
        RenderVerificationViews(cam);

        // Garante 100% que a Main Camera fique ativa na Display 1 (sem RenderTexture presa) e salva novamente a cena!
        cam.targetTexture = null;
        cam.targetDisplay = 0;
        cam.enabled = true;
        camObj.SetActive(true);
        playerObj.SetActive(true);
        AssetDatabase.SaveAssets();
        EditorSceneManager.SaveScene(scene, SCENE_PATH);
        UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
    }

    private static void SetupLightingAndSky()
    {
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.46f, 0.56f, 0.72f);
        RenderSettings.ambientEquatorColor = new Color(0.38f, 0.36f, 0.34f);
        RenderSettings.ambientGroundColor = new Color(0.20f, 0.18f, 0.16f);

        GameObject sunObj = new GameObject("Sol_Tropical_Recife_Dinamico");
        var light = sunObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = new Color(1.0f, 0.97f, 0.90f);
        light.intensity = 1.55f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 0.74f;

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

    private static Mesh BuildStreetRibbonMesh(StreetData st, float yOffset, bool worldPlanarUV = false, float planarTileScale = 0.36f)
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
                    uvs.Add(new Vector2(vA.x * planarTileScale, vA.z * planarTileScale));
                    uvs.Add(new Vector2(vB.x * planarTileScale, vB.z * planarTileScale));
                    uvs.Add(new Vector2(vC.x * planarTileScale, vC.z * planarTileScale));
                    uvs.Add(new Vector2(vD.x * planarTileScale, vD.z * planarTileScale));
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


    private static void ConfigureUrpPipelineAssets()
    {
        var pcUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        var mobileUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Mobile_RPAsset.asset");
        if (pcUrp != null)
        {
            GraphicsSettings.defaultRenderPipeline = pcUrp;
            int qCount = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            for (int q = 0; q < qCount; q++)
            {
                QualitySettings.SetQualityLevel(q, false);
                QualitySettings.renderPipeline = (q <= 1 && mobileUrp != null) ? mobileUrp : pcUrp;
            }
            if (qCount > 0) QualitySettings.SetQualityLevel(qCount - 1, false);
            QualitySettings.renderPipeline = pcUrp;
        }
    }

    private static Texture2D CreateNormalMapFromTexture(Texture2D src, string outFileName, float strength)
    {
        if (src == null) return null;
        string path = $"{GEN_DIR}/{outFileName}";
        int W = src.width, H = src.height;
        RenderTexture tmp = RenderTexture.GetTemporary(W, H, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        Graphics.Blit(src, tmp);
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = tmp;
        Texture2D readable = new Texture2D(W, H, TextureFormat.RGBA32, false, true);
        readable.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        readable.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(tmp);

        Color[] srcPx = readable.GetPixels();
        UnityEngine.Object.DestroyImmediate(readable);

        Texture2D nrm = new Texture2D(W, H, TextureFormat.RGBA32, true, true);
        Color[] outPx = new Color[W * H];
        for (int y = 0; y < H; y++)
        {
            int ym = (y - 1 + H) % H, yp = (y + 1) % H;
            for (int x = 0; x < W; x++)
            {
                int xm = (x - 1 + W) % W, xp = (x + 1) % W;
                float hL = srcPx[y * W + xm].grayscale;
                float hR = srcPx[y * W + xp].grayscale;
                float hD = srcPx[ym * W + x].grayscale;
                float hU = srcPx[yp * W + x].grayscale;
                Vector3 n = new Vector3((hL - hR) * strength, (hD - hU) * strength, 1.0f).normalized;
                outPx[y * W + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
            }
        }
        nrm.SetPixels(outPx);
        nrm.Apply();
        File.WriteAllBytes(path, nrm.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(nrm);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.NormalMap;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.anisoLevel = 8;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static void ApplyNormalMapWithScale(Material mat, Texture2D normalMap, float bumpScale)
    {
        if (mat == null || normalMap == null || !mat.HasProperty("_BumpMap")) return;
        mat.SetTexture("_BumpMap", normalMap);
        mat.SetTextureScale("_BumpMap", mat.mainTextureScale);
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
        mat.EnableKeyword("_NORMALMAP");
        EditorUtility.SetDirty(mat);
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
        else if (shader != null && mat.shader != shader)
        {
            mat.shader = shader;
        }
        RecifeShaderHelper.ApplyPbrProperties(mat, color, mainTex, smoothness, 0f);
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
        else if (shader != null && mat.shader != shader)
        {
            mat.shader = shader;
        }
        RecifeShaderHelper.ApplyPbrProperties(mat, color, mainTex, smoothness, metallic);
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

    private static GameObject AddPartCube(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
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
    private static void BuildBancoDoBrasilBuilding(GameObject bObj, BuildingData b, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        // POSIÇÃO 100% CORRIGIDA NO LOTE REAL Q165 (localPoly sem invadir a Av. Rio Branco!),
        // incorporando a arquitetura de Rubem de Almeida Serra (1960), Mural de Paulo Werneck, Pastilhas Azuis do Cais do Apolo
        // e o espaço atual PONTO BB — Edifício Capiba (Av. Rio Branco, 240)!
        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        Texture2D werneckTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_Azulejo_PauloWerneck_BancoDoBrasil.png");
        Material matWerneck = CreateSavedMaterial("Mat_BB_Azulejo_PauloWerneck_Limpo", stdShader, Color.white, werneckTex, 0.35f);
        matWerneck.mainTextureScale = new Vector2(2.2f, 8.5f);

        Material matWhiteConcrete = CreateSavedMaterial("Mat_BB_Concreto_Branco_Modernista", stdShader, new Color(0.95f, 0.95f, 0.92f), null, 0.22f);
        Material matGreyConcrete = CreateSavedMaterial("Mat_BB_Concreto_Aparente_Placas", stdShader, new Color(0.80f, 0.79f, 0.76f), null, 0.16f);
        Material matGranite = CreateSavedMaterial("Mat_BB_Granito_Podio_Liso", stdShader, new Color(0.58f, 0.56f, 0.53f), null, 0.20f);
        Material matBlueSpandrel = CreateSavedMaterial("Mat_BB_Pastilhas_Azuis_Liso", stdShader, new Color(0.18f, 0.44f, 0.72f), null, 0.55f);
        Material matRibbonGlass = CreateSavedMaterial("Mat_BB_Vidro_Reflexivo_Verde", stdShader, new Color(0.14f, 0.24f, 0.26f), null, 0.82f);
        Material matRibbonGlassLit = CreateSavedMaterial("Mat_BB_Vidro_Aceso_Noturno", stdShader, new Color(0.24f, 0.28f, 0.24f), null, 0.78f);
        matRibbonGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matRibbonGlassLit.SetColor("_EmissionColor", Color.black);
        matRibbonGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matRibbonGlassLit)) litMaterials.Add(matRibbonGlassLit);

        Material matBbYellow = CreateSavedMaterial("Mat_BB_Amarelo_Marquise", stdShader, new Color(0.98f, 0.82f, 0.08f), null, 0.45f);
        Material matBbBlue = CreateSavedMaterial("Mat_BB_Azul_Institucional", stdShader, new Color(0.04f, 0.24f, 0.58f), null, 0.45f);
        Material matDarkMetal = CreateSavedMaterial("Mat_BB_Metal_Corrimao", stdShader, new Color(0.18f, 0.19f, 0.22f), null, 0.55f);
        Material matPalmTrunk = CreateSavedMaterial("Mat_BB_Palmeira_Tronco", stdShader, new Color(0.46f, 0.42f, 0.36f), null, 0.12f);
        Material matPalmCrown = CreateSavedMaterial("Mat_BB_Palmeira_Copa", stdShader, new Color(0.16f, 0.46f, 0.18f), null, 0.22f);

        // 1. Corpo Extrudado EXATAMENTE no polígono GIS Q165 (ZERO sobreposição na Av. Rio Branco!)
        float h = b.height_main_m > 20f ? b.height_main_m : 65.03f;
        Mesh bbMesh = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_BancoDoBrasil_Exact_{b.osm_id}");
        if (bbMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = bbMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matWhiteConcrete, matGreyConcrete };
            bObj.AddComponent<MeshCollider>().sharedMesh = bbMesh;
        }

        // Embasamento/Pódio inferior em granito seguindo o contorno exato (0..4.4m)
        Mesh baseMesh = BuildExtrudedBuildingMesh(localPoly, 4.40f, $"Mesh_BancoDoBrasil_Base_{b.osm_id}");
        if (baseMesh != null)
        {
            GameObject baseGo = new GameObject("Podio_Granito_PontoBB");
            baseGo.transform.SetParent(bObj.transform, false);
            baseGo.transform.localScale = new Vector3(1.005f, 1.0f, 1.005f);
            baseGo.AddComponent<MeshFilter>().sharedMesh = baseMesh;
            baseGo.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matGranite, matGranite };
        }

        // 2. Revestimento Modernista nas Arestas Reais do Polígono (fitas horizontais, pastilhas azuis e Mural de Paulo Werneck!):
        int n = localPoly.Length;
        for (int i = 0; i < n; i++)
        {
            Vector2 pA2 = localPoly[i];
            Vector2 pB2 = localPoly[(i + 1) % n];
            Vector2 edge2 = pB2 - pA2;
            float len = edge2.magnitude;
            if (len < 3.0f) continue;

            Vector2 t2 = edge2 / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;

            Vector3 outN = new Vector3(n2.x, 0f, n2.y);
            GameObject wallGo = new GameObject($"Fachada_BB_Face_{i + 1}");
            wallGo.transform.SetParent(bObj.transform, false);
            wallGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.06f;
            wallGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            // Parede Leste/Sudeste voltada ao eixo da Av. Rio Branco (entre v3 (-208.2, 102.8) e v4 (-221.2, 81.9)): MURAL DE PAULO WERNECK!
            bool isEastWerneckWall = (outN.x > 0.55f && len > 18f);
            bool isCaisApoloFace = (outN.x < -0.55f);

            if (isEastWerneckWall)
            {
                AddPartCube(wallGo.transform, "Mural_PauloWerneck_Real", new Vector3(0f, h * 0.5f + 2.2f, 0.08f), new Vector3(len * 0.52f, h - 6.0f, 0.14f), matWerneck);
                AddPartCube(wallGo.transform, "Moldura_Werneck_E", new Vector3(-len * 0.27f, h * 0.5f + 2.2f, 0.14f), new Vector3(0.45f, h - 5.4f, 0.24f), matWhiteConcrete);
                AddPartCube(wallGo.transform, "Moldura_Werneck_D", new Vector3( len * 0.27f, h * 0.5f + 2.2f, 0.14f), new Vector3(0.45f, h - 5.4f, 0.24f), matWhiteConcrete);
                continue;
            }

            // 16 Pavimentos de Marquises Horizontais + Fitas de Vidro Verde/Azul segmentadas (ou Pastilhas Azuis no lado do Cais do Apolo!)
            int floors = 15;
            float fStep = (h - 5.4f) / floors;
            int cols = Mathf.Max(2, Mathf.FloorToInt(len / 6.0f));
            float bayW = len / cols;
            for (int fl = 0; fl < floors; fl++)
            {
                float fy = 4.65f + fl * fStep;
                AddPartCube(wallGo.transform, $"Marquise_Andar_{fl + 1}", new Vector3(0f, fy, 0.22f), new Vector3(len + 0.15f, 0.28f, 0.48f), matWhiteConcrete);
                if (isCaisApoloFace)
                    AddPartCube(wallGo.transform, $"Pastilha_Azul_{fl + 1}", new Vector3(0f, fy + fStep * 0.22f, 0.06f), new Vector3(len, fStep * 0.34f, 0.10f), matBlueSpandrel);

                for (int bi = 0; bi < cols; bi++)
                {
                    float bx = -len * 0.5f + (bi + 0.5f) * bayW;
                    bool litBay = ((fl * 7 + bi * 5 + i * 3) % 7 < 2);
                    AddPartCube(wallGo.transform, $"Fita_Vidro_{fl + 1}_{bi}", new Vector3(bx, fy + fStep * 0.56f, 0.04f), new Vector3(Mathf.Max(0.8f, bayW - 0.34f), fStep * 0.52f, 0.08f), litBay ? matRibbonGlassLit : matRibbonGlass);
                }
            }

            // Pilastras verticais ritmadas a cada 6m
            for (int c = 0; c <= cols; c++)
            {
                float cx = -len * 0.5f + (c / (float)cols) * len;
                AddPartCube(wallGo.transform, $"Pilar_Vert_{c}", new Vector3(cx, h * 0.5f + 2.2f, 0.16f), new Vector3(0.32f, h - 4.4f, 0.28f), matWhiteConcrete);
                AddPartCube(wallGo.transform, $"Pilar_Terreo_{c}", new Vector3(cx, 2.2f, 0.16f), new Vector3(0.46f, 4.4f, 0.34f), matGranite);
            }

            // Fachada térrea em vidro escuro com apenas vão central suavemente iluminado
            for (int bi = 0; bi < cols; bi++)
            {
                float bx = -len * 0.5f + (bi + 0.5f) * bayW;
                bool doorGlow = (bi == cols / 2 && i % 2 == 0);
                AddPartCube(wallGo.transform, $"Vitrine_Terreo_{bi}", new Vector3(bx, 2.2f, 0.04f), new Vector3(Mathf.Max(0.8f, bayW - 0.48f), 3.4f, 0.08f), doorGlow ? matRibbonGlassLit : matRibbonGlass);
            }
        }

        // 3. Pórtico Frontal PONTO BB — Edifício Capiba (Esquina curva Sul voltada para Av. Rio Branco 240: local ~(+4.0, -9.8))
        GameObject pontoBb = new GameObject("Portico_PontoBB_EdificioCapiba_240");
        pontoBb.transform.SetParent(bObj.transform, false);
        pontoBb.transform.localPosition = new Vector3(4.5f, 0f, -10.2f);
        pontoBb.transform.localRotation = Quaternion.Euler(0f, 154f, 0f); // Aponta para o Boulevard da Av. Rio Branco!

        AddPartCube(pontoBb.transform, "Marquise_Entrada_BB", new Vector3(0f, 4.35f, 2.2f), new Vector3(13.5f, 0.42f, 3.8f), matWhiteConcrete);
        AddPartCube(pontoBb.transform, "Testeira_Amarela_BB", new Vector3(0f, 4.45f, 4.12f), new Vector3(13.5f, 0.62f, 0.12f), matBbYellow);
        AddPartCube(pontoBb.transform, "Emblema_Azul_PontoBB", new Vector3(-4.2f, 4.45f, 4.20f), new Vector3(1.6f, 0.48f, 0.06f), matBbBlue);
        for (int st = 0; st < 4; st++)
            AddPartCube(pontoBb.transform, $"Degrau_PontoBB_{st}", new Vector3(0f, 0.10f + st * 0.14f, 3.6f - st * 0.42f), new Vector3(10.5f, 0.16f, 0.45f), matGranite);

        // Palmeiras ornamentais na esplanada frontal do Edifício Capiba / Ponto BB
        float[] pxOffs = { -6.8f, 6.8f };
        foreach (float pxo in pxOffs)
        {
            GameObject pm = new GameObject($"Palmeira_PontoBB_{pxo:F0}");
            pm.transform.SetParent(pontoBb.transform, false);
            pm.transform.localPosition = new Vector3(pxo, 0.16f, 4.6f);
            AddPartCylinder(pm.transform, "Estipe", new Vector3(0f, 4.2f, 0f), new Vector3(0.32f, 4.2f, 0.32f), matPalmTrunk);
            for (int fr = 0; fr < 6; fr++)
                AddPartCube(pm.transform, $"Palma_{fr}", new Vector3(0f, 8.5f, 0f), new Vector3(0.45f, 0.10f, 3.6f), matPalmCrown).transform.localRotation = Quaternion.Euler(20f, fr * 60f, 0f);
        }

        // 4. Ático & Caixa d'Água coroando o sub-volume LiDAR (-248.3, 112.6 -> 66.78m)
        AddPartCube(bObj.transform, "Atico_Topo_66m", new Vector3(-248.3f - b.ux, 65.8f, 112.6f - b.uz), new Vector3(10.5f, 1.8f, 6.2f), matGreyConcrete);
        AddPartCylinder(bObj.transform, "Mastro_BB", new Vector3(-248.3f - b.ux, 68.5f, 112.6f - b.uz), new Vector3(0.10f, 2.2f, 0.10f), matDarkMetal);
    }

    /// <summary>
    /// Associação Comercial de Pernambuco — ACP / Palácio do Comércio (1915, Av. Alfredo Lisboa 18 — Q180).
    /// CORRIGIDA 1:1: construída EXATAMENTE sobre o polígono real (localPoly) sem cubos genéricos nem paredes cegas!
    /// Esculpe fachadas clássicas em TODAS as testadas abertas (Marco Zero, Av. Rio Branco e Av. Alfredo Lisboa)
    /// + as 2 torres cilíndricas frontais com cúpulas de zinco + torreão Oeste + marquise de madeira + frontão alado!
    /// </summary>
    private static void BuildAssociacaoComercialBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, List<BuildingData> allBuildings,
        Shader stdShader, List<Material> litMaterials)
    {
        Texture2D patinaTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_PatinaFacade.png");
        Texture2D woodCanopyTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_WoodCanopy.png");
        Texture2D zincTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GEN_DIR}/Tex_407AlfredoLisboa_ZincDome.png");

        Material matStucco = CreateSavedMaterial("Mat_ACP_RebocoPatinaLimpo", stdShader, new Color(0.84f, 0.87f, 0.80f), null, 0.20f);
        Material matCreamTrim = CreateSavedMaterial("Mat_407AL_CreamTrim", stdShader, new Color(0.95f, 0.94f, 0.90f), null, 0.25f);
        Material matGraniteBase = CreateSavedMaterial("Mat_ACP_GranitoBaseLiso", stdShader, new Color(0.56f, 0.55f, 0.52f), null, 0.18f);
        Material matWoodCanopy = CreateSavedMaterial("Mat_407AL_WoodCanopy", stdShader, new Color(0.42f, 0.24f, 0.13f), woodCanopyTex, 0.18f);
        Material matZincDome = CreateSavedMaterial("Mat_407AL_ZincDome", stdShader, Color.white, zincTex, 0.65f, 0.75f);
        Material matRoofSlate = CreateSavedMaterial("Mat_ACP_TelhadoArdosia", stdShader, new Color(0.28f, 0.30f, 0.32f), null, 0.28f);
        Material matDarkWood = CreateSavedMaterial("Mat_407AL_DarkWoodDoor", stdShader, new Color(0.32f, 0.15f, 0.10f), null, 0.35f);
        Material matDarkIron = CreateSavedMaterial("Mat_407AL_DarkIron", stdShader, new Color(0.16f, 0.17f, 0.19f), null, 0.62f, 0.80f);
        Material matGlassDark = CreateSavedMaterial("Mat_ACP_VidroEscuro", stdShader, new Color(0.14f, 0.18f, 0.22f), null, 0.78f);
        Material matGlassLit = CreateSavedMaterial("Mat_ACP_VidroAceso", stdShader, new Color(0.24f, 0.24f, 0.20f), null, 0.75f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        Material matTreeTrunk = CreateSavedMaterial("Mat_ACP_TreeTrunk", stdShader, new Color(0.35f, 0.27f, 0.19f), null, 0.10f);
        Material matTreeCrown = CreateSavedMaterial("Mat_ACP_TreeCrown", stdShader, new Color(0.15f, 0.38f, 0.15f), null, 0.18f);

        float h = b.height_main_m > 10f ? b.height_main_m : 18.30f;

        // 1. Corpo Principal EXATO sobre o polígono Q180 (ZERO cubo girado com paredes cegas!)
        Mesh acpMesh = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_ACP_Exact_{b.osm_id}");
        if (acpMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = acpMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matStucco, matRoofSlate };
            bObj.AddComponent<MeshCollider>().sharedMesh = acpMesh;
        }
        Mesh baseMesh = BuildExtrudedBuildingMesh(localPoly, 3.60f, $"Mesh_ACP_Base_{b.osm_id}");
        if (baseMesh != null)
        {
            GameObject baseGo = new GameObject("Embasamento_Granito_ACP");
            baseGo.transform.SetParent(bObj.transform, false);
            baseGo.transform.localScale = new Vector3(1.005f, 1.0f, 1.005f);
            baseGo.AddComponent<MeshFilter>().sharedMesh = baseMesh;
            baseGo.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matGraniteBase, matGraniteBase };
        }

        // 2. As Torres Cilíndricas Neoclássicas nas coordenadas EXATAS LiDAR:
        //    Frontais Marco Zero: (-36.5, 38.9) [h=25.66] e (-43.9, 29.2) [h=25.58] + Oeste: (-62.2, 35.8) [h=27.80]
        (Vector3 lp, float r, float topH)[] acpTowers = new[]
        {
            (new Vector3(-36.5f - b.ux, 0f, 38.9f - b.uz), 2.15f, 25.66f),
            (new Vector3(-43.9f - b.ux, 0f, 29.2f - b.uz), 2.15f, 25.58f),
            (new Vector3(-62.2f - b.ux, 0f, 35.8f - b.uz), 2.65f, 27.80f)
        };
        for (int ti = 0; ti < acpTowers.Length; ti++)
        {
            var tw = acpTowers[ti];
            GameObject tGo = new GameObject($"Torre_ACP_{ti + 1}");
            tGo.transform.SetParent(bObj.transform, false);
            tGo.transform.localPosition = tw.lp;

            AddPartCylinder(tGo.transform, "Tambor_Granito", new Vector3(0f, 1.8f, 0f), new Vector3(tw.r * 2.08f, 1.8f, tw.r * 2.08f), matGraniteBase);
            AddPartCylinder(tGo.transform, "Corpo_Torre", new Vector3(0f, h * 0.5f + 1.8f, 0f), new Vector3(tw.r * 1.98f, (h - 2.0f) * 0.5f, tw.r * 1.98f), matStucco);
            AddPartCylinder(tGo.transform, "Cinta_1", new Vector3(0f, 3.65f, 0f), new Vector3(tw.r * 2.16f, 0.14f, tw.r * 2.16f), matCreamTrim);
            AddPartCylinder(tGo.transform, "Cinta_2", new Vector3(0f, 9.8f, 0f), new Vector3(tw.r * 2.14f, 0.14f, tw.r * 2.14f), matCreamTrim);
            AddPartCylinder(tGo.transform, "Cornija_Topo", new Vector3(0f, h + 0.15f, 0f), new Vector3(tw.r * 2.28f, 0.25f, tw.r * 2.28f), matCreamTrim);

            for (int a = 0; a < 8; a++)
            {
                float rad = a * Mathf.PI * 0.25f;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
                AddPartCube(tGo.transform, "Pilastra", dir * tw.r + Vector3.up * 11.2f, new Vector3(0.22f, h - 3.6f, 0.14f), matCreamTrim).transform.localRotation = rot;
                float wRad = rad + Mathf.PI * 0.125f;
                Vector3 wDir = new Vector3(Mathf.Sin(wRad), 0f, Mathf.Cos(wRad));
                Quaternion wRot = Quaternion.LookRotation(wDir, Vector3.up);
                foreach (float wy in new[] { 6.6f, 12.8f })
                {
                    Material gm = (a % 3 == 0) ? matGlassLit : matGlassDark;
                    AddPartCube(tGo.transform, "Janela_Torre", wDir * tw.r + Vector3.up * wy, new Vector3(0.84f, 2.3f, 0.10f), gm).transform.localRotation = wRot;
                    AddPartCylinder(tGo.transform, "Arco_Torre", wDir * tw.r + Vector3.up * (wy + 1.15f), new Vector3(0.84f, 0.08f, 0.84f), gm).transform.localRotation = wRot * Quaternion.Euler(90f, 0f, 0f);
                }
            }

            // Cúpula em zinco + lanternim + pináculo
            AddPartCylinder(tGo.transform, "Tambor_Cupula", new Vector3(0f, h + 0.8f, 0f), new Vector3(tw.r * 1.9f, 0.55f, tw.r * 1.9f), matCreamTrim);
            AddPartSphere(tGo.transform, "Cupula_Zinco", new Vector3(0f, h + 2.1f, 0f), new Vector3(tw.r * 1.85f, 3.8f, tw.r * 1.85f), matZincDome);
            AddPartCylinder(tGo.transform, "Lanternim", new Vector3(0f, h + 4.3f, 0f), new Vector3(0.75f, 0.55f, 0.75f), matZincDome);
            AddPartCylinder(tGo.transform, "Agulha", new Vector3(0f, tw.topH - 0.8f, 0f), new Vector3(0.10f, 0.95f, 0.10f), matDarkIron);
        }

        // 3. Portada Monumental Voltada ao Marco Zero (entre (-43.9, 29.2) e (-36.5, 38.9)):
        //    Escadaria + Marquise de Madeira com mãos francesas + Janela Tripla + Frontão Alado!
        Vector3 pTowerS = new Vector3(-43.9f - b.ux, 0f, 29.2f - b.uz);
        Vector3 pTowerN = new Vector3(-36.5f - b.ux, 0f, 38.9f - b.uz);
        Vector3 frontMid = (pTowerS + pTowerN) * 0.5f;
        Vector3 frontFwd = new Vector3(0.79f, 0f, -0.61f).normalized; // Aponta para Sudeste (Praça do Marco Zero!)

        GameObject frontPortico = new GameObject("Portada_Monumental_ACP_MarcoZero");
        frontPortico.transform.SetParent(bObj.transform, false);
        frontPortico.transform.localPosition = frontMid + frontFwd * 0.15f;
        frontPortico.transform.localRotation = Quaternion.LookRotation(frontFwd, Vector3.up);

        for (int st = 0; st < 3; st++)
            AddPartCube(frontPortico.transform, $"Escada_Granito_{st}", new Vector3(0f, 0.10f + st * 0.16f, 1.35f - st * 0.36f), new Vector3(4.6f - st * 0.3f, 0.18f, 0.42f), matGraniteBase);
        AddPartCube(frontPortico.transform, "Portal_Madeira_Nobre", new Vector3(0f, 2.2f, 0.25f), new Vector3(2.4f, 3.4f, 0.14f), matDarkWood);
        AddPartCube(frontPortico.transform, "Marquise_Madeira_Rustica", new Vector3(0f, 4.35f, 1.65f), new Vector3(11.0f, 0.22f, 2.5f), matWoodCanopy);
        for (int m = -2; m <= 2; m++)
            AddPartCube(frontPortico.transform, $"Misula_{m}", new Vector3(m * 2.2f, 3.65f, 0.95f), new Vector3(0.18f, 0.16f, 1.45f), matWoodCanopy).transform.localRotation = Quaternion.Euler(-38f, 0f, 0f);
        AddPartCube(frontPortico.transform, "Janela_Tripla_PianoNobile", new Vector3(0f, 9.8f, 0.28f), new Vector3(5.6f, 4.6f, 0.14f), matGlassLit);
        AddPartCylinder(frontPortico.transform, "Arco_Janela_Tripla", new Vector3(0f, 12.1f, 0.28f), new Vector3(5.6f, 0.12f, 2.8f), matCreamTrim).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        AddPartCube(frontPortico.transform, "Frontao_Central_ACP", new Vector3(0f, h + 1.15f, 0.30f), new Vector3(5.2f, 1.6f, 0.35f), matCreamTrim);
        AddPartCube(frontPortico.transform, "Escultura_Alada_ACP", new Vector3(0f, h + 2.35f, 0.35f), new Vector3(1.6f, 1.3f, 0.45f), matCreamTrim);

        // 4. Todas as demais testadas de rua do polígono Q180 (Av. Rio Branco + Av. Alfredo Lisboa) recebem janelas em arco e cornijas!
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i];
            Vector2 pB2 = localPoly[(i + 1) % localPoly.Length];
            Vector2 edge2 = pB2 - pA2;
            float len = edge2.magnitude;
            if (len < 5.0f) continue;

            Vector2 t2 = edge2 / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;

            Vector2 wMid = new Vector2(b.ux + mid2.x, b.uz + mid2.y);
            Vector2 probe = wMid + n2 * 1.6f;
            bool blocked = false;
            for (int oi = 0; oi < allBuildings.Count; oi++)
            {
                var other = allBuildings[oi];
                if (other.osm_id == b.osm_id || other.poly_flat_xz == null) continue;
                if (Mathf.Abs(other.ux - probe.x) > 45f || Mathf.Abs(other.uz - probe.y) > 45f) continue;
                if (IsPointInsideFlatPoly(probe, other.poly_flat_xz)) { blocked = true; break; }
            }
            if (blocked) continue;

            Vector3 outN = new Vector3(n2.x, 0f, n2.y);
            GameObject fGo = new GameObject($"Fachada_Lateral_ACP_{i + 1}");
            fGo.transform.SetParent(bObj.transform, false);
            fGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.06f;
            fGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            AddPartCube(fGo.transform, "Cornija_Granito", new Vector3(0f, 3.65f, 0.08f), new Vector3(len + 0.1f, 0.24f, 0.22f), matCreamTrim);
            AddPartCube(fGo.transform, "Cornija_Meio", new Vector3(0f, 9.8f, 0.08f), new Vector3(len + 0.1f, 0.22f, 0.20f), matCreamTrim);
            AddPartCube(fGo.transform, "Cornija_Topo", new Vector3(0f, h - 0.15f, 0.12f), new Vector3(len + 0.2f, 0.45f, 0.34f), matCreamTrim);
            AddPartCube(fGo.transform, "Platibanda", new Vector3(0f, h + 0.45f, 0.04f), new Vector3(len, 0.85f, 0.22f), matCreamTrim);

            int bays = Mathf.Clamp(Mathf.RoundToInt(len / 3.4f), 2, 7);
            float step = (len - 1.4f) / bays;
            float sX = -((bays - 1) * step) * 0.5f;
            for (int bi = 0; bi < bays; bi++)
            {
                float bx = sX + bi * step;
                AddPartCube(fGo.transform, "Portal_ACP", new Vector3(bx, 1.85f, 0.05f), new Vector3(1.38f, 2.65f, 0.10f), matDarkWood);
                AddPartCylinder(fGo.transform, "Arco_ACP", new Vector3(bx, 3.15f, 0.05f), new Vector3(1.38f, 0.08f, 1.15f), matDarkWood).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                foreach (float wy in new[] { 6.6f, 13.0f })
                {
                    Material gm = ((bi + Mathf.RoundToInt(wy)) % 3 == 0) ? matGlassLit : matGlassDark;
                    AddPartCube(fGo.transform, "Janela_ACP", new Vector3(bx, wy, 0.05f), new Vector3(1.25f, 2.55f, 0.08f), gm);
                    AddPartCylinder(fGo.transform, "Arco_J", new Vector3(bx, wy + 1.28f, 0.05f), new Vector3(1.25f, 0.06f, 0.98f), gm).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    AddPartCube(fGo.transform, "Balcao_Ferro", new Vector3(bx, wy - 0.92f, 0.18f), new Vector3(1.38f, 0.65f, 0.05f), matDarkIron);
                    AddPartCube(fGo.transform, "Peitoril", new Vector3(bx, wy - 1.32f, 0.10f), new Vector3(1.50f, 0.14f, 0.20f), matCreamTrim);
                }
            }
        }

        // Árvore histórica na calçada da esquina Marco Zero (Av. Alfredo Lisboa)
        GameObject tree = new GameObject("Arvore_Frondosa_Calcada_ACP");
        tree.transform.SetParent(bObj.transform, false);
        tree.transform.localPosition = frontMid + frontFwd * 4.4f - new Vector3(0.61f, 0f, 0.79f) * 3.8f;
        AddPartCylinder(tree.transform, "Tronco", new Vector3(0f, 2.4f, 0f), new Vector3(0.45f, 2.4f, 0.45f), matTreeTrunk);
        AddPartSphere(tree.transform, "Copa_Frondosa", new Vector3(0f, 5.1f, 0f), new Vector3(5.6f, 4.0f, 5.2f), matTreeCrown);
    }

    /// <summary>
    /// Shopping Paço Alfândega (Antigo Convento dos Oratorianos / Alfândega — 1732 / Restauro 2002, Rua da Alfândega 35):
    /// - Polígono exato (Q271, 66m x 75m x 16.3m) em reboco ocre-dourado colonial com cunhais/cercaduras creme;
    /// - Galerias em arcos coloniais de 2 ordens em TODAS as 4 fachadas (Cais da Alfândega, Rua da Alfândega e Rua da Moeda);
    /// - Telhado cerâmico colonial coroado pela icônica Clarabóia Central em Aço e Vidro (18.8m);
    /// - Pórtico Principal voltado para o Rio Capibaribe / Cais da Alfândega com escadaria, marquise e letreiro "PAÇO ALFÂNDEGA"!
    /// </summary>
    private static void BuildShoppingPacoAlfandegaBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, List<BuildingData> allBuildings,
        Shader stdShader, Material matRoof, List<Material> litMaterials)
    {
        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        Material matColonialOchre = CreateSavedMaterial("Mat_PacoAlfandega_OcreColonial", stdShader, new Color(0.89f, 0.72f, 0.46f), null, 0.18f);
        Material matCreamTrim = CreateSavedMaterial("Mat_PacoAlfandega_CercaduraCreme", stdShader, new Color(0.96f, 0.94f, 0.89f), null, 0.22f);
        Material matStoneBase = CreateSavedMaterial("Mat_PacoAlfandega_BaseGranito", stdShader, new Color(0.58f, 0.56f, 0.52f), null, 0.18f);
        Material matTerracottaRoof = CreateSavedMaterial("Mat_PacoAlfandega_TelhaColonial", stdShader, new Color(0.68f, 0.30f, 0.20f), null, 0.16f);
        Material matAtriumGlass = CreateSavedMaterial("Mat_PacoAlfandega_ClaraboiaVidro", stdShader, new Color(0.36f, 0.62f, 0.78f), null, 0.84f);
        Material matSteel = CreateSavedMaterial("Mat_PacoAlfandega_AcoEscuro", stdShader, new Color(0.18f, 0.20f, 0.24f), null, 0.68f, 0.75f);
        Material matShopGlass = CreateSavedMaterial("Mat_PacoAlfandega_VitrineAcesa", stdShader, new Color(0.24f, 0.22f, 0.18f), null, 0.80f);
        matShopGlass.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matShopGlass.SetColor("_EmissionColor", Color.black);
        matShopGlass.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matShopGlass)) litMaterials.Add(matShopGlass);

        float h = b.height_main_m > 10f ? b.height_main_m : 16.33f;

        Mesh mainMesh = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_ShoppingPacoAlfandega_{b.osm_id}");
        if (mainMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = mainMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matColonialOchre, matTerracottaRoof };
            bObj.AddComponent<MeshCollider>().sharedMesh = mainMesh;
        }

        // Icônica Clarabóia Central em Aço & Vidro da restauração 2002 (sobre o pátio central do antigo Convento!)
        GameObject atrium = new GameObject("Claraboia_Atrio_Central_PacoAlfandega");
        atrium.transform.SetParent(bObj.transform, false);
        atrium.transform.localPosition = new Vector3(0f, h + 0.25f, 0f);
        atrium.transform.localRotation = Quaternion.Euler(0f, -8f, 0f);
        AddPartCube(atrium.transform, "Moldura_Claraboia", new Vector3(0f, 0.35f, 0f), new Vector3(26.0f, 0.75f, 32.0f), matCreamTrim);
        AddPartCube(atrium.transform, "Vidro_Claraboia", new Vector3(0f, 1.35f, 0f), new Vector3(24.0f, 1.65f, 30.0f), matAtriumGlass);
        for (int tr = -3; tr <= 3; tr++)
            AddPartCube(atrium.transform, $"Trelica_Aco_{tr}", new Vector3(0f, 1.45f, tr * 4.4f), new Vector3(24.5f, 1.85f, 0.28f), matSteel);

        // Esculpe arcos coloniais de convento + pórtico ribeirinho do Capibaribe em cada uma das 4 faces do prédio!
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i];
            Vector2 pB2 = localPoly[(i + 1) % localPoly.Length];
            Vector2 edge2 = pB2 - pA2;
            float len = edge2.magnitude;
            if (len < 10f) continue;

            Vector2 t2 = edge2 / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;

            Vector3 outN = new Vector3(n2.x, 0f, n2.y);
            GameObject fGo = new GameObject($"Fachada_PacoAlfandega_{i + 1}");
            fGo.transform.SetParent(bObj.transform, false);
            fGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.06f;
            fGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            AddPartCube(fGo.transform, "Base_Pedra_Convento", new Vector3(0f, 0.55f, 0.04f), new Vector3(len + 0.1f, 1.10f, 0.18f), matStoneBase);
            AddPartCube(fGo.transform, "Cornija_Meio", new Vector3(0f, 5.2f, 0.08f), new Vector3(len + 0.15f, 0.28f, 0.24f), matCreamTrim);
            AddPartCube(fGo.transform, "Cornija_2Andar", new Vector3(0f, 10.6f, 0.08f), new Vector3(len + 0.15f, 0.26f, 0.22f), matCreamTrim);
            AddPartCube(fGo.transform, "Beiral_Telhado", new Vector3(0f, h - 0.18f, 0.20f), new Vector3(len + 0.35f, 0.42f, 0.50f), matCreamTrim);

            int bays = Mathf.Clamp(Mathf.RoundToInt((len - 2.0f) / 4.2f), 4, 14);
            float step = (len - 2.0f) / bays;
            float sX = -((bays - 1) * step) * 0.5f;
            for (int bi = 0; bi <= bays; bi++)
                AddPartCube(fGo.transform, $"Pilastra_{bi}", new Vector3(sX - step * 0.5f + bi * step, h * 0.5f, 0.08f), new Vector3(0.45f, h - 0.4f, 0.16f), matCreamTrim);

            for (int bi = 0; bi < bays; bi++)
            {
                float bx = sX + bi * step;
                bool isCenter = (bi == bays / 2);

                // Arcaria monumental do térreo (vitrines do Shopping!)
                AddPartCube(fGo.transform, "Arco_Loja_Terreo", new Vector3(bx, 2.4f, 0.05f), new Vector3(2.15f, 3.6f, 0.10f), matShopGlass);
                AddPartCylinder(fGo.transform, "Bandeira_Arco", new Vector3(bx, 4.15f, 0.05f), new Vector3(2.15f, 0.08f, 1.85f), matShopGlass).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

                // 2º e 3º pavimentos em estilo conventual/industrial
                foreach (float wy in new[] { 7.8f, 13.1f })
                {
                    AddPartCube(fGo.transform, "Janela_Shopping", new Vector3(bx, wy, 0.05f), new Vector3(1.65f, 2.85f, 0.08f), (bi % 2 == 0) ? matShopGlass : matAtriumGlass);
                    AddPartCube(fGo.transform, "Cercadura_Topo", new Vector3(bx, wy + 1.48f, 0.09f), new Vector3(1.92f, 0.22f, 0.18f), matCreamTrim);
                    AddPartCube(fGo.transform, "Peitoril", new Vector3(bx, wy - 1.48f, 0.10f), new Vector3(1.88f, 0.16f, 0.20f), matCreamTrim);
                }

                // Pórtico Contemporâneo com Letreiro Iluminado na fachada do Cais da Alfândega (Oeste) e Rua da Alfândega (Norte)!
                if (isCenter && (outN.x < -0.55f || outN.z > 0.55f))
                {
                    AddPartCube(fGo.transform, "Portal_Vidro_Shopping", new Vector3(bx, 2.5f, 0.25f), new Vector3(6.4f, 4.8f, 0.45f), matAtriumGlass);
                    AddPartCube(fGo.transform, "Marquise_Aco_Paco", new Vector3(bx, 5.1f, 1.65f), new Vector3(8.5f, 0.22f, 3.1f), matSteel);
                    AddPartCube(fGo.transform, "Letreiro_PacoAlfandega", new Vector3(bx, 5.65f, 0.85f), new Vector3(7.4f, 0.72f, 0.16f), new Material(unlit) { color = new Color(0.95f, 0.68f, 0.18f) });
                    AddPartCube(fGo.transform, "Fundo_Letreiro_Paco", new Vector3(bx, 5.65f, 0.78f), new Vector3(7.8f, 0.92f, 0.14f), new Material(unlit) { color = new Color(0.10f, 0.16f, 0.24f) });
                }
            }
        }
    }

    /// <summary>
    /// Igreja da Madre de Deus (1709 — Barroco Pernambucano vizinho ao Shopping Paço Alfândega, tombada IPHAN):
    /// Nave branca com cunhais em pedra lioz, frontão em volutas e as 2 torres sineiras gêmeas coroando 25.9m!
    /// </summary>
    private static void BuildIgrejaMadreDeDeusBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, Shader stdShader, Material matRoof, List<Material> litMaterials)
    {
        Material matWhite = CreateSavedMaterial("Mat_MadreDeDeus_CalBranca", stdShader, new Color(0.96f, 0.95f, 0.92f), null, 0.16f);
        Material matStone = CreateSavedMaterial("Mat_MadreDeDeus_PedraLioz", stdShader, new Color(0.76f, 0.72f, 0.65f), null, 0.22f);
        Material matWood = CreateSavedMaterial("Mat_BJ_PortaMadeira", stdShader, new Color(0.28f, 0.16f, 0.10f), null, 0.30f);
        Material matTile = CreateSavedMaterial("Mat_MadreDeDeus_TelhaBarroca", stdShader, new Color(0.65f, 0.29f, 0.19f), null, 0.18f);

        Mesh naveMesh = BuildExtrudedBuildingMesh(localPoly, b.height_main_m > 6f ? b.height_main_m : 10.4f, $"Mesh_MadreDeDeus_{b.osm_id}");
        if (naveMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = naveMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matWhite, matTile };
            bObj.AddComponent<MeshCollider>().sharedMesh = naveMesh;
        }

        // Nave central elevada (sv 531050 ~18.4m) + frontão barroco voltado para o Cais / Leste (-281.5, -120.2)
        float baseH = b.height_main_m > 6f ? b.height_main_m : 10.4f;
        AddPartCube(bObj.transform, "Nave_Central_Igreja", new Vector3(-293.8f - b.ux, 9.2f, -122.0f - b.uz), new Vector3(32.0f, 18.4f, 16.5f), matWhite);

        // Detalhamento Barroco em Lioz nas paredes laterais e fundos da Igreja (voltados para Cais da Alfândega e Paço Alfândega!)
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i];
            Vector2 pB2 = localPoly[(i + 1) % localPoly.Length];
            Vector2 edge2 = pB2 - pA2;
            float len = edge2.magnitude;
            if (len < 4.5f) continue;
            Vector2 t2 = edge2 / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wall = new GameObject($"Alcado_MadreDeDeus_{i + 1}");
            wall.transform.SetParent(bObj.transform, false);
            wall.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.05f;
            wall.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            AddPartCube(wall.transform, "Soco_Lioz", new Vector3(0f, 0.55f, 0.04f), new Vector3(len + 0.08f, 1.10f, 0.16f), matStone);
            AddPartCube(wall.transform, "Cornija_Lioz", new Vector3(0f, baseH - 0.18f, 0.10f), new Vector3(len + 0.16f, 0.38f, 0.28f), matStone);
            int winCount = Mathf.Clamp(Mathf.RoundToInt(len / 5.2f), 2, 7);
            float wStep = (len - 1.2f) / winCount;
            float wStart = -((winCount - 1) * wStep) * 0.5f;
            for (int wi = 0; wi < winCount; wi++)
            {
                float wx = wStart + wi * wStep;
                AddPartCube(wall.transform, $"Pilastra_Igreja_{wi}", new Vector3(wx - wStep * 0.5f, baseH * 0.5f, 0.07f), new Vector3(0.32f, baseH - 0.8f, 0.14f), matStone);
                AddPartCube(wall.transform, $"Janela_Sacristia_{wi}", new Vector3(wx, 6.2f, 0.05f), new Vector3(1.25f, 2.35f, 0.10f), matWood);
                AddPartCylinder(wall.transform, $"Arco_Sacristia_{wi}", new Vector3(wx, 7.35f, 0.05f), new Vector3(1.25f, 0.08f, 0.95f), matWood).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                AddPartCube(wall.transform, $"Cercadura_E_{wi}", new Vector3(wx - 0.72f, 6.2f, 0.08f), new Vector3(0.16f, 2.45f, 0.12f), matStone);
                AddPartCube(wall.transform, $"Cercadura_D_{wi}", new Vector3(wx + 0.72f, 6.2f, 0.08f), new Vector3(0.16f, 2.45f, 0.12f), matStone);
                if (len > 14f && wi % 2 == 0)
                    AddPartCube(wall.transform, $"Portal_Lateral_{wi}", new Vector3(wx, 2.15f, 0.05f), new Vector3(1.50f, 3.00f, 0.10f), matWood);
            }
        }

        // As Duas Torres Sineiras Barrocas exatas LiDAR: (-280.2, -129.8) [25.9m] e (-282.8, -110.7) [25.6m]!
        Vector3[] towerPts = {
            new Vector3(-280.2f - b.ux, 0f, -129.8f - b.uz),
            new Vector3(-282.8f - b.ux, 0f, -110.7f - b.uz)
        };
        for (int ti = 0; ti < towerPts.Length; ti++)
        {
            GameObject tGo = new GameObject($"Torre_Sineira_{ti + 1}");
            tGo.transform.SetParent(bObj.transform, false);
            tGo.transform.localPosition = towerPts[ti];
            tGo.transform.localRotation = Quaternion.Euler(0f, -8f, 0f);
            AddPartCube(tGo.transform, "Fuste_Torre", new Vector3(0f, 10.5f, 0f), new Vector3(5.6f, 21.0f, 5.6f), matWhite);
            AddPartCube(tGo.transform, "Cunhal_Pedra", new Vector3(0f, 10.5f, 0f), new Vector3(5.8f, 0.38f, 5.8f), matStone);
            AddPartCube(tGo.transform, "Coroamento_Sineiro", new Vector3(0f, 21.5f, 0f), new Vector3(5.2f, 1.4f, 5.2f), matStone);
            AddPartSphere(tGo.transform, "Corucheu_Barroco", new Vector3(0f, 23.2f, 0f), new Vector3(4.2f, 5.2f, 4.2f), matWhite);
            AddPartCube(tGo.transform, "Cruz_Topo", new Vector3(0f, 26.2f, 0f), new Vector3(0.18f, 1.6f, 0.18f), matStone);
            AddPartCube(tGo.transform, "Cruz_Braco", new Vector3(0f, 26.5f, 0f), new Vector3(0.16f, 0.16f, 0.95f), matStone);
        }

        // Frontispício barroco principal com 3 portais em Lioz voltado ao Leste (-277, -120)
        GameObject front = new GameObject("Frontispicio_Barroco_MadreDeDeus");
        front.transform.SetParent(bObj.transform, false);
        front.transform.localPosition = new Vector3(-277.2f - b.ux, 0f, -120.2f - b.uz);
        front.transform.localRotation = Quaternion.Euler(0f, 82f, 0f);
        AddPartCube(front.transform, "Frontao_Volutas", new Vector3(0f, 19.6f, 0.1f), new Vector3(11.5f, 3.6f, 0.8f), matWhite);
        for (int p = -1; p <= 1; p++)
            AddPartCube(front.transform, $"Portal_Igreja_{p}", new Vector3(p * 3.2f, 2.4f, 0.2f), new Vector3(1.8f, 4.4f, 0.25f), matWood);
    }

    /// <summary>
    /// Calçadas Contínuas Belle Époque da Avenida Rio Branco (fechando 100% os vãos até as lojas)
    /// + Mobiliário urbano (bancos, árvores e cafés) + Esplanada Ribeirinha do Shopping Paço Alfândega (Cais da Alfândega)!
    /// </summary>
    private static void BuildAvRioBrancoAndPacoAlfandegaStreetscapes(Transform parent, Shader stdShader)
    {
        GameObject streetRoot = new GameObject("06D_Av_Rio_Branco_E_Cais_Paco_Alfandega");
        streetRoot.transform.SetParent(parent, false);

        BuildClosedCourtyardAndRuaDosAmores(streetRoot.transform, stdShader);

        Texture2D slabTex = CreateBurleMarxConcreteSlabTexture();
        if (slabTex != null) { slabTex.anisoLevel = 8; slabTex.mipMapBias = -0.35f; }
        Material matSidewalk = CreateSavedMaterial("Mat_RioBranco_Calcada_PedraClara", stdShader, new Color(0.84f, 0.82f, 0.77f), slabTex, 0.14f);
        matSidewalk.mainTextureScale = new Vector2(1.4f, 1.4f);
        Material matCurb = CreateSavedMaterial("Mat_RioBranco_MeioFio", stdShader, new Color(0.68f, 0.66f, 0.62f), null, 0.22f);
        Material matRail = CreateSavedMaterial("Mat_Alfandega_BalaustradaPedra", stdShader, new Color(0.80f, 0.78f, 0.73f), null, 0.20f);
        Material matBenchWood = CreateSavedMaterial("Mat_BomJesus_BancoMadeira", stdShader, new Color(0.45f, 0.26f, 0.12f), null, 0.28f);
        Material matCastIron = CreateSavedMaterial("Mat_PracaArsenal_FerroColonial", stdShader, new Color(0.13f, 0.15f, 0.16f), null, 0.60f);
        Material matPalmTrunk = CreateSavedMaterial("Mat_PracaArsenal_TroncoPalmeira", stdShader, new Color(0.50f, 0.46f, 0.40f), null, 0.12f);
        Material matPalmFrond = CreateSavedMaterial("Mat_PracaArsenal_CopaPalmeira", stdShader, new Color(0.16f, 0.46f, 0.18f), null, 0.22f);
        Material matTreeCrown = CreateSavedMaterial("Mat_Copa_Arvore_RuaDaMoeda", stdShader, new Color(0.16f, 0.42f, 0.14f), null, 0.16f);
        Material matWarmBulb = new Material(RecifeShaderHelper.GetUnlitShader()) { color = new Color(1.0f, 0.88f, 0.52f) };

        // 1. AVENIDA RIO BRANCO — Calçadas contínuas Norte e Sul + Ondas de Pedra Portuguesa SUAVE somente em frente ao Banco do Brasil (de uma esquina à outra!)
        Vector3 rbA = new Vector3(-40.22f, 0.02f, 11.07f);
        Vector3 rbB = new Vector3(-292.40f, 0.02f, 83.52f);
        Vector3 rbFwd = (rbB - rbA).normalized;
        Vector3 rbNorth = new Vector3(rbFwd.z, 0f, -rbFwd.x).normalized; // +North (+Z), -North = South (-Z)
        float rbLen = Vector3.Distance(rbA, rbB);
        float rbYaw = Mathf.Atan2(rbFwd.x, rbFwd.z) * Mathf.Rad2Deg;

        for (int side = -1; side <= 1; side += 2)
        {
            float innerOff = side * 8.6f;
            float outerOff = side * 19.8f;
            Vector2[] swPoly = new Vector2[]
            {
                new Vector2((rbA + rbFwd * 6f + rbNorth * innerOff).x,         (rbA + rbFwd * 6f + rbNorth * innerOff).z),
                new Vector2((rbA + rbFwd * (rbLen - 8f) + rbNorth * innerOff).x,(rbA + rbFwd * (rbLen - 8f) + rbNorth * innerOff).z),
                new Vector2((rbA + rbFwd * (rbLen - 8f) + rbNorth * outerOff).x,(rbA + rbFwd * (rbLen - 8f) + rbNorth * outerOff).z),
                new Vector2((rbA + rbFwd * 6f + rbNorth * outerOff).x,         (rbA + rbFwd * 6f + rbNorth * outerOff).z)
            };
            Mesh swMesh = BuildExtrudedBuildingMesh(swPoly, 0.14f, $"Mesh_Calcada_RioBranco_{(side > 0 ? "Norte" : "Sul")}");
            if (swMesh != null)
            {
                GameObject sw = new GameObject($"Calcada_AvRioBranco_{(side > 0 ? "Norte" : "Sul")}");
                sw.transform.SetParent(streetRoot.transform, false);
                sw.AddComponent<MeshFilter>().sharedMesh = swMesh;
                sw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalk };
                sw.AddComponent<MeshCollider>().sharedMesh = swMesh;
            }
        }

        // Calçada em pedra portuguesa ondulada CLARA/SUAVE SOMENTE diante da quadra do Banco do Brasil (esquina à esquina, lado Norte d=170..244m)
        Texture2D softCopacabanaTex = CreateSoftCopacabanaWavesTexture();
        if (softCopacabanaTex != null) { softCopacabanaTex.anisoLevel = 8; softCopacabanaTex.mipMapBias = -0.35f; }
        Texture2D softCopaNrm = CreateNormalMapFromTexture(softCopacabanaTex, "Tex_Calcada_BB_Normal.png", 1.8f);
        Material matBbCopacabanaSoft = CreateSavedMaterial("Mat_Calcada_BancoDoBrasil_PedraPortuguesa_Suave", stdShader, Color.white, softCopacabanaTex, 0.22f);
        matBbCopacabanaSoft.mainTextureScale = new Vector2(1.6f, 1.6f);
        ApplyNormalMapWithScale(matBbCopacabanaSoft, softCopaNrm, 0.55f);
        Vector2[] bbSidewalkPoly = new Vector2[]
        {
            new Vector2((rbA + rbFwd * 168f + rbNorth *  8.65f).x, (rbA + rbFwd * 168f + rbNorth *  8.65f).z),
            new Vector2((rbA + rbFwd * (rbLen - 8f) + rbNorth *  8.65f).x, (rbA + rbFwd * (rbLen - 8f) + rbNorth *  8.65f).z),
            new Vector2((rbA + rbFwd * (rbLen - 8f) + rbNorth * 20.00f).x, (rbA + rbFwd * (rbLen - 8f) + rbNorth * 20.00f).z),
            new Vector2((rbA + rbFwd * 168f + rbNorth * 20.00f).x, (rbA + rbFwd * 168f + rbNorth * 20.00f).z)
        };
        Mesh bbSwMesh = BuildExtrudedBuildingMesh(bbSidewalkPoly, 0.155f, "Mesh_Calcada_BancoDoBrasil_PedraPortuguesa");
        if (bbSwMesh != null)
        {
            GameObject bbSw = new GameObject("Calcada_BancoDoBrasil_PedraPortuguesa_EsquinaAEsquina");
            bbSw.transform.SetParent(streetRoot.transform, false);
            bbSw.AddComponent<MeshFilter>().sharedMesh = bbSwMesh;
            bbSw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matBbCopacabanaSoft };
            bbSw.AddComponent<MeshCollider>().sharedMesh = bbSwMesh;
        }

        // Grandes árvores "Coração-de-Negro" (copas enormes quase fechando a cúpula da Av. Rio Branco + frutos escuros no canteiro!) e bancos
        Material matCoracaoPod = CreateSavedMaterial("Mat_Fruto_CoracaoDeNegro", stdShader, new Color(0.14f, 0.08f, 0.05f), null, 0.25f);
        for (float d = 22f; d <= rbLen - 26f; d += 18f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 pos = rbA + rbFwd * d + rbNorth * (side * 9.8f);
                pos.y = 0.14f;

                if (((int)d / 18 + (side > 0 ? 0 : 1)) % 2 == 0)
                {
                    GameObject tree = new GameObject($"Arvore_CoracaoDeNegro_RioBranco_{d:F0}_{side}");
                    tree.transform.SetParent(streetRoot.transform, false);
                    tree.transform.position = pos;
                    AddPartCube(tree.transform, "Canteiro_Pedra", new Vector3(0f, 0.16f, 0f), new Vector3(2.2f, 0.32f, 2.2f), matCurb);
                    // Tronco alto e bifurcação em V projetada sobre o boulevard para vista livre sob a copa fechada
                    AddPartCylinder(tree.transform, "Tronco_Principal", new Vector3(0f, 2.75f, 0f), new Vector3(0.48f, 2.75f, 0.48f), matBenchWood);
                    Vector3 archIn = rbNorth * (-side * 1.4f);
                    AddPartCylinder(tree.transform, "Galho_Esq", new Vector3(-0.9f, 5.4f, 0.5f) + archIn * 0.4f, new Vector3(0.24f, 1.9f, 0.24f), matBenchWood).transform.localRotation = Quaternion.Euler(14f, 0f, 28f);
                    AddPartCylinder(tree.transform, "Galho_Dir", new Vector3( 0.9f, 5.4f, -0.5f) + archIn * 0.4f, new Vector3(0.24f, 1.9f, 0.24f), matBenchWood).transform.localRotation = Quaternion.Euler(-14f, 0f, -28f);
                    // Copa enorme de Coração-de-Negro (16.5m–18m avançando sobre o boulevard até quase fechar o topo!)
                    float cw = 16.5f + ((int)d % 3) * 0.9f;
                    AddPartSphere(tree.transform, "Copa_CoracaoNegro_Centro", new Vector3(0f, 7.9f, 0f) + archIn * 1.15f, new Vector3(cw, 4.4f, cw * 0.95f), matTreeCrown);
                    AddPartSphere(tree.transform, "Copa_CoracaoNegro_Lobe_N", new Vector3(cw * 0.22f, 7.4f, cw * 0.16f) + archIn, new Vector3(cw * 0.72f, 3.6f, cw * 0.68f), matTreeCrown);
                    AddPartSphere(tree.transform, "Copa_CoracaoNegro_Lobe_S", new Vector3(-cw * 0.22f, 7.5f, -cw * 0.18f) + archIn, new Vector3(cw * 0.70f, 3.5f, cw * 0.68f), matTreeCrown);
                    // Frutos caídos escuros característicos (vagens espirais/orelha de negro) no canteiro
                    for (int p = 0; p < 4; p++)
                    {
                        float ang = p * 90f * Mathf.Deg2Rad;
                        AddPartCylinder(tree.transform, $"Fruto_CoracaoNegro_{p}",
                            new Vector3(Mathf.Cos(ang) * 0.78f, 0.34f, Mathf.Sin(ang) * 0.78f),
                            new Vector3(0.16f, 0.04f, 0.11f), matCoracaoPod);
                    }
                }
                else
                {
                    GameObject bench = new GameObject($"Banco_RioBranco_{d:F0}_{side}");
                    bench.transform.SetParent(streetRoot.transform, false);
                    bench.transform.position = pos;
                    bench.transform.rotation = Quaternion.Euler(0f, rbYaw + (side > 0 ? 180f : 0f), 0f);
                    AddPartCube(bench.transform, "Assento", new Vector3(0f, 0.46f, 0f), new Vector3(2.0f, 0.08f, 0.52f), matBenchWood);
                    AddPartCube(bench.transform, "Encosto", new Vector3(0f, 0.76f, -0.22f), new Vector3(2.0f, 0.34f, 0.06f), matBenchWood);
                    AddPartCube(bench.transform, "Pe_E", new Vector3(-0.82f, 0.30f, 0f), new Vector3(0.08f, 0.60f, 0.48f), matCastIron);
                    AddPartCube(bench.transform, "Pe_D", new Vector3( 0.82f, 0.30f, 0f), new Vector3(0.08f, 0.60f, 0.48f), matCastIron);
                }
            }
        }

        // Bares e Restaurantes do Boulevard Av. Rio Branco (Frege, Bodega de Veio, Armazem Rio Branco, Cafe Cultural)
        // Diferentes da Rua da Moeda: MESAS E CADEIRAS DE MADEIRA + GUARDA-SOL QUADRADO + TOLDOS & LETREIROS!
        Material matWoodFurniture = CreateSavedMaterial("Mat_RioBranco_MesaCadeiraMadeira", stdShader, new Color(0.56f, 0.34f, 0.16f), null, 0.32f);
        Material matSqUmbrellaCream = CreateSavedMaterial("Mat_RioBranco_GuardaSolQuadrado_Creme", stdShader, new Color(0.95f, 0.92f, 0.83f), null, 0.12f);
        Material matSqUmbrellaOlive = CreateSavedMaterial("Mat_RioBranco_GuardaSolQuadrado_Verde", stdShader, new Color(0.18f, 0.36f, 0.24f), null, 0.12f);
        Material matBarSignBg = CreateSavedMaterial("Mat_RioBranco_Placa_Bar", stdShader, new Color(0.11f, 0.10f, 0.09f), null, 0.25f);
        Material matAwningBordeaux = CreateSavedMaterial("Mat_RioBranco_Toldo_Bordo", stdShader, new Color(0.48f, 0.12f, 0.12f), null, 0.18f);

        (string barName, float d, int side, int tableCount, bool oliveUmbrella)[] rioBrancoEstablishments = new[]
        {
            ("FRÊGE",              154f, +1, 4, false),
            ("BODEGA DE VÉIO",     122f, +1, 4, true),
            ("ARMAZÉM RIO BRANCO",  88f, -1, 4, false),
            ("CAFÉ RIO BRANCO",     54f, +1, 3, true),
            ("SÃO PEDRO BISTRÔ",    68f, -1, 3, true),
        };
        foreach (var est in rioBrancoEstablishments)
        {
            Vector3 barCenter = rbA + rbFwd * est.d + rbNorth * (est.side * 15.2f);
            barCenter.y = 0.145f;
            GameObject barGrp = new GameObject($"Estabelecimento_RioBranco_{est.barName}");
            barGrp.transform.SetParent(streetRoot.transform, false);
            barGrp.transform.position = barCenter;
            barGrp.transform.rotation = Quaternion.Euler(0f, rbYaw + (est.side > 0 ? 180f : 0f), 0f);

            // Toldo elegante + Placa luminosa do estabelecimento
            AddPartCube(barGrp.transform, "Toldo_Fachada", new Vector3(0f, 3.35f, -3.2f), new Vector3(11.5f, 0.14f, 2.4f), matAwningBordeaux).transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
            AddPartCube(barGrp.transform, "Letreiro_Fundo", new Vector3(0f, 3.85f, -3.9f), new Vector3(6.2f, 0.72f, 0.14f), matBarSignBg);
            GameObject signTxt = new GameObject($"Placa_{est.barName}");
            signTxt.transform.SetParent(barGrp.transform, false);
            signTxt.transform.localPosition = new Vector3(0f, 3.85f, -3.80f);
            signTxt.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var tm = signTxt.AddComponent<TextMesh>();
            tm.text = est.barName;
            tm.characterSize = 0.045f;
            tm.fontSize = 48;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(1f, 0.90f, 0.58f);

            Material umbMat = est.oliveUmbrella ? matSqUmbrellaOlive : matSqUmbrellaCream;
            for (int ti = 0; ti < est.tableCount; ti++)
            {
                float xOff = (ti - (est.tableCount - 1) * 0.5f) * 3.3f;
                Vector3 tLoc = new Vector3(xOff, 0f, (ti % 2 == 0) ? 0.25f : -0.35f);
                GameObject setGo = new GameObject($"MesaMadeira_GuardaSolQuadrado_{ti}");
                setGo.transform.SetParent(barGrp.transform, false);
                setGo.transform.localPosition = tLoc;

                // Mesa quadrada de madeira
                AddPartCube(setGo.transform, "Tampo_Madeira", new Vector3(0f, 0.76f, 0f), new Vector3(0.95f, 0.06f, 0.95f), matWoodFurniture);
                AddPartCube(setGo.transform, "Pedestal_Madeira", new Vector3(0f, 0.38f, 0f), new Vector3(0.14f, 0.76f, 0.14f), matWoodFurniture);
                AddPartCube(setGo.transform, "Base_Pe", new Vector3(0f, 0.04f, 0f), new Vector3(0.55f, 0.06f, 0.55f), matCastIron);

                // 4 cadeiras de madeira dobráveis/ripadas
                (Vector3 cp, float cy)[] chairs = new[] {
                    (new Vector3( 0.72f, 0f, 0f), -90f),
                    (new Vector3(-0.72f, 0f, 0f),  90f),
                    (new Vector3(0f, 0f,  0.72f), 180f),
                    (new Vector3(0f, 0f, -0.72f),   0f)
                };
                for (int ci = 0; ci < chairs.Length; ci++)
                {
                    GameObject ch = new GameObject($"Cadeira_Madeira_{ci}");
                    ch.transform.SetParent(setGo.transform, false);
                    ch.transform.localPosition = chairs[ci].cp;
                    ch.transform.localRotation = Quaternion.Euler(0f, chairs[ci].cy, 0f);
                    AddPartCube(ch.transform, "Assento", new Vector3(0f, 0.45f, 0f), new Vector3(0.42f, 0.05f, 0.42f), matWoodFurniture);
                    AddPartCube(ch.transform, "Encosto", new Vector3(0f, 0.72f, -0.18f), new Vector3(0.42f, 0.42f, 0.05f), matWoodFurniture);
                    AddPartCube(ch.transform, "Perna_E", new Vector3(-0.17f, 0.22f, 0f), new Vector3(0.05f, 0.44f, 0.38f), matWoodFurniture);
                    AddPartCube(ch.transform, "Perna_D", new Vector3( 0.17f, 0.22f, 0f), new Vector3(0.05f, 0.44f, 0.38f), matWoodFurniture);
                }

                // Guarda-sol QUADRADO (lona tensionada + haste central de madeira)
                AddPartCylinder(setGo.transform, "Haste_GuardaSol", new Vector3(0f, 1.55f, 0f), new Vector3(0.05f, 1.15f, 0.05f), matWoodFurniture);
                AddPartCube(setGo.transform, "Copa_GuardaSol_Quadrada", new Vector3(0f, 2.68f, 0f), new Vector3(2.65f, 0.14f, 2.65f), umbMat);
                AddPartCube(setGo.transform, "Cuspide_GuardaSol", new Vector3(0f, 2.82f, 0f), new Vector3(1.15f, 0.18f, 1.15f), umbMat);
            }
        }

        // 2. CAIS DA ALFÂNDEGA & ESPLANADA DO SHOPPING PAÇO ALFÂNDEGA (beira do Rio Capibaribe, x = -352..-322, z = -226..-135)
        Vector2[] caisDeckPoly = new Vector2[]
        {
            new Vector2(-346.5f, -135.0f),
            new Vector2(-325.0f, -135.0f),
            new Vector2(-315.0f, -225.0f),
            new Vector2(-334.5f, -225.0f)
        };
        Mesh deckMesh = BuildExtrudedBuildingMesh(caisDeckPoly, 0.16f, "Mesh_Esplanada_PacoAlfandega");
        if (deckMesh != null)
        {
            GameObject deck = new GameObject("Esplanada_Ribeirinha_PacoAlfandega");
            deck.transform.SetParent(streetRoot.transform, false);
            deck.AddComponent<MeshFilter>().sharedMesh = deckMesh;
            deck.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalk };
            deck.AddComponent<MeshCollider>().sharedMesh = deckMesh;
        }

        // Balaustrada de pedra ribeirinha + Palmeiras Imperiais + Postes Coloniais + Bancos olhando para o Rio Capibaribe!
        Vector3 wallA = new Vector3(-345.5f, 0.16f, -138.0f);
        Vector3 wallB = new Vector3(-334.0f, 0.16f, -222.0f);
        Vector3 wallFwd = (wallB - wallA).normalized;
        float wallLen = Vector3.Distance(wallA, wallB);
        float wallYaw = Mathf.Atan2(wallFwd.x, wallFwd.z) * Mathf.Rad2Deg;

        GameObject seaWall = AddPartCube(streetRoot.transform, "Balaustrada_Cais_Alfandega",
            (wallA + wallB) * 0.5f + Vector3.up * 0.45f, new Vector3(0.45f, 0.90f, wallLen), matRail);
        seaWall.transform.rotation = Quaternion.Euler(0f, wallYaw, 0f);

        for (float t = 6f; t <= wallLen - 6f; t += 12.5f)
        {
            Vector3 wp = wallA + wallFwd * t;
            GameObject pm = new GameObject($"Palmeira_PacoAlfandega_{t:F0}");
            pm.transform.SetParent(streetRoot.transform, false);
            pm.transform.position = wp + new Vector3(2.2f, 0f, 0f);
            AddPartCylinder(pm.transform, "Estipe", new Vector3(0f, 5.6f, 0f), new Vector3(0.44f, 5.6f, 0.44f), matPalmTrunk);
            for (int fr = 0; fr < 7; fr++)
                AddPartCube(pm.transform, $"Palma_{fr}", new Vector3(0f, 11.4f, 0f), new Vector3(0.58f, 0.14f, 4.6f), matPalmFrond).transform.localRotation = Quaternion.Euler(19f, fr * (360f / 7f), 0f);

            GameObject lp = new GameObject($"Poste_Colonial_Alfandega_{t:F0}");
            lp.transform.SetParent(streetRoot.transform, false);
            lp.transform.position = wp + new Vector3(1.2f, 0f, 2.8f);
            AddPartCylinder(lp.transform, "Base", new Vector3(0f, 0.45f, 0f), new Vector3(0.32f, 0.45f, 0.32f), matCastIron);
            AddPartCylinder(lp.transform, "Haste", new Vector3(0f, 2.55f, 0f), new Vector3(0.14f, 2.25f, 0.14f), matCastIron);
            AddPartSphere(lp.transform, "Globo", new Vector3(0f, 4.95f, 0f), new Vector3(0.46f, 0.58f, 0.46f), matWarmBulb);

            GameObject bn = new GameObject($"Banco_CaisAlfandega_{t:F0}");
            bn.transform.SetParent(streetRoot.transform, false);
            bn.transform.position = wp + new Vector3(1.6f, 0f, -2.4f);
            bn.transform.rotation = Quaternion.Euler(0f, wallYaw - 90f, 0f);
            AddPartCube(bn.transform, "Assento", new Vector3(0f, 0.46f, 0f), new Vector3(2.0f, 0.08f, 0.52f), matBenchWood);
            AddPartCube(bn.transform, "Encosto", new Vector3(0f, 0.76f, -0.22f), new Vector3(2.0f, 0.34f, 0.06f), matBenchWood);
        }
    }

    /// <summary>
    /// Urbanização completa da RUA DA GUIA (calçadas contínuas, bares com ombrelones, bancos e luminárias coloniais)
    /// + AVENIDA MARQUÊS DE OLINDA (calçadões Haussmann até a Ponte Maurício de Nassau, árvores, bancos e postes clássicos)!
    /// </summary>
    private static void BuildRuaDaGuiaAndMarquesOlindaStreetscapes(Transform parent, Shader stdShader)
    {
        GameObject root = new GameObject("06E_Rua_Da_Guia_E_Av_Marques_De_Olinda");
        root.transform.SetParent(parent, false);

        Texture2D slabTex = CreateBurleMarxConcreteSlabTexture();
        Material matSidewalkGuia = CreateSavedMaterial("Mat_Guia_Calcada_Pedra", stdShader, new Color(0.81f, 0.78f, 0.72f), slabTex, 0.14f);
        matSidewalkGuia.mainTextureScale = new Vector2(1.4f, 1.4f);
        Material matSidewalkMarques = CreateSavedMaterial("Mat_Marques_Calcada_Haussmann", stdShader, new Color(0.84f, 0.82f, 0.77f), slabTex, 0.14f);
        matSidewalkMarques.mainTextureScale = new Vector2(1.4f, 1.4f);
        Material matCurb = CreateSavedMaterial("Mat_RioBranco_MeioFio", stdShader, new Color(0.68f, 0.66f, 0.62f), null, 0.22f);
        Material matBenchWood = CreateSavedMaterial("Mat_BomJesus_BancoMadeira", stdShader, new Color(0.45f, 0.26f, 0.12f), null, 0.28f);
        Material matCastIron = CreateSavedMaterial("Mat_PracaArsenal_FerroColonial", stdShader, new Color(0.13f, 0.15f, 0.16f), null, 0.60f);
        Material matTreeCrown = CreateSavedMaterial("Mat_Copa_Arvore_RuaDaMoeda", stdShader, new Color(0.16f, 0.42f, 0.14f), null, 0.16f);
        Material matWarmBulb = new Material(RecifeShaderHelper.GetUnlitShader()) { color = new Color(1.0f, 0.88f, 0.52f) };
        Material matUmbrellaRed = CreateSavedMaterial("Mat_Guia_OmbreloneBordo", stdShader, new Color(0.68f, 0.14f, 0.16f), null, 0.25f);
        Material matUmbrellaCream = CreateSavedMaterial("Mat_Guia_OmbreloneCreme", stdShader, new Color(0.95f, 0.91f, 0.78f), null, 0.25f);
        Material matChairWood = CreateSavedMaterial("Mat_RuaDaMoeda_MesaBar", stdShader, new Color(0.54f, 0.32f, 0.16f), null, 0.30f);

        // 1. RUA DA GUIA (Trecho Sul Rio Branco -> Arsenal [-135.57, 72.8]..[-55.14, 208.43] + Trecho Norte [-55.14, 208.43]..[-33.15, 277.13])
        Vector3[] guiaPts = {
            new Vector3(-135.57f, 0.02f, 72.80f),
            new Vector3( -55.14f, 0.02f, 208.43f),
            new Vector3( -33.15f, 0.02f, 277.13f)
        };
        for (int s = 0; s < 2; s++)
        {
            Vector3 pA = guiaPts[s], pB = guiaPts[s + 1];
            Vector3 fwd = (pB - pA).normalized;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x).normalized;
            float len = Vector3.Distance(pA, pB);
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

            for (int side = -1; side <= 1; side += 2)
            {
                float innerOff = side * 4.35f;
                float outerOff = side * 9.40f;
                float startDist = (s == 0) ? 10f : 4f;
                Vector2[] swPoly = {
                    new Vector2((pA + fwd * startDist + right * innerOff).x,   (pA + fwd * startDist + right * innerOff).z),
                    new Vector2((pA + fwd * (len - 4f) + right * innerOff).x,  (pA + fwd * (len - 4f) + right * innerOff).z),
                    new Vector2((pA + fwd * (len - 4f) + right * outerOff).x,  (pA + fwd * (len - 4f) + right * outerOff).z),
                    new Vector2((pA + fwd * startDist + right * outerOff).x,   (pA + fwd * startDist + right * outerOff).z)
                };
                Mesh swMesh = BuildExtrudedBuildingMesh(swPoly, 0.13f, $"Mesh_Calcada_Guia_S{s}_{(side > 0 ? "L" : "O")}");
                if (swMesh != null)
                {
                    GameObject sw = new GameObject($"Calcada_RuaDaGuia_{s}_{side}");
                    sw.transform.SetParent(root.transform, false);
                    sw.AddComponent<MeshFilter>().sharedMesh = swMesh;
                    sw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalkGuia };
                    sw.AddComponent<MeshCollider>().sharedMesh = swMesh;
                }
            }

            // Postes coloniais, árvores e mesinhas de bar ao longo da Rua da Guia!
            for (float d = 14f; d <= len - 12f; d += 18f)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 pos = pA + fwd * d + right * (side * 5.25f);
                    pos.y = 0.13f;

                    bool placeLamp = (((int)d / 18 + (side > 0 ? 0 : 1)) % 2 == 0);
                    if (placeLamp)
                    {
                        GameObject lp = new GameObject($"Poste_Guia_{s}_{d:F0}_{side}");
                        lp.transform.SetParent(root.transform, false);
                        lp.transform.position = pos;
                        AddPartCylinder(lp.transform, "Base", new Vector3(0f, 0.42f, 0f), new Vector3(0.28f, 0.42f, 0.28f), matCastIron);
                        AddPartCylinder(lp.transform, "Haste", new Vector3(0f, 2.35f, 0f), new Vector3(0.12f, 2.05f, 0.12f), matCastIron);
                        AddPartSphere(lp.transform, "Globo", new Vector3(0f, 4.55f, 0f), new Vector3(0.42f, 0.52f, 0.42f), matWarmBulb);
                    }
                    else
                    {
                        GameObject tree = new GameObject($"Arvore_Guia_{s}_{d:F0}_{side}");
                        tree.transform.SetParent(root.transform, false);
                        tree.transform.position = pos;
                        AddPartCube(tree.transform, "Canteiro", new Vector3(0f, 0.14f, 0f), new Vector3(1.3f, 0.28f, 1.3f), matCurb);
                        AddPartCylinder(tree.transform, "Tronco", new Vector3(0f, 1.75f, 0f), new Vector3(0.24f, 1.75f, 0.24f), matBenchWood);
                        AddPartSphere(tree.transform, "Copa", new Vector3(0f, 3.95f, 0f), new Vector3(3.3f, 2.7f, 3.3f), matTreeCrown);
                    }

                    // Mesinhas de boteco boêmias na calçada dos bares (Lado Oeste Q150/Q130 -> Boi Voador / Barracão da Guia / As Galerias!)
                    if (side < 0 && ((int)d % 36 < 20))
                    {
                        Vector3 tablePos = pA + fwd * (d + 4.5f) + right * (side * 6.85f);
                        tablePos.y = 0.13f;
                        GameObject tb = new GameObject($"MesaBar_Guia_{s}_{d:F0}");
                        tb.transform.SetParent(root.transform, false);
                        tb.transform.position = tablePos;
                        tb.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                        AddPartCylinder(tb.transform, "Pe_Mesa", new Vector3(0f, 0.37f, 0f), new Vector3(0.08f, 0.37f, 0.08f), matCastIron);
                        AddPartCylinder(tb.transform, "Tampo", new Vector3(0f, 0.74f, 0f), new Vector3(0.82f, 0.04f, 0.82f), matChairWood);
                        AddPartCylinder(tb.transform, "Haste_Ombrelone", new Vector3(0f, 1.25f, 0f), new Vector3(0.04f, 1.05f, 0.04f), matBenchWood);
                        AddPartCylinder(tb.transform, "Ombrelone", new Vector3(0f, 2.25f, 0f), new Vector3(2.15f, 0.14f, 2.15f), (((int)d / 18) % 2 == 0) ? matUmbrellaRed : matUmbrellaCream);
                        for (int ci = -1; ci <= 1; ci += 2)
                            AddPartCube(tb.transform, $"Banqueta_{ci}", new Vector3(ci * 0.62f, 0.24f, 0f), new Vector3(0.36f, 0.48f, 0.36f), matChairWood);
                    }
                }
            }
        }

        // 2. AVENIDA MARQUÊS DE OLINDA (Cunha Marco Zero [-46.94,-10.85] -> Ponte Maurício de Nassau [-354.5,-66.4])
        Vector3 mqA = new Vector3(-46.94f, 0.02f, -10.85f);
        Vector3 mqB = new Vector3(-354.50f, 0.02f, -66.40f);
        Vector3 mqFwd = (mqB - mqA).normalized;
        Vector3 mqNorth = new Vector3(mqFwd.z, 0f, -mqFwd.x).normalized;
        float mqLen = Vector3.Distance(mqA, mqB);
        float mqYaw = Mathf.Atan2(mqFwd.x, mqFwd.z) * Mathf.Rad2Deg;

        for (int side = -1; side <= 1; side += 2)
        {
            float innerOff = side * 7.25f;
            float outerOff = side * 15.60f;
            Vector2[] swPoly = {
                new Vector2((mqA + mqFwd * 4f + mqNorth * innerOff).x,         (mqA + mqFwd * 4f + mqNorth * innerOff).z),
                new Vector2((mqA + mqFwd * (mqLen - 6f) + mqNorth * innerOff).x,(mqA + mqFwd * (mqLen - 6f) + mqNorth * innerOff).z),
                new Vector2((mqA + mqFwd * (mqLen - 6f) + mqNorth * outerOff).x,(mqA + mqFwd * (mqLen - 6f) + mqNorth * outerOff).z),
                new Vector2((mqA + mqFwd * 4f + mqNorth * outerOff).x,         (mqA + mqFwd * 4f + mqNorth * outerOff).z)
            };
            Mesh swMesh = BuildExtrudedBuildingMesh(swPoly, 0.14f, $"Mesh_Calcada_Marques_{(side > 0 ? "Norte" : "Sul")}");
            if (swMesh != null)
            {
                GameObject sw = new GameObject($"Calcada_MarquesDeOlinda_{(side > 0 ? "Norte" : "Sul")}");
                sw.transform.SetParent(root.transform, false);
                sw.AddComponent<MeshFilter>().sharedMesh = swMesh;
                sw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalkMarques };
                sw.AddComponent<MeshCollider>().sharedMesh = swMesh;
            }
        }

        // Arborização, luminárias Haussmann e bancos ao longo da Avenida Marquês de Olinda
        for (float d = 16f; d <= mqLen - 16f; d += 22f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 pos = mqA + mqFwd * d + mqNorth * (side * 8.6f);
                pos.y = 0.14f;

                GameObject lp = new GameObject($"Poste_Marques_{d:F0}_{side}");
                lp.transform.SetParent(root.transform, false);
                lp.transform.position = pos;
                AddPartCylinder(lp.transform, "Base", new Vector3(0f, 0.45f, 0f), new Vector3(0.32f, 0.45f, 0.32f), matCastIron);
                AddPartCylinder(lp.transform, "Haste", new Vector3(0f, 2.55f, 0f), new Vector3(0.14f, 2.25f, 0.14f), matCastIron);
                AddPartSphere(lp.transform, "Globo", new Vector3(0f, 4.95f, 0f), new Vector3(0.46f, 0.56f, 0.46f), matWarmBulb);

                Vector3 furnPos = mqA + mqFwd * (d + 11f) + mqNorth * (side * 8.9f);
                furnPos.y = 0.14f;
                if (((int)d / 22 + (side > 0 ? 0 : 1)) % 2 == 0)
                {
                    GameObject tree = new GameObject($"Arvore_Marques_{d:F0}_{side}");
                    tree.transform.SetParent(root.transform, false);
                    tree.transform.position = furnPos;
                    AddPartCube(tree.transform, "Canteiro", new Vector3(0f, 0.15f, 0f), new Vector3(1.5f, 0.30f, 1.5f), matCurb);
                    AddPartCylinder(tree.transform, "Tronco", new Vector3(0f, 1.85f, 0f), new Vector3(0.26f, 1.85f, 0.26f), matBenchWood);
                    AddPartSphere(tree.transform, "Copa", new Vector3(0f, 4.25f, 0f), new Vector3(3.9f, 3.0f, 3.9f), matTreeCrown);
                }
                else
                {
                    GameObject bench = new GameObject($"Banco_Marques_{d:F0}_{side}");
                    bench.transform.SetParent(root.transform, false);
                    bench.transform.position = furnPos;
                    bench.transform.rotation = Quaternion.Euler(0f, mqYaw + (side > 0 ? 180f : 0f), 0f);
                    AddPartCube(bench.transform, "Assento", new Vector3(0f, 0.46f, 0f), new Vector3(2.0f, 0.08f, 0.52f), matBenchWood);
                    AddPartCube(bench.transform, "Encosto", new Vector3(0f, 0.76f, -0.22f), new Vector3(2.0f, 0.34f, 0.06f), matBenchWood);
                    AddPartCube(bench.transform, "Pe_E", new Vector3(-0.82f, 0.30f, 0f), new Vector3(0.08f, 0.60f, 0.48f), matCastIron);
                    AddPartCube(bench.transform, "Pe_D", new Vector3( 0.82f, 0.30f, 0f), new Vector3(0.08f, 0.60f, 0.48f), matCastIron);
                }
            }
        }
    }

    /// <summary>
    /// Palácio Capibaribe Antônio Farias — Sede da Prefeitura do Recife (Av. Cais do Apolo, 925 · Jorge Martins Jr., 1975 · 17 Pavimentos / 60m).
    /// </summary>
    private static void BuildPrefeituraRecifeBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, bool isMainTower, Shader stdShader, List<Material> litMaterials)
    {
        Material matConcrete = CreateSavedMaterial("Mat_Prefeitura_ConcretoClaro", stdShader, new Color(0.84f, 0.83f, 0.80f), null, 0.22f);
        Material matStoneBase = CreateSavedMaterial("Mat_Prefeitura_Granito", stdShader, new Color(0.55f, 0.54f, 0.52f), null, 0.20f);
        Material matBrise = CreateSavedMaterial("Mat_Prefeitura_BriseCinza", stdShader, new Color(0.92f, 0.92f, 0.90f), null, 0.28f);
        Material matGlassDark = CreateSavedMaterial("Mat_Prefeitura_VidroVerdeFume", stdShader, new Color(0.14f, 0.24f, 0.26f), null, 0.80f);
        Material matGlassLit = CreateSavedMaterial("Mat_Prefeitura_VidroAceso", stdShader, new Color(0.24f, 0.28f, 0.25f), null, 0.78f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        // 1. Embasamento cívico exatamente no polígono GIS (8.1m..10.5m)
        float podiumH = Mathf.Max(8.4f, b.height_main_m);
        Mesh baseMesh = BuildExtrudedBuildingMesh(localPoly, podiumH, $"Mesh_Prefeitura_Podio_{b.osm_id}");
        if (baseMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = baseMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matConcrete, matStoneBase };
            bObj.AddComponent<MeshCollider>().sharedMesh = baseMesh;
        }

        // Embasamento com vitrines e pilares ao longo das faces do pódio
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i], pB2 = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA2, pB2);
            if (len < 4.5f) continue;
            Vector2 t2 = (pB2 - pA2) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wGo = new GameObject($"Podio_PCR_{i}");
            wGo.transform.SetParent(bObj.transform, false);
            wGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.06f;
            wGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);
            AddPartCube(wGo.transform, "Soco_Granito", new Vector3(0f, 0.45f, 0.04f), new Vector3(len, 0.90f, 0.16f), matStoneBase);
            AddPartCube(wGo.transform, "Marquise_PCR", new Vector3(0f, 4.35f, 0.32f), new Vector3(len + 0.2f, 0.38f, 0.68f), matBrise);
            AddPartCube(wGo.transform, "Platibanda_PCR", new Vector3(0f, podiumH - 0.25f, 0.14f), new Vector3(len + 0.15f, 0.50f, 0.30f), matBrise);

            int bays = Mathf.Max(2, Mathf.FloorToInt(len / 5.5f));
            float bw = len / bays;
            for (int bi = 0; bi <= bays; bi++)
                AddPartCube(wGo.transform, $"Pilar_{bi}", new Vector3(-len * 0.5f + bi * bw, podiumH * 0.5f, 0.12f), new Vector3(0.42f, podiumH, 0.28f), matBrise);
            for (int bi = 0; bi < bays; bi++)
            {
                float bx = -len * 0.5f + (bi + 0.5f) * bw;
                AddPartCube(wGo.transform, $"Galeria_T_{bi}", new Vector3(bx, 2.25f, 0.04f), new Vector3(bw - 0.55f, 3.2f, 0.08f), matGlassDark);
                AddPartCube(wGo.transform, $"Vidro_M_{bi}", new Vector3(bx, 6.2f, 0.04f), new Vector3(bw - 0.55f, 2.6f, 0.08f), (bi % 3 == 0) ? matGlassLit : matGlassDark);
            }
        }

        if (!isMainTower) return;

        // 2. TORRE MONUMENTAL DE 17 PAVIMENTOS (60.0m) DO PALÁCIO CAPIBARIBE ANTÔNIO FARIAS (PREFEITURA DO RECIFE)
        float towerW = 54.0f, towerD = 16.8f, towerBaseY = podiumH, towerH = 51.6f; // Topo = ~60.0m!
        GameObject tower = new GameObject("Torre_17Pav_PalacioCapibaribe_Prefeitura");
        tower.transform.SetParent(bObj.transform, false);
        tower.transform.localPosition = new Vector3(-2.5f, 0f, -1.0f);
        tower.transform.localRotation = Quaternion.Euler(0f, 8.2f, 0f); // Alinhado com a margem do Capibaribe & Cais do Apolo!

        AddPartCube(tower.transform, "Corpo_Torre_PCR", new Vector3(0f, towerBaseY + towerH * 0.5f, 0f), new Vector3(towerW, towerH, towerD), matConcrete);

        // 15 andares na torre acima do pódio (total 17 pavimentos reais!)
        int fls = 15;
        float fStep = (towerH - 2.4f) / fls;
        for (int s = -1; s <= 1; s += 2)
        {
            float faceZ = s * (towerD * 0.5f + 0.06f);
            for (int fl = 0; fl < fls; fl++)
            {
                float fy = towerBaseY + 1.0f + fl * fStep;
                AddPartCube(tower.transform, $"Peitoril_Torre_{s}_{fl}", new Vector3(0f, fy, faceZ), new Vector3(towerW + 0.35f, 0.42f, 0.32f), matBrise);
                for (int bi = 0; bi < 9; bi++)
                {
                    float bx = -24.0f + bi * 6.0f;
                    bool lit = ((fl * 5 + bi * 3 + (s > 0 ? 1 : 0)) % 7 < 2);
                    AddPartCube(tower.transform, $"Vidro_Torre_{s}_{fl}_{bi}", new Vector3(bx, fy + fStep * 0.52f, faceZ - s * 0.03f), new Vector3(5.45f, fStep * 0.54f, 0.08f), lit ? matGlassLit : matGlassDark);
                }
            }
            for (int c = -4; c <= 4; c++)
                AddPartCube(tower.transform, $"Pilar_Torre_{s}_{c}", new Vector3(c * 6.0f, towerBaseY + towerH * 0.5f, faceZ + s * 0.08f), new Vector3(0.45f, towerH, 0.34f), matBrise);
        }

        // Coroamento / Heliponto / Casa de Máquinas a 60–63.5m + Letreiro Azul/Branco Institucional + Mastros de Bandeiras no acesso Cais do Apolo!
        AddPartCube(tower.transform, "Atico_Prefeitura_63m", new Vector3(0f, towerBaseY + towerH + 1.75f, 0f), new Vector3(22.0f, 3.5f, 9.5f), matStoneBase);
        Material matPcrBlue = CreateSavedMaterial("Mat_Prefeitura_PlacaAzul", stdShader, new Color(0.06f, 0.28f, 0.62f), null, 0.42f);
        Material matFlagGreen = CreateSavedMaterial("Mat_Band_Verde", stdShader, new Color(0.08f, 0.56f, 0.22f), null, 0.25f);
        Material matFlagYellow = CreateSavedMaterial("Mat_Band_Amarelo", stdShader, new Color(0.96f, 0.80f, 0.10f), null, 0.25f);
        Material matMetal = CreateSavedMaterial("Mat_BRT_Aco", stdShader, new Color(0.75f, 0.77f, 0.80f), null, 0.65f);

        AddPartCube(tower.transform, "Placa_Prefeitura_Leste", new Vector3(0f, podiumH - 1.2f, 22.0f), new Vector3(14.5f, 1.15f, 0.25f), matPcrBlue);
        // 3 Mastros Cívicos (Brasil, Pernambuco, Recife) na esplanada frontal voltada ao Cais do Apolo!
        for (int mi = -1; mi <= 1; mi++)
        {
            float mx = 34.0f;
            float mz = mi * 4.5f - 8.0f;
            AddPartCylinder(tower.transform, $"Mastro_PCR_{mi}", new Vector3(mx, 5.5f, mz), new Vector3(0.10f, 5.5f, 0.10f), matMetal);
            Material fMat = (mi == -1) ? matFlagGreen : (mi == 0 ? matPcrBlue : matFlagYellow);
            AddPartCube(tower.transform, $"Bandeira_PCR_{mi}", new Vector3(mx + 1.15f, 10.2f, mz), new Vector3(2.2f, 1.35f, 0.06f), fMat);
        }
    }

    /// <summary>
    /// Tribunal Regional Federal da 5ª Região — TRF5 / Edifício Ministro Djaci Falcão (Av. Cais do Apolo — 70.6m!).
    /// </summary>
    private static void BuildTrf5Building(
        GameObject bObj, BuildingData b, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        Material matAcmSilver = CreateSavedMaterial("Mat_TRF5_ACMPrata", stdShader, new Color(0.83f, 0.86f, 0.90f), null, 0.42f);
        Material matGranite = CreateSavedMaterial("Mat_TRF5_Granito", stdShader, new Color(0.48f, 0.50f, 0.54f), null, 0.24f);
        Material matGlassBlue = CreateSavedMaterial("Mat_TRF5_VidroAzul", stdShader, new Color(0.12f, 0.26f, 0.36f), null, 0.85f);
        Material matGlassLit = CreateSavedMaterial("Mat_TRF5_VidroAceso", stdShader, new Color(0.24f, 0.30f, 0.36f), null, 0.80f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        float h = b.height_main_m > 25f ? b.height_main_m : 70.6f;
        Mesh m = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_TRF5_{b.osm_id}");
        if (m != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = m;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matAcmSilver, matGranite };
            bObj.AddComponent<MeshCollider>().sharedMesh = m;
        }

        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i], pB2 = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA2, pB2);
            if (len < 4.5f) continue;
            Vector2 t2 = (pB2 - pA2) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wGo = new GameObject($"Fachada_TRF5_{i}");
            wGo.transform.SetParent(bObj.transform, false);
            wGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.06f;
            wGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            AddPartCube(wGo.transform, "Podio_Granito_TRF5", new Vector3(0f, 2.6f, 0.08f), new Vector3(len + 0.2f, 5.2f, 0.22f), matGranite);
            AddPartCube(wGo.transform, "Marquise_TRF5", new Vector3(0f, 5.3f, 0.38f), new Vector3(len + 0.3f, 0.42f, 0.80f), matAcmSilver);

            int fls = 16;
            float fStep = (h - 6.0f) / fls;
            int bays = Mathf.Max(2, Mathf.FloorToInt(len / 5.5f));
            float bw = len / bays;
            for (int fl = 0; fl < fls; fl++)
            {
                float fy = 5.6f + fl * fStep;
                AddPartCube(wGo.transform, $"Faixa_ACM_{fl}", new Vector3(0f, fy, 0.14f), new Vector3(len + 0.16f, 0.44f, 0.26f), matAcmSilver);
                for (int bi = 0; bi < bays; bi++)
                {
                    float bx = -len * 0.5f + (bi + 0.5f) * bw;
                    bool lit = ((fl * 5 + bi * 3 + i) % 8 < 2);
                    AddPartCube(wGo.transform, $"Vidro_TRF5_{fl}_{bi}", new Vector3(bx, fy + fStep * 0.52f, 0.05f), new Vector3(bw - 0.38f, fStep * 0.56f, 0.08f), lit ? matGlassLit : matGlassBlue);
                }
            }
            for (int c = 0; c <= bays; c++)
                AddPartCube(wGo.transform, $"Montante_TRF5_{c}", new Vector3(-len * 0.5f + c * bw, h * 0.5f + 2.5f, 0.14f), new Vector3(0.32f, h - 5.0f, 0.26f), matAcmSilver);
        }
        AddPartCube(bObj.transform, "Coroa_Tecnica_TRF5", new Vector3(0f, h + 1.4f, 0f), new Vector3(14f, 2.8f, 11f), matGranite);
    }

    /// <summary>
    /// Réplica 1:1 da Estação BRT Via Livre Recife/PE (Istmo do Recife & Forte do Brum — Cais do Apolo):
    /// Plataforma elevada 0.90m, rampas nas pontas, fechamento em vidro verde/fumê, portas automáticas, testeira vermelha BRT e cobertura arqueada!
    /// </summary>
    private static void BuildEstacaoBrtViaLivreBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        Material matWhiteSteel = CreateSavedMaterial("Mat_BRT_EstruturaBranca", stdShader, new Color(0.95f, 0.96f, 0.97f), null, 0.48f);
        Material matRedBrand = CreateSavedMaterial("Mat_BRT_VermelhoViaLivre", stdShader, new Color(0.84f, 0.11f, 0.13f), null, 0.45f);
        Material matDarkSteel = CreateSavedMaterial("Mat_BRT_AcoChumbo", stdShader, new Color(0.20f, 0.22f, 0.25f), null, 0.62f);
        Material matPlatform = CreateSavedMaterial("Mat_BRT_PlataformaConcreto", stdShader, new Color(0.68f, 0.68f, 0.66f), null, 0.18f);
        Material matTactile = CreateSavedMaterial("Mat_BRT_PisoTatilAmarelo", stdShader, new Color(0.96f, 0.78f, 0.10f), null, 0.25f);
        Material matGlassGreen = CreateSavedMaterial("Mat_BRT_VidroTemperado", stdShader, new Color(0.18f, 0.34f, 0.34f), null, 0.85f);
        Material matRoofSilver = CreateSavedMaterial("Mat_BRT_TelhaAluminio", stdShader, new Color(0.76f, 0.79f, 0.82f), null, 0.55f);
        Material matAcLight = CreateSavedMaterial("Mat_BRT_LuzInterna", stdShader, new Color(0.95f, 0.96f, 0.92f), null, 0.40f);
        matAcLight.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matAcLight.SetColor("_EmissionColor", Color.black);
        matAcLight.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matAcLight)) litMaterials.Add(matAcLight);

        // Encontra o eixo longitudinal real da estação a partir do localPoly!
        float bestLen = 0f;
        Vector2 axisDir = Vector2.up;
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 d = localPoly[(i + 1) % localPoly.Length] - localPoly[i];
            if (d.magnitude > bestLen) { bestLen = d.magnitude; axisDir = d.normalized; }
        }
        float stLen = Mathf.Clamp(bestLen, 26f, 40f);
        float stWidth = 3.2f;
        float yaw = Mathf.Atan2(axisDir.x, axisDir.y) * Mathf.Rad2Deg;

        GameObject brt = new GameObject("Modelo_1a1_Estacao_BRT_Via_Livre_Recife");
        brt.transform.SetParent(bObj.transform, false);
        brt.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

        // 1. Plataforma elevada em nível (0.90m) com MeshCollider + faixa podotátil amarela nos dois embarques + rampas!
        GameObject plat = AddPartCube(brt.transform, "Plataforma_BRT", new Vector3(0f, 0.45f, 0f), new Vector3(stWidth, 0.90f, stLen - 4.0f), matPlatform);
        plat.AddComponent<BoxCollider>();
        AddPartCube(brt.transform, "PisoTatil_L", new Vector3(-stWidth * 0.42f, 0.91f, 0f), new Vector3(0.28f, 0.03f, stLen - 4.4f), matTactile);
        AddPartCube(brt.transform, "PisoTatil_D", new Vector3( stWidth * 0.42f, 0.91f, 0f), new Vector3(0.28f, 0.03f, stLen - 4.4f), matTactile);

        for (int end = -1; end <= 1; end += 2)
        {
            GameObject rmp = AddPartCube(brt.transform, $"Rampa_Acesso_{end}", new Vector3(0f, 0.45f, end * (stLen * 0.5f - 0.6f)), new Vector3(stWidth * 0.85f, 0.14f, 4.4f), matPlatform);
            rmp.transform.localRotation = Quaternion.Euler(end * -11.5f, 0f, 0f);
            rmp.AddComponent<BoxCollider>();
            for (int side = -1; side <= 1; side += 2)
                AddPartCube(brt.transform, $"Corrimao_{end}_{side}", new Vector3(side * (stWidth * 0.40f), 0.95f, end * (stLen * 0.5f - 0.6f)), new Vector3(0.08f, 0.08f, 4.4f), matDarkSteel).transform.localRotation = Quaternion.Euler(end * -11.5f, 0f, 0f);
            // Pórtico de entrada com letreiro vermelho VIA LIVRE e catraca
            AddPartCube(brt.transform, $"Portico_Entrada_{end}", new Vector3(0f, 3.35f, end * (stLen * 0.5f - 2.3f)), new Vector3(stWidth + 0.4f, 0.72f, 0.35f), matRedBrand);
            AddPartCube(brt.transform, $"Faixa_Branca_Entrada_{end}", new Vector3(0f, 3.35f, end * (stLen * 0.5f - 2.3f + end * 0.19f)), new Vector3(stWidth * 0.72f, 0.24f, 0.04f), matWhiteSteel);
            AddPartCube(brt.transform, $"Catracas_{end}", new Vector3(0f, 1.35f, end * (stLen * 0.5f - 3.6f)), new Vector3(stWidth * 0.68f, 0.90f, 0.32f), matDarkSteel);
        }

        // 2. Módulos metálicos fechados em vidro + 4 pares de portas deslizantes automáticas vermelhas/escuras!
        int mods = 8;
        float modLen = (stLen - 5.2f) / mods;
        float zStart = -(stLen - 5.2f) * 0.5f;
        for (int mi = 0; mi <= mods; mi++)
        {
            float mz = zStart + mi * modLen;
            for (int side = -1; side <= 1; side += 2)
                AddPartCube(brt.transform, $"Pilar_BRT_{mi}_{side}", new Vector3(side * (stWidth * 0.48f), 2.35f, mz), new Vector3(0.16f, 2.95f, 0.16f), matWhiteSteel);
            AddPartCube(brt.transform, $"Viga_Trans_{mi}", new Vector3(0f, 3.72f, mz), new Vector3(stWidth + 0.5f, 0.16f, 0.16f), matWhiteSteel);
        }
        for (int mi = 0; mi < mods; mi++)
        {
            float mz = zStart + (mi + 0.5f) * modLen;
            bool isDoorBay = (mi == 1 || mi == 2 || mi == 5 || mi == 6);
            for (int side = -1; side <= 1; side += 2)
            {
                float sx = side * (stWidth * 0.48f);
                AddPartCube(brt.transform, $"Painel_Inf_{mi}_{side}", new Vector3(sx, 1.15f, mz), new Vector3(0.08f, 0.50f, modLen - 0.16f), matDarkSteel);
                AddPartCube(brt.transform, $"Vidro_BRT_{mi}_{side}", new Vector3(sx, 2.35f, mz), new Vector3(0.05f, 2.05f, modLen - 0.16f), matGlassGreen);
                if (isDoorBay)
                    AddPartCube(brt.transform, $"Moldura_Porta_{mi}_{side}", new Vector3(sx + side * 0.04f, 2.30f, mz), new Vector3(0.08f, 2.15f, modLen * 0.58f), matRedBrand);
                AddPartCube(brt.transform, $"Testeira_Vermelha_{mi}_{side}", new Vector3(sx + side * 0.08f, 3.55f, mz), new Vector3(0.12f, 0.42f, modLen), matRedBrand);
            }
        }

        // 3. Cobertura arqueada dupla metálica + luminária interna + condensadores de ar-condicionado no teto!
        AddPartCylinder(brt.transform, "Cobertura_Arqueada_BRT", new Vector3(0f, 3.85f, 0f), new Vector3(stWidth + 1.15f, (stLen - 3.0f) * 0.5f, 0.65f), matRoofSilver).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        AddPartCube(brt.transform, "Forro_Luminaria_BRT", new Vector3(0f, 3.68f, 0f), new Vector3(0.95f, 0.10f, stLen - 6.5f), matAcLight);
        for (int ac = -1; ac <= 1; ac += 2)
            AddPartCube(brt.transform, $"ArCondicionado_BRT_{ac}", new Vector3(0f, 4.35f, ac * (stLen * 0.24f)), new Vector3(1.15f, 0.45f, 1.45f), matWhiteSteel);
    }

    /// <summary>
    /// Urbanização contínua da Avenida Cais do Apolo (do Porto Digital / Ponte Buarque até a Prefeitura do Recife nº 925):
    /// Calçadão ribeirinho à beira do Rio Capibaribe, balaustrada, calçadas dos edifícios, alameda de palmeiras imperiais, bancos e postes LED!
    /// </summary>
    private static void BuildCaisDoApoloAndPrefeituraStreetscape(Transform parent, Shader stdShader)
    {
        GameObject root = new GameObject("06F_Av_Cais_Do_Apolo_Ate_Prefeitura");
        root.transform.SetParent(parent, false);

        Texture2D slabTex = CreateBurleMarxConcreteSlabTexture();
        Material matPromenade = CreateSavedMaterial("Mat_CaisApolo_Calcada_Pedra", stdShader, new Color(0.83f, 0.81f, 0.76f), slabTex, 0.14f);
        matPromenade.mainTextureScale = new Vector2(1.4f, 1.4f);
        Material matCurb = CreateSavedMaterial("Mat_RioBranco_MeioFio", stdShader, new Color(0.68f, 0.66f, 0.62f), null, 0.22f);
        Material matRail = CreateSavedMaterial("Mat_Alfandega_BalaustradaPedra", stdShader, new Color(0.80f, 0.78f, 0.73f), null, 0.20f);
        Material matBenchWood = CreateSavedMaterial("Mat_BomJesus_BancoMadeira", stdShader, new Color(0.45f, 0.26f, 0.12f), null, 0.28f);
        Material matCastIron = CreateSavedMaterial("Mat_PracaArsenal_FerroColonial", stdShader, new Color(0.13f, 0.15f, 0.16f), null, 0.60f);
        Material matPalmTrunk = CreateSavedMaterial("Mat_PracaArsenal_TroncoPalmeira", stdShader, new Color(0.50f, 0.46f, 0.40f), null, 0.12f);
        Material matPalmFrond = CreateSavedMaterial("Mat_PracaArsenal_CopaPalmeira", stdShader, new Color(0.16f, 0.46f, 0.18f), null, 0.22f);
        Material matTreeCrown = CreateSavedMaterial("Mat_Copa_Arvore_RuaDaMoeda", stdShader, new Color(0.16f, 0.42f, 0.14f), null, 0.16f);
        Material matWarmBulb = new Material(RecifeShaderHelper.GetUnlitShader()) { color = new Color(1.0f, 0.90f, 0.60f) };

        // Passeio ribeirinho contínuo ESTRITAMENTE a Oeste de TODOS os prédios (zero invasão de edifícios nem de pista!)
        Vector3[] riverBank = {
            new Vector3(-304.0f, 0.02f, 102.0f),
            new Vector3(-287.5f, 0.02f, 220.0f),
            new Vector3(-272.0f, 0.02f, 335.0f),
            new Vector3(-250.5f, 0.02f, 445.0f),
            new Vector3(-242.0f, 0.02f, 560.0f),
            new Vector3(-214.0f, 0.02f, 820.0f),
            new Vector3(-206.0f, 0.02f,1015.0f)
        };

        for (int s = 0; s < riverBank.Length - 1; s++)
        {
            Vector3 a = riverBank[s], b = riverBank[s + 1];
            Vector3 fwd = (b - a).normalized;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x).normalized; // +right = Leste (terra firme em direção aos fundos dos prédios)
            float len = Vector3.Distance(a, b);
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

            // Passeio beira-rio sólido apenas ao longo da margem Oeste real do Rio Capibaribe
            Vector2[] westWalk = {
                new Vector2((a).x,               (a).z),
                new Vector2((b).x,               (b).z),
                new Vector2((b + right * 7.5f).x,(b + right * 7.5f).z),
                new Vector2((a + right * 7.5f).x,(a + right * 7.5f).z)
            };
            Mesh mWalk = BuildExtrudedBuildingMesh(westWalk, 0.14f, $"Mesh_Calcada_CaisApolo_{s}");
            if (mWalk != null)
            {
                GameObject wk = new GameObject($"Calcada_Ribeirinha_CaisApolo_{s}");
                wk.transform.SetParent(root.transform, false);
                wk.AddComponent<MeshFilter>().sharedMesh = mWalk;
                wk.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matPromenade };
                wk.AddComponent<MeshCollider>().sharedMesh = mWalk;
            }

            // Palmeiras Imperiais, postes e bancos na orla Capibaribe sem atravessar os edifícios
            for (float d = 10f; d <= len - 10f; d += 28f)
            {
                Vector3 wp = a + fwd * d + right * 3.0f;
                wp.y = 0.14f;

                GameObject lp = new GameObject($"Poste_CaisApolo_{s}_{d:F0}");
                lp.transform.SetParent(root.transform, false);
                lp.transform.position = wp;
                AddPartCylinder(lp.transform, "Base", new Vector3(0f, 0.45f, 0f), new Vector3(0.30f, 0.45f, 0.30f), matCastIron);
                AddPartCylinder(lp.transform, "Haste", new Vector3(0f, 2.75f, 0f), new Vector3(0.13f, 2.45f, 0.13f), matCastIron);
                AddPartSphere(lp.transform, "Globo", new Vector3(0f, 5.35f, 0f), new Vector3(0.45f, 0.56f, 0.45f), matWarmBulb);

                if (((int)d / 28 + s) % 2 == 0)
                {
                    GameObject pm = new GameObject($"Palmeira_CaisApolo_{s}_{d:F0}");
                    pm.transform.SetParent(root.transform, false);
                    pm.transform.position = wp - right * 1.4f;
                    AddPartCylinder(pm.transform, "Estipe", new Vector3(0f, 5.4f, 0f), new Vector3(0.40f, 5.4f, 0.40f), matPalmTrunk);
                    for (int fr = 0; fr < 6; fr++)
                        AddPartCube(pm.transform, $"Palma_{fr}", new Vector3(0f, 10.9f, 0f), new Vector3(0.54f, 0.12f, 4.2f), matPalmFrond).transform.localRotation = Quaternion.Euler(20f, fr * 60f, 0f);
                }
                else
                {
                    GameObject bn = new GameObject($"Banco_CaisApolo_{s}_{d:F0}");
                    bn.transform.SetParent(root.transform, false);
                    bn.transform.position = wp + right * 1.4f;
                    bn.transform.rotation = Quaternion.Euler(0f, yaw + 90f, 0f);
                    AddPartCube(bn.transform, "Assento", new Vector3(0f, 0.46f, 0f), new Vector3(2.0f, 0.08f, 0.52f), matBenchWood);
                    AddPartCube(bn.transform, "Encosto", new Vector3(0f, 0.76f, -0.22f), new Vector3(2.0f, 0.34f, 0.06f), matBenchWood);
                }
            }
        }

        // Praça / Esplanada Cívica diante da Prefeitura do Recife (X = -132 .. -90, Z = 930 .. 995)
        Vector2[] pcrPlaza = {
            new Vector2(-130f, 932f),
            new Vector2( -88f, 932f),
            new Vector2( -86f, 998f),
            new Vector2(-128f, 998f)
        };
        Mesh pzMesh = BuildExtrudedBuildingMesh(pcrPlaza, 0.14f, "Mesh_Esplanada_PrefeituraRecife");
        if (pzMesh != null)
        {
            GameObject pz = new GameObject("Esplanada_Civica_Prefeitura_Recife");
            pz.transform.SetParent(root.transform, false);
            pz.AddComponent<MeshFilter>().sharedMesh = pzMesh;
            pz.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matPromenade };
            pz.AddComponent<MeshCollider>().sharedMesh = pzMesh;
        }
    }

    /// <summary>
    /// Museu Cais do Sertão (Brasil Arquitetura, Av. Alfredo Lisboa — Armazém 10):
    /// Antigo galpão portuário + bloco suspenso em concreto amarelo-ocre sobre pilotis (Varanda Urbana) e fachada em cobogós brancos!
    /// </summary>
    private static void BuildCaisDoSertaoMuseumBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, bool isMainBlock, Shader stdShader, List<Material> litMaterials)
    {
        Material matOcre = CreateSavedMaterial("Mat_CaisSertao_ConcretoOcre", stdShader, new Color(0.84f, 0.56f, 0.24f), null, 0.18f);
        Material matDarkFloor = CreateSavedMaterial("Mat_CaisSertao_PisoVaranda", stdShader, new Color(0.46f, 0.44f, 0.41f), null, 0.18f);
        Material matCobogoWhite = CreateSavedMaterial("Mat_CaisSertao_CobogoBranco", stdShader, new Color(0.96f, 0.95f, 0.92f), null, 0.28f);
        Material matCobogoCutout = CreateSavedMaterial("Mat_CaisSertao_CobogoVazado_BrasilArq", stdShader, Color.white, CreateOrganicCobogoCutoutTexture(), 0.22f);
        RecifeShaderHelper.SetAlphaCutoutMode(matCobogoCutout, 0.45f, true);

        Material matPlankedOcre = CreateSavedMaterial("Mat_CaisSertao_ConcretoRipado", stdShader, new Color(0.76f, 0.50f, 0.22f), null, 0.14f);
        Material matWarehouseBrick = CreateSavedMaterial("Mat_CaisSertao_Armazem10", stdShader, new Color(0.95f, 0.94f, 0.91f), null, 0.20f);
        Material matDarkSteel = CreateSavedMaterial("Mat_CaisSertao_AcoPreto", stdShader, new Color(0.14f, 0.15f, 0.17f), null, 0.65f);
        Material matCactus = CreateSavedMaterial("Mat_CaisSertao_CaatingaVerde", stdShader, new Color(0.22f, 0.48f, 0.20f), null, 0.14f);
        Material matGlass = CreateSavedMaterial("Mat_CaisSertao_Vidro", stdShader, new Color(0.16f, 0.22f, 0.26f), null, 0.80f);
        Material matGlassLit = CreateSavedMaterial("Mat_CaisSertao_VidroAceso", stdShader, new Color(0.28f, 0.25f, 0.20f), null, 0.78f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        if (!isMainBlock)
        {
            // Bloco auxiliar sul deixado livre/baixo para não bloquear o Gramado em X em frente à Torre Malakoff
            AddPartCube(bObj.transform, "Passarela_Apoio_Sul", new Vector3(0f, 0.10f, 0f), new Vector3(12f, 0.20f, 26f), matDarkFloor);
            return;
        }

        // POSIÇÃO REAL CIRCULADA NA IMAGEM 4 (Píer Norte em frente à Torre Malakoff / SECTI / Receita Federal, ao Norte do Gramado X!)
        // Centro local do prédio real deslocado para (122f, 0, 315f) em coordenadas mundiais -> delta do pivô (86.7, 175.7)
        Vector3 worldOffset = new Vector3(122.0f - b.ux, 0f, 315.0f - b.uz);

        GameObject cs = new GameObject("Volume_BrasilArquitetura_CaisDoSertao_Real");
        cs.transform.SetParent(bObj.transform, false);
        cs.transform.localPosition = worldOffset;
        cs.transform.localRotation = Quaternion.Euler(0f, 18.5f, 0f);

        float L = 104.0f, W = 24.5f;
        // 1. Piso contínuo da Varanda Urbana + Mureta de aço na borda d'água
        AddPartCube(cs.transform, "Piso_Varanda_Urbana_Cais", new Vector3(0f, 0.11f, 0f), new Vector3(W + 6.0f, 0.22f, L + 16.0f), matDarkFloor).AddComponent<BoxCollider>();

        // 2. Dois núcleos extremos de apoio (Sul: Entrada/Bilheteria branca + Norte: Antigo Armazém 10 branco conforme Imagem 7!)
        AddPartCube(cs.transform, "Nucleo_Sul_Apoio", new Vector3(0f, 3.1f, -L * 0.42f), new Vector3(W - 1.2f, 6.2f, 15.0f), matCobogoWhite).AddComponent<BoxCollider>();
        AddPartCube(cs.transform, "Nucleo_Norte_Armazem10", new Vector3(0f, 4.4f, L * 0.44f), new Vector3(W + 1.5f, 8.8f, 22.0f), matWarehouseBrick).AddComponent<BoxCollider>();
        AddPartCube(cs.transform, "Vitrine_Recepcao_Oeste", new Vector3(-W * 0.28f, 2.8f, -L * 0.28f), new Vector3(W * 0.34f, 5.4f, 12.0f), matGlassLit);

        // 3. Grande Volume Protendido Suspenso sobre Vão Livre ~65m (y = 6.2m .. 16.4m) com subface ripada ocre (Imagem 5!)
        AddPartCube(cs.transform, "Forro_Ripado_Ocre_Varanda", new Vector3(0f, 6.38f, 0f), new Vector3(W - 0.35f, 0.45f, L - 0.35f), matPlankedOcre);
        AddPartCube(cs.transform, "Corpo_Interno_Galeria", new Vector3(0f, 11.4f, 0f), new Vector3(W - 3.6f, 9.2f, L - 18.0f), matOcre);
        AddPartCube(cs.transform, "Laje_Terraço_Ocre", new Vector3(0f, 16.25f, 0f), new Vector3(W + 0.6f, 0.60f, L + 0.6f), matOcre);

        // 4. Manto Envolvente em Cobogós Orgânicos Vazados (Brasil Arquitetura — Alpha Cutout permitindo ver através!)
        matCobogoCutout.mainTextureScale = new Vector2(18f, 4f);
        Material matCobogoEndCut = new Material(matCobogoCutout) { mainTextureScale = new Vector2(5f, 4f) };
        for (int side = -1; side <= 1; side += 2)
        {
            float sx = side * (W * 0.5f);
            GameObject cWall = AddPartCube(cs.transform, $"Manto_Cobogo_Vazado_{(side > 0 ? "Leste" : "Oeste")}",
                new Vector3(sx, 11.35f, 0f), new Vector3(0.28f, 10.1f, L), matCobogoCutout);
            AddPartCube(cs.transform, $"Longarina_Sup_{side}", new Vector3(sx, 16.42f, 0f), new Vector3(0.36f, 0.32f, L + 0.3f), matCobogoWhite);
            AddPartCube(cs.transform, $"Longarina_Inf_{side}", new Vector3(sx, 6.32f, 0f), new Vector3(0.36f, 0.32f, L + 0.3f), matCobogoWhite);
            // Nervuras verticais estruturais de sustentação dos painéis de cobogó
            for (int ri = 0; ri <= 10; ri++)
            {
                float rz = -L * 0.48f + (ri / 10f) * (L * 0.96f);
                AddPartCube(cs.transform, $"Montante_Cobogo_{side}_{ri}", new Vector3(sx, 11.35f, rz), new Vector3(0.34f, 10.1f, 0.24f), matCobogoWhite);
            }
        }
        for (int endSide = -1; endSide <= 1; endSide += 2)
        {
            float ez = endSide * (L * 0.5f);
            AddPartCube(cs.transform, $"Manto_Cobogo_Topo_{endSide}", new Vector3(0f, 11.35f, ez), new Vector3(W, 10.1f, 0.28f), matCobogoEndCut);
        }

        // 5. Terraço Rooftop (Imagens 6 e 7): Café/Restaurante em concreto ocre, pergulado metálico leve, grades pretas e cactos!
        AddPartCube(cs.transform, "Cafe_Terraco_Ocre", new Vector3(0f, 18.0f, -12.0f), new Vector3(13.5f, 3.0f, 24.0f), matOcre);
        AddPartCube(cs.transform, "Cafe_Terraco_Vidro", new Vector3(-2.5f, 17.8f, 8.0f), new Vector3(9.0f, 2.6f, 16.0f), matGlassLit);
        for (int px = -1; px <= 1; px += 2)
        {
            for (int pz = 0; pz < 5; pz++)
                AddPartCube(cs.transform, $"Pilar_Pergola_CS_{px}_{pz}", new Vector3(px * 6.0f, 17.9f, -2.0f + pz * 7.5f), new Vector3(0.18f, 2.8f, 0.18f), matDarkSteel);
        }
        for (int pz = 0; pz < 5; pz++)
            AddPartCube(cs.transform, $"Viga_Pergola_CS_{pz}", new Vector3(0f, 19.3f, -2.0f + pz * 7.5f), new Vector3(12.4f, 0.14f, 0.20f), matDarkSteel);

        // Guarda-corpo perimetral em aço preto no rooftop + Cactos da Caatinga (Imagem 6)
        AddPartCube(cs.transform, "Gradil_Rooftop_O", new Vector3(-W * 0.48f, 17.1f, 0f), new Vector3(0.08f, 1.15f, L - 1.5f), matDarkSteel);
        AddPartCube(cs.transform, "Gradil_Rooftop_L", new Vector3( W * 0.48f, 17.1f, 0f), new Vector3(0.08f, 1.15f, L - 1.5f), matDarkSteel);
        for (int ci = -4; ci <= 4; ci += 2)
            AddPartCylinder(cs.transform, $"Mandacaru_Rooftop_{ci}", new Vector3(-6.2f, 17.3f, ci * 8.5f), new Vector3(0.45f, 1.4f, 0.45f), matCactus);

        // Letreiro discreto "CAIS DO SERTAO" voltado para a Av. Alfredo Lisboa
        AddPartCube(cs.transform, "Placa_CaisDoSertao_Oeste", new Vector3(-W * 0.5f - 0.25f, 15.8f, -18f), new Vector3(0.14f, 0.90f, 14.5f), matOcre);
        AddPartCube(cs.transform, "Friso_Titulo_CaisSertao", new Vector3(-W * 0.5f - 0.34f, 15.8f, -18f), new Vector3(0.06f, 0.30f, 12.8f), matCobogoWhite);
    }

    private static Texture2D CreateOrganicCobogoCutoutTexture()
    {
        string path = $"{GEN_DIR}/Tex_Cobogo_BrasilArquitetura.png";
        int S = 512;
        Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
        Color whiteStone = new Color(0.96f, 0.95f, 0.92f, 1f);
        Color holeClear = new Color(0.96f, 0.95f, 0.92f, 0f);

        for (int y = 0; y < S; y++)
        {
            for (int x = 0; x < S; x++)
            {
                // Grid 4x4 módulos por tile com borda rígida + trama orgânica sinuosa (Brasil Arquitetura)
                int lx = x % 128;
                int ly = y % 128;
                float u = (lx / 128f) * Mathf.PI * 2f;
                float v = (ly / 128f) * Mathf.PI * 2f;
                bool frame = (lx < 7 || lx > 120 || ly < 7 || ly > 120);
                float ribA = Mathf.Abs(Mathf.Sin(u * 2f + Mathf.Cos(v * 2f) * 0.85f));
                float ribB = Mathf.Abs(Mathf.Cos(v * 2f - Mathf.Sin(u * 2f) * 0.85f));
                bool isSolid = frame || ribA < 0.24f || ribB < 0.24f;
                tex.SetPixel(x, y, isSolid ? whiteStone : holeClear);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.anisoLevel = 8;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>
    /// Constrói o Complexo Moinho Recife Business & Life + Moendo na Laje:
    /// Bateria de silos cilíndricos históricos brancos (~39m), torres corporativas retrofit em vidro/aço,
    /// cobertura em telha cerâmica/metálica nos galpões antigos e terraço rooftop "Moendo na Laje".
    /// </summary>
    private static void BuildMoinhoRecifeComplexBuilding(
        GameObject bObj, BuildingData b, RecifeBuildingMetadata meta, Vector2[] localPoly, Shader stdShader, Material matRoof, List<Material> litMaterials)
    {
        Material matConcrete = CreateSavedMaterial("Mat_Moinho_ConcretoClaro", stdShader, new Color(0.87f, 0.85f, 0.81f), null, 0.22f);
        Material matSiloWhite = CreateSavedMaterial("Mat_Moinho_SilosBrancos", stdShader, new Color(0.94f, 0.93f, 0.89f), null, 0.20f);
        Material matDarkSteel = CreateSavedMaterial("Mat_Moinho_AcoGrafite", stdShader, new Color(0.18f, 0.20f, 0.23f), null, 0.65f, 0.50f);
        Material matTerracotta = CreateSavedMaterial("Mat_Moinho_TelhaTerracota", stdShader, new Color(0.73f, 0.36f, 0.23f), null, 0.16f);
        Material matPergolaWood = CreateSavedMaterial("Mat_Moinho_DeckPergola", stdShader, new Color(0.56f, 0.36f, 0.20f), null, 0.25f);
        Material matGlassLit = CreateSavedMaterial("Mat_Moinho_VidroRetrofit", stdShader, new Color(0.22f, 0.32f, 0.42f), null, 0.84f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        bool isSiloCluster = (b.osm_id == 371961573 || b.osm_id == 371961512 || b.osm_id == 371961572);
        bool isMoendo = (b.osm_id == 371961590 || b.osm_id == 371961627);
        bool isWestShed = (b.osm_id == 371961486);

        float h = b.height_main_m > 4f ? b.height_main_m : 22f;
        if (b.osm_id == 371961627) h = 11.5f;
        if (isSiloCluster && h < 34f) h = 39.3f;

        meta.buildingName = isMoendo
            ? "Moinho Recife Business & Life · Moendo na Laje (Av. Alfredo Lisboa, 810)"
            : (isSiloCluster
                ? "Moinho Recife — Silos Cilíndricos Históricos (Rua de São Jorge)"
                : "Moinho Recife Business & Life — Complexo Retrofit");
        meta.streetName = isMoendo ? "Avenida Alfredo Lisboa" : "Rua de São Jorge";
        meta.houseNumber = isMoendo ? "810" : "240";
        meta.estimatedFloors = Mathf.Max(2, Mathf.RoundToInt(h / 3.4f));
        meta.heightMainMeters = h;
        meta.facadeColor = new Color(0.88f, 0.86f, 0.82f);
        meta.architecturalStyle = "Retrofit Industrial Contemporâneo (Antigos Silos & Moagem 1914 — Concreto Aparente, Pele de Vidro e Terraço Rooftop)";
        bObj.name = $"[Q{b.quadra:D3}] {meta.streetName}, {meta.houseNumber} - {meta.buildingName}";

        Mesh m = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_Moinho_{b.osm_id}");
        if (m != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = m;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { isSiloCluster ? matSiloWhite : matConcrete, matRoof };
            bObj.AddComponent<MeshCollider>().sharedMesh = m;
        }

        // Silos cilíndricos geminados icônicos subindo até a altura máxima!
        if (isSiloCluster || b.osm_id == 371961621 || b.osm_id == 371961590)
        {
            float cylH = isSiloCluster ? h + 2.2f : Mathf.Min(h + 1.2f, 27.5f);
            float cylR = isSiloCluster ? 3.2f : 2.3f;
            int rows = isSiloCluster ? 2 : 1;
            int cols = isSiloCluster ? 2 : 2;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    float sx = (c - (cols - 1) * 0.5f) * (cylR * 1.9f);
                    float sz = (r - (rows - 1) * 0.5f) * (cylR * 1.9f);
                    AddPartCylinder(bObj.transform, $"Silo_Cilindrico_{r}_{c}",
                        new Vector3(sx, cylH * 0.5f, sz), new Vector3(cylR * 2f, cylH * 0.5f, cylR * 2f), matSiloWhite);
                }
            }
            AddPartCube(bObj.transform, "Coroamento_Cabeca_Silos", new Vector3(0f, cylH + 1.1f, 0f), new Vector3(cylR * 3.8f, 2.2f, cylR * 2.8f), matDarkSteel);
        }

        // Lajes e faixas horizontais envidraçadas ao longo do perímetro (padrão Retrofit Moinho Recife)
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA = localPoly[i], pB = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA, pB);
            if (len < 6.0f) continue;
            Vector2 t2 = (pB - pA) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA + pB) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wall = new GameObject($"Fachada_Moinho_{i}");
            wall.transform.SetParent(bObj.transform, false);
            wall.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.08f;
            wall.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            int bands = Mathf.Clamp(Mathf.RoundToInt(h / 4.2f), 2, 8);
            for (int f = 0; f < bands; f++)
            {
                float fy = 2.6f + f * 3.8f;
                if (fy > h - 1.4f) break;
                AddPartCube(wall.transform, $"Vidro_Retrofit_{f}", new Vector3(0f, fy, 0.04f), new Vector3(len - 1.4f, 2.0f, 0.08f), matGlassLit);
                AddPartCube(wall.transform, $"Brise_Metal_{f}", new Vector3(0f, fy - 1.15f, 0.14f), new Vector3(len - 0.6f, 0.24f, 0.24f), matDarkSteel);
            }
        }

        // Terraço Panorâmico "Moendo na Laje" (pergulado de madeira/aço + bar + letreiro laranja/aço!)
        if (isMoendo)
        {
            AddPartCube(bObj.transform, "Deck_MoendoNaLaje", new Vector3(0f, h + 0.18f, 0f), new Vector3(14.0f, 0.36f, 26.0f), matPergolaWood);
            for (int px = -1; px <= 1; px += 2)
            {
                for (int pz = -2; pz <= 2; pz++)
                {
                    AddPartCube(bObj.transform, $"Pilar_Pergola_{px}_{pz}", new Vector3(px * 5.2f, h + 1.85f, pz * 4.8f), new Vector3(0.28f, 3.2f, 0.28f), matDarkSteel);
                }
            }
            for (int pz = -2; pz <= 2; pz++)
                AddPartCube(bObj.transform, $"Viga_Pergola_{pz}", new Vector3(0f, h + 3.45f, pz * 4.8f), new Vector3(11.0f, 0.22f, 0.30f), matDarkSteel);
            AddPartCube(bObj.transform, "Barra_Moendo_Laje", new Vector3(0f, h + 1.0f, 0f), new Vector3(4.5f, 1.4f, 10.0f), matTerracotta);
            AddPartCube(bObj.transform, "Letreiro_Moendo_Na_Laje", new Vector3(6.8f, h - 1.2f, 0f), new Vector3(0.20f, 1.35f, 14.0f), matTerracotta);
        }
        else if (isWestShed || b.osm_id == 371961635 || b.osm_id == 371961476)
        {
            // Galpão oeste anexo do Moinho com telhado inclinado em telha cerâmica marrom-terracota (visível na foto aérea!)
            float rw = Mathf.Max(8f, b.width_m * 0.72f);
            float rd = Mathf.Max(10f, b.depth_m * 0.72f);
            AddPartCube(bObj.transform, "Cobertura_Ceramica_Moinho", new Vector3(0f, h + 0.85f, 0f), new Vector3(rw, 1.4f, rd), matTerracotta);
        }
    }

    /// <summary>
    /// Constrói a EMPREL — Empresa Municipal de Informática (Rua do Brum, 123 — Frente Sul da Praça Tiradentes).
    /// </summary>
    private static void BuildEmprelBuilding(
        GameObject bObj, BuildingData b, RecifeBuildingMetadata meta, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        Material matStoneFacade = CreateSavedMaterial("Mat_EMPREL_FachadaTravertino", stdShader, new Color(0.86f, 0.85f, 0.82f), null, 0.22f);
        Material matTealAccent = CreateSavedMaterial("Mat_EMPREL_AzulTecnologia", stdShader, new Color(0.08f, 0.34f, 0.58f), null, 0.45f);
        Material matDarkSteel = CreateSavedMaterial("Mat_EMPREL_EsquadriaGrafite", stdShader, new Color(0.16f, 0.18f, 0.21f), null, 0.60f);
        Material matRoofConcrete = CreateSavedMaterial("Mat_EMPREL_LajeTopo", stdShader, new Color(0.72f, 0.72f, 0.70f), null, 0.18f);
        Material matGlassLit = CreateSavedMaterial("Mat_EMPREL_VidroInstitucional", stdShader, new Color(0.18f, 0.28f, 0.38f), null, 0.82f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        float h = b.height_main_m > 8f ? b.height_main_m : 11.8f;
        meta.buildingName = "EMPREL — Empresa Municipal de Informática do Recife (Rua do Brum, 123)";
        meta.streetName = "Rua do Brum / Travessa Tiradentes";
        meta.houseNumber = "123";
        meta.estimatedFloors = 3;
        meta.heightMainMeters = h;
        meta.facadeColor = new Color(0.85f, 0.86f, 0.88f);
        meta.architecturalStyle = "Edifício Empresarial Tecnológico (Embasamento em Granito Escuro, Fitas Envidraçadas Horizontais & Pórtico Institucional Azul)";
        bObj.name = $"[Q{b.quadra:D3}] Rua do Brum, 123 - EMPREL (Empresa Municipal de Informática)";

        Mesh m = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_EMPREL_{b.osm_id}");
        if (m != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = m;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matStoneFacade, matRoofConcrete };
            bObj.AddComponent<MeshCollider>().sharedMesh = m;
        }

        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA = localPoly[i], pB = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA, pB);
            if (len < 4.0f) continue;
            Vector2 t2 = (pB - pA) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA + pB) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wall = new GameObject($"Fachada_EMPREL_{i}");
            wall.transform.SetParent(bObj.transform, false);
            wall.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.08f;
            wall.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            // Base térrea grafite + 3 faixas de janelas contínuas + platibanda azul institucional EMPREL
            AddPartCube(wall.transform, "Base_Granito", new Vector3(0f, 1.5f, 0.05f), new Vector3(len + 0.1f, 3.0f, 0.14f), matDarkSteel);
            for (int fl = 0; fl < 3; fl++)
            {
                float fy = 2.6f + fl * 3.1f;
                if (fy > h - 1.0f) break;
                AddPartCube(wall.transform, $"Faixa_Vidro_{fl}", new Vector3(0f, fy, 0.07f), new Vector3(len - 1.2f, 1.75f, 0.08f), matGlassLit);
            }
            AddPartCube(wall.transform, "Friso_Azul_EMPREL", new Vector3(0f, h - 0.55f, 0.12f), new Vector3(len + 0.15f, 0.95f, 0.18f), matTealAccent);
            if (len > 14f)
            {
                AddPartCube(wall.transform, "Marquise_EMPREL", new Vector3(0f, 3.35f, 0.95f), new Vector3(Mathf.Min(len * 0.45f, 14f), 0.35f, 1.9f), matDarkSteel);
                AddPartCube(wall.transform, "Letreiro_EMPREL_Azul", new Vector3(0f, 4.15f, 1.1f), new Vector3(7.5f, 1.05f, 0.24f), matTealAccent);
            }
        }
    }

    /// <summary>
    /// Constrói as sedes do CESAR — Centro de Estudos e Sistemas Avançados do Recife & CESAR School
    /// (CESAR School Cais do Apolo, Prédio Bione 220 e Sede Apolo 81) em tijolo/terracota laranja CESAR + aço grafite & vidro.
    /// </summary>
    private static void BuildCesarCampusBuilding(
        GameObject bObj, BuildingData b, RecifeBuildingMetadata meta, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        Material matCesarOrange = CreateSavedMaterial("Mat_CESAR_LaranjaInstitucional", stdShader, new Color(0.92f, 0.38f, 0.10f), null, 0.35f);
        Material matBrickWarm = CreateSavedMaterial("Mat_CESAR_TerracotaCampus", stdShader, new Color(0.78f, 0.44f, 0.28f), null, 0.22f);
        Material matLightPanel = CreateSavedMaterial("Mat_CESAR_BriseClaro", stdShader, new Color(0.90f, 0.88f, 0.84f), null, 0.26f);
        Material matDarkFrame = CreateSavedMaterial("Mat_CESAR_Grafite", stdShader, new Color(0.15f, 0.17f, 0.20f), null, 0.62f);
        Material matGlassLit = CreateSavedMaterial("Mat_CESAR_VidroCampus", stdShader, new Color(0.20f, 0.28f, 0.36f), null, 0.84f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        bool isSchool = (b.osm_id == 371964318);
        bool isBione = (b.osm_id == 371961581);
        float h = isSchool ? 11.4f : (isBione ? 11.6f : (b.height_main_m > 12f ? b.height_main_m : 21.2f));

        meta.buildingName = isSchool
            ? "CESAR School — Campus Praça Tiradentes / Av. Cais do Apolo"
            : (isBione
                ? "CESAR — Prédio Bione (Rua Bione, 220 · Praça Tiradentes)"
                : "CESAR — Sede Apolo 81 (Centro de Estudos e Sistemas Avançados do Recife)");
        meta.streetName = isSchool ? "Avenida Cais do Apolo" : (isBione ? "Rua Bione" : "Rua do Apolo");
        meta.houseNumber = isBione ? "220" : (isSchool ? "77" : "81");
        meta.estimatedFloors = Mathf.Max(2, Mathf.RoundToInt(h / 3.4f));
        meta.heightMainMeters = h;
        meta.facadeColor = isSchool ? new Color(0.84f, 0.46f, 0.26f) : new Color(0.88f, 0.85f, 0.80f);
        meta.architecturalStyle = "Campus Tecnológico & Inovação (Brises Grafite, Esquadrias Panorâmicas e Identidade Visual Laranja CESAR)";
        bObj.name = $"[Q{b.quadra:D3}] {meta.streetName}, {meta.houseNumber} - {meta.buildingName}";

        Mesh m = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_CESAR_{b.osm_id}");
        if (m != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = m;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { isSchool ? matBrickWarm : matLightPanel, matDarkFrame };
            bObj.AddComponent<MeshCollider>().sharedMesh = m;
        }

        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA = localPoly[i], pB = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA, pB);
            if (len < 4.5f) continue;
            Vector2 t2 = (pB - pA) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA + pB) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wall = new GameObject($"Fachada_CESAR_{i}");
            wall.transform.SetParent(bObj.transform, false);
            wall.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.08f;
            wall.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            int floors = Mathf.Clamp(Mathf.RoundToInt(h / 3.4f), 2, 6);
            for (int fl = 0; fl < floors; fl++)
            {
                float fy = 2.0f + fl * 3.3f;
                if (fy > h - 1.1f) break;
                AddPartCube(wall.transform, $"Vidro_Campus_{fl}", new Vector3(0f, fy, 0.05f), new Vector3(len - 1.2f, 2.05f, 0.08f), matGlassLit);
                AddPartCube(wall.transform, $"Viga_Grafite_{fl}", new Vector3(0f, fy + 1.18f, 0.12f), new Vector3(len, 0.24f, 0.18f), matDarkFrame);
            }
            // Pilastras verticais ritmadas + Portal & Letreiro Laranja CESAR na fachada principal
            int mullions = Mathf.Clamp(Mathf.FloorToInt(len / 4.2f), 2, 12);
            for (int mi = 0; mi < mullions; mi++)
            {
                float mx = -len * 0.44f + (mi / (float)Mathf.Max(1, mullions - 1)) * (len * 0.88f);
                AddPartCube(wall.transform, $"Brise_V_{mi}", new Vector3(mx, h * 0.5f, 0.14f), new Vector3(0.22f, h - 0.8f, 0.20f), matDarkFrame);
            }
            if (len > 15f)
            {
                AddPartCube(wall.transform, "Portal_Laranja_CESAR", new Vector3(0f, 3.9f, 0.55f), new Vector3(Mathf.Min(11f, len * 0.35f), 0.55f, 1.1f), matCesarOrange);
                AddPartCube(wall.transform, "Placa_Laranja_CESAR", new Vector3(0f, h - 1.0f, 0.22f), new Vector3(8.5f, 1.25f, 0.22f), matCesarOrange);
            }
        }
    }

    /// <summary>
    /// Constrói os pavilhões históricos em L / quadra ao redor do Gramado e Quadra Poliesportiva (Rua do Observatório / Rua de São Jorge)
    /// com fachadas coloniais claras e telhado cerâmico duas águas em terracota, fiel à foto aérea!
    /// </summary>
    private static void BuildQuartelGramadoRoofBuilding(
        GameObject bObj, BuildingData b, RecifeBuildingMetadata meta, Vector2[] localPoly, Shader stdShader, Material matRoof, List<Material> litMaterials)
    {
        Material matWallSand = CreateSavedMaterial("Mat_Quartel_AlvenariaAreia", stdShader, new Color(0.89f, 0.85f, 0.77f), null, 0.18f);
        Material matTileRoof = CreateSavedMaterial("Mat_Quartel_TelhaCeramica", stdShader, new Color(0.74f, 0.35f, 0.22f), null, 0.16f);
        Material matWindowWood = CreateSavedMaterial("Mat_Quartel_EsquadriaColonial", stdShader, new Color(0.22f, 0.26f, 0.30f), null, 0.50f);

        float h = b.height_main_m > 5f ? b.height_main_m : 12.6f;
        meta.buildingName = (b.osm_id == 371964323)
            ? "Pavilhão Histórico em L — Campo Gramado & Quadra (Rua do Brum / Observatório)"
            : "Pavilhão Leste — Complexo Esportivo & Rua de São Jorge";
        meta.streetName = (b.osm_id == 371964323) ? "Rua do Observatório / Rua do Brum" : "Rua de São Jorge";
        meta.estimatedFloors = 3;
        meta.heightMainMeters = h;
        meta.facadeColor = new Color(0.89f, 0.85f, 0.77f);
        meta.architecturalStyle = "Arquitetura Militar/Institucional Histórica (Telhado Cerâmico em Duas Águas & Janelas Ritmadas)";
        bObj.name = $"[Q{b.quadra:D3}] {meta.streetName} - {meta.buildingName}";

        Mesh m = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_QuartelGramado_{b.osm_id}");
        if (m != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = m;
            // Usa telhado em terracota visível de cima (conforme foto aérea real!)
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matWallSand, matTileRoof };
            bObj.AddComponent<MeshCollider>().sharedMesh = m;
        }

        // Cornija de beiral + janelas coloniais ao redor das fachadas
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA = localPoly[i], pB = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA, pB);
            if (len < 4.5f) continue;
            Vector2 t2 = (pB - pA) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA + pB) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wall = new GameObject($"Fachada_Quartel_{i}");
            wall.transform.SetParent(bObj.transform, false);
            wall.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.08f;
            wall.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            AddPartCube(wall.transform, "Beiral_Telhado", new Vector3(0f, h - 0.15f, 0.16f), new Vector3(len + 0.35f, 0.42f, 0.48f), matTileRoof);
            int cols = Mathf.Clamp(Mathf.FloorToInt(len / 3.8f), 2, 16);
            for (int ci = 0; ci < cols; ci++)
            {
                float wx = -len * 0.44f + (ci / (float)Mathf.Max(1, cols - 1)) * (len * 0.88f);
                AddPartCube(wall.transform, $"Janela_T_{ci}", new Vector3(wx, 3.0f, 0.05f), new Vector3(1.15f, 2.2f, 0.10f), matWindowWood);
                if (h > 8.5f)
                    AddPartCube(wall.transform, $"Janela_Sup_{ci}", new Vector3(wx, 7.8f, 0.05f), new Vector3(1.15f, 2.2f, 0.10f), matWindowWood);
            }
        }
    }

    /// <summary>
    /// Constrói três elementos urbanos-chave visíveis na foto aérea:
    /// 1) Gramado de Futebol + Quadra Poliesportiva Azul no pátio entre Rua do Observatório, Rua do Brum e Rua de São Jorge;
    /// 2) Praça Tiradentes completa (caminhos em X em pedra portuguesa, rotatória central, monumento, 4 canteiros gramados, árvores e bancos)
    ///    exatamente entre a EMPREL (sul) e o CESAR Prédio Bione (norte).
    /// </summary>
    private static void BuildTiradentesGramadoAndMalakoffWallStreetscape(Transform parent, Shader stdShader)
    {
        Material matGrassRich = CreateSavedMaterial("Mat_Urbano_GramadoEsportivo", stdShader, new Color(0.19f, 0.50f, 0.21f), null, 0.12f);
        Material matGrassStripe = CreateSavedMaterial("Mat_Urbano_GramadoFaixaClara", stdShader, new Color(0.24f, 0.57f, 0.25f), null, 0.12f);
        Material matCourtBlue = CreateSavedMaterial("Mat_Urbano_QuadraAzul", stdShader, new Color(0.20f, 0.36f, 0.64f), null, 0.24f);
        Material matLineWhite = CreateSavedMaterial("Mat_Urbano_LinhasCampo", stdShader, new Color(0.96f, 0.97f, 0.98f), null, 0.30f);
        Material matPavingWalk = CreateSavedMaterial("Mat_Tiradentes_CalcadaPedra", stdShader, new Color(0.75f, 0.72f, 0.67f), null, 0.15f);
        Material matCurbGranite = CreateSavedMaterial("Mat_Tiradentes_MeioFio", stdShader, new Color(0.84f, 0.81f, 0.76f), null, 0.20f);
        Material matParkGrass = CreateSavedMaterial("Mat_Tiradentes_GramadoCanteiro", stdShader, new Color(0.22f, 0.52f, 0.22f), null, 0.10f);
        Material matBronze = CreateSavedMaterial("Mat_Tiradentes_BronzeMonumento", stdShader, new Color(0.28f, 0.22f, 0.14f), null, 0.55f, 0.72f);
        Material matWoodBench = CreateSavedMaterial("Mat_Tiradentes_BancoMadeira", stdShader, new Color(0.46f, 0.28f, 0.15f), null, 0.22f);
        Material matIron = CreateSavedMaterial("Mat_Tiradentes_FerroPoste", stdShader, new Color(0.14f, 0.16f, 0.18f), null, 0.62f, 0.65f);
        Material matTrunk = CreateSavedMaterial("Mat_Urbano_TroncoArvore", stdShader, new Color(0.36f, 0.25f, 0.17f), null, 0.08f);
        Material matCrown = CreateSavedMaterial("Mat_Urbano_CopaTropical", stdShader, new Color(0.17f, 0.44f, 0.19f), null, 0.10f);

        GameObject root = new GameObject("06H_Praca_Tiradentes_E_Gramado_Quadra");
        root.transform.SetParent(parent, false);

        // =========================================================================
        // A. GRAMADO DE FUTEBOL & QUADRA POLIESPORTIVA AZUL (Pátio Norte da Torre Malakoff)
        // Pátio aberto entre OSM 371964323 (Sul), Rua de São Jorge 371961544 (Leste) e Rua do Brum (Oeste)
        // =========================================================================
        GameObject compRoot = new GameObject("Complexo_Esportivo_Gramado_E_Quadra");
        compRoot.transform.SetParent(root.transform, false);
        compRoot.transform.position = new Vector3(-28.0f, 0.07f, 355.0f);
        compRoot.transform.rotation = Quaternion.Euler(0f, 13.0f, 0f);

        // Base pavimentada clara unindo campo e quadra
        AddPartCube(compRoot.transform, "Base_Patio_Esportivo", new Vector3(0f, 0.01f, 0f), new Vector3(54.0f, 0.08f, 72.0f), matPavingWalk);

        // 1. Campo de Futebol Gramado (ao Norte do pátio: 46m x 29m com faixas listradas + marcas brancas + traves)
        GameObject pitch = new GameObject("Campo_Futebol_Gramado");
        pitch.transform.SetParent(compRoot.transform, false);
        pitch.transform.localPosition = new Vector3(-2.0f, 0.04f, 17.5f);
        AddPartCube(pitch.transform, "Gramado_Base", new Vector3(0f, 0.01f, 0f), new Vector3(46.0f, 0.08f, 29.0f), matGrassRich);
        for (int si = -3; si <= 3; si += 2)
            AddPartCube(pitch.transform, $"Faixa_Gramado_{si}", new Vector3(si * 5.6f, 0.055f, 0f), new Vector3(5.6f, 0.015f, 28.8f), matGrassStripe);
        // Linhas brancas (laterais, linhas de fundo, linha central, círculo e áreas)
        AddPartCube(pitch.transform, "Linha_N", new Vector3(0f, 0.068f, 13.6f), new Vector3(44.2f, 0.015f, 0.24f), matLineWhite);
        AddPartCube(pitch.transform, "Linha_S", new Vector3(0f, 0.068f, -13.6f), new Vector3(44.2f, 0.015f, 0.24f), matLineWhite);
        AddPartCube(pitch.transform, "Linha_O", new Vector3(-22.0f, 0.068f, 0f), new Vector3(0.24f, 0.015f, 27.4f), matLineWhite);
        AddPartCube(pitch.transform, "Linha_L", new Vector3(22.0f, 0.068f, 0f), new Vector3(0.24f, 0.015f, 27.4f), matLineWhite);
        AddPartCube(pitch.transform, "Linha_Meio", new Vector3(0f, 0.068f, 0f), new Vector3(0.22f, 0.015f, 27.2f), matLineWhite);
        AddPartCylinder(pitch.transform, "Circulo_Central", new Vector3(0f, 0.066f, 0f), new Vector3(7.2f, 0.01f, 7.2f), matLineWhite);
        AddPartCylinder(pitch.transform, "Miolo_Central_Verde", new Vector3(0f, 0.068f, 0f), new Vector3(6.7f, 0.011f, 6.7f), matGrassRich);
        // Traves dos dois lados
        for (int side = -1; side <= 1; side += 2)
        {
            float gx = side * 22.15f;
            AddPartCube(pitch.transform, $"Poste_Gol_1_{side}", new Vector3(gx, 1.15f, -2.4f), new Vector3(0.14f, 2.3f, 0.14f), matLineWhite);
            AddPartCube(pitch.transform, $"Poste_Gol_2_{side}", new Vector3(gx, 1.15f,  2.4f), new Vector3(0.14f, 2.3f, 0.14f), matLineWhite);
            AddPartCube(pitch.transform, $"Travessao_{side}", new Vector3(gx, 2.26f, 0f), new Vector3(0.14f, 0.14f, 4.95f), matLineWhite);
        }

        // 2. Quadra Poliesportiva Azul (ao Sul do campo: 25m x 16m, azul vivo com marcações brancas!)
        GameObject court = new GameObject("Quadra_Poliesportiva_Azul");
        court.transform.SetParent(compRoot.transform, false);
        court.transform.localPosition = new Vector3(4.0f, 0.04f, -16.5f);
        AddPartCube(court.transform, "Piso_Quadra_Azul", new Vector3(0f, 0.02f, 0f), new Vector3(25.0f, 0.09f, 16.5f), matCourtBlue);
        AddPartCube(court.transform, "Quadra_Linha_N", new Vector3(0f, 0.072f, 7.5f), new Vector3(23.6f, 0.015f, 0.18f), matLineWhite);
        AddPartCube(court.transform, "Quadra_Linha_S", new Vector3(0f, 0.072f, -7.5f), new Vector3(23.6f, 0.015f, 0.18f), matLineWhite);
        AddPartCube(court.transform, "Quadra_Linha_O", new Vector3(-11.7f, 0.072f, 0f), new Vector3(0.18f, 0.015f, 15.2f), matLineWhite);
        AddPartCube(court.transform, "Quadra_Linha_L", new Vector3(11.7f, 0.072f, 0f), new Vector3(0.18f, 0.015f, 15.2f), matLineWhite);
        AddPartCube(court.transform, "Quadra_Linha_Meio", new Vector3(0f, 0.072f, 0f), new Vector3(0.16f, 0.015f, 15.0f), matLineWhite);
        // Árvores tropicais sombreando o pátio entre campo e quadra (como na foto aérea)
        Vector3[] courtyardTrees = {
            new Vector3(-19f, 0f, -6f), new Vector3(-16f, 0f, -18f), new Vector3(20f, 0f, -3f),
            new Vector3(-23f, 0f, 2f), new Vector3(19f, 0f, 25f)
        };
        for (int ti = 0; ti < courtyardTrees.Length; ti++)
        {
            Vector3 tp = courtyardTrees[ti];
            AddPartCylinder(compRoot.transform, $"Tronco_Patio_{ti}", tp + new Vector3(0f, 2.4f, 0f), new Vector3(0.42f, 2.4f, 0.42f), matTrunk);
            AddPartSphere(compRoot.transform, $"Copa_Patio_{ti}", tp + new Vector3(0f, 5.4f, 0f), new Vector3(5.6f, 3.8f, 5.6f), matCrown);
        }

        // =========================================================================
        // B. PRAÇA TIRADENTES (entre EMPREL ao Sul / Tv. Tiradentes e CESAR Bione ao Norte / Rua Bione)
        // Em Unity (Euler +Y), as fachadas do quarteirão inclinam +10.2°! Centro exato (-98.5f, 487.0f).
        // =========================================================================
        GameObject praca = new GameObject("Praca_Tiradentes_Completa");
        praca.transform.SetParent(root.transform, false);
        praca.transform.position = new Vector3(-98.5f, 0.09f, 487.0f);
        praca.transform.rotation = Quaternion.Euler(0f, 10.2f, 0f);

        float pW = 58.0f, pD = 48.0f;
        // Passeio periférico completo + meio-fio
        AddPartCube(praca.transform, "Piso_Base_PracaTiradentes", new Vector3(0f, 0.02f, 0f), new Vector3(pW, 0.14f, pD), matPavingWalk);
        AddPartCube(praca.transform, "MeioFio_N", new Vector3(0f, 0.06f, pD * 0.5f), new Vector3(pW + 0.4f, 0.18f, 0.35f), matCurbGranite);
        AddPartCube(praca.transform, "MeioFio_S", new Vector3(0f, 0.06f, -pD * 0.5f), new Vector3(pW + 0.4f, 0.18f, 0.35f), matCurbGranite);
        AddPartCube(praca.transform, "MeioFio_L", new Vector3(pW * 0.5f, 0.06f, 0f), new Vector3(0.35f, 0.18f, pD + 0.4f), matCurbGranite);
        AddPartCube(praca.transform, "MeioFio_O", new Vector3(-pW * 0.5f, 0.06f, 0f), new Vector3(0.35f, 0.18f, pD + 0.4f), matCurbGranite);

        // 4 grandes canteiros gramados em quadrantes deixando corredores axiais & em X
        for (int qx = -1; qx <= 1; qx += 2)
        {
            for (int qz = -1; qz <= 1; qz += 2)
            {
                Vector3 qCenter = new Vector3(qx * 13.8f, 0.08f, qz * 11.4f);
                AddPartCube(praca.transform, $"Canteiro_Gramado_{qx}_{qz}", qCenter, new Vector3(20.0f, 0.14f, 16.0f), matParkGrass);
                // Árvores tropicais frondosas em cada quadrante (sombreamento fiel à foto aérea)
                AddPartCylinder(praca.transform, $"Tronco_PracaA_{qx}_{qz}", qCenter + new Vector3(-3.4f, 2.5f, 1.8f), new Vector3(0.45f, 2.5f, 0.45f), matTrunk);
                AddPartSphere(praca.transform, $"Copa_PracaA_{qx}_{qz}", qCenter + new Vector3(-3.4f, 5.7f, 1.8f), new Vector3(6.4f, 4.0f, 6.4f), matCrown);
                AddPartCylinder(praca.transform, $"Tronco_PracaB_{qx}_{qz}", qCenter + new Vector3(4.0f, 2.3f, -2.2f), new Vector3(0.40f, 2.3f, 0.40f), matTrunk);
                AddPartSphere(praca.transform, $"Copa_PracaB_{qx}_{qz}", qCenter + new Vector3(4.0f, 5.2f, -2.2f), new Vector3(5.6f, 3.6f, 5.6f), matCrown);
            }
        }

        // =========================================================================
        // C. GRAMADO DO CAIS DO SERTÃO (Marcado com 'X' na Imagem 4 — em frente aos fundos da Torre Malakoff / Alfredo Lisboa)
        // =========================================================================
        GameObject csLawn = new GameObject("Gramado_Cais_Do_Sertao_AlfredoLisboa");
        csLawn.transform.SetParent(root.transform, false);
        csLawn.transform.position = new Vector3(82.0f, 0.09f, 198.0f);
        csLawn.transform.rotation = Quaternion.Euler(0f, 20.5f, 0f);

        float gW = 36.0f, gD = 66.0f;
        AddPartCube(csLawn.transform, "Piso_Cais_Gramado", new Vector3(0f, 0.02f, 0f), new Vector3(gW, 0.14f, gD), matPavingWalk);
        // 4 grandes canteiros gramados recortados por passeios em cruz / X (como foto aérea real do gramado ao lado do Cais!)
        for (int lx = -1; lx <= 1; lx += 2)
        {
            for (int lz = -1; lz <= 1; lz += 2)
            {
                Vector3 gc = new Vector3(lx * 7.8f, 0.08f, lz * 15.2f);
                AddPartCube(csLawn.transform, $"Gramado_CS_{lx}_{lz}", gc, new Vector3(13.2f, 0.15f, 25.5f), matGrassRich);
                AddPartCylinder(csLawn.transform, $"Tronco_CS_{lx}_{lz}", gc + new Vector3(0f, 2.4f, 0f), new Vector3(0.38f, 2.4f, 0.38f), matTrunk);
                AddPartSphere(csLawn.transform, $"Copa_CS_{lx}_{lz}", gc + new Vector3(0f, 5.4f, 0f), new Vector3(5.6f, 3.8f, 5.6f), matCrown);
            }
        }
        // Bancos e guarda-corpo na borda do mar do Gramado do Cais do Sertão
        for (int bi = -2; bi <= 2; bi++)
            AddPartCube(csLawn.transform, $"Banco_Orla_CS_{bi}", new Vector3(gW * 0.42f, 0.35f, bi * 13.0f), new Vector3(0.65f, 0.50f, 2.2f), matWoodBench);

        // Rotatória central elevada + Monumento & Busto de Tiradentes!
        AddPartCylinder(praca.transform, "Praca_Rotatoria_MeioFio", new Vector3(0f, 0.09f, 0f), new Vector3(16.5f, 0.16f, 16.5f), matCurbGranite);
        AddPartCylinder(praca.transform, "Praca_Rotatoria_Piso", new Vector3(0f, 0.12f, 0f), new Vector3(15.6f, 0.14f, 15.6f), matPavingWalk);
        AddPartCube(praca.transform, "Pedestal_Degrau_Tiradentes", new Vector3(0f, 0.35f, 0f), new Vector3(4.2f, 0.40f, 4.2f), matCurbGranite);
        AddPartCube(praca.transform, "Pedestal_Obelisco_Tiradentes", new Vector3(0f, 1.85f, 0f), new Vector3(1.5f, 2.6f, 1.5f), matCurbGranite);
        AddPartCylinder(praca.transform, "Torso_Busto_Tiradentes", new Vector3(0f, 3.45f, 0f), new Vector3(0.75f, 0.65f, 0.55f), matBronze);
        AddPartSphere(praca.transform, "Cabeca_Busto_Tiradentes", new Vector3(0f, 4.10f, 0f), new Vector3(0.48f, 0.56f, 0.48f), matBronze);

        // Bancos da praça + postes de iluminação ao redor do círculo central
        for (int bIdx = 0; bIdx < 8; bIdx++)
        {
            float ang = bIdx * 45f * Mathf.Deg2Rad;
            Vector3 radial = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
            Vector3 bPos = radial * 9.8f;
            Quaternion bRot = Quaternion.LookRotation(-radial, Vector3.up);
            GameObject bench = new GameObject($"Banco_Tiradentes_{bIdx}");
            bench.transform.SetParent(praca.transform, false);
            bench.transform.localPosition = bPos;
            bench.transform.localRotation = bRot;
            AddPartCube(bench.transform, "Assento", new Vector3(0f, 0.48f, 0f), new Vector3(2.1f, 0.10f, 0.55f), matWoodBench);
            AddPartCube(bench.transform, "Encosto", new Vector3(0f, 0.82f, -0.22f), new Vector3(2.1f, 0.42f, 0.08f), matWoodBench);
            AddPartCube(bench.transform, "Pe_E", new Vector3(-0.85f, 0.24f, 0f), new Vector3(0.10f, 0.48f, 0.52f), matIron);
            AddPartCube(bench.transform, "Pe_D", new Vector3( 0.85f, 0.24f, 0f), new Vector3(0.10f, 0.48f, 0.52f), matIron);

            if (bIdx % 2 == 1)
            {
                Vector3 lPos = radial * 11.4f;
                AddPartCylinder(praca.transform, $"Poste_Praca_{bIdx}", lPos + new Vector3(0f, 2.3f, 0f), new Vector3(0.16f, 2.3f, 0.16f), matIron);
                AddPartSphere(praca.transform, $"Globo_Praca_{bIdx}", lPos + new Vector3(0f, 4.75f, 0f), new Vector3(0.45f, 0.45f, 0.45f), matLineWhite);
            }
        }
    }

    /// <summary>
    /// Mirante do Paço (Travessa do Amorim, 75 — Paulo Mendes da Rocha & Milton Braga + Tensoestrutura Rooftop 360°!).
    /// </summary>
    private static void BuildMiranteDoPacoBuilding(
        GameObject bObj, BuildingData b, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        Material matRawConcrete = CreateSavedMaterial("Mat_Mirante_ConcretoBrutalista", stdShader, new Color(0.68f, 0.67f, 0.64f), null, 0.16f);
        Material matLightDeck = CreateSavedMaterial("Mat_Mirante_LajePiso", stdShader, new Color(0.84f, 0.83f, 0.79f), null, 0.22f);
        Material matGlassRail = CreateSavedMaterial("Mat_Mirante_VidroPanoramico", stdShader, new Color(0.26f, 0.44f, 0.56f), null, 0.85f);
        Material matTensionCanopy = CreateSavedMaterial("Mat_Mirante_Tensoestrutura", stdShader, new Color(0.97f, 0.97f, 0.96f), null, 0.35f);
        Material matDarkSteel = CreateSavedMaterial("Mat_BRT_AcoChumbo", stdShader, new Color(0.20f, 0.22f, 0.25f), null, 0.62f);
        Material matWarmLed = CreateSavedMaterial("Mat_Mirante_LuzEventos", stdShader, new Color(0.96f, 0.86f, 0.62f), null, 0.45f);
        matWarmLed.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matWarmLed.SetColor("_EmissionColor", Color.black);
        matWarmLed.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matWarmLed)) litMaterials.Add(matWarmLed);

        float h = b.height_main_m > 12f ? b.height_main_m : 20.8f;
        Mesh body = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_MiranteDoPaco_{b.osm_id}");
        if (body != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = body;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matRawConcrete, matLightDeck };
            bObj.AddComponent<MeshCollider>().sharedMesh = body;
        }

        // Lajes horizontais aparentes de concreto brutalista dos 4 pavimentos + guarda-corpo de vidro 2m no Rooftop Mirante do Paço!
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i], pB2 = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA2, pB2);
            if (len < 4.5f) continue;
            Vector2 t2 = (pB2 - pA2) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wall = new GameObject($"Fachada_Mirante_{i}");
            wall.transform.SetParent(bObj.transform, false);
            wall.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.08f;
            wall.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            for (int fl = 0; fl < 4; fl++)
            {
                float fy = 4.2f + fl * 4.4f;
                AddPartCube(wall.transform, $"Laje_Bruta_{fl}", new Vector3(0f, fy, 0.25f), new Vector3(len + 0.3f, 0.55f, 0.60f), matRawConcrete);
                AddPartCube(wall.transform, $"Vao_Garagem_{fl}", new Vector3(0f, fy - 2.1f, 0.04f), new Vector3(len - 1.5f, 2.2f, 0.08f), matDarkSteel);
            }
            // Guarda-corpo de vidro estrutural 2m de altura no topo (rooftop Mirante do Paço!)
            AddPartCube(wall.transform, "GuardaCorpo_Vidro_Rooftop", new Vector3(0f, h + 1.0f, 0.14f), new Vector3(len, 2.0f, 0.10f), matGlassRail);
            AddPartCube(wall.transform, "Corrimao_Topo", new Vector3(0f, h + 2.05f, 0.14f), new Vector3(len + 0.1f, 0.10f, 0.14f), matDarkSteel);
        }

        // Cobertura Tensionada Branca no Rooftop (Mirante do Paço) + Mastros + Iluminação de eventos
        GameObject roofTop = new GameObject("Cobertura_Tensionada_MiranteDoPaco");
        roofTop.transform.SetParent(bObj.transform, false);
        roofTop.transform.localPosition = new Vector3(0f, h, 0f);
        roofTop.transform.localRotation = Quaternion.Euler(0f, -15f, 0f);
        for (int mi = -1; mi <= 1; mi++)
        {
            AddPartCylinder(roofTop.transform, $"Mastro_Tenso_{mi}", new Vector3(mi * 16f, 2.8f, 0f), new Vector3(0.22f, 2.8f, 0.22f), matDarkSteel);
            AddPartSphere(roofTop.transform, $"Membrana_Tensionada_{mi}", new Vector3(mi * 16f, 4.4f, 0f), new Vector3(19.0f, 2.4f, 28.0f), matTensionCanopy);
        }
        AddPartCube(roofTop.transform, "Salao_Vidro_Eventos", new Vector3(0f, 1.8f, -12.0f), new Vector3(32.0f, 3.6f, 14.0f), matWarmLed);
    }

    /// <summary>
    /// Armazéns Portuários da Av. Alfredo Lisboa (Armazéns do Porto 12, Centro de Artesanato 11, Armazém 13, Itaipava Catorze 14, Terminal Marítimo 7).
    /// </summary>
    private static void BuildAlfredoLisboaPortWarehouseBuilding(
        GameObject bObj, BuildingData b, RecifeBuildingMetadata meta, Vector2[] localPoly, Shader stdShader, Material matRoof, List<Material> litMaterials)
    {
        bool isTerminal = (b.osm_id == 846728727);
        bool isArtesanato = (b.osm_id == 371960084);
        bool isArmazensPorto = (b.osm_id == 51816211);
        bool isItaipava14 = (b.osm_id == 51816221);

        Color wallCol = isTerminal ? new Color(0.88f, 0.90f, 0.93f) :
                        isArtesanato ? new Color(0.82f, 0.44f, 0.30f) :
                        isArmazensPorto ? new Color(0.88f, 0.78f, 0.58f) :
                        isItaipava14 ? new Color(0.76f, 0.36f, 0.28f) :
                        b.osm_id == 51816220 ? new Color(0.78f, 0.42f, 0.32f) :
                        new Color(0.32f, 0.56f, 0.72f);

        meta.facadeColor = wallCol;
        if (isArtesanato) meta.buildingName = "Centro de Artesanato de Pernambuco (Armazém 11 — Marco Zero)";
        else if (isArmazensPorto) meta.buildingName = "Armazéns do Porto (Armazém 12 · Bares & Restaurantes — Marco Zero)";
        else if (isItaipava14) meta.buildingName = "Armazém 14 · Espaço Itaipava Catorze (Av. Alfredo Lisboa)";
        else if (isTerminal) meta.buildingName = "Terminal Marítimo de Passageiros do Recife (Armazém 7)";
        else if (b.osm_id == 51816220) meta.buildingName = "Armazém 13 · Porto Novo do Recife";
        else if (b.osm_id == 51816249) meta.buildingName = "Armazém Porto Digital / Accenture (Av. Alfredo Lisboa)";
        else meta.buildingName = "Armazém Portuário Norte — Av. Alfredo Lisboa";
        bObj.name = $"[Q{b.quadra:D3}] {b.street} - {meta.buildingName}";

        Material matWall = CreateSavedMaterial($"Mat_Armazem_{b.osm_id}", stdShader, wallCol, null, isTerminal ? 0.42f : 0.18f);
        Material matTrim = CreateSavedMaterial("Mat_BJ_CercaduraBranca", stdShader, new Color(0.95f, 0.94f, 0.91f), null, 0.22f);
        Material matSteel = CreateSavedMaterial("Mat_BRT_AcoChumbo", stdShader, new Color(0.20f, 0.22f, 0.25f), null, 0.62f);
        Material matWood = CreateSavedMaterial("Mat_BomJesus_BancoMadeira", stdShader, new Color(0.42f, 0.24f, 0.12f), null, 0.28f);
        Material matGlass = CreateSavedMaterial("Mat_BRT_VidroTemperado", stdShader, new Color(0.16f, 0.28f, 0.34f), null, 0.85f);
        Material matGlassLit = CreateSavedMaterial("Mat_BJ_VidroAcesoNoturno", stdShader, new Color(0.24f, 0.22f, 0.18f), null, 0.75f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        float h = Mathf.Clamp(b.height_main_m, 9.5f, 14.0f);
        Mesh body = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_Warehouse_{b.osm_id}");
        if (body != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = body;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matWall, matRoof };
            bObj.AddComponent<MeshCollider>().sharedMesh = body;
        }

        // Grandes vãos portuários, treliças/pilastras, marquises de embarque/restaurantes e janelões industriais em todas as faces!
        for (int i = 0; i < localPoly.Length; i++)
        {
            Vector2 pA2 = localPoly[i], pB2 = localPoly[(i + 1) % localPoly.Length];
            float len = Vector2.Distance(pA2, pB2);
            if (len < 6.0f) continue;
            Vector2 t2 = (pB2 - pA2) / len;
            Vector2 n2 = new Vector2(t2.y, -t2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + n2 * 0.35f, localPoly)) n2 = -n2;
            Vector3 outN = new Vector3(n2.x, 0f, n2.y);

            GameObject wGo = new GameObject($"Fachada_Armazem_{i}");
            wGo.transform.SetParent(bObj.transform, false);
            wGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.06f;
            wGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            AddPartCube(wGo.transform, "Platibanda_Armazem", new Vector3(0f, h - 0.25f, 0.12f), new Vector3(len + 0.16f, 0.55f, 0.28f), matTrim);
            AddPartCube(wGo.transform, "Marquise_Doca", new Vector3(0f, 4.65f, 1.35f), new Vector3(len * 0.92f, 0.22f, 2.6f), matSteel);

            int bays = Mathf.Clamp(Mathf.RoundToInt(len / 7.5f), 2, 12);
            float bw = (len - 1.5f) / bays;
            for (int bi = 0; bi <= bays; bi++)
                AddPartCube(wGo.transform, $"Pilastra_Doca_{bi}", new Vector3(-len * 0.5f + 0.75f + bi * bw, h * 0.5f, 0.12f), new Vector3(0.45f, h, 0.28f), isTerminal ? matTrim : matSteel);

            for (int bi = 0; bi < bays; bi++)
            {
                float bx = -len * 0.5f + 0.75f + (bi + 0.5f) * bw;
                bool lit = (bi % 3 == 0);
                AddPartCube(wGo.transform, $"Portao_Armazem_{bi}", new Vector3(bx, 2.25f, 0.06f), new Vector3(bw - 1.1f, 3.8f, 0.10f), isTerminal || isArmazensPorto || isArtesanato ? (lit ? matGlassLit : matGlass) : matWood);
                AddPartCube(wGo.transform, $"Clerestorio_Armazem_{bi}", new Vector3(bx, h - 2.6f, 0.06f), new Vector3(bw - 1.1f, 2.4f, 0.08f), lit ? matGlassLit : matGlass);
            }
        }
    }

    /// <summary>
    /// Urbanização completa da AVENIDA ALFREDO LISBOA (do Armazém 14 / Cais de Santa Rita até o Terminal Marítimo / Moinho)
    /// + LETREIRO 3D COLORIDO "RECIFE" NO MARCO ZERO (em frente às águas e à Torre de Cristal de Brennand)!
    /// </summary>
    private static void BuildAvAlfredoLisboaStreetscapeAndMarcoZeroSign(Transform parent, Shader stdShader, List<Material> litMaterials)
    {
        GameObject root = new GameObject("06G_Av_Alfredo_Lisboa_Orla_Portuaria_E_Letreiro_RECIFE");
        root.transform.SetParent(parent, false);

        Texture2D slabTex = CreateBurleMarxConcreteSlabTexture();
        Material matWalk = CreateSavedMaterial("Mat_AlfredoLisboa_Calcada", stdShader, new Color(0.82f, 0.80f, 0.75f), slabTex, 0.14f);
        matWalk.mainTextureScale = new Vector2(1.4f, 1.4f);
        Material matCurb = CreateSavedMaterial("Mat_RioBranco_MeioFio", stdShader, new Color(0.68f, 0.66f, 0.62f), null, 0.22f);
        Material matRail = CreateSavedMaterial("Mat_Alfandega_BalaustradaPedra", stdShader, new Color(0.80f, 0.78f, 0.73f), null, 0.20f);
        Material matCastIron = CreateSavedMaterial("Mat_PracaArsenal_FerroColonial", stdShader, new Color(0.13f, 0.15f, 0.16f), null, 0.60f);
        Material matBenchWood = CreateSavedMaterial("Mat_BomJesus_BancoMadeira", stdShader, new Color(0.45f, 0.26f, 0.12f), null, 0.28f);
        Material matPalmTrunk = CreateSavedMaterial("Mat_PracaArsenal_TroncoPalmeira", stdShader, new Color(0.50f, 0.46f, 0.40f), null, 0.12f);
        Material matPalmFrond = CreateSavedMaterial("Mat_PracaArsenal_CopaPalmeira", stdShader, new Color(0.16f, 0.46f, 0.18f), null, 0.22f);
        Material matWarmBulb = new Material(RecifeShaderHelper.GetUnlitShader()) { color = new Color(1.0f, 0.88f, 0.56f) };

        // 1. LETREIRO MONUMENTAL "R E C I F E" NO LOCAL EXATO DA IMAGEM 3 (ponta Nordeste da Esplanada do Marco Zero, ao lado do Barão sem obstruir o busto!)
        GameObject cornerDeck = AddPartCube(root.transform, "Esplanada_Nordeste_Letreiro_RECIFE", new Vector3(31.5f, 0.06f, 42.5f), new Vector3(26.0f, 0.13f, 25.0f), matWalk);
        cornerDeck.transform.rotation = Quaternion.Euler(0f, 18f, 0f);
        AddPartCube(root.transform, "GuardaCorpo_Nordeste_MarcoZero", new Vector3(41.8f, 0.46f, 45.0f), new Vector3(0.45f, 0.78f, 24.0f), matRail).transform.rotation = Quaternion.Euler(0f, -18f, 0f);

        GameObject signRoot = new GameObject("Letreiro_Monumental_RECIFE_MarcoZero");
        signRoot.transform.SetParent(root.transform, false);
        signRoot.transform.position = new Vector3(34.5f, 0.13f, 43.8f);
        signRoot.transform.rotation = Quaternion.Euler(0f, 48f, 0f); // R-E-C-I-F-E 100% desobstruído à direita do Barão com o mar logo atrás!

        Material matPlinth = CreateSavedMaterial("Mat_LetreiroRecife_Plinto", stdShader, new Color(0.16f, 0.17f, 0.20f), null, 0.45f);
        Material matBlue = CreateSavedMaterial("Mat_Letreiro_AzulRecife", stdShader, new Color(0.08f, 0.46f, 0.92f), null, 0.80f);
        Material matRed = CreateSavedMaterial("Mat_Letreiro_VermelhoPE", stdShader, new Color(0.92f, 0.14f, 0.16f), null, 0.80f);
        Material matYellow = CreateSavedMaterial("Mat_Letreiro_AmareloSol", stdShader, new Color(0.98f, 0.80f, 0.10f), null, 0.80f);
        Material matGreen = CreateSavedMaterial("Mat_Letreiro_Verde", stdShader, new Color(0.12f, 0.72f, 0.34f), null, 0.80f);
        foreach (Material lm in new[] { matBlue, matRed, matYellow, matGreen })
        {
            lm.SetTexture("_EmissionMap", Texture2D.whiteTexture);
            lm.SetColor("_EmissionColor", Color.black);
            lm.DisableKeyword("_EMISSION");
            if (litMaterials != null && !litMaterials.Contains(lm)) litMaterials.Add(lm);
        }

        // Base em concreto grafite com pontos de iluminação LED embaixo
        GameObject plinth = AddPartCube(signRoot.transform, "Base_Letreiro_RECIFE", new Vector3(0f, 0.22f, 0f), new Vector3(11.4f, 0.44f, 1.35f), matPlinth);
        plinth.AddComponent<BoxCollider>();
        for (int li = 0; li < 6; li++)
            AddPartCube(signRoot.transform, $"LED_Base_{li}", new Vector3(-4.5f + li * 1.8f, 0.46f, 0f), new Vector3(0.45f, 0.05f, 0.30f), matWarmBulb);

        // Construção geométrica 3D precisa das 6 letras: R - E - C - I - F - E (2.2m de altura cada!)
        float lx0 = -4.5f, stepX = 1.8f, yBase = 0.44f;
        AddLetterR(signRoot.transform, new Vector3(lx0 + stepX * 0, yBase, 0f), matBlue);
        AddLetterE(signRoot.transform, new Vector3(lx0 + stepX * 1, yBase, 0f), matRed);
        AddLetterC(signRoot.transform, new Vector3(lx0 + stepX * 2, yBase, 0f), matYellow);
        AddLetterI(signRoot.transform, new Vector3(lx0 + stepX * 3, yBase, 0f), matGreen);
        AddLetterF(signRoot.transform, new Vector3(lx0 + stepX * 4, yBase, 0f), matBlue);
        AddLetterE(signRoot.transform, new Vector3(lx0 + stepX * 5, yBase, 0f), matRed);

        // 2. CALÇADAS CONTÍNUAS & PASSEIO PORTUÁRIO DA AVENIDA ALFREDO LISBOA (Sul Armazém 14 -> Marco Zero -> Cais do Sertão -> Moinho)
        Vector3[] alPts = {
            new Vector3(-239.0f, 0.02f, -364.4f),
            new Vector3(-167.8f, 0.02f, -279.5f),
            new Vector3(-100.8f, 0.02f, -152.9f),
            new Vector3( -44.4f, 0.02f,  -51.0f),
            new Vector3( -38.6f, 0.02f,   -9.8f),
            new Vector3( -13.8f, 0.02f,   35.2f),
            new Vector3(  30.6f, 0.02f,  126.7f),
            new Vector3(  64.8f, 0.02f,  224.5f),
            new Vector3( 114.7f, 0.02f,  367.3f),
            new Vector3( 160.4f, 0.02f,  503.0f)
        };

        for (int s = 0; s < alPts.Length - 1; s++)
        {
            Vector3 a = alPts[s], b = alPts[s + 1];
            Vector3 fwd = (b - a).normalized;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x).normalized; // +right = Oeste (casario), -right = Leste (Armazéns/Mar)
            float len = Vector3.Distance(a, b);
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

            // Pula o centro e o passeio leste do Marco Zero (trechos s == 3 e s == 4, e borda oeste em s == 4) para NUNCA cruzar sobre a Rosa dos Ventos nem sobre a calçada!
            for (int side = -1; side <= 1; side += 2)
            {
                if (s == 4) continue; // Deixa toda a abertura entre Praça Rio Branco / Av. Rio Branco e Marquês de Olinda limpa (ZERO faixa cortando o Marco Zero!)
                if (s == 5 && side < 0) continue; // Espaço do Centro de Artesanato e Espigão Nordeste
                if (s == 6 && side < 0) continue; // Espaço do Gramado em X do Cais do Sertão
                float innerOff = side * 7.6f;
                float outerOff = side * 12.6f;
                Vector2[] swPoly = {
                    new Vector2((a + right * innerOff).x, (a + right * innerOff).z),
                    new Vector2((b + right * innerOff).x, (b + right * innerOff).z),
                    new Vector2((b + right * outerOff).x, (b + right * outerOff).z),
                    new Vector2((a + right * outerOff).x, (a + right * outerOff).z)
                };
                Mesh mWalk = BuildExtrudedBuildingMesh(swPoly, 0.145f, $"Mesh_Calcada_AlfredoLisboa_{s}_{side}");
                if (mWalk != null)
                {
                    GameObject sw = new GameObject($"Calcada_AlfredoLisboa_{s}_{side}");
                    sw.transform.SetParent(root.transform, false);
                    sw.AddComponent<MeshFilter>().sharedMesh = mWalk;
                    sw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matWalk };
                    sw.AddComponent<MeshCollider>().sharedMesh = mWalk;
                }
            }

            // Palmeiras, postes e bancos ao longo dos trechos Sul e Norte da Alfredo Lisboa
            for (float d = 12f; d <= len - 10f; d += 24f)
            {
                if (s == 4) continue;
                Vector3 wp = a + fwd * d - right * 8.6f; // Lado dos armazéns/orla
                wp.y = 0.14f;

                GameObject lp = new GameObject($"Poste_AlfredoLisboa_{s}_{d:F0}");
                lp.transform.SetParent(root.transform, false);
                lp.transform.position = wp;
                AddPartCylinder(lp.transform, "Base", new Vector3(0f, 0.45f, 0f), new Vector3(0.30f, 0.45f, 0.30f), matCastIron);
                AddPartCylinder(lp.transform, "Haste", new Vector3(0f, 2.75f, 0f), new Vector3(0.13f, 2.45f, 0.13f), matCastIron);
                AddPartSphere(lp.transform, "Globo", new Vector3(0f, 5.35f, 0f), new Vector3(0.45f, 0.56f, 0.45f), matWarmBulb);

                if (((int)d / 24 + s) % 2 == 0)
                {
                    GameObject pm = new GameObject($"Palmeira_AlfredoLisboa_{s}_{d:F0}");
                    pm.transform.SetParent(root.transform, false);
                    pm.transform.position = wp - right * 2.0f;
                    AddPartCylinder(pm.transform, "Estipe", new Vector3(0f, 5.4f, 0f), new Vector3(0.40f, 5.4f, 0.40f), matPalmTrunk);
                    for (int fr = 0; fr < 6; fr++)
                        AddPartCube(pm.transform, $"Palma_{fr}", new Vector3(0f, 10.9f, 0f), new Vector3(0.54f, 0.12f, 4.2f), matPalmFrond).transform.localRotation = Quaternion.Euler(20f, fr * 60f, 0f);
                }
                else
                {
                    GameObject bn = new GameObject($"Banco_AlfredoLisboa_{s}_{d:F0}");
                    bn.transform.SetParent(root.transform, false);
                    bn.transform.position = wp - right * 1.6f;
                    bn.transform.rotation = Quaternion.Euler(0f, yaw + 90f, 0f);
                    AddPartCube(bn.transform, "Assento", new Vector3(0f, 0.46f, 0f), new Vector3(2.0f, 0.08f, 0.52f), matBenchWood);
                    AddPartCube(bn.transform, "Encosto", new Vector3(0f, 0.76f, -0.22f), new Vector3(2.0f, 0.34f, 0.06f), matBenchWood);
                }
            }
        }
    }

    private static void AddLetterR(Transform p, Vector3 o, Material m)
    {
        float t = 0.34f, d = 0.38f;
        AddPartCube(p, "R_Stem", o + new Vector3(-0.42f, 1.10f, 0f), new Vector3(t, 2.20f, d), m);
        AddPartCube(p, "R_Top",  o + new Vector3( 0.04f, 2.02f, 0f), new Vector3(1.10f, t, d), m);
        AddPartCube(p, "R_Mid",  o + new Vector3( 0.04f, 1.15f, 0f), new Vector3(1.10f, t, d), m);
        AddPartCube(p, "R_Loop", o + new Vector3( 0.45f, 1.58f, 0f), new Vector3(t, 0.90f, d), m);
        AddPartCube(p, "R_Leg",  o + new Vector3( 0.24f, 0.58f, 0f), new Vector3(t, 1.24f, d), m).transform.localRotation = Quaternion.Euler(0f, 0f, 26f);
    }

    private static void AddLetterE(Transform p, Vector3 o, Material m)
    {
        float t = 0.34f, d = 0.38f;
        AddPartCube(p, "E_Stem", o + new Vector3(-0.40f, 1.10f, 0f), new Vector3(t, 2.20f, d), m);
        AddPartCube(p, "E_Top",  o + new Vector3( 0.05f, 2.03f, 0f), new Vector3(1.15f, t, d), m);
        AddPartCube(p, "E_Mid",  o + new Vector3(-0.02f, 1.10f, 0f), new Vector3(0.95f, t, d), m);
        AddPartCube(p, "E_Bot",  o + new Vector3( 0.05f, 0.17f, 0f), new Vector3(1.15f, t, d), m);
    }

    private static void AddLetterC(Transform p, Vector3 o, Material m)
    {
        float t = 0.34f, d = 0.38f;
        AddPartCube(p, "C_Stem", o + new Vector3(-0.42f, 1.10f, 0f), new Vector3(t, 2.00f, d), m);
        AddPartCube(p, "C_Top",  o + new Vector3( 0.05f, 2.03f, 0f), new Vector3(1.15f, t, d), m);
        AddPartCube(p, "C_Bot",  o + new Vector3( 0.05f, 0.17f, 0f), new Vector3(1.15f, t, d), m);
    }

    private static void AddLetterI(Transform p, Vector3 o, Material m)
    {
        float t = 0.38f, d = 0.38f;
        AddPartCube(p, "I_Stem", o + new Vector3(0f, 1.10f, 0f), new Vector3(t, 2.20f, d), m);
        AddPartCube(p, "I_Top",  o + new Vector3(0f, 2.03f, 0f), new Vector3(0.90f, 0.32f, d), m);
        AddPartCube(p, "I_Bot",  o + new Vector3(0f, 0.17f, 0f), new Vector3(0.90f, 0.32f, d), m);
    }

    private static void AddLetterF(Transform p, Vector3 o, Material m)
    {
        float t = 0.34f, d = 0.38f;
        AddPartCube(p, "F_Stem", o + new Vector3(-0.40f, 1.10f, 0f), new Vector3(t, 2.20f, d), m);
        AddPartCube(p, "F_Top",  o + new Vector3( 0.05f, 2.03f, 0f), new Vector3(1.15f, t, d), m);
        AddPartCube(p, "F_Mid",  o + new Vector3(-0.02f, 1.14f, 0f), new Vector3(0.95f, t, d), m);
    }

    /// <summary>
    /// Combina sub-peças estáticas sem Collider/Light/Schedule por Material em poucas malhas otimizadas (UInt32)
    /// e aplica flags StaticBatching/OcclusionCulling em toda a cena, eliminando o travamento no início do jogo!
    /// </summary>
    private static void OptimizeCitySceneForFastStartupAndFPS(GameObject buildingsGroup, GameObject streetsGroup, GameObject terrainGroup)
    {
        int removedObjects = 0;

        // 1. Otimiza cada edifício individualmente (mantém o GameObject raiz, metadados e MeshCollider intactos!)
        if (buildingsGroup != null)
        {
            for (int i = 0; i < buildingsGroup.transform.childCount; i++)
            {
                Transform bTrans = buildingsGroup.transform.GetChild(i);
                removedObjects += CombineVisualSubmeshesUnderParent(bTrans.gameObject, markStatic: true, skipColliderHolders: true);
            }
        }

        // 2. Marca malha viária como estática para Batching/Occlusion
        if (streetsGroup != null)
        {
            foreach (Transform t in streetsGroup.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
        }

        // 3. Otimiza mobiliário estático das ruas (preservando grupos noturnos/feirinha com scripts!)
        if (terrainGroup != null)
        {
            for (int i = 0; i < terrainGroup.transform.childCount; i++)
            {
                GameObject child = terrainGroup.transform.GetChild(i).gameObject;
                string nm = child.name;
                if (nm.StartsWith("06B_") || nm.StartsWith("06C_") || nm.StartsWith("06D_") || nm.StartsWith("06E_") || nm.StartsWith("06F_") || nm.StartsWith("06G_") || nm.StartsWith("06H_") || nm.StartsWith("06_Rua_Da_Moeda") || nm.StartsWith("Vegetacao_"))
                {
                    removedObjects += CombineVisualSubmeshesUnderParent(child, markStatic: true, skipColliderHolders: true);
                }
            }
        }

        Debug.Log($"[RecifeVR Otimizador] {removedObjects} sub-objetos combinados por material com StaticBatching ativado.");
    }

    private static bool IsProtectedFromMeshBake(Transform t)
    {
        for (Transform cur = t; cur != null; cur = cur.parent)
        {
            string n = cur.name;
            if (n.Contains("Bares_Noturnos_RuaDaMoeda") || n.Contains("Feirinha_Domingo_BomJesus") || n.Contains("Estatua_Chico_Science"))
                return true;
            if (cur.GetComponent<RecifeRuaDaMoedaSchedule>() != null || cur.GetComponent<RecifeBomJesusFeiraSchedule>() != null)
                return true;
        }
        return t.GetComponent<Collider>() != null || t.GetComponent<Light>() != null || t.GetComponent<Animator>() != null;
    }

    private static int CombineVisualSubmeshesUnderParent(GameObject root, bool markStatic, bool skipColliderHolders)
    {
        if (root == null) return 0;
        var mfs = root.GetComponentsInChildren<MeshFilter>(true);
        var byMat = new Dictionary<Material, List<CombineInstance>>();
        var toDelete = new List<GameObject>();

        foreach (var mf in mfs)
        {
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
            if (mf.gameObject == root)
            {
                if (markStatic) GameObjectUtility.SetStaticEditorFlags(root, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
                continue;
            }
            var mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length != 1)
            {
                if (markStatic) GameObjectUtility.SetStaticEditorFlags(mf.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
                continue;
            }
            if (skipColliderHolders && IsProtectedFromMeshBake(mf.transform))
            {
                if (markStatic && mf.GetComponent<RecifeRuaDaMoedaSchedule>() == null)
                    GameObjectUtility.SetStaticEditorFlags(mf.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
                continue;
            }

            Material mat = mr.sharedMaterial;
            if (mat == null) continue;

            if (!byMat.TryGetValue(mat, out var list))
            {
                list = new List<CombineInstance>();
                byMat[mat] = list;
            }
            list.Add(new CombineInstance
            {
                mesh = mf.sharedMesh,
                transform = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix
            });
            toDelete.Add(mf.gameObject);
        }

        if (toDelete.Count < 4) return 0; // Não vale combinar grupos minúsculos

        int matIdx = 0;
        foreach (var kv in byMat)
        {
            if (kv.Value.Count == 0) continue;
            Mesh combined = new Mesh();
            combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.name = $"Baked_{root.name}_{matIdx++}";
            combined.CombineMeshes(kv.Value.ToArray(), true, true);
            combined.RecalculateBounds();

            GameObject go = new GameObject($"BakedMesh_{kv.Key.name}");
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            go.AddComponent<MeshRenderer>().sharedMaterial = kv.Key;
            if (markStatic)
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
        }

        int deleted = 0;
        for (int i = 0; i < toDelete.Count; i++)
        {
            if (toDelete[i] == null) continue;
            // Remove apenas MeshFilter/MeshRenderer se tiver filhos protegidos, caso contrário remove o GO inteiro!
            if (toDelete[i].transform.childCount == 0)
            {
                UnityEngine.Object.DestroyImmediate(toDelete[i]);
                deleted++;
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(toDelete[i].GetComponent<MeshFilter>());
                UnityEngine.Object.DestroyImmediate(toDelete[i].GetComponent<MeshRenderer>());
            }
        }

        // Limpa grupos containers vazios (ex: Fachada_Rua_*, Bandeirinha, Banco, etc.)
        var allT = root.GetComponentsInChildren<Transform>(true);
        for (int i = allT.Length - 1; i >= 0; i--)
        {
            var tr = allT[i];
            if (tr == null || tr.gameObject == root) continue;
            if (tr.childCount == 0 && tr.GetComponents<Component>().Length <= 1)
                UnityEngine.Object.DestroyImmediate(tr.gameObject);
        }

        if (markStatic)
            GameObjectUtility.SetStaticEditorFlags(root, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);

        return deleted;
    }

    /// <summary>
    /// Caixa Cultural Recife (1912 - Antigo Bank of London & South America / Bolsa de Valores, Av. Alfredo Lisboa 505).
    /// CORRIGIDA 1:1: construída EXATAMENTE sobre o polígono real (poly_flat_xz) com rotação 0°, nunca invadindo as ruas,
    /// com embasamento rusticado de granito, escadaria voltada ao Marco Zero, colunas jônicas, janelas em arco moldadas,
    /// frontão triangular neoclássico e as duas torres cilíndricas com balaustradas circulares e cúpulas metálicas (24.44m)!
    /// </summary>
    private static void BuildCaixaCulturalBuilding(GameObject bObj, BuildingData b, Vector2[] localPoly, Shader stdShader, List<Material> litMaterials)
    {
        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        Material matSandOchre = CreateSavedMaterial("Mat_Caixa_OcreClaro_Liso", stdShader, new Color(0.94f, 0.87f, 0.63f), null, 0.20f);
        Material matCreamTrim = CreateSavedMaterial("Mat_Caixa_CornijaCreme", stdShader, new Color(0.97f, 0.95f, 0.90f), null, 0.25f);
        Material matGranite = CreateSavedMaterial("Mat_Caixa_GranitoRustico", stdShader, new Color(0.62f, 0.60f, 0.56f), null, 0.18f);
        Material matRoofSlate = CreateSavedMaterial("Mat_Caixa_TelhadoArdosia", stdShader, new Color(0.28f, 0.29f, 0.31f), null, 0.30f);
        Material matDomeZinc = CreateSavedMaterial("Mat_Caixa_CupulaZinco", stdShader, new Color(0.56f, 0.61f, 0.65f), null, 0.72f, 0.78f);
        Material matIron = CreateSavedMaterial("Mat_Caixa_FerroBronze", stdShader, new Color(0.14f, 0.15f, 0.17f), null, 0.65f, 0.75f);
        Material matBrass = CreateSavedMaterial("Mat_Caixa_BronzeDourado", stdShader, new Color(0.76f, 0.62f, 0.28f), null, 0.78f, 0.85f);
        Material matGlassDark = CreateSavedMaterial("Mat_Caixa_VidroEscuro", stdShader, new Color(0.15f, 0.18f, 0.22f), null, 0.80f);
        Material matGlassLit = CreateSavedMaterial("Mat_Caixa_VidroAceso", stdShader, new Color(0.22f, 0.24f, 0.28f), null, 0.78f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        // 1. Corpo Principal EXATAMENTE no polígono GIS (sem ultrapassar a calçada nem girar errado!)
        float mainH = b.height_main_m > 10f ? b.height_main_m : 19.42f;
        Mesh bodyMesh = BuildExtrudedBuildingMesh(localPoly, mainH, $"Mesh_CaixaCultural_Exact_{b.osm_id}");
        if (bodyMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = bodyMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matSandOchre, matRoofSlate };
            bObj.AddComponent<MeshCollider>().sharedMesh = bodyMesh;
        }

        // Embasamento inferior em granito rústico seguindo o polígono exato (y = 0 .. 3.85m, +0.05m orgânico via escala leve nas paredes)
        Mesh baseMesh = BuildExtrudedBuildingMesh(localPoly, 3.85f, $"Mesh_CaixaCultural_Base_{b.osm_id}");
        if (baseMesh != null)
        {
            GameObject baseGo = new GameObject("Embasamento_Granito_1a1");
            baseGo.transform.SetParent(bObj.transform, false);
            baseGo.transform.localScale = new Vector3(1.006f, 1.0f, 1.006f);
            baseGo.AddComponent<MeshFilter>().sharedMesh = baseMesh;
            baseGo.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matGranite, matGranite };
        }

        // 2. As Duas Torres Cilíndricas Neoclássicas nas coordenadas EXATAS LiDAR: (-10.5, 51.1) e (-18.9, 49.3)
        Vector3[] towerLocalPos = new Vector3[]
        {
            new Vector3(-10.5f - b.ux, 0f, 51.1f - b.uz), // Torre Leste (esquina Marco Zero / Alfredo Lisboa)
            new Vector3(-18.9f - b.ux, 0f, 49.3f - b.uz)  // Torre Sul-Oeste (eixo Marco Zero / Av. Rio Branco)
        };
        for (int ti = 0; ti < towerLocalPos.Length; ti++)
        {
            Vector3 tp = towerLocalPos[ti];
            GameObject tr = new GameObject($"Torre_Neoclassica_{ti + 1}");
            tr.transform.SetParent(bObj.transform, false);
            tr.transform.localPosition = tp;

            // Tambor basal em granito (circular, sem cubos quadrados!)
            AddPartCylinder(tr.transform, "Tambor_Granito", new Vector3(0f, 1.92f, 0f), new Vector3(4.32f, 1.92f, 4.32f), matGranite);
            AddPartCylinder(tr.transform, "Friso_Granito", new Vector3(0f, 3.92f, 0f), new Vector3(4.56f, 0.14f, 4.56f), matCreamTrim);

            // Corpo cilíndrico em reboco amarelo-creme claro
            AddPartCylinder(tr.transform, "Corpo_Torre", new Vector3(0f, 11.55f, 0f), new Vector3(4.12f, 7.65f, 4.12f), matSandOchre);

            // Frisos horizontais circulares entre pavimentos
            AddPartCylinder(tr.transform, "Cinta_1", new Vector3(0f, 9.4f, 0f), new Vector3(4.42f, 0.14f, 4.42f), matCreamTrim);
            AddPartCylinder(tr.transform, "Cinta_2", new Vector3(0f, 14.6f, 0f), new Vector3(4.42f, 0.14f, 4.42f), matCreamTrim);
            AddPartCylinder(tr.transform, "Cornija_Superior_Circular", new Vector3(0f, 19.35f, 0f), new Vector3(4.78f, 0.26f, 4.78f), matCreamTrim);

            // 8 Pilastras verticais + Janelas arqueadas ao redor de toda a torre (sem barcode esticado!)
            float[] winLevels = { 6.5f, 12.0f, 16.9f };
            for (int angIdx = 0; angIdx < 8; angIdx++)
            {
                float rad = angIdx * Mathf.PI * 0.25f;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);

                // Pilastra jônica vertical
                GameObject pil = AddPartCube(tr.transform, $"Pilastra_{angIdx}", dir * 2.06f + Vector3.up * 11.6f, new Vector3(0.24f, 15.2f, 0.16f), matCreamTrim);
                pil.transform.localRotation = rot;

                // Janela arqueada nos segmentos voltados para a praça/avenida (deslocamento +22.5° entre pilastras)
                float wRad = rad + Mathf.PI * 0.125f;
                Vector3 wDir = new Vector3(Mathf.Sin(wRad), 0f, Mathf.Cos(wRad));
                Quaternion wRot = Quaternion.LookRotation(wDir, Vector3.up);
                foreach (float wy in winLevels)
                {
                    Material gMat = ((angIdx + Mathf.RoundToInt(wy)) % 3 == 0) ? matGlassLit : matGlassDark;
                    GameObject win = AddPartCube(tr.transform, "Janela_Vidro", wDir * 2.06f + Vector3.up * wy, new Vector3(0.86f, 2.35f, 0.10f), gMat);
                    win.transform.localRotation = wRot;
                    GameObject arch = AddPartCylinder(tr.transform, "Arco_Topo", wDir * 2.06f + Vector3.up * (wy + 1.18f), new Vector3(0.86f, 0.08f, 0.86f), gMat);
                    arch.transform.localRotation = wRot * Quaternion.Euler(90f, 0f, 0f);
                    GameObject sill = AddPartCube(tr.transform, "Peitoril", wDir * 2.11f + Vector3.up * (wy - 1.24f), new Vector3(1.06f, 0.14f, 0.16f), matCreamTrim);
                    sill.transform.localRotation = wRot;
                }
            }

            // Balaustrada circular de coroamento (19.6m..20.6m) + Cúpula de Zinco + Lanternim até 24.44m!
            AddPartCylinder(tr.transform, "Tambor_Balaustrada", new Vector3(0f, 20.0f, 0f), new Vector3(3.85f, 0.55f, 3.85f), matCreamTrim);
            for (int bIdx = 0; bIdx < 12; bIdx++)
            {
                float bRad = bIdx * Mathf.PI / 6f;
                Vector3 bDir = new Vector3(Mathf.Sin(bRad), 0f, Mathf.Cos(bRad));
                AddPartCylinder(tr.transform, "Balaustre", bDir * 2.08f + Vector3.up * 20.1f, new Vector3(0.14f, 0.45f, 0.14f), matCreamTrim);
            }
            AddPartCylinder(tr.transform, "GuardaCorpo_Anel", new Vector3(0f, 20.58f, 0f), new Vector3(4.36f, 0.12f, 4.36f), matCreamTrim);
            AddPartSphere(tr.transform, "Cupula_Metalica_Zinco", new Vector3(0f, 21.1f, 0f), new Vector3(3.75f, 4.4f, 3.75f), matDomeZinc);
            AddPartCylinder(tr.transform, "Lanternim_Cupula", new Vector3(0f, 23.45f, 0f), new Vector3(0.88f, 0.42f, 0.88f), matCreamTrim);
            AddPartSphere(tr.transform, "Cupula_Lanternim", new Vector3(0f, 23.95f, 0f), new Vector3(0.90f, 0.72f, 0.90f), matDomeZinc);
            AddPartCylinder(tr.transform, "Pinaculo_Metal", new Vector3(0f, 24.22f, 0f), new Vector3(0.10f, 0.25f, 0.10f), matBrass);
        }

        // 3. Portais Monumentais, Colunas Jônicas, Janelas Neoclássicas & Frontão nas Fachadas Principais:
        //    - Sul (Entre Torres voltada ao Marco Zero): (-18.9, 49.3) <-> (-10.5, 51.1)
        //    - Leste (Avenida Alfredo Lisboa nº 505): (-7.95, 52.20) <-> (-2.16, 68.67)
        //    - Oeste / Esquina Rio Branco & Bom Jesus: (-22.14, 48.17) <-> (-43.45, 61.22) e (-43.66, 63.28) <-> (-26.75, 84.80)
        (Vector3 pA, Vector3 pB, Vector3 outHint, bool isMainEntry, bool hasPediment)[] caixaFaces = new[]
        {
            (new Vector3(-18.6f - b.ux, 0f, 49.2f - b.uz), new Vector3(-10.8f - b.ux, 0f, 51.0f - b.uz), new Vector3(0.25f, 0f, -1f), true,  true),  // Frente Marco Zero
            (new Vector3( -7.95f - b.ux, 0f, 52.20f - b.uz), new Vector3( -2.16f - b.ux, 0f, 68.67f - b.uz), new Vector3(1f, 0f, -0.35f), true,  true),  // Frente Av. Alfredo Lisboa 505
            (new Vector3(-22.14f - b.ux, 0f, 48.17f - b.uz), new Vector3(-43.45f - b.ux, 0f, 61.22f - b.uz), new Vector3(-0.5f, 0f, -0.85f), false, true), // Frente Av. Rio Branco
            (new Vector3(-43.66f - b.ux, 0f, 63.28f - b.uz), new Vector3(-26.75f - b.ux, 0f, 84.80f - b.uz), new Vector3(-0.78f, 0f, 0.62f), false, false) // Frente Entrada Rua do Bom Jesus
        };

        foreach (var cf in caixaFaces)
        {
            Vector3 tangent = cf.pB - cf.pA;
            float len = tangent.magnitude;
            if (len < 4f) continue;
            tangent /= len;
            Vector3 nrm = Vector3.Cross(Vector3.up, tangent).normalized;
            if (Vector3.Dot(nrm, cf.outHint) < 0f) nrm = -nrm;

            GameObject fGo = new GameObject("Fachada_Neoclassica_CaixaCultural");
            fGo.transform.SetParent(bObj.transform, false);
            fGo.transform.localPosition = (cf.pA + cf.pB) * 0.5f + nrm * 0.06f;
            fGo.transform.localRotation = Quaternion.LookRotation(nrm, Vector3.up);

            // Cornijas horizontais contínuas + Platibanda balaustre de topo
            AddPartCube(fGo.transform, "Cornija_Base_Granito", new Vector3(0f, 3.88f, 0.08f), new Vector3(len + 0.2f, 0.24f, 0.22f), matCreamTrim);
            AddPartCube(fGo.transform, "Cornija_Meio_1", new Vector3(0f, 9.45f, 0.08f), new Vector3(len + 0.2f, 0.22f, 0.22f), matCreamTrim);
            AddPartCube(fGo.transform, "Cornija_Meio_2", new Vector3(0f, 14.65f, 0.08f), new Vector3(len + 0.2f, 0.22f, 0.22f), matCreamTrim);
            AddPartCube(fGo.transform, "Cornija_Coroamento", new Vector3(0f, mainH - 0.15f, 0.14f), new Vector3(len + 0.35f, 0.55f, 0.38f), matCreamTrim);
            AddPartCube(fGo.transform, "Platibanda_Topo", new Vector3(0f, mainH + 0.55f, 0.05f), new Vector3(len + 0.1f, 0.90f, 0.26f), matCreamTrim);

            // Frontão triangular neoclássico central + medalhão dourado!
            if (cf.hasPediment)
            {
                float pedW = Mathf.Min(7.6f, len * 0.58f);
                AddPartCube(fGo.transform, "Base_Frontao", new Vector3(0f, mainH + 1.15f, 0.18f), new Vector3(pedW, 0.45f, 0.32f), matCreamTrim);
                AddPartCube(fGo.transform, "Timpano_Esq", new Vector3(-pedW * 0.23f, mainH + 1.85f, 0.18f), new Vector3(pedW * 0.54f, 0.28f, 0.30f), matCreamTrim).transform.localRotation = Quaternion.Euler(0f, 0f, 22f);
                AddPartCube(fGo.transform, "Timpano_Dir", new Vector3( pedW * 0.23f, mainH + 1.85f, 0.18f), new Vector3(pedW * 0.54f, 0.28f, 0.30f), matCreamTrim).transform.localRotation = Quaternion.Euler(0f, 0f, -22f);
                AddPartCylinder(fGo.transform, "Brasao_Centro", new Vector3(0f, mainH + 1.65f, 0.34f), new Vector3(1.1f, 0.08f, 1.1f), matBrass).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }

            // Vãos rítmicos (portais de granito + colunas + 3 ordens de janelas em arco + sacadinhas de ferro!)
            int bays = Mathf.Max(2, Mathf.FloorToInt((len - 1.4f) / 3.4f));
            float step = (len - 1.6f) / bays;
            float startX = -((bays - 1) * step) * 0.5f;

            for (int bi = 0; bi <= bays; bi++)
            {
                float px = startX - step * 0.5f + bi * step;
                AddPartCylinder(fGo.transform, $"Coluna_Jonica_{bi}", new Vector3(px, 11.4f, 0.10f), new Vector3(0.36f, 7.6f, 0.22f), matCreamTrim);
                if (cf.isMainEntry)
                    AddPartCylinder(fGo.transform, $"Coluna_Granito_Terreo_{bi}", new Vector3(px, 1.95f, 0.12f), new Vector3(0.42f, 1.95f, 0.28f), matGranite);
            }

            for (int bi = 0; bi < bays; bi++)
            {
                float bx = startX + bi * step;
                bool centerBay = (bi == bays / 2);

                // Portal térreo arqueado em granito + vidro
                Material doorMat = centerBay && cf.isMainEntry ? matGlassLit : matGlassDark;
                AddPartCube(fGo.transform, $"Portal_Terreo_{bi}", new Vector3(bx, 1.85f, 0.06f), new Vector3(1.55f, 2.75f, 0.10f), doorMat);
                AddPartCylinder(fGo.transform, $"Arco_Terreo_{bi}", new Vector3(bx, 3.22f, 0.06f), new Vector3(1.55f, 0.08f, 1.25f), doorMat).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

                // 3 andares superiores de janelas neoclássicas
                float[] wYs = { 6.6f, 12.0f, 16.9f };
                foreach (float wy in wYs)
                {
                    Material wg = ((bi + Mathf.RoundToInt(wy)) % 3 == 0) ? matGlassLit : matGlassDark;
                    AddPartCube(fGo.transform, "Janela_Caixa", new Vector3(bx, wy, 0.05f), new Vector3(1.38f, 2.75f, 0.08f), wg);
                    AddPartCylinder(fGo.transform, "Arco_Caixa", new Vector3(bx, wy + 1.38f, 0.05f), new Vector3(1.38f, 0.06f, 1.15f), wg).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    AddPartCube(fGo.transform, "Peitoril_Creme", new Vector3(bx, wy - 1.44f, 0.10f), new Vector3(1.66f, 0.16f, 0.22f), matCreamTrim);
                    // Gradeado metálico discreto nos balcões do 1º e 2º andares
                    if (wy < 13f)
                        AddPartCube(fGo.transform, "Balcao_Ferro", new Vector3(bx, wy - 0.95f, 0.18f), new Vector3(1.48f, 0.72f, 0.06f), matIron);
                }

                // Escadaria de granito e marquise cultural na entrada principal nº 505!
                if (cf.isMainEntry && centerBay)
                {
                    for (int st = 0; st < 3; st++)
                        AddPartCube(fGo.transform, $"Degrau_Entrada_{st}", new Vector3(bx, 0.10f + st * 0.14f, 0.85f - st * 0.34f), new Vector3(4.2f - st * 0.35f, 0.16f, 0.40f), matGranite);
                    AddPartCube(fGo.transform, "Marquise_Caixa_505", new Vector3(bx, 4.15f, 1.05f), new Vector3(4.4f, 0.14f, 2.1f), matIron);
                    AddPartCube(fGo.transform, "Painel_Placa_Caixa", new Vector3(bx, 4.55f, 0.42f), new Vector3(3.8f, 0.62f, 0.12f), new Material(unlit) { color = new Color(0.06f, 0.28f, 0.56f) });
                    AddPartCube(fGo.transform, "Detalhe_Laranja_Caixa", new Vector3(bx + 1.45f, 4.55f, 0.49f), new Vector3(0.55f, 0.36f, 0.04f), new Material(unlit) { color = new Color(0.96f, 0.52f, 0.08f) });
                }
            }
        }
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

        // Trecho NORTE (recuado 100% para Oeste de TODOS os prédios e pistas — encostado na margem real do rio!)
        BuildCaisWaterfrontSegment(
            urbanRoot.transform,
            "CaisDoApolo_Margem_Norte_Calcada_Mureta_Mangue_1",
            new Vector3(-306.5f, 0.15f, 99.0f),
            new Vector3(-288.0f, 0.15f, 220.0f),
            matRedSidewalk, matMuretaX, matCyanRail, matMangueDark, matMangueMid, 101);
        BuildCaisWaterfrontSegment(
            urbanRoot.transform,
            "CaisDoApolo_Margem_Norte_Calcada_Mureta_Mangue_2",
            new Vector3(-288.0f, 0.15f, 220.0f),
            new Vector3(-273.5f, 0.15f, 335.0f),
            matRedSidewalk, matMuretaX, matCyanRail, matMangueDark, matMangueMid, 102);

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
        // 3. TODAS AS PARADAS OFICIAIS GRANDE RECIFE (RUMO UTM 25S -> UNITY 1:1!)
        // =========================================================================
        (string code, Vector3 pos, float yaw, string linesText)[] officialBusStops = new[]
        {
            ("180567", new Vector3(-79.9f, 0.14f, -28.7f),   10f, "180567\n521 · 117 · 032 · 064"),
            ("180034", new Vector3( 64.0f, 0.14f, 207.2f),  110f, "180034\n521 · 117 · 032 · 064"),
            ("180553", new Vector3(164.7f, 0.14f, 485.5f),  110f, "180553\n521 · 516 · 032 · 064"),
            ("180566", new Vector3(-297.3f, 0.14f, -63.7f), -80f, "180566\n014 · 071 · 521 · 117"),
            ("180335", new Vector3(-285.1f, 0.14f,  45.2f), -80f, "180335\n714 · 743 · 014 · 515"),
            ("180044", new Vector3(-264.5f, 0.14f, 177.5f), -108f,"180044\n746 · 711 · 714 · 1971"),
            ("180038", new Vector3(-227.8f, 0.14f, 191.7f),  72f, "180038\n746 · 743 · 712 · 1971"),
            ("180040", new Vector3(-140.6f, 0.14f, 506.5f),  98f, "180040\n746 · 714 · 743 · 1971"),
            ("180039", new Vector3(-101.7f, 0.14f, 768.7f),  98f, "180039\n746 · 711 · 743 · 1971"),
            ("180041", new Vector3( -68.0f, 0.14f,1005.0f),  98f, "180041\n746 · 714 · 1971 · 117")
        };

        foreach (var stp in officialBusStops)
        {
            GameObject busShelter = new GameObject($"Parada_Oficial_GrandeRecife_{stp.code}");
            busShelter.transform.SetParent(urbanRoot.transform, false);
            busShelter.transform.position = stp.pos;
            busShelter.transform.rotation = Quaternion.Euler(0f, stp.yaw, 0f);

            AddPartCube(busShelter.transform, "Abrigo_Teto_Curvo_Verde", new Vector3(0f, 2.55f, 0.5f), new Vector3(4.2f, 0.10f, 2.2f), matBusGreen);
            AddPartCube(busShelter.transform, "Abrigo_Painel_Vidro", new Vector3(0f, 1.35f, -0.45f), new Vector3(3.8f, 2.2f, 0.06f), matBusGlass);
            AddPartCube(busShelter.transform, "Abrigo_Coluna_1", new Vector3(-1.8f, 1.35f, -0.45f), new Vector3(0.12f, 2.5f, 0.12f), matDarkMetal);
            AddPartCube(busShelter.transform, "Abrigo_Coluna_2", new Vector3(1.8f, 1.35f, -0.45f), new Vector3(0.12f, 2.5f, 0.12f), matDarkMetal);
            AddPartCube(busShelter.transform, "Abrigo_Assento", new Vector3(0f, 0.48f, 0.1f), new Vector3(3.2f, 0.08f, 0.45f), matDarkMetal);
            AddPartCube(busShelter.transform, "Totem_Parada_Onibus_Verde", new Vector3(-2.6f, 1.6f, -0.45f), new Vector3(0.45f, 3.2f, 0.08f), matBusSign);

            GameObject lblGo = new GameObject($"Placa_Rumo_{stp.code}");
            lblGo.transform.SetParent(busShelter.transform, false);
            lblGo.transform.localPosition = new Vector3(-2.6f, 2.85f, -0.38f);
            lblGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var tm = lblGo.AddComponent<TextMesh>();
            tm.text = stp.linesText;
            tm.characterSize = 0.024f;
            tm.fontSize = 36;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = Color.white;
        }

        // =========================================================================
        // 4. FAIXAS DE PEDESTRES 1 e 3 (Cruzamento Norte/Sul Cais do Apolo) — Faixa da Av. Rio Branco removida pois é boulevard!
        // =========================================================================
        // Faixa 1: Entrada Norte (Cais do Apolo Norte -> Cruzamento / Ponte)
        CreateCrosswalkRotated(urbanRoot.transform, "Faixa_Pedestre_1_Norte", new Vector3(-299.0f, 0.24f, 95.5f), 11.0f, 3.6f, 18f, matZebraWhite);
        // Faixa 3: Entrada Sul (Cais do Apolo Sul / frente Porto Digital)
        CreateCrosswalkRotated(urbanRoot.transform, "Faixa_Pedestre_3_Sul", new Vector3(-302.5f, 0.24f, 73.5f), 11.0f, 3.6f, -20f, matZebraWhite);

        Vector3[] semaforoPositions = new Vector3[] {
            new Vector3(-305.5f, 0.15f, 97.0f), // Semáforo da Faixa 1 (Calçada Norte)
            new Vector3(-295.0f, 0.15f, 72.0f)  // Semáforo da Faixa 3 (Esquina Sul / Porto Digital)
        };
        float[] semaforoYaws = new float[] { 18f, 160f };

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
        // Posicionada EXATAMENTE no lugar da "vareta" / marco geodésico OSM 372106203 (216.50m, -91.28m) sobre o Molhe!
        Vector3 towerPos = new Vector3(216.50f, 2.2f, -91.28f);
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
        Shader std = RecifeShaderHelper.GetLitShader();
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

        // Vista 28: Praça do Arsenal (Manhã 09:00) — Jardins de Burle Marx sem gradis, Espelho d'Água e Torre Malakoff (fachada branca/azul, relógio, ameias e cúpula)!
        CaptureCameraToPng(cam, new Vector3(-24.0f, 4.2f, 224.0f), Quaternion.LookRotation(new Vector3(34.0f, 11.5f, 259.0f) - new Vector3(-24.0f, 4.2f, 224.0f), Vector3.up),
            $"{artifactDir}/unity_render_28_praca_do_arsenal_torre_malakoff.png");

        // Vista 29: Praça do Arsenal à Noite (19:30) — Museu Paço do Frevo iluminado com Sombrinhas de Frevo, Bonecos Gigantes e Bares da Rua da Guia / Mamulengo!
        if (sunCtrl != null) sunCtrl.SetTimeOfDay(19.5f);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);
        foreach (var sched in UnityEngine.Object.FindObjectsByType<RecifeRuaDaMoedaSchedule>(FindObjectsSortMode.None))
            sched.ApplyState(true);
        CaptureCameraToPng(cam, new Vector3(-12.0f, 4.0f, 232.0f), Quaternion.LookRotation(new Vector3(-48.0f, 8.5f, 194.0f) - new Vector3(-12.0f, 4.0f, 232.0f), Vector3.up),
            $"{artifactDir}/unity_render_29_paco_do_frevo_e_bares_arsenal_noite.png");
        CaptureCameraToPng(cam, new Vector3(-24.0f, 3.2f, 250.0f), Quaternion.LookRotation(new Vector3(-52.0f, 3.5f, 228.0f) - new Vector3(-24.0f, 3.2f, 250.0f), Vector3.up),
            $"{artifactDir}/unity_render_30_bares_rua_da_guia_mamulengo_noite.png");

        // Vistas 31, 32 e 33 (Manhã 09:00 / Domingo 14:00): Caixa Cultural Corrigida + Rua do Bom Jesus Completa + Feirinha!
        if (sunCtrl != null) sunCtrl.SetPreset(RecifeSunSkyController.TimePreset.ManhaTropical_09h00);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);

        // Vista 31: Caixa Cultural Recife corrigida 1:1 (lote exato sem invadir Av. Alfredo Lisboa, colunas, frontão, escadaria e torres circulares!)
        CaptureCameraToPng(cam, new Vector3(4.5f, 3.0f, 23.0f), Quaternion.LookRotation(new Vector3(-16.5f, 10.5f, 54.0f) - new Vector3(4.5f, 3.0f, 23.0f), Vector3.up),
            $"{artifactDir}/unity_render_31_caixa_cultural_corrigida.png");

        // Vista 32: Rua do Bom Jesus completa em perspectiva (calçadas Leste/Oeste, trilhos de bonde, palmeiras imperiais, sobrados detalhados e Sinagoga)
        CaptureCameraToPng(cam, new Vector3(-47.5f, 2.7f, 68.5f), Quaternion.LookRotation(new Vector3(-12.0f, 7.2f, 146.0f) - new Vector3(-47.5f, 2.7f, 68.5f), Vector3.up),
            $"{artifactDir}/unity_render_32_rua_bom_jesus_completa_dia.png");

        // Vista 33: Domingo 14:00 — Feirinha de Artesanato do Bom Jesus + Embaixada dos Bonecos Gigantes + Sinagoga Kahal Zur Israel!
        if (sunCtrl != null) { sunCtrl.dayOfWeekIndex = 0; sunCtrl.SetTimeOfDay(14.0f); }
        foreach (var fs in UnityEngine.Object.FindObjectsByType<RecifeBomJesusFeiraSchedule>(FindObjectsSortMode.None))
            fs.ApplyState(true);
        CaptureCameraToPng(cam, new Vector3(-31.0f, 2.8f, 96.0f), Quaternion.LookRotation(new Vector3(-12.0f, 5.2f, 154.0f) - new Vector3(-31.0f, 2.8f, 96.0f), Vector3.up),
            $"{artifactDir}/unity_render_33_rua_bom_jesus_feirinha_domingo.png");

        if (sunCtrl != null) { sunCtrl.dayOfWeekIndex = 1; }
        foreach (var fs in UnityEngine.Object.FindObjectsByType<RecifeBomJesusFeiraSchedule>(FindObjectsSortMode.None))
            fs.ApplyState(true);

        // Vistas 34, 35 e 36: Os 3 Prédios do Marco Zero Refeitos + Av. Rio Branco & Banco do Brasil (Posição Corrigida) + Shopping Paço Alfândega!
        if (sunCtrl != null) sunCtrl.SetPreset(RecifeSunSkyController.TimePreset.ManhaTropical_09h00);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);

        // Vista 34: Todos os 3 edifícios frontais do Marco Zero refeitos (Sul América, Wedge Santander/Marquês 58 e ACP + Caixa Cultural)
        CaptureCameraToPng(cam, new Vector3(14.0f, 4.2f, -4.0f), Quaternion.LookRotation(new Vector3(-54.0f, 12.0f, 12.0f) - new Vector3(14.0f, 4.2f, -4.0f), Vector3.up),
            $"{artifactDir}/unity_render_34_marco_zero_3_predios_corrigidos.png");

        // Vista 35: Avenida Rio Branco completa olhando para Oeste (Prédios Belle Époque + Edifício Sede Banco do Brasil / Ponto BB na posição exata!)
        CaptureCameraToPng(cam, new Vector3(-56.0f, 3.2f, 16.0f), Quaternion.LookRotation(new Vector3(-235.0f, 20.0f, 82.0f) - new Vector3(-56.0f, 3.2f, 16.0f), Vector3.up),
            $"{artifactDir}/unity_render_35_av_rio_branco_e_banco_brasil_corrigido.png");

        // Vista 36: Shopping Paço Alfândega & Igreja da Madre de Deus vistos do Cais da Alfândega / Rio Capibaribe!
        CaptureCameraToPng(cam, new Vector3(-355.0f, 4.5f, -196.0f), Quaternion.LookRotation(new Vector3(-305.0f, 9.0f, -172.0f) - new Vector3(-355.0f, 4.5f, -196.0f), Vector3.up),
            $"{artifactDir}/unity_render_36_shopping_paco_alfandega.png");

        // Vista 37: Rua da Guia completa (sobrados coloniais coloridos, Boi Voador, Barracão da Guia, As Galerias, mesinhas de bar e luminárias!)
        CaptureCameraToPng(cam, new Vector3(-104.0f, 3.0f, 126.0f), Quaternion.LookRotation(new Vector3(-66.0f, 6.5f, 186.0f) - new Vector3(-104.0f, 3.0f, 126.0f), Vector3.up),
            $"{artifactDir}/unity_render_37_rua_da_guia_completa.png");

        // Vista 38: Avenida Marquês de Olinda completa (Cunha do Marco Zero, palacetes bancários tombados IPHAN, Ed. Citibank, Bradesco e Francisco Amorim até Ponte Nassau!)
        CaptureCameraToPng(cam, new Vector3(-90.0f, 3.4f, -18.0f), Quaternion.LookRotation(new Vector3(-230.0f, 12.5f, -42.0f) - new Vector3(-90.0f, 3.4f, -18.0f), Vector3.up),
            $"{artifactDir}/unity_render_38_av_marques_de_olinda_completa.png");

        // Vista 39: Rua da Moeda completa de dia (sobrados coloniais refeitos dos 2 lados + Chico Science, bolinhas, árvores e bares intactos!)
        CaptureCameraToPng(cam, new Vector3(-206.0f, 2.8f, -162.5f), Quaternion.LookRotation(new Vector3(-248.0f, 6.5f, -166.0f) - new Vector3(-206.0f, 2.8f, -162.5f), Vector3.up),
            $"{artifactDir}/unity_render_39_rua_da_moeda_edificios_refeitos.png");

        // Vista 40: Avenida Cais do Apolo Central (Estação BRT Istmo do Recife + Polícia Federal + Caixa + CESAR School + Torre do TRF5 70m!)
        CaptureCameraToPng(cam, new Vector3(-246.0f, 4.2f, 212.0f), Quaternion.LookRotation(new Vector3(-196.0f, 16.0f, 470.0f) - new Vector3(-246.0f, 4.2f, 212.0f), Vector3.up),
            $"{artifactDir}/unity_render_40_cais_do_apolo_trf5_brt.png");

        // Vista 41: Prefeitura do Recife — Palácio Capibaribe Antônio Farias (925 Cais do Apolo, 60m) + TRT-6 + Estação BRT Forte do Brum!
        CaptureCameraToPng(cam, new Vector3(-88.0f, 5.2f, 875.0f), Quaternion.LookRotation(new Vector3(-148.0f, 22.0f, 976.0f) - new Vector3(-88.0f, 5.2f, 875.0f), Vector3.up),
            $"{artifactDir}/unity_render_41_prefeitura_recife_cais_apolo.png");

        // Vista 42: Praça do Marco Zero + Letreiro Monumental "RECIFE" na ponta Nordeste + Rosa dos Ventos livre de faixas!
        CaptureCameraToPng(cam, new Vector3(11.0f, 3.8f, 16.0f), Quaternion.LookRotation(new Vector3(34.5f, 1.8f, 43.8f) - new Vector3(11.0f, 3.8f, 16.0f), Vector3.up),
            $"{artifactDir}/unity_render_42_marco_zero_letreiro_e_armazens.png");

        // Vista 43: Av. Alfredo Lisboa Norte — Gramado em X em frente à Torre Malakoff + Novo Cais do Sertão com Cobogó Vazado Real & Rooftop!
        CaptureCameraToPng(cam, new Vector3(45.0f, 18.0f, 162.0f), Quaternion.LookRotation(new Vector3(112.0f, 9.5f, 295.0f) - new Vector3(45.0f, 18.0f, 162.0f), Vector3.up),
            $"{artifactDir}/unity_render_43_cais_do_sertao_alfredo_lisboa.png");

        // Vista 44: Av. Alfredo Lisboa Sul — Mirante do Paço (Rooftop Panorâmico & Tensoestrutura) + Armazém 14 Itaipava Catorze!
        CaptureCameraToPng(cam, new Vector3(-135.0f, 6.5f, -210.0f), Quaternion.LookRotation(new Vector3(-200.0f, 14.0f, -280.0f) - new Vector3(-135.0f, 6.5f, -210.0f), Vector3.up),
            $"{artifactDir}/unity_render_44_mirante_do_paco_e_itaipava_14.png");

        // Vista 45: Orla Alfredo Lisboa — Visão aérea igual Imagem 4: Torre Malakoff + Parada 180034 + Gramado X + Novo Cais do Sertão sobre o píer!
        CaptureCameraToPng(cam, new Vector3(4.0f, 56.0f, 215.0f), Quaternion.LookRotation(new Vector3(105.0f, 6.0f, 305.0f) - new Vector3(4.0f, 56.0f, 215.0f), Vector3.up),
            $"{artifactDir}/unity_render_45_moinho_cais_sertao_muro_malakoff.png");

        // Vista 46: Praça Tiradentes realinhada (+10.2°) + EMPREL + CESAR + Gramado Esportivo/Quadra Azul + Ruas de Pedra Sem Piscar!
        CaptureCameraToPng(cam, new Vector3(-185.0f, 32.0f, 465.0f), Quaternion.LookRotation(new Vector3(-78.0f, 4.0f, 492.0f) - new Vector3(-185.0f, 32.0f, 465.0f), Vector3.up),
            $"{artifactDir}/unity_render_46_praca_tiradentes_gramado_emprel_cesar.png");

        // Vista 47 & 48: Av. Rio Branco esquina Banco do Brasil sem faixa + Orla Cais do Apolo vista aberta sobre o rio sem vazamento
        CaptureCameraToPng(cam, new Vector3(-295.0f, 3.6f, 88.0f), Quaternion.LookRotation(new Vector3(-140.0f, 8.5f, 40.0f) - new Vector3(-295.0f, 3.6f, 88.0f), Vector3.up),
            $"{artifactDir}/unity_render_47_rio_branco_tijolinho_sem_faixa_bb.png");
        CaptureCameraToPng(cam, new Vector3(-318.0f, 28.0f, 165.0f), Quaternion.LookRotation(new Vector3(-232.0f, 4.0f, 278.0f) - new Vector3(-318.0f, 28.0f, 165.0f), Vector3.up),
            $"{artifactDir}/unity_render_48_cais_do_apolo_sem_vazamento.png");
        CaptureCameraToPng(cam, new Vector3(-276.0f, 3.0f, 145.0f), Quaternion.LookRotation(new Vector3(-220.0f, 8.0f, 130.0f) - new Vector3(-276.0f, 3.0f, 145.0f), Vector3.up),
            $"{artifactDir}/unity_render_49_banco_brasil_espaco_fechado.png");
        CaptureCameraToPng(cam, new Vector3(-244.0f, 3.2f, 180.0f), Quaternion.LookRotation(new Vector3(-168.0f, 5.5f, 134.0f) - new Vector3(-244.0f, 3.2f, 180.0f), Vector3.up),
            $"{artifactDir}/unity_render_50_rua_dos_amores_barbosa_lima.png");
        CaptureCameraToPng(cam, new Vector3(12.0f, 12.0f, -25.0f), Quaternion.LookRotation(new Vector3(218.0f, 14.0f, -72.0f) - new Vector3(12.0f, 12.0f, -25.0f), Vector3.up),
            $"{artifactDir}/unity_render_51_torre_brennand_lugar_exato.png");

        // Vistas 52..54: Verificação de Tubarão pulando + Peixinhos, Tralalero Tralala com Pistola e Tralalero andando de Moto!
        RenderSharkAndTralaleroVerification(cam, sunCtrl, nightCtrl, artifactDir);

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

    private static void SetupPlayableTralaleroSkin(GameObject playerObj, RecifeVRPlayerController ctrl, Shader stdShader)
    {
        string dir = "Assets/Recife3D/Tralalero";
        string fbxPath = $"{dir}/Tralalero.fbx";
        string albPath = $"{dir}/Textures/Tralalero_Albedo.png";
        string nrmPath = $"{dir}/Textures/Tralalero_Normal.png";
        string msPath  = $"{dir}/Textures/Tralalero_MetallicSmoothness.png";
        string ctrlPath = $"{dir}/Tralalero_Animator.controller";

        if (!File.Exists(fbxPath))
        {
            Debug.LogWarning("[RecifeVR] Tralalero.fbx não encontrado em " + fbxPath);
            return;
        }

        Texture2D tAlbedo = null, tNormal = null, tMetSmooth = null;
        if (File.Exists(albPath))
        {
            AssetDatabase.ImportAsset(albPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(albPath) as TextureImporter;
            if (ti != null) { ti.maxTextureSize = 1024; ti.sRGBTexture = true; ti.SaveAndReimport(); }
            tAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>(albPath);
        }
        if (File.Exists(nrmPath))
        {
            AssetDatabase.ImportAsset(nrmPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(nrmPath) as TextureImporter;
            if (ti != null) { ti.textureType = TextureImporterType.NormalMap; ti.maxTextureSize = 1024; ti.SaveAndReimport(); }
            tNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(nrmPath);
        }
        if (File.Exists(msPath))
        {
            AssetDatabase.ImportAsset(msPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(msPath) as TextureImporter;
            if (ti != null) { ti.maxTextureSize = 1024; ti.sRGBTexture = false; ti.SaveAndReimport(); }
            tMetSmooth = AssetDatabase.LoadAssetAtPath<Texture2D>(msPath);
        }

        Material matTrala = CreateSavedMaterial("Mat_Tralalero_PBR", stdShader, Color.white, tAlbedo, 0.65f, 0.35f);
        RecifeShaderHelper.ApplyPbrProperties(matTrala, Color.white, tAlbedo, 0.65f, 0.35f, tNormal, 0.9f);
        if (tMetSmooth != null && matTrala.HasProperty("_MetallicGlossMap"))
        {
            matTrala.SetTexture("_MetallicGlossMap", tMetSmooth);
            matTrala.EnableKeyword("_METALLICSPECGLOSSMAP");
        }
        EditorUtility.SetDirty(matTrala);

        AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
        var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (modelImp != null)
        {
            modelImp.animationType = ModelImporterAnimationType.Generic;
            modelImp.importAnimation = true;
            modelImp.materialImportMode = ModelImporterMaterialImportMode.None;
            modelImp.clipAnimations = Array.Empty<ModelImporterClipAnimation>();
            modelImp.SaveAndReimport();

            var defClips = modelImp.defaultClipAnimations;
            if (defClips != null && defClips.Length > 0)
            {
                for (int i = 0; i < defClips.Length; i++)
                {
                    defClips[i].loopTime = !defClips[i].name.Contains("dead");
                    defClips[i].lockRootRotation = true;
                    defClips[i].lockRootHeightY = false;
                    defClips[i].lockRootPositionXZ = true;
                }
                modelImp.clipAnimations = defClips;
                modelImp.SaveAndReimport();
            }
        }

        AnimationClip clipIdle = null, clipWalk = null;
        foreach (var sa in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            if (sa is AnimationClip ac && !ac.name.StartsWith("__preview__"))
            {
                string ln = ac.name.ToLowerInvariant();
                if (ln.Contains("idle")) clipIdle = ac;
                else if (ln.Contains("walk")) clipWalk = ac;
            }
        }
        if (clipIdle == null) clipIdle = clipWalk;
        if (clipWalk == null) clipWalk = clipIdle;

        if (File.Exists(ctrlPath)) AssetDatabase.DeleteAsset(ctrlPath);
        AnimatorController animCtrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        animCtrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
        animCtrl.AddParameter("IsGrounded", AnimatorControllerParameterType.Bool);

        AnimatorState locoState = animCtrl.CreateBlendTreeInController("Tralalero_Locomotion", out BlendTree bt, 0);
        bt.blendType = BlendTreeType.Simple1D;
        bt.blendParameter = "Speed";
        bt.useAutomaticThresholds = false;
        if (clipIdle != null) bt.AddChild(clipIdle, 0.0f);
        if (clipWalk != null) bt.AddChild(clipWalk, 1.0f);
        if (clipWalk != null) bt.AddChild(clipWalk, 2.0f);
        var ch = bt.children;
        for (int ci = 0; ci < ch.Length; ci++)
        {
            if (ci == 1) ch[ci].timeScale = 1.25f;
            else if (ci == 2) ch[ci].timeScale = 1.65f;
        }
        bt.children = ch;
        EditorUtility.SetDirty(animCtrl);

        GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbxPrefab == null) return;

        GameObject tralaPivot = new GameObject("Avatar_Tralalero_3D");
        tralaPivot.transform.SetParent(playerObj.transform, false);
        tralaPivot.transform.localPosition = Vector3.zero;
        tralaPivot.transform.localRotation = Quaternion.identity;

        Quaternion savedRot = playerObj.transform.rotation;
        playerObj.transform.rotation = Quaternion.identity;

        GameObject inst = UnityEngine.Object.Instantiate(fbxPrefab, tralaPivot.transform);
        inst.name = "Tralalero_Model_115m";
        inst.transform.localPosition = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale = Vector3.one;
        if (clipIdle != null) clipIdle.SampleAnimation(inst, 0.0f);

        foreach (var rend in inst.GetComponentsInChildren<Renderer>(true))
        {
            rend.sharedMaterial = matTrala;
            if (rend is SkinnedMeshRenderer srm)
            {
                srm.updateWhenOffscreen = true;
                Bounds wb = srm.bounds;
                if (wb.size.y > 0.05f)
                {
                    float scaleFix = 1.15f / wb.size.y;
                    inst.transform.localScale = Vector3.one * scaleFix;
                }
                wb = srm.bounds;
                float groundDeltaY = tralaPivot.transform.position.y - wb.min.y;
                inst.transform.position += new Vector3(0f, groundDeltaY, 0f);
                Debug.Log($"[RecifeVR] Tralalero calibrado: altura={srm.bounds.size.y:F3}m!");
            }
        }

        playerObj.transform.rotation = savedRot;

        Animator anim = inst.GetComponent<Animator>();
        if (anim == null) anim = inst.AddComponent<Animator>();
        anim.runtimeAnimatorController = animCtrl;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        anim.applyRootMotion = false;

        ctrl.tralaleroAvatarVisual = tralaPivot;
        ctrl.tralaleroAnimator = anim;
        tralaPivot.SetActive(false);
    }

    private static void SetupSharkAssetsForWaterSystem(RecifeWaterSystem waterSys, Shader stdShader)
    {
        string dir = "Assets/Recife3D/Sharks";
        string fbxPath = $"{dir}/Shark.fbx";
        string albPath = $"{dir}/Textures/Shark_Albedo.png";
        string ctrlPath = $"{dir}/Shark_Animator.controller";
        string prefabPath = $"{dir}/Shark_Prefab.prefab";

        if (!File.Exists(fbxPath))
        {
            Debug.LogWarning("[RecifeVR] Shark.fbx não encontrado em " + fbxPath);
            return;
        }

        Texture2D sharkTex = null;
        if (File.Exists(albPath))
        {
            AssetDatabase.ImportAsset(albPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(albPath) as TextureImporter;
            if (ti != null) { ti.maxTextureSize = 2048; ti.sRGBTexture = true; ti.SaveAndReimport(); }
            sharkTex = AssetDatabase.LoadAssetAtPath<Texture2D>(albPath);
        }

        Material matShark = CreateSavedMaterial("Mat_Shark_Body", stdShader, Color.white, sharkTex, 0.58f, 0.05f);
        Material matEyes  = CreateSavedMaterial("Mat_Shark_Eyes",  stdShader, new Color(0.03f, 0.04f, 0.06f), null, 0.88f, 0.10f);
        Material matTeeth = CreateSavedMaterial("Mat_Shark_Teeth", stdShader, new Color(0.95f, 0.93f, 0.86f), null, 0.45f, 0f);

        AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
        var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (modelImp != null)
        {
            modelImp.animationType = ModelImporterAnimationType.Generic;
            modelImp.importAnimation = true;
            modelImp.materialImportMode = ModelImporterMaterialImportMode.None;
            modelImp.clipAnimations = Array.Empty<ModelImporterClipAnimation>();
            modelImp.SaveAndReimport();

            var defClips = modelImp.defaultClipAnimations;
            if (defClips != null && defClips.Length > 0)
            {
                for (int i = 0; i < defClips.Length; i++)
                {
                    defClips[i].loopTime = defClips[i].name.Contains("Swim");
                }
                modelImp.clipAnimations = defClips;
                modelImp.SaveAndReimport();
            }
        }

        AnimationClip clipSwim = null, clipBite = null, clipJump = null;
        foreach (var sa in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            if (sa is AnimationClip ac && !ac.name.StartsWith("__preview__"))
            {
                if (ac.name.Contains("Bite")) clipBite = ac;
                else if (ac.name.Contains("Jump")) clipJump = ac;
                else if (ac.name.Contains("Swim")) clipSwim = ac;
            }
        }

        if (File.Exists(ctrlPath)) AssetDatabase.DeleteAsset(ctrlPath);
        AnimatorController animCtrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        animCtrl.AddParameter("Bite", AnimatorControllerParameterType.Trigger);
        animCtrl.AddParameter("Jump", AnimatorControllerParameterType.Trigger);

        var sm = animCtrl.layers[0].stateMachine;
        AnimatorState sSwim = sm.AddState("Swim");
        if (clipSwim != null) sSwim.motion = clipSwim;
        sm.defaultState = sSwim;

        if (clipBite != null)
        {
            AnimatorState sBite = sm.AddState("Bite");
            sBite.motion = clipBite;
            var t1 = sm.AddAnyStateTransition(sBite);
            t1.hasExitTime = false; t1.duration = 0.08f;
            t1.AddCondition(AnimatorConditionMode.If, 0f, "Bite");
            var back = sBite.AddTransition(sSwim);
            back.hasExitTime = true; back.exitTime = 0.92f; back.duration = 0.14f;
        }
        if (clipJump != null)
        {
            AnimatorState sJump = sm.AddState("Jump");
            sJump.motion = clipJump;
            var t2 = sm.AddAnyStateTransition(sJump);
            t2.hasExitTime = false; t2.duration = 0.08f;
            t2.AddCondition(AnimatorConditionMode.If, 0f, "Jump");
            var back2 = sJump.AddTransition(sSwim);
            back2.hasExitTime = true; back2.exitTime = 0.94f; back2.duration = 0.16f;
        }
        EditorUtility.SetDirty(animCtrl);

        GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbxPrefab == null) return;

        GameObject tmpShark = UnityEngine.Object.Instantiate(fbxPrefab);
        tmpShark.name = "Shark_Prefab";
        foreach (var rend in tmpShark.GetComponentsInChildren<Renderer>(true))
        {
            string n = rend.gameObject.name.ToLowerInvariant();
            if (n.Contains("teeth")) rend.sharedMaterial = matTeeth;
            else if (n.Contains("eye")) rend.sharedMaterial = matEyes;
            else rend.sharedMaterial = matShark;

            if (rend is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
        }
        Animator a = tmpShark.GetComponent<Animator>();
        if (a == null) a = tmpShark.AddComponent<Animator>();
        a.runtimeAnimatorController = animCtrl;
        a.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(tmpShark, prefabPath);
        UnityEngine.Object.DestroyImmediate(tmpShark);

        waterSys.sharkPrefabTemplate = savedPrefab;
        waterSys.sharkAnimatorController = animCtrl;
        Debug.Log("[RecifeVR] Tubarão 3D + Animator (Swim/Bite/Jump) configurado para o Rio Capibaribe!");
    }

    private static void RenderSharkAndTralaleroVerification(Camera cam, RecifeSunSkyController sunCtrl, RecifeNightLightingController nightCtrl, string artifactDir)
    {
        if (sunCtrl != null) sunCtrl.SetTimeOfDay(15.25f);
        if (nightCtrl != null) nightCtrl.ApplyLightingForCurrentTime(true);

        Shader std = RecifeShaderHelper.GetLitShader();

        // Vista 52: Tubarão pulando fora d'água no estuário do Marco Zero + Peixinhos coloridos soltos!
        var waterSys = UnityEngine.Object.FindFirstObjectByType<RecifeWaterSystem>();
        if (waterSys != null && waterSys.sharkPrefabTemplate != null)
        {
            GameObject tmpGroup = new GameObject("Tmp_Shark_Verify");
            GameObject sharkJump = UnityEngine.Object.Instantiate(waterSys.sharkPrefabTemplate, tmpGroup.transform);
            sharkJump.transform.position = new Vector3(52f, 2.25f, -14f);
            sharkJump.transform.rotation = Quaternion.Euler(-34f, -72f, 8f);
            sharkJump.transform.localScale = Vector3.one * 1.25f;

            // Amostra clip Jump com boca aberta!
            foreach (var sa in AssetDatabase.LoadAllAssetsAtPath("Assets/Recife3D/Sharks/Shark.fbx"))
            {
                if (sa is AnimationClip ac && ac.name.Contains("Jump"))
                {
                    ac.SampleAnimation(sharkJump, ac.length * 0.48f);
                    break;
                }
            }

            // Alguns peixinhos saltando em frente ao Marco Zero na preview
            Color[] cols = { new Color(0.95f, 0.65f, 0.14f), new Color(0.18f, 0.72f, 0.78f), new Color(0.92f, 0.34f, 0.16f), new Color(0.80f, 0.88f, 0.96f) };
            for (int f = 0; f < 10; f++)
            {
                GameObject fish = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                fish.transform.SetParent(tmpGroup.transform, false);
                fish.transform.position = new Vector3(44f + (f % 4) * 2.2f, (f < 3 ? 0.35f : -0.18f), -18f + f * 1.4f);
                fish.transform.rotation = Quaternion.Euler(f < 3 ? -25f : 0f, 35f * f, 0f);
                fish.transform.localScale = new Vector3(0.22f, 0.28f, 0.62f);
                fish.GetComponent<Renderer>().sharedMaterial = RecifeShaderHelper.CreateLitMaterial(cols[f % cols.Length], 0.65f, 0.15f);
            }

            CaptureCameraToPng(cam, new Vector3(36f, 3.2f, -20f),
                Quaternion.LookRotation(new Vector3(52f, 1.55f, -14f) - new Vector3(36f, 3.2f, -20f), Vector3.up),
                $"{artifactDir}/unity_render_52_tubarao_pulando_e_peixes.png");

            UnityEngine.Object.DestroyImmediate(tmpGroup);
        }

        // Vista 53 & 54: Tralalero Tralala com Pistola no Marco Zero + Tralalero andando de Moto!
        var ctrl = UnityEngine.Object.FindFirstObjectByType<RecifeVRPlayerController>();
        if (ctrl != null && ctrl.tralaleroAvatarVisual != null)
        {
            GameObject trala = ctrl.tralaleroAvatarVisual;
            bool wasActive = trala.activeSelf;
            Vector3 oldPos = ctrl.transform.position;
            Quaternion oldRot = ctrl.transform.rotation;

            ctrl.transform.position = new Vector3(14f, 0.15f, -6f);
            ctrl.transform.rotation = Quaternion.Euler(0f, -35f, 0f);
            trala.SetActive(true);
            trala.transform.localPosition = Vector3.zero;
            trala.transform.localRotation = Quaternion.identity;

            AnimationClip tWalk = null;
            foreach (var sa in AssetDatabase.LoadAllAssetsAtPath("Assets/Recife3D/Tralalero/Tralalero.fbx"))
            {
                if (sa is AnimationClip ac && ac.name.ToLowerInvariant().Contains("walk")) { tWalk = ac; break; }
            }
            if (tWalk != null) tWalk.SampleAnimation(trala.transform.GetChild(0).gameObject, 0.22f);

            // Vista 53: Tralalero em pé caminhando no Marco Zero
            CaptureCameraToPng(cam, ctrl.transform.position + ctrl.transform.forward * 2.4f + Vector3.up * 1.15f + ctrl.transform.right * 0.7f,
                Quaternion.LookRotation((ctrl.transform.position + Vector3.up * 0.55f) - (ctrl.transform.position + ctrl.transform.forward * 2.4f + Vector3.up * 1.15f + ctrl.transform.right * 0.7f), Vector3.up),
                $"{artifactDir}/unity_render_53_tralalero_marco_zero.png");

            // Vista 54: Tralalero Tralala montado na Moto 160cc!
            GameObject tmpMoto = new GameObject("Tmp_Moto_Verify");
            tmpMoto.transform.SetParent(ctrl.transform, false);
            Material mRed = RecifeShaderHelper.CreateLitMaterial(new Color(0.84f, 0.14f, 0.16f), 0.7f, 0.25f);
            Material mBlk = RecifeShaderHelper.CreateLitMaterial(new Color(0.08f, 0.08f, 0.10f), 0.25f, 0f);
            Material mChr = RecifeShaderHelper.CreateLitMaterial(new Color(0.76f, 0.79f, 0.83f), 0.8f, 0.85f);
            CreateVerifyBox(tmpMoto.transform, new Vector3(0f, 0.74f, 0.22f), new Vector3(0.36f, 0.30f, 0.66f), mRed);
            CreateVerifyBox(tmpMoto.transform, new Vector3(0f, 0.44f, 0.06f), new Vector3(0.28f, 0.40f, 0.88f), mChr);
            CreateVerifyBox(tmpMoto.transform, new Vector3(0f, 0.72f, -0.34f), new Vector3(0.32f, 0.12f, 0.62f), mBlk);
            CreateVerifyBox(tmpMoto.transform, new Vector3(0f, 0.88f, 0.56f), new Vector3(0.65f, 0.06f, 0.06f), mChr);
            for (int w = 0; w < 2; w++)
            {
                var wh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wh.transform.SetParent(tmpMoto.transform, false);
                wh.transform.localPosition = new Vector3(0f, 0.31f, w == 0 ? 0.74f : -0.68f);
                wh.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wh.transform.localScale = new Vector3(0.62f, 0.08f, 0.62f);
                wh.GetComponent<Renderer>().sharedMaterial = mBlk;
            }

            trala.transform.localPosition = new Vector3(0f, 0.76f, -0.25f);
            trala.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);

            CaptureCameraToPng(cam, ctrl.transform.position + ctrl.transform.forward * 2.5f + ctrl.transform.right * 1.9f + Vector3.up * 1.35f,
                Quaternion.LookRotation((ctrl.transform.position + Vector3.up * 0.85f) - (ctrl.transform.position + ctrl.transform.forward * 2.5f + ctrl.transform.right * 1.9f + Vector3.up * 1.35f), Vector3.up),
                $"{artifactDir}/unity_render_54_tralalero_na_moto.png");

            UnityEngine.Object.DestroyImmediate(tmpMoto);
            trala.transform.localPosition = Vector3.zero;
            trala.transform.localRotation = Quaternion.identity;
            trala.SetActive(wasActive);
            ctrl.transform.position = oldPos;
            ctrl.transform.rotation = oldRot;
        }
    }

    private static void CreateVerifyBox(Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());
        g.GetComponent<Renderer>().sharedMaterial = mat;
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

        // 3. ÁRVORES FRONDOSAS DO LADO A (poucas árvores, mas com copas enormes cobrindo a rua — removida a da esquina marcada com X!)
        GameObject treesRoot = new GameObject("Arvores_Frondosas_RuaDaMoeda_LadoA");
        treesRoot.transform.SetParent(barsRoot.transform, false);
        (Vector3 pos, float trunkH, float crownW, float crownH)[] moedaTrees = new[]
        {
            (ladoAStart + fwd * 5.5f + right * 0.5f,  5.2f, 13.6f, 6.8f), // Copa enorme em frente ao Paço da Alfândega
            (Vector3.Lerp(ladoAStart, ladoAEnd, 0.36f) - right * 4.1f, 4.8f, 11.4f, 6.0f), // Copa enorme lado Bar de Jubileu
            (Vector3.Lerp(ladoAStart, ladoAEnd, 0.62f) + right * 4.1f, 5.0f, 11.4f, 6.0f), // Copa enorme lado FabLab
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
    // PRAÇA DO ARSENAL DA MARINHA (PRAÇA ARTUR OSCAR) — PROJETO BURLE MARX 1:1,
    // TORRE MALAKOFF (1855), MUSEU PAÇO DO FREVO, BARES DA GUIA & BONECOS GIGANTES!
    // =========================================================================

    /// <summary>
    /// Constrói a Torre Malakoff (1855) em escala 1:1:
    /// - Arquitetura militar medieval & mesquita tunisiana: fachada branca de cal, aberturas ogivais azul-colonial,
    ///   duas alas simétricas de 2 pavimentos, portão central em ferro fundido, ameias nos ângulos e parapeitos,
    ///   torre quadrangular central (29.6m) com relógio iluminado, cúpula metálica giratória do observatório astronômico
    ///   e anfiteatro cultural nos fundos!
    /// </summary>
    private static void BuildTorreMalakoffMonument(GameObject bObj, Shader stdShader)
    {
        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        Material matWhite = CreateSavedMaterial("Mat_Malakoff_BrancoCal", stdShader, new Color(0.96f, 0.95f, 0.92f), null, 0.18f);
        Material matStoneTrim = CreateSavedMaterial("Mat_Malakoff_CornijaPedra", stdShader, new Color(0.84f, 0.82f, 0.77f), null, 0.22f);
        Material matBlueWindow = CreateSavedMaterial("Mat_Malakoff_AzulColonial", stdShader, new Color(0.12f, 0.36f, 0.64f), null, 0.42f);
        Material matDarkIron = CreateSavedMaterial("Mat_Malakoff_FerroFundido", stdShader, new Color(0.12f, 0.13f, 0.15f), null, 0.62f, 0.70f);
        Material matDomeMetal = CreateSavedMaterial("Mat_Malakoff_CupulaObservatorio", stdShader, new Color(0.76f, 0.79f, 0.82f), null, 0.78f, 0.82f);
        Material matClockFace = new Material(unlit) { color = new Color(0.99f, 0.97f, 0.88f) };
        Material matPortalInterior = CreateSavedMaterial("Mat_Malakoff_SombraPortal", stdShader, new Color(0.09f, 0.10f, 0.12f), null, 0.10f);
        Material matAmphiConcrete = CreateSavedMaterial("Mat_Malakoff_Anfiteatro", stdShader, new Color(0.76f, 0.74f, 0.70f), null, 0.20f);

        // Orienta +Z local apontando EXATAMENTE para a Praça do Arsenal (Oeste-Noroeste: (-0.976, 0, 0.216))
        GameObject root = new GameObject("Arquitetura_1a1_Torre_Malakoff_1855");
        root.transform.SetParent(bObj.transform, false);
        root.transform.localPosition = new Vector3(-1.4f, 0f, 0.4f);
        root.transform.localRotation = Quaternion.LookRotation(new Vector3(-0.976f, 0f, 0.216f).normalized, Vector3.up);

        // 1. Embasamento de pedra + Corpo Simétrico de 2 Pavimentos (25.6m largura × 11.2m profundidade × 11.2m altura)
        AddPartCube(root.transform, "Base_Granito", new Vector3(0f, 0.45f, 0f), new Vector3(26.2f, 0.90f, 11.8f), matStoneTrim);
        AddPartCube(root.transform, "Ala_Norte_2Pav", new Vector3( 7.9f, 5.6f, 0f), new Vector3(10.0f, 11.2f, 11.2f), matWhite);
        AddPartCube(root.transform, "Ala_Sul_2Pav",   new Vector3(-7.9f, 5.6f, 0f), new Vector3(10.0f, 11.2f, 11.2f), matWhite);
        AddPartCube(root.transform, "Bloco_Central_Portal", new Vector3(0f, 6.2f, 0f), new Vector3(6.8f, 12.4f, 12.0f), matWhite);

        // Cornijas horizontais clássicas
        AddPartCube(root.transform, "Cornija_Intermediaria", new Vector3(0f, 5.6f, 0f), new Vector3(26.4f, 0.38f, 12.2f), matStoneTrim);
        AddPartCube(root.transform, "Cornija_Platibanda_Alas", new Vector3(0f, 11.2f, 0f), new Vector3(26.6f, 0.45f, 12.4f), matStoneTrim);

        // Ameias medievais (merlões) coroando todo o topo das duas alas laterais!
        for (int mx = -12; mx <= 12; mx += 2)
        {
            if (Mathf.Abs(mx) <= 3) continue; // Centro ocupado pela torre
            AddPartCube(root.transform, $"Ameia_Frontal_{mx}", new Vector3(mx * 1.02f, 11.95f,  5.85f), new Vector3(0.95f, 1.05f, 0.45f), matWhite);
            AddPartCube(root.transform, $"Ameia_Posterior_{mx}", new Vector3(mx * 1.02f, 11.95f, -5.85f), new Vector3(0.95f, 1.05f, 0.45f), matWhite);
        }

        // Portão Monumental Central (antiga entrada do Arsenal da Marinha) + Gradil de Ferro Fundido
        for (int side = -1; side <= 1; side += 2)
        {
            float fz = side * 6.02f;
            AddPartCube(root.transform, $"Vao_Portal_{side}", new Vector3(0f, 2.5f, fz), new Vector3(3.4f, 4.8f, 0.18f), matPortalInterior);
            AddPartCylinder(root.transform, $"Arco_Portal_Azul_{side}", new Vector3(0f, 4.9f, fz), new Vector3(3.4f, 0.12f, 1.6f), matBlueWindow).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            AddPartCube(root.transform, $"Grade_Ferro_Portal_{side}", new Vector3(0f, 2.5f, fz + side * 0.06f), new Vector3(3.2f, 4.6f, 0.08f), matDarkIron);
            AddPartCube(root.transform, $"Pilastra_Esq_{side}", new Vector3(-2.3f, 6.2f, fz), new Vector3(0.65f, 12.2f, 0.35f), matStoneTrim);
            AddPartCube(root.transform, $"Pilastra_Dir_{side}", new Vector3( 2.3f, 6.2f, fz), new Vector3(0.65f, 12.2f, 0.35f), matStoneTrim);
        }

        // Janelas estreitas e ogivais em AZUL COLONIAL nas alas Norte e Sul (frente e fundos)
        float[] wingXs = { -10.8f, -8.0f, -5.2f, 5.2f, 8.0f, 10.8f };
        float[] floorYs = { 3.0f, 8.3f };
        foreach (float wx in wingXs)
        {
            foreach (float wy in floorYs)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float wz = side * 5.64f;
                    AddPartCube(root.transform, "Janela_Azul", new Vector3(wx, wy, wz), new Vector3(1.25f, 2.55f, 0.14f), matBlueWindow);
                    AddPartSphere(root.transform, "Ogiva_Azul", new Vector3(wx, wy + 1.28f, wz), new Vector3(1.25f, 0.95f, 0.16f), matBlueWindow);
                    AddPartCube(root.transform, "Peitoril", new Vector3(wx, wy - 1.34f, wz + side * 0.06f), new Vector3(1.48f, 0.16f, 0.24f), matStoneTrim);
                }
            }
        }

        // 2. TORRE CENTRAL QUADRANGULAR (MINARETE TUNISIANO — sobe até 25.2m + cúpula até 29.6m!)
        AddPartCube(root.transform, "Torre_Estagio_1", new Vector3(0f, 15.2f, 0f), new Vector3(7.4f, 6.2f, 7.4f), matWhite);
        AddPartCube(root.transform, "Cornija_Torre_1", new Vector3(0f, 18.3f, 0f), new Vector3(7.9f, 0.42f, 7.9f), matStoneTrim);

        AddPartCube(root.transform, "Torre_Estagio_2_Relogio", new Vector3(0f, 21.4f, 0f), new Vector3(6.6f, 5.8f, 6.6f), matWhite);
        AddPartCube(root.transform, "Cornija_Torre_Topo", new Vector3(0f, 24.4f, 0f), new Vector3(7.2f, 0.45f, 7.2f), matStoneTrim);

        // Ameias pronunciadas nos 4 ângulos superiores da Torre Malakoff (marca registrada do monumento!)
        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddPartCube(root.transform, $"Torreta_Ameia_Canto_{sx}_{sz}",
                    new Vector3(sx * 3.15f, 25.35f, sz * 3.15f), new Vector3(1.15f, 1.55f, 1.15f), matWhite);
            }
            AddPartCube(root.transform, $"Ameia_Meio_Torre_X_{sx}", new Vector3(sx * 1.1f, 25.05f,  3.25f), new Vector3(0.85f, 0.95f, 0.42f), matWhite);
            AddPartCube(root.transform, $"Ameia_Meio_Torre_Z_{sx}", new Vector3(sx * 1.1f, 25.05f, -3.25f), new Vector3(0.85f, 0.95f, 0.42f), matWhite);
        }

        // Janelas ogivais duplas azuis no 1º estágio da torre + Relógio Histórico no 2º estágio!
        for (int face = 0; face < 4; face++)
        {
            Quaternion fRot = Quaternion.Euler(0f, face * 90f, 0f);
            GameObject faceHolder = new GameObject($"Face_Torre_{face}");
            faceHolder.transform.SetParent(root.transform, false);
            faceHolder.transform.localRotation = fRot;

            // Par de frestas ogivais azuis no Estágio 1
            for (int j = -1; j <= 1; j += 2)
            {
                AddPartCube(faceHolder.transform, "Fresta_Ogival_Azul", new Vector3(j * 1.25f, 15.2f, 3.74f), new Vector3(0.95f, 3.1f, 0.12f), matBlueWindow);
                AddPartSphere(faceHolder.transform, "Topo_Ogival", new Vector3(j * 1.25f, 16.75f, 3.74f), new Vector3(0.95f, 0.85f, 0.14f), matBlueWindow);
            }

            // Mostrador circular iluminado do Relógio da Torre Malakoff!
            AddPartCylinder(faceHolder.transform, "Moldura_Relogio", new Vector3(0f, 21.6f, 3.34f), new Vector3(2.35f, 0.10f, 2.35f), matBlueWindow).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            AddPartCylinder(faceHolder.transform, "Mostrador_Relogio", new Vector3(0f, 21.6f, 3.39f), new Vector3(1.95f, 0.10f, 1.95f), matClockFace).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            AddPartCube(faceHolder.transform, "Ponteiro_Hora", new Vector3(0.22f, 21.75f, 3.50f), new Vector3(0.10f, 0.62f, 0.06f), matDarkIron).transform.localRotation = Quaternion.Euler(0f, 0f, -38f);
            AddPartCube(faceHolder.transform, "Ponteiro_Minuto", new Vector3(-0.05f, 21.95f, 3.51f), new Vector3(0.08f, 0.86f, 0.06f), matDarkIron).transform.localRotation = Quaternion.Euler(0f, 0f, 8f);
        }

        // 3. OBSERVATÓRIO ASTRONÔMICO DE D. PEDRO II & CÚPULA METÁLICA GIRATÓRIA NO TOPO
        AddPartCylinder(root.transform, "Tambor_Observatorio", new Vector3(0f, 25.55f, 0f), new Vector3(4.8f, 1.15f, 4.8f), matWhite);
        AddPartCylinder(root.transform, "Anel_Trilho_Giratorio", new Vector3(0f, 26.65f, 0f), new Vector3(5.1f, 0.18f, 5.1f), matDarkIron);
        AddPartSphere(root.transform, "Cupula_Metalica_Astronomica", new Vector3(0f, 26.75f, 0f), new Vector3(4.9f, 4.4f, 4.9f), matDomeMetal);
        AddPartCube(root.transform, "Fenda_Luneta_Meridiana", new Vector3(0f, 27.9f, 1.35f), new Vector3(0.62f, 2.2f, 2.3f), matDarkIron);
        AddPartCylinder(root.transform, "ParaRaios_Pinaculo", new Vector3(0f, 29.4f, 0f), new Vector3(0.10f, 0.85f, 0.10f), matDarkIron);

        // 4. ANFITEATRO AO AR LIVRE NOS FUNDOS DA TORRE MALAKOFF (palco cultural + arquibancada escalonada)
        AddPartCube(root.transform, "Palco_Anfiteatro_Malakoff", new Vector3(0f, 0.35f, -9.2f), new Vector3(12.5f, 0.70f, 4.8f), matAmphiConcrete);
        for (int st = 0; st < 4; st++)
        {
            float rDist = -14.2f - st * 1.45f;
            float stW = 14.0f + st * 2.4f;
            AddPartCube(root.transform, $"Arquibancada_Malakoff_{st + 1}",
                new Vector3(0f, 0.25f + st * 0.38f, rDist), new Vector3(stW, 0.42f, 1.35f), matAmphiConcrete);
        }

        // 5. MURO HISTÓRICO DO PÁTIO AO REDOR DA TORRE MALAKOFF (Alvenaria creme + pilastras com pingadeira + gradil lateral — entrada frontal livre!)
        GameObject wallRoot = new GameObject("Muro_Patio_Torre_Malakoff");
        wallRoot.transform.SetParent(root.transform, false);
        float wallH = 2.45f;
        float halfX = 15.8f;
        float frontZ = 9.8f;
        float backZ = -21.2f;
        float sideLen = frontZ - backZ;
        float midZ = (frontZ + backZ) * 0.5f;

        // Muros laterais (Norte e Sul) + Muro posterior cercando o anfiteatro até Av. Alfredo Lisboa
        AddPartCube(wallRoot.transform, "Muro_Sul_Malakoff", new Vector3(-halfX, wallH * 0.5f, midZ), new Vector3(0.55f, wallH, sideLen), matWhite);
        AddPartCube(wallRoot.transform, "Pingadeira_Muro_Sul", new Vector3(-halfX, wallH + 0.12f, midZ), new Vector3(0.75f, 0.24f, sideLen + 0.2f), matStoneTrim);
        AddPartCube(wallRoot.transform, "Muro_Norte_Malakoff", new Vector3(halfX, wallH * 0.5f, midZ), new Vector3(0.55f, wallH, sideLen), matWhite);
        AddPartCube(wallRoot.transform, "Pingadeira_Muro_Norte", new Vector3(halfX, wallH + 0.12f, midZ), new Vector3(0.75f, 0.24f, sideLen + 0.2f), matStoneTrim);
        AddPartCube(wallRoot.transform, "Muro_Fundos_Malakoff", new Vector3(0f, wallH * 0.5f, backZ), new Vector3(halfX * 2f + 0.6f, wallH, 0.55f), matWhite);
        AddPartCube(wallRoot.transform, "Pingadeira_Muro_Fundos", new Vector3(0f, wallH + 0.12f, backZ), new Vector3(halfX * 2f + 0.8f, 0.24f, 0.75f), matStoneTrim);

        // Trechos frontais laterais + gradil de ferro mantendo o portão central totalmente aberto para a Praça do Arsenal!
        for (int s = -1; s <= 1; s += 2)
        {
            float fx = s * 13.5f;
            AddPartCube(wallRoot.transform, $"Mureta_Frontal_{s}", new Vector3(fx, 0.65f, frontZ), new Vector3(4.6f, 1.30f, 0.50f), matWhite);
            AddPartCube(wallRoot.transform, $"Gradil_Frontal_{s}", new Vector3(fx, 2.05f, frontZ), new Vector3(4.4f, 1.50f, 0.10f), matDarkIron);
            AddPartCube(wallRoot.transform, $"Pilastra_Portal_Muro_{s}", new Vector3(s * 11.1f, 1.65f, frontZ), new Vector3(0.85f, 3.30f, 0.85f), matWhite);
            AddPartCube(wallRoot.transform, $"Capitel_Portal_Muro_{s}", new Vector3(s * 11.1f, 3.42f, frontZ), new Vector3(1.05f, 0.26f, 1.05f), matStoneTrim);
        }
        // Pilastras estruturais ritmadas ao longo dos muros laterais e posterior
        for (int pz = -21; pz <= 10; pz += 6)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddPartCube(wallRoot.transform, $"Pilastra_Muro_Lat_{sx}_{pz}", new Vector3(sx * halfX, 1.42f, pz), new Vector3(0.82f, 2.84f, 0.82f), matWhite);
                AddPartCube(wallRoot.transform, $"Capitel_Muro_Lat_{sx}_{pz}", new Vector3(sx * halfX, 2.94f, pz), new Vector3(0.96f, 0.22f, 0.96f), matStoneTrim);
            }
        }
        for (int px = -12; px <= 12; px += 6)
        {
            AddPartCube(wallRoot.transform, $"Pilastra_Muro_Fundos_{px}", new Vector3(px, 1.42f, backZ), new Vector3(0.82f, 2.84f, 0.82f), matWhite);
            AddPartCube(wallRoot.transform, $"Capitel_Muro_Fundos_{px}", new Vector3(px, 2.94f, backZ), new Vector3(0.96f, 0.22f, 0.96f), matStoneTrim);
        }

        // Colisores sólidos para o monumento + muros do pátio
        var colWallS = root.AddComponent<BoxCollider>(); colWallS.center = new Vector3(-halfX, wallH * 0.5f, midZ); colWallS.size = new Vector3(0.7f, wallH + 0.4f, sideLen);
        var colWallN = root.AddComponent<BoxCollider>(); colWallN.center = new Vector3( halfX, wallH * 0.5f, midZ); colWallN.size = new Vector3(0.7f, wallH + 0.4f, sideLen);
        var colWallB = root.AddComponent<BoxCollider>(); colWallB.center = new Vector3(0f, wallH * 0.5f, backZ); colWallB.size = new Vector3(halfX * 2f + 0.8f, wallH + 0.4f, 0.7f);

        // Colisor sólido fiel para caminhada ao redor e sob o portal
        var colL = root.AddComponent<BoxCollider>();
        colL.center = new Vector3(-7.9f, 5.6f, 0f);
        colL.size = new Vector3(10.0f, 11.2f, 11.6f);
        var colR = root.AddComponent<BoxCollider>();
        colR.center = new Vector3( 7.9f, 5.6f, 0f);
        colR.size = new Vector3(10.0f, 11.2f, 11.6f);
    }

    /// <summary>
    /// Constrói o Museu Paço do Frevo (Antiga Western Telegraph Company, 1906 / Restauro 2014) em escala 1:1:
    /// - Edifício eclético/neoclássico inglês branco-marfim de 4 pavimentos voltado para a Praça do Arsenal,
    ///   com pilastras, janelas em arco iluminadas à noite, mirante envidraçado no 4º andar, estandarte vermelho
    ///   icônico "PAÇO DO FREVO" e instalação aérea de sombrinhas de frevo coloridas na entrada!
    /// </summary>
    private static void BuildPacoDoFrevoBuilding(GameObject bObj, Shader stdShader, List<Material> litMaterials)
    {
        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        Material matIvory = CreateSavedMaterial("Mat_PacoFrevo_FachadaBranca", stdShader, new Color(0.96f, 0.94f, 0.90f), null, 0.22f);
        Material matGranite = CreateSavedMaterial("Mat_PacoFrevo_BaseGranito", stdShader, new Color(0.62f, 0.61f, 0.58f), null, 0.25f);
        Material matTrim = CreateSavedMaterial("Mat_PacoFrevo_CornijaAlva", stdShader, new Color(0.99f, 0.98f, 0.96f), null, 0.26f);
        Material matWindowGlass = CreateSavedMaterial("Mat_PacoFrevo_Janelas", stdShader, new Color(0.18f, 0.24f, 0.32f), null, 0.72f);
        Material matFrevoRed = CreateSavedMaterial("Mat_PacoFrevo_Vermelho", stdShader, new Color(0.88f, 0.09f, 0.14f), null, 0.45f);
        Material matMiranteGlass = CreateSavedMaterial("Mat_PacoFrevo_MiranteVidro", stdShader, new Color(0.32f, 0.52f, 0.66f), null, 0.82f);
        Material matDarkFrame = CreateSavedMaterial("Mat_PacoFrevo_EsquadriaPreta", stdShader, new Color(0.14f, 0.15f, 0.17f), null, 0.60f);

        // Registra janelas do Paço do Frevo para brilhar com luz cultural acolhedora à noite!
        Texture2D whiteMask = Texture2D.whiteTexture;
        matWindowGlass.SetTexture("_EmissionMap", whiteMask);
        matWindowGlass.SetColor("_EmissionColor", Color.black);
        matWindowGlass.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matWindowGlass))
            litMaterials.Add(matWindowGlass);

        // Orienta +Z local apontando para a Praça do Arsenal (Nordeste: (0.361, 0, 0.933))
        GameObject root = new GameObject("Arquitetura_1a1_Museu_Paco_Do_Frevo");
        root.transform.SetParent(bObj.transform, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.LookRotation(new Vector3(0.361f, 0f, 0.933f).normalized, Vector3.up);

        float W = 17.8f;
        float D = 26.8f;
        float H = 22.4f;

        // Embasamento rusticado + Corpo principal de 4 pavimentos
        AddPartCube(root.transform, "Embasamento_Rusticado", new Vector3(0f, 2.4f, 0f), new Vector3(W + 0.4f, 4.8f, D + 0.4f), matGranite);
        AddPartCube(root.transform, "Corpo_Neoclassico_Ingles", new Vector3(0f, 12.6f, 0f), new Vector3(W, 15.6f, D), matIvory);

        // 4º pavimento — Mirante Panorâmico de Vidro voltado para a Praça do Arsenal!
        AddPartCube(root.transform, "Mirante_4o_Andar_Vidro", new Vector3(0f, 21.2f, 0.4f), new Vector3(W - 1.2f, 2.6f, D - 1.6f), matMiranteGlass);
        AddPartCube(root.transform, "Platibanda_Neoclassica_Topo", new Vector3(0f, H + 0.5f, 0f), new Vector3(W + 0.8f, 1.1f, D + 0.8f), matTrim);
        AddPartCube(root.transform, "Frontao_Central_Praca", new Vector3(0f, H + 1.65f, D * 0.5f + 0.15f), new Vector3(7.4f, 1.35f, 0.55f), matTrim);

        // Cornijas entre pavimentos
        float[] cornYs = { 4.85f, 10.2f, 15.5f, 20.1f };
        foreach (float cy in cornYs)
            AddPartCube(root.transform, $"Cornija_Andar_{cy:F0}", new Vector3(0f, cy, 0f), new Vector3(W + 0.65f, 0.34f, D + 0.65f), matTrim);

        // Janelas em arco inglesas na fachada da Praça do Arsenal (+Z) e na fachada da Rua da Guia (-X)
        float[] frontXs = { -6.2f, -3.1f, 0f, 3.1f, 6.2f };
        float[] winFloorYs = { 2.5f, 7.5f, 12.8f, 17.8f };
        foreach (float fx in frontXs)
        {
            AddPartCube(root.transform, "Pilastra_Frontal", new Vector3(fx + 1.55f, 12.4f, D * 0.5f + 0.12f), new Vector3(0.42f, 15.2f, 0.24f), matTrim);
            foreach (float wy in winFloorYs)
            {
                if (wy < 4f && Mathf.Abs(fx) < 1.8f) continue; // Entrada principal no térreo
                AddPartCube(root.transform, "Janela_Frontal", new Vector3(fx, wy, D * 0.5f + 0.08f), new Vector3(1.55f, 3.1f, 0.14f), matWindowGlass);
                AddPartCube(root.transform, "Moldura_Janela", new Vector3(fx, wy + 1.65f, D * 0.5f + 0.16f), new Vector3(1.85f, 0.24f, 0.26f), matTrim);
            }
        }

        for (float sz = -10.5f; sz <= 10.5f; sz += 3.5f)
        {
            foreach (float wy in winFloorYs)
            {
                AddPartCube(root.transform, "Janela_Lateral_Guia", new Vector3(-W * 0.5f - 0.08f, wy, sz), new Vector3(0.14f, 3.0f, 1.50f), matWindowGlass);
            }
        }

        // Marquise de vidro da entrada principal + Estandarte Vertical Vermelho "PAÇO DO FREVO"!
        AddPartCube(root.transform, "Porta_Principal_Vidro", new Vector3(0f, 2.2f, D * 0.5f + 0.10f), new Vector3(3.6f, 4.2f, 0.18f), matMiranteGlass);
        AddPartCube(root.transform, "Marquise_Entrada_AcoVidro", new Vector3(0f, 4.45f, D * 0.5f + 1.45f), new Vector3(5.4f, 0.16f, 2.8f), matDarkFrame);
        AddPartCube(root.transform, "Estandarte_Vermelho_PacoDoFrevo", new Vector3(-W * 0.5f + 1.35f, 13.5f, D * 0.5f + 0.42f), new Vector3(1.85f, 11.5f, 0.18f), matFrevoRed);
        AddPartCube(root.transform, "Detalhe_Branco_Estandarte", new Vector3(-W * 0.5f + 1.35f, 13.5f, D * 0.5f + 0.52f), new Vector3(1.15f, 8.5f, 0.06f), new Material(unlit) { color = Color.white });

        // Teto suspenso colorido de SOMBRINHAS DE FREVO na calçada de entrada do museu!
        Material[] frevoCols = {
            CreateSavedMaterial("Mat_Frevo_Sombrinha_Vermelha", stdShader, new Color(0.95f, 0.12f, 0.14f), null, 0.35f),
            CreateSavedMaterial("Mat_Frevo_Sombrinha_Amarela",  stdShader, new Color(0.98f, 0.82f, 0.08f), null, 0.35f),
            CreateSavedMaterial("Mat_Frevo_Sombrinha_Azul",     stdShader, new Color(0.08f, 0.48f, 0.94f), null, 0.35f),
            CreateSavedMaterial("Mat_Frevo_Sombrinha_Verde",    stdShader, new Color(0.12f, 0.76f, 0.32f), null, 0.35f)
        };
        for (int ux = -2; ux <= 2; ux++)
        {
            for (int uz = 0; uz < 4; uz++)
            {
                Vector3 uPos = new Vector3(ux * 1.45f, 4.15f + ((ux + uz) % 2) * 0.32f, D * 0.5f + 2.2f + uz * 1.45f);
                Material uMat = frevoCols[Mathf.Abs(ux * 3 + uz) % frevoCols.Length];
                GameObject umb = AddPartCylinder(root.transform, $"Sombrinha_Frevo_{ux}_{uz}", uPos, new Vector3(0.92f, 0.10f, 0.92f), uMat);
                umb.transform.localRotation = Quaternion.Euler(Mathf.Sin(ux + uz) * 12f, 0f, Mathf.Cos(ux - uz) * 12f);
                AddPartCylinder(umb.transform, "Cabo_Sombrinha", new Vector3(0f, -2.2f, 0f), new Vector3(0.04f, 2.2f, 0.04f), matDarkFrame);
            }
        }

        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, H * 0.5f, 0f);
        box.size = new Vector3(W, H, D);
    }

    /// <summary>
    /// Constrói toda a Praça do Arsenal (Praça Artur Oscar) 1:1:
    /// - Esplanada aberta em lajotas de concreto sem gradis (resgate fiel do projeto de Roberto Burle Marx, 1934 / 2025)
    /// - Canteiros modernistas de flora nativa (restinga, bromélias, agaves) + espelho d'água + cinturão de palmeiras imperiais e árvores
    /// - Bares, restaurantes e mesas na calçada da Rua da Guia (Mamulengo, Boi Voador, As Galerias) e Venda Bom Jesus
    ///   com expansão noturna (17h–03h), varal de luzes quentes de boteco, palco cultural e Bonecos Gigantes de Olinda!
    /// </summary>
    private static void BuildPracaDoArsenalComplete(Transform parent, Shader stdShader)
    {
        GameObject arsenalRoot = new GameObject("06B_Praca_Do_Arsenal_BurleMarx_Bares_Malakoff_Frevo");
        arsenalRoot.transform.SetParent(parent, false);

        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        // 1. Textura procedural de lajotas modernistas de concreto (Projeto Burle Marx — sem gradis!)
        Texture2D slabTex = CreateBurleMarxConcreteSlabTexture();
        Material matSlabs = CreateSavedMaterial("Mat_PracaArsenal_Lajotas_BurleMarx", stdShader, new Color(0.84f, 0.82f, 0.78f), slabTex, 0.18f);
        matSlabs.mainTextureScale = new Vector2(26f, 32f);

        Material matCurbStone = CreateSavedMaterial("Mat_PracaArsenal_BordaCanteiro", stdShader, new Color(0.70f, 0.68f, 0.64f), null, 0.22f);
        Material matSoil = CreateSavedMaterial("Mat_PracaArsenal_TerraJardim", stdShader, new Color(0.24f, 0.18f, 0.13f), null, 0.08f);
        Material matRestingaGreen = CreateSavedMaterial("Mat_PracaArsenal_FloraRestinga", stdShader, new Color(0.18f, 0.48f, 0.22f), null, 0.18f);
        Material matRestingaLight = CreateSavedMaterial("Mat_PracaArsenal_FolhagemClara", stdShader, new Color(0.32f, 0.62f, 0.24f), null, 0.20f);
        Material matBromeliaRed = CreateSavedMaterial("Mat_PracaArsenal_BromeliaVermelha", stdShader, new Color(0.86f, 0.18f, 0.20f), null, 0.30f);
        Material matBromeliaGold = CreateSavedMaterial("Mat_PracaArsenal_BromeliaAmarela", stdShader, new Color(0.95f, 0.76f, 0.14f), null, 0.30f);
        Material matMirrorWater = CreateSavedMaterial("Mat_PracaArsenal_EspelhoDAgua", stdShader, new Color(0.12f, 0.46f, 0.58f), null, 0.88f, 0.15f);
        Material matPalmTrunk = CreateSavedMaterial("Mat_PracaArsenal_TroncoPalmeira", stdShader, new Color(0.50f, 0.46f, 0.40f), null, 0.12f);
        Material matPalmFrond = CreateSavedMaterial("Mat_PracaArsenal_CopaPalmeira", stdShader, new Color(0.16f, 0.46f, 0.18f), null, 0.22f);
        Material matCastIron = CreateSavedMaterial("Mat_PracaArsenal_FerroColonial", stdShader, new Color(0.13f, 0.15f, 0.16f), null, 0.60f);
        Material matWarmBulb = new Material(unlit) { color = new Color(1.0f, 0.88f, 0.52f) };

        matCurbStone.enableInstancing = true;
        matRestingaGreen.enableInstancing = true;
        matRestingaLight.enableInstancing = true;
        matPalmTrunk.enableInstancing = true;
        matPalmFrond.enableInstancing = true;

        // Polígono exato da Esplanada Livre da Praça do Arsenal (100% dentro do quadrilátero viário Rua da Guia / Barão Rodrigues Mendes / Bom Jesus / Observatório!)
        Vector2[] plazaPoly = new Vector2[]
        {
            new Vector2(  0.5f, 190.5f), // Canto Sudeste (frente Venda Bom Jesus)
            new Vector2(  9.2f, 225.0f), // Borda Leste (Rua do Bom Jesus Norte)
            new Vector2( 11.8f, 263.2f), // Canto Nordeste (em frente à Torre Malakoff!)
            new Vector2(-28.5f, 271.2f), // Canto Noroeste (Rua do Observatório × Rua da Guia)
            new Vector2(-48.2f, 211.5f)  // Canto Sudoeste (em frente ao Museu Paço do Frevo!)
        };

        GameObject esplanadeObj = new GameObject("Esplanada_Aberta_BurleMarx_SemGradis");
        esplanadeObj.transform.SetParent(arsenalRoot.transform, false);
        esplanadeObj.transform.position = new Vector3(0f, 0.02f, 0f);
        Mesh espMesh = BuildExtrudedBuildingMesh(plazaPoly, 0.12f, "Mesh_Esplanada_Praca_Do_Arsenal");
        if (espMesh != null)
        {
            esplanadeObj.AddComponent<MeshFilter>().sharedMesh = espMesh;
            esplanadeObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurbStone, matSlabs };
            esplanadeObj.AddComponent<MeshCollider>().sharedMesh = espMesh;
        }

        // Quadro local alinhado ao eixo geométrico da Praça do Arsenal (centro (-15.5, 233.5), rotação +16.2°)
        GameObject plazaFrame = new GameObject("Jardins_Modernistas_Roberto_Burle_Marx_1934");
        plazaFrame.transform.SetParent(arsenalRoot.transform, false);
        plazaFrame.transform.position = new Vector3(-15.5f, 0.14f, 233.5f);
        plazaFrame.transform.rotation = Quaternion.Euler(0f, 16.2f, 0f);

        // 2. Quatro Grandes Canteiros Modernistas de Burle Marx (com passeios amplos em cruz no meio!)
        (Vector3 center, Vector3 size, bool hasWaterMirror)[] beds = new[]
        {
            (new Vector3(-7.8f, 0f, -11.5f), new Vector3(11.5f, 0.28f, 16.5f), false),
            (new Vector3( 7.8f, 0f, -11.5f), new Vector3(11.5f, 0.28f, 16.5f), true),  // Espelho d'água modernista!
            (new Vector3(-7.8f, 0f,  11.5f), new Vector3(11.5f, 0.28f, 16.5f), false),
            (new Vector3( 7.8f, 0f,  11.5f), new Vector3(11.5f, 0.28f, 16.5f), false)
        };

        for (int bi = 0; bi < beds.Length; bi++)
        {
            var bed = beds[bi];
            GameObject bGo = new GameObject($"Canteiro_BurleMarx_{bi + 1}");
            bGo.transform.SetParent(plazaFrame.transform, false);
            bGo.transform.localPosition = bed.center;

            AddPartCube(bGo.transform, "Borda_Pedra", new Vector3(0f, 0.14f, 0f), bed.size, matCurbStone);

            if (bed.hasWaterMirror)
            {
                AddPartCube(bGo.transform, "Espelho_DAgua_Modernista", new Vector3(0f, 0.29f, 0f), new Vector3(bed.size.x - 0.9f, 0.04f, bed.size.z - 0.9f), matMirrorWater);
                // Ilhotas esculturais de bromélias dentro do espelho d'água (assinatura paisagística de Burle Marx!)
                for (int il = -1; il <= 1; il += 2)
                {
                    AddPartCylinder(bGo.transform, $"Ilhota_Tropical_{il}", new Vector3(il * 2.1f, 0.34f, il * 3.2f), new Vector3(2.4f, 0.12f, 2.4f), matSoil);
                    AddPartSphere(bGo.transform, $"Macico_Restinga_{il}", new Vector3(il * 2.1f, 0.65f, il * 3.2f), new Vector3(2.1f, 0.85f, 2.1f), matRestingaGreen);
                    AddPartSphere(bGo.transform, $"Bromelia_Destaque_{il}", new Vector3(il * 2.1f, 0.98f, il * 3.2f), new Vector3(0.95f, 0.55f, 0.95f), matBromeliaRed);
                }
            }
            else
            {
                AddPartCube(bGo.transform, "Substrato_Terra", new Vector3(0f, 0.29f, 0f), new Vector3(bed.size.x - 0.7f, 0.03f, bed.size.z - 0.7f), matSoil);
                // Massas orgânicas de flora nativa de restinga, agaves e bromélias
                for (int px = -1; px <= 1; px++)
                {
                    for (int pz = -2; pz <= 2; pz++)
                    {
                        float ox = px * 3.1f + ((pz % 2) * 0.6f);
                        float oz = pz * 3.0f;
                        Material fMat = ((px + pz + bi) % 2 == 0) ? matRestingaGreen : matRestingaLight;
                        float rScale = 1.65f + ((Mathf.Abs(px * 3 + pz + bi) % 3) * 0.42f);
                        AddPartSphere(bGo.transform, "Arbusto_Restinga", new Vector3(ox, 0.52f, oz), new Vector3(rScale, 0.78f, rScale * 0.9f), fMat);

                        if ((px + pz + bi) % 3 == 0)
                        {
                            Material flMat = ((px + bi) % 2 == 0) ? matBromeliaRed : matBromeliaGold;
                            AddPartSphere(bGo.transform, "Bromelia_Tropical", new Vector3(ox, 0.86f, oz), new Vector3(0.68f, 0.42f, 0.68f), flMat);
                        }
                    }
                }
            }
        }

        // 3. Cinturão Arborizado (Palmeiras Imperiais Históricas + Oitizeiros Frondosos + Bancos de Concreto + Postes Coloniais)
        Vector3[] palmLocalPositions = new Vector3[]
        {
            new Vector3(-16.5f, 0f, -22.0f), new Vector3(-16.5f, 0f, -8.0f), new Vector3(-16.5f, 0f,  8.0f), new Vector3(-16.5f, 0f, 22.0f),
            new Vector3( 16.5f, 0f, -22.0f), new Vector3( 16.5f, 0f, -8.0f), new Vector3( 16.5f, 0f,  8.0f), new Vector3( 16.5f, 0f, 22.0f),
            new Vector3( -7.5f, 0f, -26.5f), new Vector3(  7.5f, 0f, -26.5f),
            new Vector3( -7.5f, 0f,  26.5f), new Vector3(  7.5f, 0f,  26.5f)
        };

        for (int pi = 0; pi < palmLocalPositions.Length; pi++)
        {
            Vector3 lp = palmLocalPositions[pi];
            GameObject pGo = new GameObject($"Palmeira_Imperial_Arsenal_{pi + 1}");
            pGo.transform.SetParent(plazaFrame.transform, false);
            pGo.transform.localPosition = lp;

            bool isImperialPalm = (pi < 8);
            if (isImperialPalm)
            {
                float h = 11.5f + (pi % 3) * 1.1f;
                AddPartCylinder(pGo.transform, "Estipe_Palmeira", new Vector3(0f, h * 0.5f, 0f), new Vector3(0.48f, h * 0.5f, 0.48f), matPalmTrunk);
                for (int fr = 0; fr < 6; fr++)
                {
                    GameObject frond = AddPartCube(pGo.transform, $"Palma_{fr}", new Vector3(0f, h + 0.25f, 0f), new Vector3(0.65f, 0.14f, 4.8f), matPalmFrond);
                    frond.transform.localRotation = Quaternion.Euler(18f, fr * 60f, 0f);
                }
            }
            else
            {
                AddPartCylinder(pGo.transform, "Tronco_Oitizeiro", new Vector3(0f, 2.3f, 0f), new Vector3(0.52f, 2.3f, 0.52f), matSoil);
                AddPartSphere(pGo.transform, "Copa_Frondosa", new Vector3(0f, 5.6f, 0f), new Vector3(7.6f, 4.8f, 7.2f), matRestingaGreen);
            }
        }

        // Bancos modernistas de concreto e Postes coloniais ao longo da alameda central da praça
        for (int side = -1; side <= 1; side += 2)
        {
            for (int bz = -18; bz <= 18; bz += 12)
            {
                GameObject bench = new GameObject($"Banco_Modernista_Arsenal_{side}_{bz}");
                bench.transform.SetParent(plazaFrame.transform, false);
                bench.transform.localPosition = new Vector3(side * 1.65f, 0f, bz);
                AddPartCube(bench.transform, "Assento", new Vector3(0f, 0.44f, 0f), new Vector3(0.62f, 0.10f, 2.6f), matCurbStone);
                AddPartCube(bench.transform, "Base_1", new Vector3(0f, 0.20f, -0.95f), new Vector3(0.54f, 0.40f, 0.22f), matCurbStone);
                AddPartCube(bench.transform, "Base_2", new Vector3(0f, 0.20f,  0.95f), new Vector3(0.54f, 0.40f, 0.22f), matCurbStone);
            }

            for (int lz = -21; lz <= 21; lz += 14)
            {
                GameObject lamp = new GameObject($"Poste_Colonial_Arsenal_{side}_{lz}");
                lamp.transform.SetParent(plazaFrame.transform, false);
                lamp.transform.localPosition = new Vector3(side * 14.2f, 0f, lz);
                AddPartCylinder(lamp.transform, "Coluna_Ferro", new Vector3(0f, 2.4f, 0f), new Vector3(0.18f, 2.4f, 0.18f), matCastIron);
                AddPartSphere(lamp.transform, "Globo_Colonial_Quente", new Vector3(0f, 4.95f, 0f), new Vector3(0.52f, 0.62f, 0.52f), matWarmBulb);
            }
        }

        // 4. BONECOS GIGANTES DE OLINDA (3.4m!) & PASSISTAS DE FREVO NA ESPLANADA DA PRAÇA DO ARSENAL!
        BuildBonecoGiganteFolk(plazaFrame.transform, "Boneco_Gigante_HomemDaMeiaNoite_3_4m",
            new Vector3(-11.5f, 0f, -23.5f), 145f,
            new Color(0.10f, 0.12f, 0.15f), new Color(0.12f, 0.58f, 0.28f), new Color(0.96f, 0.96f, 0.96f), stdShader);
        BuildBonecoGiganteFolk(plazaFrame.transform, "Boneco_Gigante_DamaDoFrevo_3_4m",
            new Vector3(-8.2f, 0f, -24.2f), 160f,
            new Color(0.92f, 0.16f, 0.24f), new Color(0.98f, 0.80f, 0.10f), new Color(0.14f, 0.46f, 0.92f), stdShader);

        // 5. BARES, BOTECOS E MESAS NA CALÇADA (Rua da Guia: Mamulengo, Boi Voador, As Galerias + Venda Bom Jesus!)
        string chairAssetPath = "Assets/Recife3D/Props/Plastic_Chair.obj";
        Mesh chairMesh = null;
        var allAssets = AssetDatabase.LoadAllAssetsAtPath(chairAssetPath);
        if (allAssets != null)
        {
            foreach (var obj in allAssets)
                if (obj is Mesh m) { chairMesh = m; break; }
        }

        Material matChairRed = CreateSavedMaterial("Mat_Cadeira_Plastico_Vermelha", stdShader, new Color(0.86f, 0.11f, 0.12f), null, 0.62f);
        Material matChairYellow = CreateSavedMaterial("Mat_Cadeira_Plastico_Amarela", stdShader, new Color(0.96f, 0.78f, 0.10f), null, 0.62f);
        Material matChairBlue = CreateSavedMaterial("Mat_Cadeira_Plastico_AzulArsenal", stdShader, new Color(0.14f, 0.46f, 0.86f), null, 0.62f);
        Material matTableWhite = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Branca", stdShader, new Color(0.95f, 0.94f, 0.91f), null, 0.55f);
        Material matTableYellow = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Amarela", stdShader, new Color(0.95f, 0.76f, 0.12f), null, 0.55f);
        Material matTableRed = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Vermelha", stdShader, new Color(0.84f, 0.12f, 0.13f), null, 0.55f);
        Material matUmbRed = CreateSavedMaterial("Mat_GuardaSol_Bar_Vermelho", stdShader, new Color(0.86f, 0.12f, 0.14f), null, 0.25f);
        Material matUmbYellow = CreateSavedMaterial("Mat_GuardaSol_Bar_Amarelo", stdShader, new Color(0.92f, 0.68f, 0.14f), null, 0.25f);
        Material matUmbBlue = CreateSavedMaterial("Mat_GuardaSol_Arsenal_Azul", stdShader, new Color(0.14f, 0.52f, 0.86f), null, 0.25f);
        Material matBeer = CreateSavedMaterial("Mat_Garrafa_Cerveja", stdShader, new Color(0.38f, 0.22f, 0.06f), null, 0.78f);

        Material[] pSkins = {
            CreateSavedMaterial("Mat_Cliente_Pele1", stdShader, new Color(0.84f, 0.66f, 0.52f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Pele2", stdShader, new Color(0.62f, 0.43f, 0.30f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Pele3", stdShader, new Color(0.38f, 0.25f, 0.18f), null, 0.18f)
        };
        Material[] pShirts = {
            CreateSavedMaterial("Mat_Cliente_Camisa1", stdShader, new Color(0.92f, 0.92f, 0.92f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa2", stdShader, new Color(0.16f, 0.52f, 0.88f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa3", stdShader, new Color(0.92f, 0.26f, 0.24f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa4", stdShader, new Color(0.95f, 0.78f, 0.18f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa5", stdShader, new Color(0.18f, 0.68f, 0.44f), null, 0.18f)
        };
        Material matPants = CreateSavedMaterial("Mat_Cliente_Calca", stdShader, new Color(0.16f, 0.22f, 0.34f), null, 0.15f);

        // Eixo da Rua da Guia em frente aos bares Mamulengo & Boi Voador: (-52.5, 216.0) -> (-36.5, 266.0)
        // A pista de rolamento ocupa ±4.5m; posicionamos as mesas em -6.2m (calçada dos casarões) e +6.2m/+8.6m (borda oeste da Praça do Arsenal)!
        Vector3 guiaStart = new Vector3(-52.5f, 0.15f, 216.0f);
        Vector3 guiaEnd = new Vector3(-36.5f, 0.15f, 266.0f);
        Vector3 guiaFwd = (guiaEnd - guiaStart).normalized;
        Vector3 guiaRight = Vector3.Cross(Vector3.up, guiaFwd).normalized; // +guiaRight aponta para Leste (dentro da Praça do Arsenal!)
        float guiaYaw = Mathf.Atan2(guiaFwd.x, guiaFwd.z) * Mathf.Rad2Deg;

        // 5A. Mesas Diurnas & Noturnas permanentes com Guarda-Sóis nas calçadas do Boi Voador, Mamulengo e Venda Bom Jesus!
        GameObject allDayBars = new GameObject("Bares_E_Cafes_Calcada_DiaENoite_Arsenal");
        allDayBars.transform.SetParent(arsenalRoot.transform, false);

        for (int i = 0; i < 9; i++)
        {
            float t = (i + 0.5f) / 9f;
            Vector3 tPos = Vector3.Lerp(guiaStart, guiaEnd, t) - guiaRight * 5.85f; // Calçada Oeste colada aos casarões da Rua da Guia!
            Material cMat = (i % 3 == 0) ? matChairYellow : (i % 3 == 1 ? matChairRed : matChairBlue);
            Material tMat = (i % 2 == 0) ? matTableWhite : matTableYellow;
            Material uMat = (i % 3 == 0) ? matUmbYellow : (i % 3 == 1 ? matUmbRed : matUmbBlue);
            SpawnArsenalBarTableSet(allDayBars.transform, $"Mesa_Calcada_Guia_{i + 1}", tPos, guiaYaw, chairMesh, cMat, tMat, uMat, matCastIron, matBeer, pSkins, pShirts, matPants, true, i + 1);
        }

        // Mesas charmosas de esquina da Venda Bom Jesus (borda Sul da Praça do Arsenal, fora da pista!)
        for (int v = 0; v < 5; v++)
        {
            Vector3 vPos = Vector3.Lerp(new Vector3(-22.0f, 0.15f, 198.5f), new Vector3(-2.5f, 0.15f, 191.0f), v / 4f);
            SpawnArsenalBarTableSet(allDayBars.transform, $"Mesa_VendaBomJesus_{v + 1}", vPos, 20f, chairMesh, matChairYellow, matTableWhite, matUmbRed, matCastIron, matBeer, pSkins, pShirts, matPants, true, v + 20);
        }

        // 5B. Expansão Boêmia Noturna (17:00 às 03:00 AM): lota o calçadão Oeste da Praça do Arsenal em frente ao Mamulengo & Boi Voador!
        GameObject nightArsenalBars = new GameObject("Bares_Noturnos_PracaDoArsenal_17h_03h");
        nightArsenalBars.transform.SetParent(arsenalRoot.transform, false);
        var arsenalSched = arsenalRoot.AddComponent<RecifeRuaDaMoedaSchedule>();
        arsenalSched.nightBarsContainer = nightArsenalBars;

        float[] plazaPromenadeOffsets = { 6.2f, 8.8f }; // 100% sobre a esplanada Oeste da Praça do Arsenal (fora do asfalto da Rua da Guia!)
        int nIdx = 0;
        for (int li = 0; li < plazaPromenadeOffsets.Length; li++)
        {
            for (int i = 0; i < 9; i++)
            {
                nIdx++;
                float t = 0.08f + (i / 8f) * 0.84f;
                Vector3 bPos = Vector3.Lerp(guiaStart, guiaEnd, t) + guiaRight * plazaPromenadeOffsets[li];
                Material cMat = (nIdx % 3 == 0) ? matChairRed : (nIdx % 3 == 1 ? matChairYellow : matChairBlue);
                Material tMat = (nIdx % 3 == 0) ? matTableRed : (nIdx % 3 == 1 ? matTableYellow : matTableWhite);
                SpawnArsenalBarTableSet(nightArsenalBars.transform, $"Bar_Noturno_Mamulengo_{nIdx}", bPos, guiaYaw + (i % 3 - 1) * 8f,
                    chairMesh, cMat, tMat, null, matCastIron, matBeer, pSkins, pShirts, matPants, false, nIdx + 50);
            }
        }

        // Varal de Luzes Quentes Boêmias (Festoon Lights) sobre as mesas noturnas da Praça do Arsenal + Palco Pocket Mamulengo!
        for (int s = 0; s < 8; s++)
        {
            float t0 = s / 8f;
            float t1 = (s + 1) / 8f;
            Vector3 pA = Vector3.Lerp(guiaStart, guiaEnd, t0) + guiaRight * 5.8f + Vector3.up * 3.8f;
            Vector3 pB = Vector3.Lerp(guiaStart, guiaEnd, t1) + guiaRight * 9.0f + Vector3.up * 3.8f;
            for (int b = 0; b < 4; b++)
            {
                Vector3 bulbPos = Vector3.Lerp(pA, pB, (b + 0.5f) / 4f);
                bulbPos.y -= Mathf.Sin(((b + 0.5f) / 4f) * Mathf.PI) * 0.28f;
                AddPartSphere(nightArsenalBars.transform, $"Luz_Varal_Arsenal_{s}_{b}", bulbPos, Vector3.one * 0.16f, matWarmBulb);
            }
        }

        // Pequeno tablado de Roda de Frevo / MPB ao vivo na borda dos bares à noite
        Vector3 stagePos = Vector3.Lerp(guiaStart, guiaEnd, 0.48f) + guiaRight * 11.4f;
        GameObject pocketStage = new GameObject("Tablado_Musica_AoVivo_Mamulengo");
        pocketStage.transform.SetParent(nightArsenalBars.transform, false);
        pocketStage.transform.position = stagePos;
        pocketStage.transform.rotation = Quaternion.Euler(0f, guiaYaw - 90f, 0f);
        AddPartCube(pocketStage.transform, "Tablado_Madeira", new Vector3(0f, 0.18f, 0f), new Vector3(3.8f, 0.36f, 2.8f), matSoil);
        AddPartCube(pocketStage.transform, "Caixa_Som_1", new Vector3(-1.5f, 0.78f, -0.9f), new Vector3(0.48f, 0.85f, 0.42f), matCastIron);
        AddPartCube(pocketStage.transform, "Caixa_Som_2", new Vector3( 1.5f, 0.78f, -0.9f), new Vector3(0.48f, 0.85f, 0.42f), matCastIron);
    }

    private static void SpawnArsenalBarTableSet(
        Transform parent, string name, Vector3 worldPos, float yaw,
        Mesh chairMesh, Material chairMat, Material tableMat, Material umbrellaMat,
        Material poleMat, Material beerMat, Material[] skins, Material[] shirts, Material pantsMat,
        bool withUmbrella, int seed)
    {
        GameObject setGo = new GameObject(name);
        setGo.transform.SetParent(parent, false);
        setGo.transform.position = worldPos;
        setGo.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        AddPartCube(setGo.transform, "Mesa_Tampo", new Vector3(0f, 0.72f, 0f), new Vector3(0.80f, 0.05f, 0.80f), tableMat);
        AddPartCube(setGo.transform, "Pe1", new Vector3(-0.34f, 0.36f, -0.34f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
        AddPartCube(setGo.transform, "Pe2", new Vector3( 0.34f, 0.36f, -0.34f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
        AddPartCube(setGo.transform, "Pe3", new Vector3(-0.34f, 0.36f,  0.34f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
        AddPartCube(setGo.transform, "Pe4", new Vector3( 0.34f, 0.36f,  0.34f), new Vector3(0.05f, 0.72f, 0.05f), tableMat);
        AddPartCylinder(setGo.transform, "Garrafa_1", new Vector3(-0.14f, 0.86f,  0.08f), new Vector3(0.06f, 0.12f, 0.06f), beerMat);
        AddPartCylinder(setGo.transform, "Garrafa_2", new Vector3( 0.12f, 0.86f, -0.10f), new Vector3(0.06f, 0.12f, 0.06f), beerMat);

        if (withUmbrella && umbrellaMat != null)
        {
            AddPartCylinder(setGo.transform, "Haste_GuardaSol", new Vector3(0f, 1.45f, 0f), new Vector3(0.05f, 1.45f, 0.05f), poleMat);
            AddPartCylinder(setGo.transform, "Copa_GuardaSol", new Vector3(0f, 2.55f, 0f), new Vector3(2.15f, 0.14f, 2.15f), umbrellaMat);
        }

        Vector3[] cOff = { new Vector3(0f, 0f, -0.76f), new Vector3(0f, 0f, 0.76f), new Vector3(-0.76f, 0f, 0f), new Vector3(0.76f, 0f, 0f) };
        float[] cYaw = { 0f, 180f, 90f, -90f };
        for (int c = 0; c < 4; c++)
        {
            GameObject ch = new GameObject($"Cadeira_{c + 1}");
            ch.transform.SetParent(setGo.transform, false);
            ch.transform.localPosition = cOff[c];
            ch.transform.localRotation = Quaternion.Euler(0f, cYaw[c], 0f);
            if (chairMesh != null)
            {
                ch.AddComponent<MeshFilter>().sharedMesh = chairMesh;
                ch.AddComponent<MeshRenderer>().sharedMaterial = chairMat;
            }
            else
            {
                AddPartCube(ch.transform, "Assento", new Vector3(0f, 0.44f, 0f), new Vector3(0.46f, 0.05f, 0.46f), chairMat);
            }

            int pHash = seed * 5 + c * 3;
            if (pHash % 5 < 3)
            {
                GameObject pat = new GameObject($"Cliente_Arsenal_{c + 1}");
                pat.transform.SetParent(ch.transform, false);
                Material sk = skins[pHash % skins.Length];
                Material sh = shirts[pHash % shirts.Length];
                AddPartCube(pat.transform, "Tronco", new Vector3(0f, 0.78f, -0.04f), new Vector3(0.38f, 0.48f, 0.22f), sh);
                AddPartSphere(pat.transform, "Cabeca", new Vector3(0f, 1.16f, -0.02f), new Vector3(0.22f, 0.24f, 0.22f), sk);
                AddPartCube(pat.transform, "Coxas", new Vector3(0f, 0.50f, 0.14f), new Vector3(0.34f, 0.14f, 0.42f), pantsMat);
                AddPartCube(pat.transform, "Perna_E", new Vector3(-0.10f, 0.24f, 0.30f), new Vector3(0.12f, 0.44f, 0.12f), pantsMat);
                AddPartCube(pat.transform, "Perna_D", new Vector3( 0.10f, 0.24f, 0.30f), new Vector3(0.12f, 0.44f, 0.12f), pantsMat);
            }
        }
    }

    private static void BuildBonecoGiganteFolk(Transform parent, string name, Vector3 localPos, float yaw, Color suitCol, Color accentCol, Color hatCol, Shader stdShader)
    {
        GameObject bg = new GameObject(name);
        bg.transform.SetParent(parent, false);
        bg.transform.localPosition = localPos;
        bg.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

        Material mSuit = CreateSavedMaterial($"Mat_{name}_Roupa", stdShader, suitCol, null, 0.30f);
        Material mAcc = CreateSavedMaterial($"Mat_{name}_Detalhe", stdShader, accentCol, null, 0.35f);
        Material mHat = CreateSavedMaterial($"Mat_{name}_Chapeu", stdShader, hatCol, null, 0.35f);
        Material mSkin = CreateSavedMaterial("Mat_BonecoGigante_PapelMache", stdShader, new Color(0.84f, 0.62f, 0.44f), null, 0.28f);

        AddPartCylinder(bg.transform, "Saia_Armacao_Base", new Vector3(0f, 0.85f, 0f), new Vector3(0.95f, 0.85f, 0.95f), mSuit);
        AddPartCube(bg.transform, "Torso_Gigante", new Vector3(0f, 2.05f, 0f), new Vector3(1.08f, 1.05f, 0.62f), mAcc);
        AddPartCube(bg.transform, "Braco_Esq_Aberto", new Vector3(-0.82f, 2.15f, 0.15f), new Vector3(0.26f, 0.95f, 0.26f), mAcc).transform.localRotation = Quaternion.Euler(-25f, 0f, 36f);
        AddPartCube(bg.transform, "Braco_Dir_Erguido", new Vector3( 0.82f, 2.35f, 0.15f), new Vector3(0.26f, 0.95f, 0.26f), mAcc).transform.localRotation = Quaternion.Euler(-35f, 0f, -45f);
        AddPartSphere(bg.transform, "Cabeca_PapelMache", new Vector3(0f, 2.88f, 0f), new Vector3(0.68f, 0.76f, 0.68f), mSkin);
        AddPartCylinder(bg.transform, "Aba_Cartola", new Vector3(0f, 3.24f, 0f), new Vector3(0.88f, 0.05f, 0.88f), mHat);
        AddPartCylinder(bg.transform, "Copa_Cartola", new Vector3(0f, 3.48f, 0f), new Vector3(0.56f, 0.24f, 0.56f), mHat);
    }

    // =========================================================================
    // RUA DO BOM JESUS COMPLETA (ANTIGA RUA DOS JUDEUS) — PRÉDIO POR PRÉDIO 1:1
    // + CALÇADAS LESTE/OESTE, TRILHOS DE BONDE, PALMEIRAS IMPERIAIS E FEIRINHA
    // =========================================================================

    private static bool IsPointInsideFlatPoly(Vector2 pt, float[] polyFlatXZ)
    {
        if (polyFlatXZ == null || polyFlatXZ.Length < 6) return false;
        int n = polyFlatXZ.Length / 2;
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = polyFlatXZ[i * 2], zi = polyFlatXZ[i * 2 + 1];
            float xj = polyFlatXZ[j * 2], zj = polyFlatXZ[j * 2 + 1];
            if (((zi > pt.y) != (zj > pt.y)) && (pt.x < (xj - xi) * (pt.y - zi) / ((zj - zi) + 1e-6f) + xi))
                inside = !inside;
        }
        return inside;
    }

    private static bool IsPointInsideLocalPoly(Vector2 pt, Vector2[] poly)
    {
        if (poly == null || poly.Length < 3) return false;
        int n = poly.Length;
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            if (((poly[i].y > pt.y) != (poly[j].y > pt.y)) &&
                (pt.x < (poly[j].x - poly[i].x) * (pt.y - poly[i].y) / ((poly[j].y - poly[i].y) + 1e-6f) + poly[i].x))
                inside = !inside;
        }
        return inside;
    }

    private static bool TryBuildBomJesusCustomBuilding(
        GameObject bObj, BuildingData b, RecifeBuildingMetadata meta, Vector2[] localPoly,
        List<BuildingData> allBuildings, Shader stdShader, Material matRoof, List<Material> litMaterials)
    {
        // Catálogo oficial dos 28 sobrados e edifícios da Rua do Bom Jesus + esquinas Marco Zero / Arsenal!
        // style: 0 = Colonial Clássico, 1 = Eclético Neoclássico c/ Frontão, 2 = Protomodernista 1954/1969, 3 = Sinagoga Kahal Zur Israel, 4 = Embaixada dos Bonecos, 5 = Venda Bom Jesus
        Color c = Color.white;
        int style = 0;
        int pedKind = 0; // 0 = platibanda reta, 1 = frontão triangular, 2 = platibanda barroca arqueada
        string customName = null;
        float hOverride = 0f;

        switch (b.osm_id)
        {
            // LADO ÍMPAR / OESTE (Q156) — da Av. Rio Branco até a Praça do Arsenal
            case 371960052: customName = "Galeria Ranulpho (Casarão Neoclássico 1871 — Esq. Av. Rio Branco)"; c = new Color(0.93f, 0.89f, 0.78f); style = 1; pedKind = 1; break; // nº 125
            case 371960099: customName = "Sobrado Colonial Terracota — Rua do Bom Jesus, 137";               c = new Color(0.84f, 0.37f, 0.30f); style = 0; pedKind = 2; break; // nº 137
            case 371960180: customName = "Sobrado Colonial Verde-Esmeralda — Rua do Bom Jesus, 143";         c = new Color(0.15f, 0.54f, 0.44f); style = 0; pedKind = 0; break; // nº 143
            case 371960089: customName = "Centro Cultural Marta Almeida — Rua do Bom Jesus, 141/149";        c = new Color(0.94f, 0.78f, 0.24f); style = 1; pedKind = 1; break; // nº 141
            case 371960101: customName = "Sobrado Colonial Rosa Antigo — Rua do Bom Jesus, 163";             c = new Color(0.86f, 0.47f, 0.50f); style = 0; pedKind = 2; break; // nº 163
            case 371960160: customName = "Sobrado Eclético Azul-Real — Rua do Bom Jesus, 171";               c = new Color(0.18f, 0.42f, 0.70f); style = 1; pedKind = 1; break; // nº 171
            case 371960024: customName = "Embaixada de Pernambuco — Bonecos Gigantes & Cafeteria Bom Jesus (nº 183)"; c = new Color(0.88f, 0.38f, 0.20f); style = 4; pedKind = 2; break; // nº 183
            case 371959975: customName = "Sobrado Histórico Verde-Jade — Rua do Bom Jesus, 191";             c = new Color(0.18f, 0.56f, 0.40f); style = 0; pedKind = 2; break; // nº 191
            case 371960147: customName = "Centro Cultural Judaico / Anexo Kahal Zur Israel — nº 203";         c = new Color(0.87f, 0.65f, 0.42f); style = 3; pedKind = 0; break; // nº 203
            case 371960112: customName = "Sinagoga Kahal Zur Israel (Primeira Sinagoga das Américas — Séc. XVII)"; c = new Color(0.83f, 0.52f, 0.35f); style = 3; pedKind = 1; break; // nº 197/207
            case 371960061: customName = "Sobrado Colonial Amarelo-Mostarda — Rua do Bom Jesus, 215";        c = new Color(0.86f, 0.64f, 0.22f); style = 1; pedKind = 0; break; // nº 215
            case 371959986: customName = "Casarão Esquina Praça do Arsenal — Rua do Bom Jesus, 227";         c = new Color(0.93f, 0.75f, 0.32f); style = 1; pedKind = 1; break; // nº 227
            case 371960173: customName = "Venda Bom Jesus — Bistrô & Bar Histórico (Praça do Arsenal, 59)";   c = new Color(0.94f, 0.76f, 0.34f); style = 5; pedKind = 2; break; // nº 59
            case 371959996: customName = "Venda Bom Jesus — Terraço Esquina Praça do Arsenal, 59";          c = new Color(0.45f, 0.72f, 0.48f); style = 5; pedKind = 0; break; // nº 59 N

            // LADO PAR / LESTE (Q160) — da Caixa Cultural até a Praça do Arsenal
            case 371960114: customName = "Sobrado Histórico Rosado — Rua do Bom Jesus, 152 (Anexo Caixa)";   c = new Color(0.87f, 0.48f, 0.46f); style = 0; pedKind = 2; break; // nº 152
            case 371960059: customName = "Sobrado Colonial Azul-Celeste — Rua do Bom Jesus, 160";            c = new Color(0.24f, 0.52f, 0.76f); style = 0; pedKind = 1; break; // nº 160
            case 371960080: customName = "Sobrado Histórico Verde-Musgo — Rua do Bom Jesus, 164";            c = new Color(0.18f, 0.50f, 0.34f); style = 0; pedKind = 0; break; // nº 164
            case 371960039: customName = "Edifício Bom Jesus (1954, 5 Pavimentos Protomodernista — nº 172)";  c = new Color(0.92f, 0.89f, 0.80f); style = 2; pedKind = 0; break; // nº 172
            case 371960118: customName = "Sobrado Ocre-Dourado — Rua do Bom Jesus, 180";                    c = new Color(0.88f, 0.66f, 0.28f); style = 1; pedKind = 1; break; // nº 180
            case 371959969: customName = "Sobrado Institucional Rua do Bom Jesus, 188 (1947)";               c = new Color(0.94f, 0.83f, 0.48f); style = 1; pedKind = 1; break; // nº 188
            case 371960022: customName = "Sobrado Eclético Coral-Rosa — Rua do Bom Jesus, 194";              c = new Color(0.86f, 0.42f, 0.44f); style = 0; pedKind = 2; break; // nº 194
            case 371960098: customName = "Sindicato dos Serviços Portuários de PE — Rua do Bom Jesus, 200";   c = new Color(0.22f, 0.50f, 0.64f); style = 2; pedKind = 0; break; // nº 200
            case 371960095: customName = "Sobrado Colonial Verde-Menta — Rua do Bom Jesus, 206";            c = new Color(0.36f, 0.68f, 0.48f); style = 0; pedKind = 2; break; // nº 206
            case 371960125: customName = "Sobrado Histórico Areia-Dourada — Rua do Bom Jesus, 212";         c = new Color(0.90f, 0.78f, 0.46f); style = 0; pedKind = 0; break; // nº 212
            case 371960183: customName = "Sobrado Colonial Vermelho-Tijolo — Rua do Bom Jesus, 220";        c = new Color(0.76f, 0.28f, 0.22f); style = 0; pedKind = 1; break; // nº 220
            case 371960021: customName = "Casarão Âmbar-Dourado — Rua do Bom Jesus, 226";                   c = new Color(0.89f, 0.56f, 0.22f); style = 1; pedKind = 2; break; // nº 226
            case 371960136: customName = "Edifício dos Despachantes Aduaneiros do Recife (1969 — Arsenal 35)"; c = new Color(0.84f, 0.86f, 0.89f); style = 2; pedKind = 0; break; // Arsenal 35

            // OS OUTROS 2 PRÉDIOS DO MARCO ZERO + TODOS OS EDIFÍCIOS DA AVENIDA RIO BRANCO (Belle Époque Haussmann + Modernistas)!
            case 371960108: customName = "Edifício Maurício de Nassau / Sul América (1978, 34m — Esq. Marco Zero)"; c = new Color(0.92f, 0.91f, 0.87f); style = 6; pedKind = 0; break; // Curvo Modernista!
            case 614307627: customName = "Palácio Bancário Av. Rio Branco, 23 (Antigo Santander Cultural — Cúpula 27.6m)"; c = new Color(0.91f, 0.85f, 0.67f); style = 7; pedKind = 1; break; // Cunha Marco Zero!
            case 368198365: customName = "Palacete Haussmann Av. Marquês de Olinda, 58 (Conjunto Central Marco Zero)"; c = new Color(0.93f, 0.87f, 0.70f); style = 1; pedKind = 1; break;
            case 371960051: customName = "Antiga Livraria Universal / Palacete Av. Rio Branco, 50";                   c = new Color(0.93f, 0.88f, 0.76f); style = 1; pedKind = 1; break;
            case 371959987: customName = "Sobrado Eclético Pastel Av. Rio Branco, 58";                              c = new Color(0.87f, 0.56f, 0.48f); style = 1; pedKind = 2; break;
            case 371960074: customName = "Palacete Eclético Av. Rio Branco, 66";                                     c = new Color(0.94f, 0.89f, 0.79f); style = 1; pedKind = 1; break;
            case 371960116: customName = "Edifício Comercial Av. Rio Branco, 76";                                    c = new Color(0.91f, 0.81f, 0.54f); style = 1; pedKind = 0; break;
            case 371960144: customName = "Sobrado Histórico Av. Barbosa Lima, 91 (Esq. Rio Branco)";                 c = new Color(0.88f, 0.84f, 0.74f); style = 1; pedKind = 2; break;
            case 371960174: customName = "Palacete Esquina Av. Rio Branco, 104 (Esq. Rua da Guia / Barbosa Lima)";   c = new Color(0.92f, 0.84f, 0.62f); style = 1; pedKind = 1; break;
            case 368198366: customName = "Conjunto Empresarial Dona Maria César (1962 — Blocos A–E)";                c = new Color(0.88f, 0.89f, 0.87f); style = 2; pedKind = 0; break;
            case 371960033: customName = "Edifício Eclético Av. Rio Branco, 126";                                    c = new Color(0.83f, 0.86f, 0.88f); style = 1; pedKind = 0; break;
            case 371960041: customName = "Edifício Comercial Av. Rio Branco, 139";                                   c = new Color(0.89f, 0.85f, 0.76f); style = 1; pedKind = 2; break;
            case 371960007: customName = "Sobrado Histórico Av. Rio Branco, 162 (Esq. Rua do Apolo)";                c = new Color(0.90f, 0.83f, 0.70f); style = 1; pedKind = 1; break;
            case 371960088: customName = "Armazém Rio Branco — Polo Criativo (Rua Álvares Cabral)";                  c = new Color(0.87f, 0.80f, 0.68f); style = 0; pedKind = 0; break;
            case 371960155: customName = "Edifício Bancário / Comercial Av. Rio Branco, 155";                        c = new Color(0.92f, 0.87f, 0.76f); style = 1; pedKind = 1; break;
            case 371959994: customName = "Museu de Artes Afro-Brasil Rolando Toro / Bodega de Véio (Mariz e Barros)"; c = new Color(0.22f, 0.48f, 0.66f); style = 0; pedKind = 2; break;
            case 371960184: customName = "Sobrado Eclético Rua Mariz e Barros, 311 (Esq. Rio Branco)";               c = new Color(0.91f, 0.85f, 0.74f); style = 1; pedKind = 0; break;
            case 371959992: customName = "Agência Histórica Santander / Antigo Banco (Av. Rio Branco, 222)";         c = new Color(0.89f, 0.78f, 0.58f); style = 1; pedKind = 1; break;
            case 371960188: customName = "Anexo Bancário Av. Rio Branco, s/n";                                       c = new Color(0.87f, 0.79f, 0.62f); style = 1; pedKind = 0; break;
            case 371960069: customName = "Sobrado Institucional Rua Madre de Deus, 300";                             c = new Color(0.88f, 0.80f, 0.64f); style = 1; pedKind = 0; break;
            case 371960168: customName = "Edifício Modernista Av. Rio Branco, 243 / 261 (Esq. Cais do Apolo)";       c = new Color(0.90f, 0.88f, 0.82f); style = 6; pedKind = 0; break;
            case 371960073: customName = "Palacete Eclético Av. Marquês de Olinda, 35";                              c = new Color(0.92f, 0.84f, 0.64f); style = 1; pedKind = 1; break;
            case 371959977: customName = "Sobrado Eclético Av. Marquês de Olinda, 85 (Tombado IPHAN)";               c = new Color(0.88f, 0.81f, 0.68f); style = 1; pedKind = 1; break;
            case 371794217: customName = "Edifício Histórico Cais da Alfândega, 130 (Anexo Madre de Deus)";          c = new Color(0.90f, 0.80f, 0.56f); style = 0; pedKind = 1; break;

            // RUA DA GUIA COMPLETA (Q155, Q150, Q130 — da Av. Rio Branco à Praça do Arsenal / Rua do Apolo):
            case 371960097: customName = "Sobrado Colonial Verde-Musgo — Rua da Guia, 88";                           c = new Color(0.24f, 0.58f, 0.42f); style = 0; pedKind = 2; break;
            case 371960001: customName = "Motto by Hilton / Ed. Erwin Luciano Friedheim (Esq. Rua da Guia)";        c = new Color(0.92f, 0.78f, 0.36f); style = 1; pedKind = 1; break;
            case 371960076: customName = "Térreo Comercial Histórico — Rua da Guia, s/n";                            c = new Color(0.91f, 0.76f, 0.40f); style = 5; pedKind = 0; break;
            case 371960148: customName = "Edifício Modernista Rua Domingos José Martins, 95 (Frente Rua da Guia)";   c = new Color(0.86f, 0.88f, 0.90f); style = 2; pedKind = 0; break;
            case 371960042: customName = "Sobrado Histórico Rua Domingos José Martins, 95 (Esquina Arsenal)";        c = new Color(0.92f, 0.86f, 0.72f); style = 0; pedKind = 1; break;
            case 371960002: customName = "Boi Voador Restaurante & Bar — Rua da Guia, 89";                           c = new Color(0.22f, 0.48f, 0.74f); style = 5; pedKind = 0; break;
            case 371960150: customName = "Casa Histórica Esq. Rua do Apolo, 93 / Rua da Guia";                      c = new Color(0.86f, 0.48f, 0.36f); style = 5; pedKind = 0; break;
            case 371960139: customName = "Sobrado Histórico Rua do Apolo, 90";                                        c = new Color(0.92f, 0.84f, 0.66f); style = 0; pedKind = 1; break;
            case 371960003: customName = "Sobrado Histórico Rua do Apolo, 94";                                        c = new Color(0.26f, 0.56f, 0.46f); style = 0; pedKind = 2; break;
            case 371960151: customName = "Sobrado Histórico Esquina — Rua da Guia / Rua do Apolo";                   c = new Color(0.82f, 0.38f, 0.34f); style = 0; pedKind = 2; break;
            case 371960015: customName = "Sobrado Colonial Azul-Royal — Rua da Guia, 107";                           c = new Color(0.20f, 0.46f, 0.74f); style = 1; pedKind = 1; break;
            case 371960093: customName = "Guia Restaurant & Café — Rua da Guia, 111";                                c = new Color(0.20f, 0.58f, 0.48f); style = 5; pedKind = 0; break;
            case 371960130: customName = "Sobrado Colonial Turquesa — Rua da Guia, 115";                             c = new Color(0.22f, 0.60f, 0.50f); style = 0; pedKind = 2; break;
            case 371960122: customName = "Sobrado Colonial Verde-Água — Rua da Guia, 121";                           c = new Color(0.24f, 0.58f, 0.46f); style = 0; pedKind = 0; break;
            case 371960166: customName = "Sobrado Colonial Verde-Folha — Rua da Guia, 127";                          c = new Color(0.32f, 0.62f, 0.38f); style = 1; pedKind = 1; break;
            case 605743410: customName = "Sobrado Colonial Azul-Cobalto — Rua da Guia, 135";                         c = new Color(0.24f, 0.50f, 0.76f); style = 0; pedKind = 2; break;
            case 371960164: customName = "Barracão da Guia — Cultura & Gastronomia (Rua da Guia, 141)";              c = new Color(0.20f, 0.58f, 0.50f); style = 5; pedKind = 1; break;
            case 371959981: customName = "Sobrado Colonial Terracota — Rua da Guia, 155";                            c = new Color(0.78f, 0.34f, 0.30f); style = 0; pedKind = 2; break;
            case 371960185: customName = "Sobrado Eclético Verde-Jade — Rua da Guia, 163";                           c = new Color(0.28f, 0.60f, 0.42f); style = 1; pedKind = 1; break;
            case 371960159: customName = "Arsenal do Sabor — Bistrô & Bar (Rua da Guia, 165)";                       c = new Color(0.88f, 0.46f, 0.44f); style = 5; pedKind = 2; break;
            case 371960068: customName = "Lanchonete Gelattus — Rua da Guia, 171";                                   c = new Color(0.94f, 0.75f, 0.32f); style = 5; pedKind = 1; break;
            case 371960035: customName = "Anexo Gelattus — Rua da Guia, 175";                                        c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 0; break;
            case 371959974: customName = "Sobrado Colonial Vermelho-Tijolo — Rua da Guia, 179";                      c = new Color(0.78f, 0.32f, 0.28f); style = 0; pedKind = 2; break;
            case 371959979: customName = "Sobrado Histórico Bordô — Rua da Guia, 183";                               c = new Color(0.74f, 0.30f, 0.28f); style = 1; pedKind = 1; break;
            case 371961567: customName = "As Galerias — Bar & Esquina Praça do Arsenal (Rua da Guia, 207)";          c = new Color(0.88f, 0.46f, 0.42f); style = 5; pedKind = 2; break;
            case 371961596: customName = "Sobrado Ocre-Dourado — Rua da Guia, 197";                                  c = new Color(0.92f, 0.74f, 0.34f); style = 1; pedKind = 1; break;
            case 371961540: customName = "As Galerias (Desde 1928, Tradicional Maltado — Rua da Guia, 201)";         c = new Color(0.22f, 0.50f, 0.76f); style = 5; pedKind = 1; break;
            case 371961515: customName = "Sobrado Colonial Verde-Esmeralda — Rua da Guia, 207";                      c = new Color(0.32f, 0.64f, 0.42f); style = 0; pedKind = 2; break;
            case 371961494: customName = "Sobrado Histórico Rosa-Coral — Rua da Guia, 211";                          c = new Color(0.86f, 0.46f, 0.44f); style = 0; pedKind = 0; break;
            case 371961569: customName = "Sobrado Eclético Azul-Celeste — Rua da Guia, 217";                         c = new Color(0.24f, 0.52f, 0.76f); style = 1; pedKind = 1; break;
            case 605743406: customName = "Sobrado Colonial Azul-Petróleo — Rua da Guia, 227";                        c = new Color(0.22f, 0.46f, 0.68f); style = 0; pedKind = 2; break;
            case 371961619: customName = "Casarão Marfim Norte — Rua da Guia, 231";                                  c = new Color(0.91f, 0.85f, 0.70f); style = 1; pedKind = 1; break;

            // AVENIDA MARQUÊS DE OLINDA COMPLETA (da Cunha do Marco Zero até a Ponte Maurício de Nassau — Q225, Q235, Q215, Q220, Q240, Q230):
            case 371960032: customName = "Sobrado Eclético Esq. Vigário Tenório — Av. Marquês de Olinda";            c = new Color(0.92f, 0.76f, 0.38f); style = 1; pedKind = 1; break;
            case 371960019: customName = "Edifício Garagem Av. Marquês de Olinda, 55";                               c = new Color(0.85f, 0.48f, 0.44f); style = 2; pedKind = 0; break;
            case 371960141: customName = "Palacete Eclético Av. Marquês de Olinda, 67";                              c = new Color(0.91f, 0.85f, 0.71f); style = 1; pedKind = 2; break;
            case 371960169: customName = "Sobrado Eclético Av. Marquês de Olinda, 105 (Tombado IPHAN)";              c = new Color(0.89f, 0.58f, 0.30f); style = 1; pedKind = 1; break;
            case 371960177: customName = "Espaço Cultural Entrelaços — Av. Marquês de Olinda, 111";                  c = new Color(0.86f, 0.48f, 0.42f); style = 1; pedKind = 2; break;
            case 371959990: customName = "Palacete Neoclássico Av. Marquês de Olinda, 117";                          c = new Color(0.93f, 0.76f, 0.38f); style = 1; pedKind = 1; break;
            case 371960054: customName = "Edifício Comercial Av. Marquês de Olinda, 125";                            c = new Color(0.89f, 0.58f, 0.34f); style = 1; pedKind = 0; break;
            case 371971779: customName = "Edifício Citibank / Condomínio Citi Empresarial (Av. Marquês de Olinda, 126)"; c = new Color(0.86f, 0.87f, 0.89f); style = 2; pedKind = 0; break;
            case 371960145: customName = "Palacete Eclético Verde-Sálvia — Av. Marquês de Olinda, 133";              c = new Color(0.46f, 0.68f, 0.48f); style = 1; pedKind = 1; break;
            case 371971778: customName = "Agência Histórica Bradesco / Antigo Banco Nacional Ultramarino (nº 136)";   c = new Color(0.88f, 0.54f, 0.46f); style = 1; pedKind = 1; break;
            case 371960030: customName = "Palacete Clássico Marfim — Av. Marquês de Olinda, 143";                    c = new Color(0.92f, 0.86f, 0.72f); style = 1; pedKind = 2; break;
            case 371960046: customName = "Sobrado Histórico Av. Marquês de Olinda, 151 (Tombado IPHAN)";             c = new Color(0.28f, 0.54f, 0.76f); style = 1; pedKind = 1; break;
            case 371971777: customName = "Edifício Eclético Terracota — Av. Marquês de Olinda, 142";                 c = new Color(0.80f, 0.38f, 0.34f); style = 1; pedKind = 2; break;
            case 371971776: customName = "Sobrado Histórico Av. Marquês de Olinda, 150 (Tombado IPHAN)";             c = new Color(0.92f, 0.76f, 0.38f); style = 1; pedKind = 1; break;
            case 371960027: customName = "Edifício Eclético Av. Marquês de Olinda, 175 (Tombado IPHAN)";             c = new Color(0.90f, 0.60f, 0.34f); style = 1; pedKind = 1; break;
            case 371960062: customName = "Antigo Hotel / Café Libéral 1817 (Av. Marquês de Olinda, 174 — Tombado)";   c = new Color(0.80f, 0.36f, 0.34f); style = 5; pedKind = 1; break;
            case 605743414: customName = "Edifício Alva — Av. Marquês de Olinda, 191 (6 Pavimentos)";                c = new Color(0.88f, 0.76f, 0.68f); style = 2; pedKind = 0; break;
            case 371959983: customName = "Sobrado Eclético Azul-Aço — Av. Marquês de Olinda, 182";                   c = new Color(0.30f, 0.54f, 0.74f); style = 1; pedKind = 2; break;
            case 371959989: customName = "Edifício Álvaro Silva Oliveira — Av. Marquês de Olinda, 199";              c = new Color(0.44f, 0.68f, 0.48f); style = 1; pedKind = 1; break;
            case 371960171: customName = "Edifício Bancário Francisco Amorim (Av. Marquês de Olinda, 200 — Tombado)"; c = new Color(0.90f, 0.72f, 0.42f); style = 1; pedKind = 1; break;
            case 371960049: customName = "Edifício Caixa Econômica Federal — Av. Marquês de Olinda, 207";            c = new Color(0.32f, 0.62f, 0.54f); style = 2; pedKind = 0; break;
            case 371960044: customName = "Sobrado Histórico Ocre — Av. Marquês de Olinda, 214";                      c = new Color(0.92f, 0.76f, 0.38f); style = 0; pedKind = 2; break;
            case 371960110: customName = "Edifício Eclético Âmbar — Av. Marquês de Olinda, 215";                     c = new Color(0.88f, 0.58f, 0.32f); style = 1; pedKind = 1; break;
            case 371960071: customName = "Sobrado Comercial Terracota — Av. Marquês de Olinda, 222";                 c = new Color(0.88f, 0.54f, 0.32f); style = 0; pedKind = 0; break;
            case 371960066: customName = "Palacete Institucional Av. Marquês de Olinda, 262 (Tombado IPHAN)";        c = new Color(0.92f, 0.87f, 0.74f); style = 1; pedKind = 1; break;
            case 371960025: customName = "Edifício Histórico Esq. Álvares Cabral / Av. Marquês de Olinda";          c = new Color(0.89f, 0.85f, 0.74f); style = 1; pedKind = 0; break;
            case 371960181: customName = "Empresarial Manuel dos Santos Moura — Av. Marquês de Olinda, 290 (1982)";  c = new Color(0.90f, 0.84f, 0.68f); style = 2; pedKind = 0; break;
            case 371960178: customName = "Edifício Comercial Av. Marquês de Olinda, 296";                            c = new Color(0.89f, 0.62f, 0.36f); style = 1; pedKind = 1; break;
            case 371960162: customName = "Empresarial Manuel dos Santos Moura (Bloco Ponte Nassau — nº 290/302)";    c = new Color(0.84f, 0.52f, 0.44f); style = 2; pedKind = 0; break;

            // RUA DA MOEDA COMPLETA (Q285, Q280, Q275 Lado Norte + Q300, Q295, Q290 Lado Sul — mantendo estátua, bolinhas, mesas e cadeiras intactos!):
            case 371951540: customName = "Sobrado Histórico Turquesa — Rua da Moeda, 170";                           c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 2; break;
            case 371951524: customName = "Sobrado Colonial Azul-Royal — Rua da Moeda, 162";                         c = new Color(0.26f, 0.52f, 0.78f); style = 1; pedKind = 1; break;
            case 371951512: customName = "Casarão Âmbar / Torres — Rua da Moeda, 156";                              c = new Color(0.89f, 0.58f, 0.30f); style = 0; pedKind = 2; break;
            case 371951514: customName = "Sobrado Eclético Azul-Marinho — Rua da Moeda, s/n";                       c = new Color(0.28f, 0.54f, 0.78f); style = 1; pedKind = 0; break;
            case 371951522: customName = "Galeria Arte Plural — Rua da Moeda, 140";                                 c = new Color(0.92f, 0.74f, 0.36f); style = 1; pedKind = 1; break;
            case 371951510: customName = "Antiga Casa da Moeda (Bar & Espaço Cultural — Rua da Moeda, 150)";        c = new Color(0.86f, 0.48f, 0.44f); style = 5; pedKind = 2; break;
            case 371951523: customName = "Sobrado Sushi Digital / Tech & Gastronomia — Rua da Moeda, 122";          c = new Color(0.36f, 0.64f, 0.46f); style = 1; pedKind = 1; break;
            case 371951506: customName = "Sobrado Verde-Água Esq. Mariz e Barros — Rua da Moeda, 114";               c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 0; break;
            case 371951516: customName = "Sobrado Colonial Coral — Rua Tomazina / Esq. Madre de Deus";              c = new Color(0.85f, 0.48f, 0.44f); style = 0; pedKind = 1; break;
            case 371951536: customName = "Sobrado Verde-Turquesa — Rua Madre de Deus, 268";                         c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 2; break;
            case 371951517: customName = "Sobrado Colonial Verde — Rua Tomazina, 129";                              c = new Color(0.38f, 0.66f, 0.46f); style = 0; pedKind = 0; break;
            case 371951537: customName = "Sobrado Terracota — Rua Tomazina, 121";                                   c = new Color(0.78f, 0.36f, 0.32f); style = 0; pedKind = 2; break;
            case 371951515: customName = "Casa Térrea Amarela — Rua Tomazina, 113";                                 c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 0; break;
            case 371951526: customName = "Sobrado Colonial Verde-Musgo — Rua Tomazina, s/n";                        c = new Color(0.38f, 0.66f, 0.46f); style = 0; pedKind = 1; break;
            case 371951535: customName = "Casarão Ocre Esq. Rua Mariz e Barros, 161";                               c = new Color(0.92f, 0.76f, 0.38f); style = 1; pedKind = 1; break;
            case 371952010: customName = "Just Kone — Esq. Rua Mariz e Barros, 158 / Rua da Moeda";                 c = new Color(0.86f, 0.48f, 0.44f); style = 5; pedKind = 1; break;
            case 371952012: customName = "Bar & Bistrô Just Kone — Rua da Moeda, 88";                               c = new Color(0.38f, 0.66f, 0.46f); style = 5; pedKind = 2; break;
            case 371952013: customName = "Sobrado Just Kone — Rua Tomazina, 57";                                    c = new Color(0.86f, 0.48f, 0.44f); style = 0; pedKind = 0; break;
            case 371952009: customName = "Edifício São Gabriel (1953) — Rua da Assembleia, 67 / Rua da Moeda";       c = new Color(0.24f, 0.62f, 0.52f); style = 2; pedKind = 0; break;
            case 371790942: customName = "Casarão Laranja-Ocre — Rua da Moeda, 50";                                 c = new Color(0.89f, 0.58f, 0.30f); style = 1; pedKind = 1; break;
            case 371951525: customName = "Sobrado Histórico Verde — Lado Sul Rua da Moeda / Tuyuty";                c = new Color(0.38f, 0.66f, 0.46f); style = 0; pedKind = 2; break;
            case 371951511: customName = "Sobrado Colonial Salmão — Lado Sul Rua da Moeda / Tuyuty";                c = new Color(0.86f, 0.48f, 0.44f); style = 0; pedKind = 1; break;
            case 371951538: customName = "Sobrado Laranja-Âmbar — Lado Sul Rua da Moeda / Tuyuty";                  c = new Color(0.88f, 0.56f, 0.30f); style = 1; pedKind = 0; break;
            case 371951521: customName = "Sobrado Clássico Creme — Lado Sul Rua da Moeda / Tuyuty";                 c = new Color(0.91f, 0.85f, 0.71f); style = 1; pedKind = 1; break;
            case 371951531: customName = "Sobrado Histórico Damasco — Lado Sul Rua da Moeda / Tuyuty";              c = new Color(0.88f, 0.58f, 0.32f); style = 0; pedKind = 2; break;
            case 371951527: customName = "Yalu Bar (Esquina Chico Science — Rua Mariz e Barros, 121 / Moeda)";       c = new Color(0.92f, 0.74f, 0.36f); style = 5; pedKind = 1; break;
            case 371951518: customName = "Soparia & Bar Esquina — Travessa Tuyuty / Rua da Moeda";                  c = new Color(0.24f, 0.62f, 0.52f); style = 5; pedKind = 2; break;
            case 371951533: customName = "Sobrado Colonial Terracota — Travessa Tuyuty / Rua da Moeda";             c = new Color(0.78f, 0.36f, 0.32f); style = 0; pedKind = 0; break;
            case 371945583: customName = "Bar Lampião e Maria Bonita — Rua da Moeda, 93";                           c = new Color(0.78f, 0.34f, 0.32f); style = 5; pedKind = 2; break;
            case 371945584: customName = "Brotfabrik & Bares — Rua da Moeda, 87";                                   c = new Color(0.92f, 0.74f, 0.36f); style = 5; pedKind = 1; break;
            case 371945587: customName = "Brotfabrik Anexo — Rua da Moeda, 71";                                     c = new Color(0.78f, 0.36f, 0.32f); style = 5; pedKind = 0; break;
            case 371945582: customName = "Mangue Oranje Hostel & Bar — Rua da Moeda, 63";                           c = new Color(0.78f, 0.34f, 0.32f); style = 5; pedKind = 2; break;
            case 371945588: customName = "Sobrado Colonial Verde — Rua Mariz e Barros, 104 / Fundo Moeda";          c = new Color(0.38f, 0.66f, 0.46f); style = 0; pedKind = 0; break;
            case 371945586: customName = "Sobrado Coral — Rua dos Arrecifes, 54 / Fundo Moeda";                     c = new Color(0.86f, 0.48f, 0.44f); style = 0; pedKind = 1; break;
            case 371790932: customName = "Edifício Eclético Verde-Folha — Rua da Moeda, 46 (Esq. Alfredo Lisboa)";  c = new Color(0.38f, 0.66f, 0.46f); style = 1; pedKind = 1; break;

            // AVENIDA CAIS DO APOLO COMPLETA ATÉ A PREFEITURA (Q166, Q145, Q125, Q105, Q065, Q035, Q015, Q011):
            case 371960012: customName = "Armazém Histórico — Cais do Apolo, 43";                                   c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 1; hOverride = 11.2f; break;
            case 371960029: customName = "Armazém / Galpão Porto Digital — Rua do Apolo, 53";                      c = new Color(0.91f, 0.85f, 0.72f); style = 0; pedKind = 0; hOverride = 10.8f; break;
            case 371961559: customName = "CESAR — Centro de Estudos e Sistemas Avançados do Recife (Rua Apolo, 81)"; c = new Color(0.86f, 0.52f, 0.44f); style = 2; pedKind = 0; break;
            case 371961589: customName = "Sobrado Porto Digital — Rua do Apolo, s/n";                               c = new Color(0.42f, 0.68f, 0.46f); style = 0; pedKind = 0; break;
            case 371961605: customName = "Sobrado Porto Digital Verde-Água — Rua do Apolo, 91";                     c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 2; break;
            case 371961611: customName = "Casarão Coral Porto Digital — Rua do Apolo, 97";                          c = new Color(0.85f, 0.48f, 0.44f); style = 1; pedKind = 1; break;
            case 371961603: customName = "Teatro Apolo / Cine-Teatro Apolo (Séc. XIX — Rua do Apolo, 121)";         c = new Color(0.93f, 0.87f, 0.70f); style = 1; pedKind = 1; hOverride = 14.5f; break;
            case 371961510: customName = "Ministério da Cultura / IPHAN Escritório Técnico (Rua do Apolo, 133)";     c = new Color(0.42f, 0.68f, 0.48f); style = 1; pedKind = 1; break;
            case 371961632: customName = "Edifício Empresarial Cais do Apolo, 180";                                 c = new Color(0.90f, 0.85f, 0.73f); style = 1; pedKind = 0; break;
            case 371961506: customName = "Anexo Empresarial — Cais do Apolo, 190";                                   c = new Color(0.92f, 0.74f, 0.36f); style = 2; pedKind = 0; hOverride = 11.2f; break;
            case 51829399:  customName = "Edifício Ribeirinho Sul — Cais do Apolo, s/n";                             c = new Color(0.92f, 0.78f, 0.46f); style = 2; pedKind = 0; break;
            case 371961522: customName = "Sobrado Porto Digital Marfim — Rua do Apolo, 161";                         c = new Color(0.90f, 0.84f, 0.70f); style = 1; pedKind = 1; break;
            case 371961561: customName = "Sobrado Porto Digital Ocre — Rua do Apolo, 169";                           c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 2; break;
            case 371961475: customName = "Anexo Criativo — Rua do Apolo, 199";                                       c = new Color(0.42f, 0.68f, 0.46f); style = 0; pedKind = 0; break;
            case 371961534: customName = "Edifício Cais do Apolo, 212 (Apolo 212)";                                  c = new Color(0.42f, 0.68f, 0.46f); style = 1; pedKind = 1; break;
            case 371961485: customName = "Edifício Apolo 220 / Cais do Apolo, 220";                                  c = new Color(0.38f, 0.66f, 0.48f); style = 1; pedKind = 1; break;
            case 374136684: customName = "Centro Operacional Cais do Apolo (Orla Capibaribe)";                       c = new Color(0.24f, 0.62f, 0.52f); style = 2; pedKind = 0; break;
            case 371961585: customName = "Casarão Porto Digital Verde-Água — Rua do Apolo, 213";                     c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 0; break;
            case 371961586: customName = "Anexo Rua Barão Rodrigues Mendes — Cais do Apolo";                         c = new Color(0.90f, 0.84f, 0.70f); style = 0; pedKind = 0; break;
            case 371961617: customName = "Sobrado Rua do Observatório — Esq. Cais do Apolo";                         c = new Color(0.76f, 0.34f, 0.32f); style = 0; pedKind = 2; break;
            case 371961584: customName = "Sobrado Terracota — Rua do Observatório / Cais do Apolo";                  c = new Color(0.88f, 0.56f, 0.28f); style = 0; pedKind = 1; break;
            case 371961550: customName = "Posto Cais do Apolo / Mirante";                                            c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 0; break;
            case 371964335: customName = "Superintendência Regional da Polícia Federal em PE (Cais do Apolo, 321)";  c = new Color(0.88f, 0.86f, 0.81f); style = 2; pedKind = 0; hOverride = 18.5f; break;
            case 371964344: customName = "Anexo Polícia Federal — Cais do Apolo, 321";                               c = new Color(0.84f, 0.82f, 0.77f); style = 2; pedKind = 0; hOverride = 9.0f; break;
            case 371964301: customName = "Sobrado Azul-Colonial — Rua do Observatório, 55 / Cais do Apolo";          c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 1; break;
            case 371964337: customName = "Armazém Tecnológico Porto Digital — Cais do Apolo / Observatório";         c = new Color(0.42f, 0.68f, 0.46f); style = 0; pedKind = 0; break;
            case 371964331: customName = "Sobrado Ocre — Rua do Brum / Cais do Apolo";                               c = new Color(0.92f, 0.74f, 0.36f); style = 1; pedKind = 1; break;
            case 371964322: customName = "Sobrado Verde-Água — Rua do Brum / Cais do Apolo";                         c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 2; break;
            case 371964328: customName = "Sobrado Amarelo — Rua do Brum / Cais do Apolo";                            c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 0; break;
            case 371964318: customName = "CESAR School — Campus Av. Cais do Apolo";                                  c = new Color(0.92f, 0.68f, 0.24f); style = 2; pedKind = 0; hOverride = 12.0f; break;
            case 371964302: customName = "Complexo Porto Digital — Rua do Brum, 107 / Cais do Apolo";                c = new Color(0.42f, 0.68f, 0.46f); style = 1; pedKind = 1; break;
            case 51829398:  customName = "Edifício Caixa Econômica Federal — Av. Cais do Apolo, 421";                c = new Color(0.84f, 0.87f, 0.90f); style = 2; pedKind = 0; hOverride = 16.0f; break;
            case 371964305: customName = "Sobrado Tijolo — Rua do Brum, 123 / Cais do Apolo";                        c = new Color(0.76f, 0.34f, 0.32f); style = 0; pedKind = 2; break;
            case 371964314: customName = "Prédio Moderno Cais do Apolo (Frente TRF5)";                               c = new Color(0.32f, 0.58f, 0.78f); style = 2; pedKind = 0; break;
            case 371964308: customName = "Casarão Eclético Dourado — Rua do Brum, 145 / Cais do Apolo";              c = new Color(0.92f, 0.74f, 0.36f); style = 1; pedKind = 1; break;
            case 371961581: customName = "CESAR — Prédio Bione (Rua Bione, 220 / Cais do Apolo)";                    c = new Color(0.88f, 0.56f, 0.28f); style = 2; pedKind = 0; hOverride = 12.2f; break;
            case 371964339: customName = "Galpão CESAR — Cais do Apolo / Rua Bione";                                 c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 0; break;
            case 371964349: customName = "Armazém Histórico — Rua do Brum, 275 / Cais do Apolo";                     c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 1; break;
            case 371964333: customName = "Armazém Terracota — Rua do Brum / Cais do Apolo";                          c = new Color(0.76f, 0.34f, 0.32f); style = 0; pedKind = 2; break;
            case 371964307: customName = "Armazém Cais do Apolo, s/n";                                               c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 0; break;
            case 371964303: customName = "Sobrado Creme — Rua do Brum / Cais do Apolo";                              c = new Color(0.90f, 0.84f, 0.70f); style = 0; pedKind = 0; break;
            case 371964329: customName = "Armazém Azul — Rua do Brum, 333 / Cais do Apolo";                          c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 1; break;
            case 371964357: customName = "Sobrado Verde-Água — Rua do Brum, 393 / Cais do Apolo";                    c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 2; break;
            case 371964315: customName = "Galpão Criativo — Rua do Brum, 445 / Cais do Apolo";                       c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 0; break;
            case 371964316: customName = "Hub Plural Recife Antigo — Rua do Brum, 455 / Cais do Apolo";              c = new Color(0.92f, 0.74f, 0.36f); style = 1; pedKind = 1; break;
            case 371964324: customName = "Sobrado Dourado — Rua do Brum, 463 / Cais do Apolo";                       c = new Color(0.92f, 0.74f, 0.36f); style = 0; pedKind = 1; break;
            case 371964310: customName = "Sobrado Azul-Colonial — Rua do Brum, 485 / Cais do Apolo";                 c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 2; break;
            case 371964347: customName = "Tribunal Regional do Trabalho — TRT 6ª Região (Cais do Apolo, 739)";       c = new Color(0.86f, 0.88f, 0.90f); style = 2; pedKind = 0; hOverride = 23.5f; break;
            case 371964341: customName = "Sobrado Azul — Rua do Brum, 515 / Cais do Apolo";                          c = new Color(0.28f, 0.54f, 0.78f); style = 1; pedKind = 1; break;
            case 371964352: customName = "Casarão Âmbar — Rua do Brum, 527 / Cais do Apolo";                         c = new Color(0.88f, 0.56f, 0.28f); style = 0; pedKind = 2; break;
            case 371964340: customName = "Sobrado Tijolo — Rua do Brum, 539 / Cais do Apolo";                        c = new Color(0.76f, 0.34f, 0.32f); style = 0; pedKind = 0; break;
            case 371964330: customName = "Complexo Cais do Apolo / Rua do Brum, 617";                                c = new Color(0.42f, 0.68f, 0.46f); style = 1; pedKind = 1; break;
            case 371964353: customName = "Edifício Esquina Forte do Brum — Cais do Apolo, s/n";                      c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 0; break;
            case 374136669: customName = "Edifício Institucional Norte — Av. Cais do Apolo, 1025";                   c = new Color(0.24f, 0.62f, 0.52f); style = 2; pedKind = 0; hOverride = 13.5f; break;

            // AVENIDA ALFREDO LISBOA (Casario, Empresariais, Receita Federal, Moinho Recife, SECTI & Vigário Tenório — Sul a Norte):
            case 431035745: customName = "Pátio Portuário Cais de Santa Rita — Av. Alfredo Lisboa Sul";              c = new Color(0.24f, 0.62f, 0.52f); style = 0; pedKind = 0; hOverride = 6.2f; break;
            case 51829362:  customName = "Edifício Empresarial Rua Madre de Deus, 27 (Torre 1968, 52m)";              c = new Color(0.84f, 0.87f, 0.88f); style = 2; pedKind = 0; hOverride = 52.0f; break;
            case 51816218:  customName = "Posto / Galpão Histórico — Av. Alfredo Lisboa, 173";                       c = new Color(0.88f, 0.56f, 0.28f); style = 5; pedKind = 1; break;
            case 371951534: customName = "Sobrado Histórico — Rua Mariz e Barros, 71 / Alfredo Lisboa";               c = new Color(0.92f, 0.74f, 0.36f); style = 1; pedKind = 1; break;
            case 371951528: customName = "Sobrado Azul — Rua Mariz e Barros, 75 / Alfredo Lisboa";                    c = new Color(0.28f, 0.54f, 0.78f); style = 1; pedKind = 2; break;
            case 371951513: customName = "Sobrado Colonial — Rua Mariz e Barros, s/n / Alfredo Lisboa";              c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 0; break;
            case 371945585: customName = "Térreo Comercial — Rua dos Arrecifes / Alfredo Lisboa";                    c = new Color(0.92f, 0.74f, 0.36f); style = 5; pedKind = 0; break;
            case 371954126: customName = "Sobrado Histórico — Av. Alfredo Lisboa, 173";                              c = new Color(0.38f, 0.66f, 0.46f); style = 1; pedKind = 1; break;
            case 371954127: customName = "Edifício Eclético — Rua Vigário Tenório, 95 / Alfredo Lisboa";             c = new Color(0.88f, 0.56f, 0.28f); style = 1; pedKind = 1; break;
            case 371954136: customName = "Sobrado Verde-Turquesa — Rua Vigário Tenório, 55 / Alfredo Lisboa";        c = new Color(0.24f, 0.62f, 0.52f); style = 1; pedKind = 2; break;
            case 371954121: customName = "1987 Downtown Bar Recife — Rua Vigário Tenório, 68 / Alfredo Lisboa";      c = new Color(0.76f, 0.34f, 0.32f); style = 5; pedKind = 1; break;
            case 371954129: customName = "Empresarial Alberto Aguiar — Rua Vigário Tenório, 43 / Alfredo Lisboa";    c = new Color(0.42f, 0.68f, 0.46f); style = 1; pedKind = 1; break;
            case 371954132: customName = "Casarão Coral — Rua Vigário Tenório, 33 / Esq. Alfredo Lisboa";           c = new Color(0.85f, 0.48f, 0.44f); style = 1; pedKind = 1; break;
            case 574199331: customName = "Museu a Céu Aberto / Espaço Cultural — Av. Alfredo Lisboa";                c = new Color(0.42f, 0.68f, 0.46f); style = 0; pedKind = 0; break;
            case 371960133: customName = "Armazém Cultural — Av. Alfredo Lisboa / Frente Cais do Sertão";           c = new Color(0.78f, 0.36f, 0.32f); style = 1; pedKind = 1; break;
            case 371961500: customName = "SECTI — Secretaria de Ciência, Tecnologia e Inovação de PE (Alf. Lisboa)"; c = new Color(0.92f, 0.74f, 0.36f); style = 1; pedKind = 1; break;
            case 371961592: customName = "Receita Federal do Brasil / Alfândega do Porto (Av. Alfredo Lisboa, 1152)";c = new Color(0.84f, 0.87f, 0.90f); style = 2; pedKind = 0; hOverride = 15.5f; break;
            case 371961512: customName = "Moinho Recife Business & Life — Torre Sul (Rua de São Jorge)";           c = new Color(0.88f, 0.87f, 0.84f); style = 2; pedKind = 0; break;
            case 371961573: customName = "Moinho Recife — Silos Cilíndricos Históricos 1";                           c = new Color(0.85f, 0.84f, 0.80f); style = 2; pedKind = 0; break;
            case 371961496: customName = "Moinho Recife — Anexo Industrial Leste";                                   c = new Color(0.42f, 0.68f, 0.46f); style = 0; pedKind = 0; break;
            case 371961546: customName = "Moinho Recife — Pátio Técnico Azul";                                       c = new Color(0.28f, 0.54f, 0.78f); style = 0; pedKind = 0; break;
            case 371961526: customName = "Moinho Recife — Galpão Terracota";                                         c = new Color(0.88f, 0.56f, 0.28f); style = 0; pedKind = 0; break;
            case 371961572: customName = "Moinho Recife — Torre Corporativa Silo 240";                               c = new Color(0.86f, 0.87f, 0.89f); style = 2; pedKind = 0; break;
            case 371961621: customName = "Moinho Recife — Complexo Central Retrofit (Rua de São Jorge)";             c = new Color(0.85f, 0.86f, 0.88f); style = 2; pedKind = 0; break;
            case 371961635: customName = "Moinho Recife — Bloco Rua de São Jorge, 240";                              c = new Color(0.88f, 0.86f, 0.82f); style = 2; pedKind = 0; break;
            case 371961601: customName = "Moinho Recife — Galeria Alfredo Lisboa";                                   c = new Color(0.42f, 0.68f, 0.46f); style = 0; pedKind = 0; break;
            case 371961590: customName = "Moendo na Laje / Moinho Recife (Av. Alfredo Lisboa, 810)";                c = new Color(0.86f, 0.88f, 0.90f); style = 2; pedKind = 0; break;
            case 371961627: customName = "Moendo na Laje — Terraço Panorâmico (Av. Alfredo Lisboa, 810)";           c = new Color(0.85f, 0.48f, 0.44f); style = 5; pedKind = 0; break;
            case 372100791: customName = "Depósito Portuário Sul — Av. Militar / Alfredo Lisboa";                    c = new Color(0.90f, 0.84f, 0.70f); style = 0; pedKind = 0; break;
            case 372100789: customName = "Depósito Portuário Norte — Av. Militar / Alfredo Lisboa";                  c = new Color(0.90f, 0.84f, 0.70f); style = 0; pedKind = 0; break;
            default:
                return false;
        }

        meta.buildingName = customName;
        meta.facadeColor = c;
        bObj.name = $"[Q{b.quadra:D3}] {b.street}, {b.number} - {customName}";

        Shader unlit = RecifeShaderHelper.GetUnlitShader();
        Material matStucco = CreateSavedMaterial($"Mat_BJ_Stucco_{b.osm_id}", stdShader, c, null, 0.16f);
        Material matTrim = CreateSavedMaterial("Mat_BJ_CercaduraBranca", stdShader, new Color(0.96f, 0.95f, 0.92f), null, 0.22f);
        Material matGranite = CreateSavedMaterial("Mat_BJ_SocoGranito", stdShader, new Color(0.56f, 0.54f, 0.51f), null, 0.18f);
        Material matWoodPortal = CreateSavedMaterial("Mat_BJ_PortaMadeira", stdShader, new Color(0.28f, 0.16f, 0.10f), null, 0.30f);
        Material matIron = CreateSavedMaterial("Mat_BJ_FerroTrabalhado", stdShader, new Color(0.12f, 0.13f, 0.15f), null, 0.62f, 0.72f);
        Material matShutters = CreateSavedMaterial(
            style == 1 || style == 3 || style == 7 ? "Mat_BJ_EsquadriaTurquesa" : "Mat_BJ_EsquadriaEscura",
            stdShader,
            style == 1 || style == 3 || style == 7 ? new Color(0.14f, 0.34f, 0.38f) : new Color(0.16f, 0.20f, 0.26f),
            null, 0.40f);
        Material matGlassDark = CreateSavedMaterial("Mat_BJ_VidroEscuro", stdShader, new Color(0.14f, 0.18f, 0.22f), null, 0.78f);
        Material matGlassLit = CreateSavedMaterial("Mat_BJ_VidroAcesoNoturno", stdShader, new Color(0.24f, 0.22f, 0.18f), null, 0.75f);
        matGlassLit.SetTexture("_EmissionMap", Texture2D.whiteTexture);
        matGlassLit.SetColor("_EmissionColor", Color.black);
        matGlassLit.DisableKeyword("_EMISSION");
        if (litMaterials != null && !litMaterials.Contains(matGlassLit)) litMaterials.Add(matGlassLit);

        // 1. Corpo extrudado 100% nas medidas e polígono exatos GIS (preserva construções térreas < 5.8m sem esmagar janelas!)
        float rawH = hOverride > 0f ? hOverride : b.height_main_m;
        float h = (rawH > 1.5f && rawH < 5.6f) ? Mathf.Max(4.65f, rawH) : Mathf.Max(6.0f, rawH);
        Mesh bMesh = BuildExtrudedBuildingMesh(localPoly, h, $"Mesh_Historic_{b.osm_id}");
        if (bMesh != null)
        {
            bObj.AddComponent<MeshFilter>().sharedMesh = bMesh;
            bObj.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matStucco, matRoof };
            bObj.AddComponent<MeshCollider>().sharedMesh = bMesh;
        }

        // Coroamentos especiais dos sub-volumes da Cunha do Marco Zero (Wedge Q205) e Edifício Sul América!
        if (b.osm_id == 614307627)
        {
            // Cúpula Belle Époque octogonal de esquina voltada ao Marco Zero (-53.4, 2.3 -> 27.64m)!
            GameObject cup = new GameObject("Cupula_Corner_BelleEpoque_Wedge");
            cup.transform.SetParent(bObj.transform, false);
            cup.transform.localPosition = new Vector3(-54.2f - b.ux, 0f, 2.1f - b.uz);
            AddPartCylinder(cup.transform, "Tambor_Oitavado", new Vector3(0f, h + 1.4f, 0f), new Vector3(3.4f, 1.4f, 3.4f), matTrim);
            AddPartCylinder(cup.transform, "Arcos_Lanternim", new Vector3(0f, h + 3.2f, 0f), new Vector3(2.8f, 1.2f, 2.8f), matGlassLit);
            AddPartSphere(cup.transform, "Domo_Zinco_Wedge", new Vector3(0f, h + 5.2f, 0f), new Vector3(3.2f, 4.4f, 3.2f), CreateSavedMaterial("Mat_407AL_ZincDome", stdShader, new Color(0.56f, 0.61f, 0.65f), null, 0.72f));
            AddPartCylinder(cup.transform, "Pinaculo_Wedge", new Vector3(0f, 26.8f, 0f), new Vector3(0.12f, 1.1f, 0.12f), matIron);
        }
        else if (b.osm_id == 368198365)
        {
            // Pavilhão superior recuado em mansarda limpa (sv 686459 / 528112) sem cubos de janelas repetidas!
            AddPartCube(bObj.transform, "Mansarda_Central_Wedge", new Vector3(-95.8f - b.ux, h + 2.4f, 0.3f - b.uz), new Vector3(14.5f, 4.8f, 10.5f), matStucco);
            AddPartCube(bObj.transform, "Cornija_Mansarda_Wedge", new Vector3(-95.8f - b.ux, h + 4.9f, 0.3f - b.uz), new Vector3(15.0f, 0.45f, 11.0f), matTrim);
            AddPartCylinder(bObj.transform, "Cupula_Oeste_Wedge", new Vector3(-103.3f - b.ux, h + 3.8f, -7.3f - b.uz), new Vector3(3.2f, 3.8f, 3.2f), matTrim);
        }
        else if (b.osm_id == 371960108)
        {
            // Coroamento técnico modernista limpo no Edifício Sul América / Maurício de Nassau (-66.3, -29.5 -> 38.51m)
            AddPartCube(bObj.transform, "Atico_SulAmerica_38m", new Vector3(-63.5f - b.ux, h + 2.2f, -29.5f - b.uz), new Vector3(9.5f, 4.4f, 8.2f), matTrim);
        }

        // 2. Para cada aresta do polígono que dá para a rua aberta (sem outro edifício colado à frente), esculpe fachada 3D real!
        int n = localPoly.Length;
        for (int i = 0; i < n; i++)
        {
            Vector2 pA2 = localPoly[i];
            Vector2 pB2 = localPoly[(i + 1) % n];
            Vector2 edge2 = pB2 - pA2;
            float len = edge2.magnitude;
            if (style != 6 && len < 4.2f) continue;
            if (style == 6 && len < 1.3f) continue; // Preserva a curva suave do Sul América segmento por segmento!

            Vector2 tangent2 = edge2 / len;
            Vector2 candN = new Vector2(tangent2.y, -tangent2.x);
            Vector2 mid2 = (pA2 + pB2) * 0.5f;
            if (IsPointInsideLocalPoly(mid2 + candN * 0.35f, localPoly))
                candN = -candN;

            // Sonda 0.85m à frente da parede no mundo real: só omite parede-meia realmente colada ao vizinho!
            Vector2 worldMid = new Vector2(b.ux + mid2.x, b.uz + mid2.y);
            Vector2 probeWorld = worldMid + candN * 0.85f;
            bool blockedByNeighbor = false;
            for (int oi = 0; oi < allBuildings.Count; oi++)
            {
                var other = allBuildings[oi];
                if (other.osm_id == b.osm_id || other.poly_flat_xz == null) continue;
                if (Mathf.Abs(other.ux - probeWorld.x) > 45f || Mathf.Abs(other.uz - probeWorld.y) > 45f) continue;
                if (IsPointInsideFlatPoly(probeWorld, other.poly_flat_xz))
                {
                    blockedByNeighbor = true;
                    break;
                }
            }
            if (blockedByNeighbor) continue;

            Vector3 outN = new Vector3(candN.x, 0f, candN.y);
            GameObject faceGo = new GameObject($"Fachada_Rua_{i + 1}");
            faceGo.transform.SetParent(bObj.transform, false);
            faceGo.transform.localPosition = new Vector3(mid2.x, 0f, mid2.y) + outN * 0.05f;
            faceGo.transform.localRotation = Quaternion.LookRotation(outN, Vector3.up);

            // ESTILO 6: Torre Modernista Curva em Fitas Contínuas de Vidro (Sul América / Maurício de Nassau 1978 & Av. Rio Branco 243)
            if (style == 6)
            {
                int mFloors = Mathf.Clamp(Mathf.RoundToInt((h - 4.2f) / 3.15f), 4, 11);
                float mStep = (h - 4.6f) / mFloors;
                int mBays = Mathf.Max(1, Mathf.FloorToInt(len / 3.6f));
                float mBayW = len / mBays;
                AddPartCube(faceGo.transform, "Piloti_Terreo_Vidro", new Vector3(0f, 2.1f, 0.03f), new Vector3(len, 3.8f, 0.08f), matGlassDark);
                AddPartCube(faceGo.transform, "Marquise_Terreo_Mod", new Vector3(0f, 4.2f, 0.25f), new Vector3(len + 0.08f, 0.30f, 0.55f), matTrim);
                for (int fl = 0; fl < mFloors; fl++)
                {
                    float fy = 4.5f + fl * mStep;
                    AddPartCube(faceGo.transform, $"Cinta_Branca_{fl}", new Vector3(0f, fy, 0.14f), new Vector3(len + 0.08f, 0.34f, 0.26f), matTrim);
                    for (int mb = 0; mb < mBays; mb++)
                    {
                        float mx = -len * 0.5f + (mb + 0.5f) * mBayW;
                        Material gm = ((fl * 5 + mb * 3 + i) % 6 == 0) ? matGlassLit : matGlassDark;
                        AddPartCube(faceGo.transform, $"Fita_Vidro_Bronze_{fl}_{mb}", new Vector3(mx, fy + mStep * 0.52f, 0.05f), new Vector3(Mathf.Max(0.8f, mBayW - 0.12f), mStep * 0.62f, 0.08f), gm);
                    }
                }
                AddPartCube(faceGo.transform, "Platibanda_Mod", new Vector3(0f, h + 0.25f, 0.12f), new Vector3(len + 0.10f, 0.65f, 0.24f), matTrim);
                continue;
            }

            // Soco inferior de granito + Cornija divisória térrea + Cornija de coroamento & Platibanda
            AddPartCube(faceGo.transform, "Soco_Granito", new Vector3(0f, 0.45f, 0.03f), new Vector3(len + 0.08f, 0.90f, 0.14f), matGranite);
            AddPartCube(faceGo.transform, "Cornija_Terreo", new Vector3(0f, 4.35f, 0.08f), new Vector3(len + 0.12f, 0.24f, 0.22f), matTrim);
            AddPartCube(faceGo.transform, "Cornija_Topo", new Vector3(0f, h - 0.18f, 0.12f), new Vector3(len + 0.18f, 0.42f, 0.32f), matTrim);
            AddPartCube(faceGo.transform, "Platibanda", new Vector3(0f, h + 0.42f, 0.04f), new Vector3(len + 0.06f, 0.85f, 0.22f), matStucco);
            AddPartCube(faceGo.transform, "Friso_Platibanda", new Vector3(0f, h + 0.88f, 0.08f), new Vector3(len + 0.12f, 0.16f, 0.26f), matTrim);

            // Coroamento histórico (Frontão triangular, platibanda barroca ou brise modernista)
            if (style != 2 && len >= 7.0f)
            {
                float pedW = Mathf.Min(5.4f, len * 0.48f);
                if (pedKind == 1)
                {
                    AddPartCube(faceGo.transform, "Timpano_E", new Vector3(-pedW * 0.22f, h + 1.38f, 0.10f), new Vector3(pedW * 0.54f, 0.24f, 0.24f), matTrim).transform.localRotation = Quaternion.Euler(0f, 0f, 22f);
                    AddPartCube(faceGo.transform, "Timpano_D", new Vector3( pedW * 0.22f, h + 1.38f, 0.10f), new Vector3(pedW * 0.54f, 0.24f, 0.24f), matTrim).transform.localRotation = Quaternion.Euler(0f, 0f, -22f);
                    AddPartCube(faceGo.transform, "Corpo_Frontao", new Vector3(0f, h + 1.08f, 0.06f), new Vector3(pedW * 0.72f, 0.75f, 0.18f), matStucco);
                }
                else if (pedKind == 2)
                {
                    AddPartCube(faceGo.transform, "Aba_Barroca_Centro", new Vector3(0f, h + 1.25f, 0.06f), new Vector3(pedW * 0.70f, 0.85f, 0.20f), matStucco);
                    AddPartCylinder(faceGo.transform, "Coroa_Barroca", new Vector3(0f, h + 1.65f, 0.06f), new Vector3(pedW * 0.48f, 0.10f, 1.35f), matTrim).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                }
            }

            // Vãos arquitetônicos (portas térreas + janelas por andar)
            int bays = Mathf.Clamp(Mathf.RoundToInt((len - 0.8f) / 3.25f), 2, 10);
            float step = (len - 1.0f) / bays;
            float startX = -((bays - 1) * step) * 0.5f;

            if (style == 2)
            {
                // Protomodernista (Ed. Citibank, Garagem 55, Dona Maria César, Bom Jesus 172, Caixa Econômica): pilastras + vitrines térreas + brises!
                int numFloors = Mathf.Clamp(Mathf.RoundToInt((h - 4.5f) / 3.25f), 2, 13);
                float floorStep = (h - 5.1f) / numFloors;
                for (int bi = 0; bi <= bays; bi++)
                {
                    float fx = startX - step * 0.5f + bi * step;
                    AddPartCube(faceGo.transform, $"Brise_Vert_{bi}", new Vector3(fx, h * 0.5f + 2.0f, 0.16f), new Vector3(0.22f, h - 4.4f, 0.34f), matTrim);
                    AddPartCube(faceGo.transform, $"Pilar_Terreo_{bi}", new Vector3(fx, 2.15f, 0.16f), new Vector3(0.32f, 4.30f, 0.34f), matGranite);
                }
                for (int bi = 0; bi < bays; bi++)
                {
                    float bx = startX + bi * step;
                    bool centerDoor = (bi == bays / 2);
                    AddPartCube(faceGo.transform, $"Vitrine_Terreo_Mod_{bi}", new Vector3(bx, 2.05f, 0.05f), new Vector3(step * 0.76f, 3.25f, 0.08f), centerDoor ? matWoodPortal : matGlassDark);
                    AddPartCube(faceGo.transform, $"Verga_Terreo_Mod_{bi}", new Vector3(bx, 3.85f, 0.08f), new Vector3(step * 0.84f, 0.20f, 0.14f), matTrim);
                }
                for (int fl = 0; fl < numFloors; fl++)
                {
                    float fy = 4.6f + fl * floorStep;
                    AddPartCube(faceGo.transform, $"Laje_Brise_{fl}", new Vector3(0f, fy, 0.14f), new Vector3(len, 0.22f, 0.28f), matTrim);
                    for (int bi = 0; bi < bays; bi++)
                    {
                        float bx = startX + bi * step;
                        Material wg = ((fl * 5 + bi * 3 + (int)(b.osm_id % 7)) % 5 < 2) ? matGlassLit : matGlassDark;
                        AddPartCube(faceGo.transform, "Janela_Mod", new Vector3(bx, fy + floorStep * 0.5f, 0.05f), new Vector3(step * 0.74f, floorStep * 0.68f, 0.06f), wg);
                    }
                }
            }
            else
            {
                int upperFloors = Mathf.Clamp(Mathf.RoundToInt((h - 4.6f) / 3.4f), 1, 6);
                float floorH = Mathf.Max(2.8f, (h - 4.6f) / upperFloors);
                for (int bi = 0; bi < bays; bi++)
                {
                    float bx = startX + bi * step;
                    bool isCenter = (bi == bays / 2);

                    // Portal arqueado de madeira no térreo (com vitrine iluminada à noite nos cafés/museus!)
                    Material doorMat = (isCenter && (style >= 3)) ? matGlassLit : matWoodPortal;
                    AddPartCube(faceGo.transform, $"Portal_Terreo_{bi}", new Vector3(bx, 1.95f, 0.04f), new Vector3(1.42f, 2.75f, 0.10f), doorMat);
                    AddPartCylinder(faceGo.transform, $"Arco_Portal_{bi}", new Vector3(bx, 3.30f, 0.04f), new Vector3(1.42f, 0.08f, 1.15f), doorMat).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    AddPartCube(faceGo.transform, "Ombreira_E", new Vector3(bx - 0.78f, 1.95f, 0.07f), new Vector3(0.16f, 2.85f, 0.12f), matTrim);
                    AddPartCube(faceGo.transform, "Ombreira_D", new Vector3(bx + 0.78f, 1.95f, 0.07f), new Vector3(0.16f, 2.85f, 0.12f), matTrim);

                    for (int uf = 0; uf < upperFloors; uf++)
                    {
                        float wy = 4.6f + (uf + 0.5f) * floorH;
                        float wh = Mathf.Min(2.45f, floorH * 0.68f);
                        bool litPane = ((uf * 7 + bi * 3 + (int)(b.osm_id % 11)) % 3 == 0);
                        Material wg = litPane ? matGlassLit : matGlassDark;

                        AddPartCube(faceGo.transform, "Esquadria", new Vector3(bx, wy, 0.04f), new Vector3(1.36f, wh + 0.18f, 0.08f), matTrim);
                        AddPartCube(faceGo.transform, "Vidro_Janela", new Vector3(bx, wy, 0.06f), new Vector3(1.10f, wh, 0.06f), wg);
                        // Bandeira arqueada
                        AddPartCylinder(faceGo.transform, "Arco_Janela", new Vector3(bx, wy + wh * 0.5f, 0.06f), new Vector3(1.10f, 0.06f, 0.85f), matShutters).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        // Folhas de madeira/veneziana abertas nas laterais
                        AddPartCube(faceGo.transform, "Folha_E", new Vector3(bx - 0.62f, wy, 0.08f), new Vector3(0.24f, wh * 0.92f, 0.05f), matShutters);
                        AddPartCube(faceGo.transform, "Folha_D", new Vector3(bx + 0.62f, wy, 0.08f), new Vector3(0.24f, wh * 0.92f, 0.05f), matShutters);

                        // Sacada com gradil de ferro trabalhado no 1º e 2º andares!
                        if (uf <= 1)
                        {
                            AddPartCube(faceGo.transform, "Laje_Sacada", new Vector3(bx, wy - wh * 0.52f, 0.24f), new Vector3(1.56f, 0.12f, 0.42f), matTrim);
                            AddPartCube(faceGo.transform, "Gradil_Sacada_F", new Vector3(bx, wy - wh * 0.28f, 0.42f), new Vector3(1.52f, 0.68f, 0.05f), matIron);
                            AddPartCube(faceGo.transform, "Gradil_Sacada_C", new Vector3(bx, wy - wh * 0.05f, 0.42f), new Vector3(1.56f, 0.07f, 0.08f), matIron);
                        }
                        else
                        {
                            AddPartCube(faceGo.transform, "Peitoril", new Vector3(bx, wy - wh * 0.54f, 0.09f), new Vector3(1.48f, 0.14f, 0.18f), matTrim);
                        }
                    }
                }
            }

            // ELEMENTOS DE FOTOS ATUAIS NAS FACHADAS VOLTADAS PARA A RUA DO BOM JESUS / RIO BRANCO (normal aponta ao corredor!):
            bool facingBomJesusStreet = (outN.x > 0.35f && b.ux < 0f) || (outN.x < -0.35f && b.ux > -20f);
            if (!facingBomJesusStreet && b.osm_id == 371960052 && outN.z < -0.25f) facingBomJesusStreet = true;

            if (facingBomJesusStreet && style == 3 && b.osm_id == 371960112)
            {
                // SINAGOGA KAHAL ZUR ISRAEL (nº 197/207 — Primeira Sinagoga das Américas):
                // Marquise discreta de museu + Estrela de Davi dourada em relevo + Vitrine arqueológica iluminada do Mikváh!
                Material matGold = CreateSavedMaterial("Mat_Sinagoga_OuroMagen", stdShader, new Color(0.88f, 0.72f, 0.24f), null, 0.78f, 0.85f);
                Material matMikvaGlass = new Material(unlit) { color = new Color(0.28f, 0.84f, 0.96f) };
                AddPartCube(faceGo.transform, "Marquise_Sinagoga", new Vector3(0f, 4.15f, 0.65f), new Vector3(4.6f, 0.14f, 1.25f), matIron);
                AddPartCube(faceGo.transform, "Placa_KahalZurIsrael", new Vector3(0f, 4.55f, 0.22f), new Vector3(4.2f, 0.55f, 0.12f), new Material(stdShader) { color = new Color(0.14f, 0.22f, 0.38f) });
                // Estrela de Davi (2 triângulos entrelaçados dourados no coroamento central!)
                AddPartCube(faceGo.transform, "EstrelaDavi_1", new Vector3(0f, h + 1.05f, 0.24f), new Vector3(0.95f, 0.95f, 0.10f), matGold).transform.localRotation = Quaternion.Euler(0f, 0f, 0f);
                AddPartCube(faceGo.transform, "EstrelaDavi_2", new Vector3(0f, h + 1.05f, 0.24f), new Vector3(0.95f, 0.95f, 0.10f), matGold).transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                // Piso de vidro arqueológico iluminado (Mikváh) na soleira da entrada!
                AddPartCube(faceGo.transform, "Vitrine_Mikvah_Iluminada", new Vector3(0f, 0.18f, 1.35f), new Vector3(2.4f, 0.05f, 1.25f), matMikvaGlass);
            }
            else if (facingBomJesusStreet && style == 4)
            {
                // EMBAIXADA DE PERNAMBUCO — BONECOS GIGANTES DE OLINDA & CAFETERIA BOM JESUS (nº 183):
                Material matBannerRed = new Material(unlit) { color = new Color(0.95f, 0.14f, 0.14f) };
                Material matBannerYellow = new Material(unlit) { color = new Color(0.98f, 0.84f, 0.12f) };
                Material matBannerBlue = new Material(unlit) { color = new Color(0.10f, 0.48f, 0.92f) };
                Material matAwningCafe = CreateSavedMaterial("Mat_Cafeteria_ToldoVerde", stdShader, new Color(0.12f, 0.34f, 0.22f), null, 0.30f);

                AddPartCube(faceGo.transform, "Letreiro_Embaixada", new Vector3(0f, 4.55f, 0.24f), new Vector3(5.6f, 0.65f, 0.14f), matBannerRed);
                AddPartCube(faceGo.transform, "Faixa_Amarela_Embaixada", new Vector3(0f, 4.55f, 0.32f), new Vector3(5.2f, 0.26f, 0.04f), matBannerYellow);
                AddPartCube(faceGo.transform, "Toldo_Cafeteria_BomJesus", new Vector3(-len * 0.22f, 3.85f, 0.85f), new Vector3(4.2f, 0.16f, 1.65f), matAwningCafe).transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

                // Bandeirinhas carnavalescas penduradas na sacada do 1º andar
                for (int fl = -4; fl <= 4; fl++)
                {
                    Material fm = (Mathf.Abs(fl) % 3 == 0) ? matBannerYellow : (Mathf.Abs(fl) % 3 == 1 ? matBannerBlue : matBannerRed);
                    AddPartCube(faceGo.transform, $"Bandeirinha_{fl}", new Vector3(fl * 0.85f, 5.85f, 0.52f), new Vector3(0.36f, 0.42f, 0.04f), fm).transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                }

                // Dois Bonecos Gigantes recepcionando turistas na porta da Embaixada (3.0m!)
                BuildBonecoGiganteFolk(faceGo.transform, "Boneco_Embaixada_Alceu", new Vector3(1.65f, 0.16f, 1.35f), 0f,
                    new Color(0.92f, 0.18f, 0.24f), new Color(0.96f, 0.82f, 0.12f), new Color(0.96f, 0.96f, 0.96f), stdShader);
                BuildBonecoGiganteFolk(faceGo.transform, "Boneco_Embaixada_Frevo", new Vector3(3.15f, 0.16f, 1.35f), 12f,
                    new Color(0.14f, 0.48f, 0.88f), new Color(0.16f, 0.68f, 0.34f), new Color(0.96f, 0.82f, 0.12f), stdShader);
            }
            else if (style == 5 && (facingBomJesusStreet || b.uz > 90f || b.uz < -5f))
            {
                // VENDA BOM JESUS / BOI VOADOR / BARRACÃO DA GUIA / AS GALERIAS / CAFÉ LIBÉRAL 1817: toldo bistrô histórico
                Material matAwning = CreateSavedMaterial(
                    b.uz > 90f && b.ux < -55f ? "Mat_Guia_ToldoVerdeEsmeralda" : "Mat_Venda_ToldoBordo",
                    stdShader,
                    b.uz > 90f && b.ux < -55f ? new Color(0.14f, 0.42f, 0.28f) : new Color(0.58f, 0.12f, 0.14f),
                    null, 0.28f);
                AddPartCube(faceGo.transform, "Toldo_Bistro_Historico", new Vector3(0f, 3.65f, 0.78f), new Vector3(Mathf.Min(len - 1f, 6.4f), 0.15f, 1.50f),
                    matAwning).transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
            }
        }

        return true;
    }

    /// <summary>
    /// Constrói toda a urbanização histórica da RUA DO BOM JESUS (da Av. Rio Branco à Praça do Arsenal):
    /// 1. Calçadas contínuas Leste e Oeste cobrindo 100% até a porta de cada casarão (eliminando a faixa cinza vazia!);
    /// 2. Piso de pedra clara em torno da Caixa Cultural no Marco Zero;
    /// 3. Trilhos de bonde históricos em aço polido incrustados no paralelepípedo central;
    /// 4. Alameda de Palmeiras Imperiais altas (11m–13m) + Luminárias coloniais de ferro fundido + Bancos de madeira/ferro;
    /// 5. Mesinhas da Cafeteria Bom Jesus (nº 183) e Bares de esquina + Feirinha do Bom Jesus aos Domingos (10h–19h)!
    /// </summary>
    private static void BuildRuaDoBomJesusStreetscape(Transform parent, Shader stdShader)
    {
        GameObject bjRoot = new GameObject("06C_Rua_Do_Bom_Jesus_Calcadas_Palmeiras_Bonde_Feirinha");
        bjRoot.transform.SetParent(parent, false);

        Shader unlit = RecifeShaderHelper.GetUnlitShader();

        Texture2D slabTex = CreateBurleMarxConcreteSlabTexture();
        Material matSidewalk = CreateSavedMaterial("Mat_BomJesus_Calcada_Granito", stdShader, new Color(0.84f, 0.81f, 0.75f), slabTex, 0.14f);
        matSidewalk.mainTextureScale = new Vector2(1.4f, 1.4f);
        Material matCurb = CreateSavedMaterial("Mat_BomJesus_MeioFio", stdShader, new Color(0.68f, 0.65f, 0.60f), null, 0.22f);
        Material matRailSteel = CreateSavedMaterial("Mat_BomJesus_TrilhoBonde", stdShader, new Color(0.46f, 0.48f, 0.52f), null, 0.82f, 0.85f);
        Material matPalmTrunk = CreateSavedMaterial("Mat_PracaArsenal_TroncoPalmeira", stdShader, new Color(0.50f, 0.46f, 0.40f), null, 0.12f);
        Material matPalmFrond = CreateSavedMaterial("Mat_PracaArsenal_CopaPalmeira", stdShader, new Color(0.16f, 0.46f, 0.18f), null, 0.22f);
        Material matCastIron = CreateSavedMaterial("Mat_PracaArsenal_FerroColonial", stdShader, new Color(0.13f, 0.15f, 0.16f), null, 0.60f);
        Material matWoodBench = CreateSavedMaterial("Mat_BomJesus_BancoMadeira", stdShader, new Color(0.45f, 0.26f, 0.12f), null, 0.28f);
        Material matWarmBulb = new Material(unlit) { color = new Color(1.0f, 0.88f, 0.52f) };

        // 1. Apron de pedra clara em torno da Caixa Cultural & Entrada Sul da Rua do Bom Jesus
        Vector2[] caixaApronPoly = new Vector2[]
        {
            new Vector2(-46.5f, 58.0f),
            new Vector2(-21.5f, 44.5f),
            new Vector2( -4.0f, 49.5f),
            new Vector2(  2.5f, 71.0f),
            new Vector2(-28.0f, 88.0f),
            new Vector2(-47.5f, 64.0f)
        };
        Mesh apronMesh = BuildExtrudedBuildingMesh(caixaApronPoly, 0.06f, "Mesh_Calcada_CaixaCultural_BomJesusSul");
        if (apronMesh != null)
        {
            GameObject apron = new GameObject("Calcada_CaixaCultural_Entrada_BomJesus");
            apron.transform.SetParent(bjRoot.transform, false);
            apron.transform.position = new Vector3(0f, 0.09f, 0f);
            apron.AddComponent<MeshFilter>().sharedMesh = apronMesh;
            apron.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalk };
            apron.AddComponent<MeshCollider>().sharedMesh = apronMesh;
        }

        // Eixo exato da Rua do Bom Jesus: (-52.5, 60.8) -> (4.1, 184.2), L = 135.8m
        Vector3 p0 = new Vector3(-52.5f, 0.02f, 60.8f);
        Vector3 p1 = new Vector3(  4.1f, 0.02f, 184.2f);
        Vector3 fwd = (p1 - p0).normalized;                  // (0.417, 0, 0.909)
        Vector3 east = Vector3.Cross(Vector3.up, fwd).normalized; // +east = Lado Par (Q160), -east = Lado Ímpar (Q156)
        float length = Vector3.Distance(p0, p1);
        float streetYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

        // 2. Calçada OESTE (Lado Ímpar Q156: cobre s = -4.25m até s = -8.6m, sob as fachadas) e Calçada LESTE (Lado Par Q160: s = +4.25m até +16.2m!)
        Vector2[] westSidewalkPoly = new Vector2[]
        {
            new Vector2((p0 + fwd * 8f - east * 4.25f).x,  (p0 + fwd * 8f - east * 4.25f).z),
            new Vector2((p0 + fwd * 124f - east * 4.25f).x,(p0 + fwd * 124f - east * 4.25f).z),
            new Vector2((p0 + fwd * 124f - east * 9.2f).x, (p0 + fwd * 124f - east * 9.2f).z),
            new Vector2((p0 + fwd * 8f - east * 9.2f).x,   (p0 + fwd * 8f - east * 9.2f).z)
        };
        Mesh westSwMesh = BuildExtrudedBuildingMesh(westSidewalkPoly, 0.14f, "Mesh_Calcada_Oeste_BomJesus");
        if (westSwMesh != null)
        {
            GameObject wSw = new GameObject("Calcada_Oeste_RuaDoBomJesus_Impar");
            wSw.transform.SetParent(bjRoot.transform, false);
            wSw.AddComponent<MeshFilter>().sharedMesh = westSwMesh;
            wSw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalk };
            wSw.AddComponent<MeshCollider>().sharedMesh = westSwMesh;
        }

        Vector2[] eastSidewalkPoly = new Vector2[]
        {
            new Vector2((p0 + fwd * 16f + east * 4.25f).x, (p0 + fwd * 16f + east * 4.25f).z),
            new Vector2((p0 + fwd * 16f + east * 16.5f).x,(p0 + fwd * 16f + east * 16.5f).z),
            new Vector2((p0 + fwd * 124f + east * 12.2f).x,(p0 + fwd * 124f + east * 12.2f).z),
            new Vector2((p0 + fwd * 124f + east * 4.25f).x,(p0 + fwd * 124f + east * 4.25f).z)
        };
        Mesh eastSwMesh = BuildExtrudedBuildingMesh(eastSidewalkPoly, 0.14f, "Mesh_Calcada_Leste_BomJesus");
        if (eastSwMesh != null)
        {
            GameObject eSw = new GameObject("Calcada_Leste_RuaDoBomJesus_Par");
            eSw.transform.SetParent(bjRoot.transform, false);
            eSw.AddComponent<MeshFilter>().sharedMesh = eastSwMesh;
            eSw.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matCurb, matSidewalk };
            eSw.AddComponent<MeshCollider>().sharedMesh = eastSwMesh;
        }

        // 3. Trilhos de Bonde Históricos do Recife (bitola dupla em aço encravada no paralelepípedo!)
        GameObject railsRoot = new GameObject("Trilhos_Bonde_Historico_BomJesus");
        railsRoot.transform.SetParent(bjRoot.transform, false);
        for (int railSide = -1; railSide <= 1; railSide += 2)
        {
            Vector3 railMid = p0 + fwd * (length * 0.50f) + east * (railSide * 0.52f);
            railMid.y = 0.142f;
            GameObject rail = AddPartCube(railsRoot.transform, $"Trilho_Aco_{railSide}", railMid, new Vector3(0.08f, 0.03f, length - 12f), matRailSteel);
            rail.transform.rotation = Quaternion.Euler(0f, streetYaw, 0f);
        }

        // 4. Alameda de Palmeiras Imperiais Reais, Postes Coloniais de Ferro Fundido & Bancos da Rua!
        GameObject streetFurn = new GameObject("Palmeiras_PostesColoniais_E_Bancos_BomJesus");
        streetFurn.transform.SetParent(bjRoot.transform, false);

        for (float t = 18f; t <= 118f; t += 16.5f)
        {
            // Palmeira Imperial no amplo calçadão Leste + Luminária Colonial alternada dos dois lados
            Vector3 palmPos = p0 + fwd * t + east * 5.2f;
            palmPos.y = 0.14f;
            GameObject palm = new GameObject($"Palmeira_Imperial_BomJesus_{t:F0}m");
            palm.transform.SetParent(streetFurn.transform, false);
            palm.transform.position = palmPos;

            float ph = 11.2f + (((int)t) % 3) * 0.85f;
            AddPartCylinder(palm.transform, "Estipe_Palmeira", new Vector3(0f, ph * 0.5f, 0f), new Vector3(0.44f, ph * 0.5f, 0.44f), matPalmTrunk);
            for (int fr = 0; fr < 7; fr++)
            {
                GameObject frond = AddPartCube(palm.transform, $"Palma_{fr}", new Vector3(0f, ph + 0.25f, 0f), new Vector3(0.58f, 0.14f, 4.6f), matPalmFrond);
                frond.transform.localRotation = Quaternion.Euler(19f, fr * (360f / 7f), 0f);
            }

            // Bancos históricos sob as palmeiras
            Vector3 benchPos = p0 + fwd * (t + 4.8f) + east * 6.4f;
            benchPos.y = 0.14f;
            GameObject bench = new GameObject($"Banco_BomJesus_{t:F0}");
            bench.transform.SetParent(streetFurn.transform, false);
            bench.transform.position = benchPos;
            bench.transform.rotation = Quaternion.Euler(0f, streetYaw + 90f, 0f);
            AddPartCube(bench.transform, "Assento_Madeira", new Vector3(0f, 0.46f, 0f), new Vector3(1.85f, 0.08f, 0.52f), matWoodBench);
            AddPartCube(bench.transform, "Encosto_Madeira", new Vector3(0f, 0.76f, -0.22f), new Vector3(1.85f, 0.34f, 0.06f), matWoodBench);
            AddPartCube(bench.transform, "Pe_Ferro_E", new Vector3(-0.78f, 0.30f, 0f), new Vector3(0.08f, 0.60f, 0.48f), matCastIron);
            AddPartCube(bench.transform, "Pe_Ferro_D", new Vector3( 0.78f, 0.30f, 0f), new Vector3(0.08f, 0.60f, 0.48f), matCastIron);

            // Postes coloniais em ferro fundido com globo quente nos dois lados da calçada
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 lPos = p0 + fwd * (t + (side < 0 ? 0f : 8.2f)) + east * (side * 4.85f);
                lPos.y = 0.14f;
                GameObject lamp = new GameObject($"Poste_Colonial_BomJesus_{side}_{t:F0}");
                lamp.transform.SetParent(streetFurn.transform, false);
                lamp.transform.position = lPos;
                AddPartCylinder(lamp.transform, "Base_Colonial", new Vector3(0f, 0.45f, 0f), new Vector3(0.32f, 0.45f, 0.32f), matCastIron);
                AddPartCylinder(lamp.transform, "Haste_Ferro", new Vector3(0f, 2.55f, 0f), new Vector3(0.14f, 2.25f, 0.14f), matCastIron);
                AddPartSphere(lamp.transform, "Lanterna_Globo", new Vector3(0f, 4.95f, 0f), new Vector3(0.46f, 0.58f, 0.46f), matWarmBulb);
            }
        }

        // 5. Mesinhas permanentes de calçada na Cafeteria Bom Jesus (nº 183, t ~ 64m) e frente ao Edifício Bom Jesus (nº 172, t ~ 58m)
        string chairPath = "Assets/Recife3D/Props/Plastic_Chair.obj";
        Mesh chairMesh = null;
        var allAssets = AssetDatabase.LoadAllAssetsAtPath(chairPath);
        if (allAssets != null)
        {
            foreach (var obj in allAssets)
                if (obj is Mesh m) { chairMesh = m; break; }
        }
        Material matChairWhite = CreateSavedMaterial("Mat_Mesa_Bar_Plastico_Branca", stdShader, new Color(0.95f, 0.94f, 0.91f), null, 0.55f);
        Material matChairRed = CreateSavedMaterial("Mat_Cadeira_Plastico_Vermelha", stdShader, new Color(0.86f, 0.11f, 0.12f), null, 0.62f);
        Material matChairYellow = CreateSavedMaterial("Mat_Cadeira_Plastico_Amarela", stdShader, new Color(0.96f, 0.78f, 0.10f), null, 0.62f);
        Material matUmbRed = CreateSavedMaterial("Mat_GuardaSol_Bar_Vermelho", stdShader, new Color(0.86f, 0.12f, 0.14f), null, 0.25f);
        Material matBeer = CreateSavedMaterial("Mat_Garrafa_Cerveja", stdShader, new Color(0.38f, 0.22f, 0.06f), null, 0.78f);
        Material matPants = CreateSavedMaterial("Mat_Cliente_Calca", stdShader, new Color(0.16f, 0.22f, 0.34f), null, 0.15f);
        Material[] pSkins = {
            CreateSavedMaterial("Mat_Cliente_Pele1", stdShader, new Color(0.84f, 0.66f, 0.52f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Pele2", stdShader, new Color(0.62f, 0.43f, 0.30f), null, 0.18f)
        };
        Material[] pShirts = {
            CreateSavedMaterial("Mat_Cliente_Camisa1", stdShader, new Color(0.92f, 0.92f, 0.92f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa2", stdShader, new Color(0.16f, 0.52f, 0.88f), null, 0.18f),
            CreateSavedMaterial("Mat_Cliente_Camisa4", stdShader, new Color(0.95f, 0.78f, 0.18f), null, 0.18f)
        };

        GameObject cafesRoot = new GameObject("Cafes_E_Mesas_RuaDoBomJesus");
        cafesRoot.transform.SetParent(bjRoot.transform, false);
        float[] cafeTs = { 54f, 58f, 62f, 70f, 114f, 118f };
        for (int ci = 0; ci < cafeTs.Length; ci++)
        {
            Vector3 cPos = p0 + fwd * cafeTs[ci] - east * 5.65f;
            cPos.y = 0.14f;
            SpawnArsenalBarTableSet(cafesRoot.transform, $"Mesa_Cafe_BomJesus_{ci + 1}", cPos, streetYaw,
                chairMesh, ci % 2 == 0 ? matChairYellow : matChairRed, matChairWhite, matUmbRed, matCastIron, matBeer, pSkins, pShirts, matPants, true, ci + 77);
        }

        // 6. Tradicional FEIRINHA DO BOM JESUS (Domingos 10h00 às 19h00 — Tendas Vermelhas de Artesanato no calçadão Leste!)
        GameObject feiraGo = new GameObject("Feirinha_Do_Bom_Jesus_Domingos_10h_19h");
        feiraGo.transform.SetParent(bjRoot.transform, false);
        var feiraSched = bjRoot.AddComponent<RecifeBomJesusFeiraSchedule>();
        feiraSched.feiraContainer = feiraGo;
        feiraGo.SetActive(false); // Ativa apenas aos Domingos (10h-19h) via RecifeBomJesusFeiraSchedule!

        Material matTentRed = CreateSavedMaterial("Mat_FeiraBomJesus_ToldoVermelho", stdShader, new Color(0.86f, 0.14f, 0.16f), null, 0.25f);
        Material matTentStripe = CreateSavedMaterial("Mat_FeiraBomJesus_BabadoCreme", stdShader, new Color(0.96f, 0.92f, 0.84f), null, 0.20f);
        Material[] craftCols = {
            CreateSavedMaterial("Mat_Artesanato_Ceramica", stdShader, new Color(0.84f, 0.44f, 0.20f), null, 0.25f),
            CreateSavedMaterial("Mat_Artesanato_Azul",     stdShader, new Color(0.16f, 0.56f, 0.84f), null, 0.25f),
            CreateSavedMaterial("Mat_Artesanato_Amarelo",  stdShader, new Color(0.96f, 0.78f, 0.16f), null, 0.25f),
            CreateSavedMaterial("Mat_Artesanato_Verde",    stdShader, new Color(0.22f, 0.68f, 0.36f), null, 0.25f)
        };

        for (int ti = 0; ti < 16; ti++)
        {
            float tPos = 22f + ti * 6.0f;
            Vector3 stallPos = p0 + fwd * tPos + east * 8.2f;
            stallPos.y = 0.14f;
            GameObject stall = new GameObject($"Barraca_Feirinha_BomJesus_{ti + 1}");
            stall.transform.SetParent(feiraGo.transform, false);
            stall.transform.position = stallPos;
            stall.transform.rotation = Quaternion.Euler(0f, streetYaw + 90f, 0f);

            // Estrutura tubular + Balcão de artesanato + Tenda piramidal vermelha!
            AddPartCube(stall.transform, "Balcao_Expositor", new Vector3(0f, 0.45f, 0f), new Vector3(2.4f, 0.90f, 1.4f), matTentStripe);
            AddPartCube(stall.transform, "Haste_1", new Vector3(-1.15f, 1.25f, -0.68f), new Vector3(0.06f, 2.5f, 0.06f), matCastIron);
            AddPartCube(stall.transform, "Haste_2", new Vector3( 1.15f, 1.25f, -0.68f), new Vector3(0.06f, 2.5f, 0.06f), matCastIron);
            AddPartCube(stall.transform, "Haste_3", new Vector3(-1.15f, 1.25f,  0.68f), new Vector3(0.06f, 2.5f, 0.06f), matCastIron);
            AddPartCube(stall.transform, "Haste_4", new Vector3( 1.15f, 1.25f,  0.68f), new Vector3(0.06f, 2.5f, 0.06f), matCastIron);
            AddPartCube(stall.transform, "Toldo_Piramide_Vermelho", new Vector3(0f, 2.48f, 0f), new Vector3(2.7f, 0.24f, 1.9f), matTentRed);
            AddPartSphere(stall.transform, "Cupula_Toldo", new Vector3(0f, 2.75f, 0f), new Vector3(2.1f, 0.65f, 1.4f), matTentRed);

            // Peças coloridas de artesanato pernambucano expostas no balcão
            for (int cr = -1; cr <= 1; cr++)
                AddPartCylinder(stall.transform, $"Peca_Artesanato_{cr}", new Vector3(cr * 0.65f, 1.04f, 0.1f), new Vector3(0.24f, 0.14f, 0.24f), craftCols[(ti + cr + 4) % craftCols.Length]);
        }
    }

    /// <summary>
    /// Fecha o espaço/pátio lateral ao Edifício Sede do Banco do Brasil (onde o OSM tinha um beco Travessa do Apolo)
    /// com muro e portão metálico, e ambienta a pequena via vizinha: Av. Barbosa Lima ("Rua dos Amores / Rua da Sorte").
    /// </summary>
    private static void BuildClosedCourtyardAndRuaDosAmores(Transform parent, Shader stdShader)
    {
        GameObject root = new GameObject("06D_EspacoFechado_BB_E_RuaDosAmores");
        root.transform.SetParent(parent, false);

        Material matWallBeige = CreateSavedMaterial("Mat_PatioBB_Muro_Concreto", stdShader, new Color(0.84f, 0.82f, 0.77f), null, 0.16f);
        Material matGateSteel = CreateSavedMaterial("Mat_PatioBB_Portao_Aco", stdShader, new Color(0.16f, 0.19f, 0.24f), null, 0.55f);
        Material matCourtyardFloor = CreateSavedMaterial("Mat_PatioBB_PisoInterno", stdShader, new Color(0.72f, 0.70f, 0.66f), null, 0.14f);

        // 1. Pátio fechado entre o Banco do Brasil (-256.3,132.4 -> -208.2,102.8) e o anexo (-248.4,153.0 -> -206.0,127.2)
        Vector2[] yardPoly = new Vector2[]
        {
            new Vector2(-257.0f, 132.0f),
            new Vector2(-207.5f, 102.2f),
            new Vector2(-198.5f, 117.5f),
            new Vector2(-247.5f, 152.5f)
        };
        Mesh yardMesh = BuildExtrudedBuildingMesh(yardPoly, 0.145f, "Mesh_Patio_Fechado_BB");
        if (yardMesh != null)
        {
            GameObject yard = new GameObject("Patio_Interno_Fechado_BancoDoBrasil");
            yard.transform.SetParent(root.transform, false);
            yard.AddComponent<MeshFilter>().sharedMesh = yardMesh;
            yard.AddComponent<MeshRenderer>().sharedMaterials = new Material[] { matWallBeige, matCourtyardFloor };
            yard.AddComponent<MeshCollider>().sharedMesh = yardMesh;
        }

        // Muro + Portão na face Oeste (Cais do Apolo, bloqueando exatamente a visão da foto do usuário!)
        BuildWallAndGateSpan(root.transform, "Muro_Portao_Oeste_BB", new Vector3(-256.8f, 0f, 133.5f), new Vector3(-248.0f, 0f, 151.8f), matWallBeige, matGateSteel);
        // Muro de fechamento na face Leste (fundos com a Rua do Apolo)
        BuildWallAndGateSpan(root.transform, "Muro_Portao_Leste_BB", new Vector3(-207.8f, 0f, 103.5f), new Vector3(-198.2f, 0f, 118.2f), matWallBeige, matGateSteel);

        // 2. Avenida Barbosa Lima ("Rua dos Amores" / "Rua da Sorte") — trecho entre Cais do Apolo (-241.9,179.4) e Rua do Apolo (-167.0,133.2)
        Vector3 raA = new Vector3(-238.5f, 0.0f, 177.2f);
        Vector3 raB = new Vector3(-168.5f, 0.0f, 134.2f);
        Vector3 raFwd = (raB - raA).normalized;
        Vector3 raSide = new Vector3(raFwd.z, 0f, -raFwd.x).normalized;
        float raLen = Vector3.Distance(raA, raB);
        float raYaw = Mathf.Atan2(raFwd.x, raFwd.z) * Mathf.Rad2Deg;

        Material[] frevoCols = new[]
        {
            CreateSavedMaterial("Mat_Frevo_Vermelho", stdShader, new Color(0.92f, 0.16f, 0.20f), null, 0.25f),
            CreateSavedMaterial("Mat_Frevo_Amarelo",  stdShader, new Color(0.98f, 0.80f, 0.12f), null, 0.25f),
            CreateSavedMaterial("Mat_Frevo_Azul",     stdShader, new Color(0.14f, 0.52f, 0.94f), null, 0.25f),
            CreateSavedMaterial("Mat_Frevo_Verde",    stdShader, new Color(0.18f, 0.72f, 0.34f), null, 0.25f),
            CreateSavedMaterial("Mat_Frevo_Magenta",  stdShader, new Color(0.88f, 0.22f, 0.64f), null, 0.25f)
        };
        Material matWire = CreateSavedMaterial("Mat_Fio_RuaDosAmores", stdShader, new Color(0.12f, 0.12f, 0.14f), null, 0.2f);

        // Portal / Placa "RUA DOS AMORES • AV. BARBOSA LIMA" cruzando transversalmente a entrada do Cais do Apolo
        GameObject signArch = new GameObject("Portal_RuaDosAmores_AvBarbosaLima");
        signArch.transform.SetParent(root.transform, false);
        signArch.transform.position = raA + Vector3.up * 4.9f;
        signArch.transform.rotation = Quaternion.Euler(0f, raYaw, 0f);
        AddPartCube(signArch.transform, "Pilar_E", new Vector3(-4.2f, -2.4f, 0f), new Vector3(0.22f, 4.9f, 0.22f), matGateSteel);
        AddPartCube(signArch.transform, "Pilar_D", new Vector3( 4.2f, -2.4f, 0f), new Vector3(0.22f, 4.9f, 0.22f), matGateSteel);
        AddPartCube(signArch.transform, "Placa_Fundo", new Vector3(0f, 0.15f, 0f), new Vector3(8.6f, 0.85f, 0.18f), matGateSteel);
        var tGo = new GameObject("Texto_RuaDosAmores");
        tGo.transform.SetParent(signArch.transform, false);
        tGo.transform.localPosition = new Vector3(0f, 0.15f, -0.12f);
        tGo.transform.localRotation = Quaternion.identity;
        var tm = tGo.AddComponent<TextMesh>();
        tm.text = "RUA DOS AMORES  •  AV. BARBOSA LIMA";
        tm.characterSize = 0.042f;
        tm.fontSize = 42;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.color = new Color(1f, 0.90f, 0.36f);

        // Sombrinhas de Frevo coloridas suspensas e painéis de arte urbana (Rua dos Amores / Rua da Sorte)
        int stepIdx = 0;
        for (float d = 5f; d <= raLen - 4f; d += 4.6f)
        {
            Vector3 wp = raA + raFwd * d + Vector3.up * 5.2f;
            GameObject cab = AddPartCube(root.transform, $"Cabo_Amores_{stepIdx}", wp, new Vector3(9.4f, 0.04f, 0.04f), matWire);
            cab.transform.rotation = Quaternion.Euler(0f, raYaw, 0f);

            for (int u = -1; u <= 1; u++)
            {
                Vector3 upos = wp + raSide * (u * 2.5f) + Vector3.down * 0.28f;
                Material uc = frevoCols[(stepIdx + u + 5) % frevoCols.Length];
                GameObject umb = new GameObject($"Sombrinha_Frevo_{stepIdx}_{u}");
                umb.transform.SetParent(root.transform, false);
                umb.transform.position = upos;
                AddPartCylinder(umb.transform, "Cupula_Sombrinha", Vector3.zero, new Vector3(1.25f, 0.18f, 1.25f), uc);
                AddPartCylinder(umb.transform, "Haste_Sombrinha", new Vector3(0f, -0.45f, 0f), new Vector3(0.04f, 0.40f, 0.04f), matGateSteel);
            }

            if (stepIdx % 3 == 1)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 mp = raA + raFwd * d + raSide * (s * 4.4f) + Vector3.up * 2.0f;
                    GameObject mural = AddPartCube(root.transform, $"Mural_RuaDosAmores_{stepIdx}_{s}", mp, new Vector3(0.14f, 2.4f, 3.6f), frevoCols[(stepIdx + (s > 0 ? 1 : 3)) % frevoCols.Length]);
                    mural.transform.rotation = Quaternion.Euler(0f, raYaw, 0f);
                }
            }
            stepIdx++;
        }
    }

    private static void BuildWallAndGateSpan(Transform parent, string name, Vector3 a, Vector3 b, Material matWall, Material matSteel)
    {
        float len = Vector3.Distance(a, b);
        Vector3 mid = (a + b) * 0.5f;
        float yaw = Mathf.Atan2(b.x - a.x, b.z - a.z) * Mathf.Rad2Deg;

        GameObject grp = new GameObject(name);
        grp.transform.SetParent(parent, false);
        grp.transform.position = mid;
        grp.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        // Mureta inferior de alvenaria (1.5m) + gradil/portão fechado até 3.7m (com BoxCollider bloqueando passagem)
        GameObject baseWall = AddPartCube(grp.transform, "Muro_Alvenaria", new Vector3(0f, 0.85f, 0f), new Vector3(0.55f, 1.70f, len), matWall);
        baseWall.AddComponent<BoxCollider>();
        GameObject gatePanel = AddPartCube(grp.transform, "Portao_Chapa_Fechado", new Vector3(0f, 2.65f, 0f), new Vector3(0.16f, 2.10f, len * 0.58f), matSteel);
        gatePanel.AddComponent<BoxCollider>();
        for (int p = -1; p <= 1; p += 2)
            AddPartCube(grp.transform, $"Pilar_Extremo_{p}", new Vector3(0f, 2.0f, p * (len * 0.44f)), new Vector3(0.68f, 4.0f, 0.68f), matWall);
    }

    /// <summary>
    /// Gera o mapa tático 2048x2048 estilo GTA V (Assets/Resources/RecifeGTAV_Map.png) e o grafo viário de roteamento GPS
    /// (Assets/Resources/RecifeRoadGraph.json) a partir do city_database_unity.json e da linha de costa real.
    /// </summary>
    private static void BuildGtaVMapAndRoadGraphResources(CityDatabasePayload db, Vector2[] islandShorelinePoly)
    {
        string resDir = "Assets/Resources";
        Directory.CreateDirectory(resDir);

        const float MAP_MIN_X = -870f;
        const float MAP_MIN_Z = -460f;
        const float MAP_SIZE = 1600f;
        const int S = 2048;

        Color32[] pixels = new Color32[S * S];
        Color32 colOcean = new Color32(23, 35, 48, 255);
        Color32 colGrid = new Color32(29, 43, 58, 255);
        Color32 colLand = new Color32(68, 74, 71, 255);
        Color32 colShoreRim = new Color32(36, 44, 52, 255);
        Color32 colPark = new Color32(46, 91, 56, 255);
        Color32 colAveOutline = new Color32(30, 34, 38, 255);
        Color32 colAveFill = new Color32(204, 210, 216, 255);
        Color32 colStreetFill = new Color32(138, 146, 154, 255);
        Color32 colBldgFill = new Color32(39, 43, 48, 255);
        Color32 colBldgRim = new Color32(58, 64, 72, 255);

        for (int i = 0; i < pixels.Length; i++) pixels[i] = colOcean;

        // Grade tática sutil a cada 100m
        for (float wx = -800f; wx <= 700f; wx += 100f)
        {
            int px = Mathf.Clamp(Mathf.RoundToInt((wx - MAP_MIN_X) / MAP_SIZE * (S - 1)), 0, S - 1);
            for (int y = 0; y < S; y++) pixels[y * S + px] = colGrid;
        }
        for (float wz = -400f; wz <= 1100f; wz += 100f)
        {
            int py = Mathf.Clamp(Mathf.RoundToInt((wz - MAP_MIN_Z) / MAP_SIZE * (S - 1)), 0, S - 1);
            int row = py * S;
            for (int x = 0; x < S; x++) pixels[row + x] = colGrid;
        }

        // Continente Oeste (Santo Antônio / São José) + Ilha Principal + Parque de Esculturas Brennand
        Vector2[] santoAntonio = new Vector2[] {
            new Vector2(-860f, -450f), new Vector2(-470f, -450f), new Vector2(-470f, -260f),
            new Vector2(-525f,  -80f), new Vector2(-575f,  170f), new Vector2(-460f,  420f),
            new Vector2(-395f,  680f), new Vector2(-430f,  980f), new Vector2(-540f, 1130f),
            new Vector2(-860f, 1130f)
        };
        Vector2[] molheBrennand = new Vector2[] {
            new Vector2( 80.2f, -372.4f), new Vector2(100.4f, -381.0f),
            new Vector2(395.8f,  308.4f), new Vector2(375.6f,  317.0f)
        };
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, santoAntonio, colLand, colShoreRim);
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, islandShorelinePoly, colLand, colShoreRim);
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, molheBrennand, colLand, colShoreRim);

        // Parques e Gramados Principais (Praça do Arsenal, Tiradentes, Gramado Cais do Sertão, Quadra)
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, new Vector2[] {
            new Vector2(-42f, 184f), new Vector2(-8f, 184f), new Vector2(-8f, 272f), new Vector2(-42f, 272f)
        }, colPark, colPark);
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, new Vector2[] {
            new Vector2(-128f, 456f), new Vector2(-78f, 464f), new Vector2(-86f, 520f), new Vector2(-136f, 512f)
        }, colPark, colPark);
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, new Vector2[] {
            new Vector2(60f, 150f), new Vector2(104f, 175f), new Vector2(82f, 226f), new Vector2(44f, 200f)
        }, colPark, colPark);
        RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, new Vector2[] {
            new Vector2(-50f, 326f), new Vector2(-8f, 336f), new Vector2(-18f, 378f), new Vector2(-58f, 368f)
        }, colPark, colPark);

        float pxPerM = (S - 1) / MAP_SIZE;
        // Primeiro contorno das vias + preenchimento (ruas menores primeiro, avenidas/pontes depois!)
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (var st in db.streets)
            {
                if (st.name == "Travessa do Apolo" || st.segments == null) continue;
                bool isMain = st.name.Contains("Cais") || st.name.Contains("Alfredo") || st.name.Contains("Marquês") ||
                              st.name.Contains("Marques") || st.name.Contains("Rio Branco") || st.name.Contains("Ponte") ||
                              st.highway_type == "secondary" || st.highway_type == "primary" || st.highway_type == "trunk";
                if (pass == 1 && isMain) continue;
                if (pass == 2 && !isMain) continue;

                float baseR = Mathf.Max(2.4f, st.width_m * 0.55f) * pxPerM;
                Color32 stroke = pass == 0 ? colAveOutline : (isMain ? colAveFill : colStreetFill);
                float radius = pass == 0 ? baseR + 1.8f : baseR;

                foreach (var seg in st.segments)
                {
                    if (seg.pts_flat_xz == null || seg.pts_flat_xz.Length < 4) continue;
                    for (int k = 0; k < seg.pts_flat_xz.Length - 2; k += 2)
                    {
                        DrawMapThickSegment(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE,
                            seg.pts_flat_xz[k], seg.pts_flat_xz[k + 1],
                            seg.pts_flat_xz[k + 2], seg.pts_flat_xz[k + 3],
                            radius, stroke);
                    }
                }
            }
        }

        // Edifícios em cinza chumbo GTA V sobre os quarteirões (nunca sobre as pistas)
        foreach (var b in db.buildings)
        {
            if (b.poly_flat_xz == null || b.poly_flat_xz.Length < 6) continue;
            int n = b.poly_flat_xz.Length / 2;
            Vector2[] poly = new Vector2[n];
            for (int i = 0; i < n; i++) poly[i] = new Vector2(b.poly_flat_xz[i * 2], b.poly_flat_xz[i * 2 + 1]);
            RasterizeMapPolygon(pixels, S, MAP_MIN_X, MAP_MIN_Z, MAP_SIZE, poly, colBldgFill, colBldgRim);
        }

        Texture2D mapTex = new Texture2D(S, S, TextureFormat.RGBA32, false);
        mapTex.SetPixels32(pixels);
        mapTex.Apply();
        string mapPath = $"{resDir}/RecifeGTAV_Map.png";
        File.WriteAllBytes(mapPath, mapTex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(mapTex);
        AssetDatabase.ImportAsset(mapPath, ImportAssetOptions.ForceUpdate);
        var mImp = AssetImporter.GetAtPath(mapPath) as TextureImporter;
        if (mImp != null)
        {
            mImp.maxTextureSize = 2048;
            mImp.mipmapEnabled = false;
            mImp.wrapMode = TextureWrapMode.Clamp;
            mImp.filterMode = FilterMode.Bilinear;
            mImp.textureCompression = TextureImporterCompression.Uncompressed;
            mImp.SaveAndReimport();
        }

        // Exporta Grafo Viário Quantizado para Roteamento GPS (Dijkstra em RecifeGtaSaHudAndMenu)
        Dictionary<string, int> nodeLookup = new Dictionary<string, int>();
        List<Vector2> gNodes = new List<Vector2>();
        HashSet<long> edgeSeen = new HashSet<long>();
        List<Vector2Int> gEdges = new List<Vector2Int>();

        int GetOrCreateNode(float x, float z)
        {
            int qx = Mathf.RoundToInt(x / 3.5f);
            int qz = Mathf.RoundToInt(z / 3.5f);
            string key = $"{qx}_{qz}";
            if (!nodeLookup.TryGetValue(key, out int id))
            {
                id = gNodes.Count;
                nodeLookup[key] = id;
                gNodes.Add(new Vector2(x, z));
            }
            return id;
        }

        foreach (var st in db.streets)
        {
            if (st.name == "Travessa do Apolo" || st.segments == null) continue;
            foreach (var seg in st.segments)
            {
                if (seg.pts_flat_xz == null || seg.pts_flat_xz.Length < 4) continue;
                for (int k = 0; k < seg.pts_flat_xz.Length - 2; k += 2)
                {
                    int a = GetOrCreateNode(seg.pts_flat_xz[k], seg.pts_flat_xz[k + 1]);
                    int b = GetOrCreateNode(seg.pts_flat_xz[k + 2], seg.pts_flat_xz[k + 3]);
                    if (a == b) continue;
                    int lo = Mathf.Min(a, b), hi = Mathf.Max(a, b);
                    long eKey = ((long)lo << 20) | (uint)hi;
                    if (edgeSeen.Add(eKey)) gEdges.Add(new Vector2Int(lo, hi));
                }
            }
        }

        StringBuilder sb = new StringBuilder(gNodes.Count * 24 + gEdges.Count * 16);
        sb.Append("{\"nx\":[");
        for (int i = 0; i < gNodes.Count; i++) { if (i > 0) sb.Append(','); sb.Append(gNodes[i].x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)); }
        sb.Append("],\"nz\":[");
        for (int i = 0; i < gNodes.Count; i++) { if (i > 0) sb.Append(','); sb.Append(gNodes[i].y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)); }
        sb.Append("],\"ea\":[");
        for (int i = 0; i < gEdges.Count; i++) { if (i > 0) sb.Append(','); sb.Append(gEdges[i].x); }
        sb.Append("],\"eb\":[");
        for (int i = 0; i < gEdges.Count; i++) { if (i > 0) sb.Append(','); sb.Append(gEdges[i].y); }
        sb.Append("]}");
        string graphPath = $"{resDir}/RecifeRoadGraph.json";
        File.WriteAllText(graphPath, sb.ToString());
        AssetDatabase.ImportAsset(graphPath, ImportAssetOptions.ForceUpdate);
        Debug.Log($"[RecifeVR] Mapa GTA V 2048x2048 + Grafo GPS ({gNodes.Count} nós, {gEdges.Count} trechos) salvos em Resources/!");
    }

    private static void RasterizeMapPolygon(Color32[] pixels, int S, float minX, float minZ, float mapSize, Vector2[] poly, Color32 fill, Color32 rim)
    {
        if (poly == null || poly.Length < 3) return;
        float pxScale = (S - 1) / mapSize;
        float minPx = S, maxPx = 0, minPy = S, maxPy = 0;
        Vector2[] pPts = new Vector2[poly.Length];
        for (int i = 0; i < poly.Length; i++)
        {
            float px = (poly[i].x - minX) * pxScale;
            float py = (poly[i].y - minZ) * pxScale;
            pPts[i] = new Vector2(px, py);
            if (px < minPx) minPx = px; if (px > maxPx) maxPx = px;
            if (py < minPy) minPy = py; if (py > maxPy) maxPy = py;
        }
        int x0 = Mathf.Clamp(Mathf.FloorToInt(minPx) - 1, 0, S - 1);
        int x1 = Mathf.Clamp(Mathf.CeilToInt(maxPx) + 1, 0, S - 1);
        int y0 = Mathf.Clamp(Mathf.FloorToInt(minPy) - 1, 0, S - 1);
        int y1 = Mathf.Clamp(Mathf.CeilToInt(maxPy) + 1, 0, S - 1);
        for (int y = y0; y <= y1; y++)
        {
            float cy = y + 0.5f;
            for (int x = x0; x <= x1; x++)
            {
                float cx = x + 0.5f;
                bool inside = false;
                for (int i = 0, j = pPts.Length - 1; i < pPts.Length; j = i++)
                {
                    if (((pPts[i].y > cy) != (pPts[j].y > cy)) &&
                        (cx < (pPts[j].x - pPts[i].x) * (cy - pPts[i].y) / (pPts[j].y - pPts[i].y + 1e-6f) + pPts[i].x))
                        inside = !inside;
                }
                if (inside) pixels[y * S + x] = fill;
            }
        }
        for (int i = 0; i < pPts.Length; i++)
        {
            Vector2 a = pPts[i], b = pPts[(i + 1) % pPts.Length];
            int steps = Mathf.CeilToInt(Vector2.Distance(a, b));
            for (int k = 0; k <= steps; k++)
            {
                Vector2 p = Vector2.Lerp(a, b, steps > 0 ? k / (float)steps : 0f);
                int ix = Mathf.Clamp(Mathf.RoundToInt(p.x), 0, S - 1);
                int iy = Mathf.Clamp(Mathf.RoundToInt(p.y), 0, S - 1);
                pixels[iy * S + ix] = rim;
            }
        }
    }

    private static void DrawMapThickSegment(Color32[] pixels, int S, float minX, float minZ, float mapSize, float wx0, float wz0, float wx1, float wz1, float radiusPx, Color32 col)
    {
        float pxScale = (S - 1) / mapSize;
        float ax = (wx0 - minX) * pxScale, ay = (wz0 - minZ) * pxScale;
        float bx = (wx1 - minX) * pxScale, by = (wz1 - minZ) * pxScale;
        int rInt = Mathf.CeilToInt(radiusPx);
        int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(ax, bx)) - rInt, 0, S - 1);
        int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(ax, bx)) + rInt, 0, S - 1);
        int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(ay, by)) - rInt, 0, S - 1);
        int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(ay, by)) + rInt, 0, S - 1);
        float dx = bx - ax, dy = by - ay;
        float lenSq = dx * dx + dy * dy + 1e-5f;
        float rSq = radiusPx * radiusPx;
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / lenSq);
                float px = ax + dx * t - x;
                float py = ay + dy * t - y;
                if (px * px + py * py <= rSq) pixels[y * S + x] = col;
            }
        }
    }

    private static Texture2D CreateInterlockingTijolinhoTexture()
    {
        string path = $"{GEN_DIR}/Tex_AvRioBranco_Boulevard_Tijolinho.png";
        int S = 256;
        Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
        int brickW = 64, brickH = 32;
        for (int y = 0; y < S; y++)
        {
            int row = y / brickH;
            int localY = y % brickH;
            int xShift = (row % 2 == 1) ? brickW / 2 : 0;
            for (int x = 0; x < S; x++)
            {
                int xs = (x + xShift) % S;
                int col = xs / brickW;
                int localX = xs % brickW;
                bool isJoint = (localX < 3 || localY < 3);

                int h = ((row * 37 + col * 73) & 0x7FFF) % 7;
                float grain = (((x * 19 + y * 43) % 17) / 17f - 0.5f) * 0.035f;
                // Piso intertravado de boulevard em tons quentes bege-areia, terracota leve e cinza-pedra
                Color c;
                if (isJoint)
                {
                    c = new Color(0.56f, 0.52f, 0.46f, 1f);
                }
                else
                {
                    Color[] palette = new[]
                    {
                        new Color(0.84f, 0.78f, 0.69f, 1f),
                        new Color(0.79f, 0.74f, 0.66f, 1f),
                        new Color(0.86f, 0.79f, 0.68f, 1f),
                        new Color(0.76f, 0.72f, 0.67f, 1f),
                        new Color(0.82f, 0.74f, 0.64f, 1f),
                        new Color(0.80f, 0.76f, 0.70f, 1f),
                        new Color(0.78f, 0.71f, 0.62f, 1f)
                    };
                    Color b = palette[h];
                    c = new Color(Mathf.Clamp01(b.r + grain), Mathf.Clamp01(b.g + grain), Mathf.Clamp01(b.b + grain), 1f);
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Texture2D CreateSoftCopacabanaWavesTexture()
    {
        string path = $"{GEN_DIR}/Tex_Calcada_BancoDoBrasil_OndasSuaves.png";
        int S = 256;
        Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
        Color stoneCream = new Color(0.88f, 0.85f, 0.79f, 1f);
        Color stoneSlateSoft = new Color(0.57f, 0.56f, 0.54f, 1f); // Cinza suave/lavado (não preto escuro!)
        for (int y = 0; y < S; y++)
        {
            float v = y / (float)S;
            for (int x = 0; x < S; x++)
            {
                float u = x / (float)S;
                float wave = Mathf.Sin(u * Mathf.PI * 2f) * 0.22f;
                float phase = ((v + wave) * 2.0f);
                float frac = phase - Mathf.Floor(phase);
                bool darkBand = frac < 0.44f;
                float grain = (((x * 23 + y * 41) % 13) / 13f - 0.5f) * 0.045f;
                Color baseCol = darkBand ? stoneSlateSoft : stoneCream;
                tex.SetPixel(x, y, new Color(
                    Mathf.Clamp01(baseCol.r + grain),
                    Mathf.Clamp01(baseCol.g + grain),
                    Mathf.Clamp01(baseCol.b + grain), 1f));
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Texture2D CreateBurleMarxConcreteSlabTexture()
    {
        string path = $"{GEN_DIR}/Tex_PracaArsenal_Lajotas_BurleMarx.png";
        int S = 256;
        Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
        for (int y = 0; y < S; y++)
        {
            for (int x = 0; x < S; x++)
            {
                bool jointX = (x % 64 < 3);
                bool jointY = (y % 64 < 3);
                int cell = ((x / 64) * 3 + (y / 64) * 5) % 4;
                float tone = 0.88f + cell * 0.022f;
                float grain = (((x * 17 + y * 31) % 19) / 19f - 0.5f) * 0.03f;
                float v = (jointX || jointY) ? 0.64f : Mathf.Clamp01(tone + grain);
                tex.SetPixel(x, y, new Color(v, v * 0.99f, v * 0.96f, 1f));
            }
        }
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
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
        Shader spriteShader = RecifeShaderHelper.GetTransparentShader();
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

                // Remove postes genéricos de concreto ao redor da Caixa Cultural e dentro do calçadão histórico da Rua do Bom Jesus
                // (onde instalamos luminárias coloniais em ferro fundido!)
                if (Vector2.Distance(pt, new Vector2(-17f, 56f)) < 26.0f) continue;
                Vector2 bjA = new Vector2(-52.5f, 60.8f);
                Vector2 bjB = new Vector2(  4.1f, 184.2f);
                Vector2 bjDir = (bjB - bjA).normalized;
                float bjProj = Mathf.Clamp(Vector2.Dot(pt - bjA, bjDir), 0f, Vector2.Distance(bjA, bjB));
                if (Vector2.Distance(pt, bjA + bjDir * bjProj) < 16.5f) continue;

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
            Vector2 rkBjA = new Vector2(-52.5f, 60.8f);
            Vector2 rkBjB = new Vector2(  4.1f, 184.2f);
            Vector2 rkBjDir = (rkBjB - rkBjA).normalized;
            float rkBjLen = Vector2.Distance(rkBjA, rkBjB);
            for (int i = 0; i < gis.bike_racks.Count; i++)
            {
                var rk = gis.bike_racks[i];
                if (rk.ux > 24.8f && rk.uz > -65f && rk.uz < 102f) continue;
                Vector2 rPt = new Vector2(rk.ux, rk.uz);
                float rProj = Mathf.Clamp(Vector2.Dot(rPt - rkBjA, rkBjDir), 0f, rkBjLen);
                if (Vector2.Distance(rPt, rkBjA + rkBjDir * rProj) < 4.9f) continue; // Evita paraciclo no meio da pista da Rua do Bom Jesus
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
