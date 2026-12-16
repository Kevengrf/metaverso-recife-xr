using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Gerenciador Oficial de Modos de Jogo do Metaverso Recife 1:1 XR:
    /// - MISTÉRIO (Com Tempo): Cronômetro iniciando em 10:00 (600s), +0:45 por prédio ocioso revitalizado,
    ///   rota GPS Dijkstra automática para os 6 prédios pendentes e tela final de Resultado (Vitória / Tempo Esgotado / Morte).
    /// - CAOS (Tempo Livre): Sem cronômetro, exploração aberta com veículos, skins (Humano, Capivaras, Tralalero),
    ///   tubarões, ecossistema do mangue, barras duplas e revitalização opcional.
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeGameModeManager : MonoBehaviour
    {
        public static RecifeGameModeManager Instance { get; private set; }

        public enum GameMode
        {
            Nenhum = 0,
            Misterio = 1,
            Caos = 2
        }

        public enum RunEndReason
        {
            Nenhum = 0,
            Vitoria = 1,
            TempoEsgotado = 2,
            Morte = 3
        }

        [Header("Estado da Sessão")]
        public GameMode currentMode = GameMode.Nenhum;
        public RunEndReason lastEndReason = RunEndReason.Nenhum;
        public bool isRunEnded = false;

        [Header("Parâmetros do Modo Mistério")]
        public const float MYSTERY_INITIAL_TIME_SEC = 600f; // 10:00
        public const float REVITALIZE_BONUS_SEC = 60f;      // +1:00 por caso resolvido + prédio restaurado
        public float remainingTimeSec = MYSTERY_INITIAL_TIME_SEC;
        public float bonusFlashTimer = 0f;
        public string bonusFlashText = "";

        [Header("Estatísticas da Partida")]
        public int buildingsRevitalizedCount = 0;
        public int totalTargetBuildings = 6;
        public int trashCollectedCount = 0;
        public int crabsEatenCount = 0;
        public float finalCitizenIndex = 0f;
        public float runElapsedSec = 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureGameplaySystemsBootstrapped()
        {
            if (FindFirstObjectByType<RecifeGameModeManager>() != null)
                return;

            // Só inicializa na cena principal do Recife (onde existe o PlayerController)
            if (FindFirstObjectByType<RecifeVRPlayerController>() == null)
                return;

            GameObject go = new GameObject("09_Loop_Gameplay_Recife");
            go.AddComponent<RecifeGameModeManager>();
            go.AddComponent<RecifeCitizenSystem>();
            go.AddComponent<RecifeMangroveEcology>();
            go.AddComponent<RecifeBuildingRevitalizer>();
            go.AddComponent<RecifeMysteryInvestigation>();
            go.AddComponent<RecifeSolidWorldColliders>();
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }

            // Garante que os sistemas irmãos estejam presentes mesmo se anexado isoladamente
            if (GetComponent<RecifeCitizenSystem>() == null && FindFirstObjectByType<RecifeCitizenSystem>() == null)
                gameObject.AddComponent<RecifeCitizenSystem>();
            if (GetComponent<RecifeMangroveEcology>() == null && FindFirstObjectByType<RecifeMangroveEcology>() == null)
                gameObject.AddComponent<RecifeMangroveEcology>();
            if (GetComponent<RecifeBuildingRevitalizer>() == null && FindFirstObjectByType<RecifeBuildingRevitalizer>() == null)
                gameObject.AddComponent<RecifeBuildingRevitalizer>();
            if (GetComponent<RecifeMysteryInvestigation>() == null && FindFirstObjectByType<RecifeMysteryInvestigation>() == null)
                gameObject.AddComponent<RecifeMysteryInvestigation>();
            if (GetComponent<RecifeSolidWorldColliders>() == null && FindFirstObjectByType<RecifeSolidWorldColliders>() == null)
                gameObject.AddComponent<RecifeSolidWorldColliders>();
        }

        void Update()
        {
            var player = RecifeVRPlayerController.Instance;
            if (player == null || !player.isGameActive) return;
            if (currentMode == GameMode.Nenhum || isRunEnded) return;

            float dt = Time.deltaTime;
            runElapsedSec += dt;

            if (bonusFlashTimer > 0f)
                bonusFlashTimer = Mathf.Max(0f, bonusFlashTimer - dt);

            if (currentMode == GameMode.Misterio)
            {
                remainingTimeSec -= dt;
                if (remainingTimeSec <= 0f)
                {
                    remainingTimeSec = 0f;
                    EndRun(RunEndReason.TempoEsgotado);
                }
            }
        }

        public bool HasSelectedMode => currentMode != GameMode.Nenhum;
        public bool IsTimedMysteryMode => currentMode == GameMode.Misterio;

        public string GetModeDisplayName() => currentMode switch
        {
            GameMode.Misterio => "MISTERIO (10:00 + BONUS)",
            GameMode.Caos => "CAOS (TEMPO LIVRE)",
            _ => "SELECIONAR MODO"
        };

        public string GetFormattedTimer()
        {
            int totalSec = Mathf.CeilToInt(Mathf.Max(0f, remainingTimeSec));
            int mm = totalSec / 60;
            int ss = totalSec % 60;
            return $"{mm:D2}:{ss:D2}";
        }

        /// <summary>
        /// Inicia ou reinicia uma partida no modo escolhido (MISTÉRIO ou CAOS).
        /// </summary>
        public void StartGameMode(GameMode mode, bool teleportToMarcoZero = true)
        {
            currentMode = mode;
            isRunEnded = false;
            lastEndReason = RunEndReason.Nenhum;
            remainingTimeSec = MYSTERY_INITIAL_TIME_SEC;
            bonusFlashTimer = 0f;
            bonusFlashText = "";
            buildingsRevitalizedCount = 0;
            trashCollectedCount = 0;
            crabsEatenCount = 0;
            runElapsedSec = 0f;

            if (RecifeCitizenSystem.Instance != null)
                RecifeCitizenSystem.Instance.ResetStatsForNewRun();

            if (RecifeMangroveEcology.Instance != null)
                RecifeMangroveEcology.Instance.ResetEcologyForNewRun();

            if (RecifeBuildingRevitalizer.Instance != null)
            {
                RecifeBuildingRevitalizer.Instance.ResetAllIdleBuildings();
                totalTargetBuildings = RecifeBuildingRevitalizer.Instance.TotalIdleBuildingsCount;
            }

            var player = RecifeVRPlayerController.Instance;
            if (player != null)
            {
                if (teleportToMarcoZero)
                    player.TeleportTo(new Vector3(16f, 0.2f, -6f), -32f, false);
                player.ResumeGame();
            }

            var hud = RecifeGtaSaHudAndMenu.Instance;
            if (mode == GameMode.Misterio)
            {
                if (RecifeMysteryInvestigation.Instance != null)
                    RecifeMysteryInvestigation.Instance.StartMysteryInvestigation();
                else if (RecifeBuildingRevitalizer.Instance != null)
                    RecifeBuildingRevitalizer.Instance.RouteGpsToNearestPendingBuilding();

                if (hud != null)
                    hud.ShowHudToast("MODO MISTERIO: Decifre a pista do Dossie (ou fale com o Urubu / Camera CTTU [H])!");
            }
            else
            {
                if (RecifeMysteryInvestigation.Instance != null)
                    RecifeMysteryInvestigation.Instance.DisableMysteryForChaos();
                if (hud != null)
                {
                    hud.ClearWaypointPublic();
                    hud.ShowHudToast("MODO CAOS: Mapa livre! Pesque no rio, cace caranguejos e restaure ruinas!");
                }
            }
        }

        public void AddRevitalizationTimeBonus()
        {
            buildingsRevitalizedCount++;
            if (currentMode == GameMode.Misterio && !isRunEnded)
            {
                remainingTimeSec += REVITALIZE_BONUS_SEC;
                bonusFlashText = "+1:00 BONUS!";
                bonusFlashTimer = 3.2f;
            }

            if (currentMode == GameMode.Misterio && buildingsRevitalizedCount >= totalTargetBuildings && totalTargetBuildings > 0)
            {
                EndRun(RunEndReason.Vitoria);
            }
        }

        public void RegisterTrashCollected()
        {
            trashCollectedCount++;
        }

        public void RegisterCrabEaten()
        {
            crabsEatenCount++;
        }

        public void NotifyPlayerDeath()
        {
            if (isRunEnded) return;

            if (currentMode == GameMode.Misterio)
            {
                EndRun(RunEndReason.Morte);
            }
            else
            {
                // No modo CAOS (Tempo Livre), faz respawn suave no Marco Zero mantendo o mundo vivo
                if (RecifeCitizenSystem.Instance != null)
                    RecifeCitizenSystem.Instance.RespawnRestoreInChaos();

                var player = RecifeVRPlayerController.Instance;
                if (player != null)
                    player.TeleportTo(new Vector3(16f, 0.2f, -6f), -32f, false);

                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast("DESMAIOU! Reanimado no Marco Zero — coma caranguejos ou limpe a ilha!");
            }
        }

        public void EndRun(RunEndReason reason)
        {
            if (isRunEnded) return;
            isRunEnded = true;
            lastEndReason = reason;
            finalCitizenIndex = RecifeCitizenSystem.Instance != null ? RecifeCitizenSystem.Instance.citizenIndex : 50f;

            var hud = RecifeGtaSaHudAndMenu.Instance;
            var player = RecifeVRPlayerController.Instance;
            if (hud != null)
            {
                hud.OpenResultsScreen();
            }
            else if (player != null)
            {
                player.ShowStartMenu();
            }
        }
    }
}

