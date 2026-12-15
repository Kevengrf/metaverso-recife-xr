using System;
using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Garante colisões físicas sólidas em todo o mobiliário urbano, árvores (troncos), postes,
    /// bancos, mesas e cadeiras de bares, barracas da feirinha, paraciclos, paradas de ônibus,
    /// muretas/balaustradas, estátuas (Chico Science, Barão, Tiradentes) e clientes/bonecos estáticos,
    /// impedindo que o jogador atravesse pessoas ou objetos da cidade como se fossem fantasmas.
    /// Ignora explicitamente copas altas de árvores, fios aéreos, bandeirinhas, poças de luz e pisos planos.
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeSolidWorldColliders : MonoBehaviour
    {
        public static RecifeSolidWorldColliders Instance { get; private set; }

        private static readonly string[] BAKED_SOLID_KEYWORDS = new string[]
        {
            "BancoMadeira",
            "Banco_",
            "MesaCadeiraMadeira",
            "MesaBar",
            "Mesa_Bar_Plastico",
            "Cadeira_Plastico",
            "Haste_GuardaSol",
            "Mat_Cliente_",
            "BonecoGigante",
            "Mat_Chico_",
            "Letreiro",
            "BronzeMonumento",
            "Estatua_Bronze",
            "Tronco",
            "TreeTrunk",
            "Poste_Concreto",
            "Poste_Metal",
            "FerroPoste",
            "FerroColonial",
            "Paraciclo",
            "BikePE",
            "Semaforo_Amarelo",
            "Semaforo_MetalPreto",
            "Abrigo_Inox",
            "Abrigo_Vidro",
            "Parada_Azul",
            "BRT_Aco",
            "BRT_EstruturaBranca",
            "BRT_VidroTemperado",
            "Balaustrada",
            "Balaustres",
            "GuardaCorpo_Ferro",
            "Mureta_",
            "PatioBB_Muro",
            "PatioBB_Portao",
            "Artesanato_"
        };

        private static readonly string[] EXCLUDED_KEYWORDS = new string[]
        {
            "Copa",
            "TreeCrown",
            "Folha",
            "Fruto",
            "Bromelia",
            "FloraRestinga",
            "Grama",
            "TerraJardim",
            "Calcada",
            "MeioFio",
            "TrilhoBonde",
            "Chao_",
            "Via_",
            "Asfalto",
            "Boulevard",
            "Lajotas",
            "Piso",
            "QuadraAzul",
            "LinhasCampo",
            "Agua",
            "Water",
            "Mangue_",
            "LightPool",
            "Luminaria_",
            "Sombra",
            "Fio_",
            "Sombrinha",
            "GuardaSol_Bar",
            "GuardaSol_Arsenal",
            "GuardaSolQuadrado",
            "Ombrelone",
            "Toldo",
            "Babado",
            "Band_",
            "Rosa_Dos_Ventos"
        };

        private static readonly string[] UNBAKED_PROP_ROOTS = new string[]
        {
            "06_Iluminacao_Publica_E_Dados_Abertos_PCR",
            "Bares_Noturnos_RuaDaMoeda",
            "Feirinha_Domingo_BomJesus",
            "Estatua_Chico_Science",
            "08_Pontos_De_Pesca_Rio_Capibaribe"
        };

        private bool appliedInRuntime = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterSceneHook()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            if (FindFirstObjectByType<RecifeVRPlayerController>() == null) return;
            if (Instance == null)
            {
                GameObject go = new GameObject("06Z_Colisores_Solidos_Mobiliario_E_Pessoas");
                Instance = go.AddComponent<RecifeSolidWorldColliders>();
            }
            Instance.ApplyRuntimeFailsafeColliders();
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }
            ApplyRuntimeFailsafeColliders();
        }

        public void ApplyRuntimeFailsafeColliders()
        {
            if (appliedInRuntime) return;
            appliedInRuntime = true;
            EnsureSceneFurnitureColliders();
        }

        /// <summary>
        /// Pode ser chamado tanto no Editor (ExitingEditMode, antes do StaticBatching unificar MeshFilters)
        /// quanto em Runtime como failsafe, adicionando colisores físicos precisos sem sujar a performance.
        /// </summary>
        public static int EnsureSceneFurnitureColliders()
        {
            int added = 0;

            // 1. Malhas combinadas por material (BakedMesh_Mat_*)
            MeshFilter[] allMfs = FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allMfs.Length; i++)
            {
                MeshFilter mf = allMfs[i];
                if (mf == null || mf.gameObject == null) continue;

                string goName = mf.gameObject.name;
                if (!goName.StartsWith("BakedMesh_", StringComparison.Ordinal))
                    continue;

                if (mf.GetComponent<Collider>() != null)
                    continue;

                if (ContainsAny(goName, EXCLUDED_KEYWORDS))
                    continue;

                if (!ContainsAny(goName, BAKED_SOLID_KEYWORDS))
                    continue;

                Mesh m = mf.sharedMesh;
                if (m == null) continue;

                // Segurança absoluta: nunca atribui um "Combined Mesh (root: scene)" do StaticBatching ao MeshCollider!
                if (m.name.StartsWith("Combined Mesh", StringComparison.Ordinal))
                    continue;

                MeshCollider mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = m;
                added++;
            }

            // 2. Grupos dinâmicos/não-combinados (Postes PCR, Semáforos, Bike PE, Paraciclos, Bares Noturnos da Moeda, Feirinha de Bom Jesus, Chico Science, Pesca)
            for (int r = 0; r < UNBAKED_PROP_ROOTS.Length; r++)
            {
                GameObject rootObj = GameObject.Find(UNBAKED_PROP_ROOTS[r]);
                if (rootObj == null)
                {
                    // Alguns grupos (ex.: Bares_Noturnos_RuaDaMoeda) são filhos dentro de 01_Ilha_MarcoZero_Solo_E_Molhe
                    Transform[] allTr = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    for (int ti = 0; ti < allTr.Length; ti++)
                    {
                        if (allTr[ti] != null && allTr[ti].name.Contains(UNBAKED_PROP_ROOTS[r]))
                        {
                            added += AddCollidersToUnbakedHierarchy(allTr[ti]);
                        }
                    }
                }
                else
                {
                    added += AddCollidersToUnbakedHierarchy(rootObj.transform);
                }
            }

            // 3. Estátuas isoladas (ex.: Estatua_Bronze_Barao) e Urubus/Postes
            for (int i = 0; i < allMfs.Length; i++)
            {
                MeshFilter mf = allMfs[i];
                if (mf == null || mf.gameObject == null) continue;
                string nm = mf.gameObject.name;
                if (nm.StartsWith("BakedMesh_", StringComparison.Ordinal)) continue;
                if (mf.GetComponent<Collider>() != null || mf.GetComponentInParent<Collider>() != null) continue;

                if (nm.Contains("Estatua_") || nm.Contains("Pedestal") || nm.Contains("Poste_Pouso_Urubu") ||
                    nm.Contains("Banco_") || nm.Contains("Cadeira_") || nm.Contains("Mesa_") || nm.Contains("MesaBar"))
                {
                    if (!ContainsAny(nm, EXCLUDED_KEYWORDS))
                    {
                        AddBestPrimitiveOrBoundsCollider(mf.gameObject);
                        added++;
                    }
                }
            }

            return added;
        }

        private static int AddCollidersToUnbakedHierarchy(Transform groupRoot)
        {
            if (groupRoot == null) return 0;
            int count = 0;

            // Percorre os filhos diretos (ou sub-itens de mobiliário/clientes/postes/árvores) e cria BoxCollider envolvente limpo no nível do item!
            MeshRenderer[] renderers = groupRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null || mr.gameObject == null) continue;

                string nm = mr.gameObject.name;
                string parentNm = mr.transform.parent != null ? mr.transform.parent.name : "";
                string matNm = mr.sharedMaterial != null ? mr.sharedMaterial.name : "";

                if (ContainsAny(nm, EXCLUDED_KEYWORDS) || ContainsAny(matNm, EXCLUDED_KEYWORDS))
                    continue;

                // Ignora lâmpadas/focos muito altos (> 2.3m do chão) que não alcançam o corpo do pedestre
                Bounds b = mr.bounds;
                if (b.min.y > 2.25f || b.size.y < 0.22f)
                    continue;

                if (mr.GetComponent<Collider>() != null)
                    continue;

                bool shouldCollide =
                    ContainsAny(nm, BAKED_SOLID_KEYWORDS) ||
                    ContainsAny(parentNm, BAKED_SOLID_KEYWORDS) ||
                    ContainsAny(matNm, BAKED_SOLID_KEYWORDS) ||
                    nm.Contains("Poste") || nm.Contains("Haste") || nm.Contains("Tronco") ||
                    nm.Contains("Mesa") || nm.Contains("Cadeira") || nm.Contains("Banco") ||
                    nm.Contains("Barraca") || nm.Contains("Bancada") || nm.Contains("Balcao") ||
                    nm.Contains("Cliente") || nm.Contains("Garcom") || nm.Contains("Vendedor") ||
                    nm.Contains("Tronco") || nm.Contains("Corpo") || nm.Contains("Paraciclo") ||
                    nm.Contains("Bike") || nm.Contains("Chico") || nm.Contains("Pedestal") ||
                    nm.Contains("Balde");

                if (!shouldCollide)
                    continue;

                AddBestPrimitiveOrBoundsCollider(mr.gameObject);
                count++;
            }

            return count;
        }

        private static void AddBestPrimitiveOrBoundsCollider(GameObject go)
        {
            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && !mf.sharedMesh.name.StartsWith("Combined Mesh", StringComparison.Ordinal))
            {
                // Primitivas do Unity (Cube/Cylinder/Capsule/Sphere) têm bounds locais exatos p/ BoxCollider super leve!
                Bounds lb = mf.sharedMesh.bounds;
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.center = lb.center;
                bc.size = lb.size;
                return;
            }

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Bounds wb = mr.bounds;
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.center = go.transform.InverseTransformPoint(wb.center);
                Vector3 ls = go.transform.lossyScale;
                bc.size = new Vector3(
                    Mathf.Abs(ls.x) > 0.001f ? wb.size.x / Mathf.Abs(ls.x) : wb.size.x,
                    Mathf.Abs(ls.y) > 0.001f ? wb.size.y / Mathf.Abs(ls.y) : wb.size.y,
                    Mathf.Abs(ls.z) > 0.001f ? wb.size.z / Mathf.Abs(ls.z) : wb.size.z);
            }
        }

        private static bool ContainsAny(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
